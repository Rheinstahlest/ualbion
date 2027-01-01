using System.Numerics;
using UAlbion.Api.Visual;

namespace UAlbion.Core.Visual;

/// <summary>Optional effects for the picture of the world. All of them are off by default.</summary>
public interface IPostEffectSource
{
    /// <summary>Is the world drawn into its own picture first?</summary>
    bool HasEffects { get; }

    /// <summary>1 = as many pixels as the window has, 2 = twice as many in both directions</summary>
    int RenderScale { get; }

    /// <summary>The EF_X_ flags for all shaders, see CommonResources.glsl</summary>
    uint ShaderFlags { get; }

    /// <summary>The FX_ flags in FullscreenQuadSF.frag</summary>
    int Effects { get; }
    int FinalEffects { get; } // Over everything, also the windows
    float Time { get; }
    float Night { get; } // 0 = day, 1 = night
    Vector4 World { get; } // 2D: upper left corner and size of the visible part of the map, in pixels of the map
    Vector4 Lens { get; } // 3D: yaw, horizon (0 = top, 1 = bottom), half of the visible width at the distance 1
    Vector4 Amounts { get; } // Rain, mist, kind of the place (0 = other, 1 = desert, 2 = dungeon), height of the view without the status bar
    ITexture LightPicture { get; } // 2D: the light, see MapLights2D
    ILightScene LightScene { get; } // 2D: for the new light, otherwise null
    Vector4 LightArea { get; }
    Vector4 LightInfo { get; }
    Vector4 DepthInfo { get; } // 3D: depth of a pixel = X + Y / distance in tiles
    IWaterField Water { get; } // 2D: the waves, or null
    Vector4 GetFire(int index); // Position in pixels of the map, strength
}
