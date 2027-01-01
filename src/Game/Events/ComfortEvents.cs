using System;
using System.Numerics;
using UAlbion.Api.Eventing;

namespace UAlbion.Game.Events;

/// <summary>Raised as long as the key is held: walking and waiting in scenes is faster (option)</summary>
[Event("fast_forward", "Speed up the running scene, as long as this event is repeated")]
public class FastForwardEvent : Event { }

/// <summary>Raised as long as the key is held: everything that can be used is marked on the 2D maps (option)</summary>
[Event("show_usable", "Mark everything that can be used, as long as this event is repeated")]
public class ShowUsableEvent : Event { }

/// <summary>This member of the party is acting in the fight now, or nobody (option)</summary>
public class CombatActorEvent(UAlbion.Formats.Ids.SheetId actor) : GameEvent, IVerboseEvent
{
    public UAlbion.Formats.Ids.SheetId Actor { get; } = actor;
}

[Event("toggle_light", "Option CompareLight: change between the new and the older light")]
public class ToggleLightEvent : Event { }

[Event("next_light_place", "Option CompareLight: go to the next place with difficult light")]
public class NextLightPlaceEvent : Event { }

[Event("answer_number", "Test tool: write a number into the open window for numbers and close it")]
public class AnswerNumberEvent(int value) : Event
{
    [EventPart("value")] public int Value { get; } = value;
}

[Event("notebook", "Open the notebook with the texts that were shown")]
public class ShowNotebookEvent : Event { }

/// <summary>A text was shown to the player, for the notebook</summary>
public class TextShownEvent(string text) : GameEvent, IVerboseEvent
{
    public string Text { get; } = text;
}

/// <summary>Walk to something that is too far away and use it then (option)</summary>
public class WalkToActionEvent(IEvent action, Func<Vector2> target, int reach) : GameEvent, IVerboseEvent
{
    public IEvent Action { get; } = action;
    public Func<Vector2> Target { get; } = target;
    public int Reach { get; } = reach;
}
