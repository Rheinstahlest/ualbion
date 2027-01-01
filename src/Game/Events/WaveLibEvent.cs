using UAlbion.Api.Eventing;
using UAlbion.Formats.Ids;

namespace UAlbion.Game.Events;

[Event("wavelib")]
public class WaveLibEvent : GameEvent, IVerboseEvent
{
    public WaveLibEvent(SongId songId, int instrument, int velocity, int note, int channel = 0)
    {
        SongId = songId;
        Instrument = instrument;
        Velocity = velocity;
        Note = note;
        Channel = channel;
    }

    [EventPart("song")] public SongId SongId { get; }
    [EventPart("instrument")] public int Instrument { get; }
    [EventPart("velocity")] public int Velocity { get; } // 1..127, 0 = the note ends
    [EventPart("note")] public int Note { get; }
    [EventPart("channel", true, 0)] public int Channel { get; }
}

[Event("wavelib_volume")]
public class WaveLibVolumeEvent : GameEvent, IVerboseEvent
{
    public WaveLibVolumeEvent(int channel, int volume)
    {
        Channel = channel;
        Volume = volume;
    }

    [EventPart("channel")] public int Channel { get; }
    [EventPart("volume")] public int Volume { get; } // 0..127
}
