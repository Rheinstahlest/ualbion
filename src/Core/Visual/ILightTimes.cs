namespace UAlbion.Core.Visual;

/// <summary>How long the graphics card needs for the new light</summary>
public interface ILightTimes
{
    bool IsWorking { get; } // false = the graphics card can't do it, then the older light is used
    bool IsMeasuring { get; set; }
    string Times { get; }
}
