using UAlbion.Core.Events;
using UAlbion.Formats.Ids;
using UAlbion.Game.Audio;
using UAlbion.Game.Events;

namespace UAlbion.Game;

/// <summary>
/// Plays the permanent background noise of a map. The song only contains notes that start the samples in the
/// wave library with the same number (MAIN.EXE fcn.00062765).
/// </summary>
public class AmbientSoundPlayer : GameComponent
{
    XmiSequence _sequence;
    float _ticks;

    public SongId SongId { get; }

    public AmbientSoundPlayer(SongId songId)
    {
        On<EngineUpdateEvent>(e => Tick(e.DeltaSeconds));
        SongId = songId;
    }

    protected override void Subscribed()
    {
        if (_sequence != null)
            return;

        var xmiBytes = Assets.LoadSong(SongId);
        if ((xmiBytes?.Length ?? 0) == 0)
            return;

        _sequence = new XmiSequence(xmiBytes);
        _sequence.NoteOn += (channel, instrument, note, velocity) => Raise(new WaveLibEvent(SongId, instrument, velocity, note, channel));
        _sequence.NoteOff += (channel, note) => Raise(new WaveLibEvent(SongId, 0, 0, note, channel));
        _sequence.VolumeChanged += (channel, volume) => Raise(new WaveLibVolumeEvent(channel, volume));
    }

    void Tick(float deltaSeconds)
    {
        if (_sequence == null)
            return;

        _ticks += deltaSeconds * XmiSequence.TicksPerSecond;
        if (_ticks > XmiSequence.TicksPerSecond)
            _ticks = 1; // Don't try to catch up after a long pause (e.g. while loading)

        for (; _ticks >= 1; _ticks--)
            _sequence.Tick();
    }
}
