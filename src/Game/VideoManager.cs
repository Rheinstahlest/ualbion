using System;
using System.Collections.Generic;
using System.Numerics;
using UAlbion.Api.Eventing;
using UAlbion.Api.Visual;
using UAlbion.Config;
using UAlbion.Core;
using UAlbion.Core.Events;
using UAlbion.Core.Visual;
using UAlbion.Formats.Assets.Flic;
using UAlbion.Formats.Assets.Maps;
using UAlbion.Formats.Ids;
using UAlbion.Formats.MapEvents;
using UAlbion.Formats.ScriptEvents;
using UAlbion.Game.Events;

namespace UAlbion.Game;

/// <summary>
/// The pictures and animations of the cutscene scripts. The original draws all of them straight onto
/// one 360x240 screen, so whatever was drawn last stays visible until something else covers it:
///   show_pic / show_picture        - draws a picture (MAIN.EXE 0x6ad12).
///   fill_screen                    - fills the area above the status bar (0x6b62b).
///   start_anim id x y mode         - prepares an animation, nothing is drawn yet (0x6b6f8).
///   play n                         - draws the next n FRAMES of it and waits meanwhile (0x6c3ce).
///                                    Between two plays the animation stands still.
///   play_anim id x y loops mode    - start_anim + play (frames * loops) + stop_anim (0x6bdc5).
///   stop_anim                      - closes the animation, the last frame stays visible (0x6c4de).
///   show_map, end of the script    - back to the map.
/// Colour 0 of an animation is transparent. Animations and pictures set colours 0-191, the rest
/// belongs to the user interface. With mode bit 0x80 the animation keeps the current colours.
/// </summary>
public class VideoManager : GameComponent
{
    const int Width = 360;
    const int Height = 240;
    const int MapHeight = 192; // the status bar is below
    const int SceneColors = 192;
    const int KeepColorsFlag = 0x80;
    const short Untouched = -1;
    const short TrueColor = -2;
    const DrawLayer BackdropLayer = (DrawLayer)0x2FE; // above the map, below the user interface
    const DrawLayer CanvasLayer = (DrawLayer)0x2FF;
    const int LayersOfInventory = 0x80;

    const float GlideSeconds = 0.4f;

    // These animations show a piece of the map themselves. This is where the original's screen was on the map
    // at that moment (map pixels, found by comparing the first frame with the map), so that they fit seamlessly.
    static readonly Dictionary<int, (int Map, Vector2 Position)> ScreenPositions = new()
    {
        [1]  = (114, new Vector2(1244, 495)),
        [5]  = (166, new Vector2(156, 199)),
        [7]  = (113, new Vector2(2973, 247)),
        [8]  = (114, new Vector2(828, 1089)),
        [9]  = (304, new Vector2(476, 720)),
        [10] = (304, new Vector2(476, 720)),
        [14] = (305, new Vector2(252, 151)),
        [15] = (305, new Vector2(252, 151)),
    };

    Vector2? _screenPosition;
    readonly short[] _pixels = new short[Width * Height]; // colour index, Untouched or TrueColor
    readonly uint[] _palette = new uint[256];
    readonly SimpleTexture<uint> _canvas;
    readonly SimpleTexture<uint> _backdrop;
    readonly TextureDirtyEvent _canvasDirty;
    readonly TextureDirtyEvent _backdropDirty;

    Sprite _canvasSprite;
    Sprite _backdropSprite;
    bool _paletteLoaded;
    bool _statusBarHidden;
    bool _scriptRunning;

    FlicPlayer _player;
    byte[] _frameBuffer;
    int _flicWidth;
    int _flicHeight;
    int _flicX;
    int _flicY;
    int _flicFrames;
    int _paletteVersion;
    bool _keepColors;
    bool _firstFrame;
    float _frameSeconds;

    AlbionTaskCore _pending;
    int _framesLeft;
    float _elapsed;

    public VideoManager()
    {
        _canvas = new SimpleTexture<uint>(null, "Cutscene", Width, Height, [new Region(0, 0, Width, Height, Width, Height, 0)]);
        _backdrop = new SimpleTexture<uint>(null, "CutsceneBackdrop", 1, 1, [new Region(0, 0, 1, 1, 1, 1, 0)]);
        _canvasDirty = new TextureDirtyEvent(_canvas);
        _backdropDirty = new TextureDirtyEvent(_backdrop);
        Array.Fill(_pixels, Untouched);

        OnAsync<PlayAnimationEvent>(PlayAnimation);
        On<StartAnimEvent>(e =>
        {
            if (StartAnimation(new VideoId(AssetType.Video, e.Unk1), e.Unk2, e.Unk3, e.Unk4))
                MoveCameraToScreen();
        });
        On<StopAnimEvent>(_ => StopAnimation());
        On<AbortEventChainsEvent>(_ => Clear()); // A game is loaded during a video or a picture
        OnAsync<PlayEvent>(e => PlayFrames(e.Unknown));
        On<ShowPicEvent>(e => ShowPicture(e.PicId, e.X ?? 0, e.Y ?? 0));
        On<ShowPictureEvent>(e => ShowPicture(e.PictureId, e.X, e.Y));
        On<FillScreenEvent>(e => FillScreen(e.Color));
        On<FillScreen0Event>(_ => FillScreen(0));
        On<ShowMapEvent>(e =>
        {
            if (e.Show ?? true)
                Clear();
        });
        On<LoadPaletteEvent>(_ => _paletteLoaded = false);
        On<UnloadMapEvent>(_ => Clear());
        On<ScriptRunningEvent>(e =>
        {
            _scriptRunning = e.IsRunning;
            if (!e.IsRunning)
                Clear();
        });
        On<GameWindowResizedEvent>(_ => UpdateLayout());
        On<EngineUpdateEvent>(e => Update(e.DeltaSeconds));
    }

    async AlbionTask PlayAnimation(PlayAnimationEvent e)
    {
        if (e.Unk4 == 0) // Not from a script or map: intro, credits etc.
        {
            var source = new AlbionTaskCore("VideoManager.PlayAnimation");
            AttachChild(new Video(e.VideoId, false)).OnComplete(source.Complete);
            await source.UntypedTask;
            return;
        }

        if (StartAnimation(e.VideoId, e.X, e.Y, e.Unk5))
        {
            if (MoveCameraToScreen())
                await RaiseA(new WallClockTimerEvent(GlideSeconds));

            await PlayFrames(_flicFrames * e.Unk4);
        }

        StopAnimation();
        if (!_scriptRunning) // Nobody else would bring back the map
            Clear();
    }

    bool StartAnimation(VideoId id, int x, int y, int mode)
    {
        StopAnimation();
        var flic = Assets.LoadVideo(id);
        if (flic == null)
        {
            Warn($"Animation {id} could not be loaded");
            return false;
        }

        var buffer = new byte[flic.Width * flic.Height];
        _frameBuffer = buffer;
        _flicWidth = flic.Width;
        _flicHeight = flic.Height;
        _flicX = x;
        _flicY = y;
        _flicFrames = flic.Frames;
        _keepColors = (mode & KeepColorsFlag) != 0;
        _paletteVersion = 0;
        _screenPosition =
            ScreenPositions.TryGetValue(id.Id, out var screen) &&
            TryResolve<IMapManager>()?.Current?.MapId.Id == screen.Map
                ? screen.Position
                : null;
        _firstFrame = true;
        // The original converts the milliseconds of the file to whole 1/60 s ticks (0x6c06e)
        _frameSeconds = Math.Max(1, flic.Speed * 6 / 100) / 60.0f;
        _player = flic.Play(() => buffer);
        return true;
    }

    /// <summary>Shows the part of the map that belongs to the animation. Returns true if the camera has to move.</summary>
    bool MoveCameraToScreen()
    {
        if (_backdropSprite != null || _screenPosition is not { } screen ||
            TryResolve<ICameraProvider>()?.Camera is not { } camera ||
            TryResolve<IGameWindow>() is not { PixelHeight: > 0 } window)
        {
            return false;
        }

        // The status bar covers the bottom, so the middle of the visible part is a bit higher than the camera
        float pixelHeight = MathF.Abs(
            camera.ProjectWorldToNorm(new Vector3(0, 1, 0)).Y -
            camera.ProjectWorldToNorm(Vector3.Zero).Y);
        float barHeight = 2.0f * (Height - MapHeight) * window.GuiScale * window.PartyBarScale / window.PixelHeight / pixelHeight;
        var target = new Vector2(screen.X + Width / 2.0f, screen.Y + MapHeight / 2.0f + barHeight / 2);
        if (Vector2.Distance(target, new Vector2(camera.Position.X, camera.Position.Y)) < 1)
            return false;

        Raise(new CameraGlideEvent(target.X, target.Y, GlideSeconds));
        return true;
    }

    void StopAnimation()
    {
        _player = null;
        _frameBuffer = null;
        FinishPlaying();
    }

    AlbionTask PlayFrames(int count)
    {
        FinishPlaying();
        if (_player == null || count <= 0)
            return AlbionTask.CompletedTask;

        _framesLeft = count;
        _elapsed = 0;
        _pending = new AlbionTaskCore("VideoManager.PlayFrames");
        var task = _pending.UntypedTask;
        NextFrame();
        return task;
    }

    void FinishPlaying()
    {
        _framesLeft = 0;
        var pending = _pending;
        _pending = null;
        pending?.Complete();
    }

    void Update(float deltaSeconds)
    {
        if (_backdropSprite == null)
            UpdateLayout(); // stay in place on the map when the camera moves

        if (_pending == null)
            return;

        // Never skip frames: they build on each other, and a hiccup shouldn't swallow a part of the scene
        _elapsed = Math.Min(_elapsed + deltaSeconds, 2 * _frameSeconds);
        if (_elapsed < _frameSeconds)
            return;

        _elapsed -= _frameSeconds;
        if (_framesLeft > 0)
            NextFrame();
        else
            FinishPlaying();
    }

    void NextFrame()
    {
        _framesLeft--;
        if (_firstFrame)
            _firstFrame = false;
        else
            _player.NextFrame();

        EnsurePalette();
        if (!_keepColors && _player.PaletteVersion != _paletteVersion)
        {
            _paletteVersion = _player.PaletteVersion;
            _player.Palette.AsSpan(0, SceneColors).CopyTo(_palette);
        }

        for (int j = Math.Max(0, -_flicY); j < _flicHeight && j + _flicY < Height; j++)
        {
            for (int i = Math.Max(0, -_flicX); i < _flicWidth && i + _flicX < Width; i++)
            {
                byte color = _frameBuffer[j * _flicWidth + i];
                if (color != 0)
                    _pixels[(j + _flicY) * Width + i + _flicX] = color;
            }
        }

        Present();
    }

    void ShowPicture(PictureId pictureId, int x, int y)
    {
        if (Assets.LoadTexture((SpriteId)(AssetId)pictureId) is not IReadOnlyTexture<uint> picture)
        {
            Warn($"Picture {pictureId} could not be loaded");
            return;
        }

        EnsurePalette();
        ShowStatusBarArea();
        var source = picture.GetRegionBuffer(0);
        var target = _canvas.GetMutableLayerBuffer(0).Buffer;
        for (int j = 0; j < source.Height && j + y < Height; j++)
        {
            for (int i = 0; i < source.Width && i + x < Width; i++)
            {
                int index = (j + y) * Width + i + x;
                _pixels[index] = TrueColor;
                target[index] = Opaque(source.Buffer[j * source.Stride + i]);
            }
        }

        SetBackdrop(0xff000000);
        Present();
    }

    void FillScreen(int color)
    {
        EnsurePalette();
        ShowStatusBarArea();
        _pixels.AsSpan(0, Width * MapHeight).Fill((short)(color & 0xff));
        SetBackdrop(Opaque(_palette[color & 0xff]));
        Present();
    }

    void ShowStatusBarArea() => _pixels.AsSpan(Width * MapHeight).Fill(Untouched);

    static uint Opaque(uint color) => color | 0xff000000;

    void EnsurePalette()
    {
        if (_paletteLoaded)
            return;

        var palette = TryResolve<IPaletteManager>()?.Day?.Texture;
        if (palette == null)
            return;

        palette.GetLayerBuffer(0).Buffer[..256].CopyTo(_palette);
        _paletteLoaded = true;
    }

    void SetBackdrop(uint color)
    {
        _backdrop.GetMutableLayerBuffer(0).Buffer[0] = color;
        if (_backdropSprite == null)
        {
            _backdropSprite = AttachChild(MakeSprite(_backdrop, GetLayer(BackdropLayer)));
            _backdropSprite.Position = new Vector3(-1.0f, 1.0f, 0);
            _backdropSprite.Size = new Vector2(2.0f, -2.0f);
            Raise(new CoverMapEvent(true));
        }

        Raise(_backdropDirty);
    }

    // Some items show a picture when they are read, e.g. the map of the cellar. It has to cover the inventory.
    DrawLayer GetLayer(DrawLayer layer) =>
        TryResolve<State.ISceneManager>()?.ActiveSceneId == Scenes.SceneId.Inventory ? layer + LayersOfInventory : layer;

    static Sprite MakeSprite(SimpleTexture<uint> texture, DrawLayer layer) =>
        new(SpriteId.None,
            layer,
            SpriteKeyFlags.NoTransform | SpriteKeyFlags.NoDepthTest,
            SpriteFlags.LeftAligned,
            _ => texture);

    void Present()
    {
        var target = _canvas.GetMutableLayerBuffer(0).Buffer;
        bool coversStatusBar = false;
        for (int i = 0; i < _pixels.Length; i++)
        {
            short color = _pixels[i];
            if (color != TrueColor)
                target[i] = color == Untouched ? 0 : Opaque(_palette[color]);

            if (color != Untouched && i >= Width * MapHeight)
                coversStatusBar = true;
        }

        // A picture or animation that fills the screen leaves nothing visible of the map
        if (_backdropSprite == null && _pixels[0] != Untouched && _pixels[Width - 1] != Untouched && _pixels[Width * MapHeight - 1] != Untouched)
            SetBackdrop(0xff000000);

        if (_canvasSprite == null)
            _canvasSprite = AttachChild(MakeSprite(_canvas, GetLayer(CanvasLayer)));

        if (coversStatusBar != _statusBarHidden)
        {
            _statusBarHidden = coversStatusBar;
            Raise(new HideStatusBarEvent(coversStatusBar));
        }

        UpdateLayout();
        Raise(_canvasDirty);
    }

    /// <summary>
    /// Scenes that replace the map use the whole space above the status bar without being distorted.
    /// Animations on top of the map have to stay at their exact place.
    /// </summary>
    void UpdateLayout()
    {
        var window = TryResolve<IGameWindow>();
        if (_canvasSprite == null || window == null || window.PixelWidth < 1 || window.PixelHeight < 1)
            return;

        if (_backdropSprite == null &&
            TryResolve<IMapManager>()?.Current?.MapData is MapData2D &&
            TryResolve<ICameraProvider>()?.Camera is { } camera)
        {
            // Same place and size on the map as in the original, whatever part of it is visible at the moment
            var center = _screenPosition is { } screen
                ? new Vector3(screen.X + Width / 2.0f, screen.Y + MapHeight / 2.0f, 0)
                : new Vector3(camera.Position.X, camera.Position.Y, 0);

            var normCenter = camera.ProjectWorldToNorm(center);
            var normPixel = camera.ProjectWorldToNorm(center + new Vector3(1, 1, 0)) - normCenter;
            _canvasSprite.Position = new Vector3(
                normCenter.X - Width / 2.0f * normPixel.X,
                normCenter.Y - MapHeight / 2.0f * normPixel.Y,
                0);
            _canvasSprite.Size = new Vector2(Width * normPixel.X, Height * normPixel.Y);
            return;
        }

        float visibleHeight = _statusBarHidden ? Height : MapHeight;
        float space = window.PixelHeight - (_statusBarHidden ? 0 : (Height - MapHeight) * window.GuiScale * window.PartyBarScale);
        float scale = Math.Min(window.PixelWidth / (float)Width, space / visibleHeight);
        float left = MathF.Round((window.PixelWidth - Width * scale) / 2);
        float top = MathF.Round((space - visibleHeight * scale) / 2);
        _canvasSprite.Position = new Vector3(2 * left / window.PixelWidth - 1, 1 - 2 * top / window.PixelHeight, 0);
        _canvasSprite.Size = new Vector2(2 * Width * scale / window.PixelWidth, -2 * Height * scale / window.PixelHeight);
    }

    void Clear()
    {
        StopAnimation();
        if (_canvasSprite != null) RemoveChild(_canvasSprite);
        if (_backdropSprite != null)
        {
            RemoveChild(_backdropSprite);
            Raise(new CoverMapEvent(false));
        }

        _canvasSprite = null;
        _backdropSprite = null;
        _paletteLoaded = false;
        _screenPosition = null;
        Array.Fill(_pixels, Untouched);

        if (_statusBarHidden)
        {
            _statusBarHidden = false;
            Raise(new HideStatusBarEvent(false));
        }
    }
}
