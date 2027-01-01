using UAlbion.Config;
using UAlbion.Formats.Assets.Maps;

namespace UAlbion.Formats.MapEvents;

public class EventSource
{
    public EventSource(AssetId assetId, TriggerType trigger, int x = 0, int y = 0)
    {
        // Trigger = TalkTo for NPC, UseItem for item, Action for event set, Default for none
        AssetId = assetId;
        Trigger = trigger;
        X = x;
        Y = y;
    }

    public AssetId AssetId { get; }
    public TriggerType Trigger { get; }
    public int X { get; }
    public int Y { get; }

    /// <summary>
    /// The number of the NPC that stepped on the tile, if an NPC triggered it. 0 for the party.
    /// </summary>
    public int NpcNum { get; init; }
    public override string ToString() => $"ESrc({Trigger} {AssetId} @ ({X},{Y}))";
}