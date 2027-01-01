using UAlbion.Api.Eventing;

namespace UAlbion.Game.Events;

/// <summary>
/// The player wants to use an item on a tile of the map ("Use item" in the menu of the map).
/// </summary>
[Event("use_item_on_map", "Ask for an item and use it on a tile of the map")]
public class UseItemOnMapEvent : GameEvent, IVerboseEvent
{
    UseItemOnMapEvent() { }
    public UseItemOnMapEvent(int x, int y)
    {
        X = x;
        Y = y;
    }

    [EventPart("x")] public int X { get; private set; }
    [EventPart("y")] public int Y { get; private set; }
}
