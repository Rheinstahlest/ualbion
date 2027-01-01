using UAlbion.Core.Veldrid.Textures;
using Veldrid;

namespace UAlbion.Core.Veldrid;

/// <summary>Like SimpleFramebuffer, but the effects can also read how far away everything is</summary>
public sealed class WorldFramebuffer : FramebufferHolder
{
    public WorldFramebuffer(string name, uint width, uint height) : base(name, width, height)
    {
        Depth = new Texture2DHolder(name + ".Depth");
        Color = new Texture2DHolder(name + ".Color");
    }

    public Texture2DHolder Depth { get; }
    public Texture2DHolder Color { get; }
    public override OutputDescription? OutputDescription => SimpleFramebuffer.Output;

    protected override Framebuffer CreateFramebuffer(GraphicsDevice device)
    {
        System.ArgumentNullException.ThrowIfNull(device);
        Depth.DeviceTexture = Create(PixelFormat.D24_UNorm_S8_UInt, TextureUsage.DepthStencil, Depth.Name);
        Color.DeviceTexture = Create(PixelFormat.B8_G8_R8_A8_UNorm, TextureUsage.RenderTarget, Color.Name);
        var framebuffer = device.ResourceFactory.CreateFramebuffer(new FramebufferDescription(Depth.DeviceTexture, Color.DeviceTexture));
        framebuffer.Name = Name;
        return framebuffer;

        Texture Create(PixelFormat format, TextureUsage usage, string name)
        {
            var texture = device.ResourceFactory.CreateTexture(TextureDescription.Texture2D(Width, Height, 1, 1, format, usage | TextureUsage.Sampled));
            texture.Name = name;
            return texture;
        }
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        Depth.DeviceTexture?.Dispose();
        Depth.DeviceTexture = null;
        Color.DeviceTexture?.Dispose();
        Color.DeviceTexture = null;
    }
}
