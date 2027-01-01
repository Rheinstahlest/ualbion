using UAlbion.Formats.Ids;

namespace UAlbion.Game.Events;

/// <summary>The party looks into a container that only has something in it because of the mod "Random chests"</summary>
public class OpenRandomChestEvent : GameEvent
{
    public OpenRandomChestEvent(MapId map, int x, int y)
    {
        Map = map;
        X = x;
        Y = y;
    }

    public MapId Map { get; }
    public int X { get; }
    public int Y { get; }
}
