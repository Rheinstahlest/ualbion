using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;
using Silk.NET.OpenAL;
using UAlbion.Api.Eventing;
using UAlbion.Config;
using UAlbion.Config.Properties;
using UAlbion.Core.Events;
using UAlbion.Core.Veldrid.Audio;
using UAlbion.Core.Visual;
using UAlbion.Formats.Assets;
using UAlbion.Formats.Assets.Maps;
using UAlbion.Formats.Ids;
using UAlbion.Formats.MapEvents;
using UAlbion.Formats.ScriptEvents;
using UAlbion.Game.Events;

namespace UAlbion.Game.Veldrid.Audio;

public sealed class AudioManager : GameServiceComponent<IAudioManager>, IAudioManager, IDisposable
{
    // A sound with a fixed place on the map
    sealed class Voice
    {
        public SimpleAudioSource Source;
        public object Id;
        public float BaseVolume;
        public float TileX;
        public float TileY;
        public int RestartChance; // 0 = once, >= 100 = endless, otherwise it gets repeated at random intervals
        public bool IsLocal; // false = same volume everywhere
    }

    // A note of the background noise track
    sealed record WaveVoice(SimpleAudioSource Source, int Channel, int Note, float BaseVolume);

    // Values of the original (MAIN.EXE fcn.000638d5): the volume falls off linearly down to zero at this distance.
    const float HearingRange2D = 20; // tiles
    const float HearingRange3D = 12;
    const float MaxVolume = 127;
    const int DefaultVolume = 100;
    const int MaxWaveVoices = 4;
    const int PercussionChannel = 9;
    const int BackgroundInstrument = 120; // The wind or murmur that runs all the time, the other instruments are single noises
    const double RestartCheckSeconds = 0.35; // How often it gets decided whether a random sound is repeated
    const int DefaultSampleRate = 11025;
    public static readonly AssetIdAssetProperty<WaveLibraryId> WaveLibProperty = new("WaveLib", WaveLibraryId.None, x => x);

    readonly bool _standalone;
    readonly Dictionary<SampleId, AudioBuffer> _sampleCache = [];
    readonly Dictionary<(SongId, int), AudioBuffer> _waveLibCache = [];
    readonly List<Voice> _voices = [];
    readonly Dictionary<int, Voice> _keyedVoices = []; // The voices belonging to NPCs, also contained in _voices
    readonly List<WaveVoice> _waveVoices = [];
    readonly int[] _waveChannelVolumes = Enumerable.Repeat(127, 16).ToArray();
    readonly Random _random = new();
    readonly ManualResetEvent _doneEvent = new(false);
    readonly AudioDevice _device;
    Task _thread;
    readonly Lock _syncRoot = new();

    StreamingAudioSource _music;
    AlbionMusicGenerator _musicGenerator;
    AmbientSoundPlayer _ambientPlayer;
    double _restartTimer;
    bool _reportedError;
    bool _isQuiet; // The window is in the background
    // Master gains from the options sliders (0..127 in the original's units). Applied as a
    // multiplier on every source at creation, live-rescaled on slider change.
    float _musicGain = 1.0f;
    float _fxGain = 1.0f;

    public AudioManager(bool standalone)
    {
        On<SoundEvent>(Play);
        On<SoundEffectEvent>(Play);
        On<WaveLibEvent>(PlayWaveLib);
        On<WaveLibVolumeEvent>(SetWaveChannelVolume);
        On<PlayTrackEvent>(e => PlayMusic(e.SongId));
        On<AmbientEvent>(e => PlayAmbient(e.SongId));
        On<StartAmbientLoopEvent>(StartAmbientLoop);
        On<StopAmbientLoopEvent>(e => StopAmbientLoop(e.Key));
        On<MoveAmbientLoopEvent>(MoveAmbientLoop);
        On<StopSoundsEvent>(_ => { lock (_syncRoot) StopVoices(); });
        On<MuteEvent>(_ => StopAll());
        On<PauseAudioEvent>(e => Try(() => SetPaused(e.IsPaused)));
        On<ListSoundsEvent>(_ =>
        {
            foreach (var line in ActiveSounds)
                Info(line);
        });
        On<UAlbion.Core.Veldrid.Events.FocusLostEvent>(_ =>
        {
            if (!ReadVar(V.Game.Ui.QuietInBackground))
                return;
            _isQuiet = true;
            Try(() => SetPaused(true));
        });
        On<UAlbion.Core.Veldrid.Events.FocusGainedEvent>(_ =>
        {
            if (!_isQuiet)
                return;
            _isQuiet = false;
            Try(() => SetPaused(false));
        });
        On<QuitEvent>(_ => _doneEvent.Set());
        On<SetMusicVolumeEvent>(e => SetMusicGain(e.Value / 127.0f));
        On<SetFxVolumeEvent>(e => SetFxGain(e.Value / 127.0f));

        _standalone = standalone;
        _device = new AudioDevice();
        _device.DistanceModel = DistanceModel.None;
    }

    void SetMusicGain(float gain)
    {
        _musicGain = Math.Clamp(gain, 0f, 1f);
        lock (_syncRoot)
        {
            if (_music != null)
                _music.Volume = _musicGain;
        }
    }

    void SetFxGain(float gain)
    {
        _fxGain = Math.Clamp(gain, 0f, 1f);
        lock (_syncRoot)
        {
            foreach (var voice in _voices)
                UpdateVoice(voice);
            foreach (var voice in _waveVoices)
                voice.Source.Volume = GetWaveVolume(voice);
        }
    }

    protected override void Subscribed()
    {
        // Pick up the persisted slider values (SettingsManager stores them; nothing applied
        // them to the mixer before — the sliders were dead ends).
        _musicGain = Math.Clamp(ReadVar(V.User.Audio.MusicVolume) / 127.0f, 0f, 1f);
        _fxGain = Math.Clamp(ReadVar(V.User.Audio.FxVolume) / 127.0f, 0f, 1f);

        _doneEvent.Reset();
        _thread = Task.Run(AudioThread);
        base.Subscribed();
    }

    protected override void Unsubscribed()
    {
        _doneEvent.Set();
        base.Unsubscribed();
    }

    AudioBuffer GetBuffer(SampleId id)
    {
        lock (_syncRoot)
        {
            if (_sampleCache.TryGetValue(id, out var buffer))
                return buffer;

            ISample sample = Assets.LoadSample(id);
            if (sample == null)
            {
                Error($"Could not load audio sample {id.Id}: {id}");
                _sampleCache[id] = null;
                return null;
            }

            var sampleRate = sample.SampleRate == -1 ? DefaultSampleRate : sample.SampleRate;
            buffer = _device.CreateBuffer(sample.Samples, sampleRate);
            _sampleCache[id] = buffer;
            return buffer;
        }
    }

    // Every problem of the sound card ends here: a missing sound is no reason to lose all the others.
    void Try(Action action)
    {
        try
        {
            lock (_syncRoot)
                action();
        }
        catch (AudioException e)
        {
            if (!_reportedError)
                Error($"Audio error: {e.Message}");
            _reportedError = true;
        }
    }

    AudioBuffer GetBuffer(SongId songId, int instrument)
    {
        var key = (songId, instrument);
        lock (_syncRoot)
        {
            if (_waveLibCache.TryGetValue(key, out AudioBuffer buffer))
                return buffer;
            var songInfo = Assets.GetAssetInfo(songId);
            var waveLibId = songInfo?.GetProperty(WaveLibProperty) ?? WaveLibraryId.None;
            if (waveLibId.IsNone) // In the original the wave library always has the same number as the song
                waveLibId = WaveLibraryId.From((Base.WaveLibrary)songId.Id);

            var waveLibrary = Assets.LoadWaveLib(waveLibId)?[instrument];
            if (waveLibrary == null)
            {
                Error($"Could not load audio sample {key}");
                _waveLibCache[key] = null;
                return null;
            }

            var sampleRate = waveLibrary.SampleRate == -1 ? DefaultSampleRate : waveLibrary.SampleRate;
            buffer = _device.CreateBuffer(waveLibrary.Samples, sampleRate);
            _waveLibCache[key] = buffer;
            return buffer;
        }
    }

    void PlayWaveLib(WaveLibEvent e) => Try(() =>
    {
        if (e.Velocity == 0) // The note ends. Percussion instruments are always played to the end.
        {
            if (e.Channel == PercussionChannel)
                return;

            for (int i = _waveVoices.Count - 1; i >= 0; i--)
                if (_waveVoices[i].Channel == e.Channel && _waveVoices[i].Note == e.Note)
                    StopWaveVoice(i);

            return;
        }

        var buffer = GetBuffer(e.SongId, e.Instrument);
        if (buffer == null)
            return;

        if (_waveVoices.Count >= MaxWaveVoices)
            StopWaveVoice(0);

        var source = _device.CreateSource(buffer);
        float baseVolume = Math.Min(e.Velocity, MaxVolume) / MaxVolume * GetAnimalVolume(e.Instrument);
        source.SourceRelative = true;

        int rootKey = GetRootKey(e.SongId, e.Instrument);
        if (e.Channel != PercussionChannel && rootKey > 0 && rootKey != e.Note)
            source.Pitch = Math.Clamp(MathF.Pow(2, (e.Note - rootKey) / 12.0f), 0.1f, 8.0f);

        var voice = new WaveVoice(source, e.Channel, e.Note, baseVolume);
        source.Volume = GetWaveVolume(voice);
        source.Play();
        _waveVoices.Add(voice);
    });

    void SetWaveChannelVolume(WaveLibVolumeEvent e) => Try(() =>
    {
        _waveChannelVolumes[e.Channel & 0xf] = e.Volume;
        foreach (var voice in _waveVoices)
            if (voice.Channel == e.Channel)
                voice.Source.Volume = GetWaveVolume(voice);
    });

    float GetWaveVolume(WaveVoice voice) => voice.BaseVolume * _waveChannelVolumes[voice.Channel & 0xf] / MaxVolume * _fxGain;

    // Optional, the original plays the animals of the background noise at full volume everywhere.
    float GetAnimalVolume(int instrument)
    {
        if (instrument == BackgroundInstrument || !ReadVar(V.Game.Ui.QuietAnimals))
            return 1;

        var map = TryResolve<IMapManager>()?.Current?.MapData;
        if (map == null || (map.Flags & MapFlags.TorontoAutomap) != 0) // There are only machines on the Toronto
            return 1;

        bool isOutside = map.LightingMode == MapLightingMode.DayNightCycle;
        if (map.MapType == MapType.ThreeD)
            return isOutside ? 0.5f : 1; // Leave the noises of the dungeons alone

        return isOutside ? 0.7f : 0.3f;
    }

    int GetRootKey(SongId songId, int instrument)
        => Assets.LoadWaveLib(WaveLibraryId.From((Base.WaveLibrary)songId.Id))?[instrument] is WaveLibSample sample
            ? sample.Type
            : 0;

    void StopWaveVoice(int index)
    {
        var voice = _waveVoices[index];
        _waveVoices.RemoveAt(index);
        voice.Source.Stop();
        voice.Source.Dispose();
    }

    void Play(ISoundEvent e)
    {
        if (e.Mode == SoundMode.Silent) // Changes the music, see MapMusic
            return;

        var source = (Context as EventContext)?.Source;
        bool isLocal = e.Mode == SoundMode.LocalLoop && source?.AssetId.Type == AssetType.Map;
        float x = source?.X + 0.5f ?? 0;
        float y = source?.Y + 0.5f ?? 0;

        if (e.SoundId.IsNone) // A local sound without a sample switches off the sounds at this place
        {
            if (isLocal)
                Try(() => StopVoices(v => v.IsLocal && Math.Abs(v.TileX - x) < 0.1f && Math.Abs(v.TileY - y) < 0.1f));
            return;
        }

        float volume = e.Volume == 0 ? DefaultVolume : e.Volume;
        if (!isLocal && e.RestartProbability > 0) // Here it's a random variation
            volume += (_random.NextSingle() - 0.5f) * e.RestartProbability;

        AddVoice(e.SoundId, new Voice
        {
            Id = e.SoundId,
            BaseVolume = Math.Clamp(volume / MaxVolume, 0, 1),
            TileX = x,
            TileY = y,
            RestartChance = isLocal ? e.RestartProbability : 0,
            IsLocal = isLocal
        }, e.FrequencyOverride);
    }

    Voice AddVoice(SampleId sampleId, Voice voice, int sampleRate)
    {
        Voice result = null;
        Try(() =>
        {
            var buffer = GetBuffer(sampleId);
            if (buffer == null)
                return;

            voice.Source = _device.CreateSource(buffer);
            voice.Source.SourceRelative = true; // Volume and direction are calculated in UpdateVoice
            voice.Source.Looping = voice.RestartChance >= 100;
            if (sampleRate != 0)
                voice.Source.Pitch = Math.Clamp(sampleRate, 1000, 44100) / (float)buffer.SamplingRate;

            _voices.Add(voice);
            UpdateVoice(voice);
            voice.Source.Play();
            result = voice;
        });
        return result;
    }

    // --- Sounds of the NPCs, identified by a key ---

    void StartAmbientLoop(StartAmbientLoopEvent e)
    {
        lock (_syncRoot)
            if (e.RestartChance > 0 && _keyedVoices.ContainsKey(e.Key))
                return; // already running — do not restart (matches the original)

        var voice = AddVoice(e.Sample, new Voice
        {
            Id = $"npc{e.Key}:{e.Sample}",
            BaseVolume = Math.Clamp(e.Volume * 100 / MaxVolume, 0, 1),
            TileX = e.TileX + 0.5f,
            TileY = e.TileY + 0.5f,
            RestartChance = e.RestartChance,
            IsLocal = true
        }, e.SampleRate);

        if (voice != null && e.RestartChance > 0)
            lock (_syncRoot)
                _keyedVoices[e.Key] = voice;
    }

    void StopAmbientLoop(int key) => Try(() =>
    {
        if (_keyedVoices.TryGetValue(key, out var voice))
            StopVoices(x => x == voice);
    });

    void MoveAmbientLoop(MoveAmbientLoopEvent e)
    {
        lock (_syncRoot)
        {
            if (!_keyedVoices.TryGetValue(e.Key, out var voice))
                return;

            voice.TileX = e.TileX + 0.5f;
            voice.TileY = e.TileY + 0.5f;
        }
    }

    void StopVoices(Func<Voice, bool> predicate = null)
    {
        for (int i = _voices.Count - 1; i >= 0; i--)
        {
            var voice = _voices[i];
            if (predicate != null && !predicate(voice))
                continue;

            _voices.RemoveAt(i);
            foreach (var key in _keyedVoices.Where(x => x.Value == voice).Select(x => x.Key).ToList())
                _keyedVoices.Remove(key);

            voice.Source.Stop();
            voice.Source.Dispose();
        }
    }

    // Volume and stereo position, just like the original calculates them
    void UpdateVoice(Voice voice)
    {
        if (!voice.IsLocal)
        {
            voice.Source.Volume = voice.BaseVolume * _fxGain;
            return;
        }

        float dx = voice.TileX - _listenerX;
        float dy = voice.TileY - _listenerY;
        float distance = MathF.Sqrt(dx * dx + dy * dy) / _hearingRange;
        voice.Source.Volume = voice.BaseVolume * _fxGain * Math.Max(0, 1 - distance);

        // Component to the right of the viewing direction. The balance reaches its maximum at half of the range.
        float right = (dx * MathF.Cos(_listenerYaw) - dy * MathF.Sin(_listenerYaw)) / _hearingRange;
        float pan = Math.Clamp(right * 2, -1, 1);
        voice.Source.Position = new Vector3(pan, 0, -MathF.Sqrt(1 - pan * pan));
    }

    void PlayMusic(SongId songId)
    {
        if (_musicGenerator?.SongId == songId)
            return;

        Try(() =>
        {
            StopMusic();
            if (songId.IsNone)
                return;

            _musicGenerator = AttachChild(new AlbionMusicGenerator(songId));

            _music = _device.CreateStreamingSource(_musicGenerator);
            _music.Volume = _musicGain;
            _music.Looping = false; // Looping is the responsibility of the generator
            _music.SourceRelative = true;
            _music.Position = Vector3.Zero;

            _music.Play();
        });
    }

    void PlayAmbient(SongId songId)
    {
        if (_ambientPlayer != null && _ambientPlayer.SongId == songId)
            return;

        Try(() =>
        {
            StopAmbient();
            if (songId.IsNone) // AmbientEvent(None) = stop the bed (combat entry, game over)
                return;
            _ambientPlayer = AttachChild(new AmbientSoundPlayer(songId));
        });
    }

    void StopAmbient()
    {
        if (_ambientPlayer == null)
            return;

        Info($"Stopping ambient playback ({_ambientPlayer.SongId})");
        _ambientPlayer.Remove();
        _ambientPlayer = null;
        while (_waveVoices.Count > 0)
            StopWaveVoice(_waveVoices.Count - 1);
        Array.Fill(_waveChannelVolumes, 127);
    }

    void StopMusic()
    {
        if (_music == null)
            return;

        Info($"Stopping music playback of {_musicGenerator.SongId}");
        _music.Stop();
        _music.Dispose();
        _musicGenerator.Remove();
        _music = null;
        _musicGenerator = null;
    }

    void StopAll()
    {
        lock (_syncRoot)
        {
            StopAmbient();
            StopMusic();
            StopVoices();

            foreach (var sample in _sampleCache.Values)
                sample?.Dispose();
            _sampleCache.Clear();
        }
    }

    void AudioThread()
    {
        float interval = ReadVar(V.Game.Audio.PollIntervalSeconds);
        while (!_doneEvent.WaitOne((int)(interval * 1000)))
        {
            if (_standalone)
                Raise(BeginFrameEvent.Instance);

            try
            {
                UpdateListener();
                Try(() => UpdateSounds(interval));
            }
#pragma warning disable CA1031 // Without this thread there is neither music nor sound, so it has to survive everything
            catch (Exception e)
#pragma warning restore CA1031
            {
                if (!_reportedError)
                    Error($"Audio error: {e}");
                _reportedError = true;
            }
        }

        Try(StopAll);
    }

    bool _isPaused;
    void SetPaused(bool isPaused)
    {
        if (_isPaused == isPaused)
            return;

        _isPaused = isPaused;
        if (_ambientPlayer != null)
            _ambientPlayer.IsActive = !isPaused;

        foreach (var source in _voices.Select(x => x.Source).Concat(_waveVoices.Select(x => x.Source)))
        {
            if (isPaused && source.State == SourceState.Playing)
                source.Pause();
            else if (!isPaused && source.State == SourceState.Paused)
                source.Play();
        }

        if (isPaused) _music?.Pause();
        else _music?.Play();
    }

    void UpdateSounds(float interval)
    {
        if (_isPaused)
            return;

        // The music comes first: whatever happens to a sound effect, it has to be supplied with data.
        _music?.CycleBuffers();

        _restartTimer += interval;
        bool restartCheck = _restartTimer >= RestartCheckSeconds;
        if (restartCheck)
            _restartTimer = 0;

        for (int i = _voices.Count - 1; i >= 0; i--)
        {
            var voice = _voices[i];
            UpdateVoice(voice);
            if (voice.Source.Looping || voice.Source.State != SourceState.Stopped)
                continue;

            if (voice.RestartChance == 0)
                StopVoices(x => x == voice);
            else if (restartCheck && _random.Next(100) <= voice.RestartChance)
                voice.Source.Play();
        }

        for (int i = _waveVoices.Count - 1; i >= 0; i--)
            if (_waveVoices[i].Source.State == SourceState.Stopped)
                StopWaveVoice(i);
    }

    float _listenerX;
    float _listenerY;
    float _listenerYaw; // Positive = to the left, 0 = north
    float _hearingRange = HearingRange2D;

    void UpdateListener() // In tiles
    {
        // #59: only track the listener while a WORLD scene is active. Opening the inventory/menu/combat
        // flips the active scene (and ICameraProvider.Camera with it). Freeze the listener otherwise so
        // that the sounds keep their relative position.
        var sceneId = TryResolve<UAlbion.Game.State.ISceneManager>()?.ActiveSceneId;
        var map = TryResolve<IMapManager>()?.Current;
        if (map == null)
            return;

        if (sceneId is UAlbion.Game.Scenes.SceneId.World3D)
        {
            // In 3D the camera IS the player's head, so it's the correct listener.
            if (TryResolve<ICameraProvider>()?.Camera is not { } camera)
                return;

            _listenerX = camera.Position.X / map.TileSize.X;
            _listenerY = camera.Position.Z / map.TileSize.Z;
            _listenerYaw = camera.Yaw;
            _hearingRange = HearingRange3D;
        }
        else if (sceneId is UAlbion.Game.Scenes.SceneId.World2D)
        {
            // #60: in 2D the camera looks straight down from a fixed height, so the party is the listener
            if (TryResolve<UAlbion.Game.State.IParty>()?.Leader is not { } leader)
                return;

            var position = leader.GetPosition();
            _listenerX = position.X + 0.5f;
            _listenerY = position.Y + 0.5f;
            _listenerYaw = 0;
            _hearingRange = HearingRange2D;
        }
    }

    public IList<string> ActiveSounds
    {
        get
        {
            lock (_syncRoot)
            {
                return _voices
                    .Select(x => $"{x.Id} ({x.TileX}, {x.TileY}) restart {x.RestartChance} {x.Source.State} volume {x.Source.Volume:F2} of {x.BaseVolume:F2} pitch {x.Source.Pitch:F2}")
                    .Concat(_waveVoices.Select(x => $"background noise {x.Channel}/{x.Note} {x.Source.State} volume {x.Source.Volume:F2} pitch {x.Source.Pitch:F2}"))
                    .Append($"music {_musicGenerator?.SongId} {_music?.State} / background noise {_ambientPlayer?.SongId}")
                    .ToList();
            }
        }
    }

    public void Dispose()
    {
        // The thread must not use the device any more when it is closed, otherwise the game crashes on exit
        _doneEvent.Set();
        if (_thread != null && !_thread.Wait(2000))
            return;

        _doneEvent.Dispose();
        _music?.Dispose();
        _device.Dispose();
    }
}
