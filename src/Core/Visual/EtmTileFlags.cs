using System;
using System.Diagnostics.CodeAnalysis;

namespace UAlbion.Core.Visual;

[Flags]
[SuppressMessage("", "CA2217")]
public enum EtmTileFlags : uint
{
    FloorBackAndForth = 1,
    CeilingBackAndForth = 1 << 1,
    WallBackAndForth = 1 << 2,
    Translucent = 1 << 3,
    SelfIlluminating = 1 << 4,
    Highlight = 1 << 5, // #65: brighten interactable tiles (maps to DungeonTileFlags.Highlight)

    Water = 1 << 9, // The floor is water, for the optional water effects
    Masked = 1 << 10, // The wall has holes but is solid otherwise, unlike a translucent one

    TranslucentColorMask = 0xff000000,

    // For the optional light effects, only without TranslucentColorMask. Bits 12-19: which of the neighbours are walls
    // (W, E, N, S, NW, NE, SW, SE), bits 20-31: light from lamps at the corners (NW, NE, SW, SE, 0-7 each).
    LightingMask = 0xfffff000 | Water | Masked // Everything that the shader gets as it is
}