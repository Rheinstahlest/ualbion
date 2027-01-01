using UAlbion.Api.Eventing;

namespace UAlbion.Game.Events;

[Event("quick_save", "Save the game without a menu")]
public class QuickSaveEvent : GameEvent;

[Event("quick_load", "Load the game that was saved without a menu")]
public class QuickLoadEvent : GameEvent;

[Event("save_before_end", "The game is about to end: save what would be lost")]
public class SaveBeforeEndEvent : GameEvent;

/// <summary>Tells how saving the game went. Without an error it's on the disk.</summary>
public class GameSavedEvent(ushort id, string error) : GameEvent, IVerboseEvent
{
    public ushort Id { get; } = id;
    public string Error { get; } = error;
}
