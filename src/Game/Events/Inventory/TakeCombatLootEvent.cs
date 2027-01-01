using UAlbion.Api.Eventing;

namespace UAlbion.Game.Events.Inventory;

[Event("inv:take_loot", "Take everything that was left behind after a fight")]
public class TakeCombatLootEvent : GameEvent { }
