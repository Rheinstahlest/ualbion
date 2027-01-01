using UAlbion.Formats.Ids;
using UAlbion.Formats.MapEvents;
using UAlbion.Formats.ScriptEvents;
using UAlbion.Game.Events;

namespace UAlbion.Game.Audio;

/// <summary>
/// The music number of a map (also used by the "song" script command and by sound events of type 0) is not
/// the number of a track. It selects a row of a table in the original program, which holds a music track and
/// a second, permanently running track with the background noise of the place (engine hum, wind, birds,
/// murmur of voices...).
/// Source: MAIN.EXE fcn.00012764, tables at 0x11749 (music) and 0x117c1 (background noise).
/// </summary>
public sealed class MapMusic : GameComponent
{
    static readonly (byte Song, byte Ambient)[] Table =
    [
        /*  0 */ (0, 0), (1, 15), (2, 6), (3, 34), (4, 5), (0, 0), (0, 0), (0, 0), (0, 0), (0, 0),
        /* 10 */ (0, 0), (0, 0), (0, 0), (0, 0), (0, 0), (0, 0), (0, 0), (17, 7), (18, 14), (19, 31),
        /* 20 */ (20, 5), (0, 0), (0, 0), (4, 22), (24, 31), (25, 8), (0, 0), (27, 11), (0, 0), (0, 0),
        /* 30 */ (0, 0), (0, 0), (0, 0), (0, 0), (0, 0), (35, 21), (0, 0), (37, 15), (38, 34), (18, 14),
        /* 40 */ (40, 36), (41, 10), (42, 12), (3, 9), (38, 9), (41, 13), (41, 16), (20, 22), (41, 28), (37, 29),
        /* 50 */ (1, 29), (24, 32), (19, 32), (24, 33), (39, 5), (23, 12), (43, 0), (44, 0), (45, 0), (0, 0),
    ];

    int _current; // The number that applies to the current map

    public MapMusic()
    {
        On<MapInitEvent>(_ => OnMapLoaded());
        On<SongEvent>(e => Play(e.SongId.Id));
        On<SoundEvent>(e =>
        {
            // Type 0 changes the music instead of playing a sound, 255 = back to the music of the map.
            if (e.Mode != SoundMode.Silent)
                return;

            if (e.SoundId.Id != 255)
                _current = e.SoundId.Id;
            Play(_current);
        });
        On<ResumeMapMusicEvent>(_ => Play(_current));
        On<SoundFxOffEvent>(_ => Raise(new StopSoundsEvent()));
    }

    void OnMapLoaded() // Maps without a number keep whatever is playing
    {
        _current = TryResolve<IMapManager>()?.Current?.MapData?.SongId.Id ?? 0;
        Play(_current);
    }

    void Play(int number)
    {
        if (number <= 0 || number >= Table.Length)
            return; // No change

        var (song, ambient) = Table[number];
        Raise(new PlayTrackEvent(ToSong(song)));
        Raise(new AmbientEvent(ToSong(ambient)));
    }

    static SongId ToSong(byte id) => id == 0 ? SongId.None : SongId.From((Base.Song)id);
}
