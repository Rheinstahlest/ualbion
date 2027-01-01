using VeldridGen.Interfaces;

namespace UAlbion.Core.Veldrid;

/// <summary>The light that LightFieldRenderer has calculated</summary>
public interface ILightFieldSource : UAlbion.Core.Visual.ILightTimes
{
    ITextureHolder Result { get; }
}
