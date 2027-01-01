using UAlbion.Api.Eventing;

namespace UAlbion.Game.Events.Inventory;

[Event("inv:stow_item_in_hand", "Put the item in the hand back to its old place, or into the backpack if that is occupied by now")]
public class InventoryStowItemInHandEvent : GameEvent { }
