using System.Collections.Generic;
using UAlbion.Api.Eventing;
using UAlbion.Formats.Assets.Inv;

namespace UAlbion.Game.Events;

/// <summary>
/// Raised at combat victory with the accumulated loot (dead monsters' equipment +
/// backpack + gold + rations — MAIN.EXE fcn.0004e124). The InventoryScreenManager opens the
/// "Items left behind" screen, and the event is finished when that is closed.
/// </summary>
public class ShowBattleLootEvent : GameEvent
{
    public ShowBattleLootEvent(IReadOnlyList<ItemSlot> items, int gold, int rations)
    {
        Items = items;
        Gold = gold;
        Rations = rations;
    }

    public IReadOnlyList<ItemSlot> Items { get; }
    public int Gold { get; }
    public int Rations { get; }
}
