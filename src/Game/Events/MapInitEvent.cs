using UAlbion.Api.Eventing;

namespace UAlbion.Game.Events;

[Event("map_init", "Emitted after the map has been loaded to trigger any MapInit event chains")]
public class MapInitEvent : Event
{
    /// <summary>
    /// The events of the map only run when it is entered, not after loading a saved game (MAIN.EXE 0x11c3e): some of them
    /// clear the switch they ask for, so running twice undoes them, e.g. Kontos in his shrine.
    /// </summary>
    public bool FromSavedGame { get; init; }
}