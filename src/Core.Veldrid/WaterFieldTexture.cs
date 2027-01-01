using System;
using UAlbion.Api.Eventing;
using UAlbion.Core.Events;
using UAlbion.Core.Veldrid.Events;
using UAlbion.Core.Veldrid.Textures;
using UAlbion.Core.Visual;
using Veldrid;
using VeldridGen.Interfaces;

namespace UAlbion.Core.Veldrid;

public interface IWaterFieldTexture
{
    /// <summary>The surface of the water, or null</summary>
    ITextureHolder Result { get; }
}

/// <summary>Brings the waves to the graphics card. Only the visible part is sent, into a texture that stays the same.</summary>
public sealed class WaterFieldTexture : ServiceComponent<IWaterFieldTexture>, IWaterFieldTexture, IDisposable
{
    readonly Texture2DHolder _holder = new("T_Water");
    Texture _texture;
    GraphicsDevice _device;
    IWaterField _field;
    uint[] _part = [];
    int _version;

    public WaterFieldTexture()
    {
        On<PrepareFrameEvent>(_ => Update());
        On<DestroyDeviceObjectsEvent>(_ => DisposeTexture());
    }

    public ITextureHolder Result => _texture == null || _field == null ? null : _holder;
    protected override void Unsubscribed() => DisposeTexture();
    public void Dispose() => DisposeTexture();

    void Update()
    {
        var field = TryResolve<IPostEffectSource>()?.Water;
        if (field?.Pixels == null || TryResolve<IVeldridEngine>()?.Device is not { } device)
        {
            _field = null;
            return;
        }

        if (_texture == null || device != _device || _texture.Width != field.Width || _texture.Height != field.Height || field != _field)
        {
            DisposeTexture();
            _device = device;
            _texture = device.ResourceFactory.CreateTexture(TextureDescription.Texture2D(
                (uint)field.Width, (uint)field.Height, 1, 1, PixelFormat.R8_G8_B8_A8_UNorm, TextureUsage.Sampled));
            _texture.Name = "T_Water";
            device.UpdateTexture(_texture, field.Pixels, 0, 0, 0, _texture.Width, _texture.Height, 1, 0, 0);
            _holder.DeviceTexture = _texture;
            _field = field;
            _version = field.Version;
            return;
        }

        if (field.Version == _version)
            return;

        _version = field.Version;
        var (x, y, width, height) = field.Window;
        if (width <= 0 || height <= 0)
            return;

        if (_part.Length != width * height)
            _part = new uint[width * height];
        for (int j = 0; j < height; j++)
            field.Pixels.AsSpan((y + j) * field.Width + x, width).CopyTo(_part.AsSpan(j * width));
        device.UpdateTexture(_texture, _part, (uint)x, (uint)y, 0, (uint)width, (uint)height, 1, 0, 0);
    }

    void DisposeTexture()
    {
        _field = null;
        _holder.DeviceTexture = null;
        _texture?.Dispose();
        _texture = null;
    }
}
