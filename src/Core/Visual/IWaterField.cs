namespace UAlbion.Core.Visual;

/// <summary>The moving surface of the water on a flat map, see WaterWaves2D and FullscreenQuadSF.frag</summary>
public interface IWaterField
{
    int Width { get; }
    int Height { get; }
    int CellSize { get; } // Pixels of the map
    uint[] Pixels { get; } // Slope to the right and down, current to the right and down. 128 = 0
    int Version { get; } // Changes with every new picture
    (int X, int Y, int Width, int Height) Window { get; } // Only this part is new
}
