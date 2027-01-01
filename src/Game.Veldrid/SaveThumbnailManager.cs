using System;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using UAlbion.Api.Eventing;
using UAlbion.Config;
using UAlbion.Core.Events;
using UAlbion.Core.Veldrid;
using UAlbion.Core.Veldrid.Events;
using UAlbion.Game.Events;
using UAlbion.Game.Scenes;
using UAlbion.Game.State;
using Veldrid;

namespace UAlbion.Game.Veldrid;

/// <summary>
/// Captures a small thumbnail of the live game view and writes it next to the save file when the
/// game is saved (SAVE.NNN.png), so the load/save menu can show a screenshot per slot (#74).
/// Saving is done from the menu (which shows the title vista, not the game), so we can't capture at
/// save time - instead the last picture of the world is kept when the player leaves it, e.g. for the menu.
/// </summary>
public class SaveThumbnailManager : Component
{
    public const int ThumbWidth = 192;
    public const int ThumbHeight = 120;
    const int FramesAfterSave = 45; // The autosave comes right after a map has been loaded, then the old map is still on the screen

    const int FramesToWait = 4; // The graphics card is a few frames behind. Asking earlier would stop the game until it is done.
    const int Samples = 4; // Per pixel of the small picture, in each direction

    readonly object _lock = new();
    Image<Bgra32> _latest; // cached, already downscaled to thumbnail size
    bool _wasInWorld;
    bool _isClosing;
    ushort? _slotToWrite; // Saved without a menu: the picture isn't ready yet
    int _framesToStart;
    int _framesLeft;
    Texture _staging; // A copy of the screen that can be read
    CommandList _commands;

    public SaveThumbnailManager()
    {
        On<PrepareFrameEvent>(_ => // Before anything new is drawn, so the screen still shows the frame before
        {
            bool isInWorld = IsInWorld;
            if (_wasInWorld && !isInWorld)
                Try(StartCopy);
            _wasInWorld = isInWorld;
        });
        On<PreSwapBuffersEvent>(_ =>
        {
            if (_framesToStart > 0 && --_framesToStart == 0 && _framesLeft == 0)
                Try(StartCopy);
            else if (_framesLeft > 0 && --_framesLeft == 0)
                Try(ReadCopy);
        });
        On<DestroyDeviceObjectsEvent>(_ => DisposeStaging());
        On<SaveGameEvent>(OnSave);
        On<WindowClosedEvent>(_ =>
        {
            _isClosing = true;
            Raise(new SaveBeforeEndEvent());
        });
    }

    bool IsInWorld => TryResolve<ISceneManager>()?.ActiveSceneId is SceneId.World2D or SceneId.World3D;

    // Reading the whole screen at once stops the game for a frame. So the graphics card makes a copy, and it is only read
    // when it has been finished for a while.
    void Try(Action action)
    {
        try { action(); }
        catch (Exception ex)
        {
            Warn($"[SaveThumbnail] capture failed: {ex.Message}");
            DisposeStaging();
        }
    }

    void StartCopy()
    {
        var engine = TryResolve<IVeldridEngine>();
        var screen = engine?.ScreenTexture;
        if (screen == null)
            return;

        var device = engine.Device;
        if (_staging == null || _staging.Width != screen.Width || _staging.Height != screen.Height || _staging.Format != screen.Format)
        {
            DisposeStaging();
            _staging = device.ResourceFactory.CreateTexture(new TextureDescription(
                screen.Width, screen.Height, 1, 1, 1, screen.Format, TextureUsage.Staging, TextureType.Texture2D));
            _staging.Name = "T_SaveThumbnail";
        }

        _commands ??= device.ResourceFactory.CreateCommandList();
        _commands.Name = "CL:SaveThumbnail";
        _commands.Begin();
        _commands.CopyTexture(screen, _staging);
        _commands.End();
        device.SubmitCommands(_commands);
        _framesLeft = FramesToWait;
    }

    unsafe void ReadCopy()
    {
        var device = TryResolve<IVeldridEngine>()?.Device;
        if (device == null || _staging == null)
            return;

        var pixels = new Bgra32[ThumbWidth * ThumbHeight];
        var mapped = device.Map(_staging, MapMode.Read);
        try
        {
            var data = (byte*)mapped.Data;
            int width = (int)_staging.Width * 4; // Bytes
            for (int y = 0; y < ThumbHeight; y++)
            {
                for (int x = 0; x < ThumbWidth; x++)
                {
                    int first = 0, second = 0, third = 0;
                    for (int j = 0; j < Samples; j++)
                    {
                        long row = (y * Samples + j) * 2L + 1;
                        long sourceY = row * _staging.Height / (2 * ThumbHeight * Samples);
                        for (int i = 0; i < Samples; i++)
                        {
                            long sourceX = ((x * Samples + i) * 2L + 1) * _staging.Width / (2 * ThumbWidth * Samples);
                            var pixel = data + sourceY * mapped.RowPitch + Math.Min(sourceX * 4, width - 4);
                            first += pixel[0];
                            second += pixel[1];
                            third += pixel[2];
                        }
                    }

                    const int count = Samples * Samples;
                    pixels[y * ThumbWidth + x] = new Bgra32((byte)(third / count), (byte)(second / count), (byte)(first / count), 255);
                }
            }
        }
        finally { device.Unmap(_staging); }

        var thumb = Image.LoadPixelData<Bgra32>(pixels, ThumbWidth, ThumbHeight);
        lock (_lock)
        {
            _latest?.Dispose();
            _latest = thumb;
        }

        if (_slotToWrite is not { } slot)
            return;
        _slotToWrite = null;
        Write(slot);
    }

    void DisposeStaging()
    {
        _framesLeft = 0;
        _staging?.Dispose();
        _staging = null;
        _commands?.Dispose();
        _commands = null;
    }

    void OnSave(SaveGameEvent e)
    {
        if (_isClosing) // Too late for a new picture, and the old one shows another place
        {
            var path = Resolve<IPathResolver>().ResolvePath($"$(SAVES)/SAVE.{e.Id:D3}.png");
            var disk = Resolve<UAlbion.Api.IFileSystem>();
            if (disk.FileExists(path))
                disk.DeleteFile(path);
            return;
        }

        if (IsInWorld || _framesLeft > 0)
        {
            _slotToWrite = e.Id;
            if (_framesLeft == 0)
                _framesToStart = FramesAfterSave;
            return;
        }

        Write(e.Id);
    }

    void Write(ushort id)
    {
        Image<Bgra32> snapshot;
        lock (_lock)
            snapshot = _latest?.Clone();

        if (snapshot == null)
            return;

        try
        {
            var path = Resolve<IPathResolver>().ResolvePath($"$(SAVES)/SAVE.{id:D3}.png");
            using var stream = Resolve<UAlbion.Api.IFileSystem>().OpenWriteTruncate(path);
            snapshot.SaveAsPng(stream);
        }
        catch (Exception ex) { Warn($"[SaveThumbnail] write failed: {ex.Message}"); }
        finally { snapshot.Dispose(); }
    }

    protected override void Unsubscribed()
    {
        DisposeStaging();
        lock (_lock)
        {
            _latest?.Dispose();
            _latest = null;
        }
    }
}
