using Veldrid;

namespace UAlbion.Core.Veldrid.Sprites;

/// <summary>
/// For everything that is laid over the finished picture, for example the shadows of clouds. The colours are mixed as usual, but
/// the alpha channel keeps its larger value: the effects read there what is water and what is a person (see FullscreenQuadSF.frag),
/// and the thin edges of a cloud left behind just the value that means water.
/// </summary>
static class OverlayBlend
{
    public static BlendStateDescription State => new(
        RgbaFloat.Black,
        new BlendAttachmentDescription(
            true,
            BlendFactor.SourceAlpha, BlendFactor.InverseSourceAlpha, BlendFunction.Add,
            BlendFactor.One, BlendFactor.One, BlendFunction.Maximum));
}
