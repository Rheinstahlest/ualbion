using System;
using System.Numerics;
using UAlbion.Api.Eventing;
using UAlbion.Api.Visual;
using UAlbion.Core;
using UAlbion.Core.Events;
using UAlbion.Core.Visual;
using UAlbion.Formats.Assets;
using UAlbion.Formats.Config;
using UAlbion.Formats.Ids;
using UAlbion.Formats.ScriptEvents;
using UAlbion.Game.Events;
using UAlbion.Game.Gui.Menus;
using UAlbion.Game.State;

namespace UAlbion.Game.Scenes;

[Scene(SceneId.MainMenu)]
public class MenuScene : Container, IScene
{
    bool _clockWasRunning;
    Sprite _backdrop; // Another section of the title picture every time
    MainMenu _menuUi;
    public ICamera Camera { get; }

    public MenuScene() : base(nameof(SceneId.MainMenu))
    {
        // Everything here is in the coordinates of the screen (NoTransform), so the kind of the camera makes no difference
        Camera = AttachChild(new PerspectiveCamera(true));

        On<GameWindowResizedEvent>(_ =>
        {
            if (_backdrop != null)
                FitToWindow(_backdrop);
        });
    }

    protected override void Subscribed()
    {
        _clockWasRunning = Resolve<IClock>().IsRunning;
        if (_clockWasRunning)
            Raise(new StopClockEvent());

        Raise(new PushMouseModeEvent(MouseMode.Normal2D));
        Raise(new PushInputModeEvent(InputMode.MainMenu));

        // Title music - only on the boot/title menu (no game loaded). When the menu is opened over a
        // running game (Escape), the music and sounds of the map are paused.
        var state = TryResolve<IGameState>();
        if (state == null || !state.Loaded)
        {
            Raise(new PlayTrackEvent(Base.Song.JirinaarMusic));
            Raise(new AmbientEvent(SongId.None));
        }
        else Raise(new PauseAudioEvent(true)); // MAIN.EXE 0x61c4f

        BuildBackdrop();
    }

    void BuildBackdrop()
    {
        if (_backdrop != null)
            return;

        // Vanilla 1996 look: a full-screen title picture + the original bitmap-UI menu. The original
        // picks one of eight sections of the title picture at random (MAIN.EXE 0x337d8).
#pragma warning disable CA5394 // Random is good enough for choosing a picture
        var picture = (Base.Picture)((int)Base.Picture.MenuBackground1 + Random.Shared.Next(8));
#pragma warning restore CA5394
        _backdrop = AttachChild(new Sprite(
            (SpriteId)picture,
            DrawLayer.Interface,
            SpriteKeyFlags.NoTransform,
            SpriteFlags.LeftAligned)
        {
            Position = new Vector3(-1.0f, 1.0f, 0),
            Size = new Vector2(2.0f, -2.0f)
        });
        FitToWindow(_backdrop);
        _menuUi = AttachChild(new MainMenu());
    }

    // Fill the window without distorting the picture. What doesn't fit gets cut off at the edges.
    void FitToWindow(Sprite sprite)
    {
        const float pictureWidth = 360;
        const float pictureHeight = 192;
        var window = TryResolve<IGameWindow>()?.Size ?? Vector2.Zero;
        if (window.X < 1 || window.Y < 1)
            return;

        float scale = Math.Max(window.X / pictureWidth, window.Y / pictureHeight);
        var half = new Vector2(pictureWidth * scale / window.X, pictureHeight * scale / window.Y);
        sprite.Position = new Vector3(-half.X, half.Y, 0);
        sprite.Size = new Vector2(2 * half.X, -2 * half.Y);
    }

    void TearDown()
    {
        if (_menuUi != null) { RemoveChild(_menuUi); _menuUi = null; }
        if (_backdrop != null) { RemoveChild(_backdrop); _backdrop = null; }
    }

    protected override void Unsubscribed()
    {
        Raise(new PopMouseModeEvent());
        Raise(new PopInputModeEvent());
        if (_clockWasRunning)
            Raise(new StartClockEvent());

        TearDown();
        Raise(new PauseAudioEvent(false));
    }
}
