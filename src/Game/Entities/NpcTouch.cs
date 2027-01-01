using UAlbion.Api.Eventing;
using UAlbion.Formats.Assets;
using UAlbion.Formats.Assets.Maps;
using UAlbion.Formats.Assets.Save;
using UAlbion.Formats.MapEvents;
using UAlbion.Game.Events;

namespace UAlbion.Game.Entities;

/// <summary>
/// What happens when somebody steps onto the tile of the party or the other way round. The original runs the events of the
/// person with the trigger Normal, not TalkTo (MAIN.EXE 0x4257b, 0x318e5). The events use that to tell a touch from a click:
/// Sebai Li-Wrinn for example only starts to talk by herself as long as she hasn't talked to the party yet.
/// Without events of its own or without the trigger flag nothing happens.
/// </summary>
public static class NpcTouch
{
    public static TriggerChainEvent GetEvent(NpcState npc)
    {
        if (npc == null || npc.Type == NpcType.Monster || npc.EventSet == null || npc.EventIndex == EventNode.UnusedEventId)
            return null;

        return (npc.Triggers & TriggerTypes.Normal) == 0
            ? null
            : new TriggerChainEvent(npc.EventSet, npc.EventIndex, new EventSource(npc.Id, TriggerType.Normal));
    }
}
