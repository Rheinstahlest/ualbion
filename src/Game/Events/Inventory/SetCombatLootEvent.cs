using System.Collections.Generic;
using UAlbion.Api.Eventing;
using UAlbion.Formats.Assets.Inv;

namespace UAlbion.Game.Events.Inventory;

/// <summary>
/// Puts the booty of a fight into the inventory of the type CombatLoot. If there are more items than places then the rest
/// moves up as soon as something is taken.
/// </summary>
public class SetCombatLootEvent : GameEvent, IVerboseEvent
{
    public SetCombatLootEvent(IReadOnlyList<ItemSlot> items, int gold, int rations)
    {
        Items = items;
        Gold = gold;
        Rations = rations;
    }

    public IReadOnlyList<ItemSlot> Items { get; }
    public int Gold { get; }
    public int Rations { get; }
}
