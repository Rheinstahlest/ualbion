using System.Collections.Generic;
using UAlbion.Api.Eventing;
using UAlbion.Core;
using UAlbion.Core.Events;
using UAlbion.Formats.ScriptEvents;
using UAlbion.Game.Events;
using UAlbion.Game.Scenes;
using UAlbion.Game.State;

namespace UAlbion.Game;

public class GameClock : ServiceComponent<IClock>, IClock
{
    // An hour lasts about 20 seconds on the 2D maps, but 128 seconds in the 3D maps of the original: there a clock tick
    // (1/48 hour) takes 1600 units at 10 units per 1/60 second (MAIN.EXE 0x19bf6 and 0x438b4).
    const float SpeedFactor3D = 28.125f / 180.0f;

    readonly List<(AlbionTaskCore Task, float ExpiryTimeSeconds)> _activeTimers = [];
    readonly SetTimeEvent _setTimeEvent = new();
    readonly CycleCacheEvent _cycleCacheEvent = new();
    readonly FastClockEvent _fastClockEvent = new(1);

    AlbionTaskCore _currentUpdate;
    double _elapsedTimeThisGameFrame;
    int _ticksRemaining;
    int _stoppedFrames;
    int _totalFastTicks;
    float _stoppedMs;
    bool _isRunning;
    bool _startInWorld;
    float _fastSeconds; // How long the key for fast scenes still counts as held
    const float FastFactor = 4;

    public GameClock()
    {
        On<StartClockEvent>(_ =>
        {
            if (IsPausedScene())
            {
                _startInWorld = true; // E.g. a message window that was opened on the map and closed when the fight had already begun
                return;
            }

            Start();
        });
        On<StopClockEvent>(_ =>
        {
            IsRunning = false;
            _startInWorld = false;
        });
        On<AbortEventChainsEvent>(_ => // A game is loaded in the middle of a cutscene
        {
            _currentUpdate = null;
            _ticksRemaining = 0;
        });
        // The menu, the inventory, the fights and the automap block the original completely, so no time passes there
        After<SetSceneEvent>(_ =>
        {
            if (IsPausedScene())
            {
                _startInWorld |= IsRunning;
                IsRunning = false;
            }
            else if (_startInWorld)
            {
                _startInWorld = false;
                Start();
            }
        });
        On<ToggleClockEvent>(_ => IsRunning = !IsRunning);
        On<EngineUpdateEvent>(OnEngineUpdate);
        On<FastForwardEvent>(_ =>
        {
            if (ReadVar(V.Game.Ui.FastSceneKey) && (TryResolve<IEventManager>()?.IsScriptRunning == true || TryResolve<ISceneManager>()?.ActiveSceneId == UAlbion.Game.Scenes.SceneId.Combat))
                _fastSeconds = 0.15f;
        });
        OnAsync<WallClockTimerEvent>(StartTimer);

        OnAsync<GameUpdateEvent>(e =>
        {
            if (IsRunning) { Warn($"Ignoring {e} - clock paused"); return AlbionTask.CompletedTask; }
            if (_currentUpdate != null) { Warn($"Ignoring {e} - already running another update event"); return AlbionTask.CompletedTask; }

            GameTrace.Log.ClockUpdating(e.Cycles);
            _currentUpdate = new AlbionTaskCore("GameClock.GameUpdateEvent");
            _ticksRemaining = e.Cycles * ReadVar(V.Game.Time.FastTicksPerSlowTick);
            IsRunning = true;
            return _currentUpdate.UntypedTask;
        });
    }

    // Closing a menu or a window must not set the world in motion again while e.g. a question is still open.
    // While a script waits for some time to pass (_currentUpdate) the clock has to run though.
    void Start()
    {
        if (_currentUpdate != null || TryResolve<IEventManager>()?.DeferClockStart() != true)
            IsRunning = true;
    }

    bool IsPausedScene() =>
        TryResolve<ISceneManager>()?.ActiveSceneId is SceneId.MainMenu or SceneId.Inventory or SceneId.Combat or SceneId.Automap;

    public float ElapsedTime { get; private set; }

    public bool IsRunning
    {
        get => _isRunning;
        private set
        {
            if (_isRunning == value)
                return;

            if (value)
            {
                GameTrace.Log.ClockStart(_stoppedFrames, _stoppedMs);
                _stoppedFrames = 0;
                _stoppedMs = 0;
            }
            else GameTrace.Log.ClockStop();

            _isRunning = value;
        }
    }

    AlbionTask StartTimer(WallClockTimerEvent e)
    {
        var atc = new AlbionTaskCore();
        _activeTimers.Add((atc, ElapsedTime + e.IntervalSeconds));
        return atc.UntypedTask;
    }

    void OnEngineUpdate(EngineUpdateEvent e)
    {
        float factor = 1;
        if (_fastSeconds > 0)
        {
            _fastSeconds -= e.DeltaSeconds;
            factor = FastFactor;
        }

        ElapsedTime += e.DeltaSeconds * factor;

        for (int i = 0; i < _activeTimers.Count; i++)
        {
            if (ElapsedTime < _activeTimers[i].ExpiryTimeSeconds)
                continue;

            var task = _activeTimers[i].Task;
            _activeTimers.RemoveAt(i);
            i--;

            task.Complete();
        }

        if (IsRunning)
        {
            var state = Resolve<IGameState>();
            if (state != null)
            {
                var lastGameTime = state.Time;
                bool is3D = TryResolve<IMapManager>()?.Current?.MapType == UAlbion.Formats.Assets.Maps.MapType.ThreeD;
                float gameSeconds = e.DeltaSeconds * ReadVar(V.Game.Time.GameSecondsPerSecond) * (is3D ? SpeedFactor3D : 1.0f);
                var newGameTime = lastGameTime.AddSeconds(gameSeconds);
                _setTimeEvent.Time = newGameTime;
                ((IComponent)state).Receive(_setTimeEvent, this);

                int time = newGameTime.Day * 10000 + newGameTime.Hour * 100 + newGameTime.Minute;

                const int MaxCatchup = 48;
                int minuteBoundaries = (int)((long)(newGameTime - System.DateTime.MinValue).TotalMinutes - (long)(lastGameTime - System.DateTime.MinValue).TotalMinutes);
                int hourBoundaries = (int)((long)(newGameTime - System.DateTime.MinValue).TotalHours - (long)(lastGameTime - System.DateTime.MinValue).TotalHours);
                int mTickBoundaries = (int)(GetMTicks(newGameTime) - GetMTicks(lastGameTime));
                int dayBoundaries = (newGameTime.Date - lastGameTime.Date).Days;

                for (int i = 0; i < minuteBoundaries && i < MaxCatchup * 60; i++)
                {
                    GameTrace.Log.MinuteElapsed(time);
                    Raise(MinuteElapsedEvent.Instance);
                }

                for (int i = 0; i < hourBoundaries && i < MaxCatchup; i++)
                {
                    GameTrace.Log.HourElapsed(time);
                    Raise(HourElapsedEvent.Instance);
                }

                for (int i = 0; i < dayBoundaries && i < MaxCatchup; i++)
                {
                    GameTrace.Log.DayElapsed(time);
                    Raise(DayElapsedEvent.Instance);
                }

                for (int i = 0; i < mTickBoundaries && i < MaxCatchup && IsRunning; i++)
                    Raise(MTickElapsedEvent.Instance);
            }

            _elapsedTimeThisGameFrame += e.DeltaSeconds * factor;
            double tickDurationSeconds = 1.0 / ReadVar(V.Game.Time.FastTicksPerSecond);

            if (_elapsedTimeThisGameFrame > 1.5 * tickDurationSeconds * factor)
                _elapsedTimeThisGameFrame = 1.5 * tickDurationSeconds * factor;

            while (_elapsedTimeThisGameFrame >= tickDurationSeconds && IsRunning)
            {
                _elapsedTimeThisGameFrame -= tickDurationSeconds;
                RaiseTick();

                var ticksPerCycle = ReadVar(V.Game.Time.FastTicksPerAssetCacheCycle);
                if ((state?.TickCount ?? 0) % ticksPerCycle == ticksPerCycle - 1)
                    Raise(_cycleCacheEvent);
            }
        }
        else
        {
            _stoppedFrames++;
            _stoppedMs += 1000.0f * e.DeltaSeconds;
        }
    }

    static long GetMTicks(System.DateTime time) => (time - System.DateTime.MinValue).Ticks / (System.TimeSpan.TicksPerHour / 48);

    void RaiseTick()
    {
        GameTrace.Log.FastTick(_totalFastTicks++);
        Raise(_fastClockEvent);
        if (_ticksRemaining <= 0)
            return;

        _ticksRemaining--;
        if (_ticksRemaining > 0)
            return;

        IsRunning = false;
        GameTrace.Log.ClockUpdateComplete();

        var currentUpdate = _currentUpdate;
        _currentUpdate = null;
        currentUpdate.Complete();
    }
}