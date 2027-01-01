using System.Collections.Generic;
using System.Numerics;

namespace UAlbion.Core.Visual;

/// <summary>
/// What the graphics card has to know to calculate the light of a flat map. All positions and lengths are in cells of the light.
/// The pictures have one pixel per cell of the whole map, the light is only calculated for the window.
/// </summary>
public interface ILightScene
{
    int Width { get; }
    int Height { get; }
    int Version { get; } // Changes with the pictures

    /// <summary>Which part of the pictures has changed with this version. Null = everything, or it's too long ago</summary>
    (int X, int Y, int Width, int Height)? GetChange(int version);

    uint[] Material { get; } // How much red, green and blue is held back per cell (square root)
    uint[] Emission { get; } // Light that is given off per cell (square root), A = how much of the haze is shown there
    uint[] Albedo { get; } // How much of every colour is thrown back
    uint[] Receiver { get; } // Where a cell gets its light from: two offsets to the side (X, Z), one down (Y), all + 128, and a factor (W)

    (int X, int Y, int Width, int Height) Window { get; } // Multiples of 16
    IReadOnlyList<(Vector4 Position, Vector4 Colour)> Lights { get; } // X, Y, radius
    IReadOnlyList<Vector4> People { get; } // X, Y, radius, density
}
