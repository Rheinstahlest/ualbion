using UAlbion.Api.Eventing;
using UAlbion.Formats.Ids;

namespace UAlbion.Game.Events;

/// <summary>
/// Start (or no-op if already running) a keyed, positional ambient sample — the handle-based
/// voice control the original tracks in NpcState.ActiveSfx (RE 6 fcn.0004356a/fcn.00062f60).
/// Key uniquely identifies the voice (e.g. npcIndex*4 + slot) so it can be stopped/moved later.
/// Position is in TILE coordinates (the audio backend scales by the map's tile size, like
/// the normal positional sound path). Voices with a restart chance persist until
/// stopped; the others play once and are not tracked.
/// </summary>
public class StartAmbientLoopEvent : GameEvent
{
    public StartAmbientLoopEvent(int key, SampleId sample, float volume, int restartChance, int sampleRate, float tileX, float tileY)
    {
        Key = key;
        Sample = sample;
        Volume = volume;
        RestartChance = restartChance;
        SampleRate = sampleRate;
        TileX = tileX;
        TileY = tileY;
    }

    public int Key { get; }
    public SampleId Sample { get; }
    public float Volume { get; }     // 0..1
    public int RestartChance { get; } // 0 = play once, 100 = endless loop, otherwise restarted at random intervals
    public int SampleRate { get; }   // Playback speed in Hz (original default: 11000)
    public float TileX { get; }
    public float TileY { get; }
}

/// <summary>Stop a keyed ambient voice started by <see cref="StartAmbientLoopEvent"/> (no-op if absent).</summary>
public class StopAmbientLoopEvent : GameEvent
{
    public StopAmbientLoopEvent(int key) => Key = key;
    public int Key { get; }
}

/// <summary>Reposition a live keyed ambient voice (the original refreshes voice position each NPC tick).</summary>
public class MoveAmbientLoopEvent : GameEvent
{
    public MoveAmbientLoopEvent(int key, float tileX, float tileY)
    {
        Key = key;
        TileX = tileX;
        TileY = tileY;
    }

    public int Key { get; }
    public float TileX { get; }
    public float TileY { get; }
}
