using UAlbion.Api.Eventing;
using UAlbion.Formats.Assets.Inv;
using UAlbion.Formats.Ids;

namespace UAlbion.Game.Events;

/// <summary>
/// Uses up one piece of what somebody holds in this slot: ammunition, or a weapon that is thrown. The same things in the
/// backpack are taken first (MAIN.EXE 0x4f4da).
/// </summary>
[Event("consume_ammo")]
public class ConsumeAmmoEvent : GameEvent
{
    public ConsumeAmmoEvent(PartyMemberId memberId, ItemSlotId slotId)
    {
        MemberId = memberId;
        SlotId = slotId;
    }

    [EventPart("member")] public PartyMemberId MemberId { get; }
    [EventPart("slot")] public ItemSlotId SlotId { get; }
}
