using UAlbion.Api.Eventing;
using UAlbion.Formats.Ids;

namespace UAlbion.Game.Events;

/// <summary>
/// Play a music track directly. (The numbers used by maps and by the "song" script command aren't tracks,
/// they select a pair of music and background noise - see <see cref="Audio.MapMusic"/>)
/// </summary>
[Event("play_track", "Play a music track directly")]
public class PlayTrackEvent : GameEvent
{
    public PlayTrackEvent(SongId songId) => SongId = songId;
    [EventPart("song")] public SongId SongId { get; }
}

/// <summary>Return to the music and background noise of the current map, e.g. after a fight.</summary>
[Event("resume_map_music", "Return to the music and background noise of the current map")]
public class ResumeMapMusicEvent : GameEvent { }

/// <summary>Diagnostic: write all currently playing sounds to the log.</summary>
[Event("list_sounds", "Write all currently playing sounds to the log")]
public class ListSoundsEvent : GameEvent { }

/// <summary>Silence everything while the main menu is open during a game, and continue afterwards.</summary>
[Event("pause_audio", "Pause or continue music and sounds")]
public class PauseAudioEvent : GameEvent
{
    public PauseAudioEvent(bool isPaused) => IsPaused = isPaused;
    [EventPart("paused")] public bool IsPaused { get; }
}

/// <summary>Stop all sound effects, but leave the music and the background noise running.</summary>
[Event("stop_sounds", "Stop all sound effects, but not the music")]
public class StopSoundsEvent : GameEvent { }
