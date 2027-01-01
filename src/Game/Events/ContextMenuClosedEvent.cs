using UAlbion.Api.Eventing;

namespace UAlbion.Game.Events;

[Event("context_menu_closed", "Raised when a context menu has been closed and the chosen action has been carried out")]
public class ContextMenuClosedEvent : GameEvent { }
