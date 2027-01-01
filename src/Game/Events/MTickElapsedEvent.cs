using UAlbion.Api.Eventing;

namespace UAlbion.Game.Events;

/// <summary>
/// 1/48 hour has passed, the unit in which the original counts the time (MAIN.EXE 0x43901): about 0.4 seconds on the 2D maps
/// and 2.7 seconds on the 3D maps
/// </summary>
[Event("mtick_elapsed")]
public class MTickElapsedEvent : GameEvent, IVerboseEvent
{
    public static MTickElapsedEvent Instance { get; } = new();
}
