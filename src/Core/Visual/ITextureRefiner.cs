using UAlbion.Api.Visual;

namespace UAlbion.Core.Visual;

/// <summary>Optional: replaces a picture by a finer one before it goes to the graphics card. The positions in it stay the same.</summary>
public interface ITextureRefiner
{
    ITexture Refine(ITexture texture);
}
