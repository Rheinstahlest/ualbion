using UAlbion.Api.Eventing;
using UAlbion.Formats.Assets;
using UAlbion.Formats.Assets.Maps;
using UAlbion.Formats.Ids;

namespace UAlbion.Game.Events;

// Kein [Event]-Attribut, da es ein reines C#-Backend-Event ist
public class ZoneEnteredEvent : GameEvent
{
    public MapId MapId { get; }
    public IEventSet EventSet { get; }
    public MapEventZone Zone { get; }
    public TriggerType TriggerType { get; }

    public ZoneEnteredEvent(MapId mapId, IEventSet eventSet, MapEventZone zone, TriggerType triggerType)
    {
        MapId = mapId;
        EventSet = eventSet;
        Zone = zone;
        TriggerType = triggerType;
    }
}