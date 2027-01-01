using System;

namespace UAlbion.Core.Visual;

public interface ISkybox : IRenderable, IDisposable
{
    /// <summary>Places the picture like the original does</summary>
    /// <param name="yPosition">How many lines of the picture are above the horizon</param>
    /// <param name="tileAmount">How often the picture is repeated in a full turn</param>
    /// <param name="colour">The palette index for everything above and below the picture</param>
    void SetLayout(int yPosition, int tileAmount, byte colour) { }
}