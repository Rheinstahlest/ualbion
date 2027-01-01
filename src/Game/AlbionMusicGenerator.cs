using System;
using System.IO;
using System.Threading;
using ADLMidi.NET;
using UAlbion.Api;
using UAlbion.Config;
using UAlbion.Core;
using UAlbion.Core.Events;
using UAlbion.Formats.Ids;
using UAlbion.Game.Audio;

namespace UAlbion.Game;

public sealed class AlbionMusicGenerator : GameComponent, IAudioGenerator, IDisposable
{
    const int SamplingRate = 44100; // See IAudioGenerator
    readonly Lock _syncRoot = new(); // The buffers are filled by another thread
    MidiPlayer _player;
    RecordedSong _recording;
    bool _useRecording;

    public SongId SongId { get; }

    public AlbionMusicGenerator(SongId songId)
    {
        SongId = songId;
        On<EngineUpdateEvent>(_ =>
        {
            if (_useRecording == ReadVar(V.Game.Ui.RealInstruments))
                return;

            lock (_syncRoot) // The option was changed, begin the song again with the other instruments
            {
                Close();
                Open();
            }
        });
    }

    protected override void Subscribed()
    {
        lock (_syncRoot)
            if (_player == null && _recording == null)
                Open();
    }

    protected override void Unsubscribed()
    {
        lock (_syncRoot)
            Close();
    }

    public void Dispose()
    {
        lock (_syncRoot)
            Close();
    }

    void Open()
    {
        _useRecording = ReadVar(V.Game.Ui.RealInstruments);
        if (_useRecording && OpenRecording())
            return;

        // Without a rate it is 49716 Hz. Played with 44100 Hz the music was 11 % too slow and two semitones too low
        try { _player = AdlMidi.Init(SamplingRate); }
        catch (DllNotFoundException e) { Error($"DLL not found: {e.Message}"); }

        if (_player == null)
            return;

        var xmiBytes = Assets.LoadSong(SongId);
        if ((xmiBytes?.Length ?? 0) == 0)
            return;

        var soundBanks = Assets.LoadSoundBanks();
        if (soundBanks is not GlobalTimbreLibrary timbreLibrary)
        {
            Error("AlbionMusicGenerator: Could not load sound banks");
            return;
        }

        var wopl = new WoplFile(timbreLibrary);
        var woplBytes = wopl.GetRawWoplBytes(ApiUtil.Assert);

        _player.OpenBankData(woplBytes);
        _player.OpenData(xmiBytes);
        _player.SetLoopEnabled(true);
    }

    // The background noises have no recording, they always come from the original
    bool OpenRecording()
    {
        var path = Resolve<IPathResolver>().ResolvePath($"$(MODS)/RealMusic/{SongId.Id:D2}.uam");
        if (!File.Exists(path))
            return false;

        try
        {
            _recording = new RecordedSong(path);
            Info($"Playing {path}");
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            Error($"Could not play {path}: {e.Message}");
            return false;
        }
    }

    void Close()
    {
        _player?.Close();
        _player = null;
        _recording?.Dispose();
        _recording = null;
    }

    public int FillBuffer(Span<short> buffer)
    {
        lock (_syncRoot)
        {
            if (_recording != null)
                return _recording.FillBuffer(buffer);
            if (_player != null)
                return _player.Play(buffer);
        }

        buffer.Clear();
        return 0;
    }
}
