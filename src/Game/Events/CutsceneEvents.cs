using UAlbion.Api.Eventing;

namespace UAlbion.Game.Events;

/// <summary>Raised when the first script starts and when the last running script has finished.</summary>
[Event("script_running")]
public class ScriptRunningEvent : GameEvent, IVerboseEvent
{
    public ScriptRunningEvent(bool isRunning) => IsRunning = isRunning;
    [EventPart("running")] public bool IsRunning { get; }
}

/// <summary>Moves the camera to a point on the map (in map pixels) within the given time.</summary>
[Event("camera_glide")]
public class CameraGlideEvent : GameEvent, IVerboseEvent
{
    public CameraGlideEvent(float x, float y, float seconds) { X = x; Y = y; Seconds = seconds; }
    [EventPart("x")] public float X { get; }
    [EventPart("y")] public float Y { get; }
    [EventPart("seconds")] public float Seconds { get; }
}

/// <summary>Raised when the player presses any key or mouse button (used by "pause 0").</summary>
[Event("any_input")]
public class AnyInputEvent : GameEvent, IVerboseEvent
{
    public AnyInputEvent(bool isMouse) => IsMouse = isMouse;
    [EventPart("mouse")] public bool IsMouse { get; }
}

/// <summary>A picture covers the map, so nothing that belongs to the map (clock, compass, monster eye) is visible.</summary>
[Event("cover_map")]
public class CoverMapEvent : GameEvent, IVerboseEvent
{
    public CoverMapEvent(bool isCovered) => IsCovered = isCovered;
    [EventPart("covered")] public bool IsCovered { get; }
}

/// <summary>Hides the status bar while a cutscene covers the whole screen.</summary>
[Event("hide_status_bar")]
public class HideStatusBarEvent : GameEvent, IVerboseEvent
{
    public HideStatusBarEvent(bool isHidden) => IsHidden = isHidden;
    [EventPart("hidden")] public bool IsHidden { get; }
}
