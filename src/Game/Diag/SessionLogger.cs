using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using UAlbion.Api.Eventing;
using UAlbion.Config;
using UAlbion.Core.Events;
using UAlbion.Formats.Ids;
using UAlbion.Game.Events;
using UAlbion.Game.State;

namespace UAlbion.Game.Diag;

/// <summary>
/// Writes a report for every session (one start of the game) to logs/(date)/game.txt. In addition to the
/// lines of the console it contains the time, the place, the outcome of conditions, stutters and crashes, while
/// repetitions and technical noise are left out.
/// </summary>
public sealed class SessionLogger : Component, IDisposable
{
    const string DirectoryVariable = "UALBION_SESSION_LOG"; // Set by run.bat, so that both logs end up in the same directory
    const string DirectoryFormat = "yyyy-MM-dd_HH-mm-ss";
    const string SavesDirectory = "saves";
    const int MaxSessions = 30;
    const long MaxCharacters = 20_000_000;
    const double LagSeconds = 0.15;
    const double JerkSeconds = 0.030; // At 60 pictures per second one or more were left out
    const int MaxJerkLines = 40; // Per minute
    const double FreezeSeconds = 5;
    const double PlaceInterval = 5;
    const double PerformanceInterval = 60;

    static readonly string[] Ignored = // Beginnings of lines that would only bloat the report
    [
        "mouse_mode", "push_mouse_mode", "pop_mouse_mode",
        "input_mode", "push_input_mode", "pop_input_mode",
        "show_cursor", "ui:", "TextEntryCharEvent",
        "StartAmbientLoopEvent", "StopAmbientLoopEvent", "MoveAmbientLoopEvent",
        "start_clock", "stop_clock", "[Npc3D] active: None",
    ];

    readonly Lock _syncRoot = new();
    readonly Stopwatch _clock = Stopwatch.StartNew();
    readonly StreamWriter _writer;
    readonly string _directory;
    readonly Timer _timer;
    readonly List<string> _problems = [];
    string _lastMessage;
    int _repetitions;
    long _characters;
    int _errors;
    int _warnings;
    int _lags;
    bool _closed;
    bool _isQuitting;

    // Written by the main thread
    double _lastFrame;
    double _nextPlace;
    double _nextPerformance;
    double _worstFrame;
    double _ignoreLagsUntil;
    int _frames;
    int _jerks;
    int _collections;
    MapId _lastMap;
    int _lastX;
    int _lastY;

    // Used by the timer
    volatile bool _isRunning;
    double _lastSeenFrame = -1;
    double _frozenSince;
    bool _freezeReported;

    public SessionLogger()
    {
        try
        {
            var directory = Environment.GetEnvironmentVariable(DirectoryVariable);
            if (string.IsNullOrWhiteSpace(directory))
                directory = Path.Combine("logs", DateTime.Now.ToString(DirectoryFormat, CultureInfo.InvariantCulture));

            _directory = directory;
            Directory.CreateDirectory(directory);
            RemoveOldSessions(Path.GetDirectoryName(Path.GetFullPath(directory)));
            _writer = new StreamWriter(Path.Combine(directory, "game.txt"), false, new UTF8Encoding(true));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            Console.WriteLine($"No session log: {e.Message}"); // Never prevent the game from starting
            return;
        }

        On<EngineUpdateEvent>(_ => OnFrame());
        On<BranchResultEvent>(OnBranchResult);
        After<SaveGameEvent>(OnSaved);
        On<QuitEvent>(_ =>
        {
            Write("The player quits the game");
            _isQuitting = true;
        });

        AppDomain.CurrentDomain.UnhandledException += OnUnhandledException;
        TaskScheduler.UnobservedTaskException += OnUnobservedTaskException;
        AppDomain.CurrentDomain.ProcessExit += OnProcessExit;
        _timer = new Timer(_ => OnTimer(), null, 1000, 1000);
    }

    protected override void Subscribed()
    {
        if (_writer == null)
            return;

        Resolve<ILogExchange>().Log += OnLog;
        Write($"=== Session started {DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)} ===");
        Write($"Arguments: {string.Join(' ', Environment.GetCommandLineArgs().Skip(1))}");
        Write($"Built: {File.GetLastWriteTime(typeof(SessionLogger).Assembly.Location).ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)} / {Environment.OSVersion} / .NET {Environment.Version}");
        Write($"Options: fog {ReadVar(V.Game.Graphics.DungeonFog)}, bump mapping {ReadVar(V.Game.Graphics.BumpMapping)}, " +
              $"smooth textures {ReadVar(V.Game.Graphics.SmoothDungeonTextures)}, highlight {ReadVar(V.Game.Graphics.HighlightInteractableTiles)}, " +
              $"minimap {ReadVar(V.Game.Graphics.Minimap)}, reach limit {ReadVar(V.Game.Ui.ContextMenuReachLimit)}, " +
              $"music {ReadVar(V.User.Audio.MusicVolume)}, effects {ReadVar(V.User.Audio.FxVolume)}");
    }

    protected override void Unsubscribed()
    {
        if (_writer == null)
            return;

        Resolve<ILogExchange>().Log -= OnLog;
        Close("normally");
    }

    static void RemoveOldSessions(string parent)
    {
        // Only touch directories that were created by this class or by run.bat
        var sessions = Directory.GetDirectories(parent)
            .Where(x => DateTime.TryParseExact(Path.GetFileName(x), DirectoryFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out _))
            .OrderByDescending(x => Path.GetFileName(x), StringComparer.Ordinal)
            .Skip(MaxSessions);

        foreach (var session in sessions)
        {
            foreach (var file in new[] { "game.txt", "console.txt" })
                File.Delete(Path.Combine(session, file));

            var saves = Path.Combine(session, SavesDirectory);
            if (Directory.Exists(saves))
                Directory.Delete(saves, true);

            if (!Directory.EnumerateFileSystemEntries(session).Any())
                Directory.Delete(session);
        }
    }

    void OnLog(object sender, LogEventArgs e)
    {
        var message = e.Message ?? "";
        foreach (var prefix in Ignored)
            if (message.StartsWith(prefix, StringComparison.Ordinal))
                return;

        var kind = e.Color switch
        {
            ConsoleColor.Red => "ERROR ",
            ConsoleColor.Yellow => "WARNING ",
            _ => ""
        };

        lock (_syncRoot)
        {
            if (kind.Length > 0)
            {
                if (e.Color == ConsoleColor.Red) _errors++;
                else _warnings++;
                AddProblem(kind + message);
            }

            Write(new string(' ', Math.Clamp(e.Nesting, 0, 12) * 2) + kind + message);
            if (e.Color == ConsoleColor.Red)
                Flush();
        }
    }

    void OnBranchResult(BranchResultEvent e)
    {
        // These two are checked many times per second, e.g. for everybody walking through a door
        var condition = e.Condition.ToString() ?? "";
        if (condition.StartsWith("random_chance", StringComparison.Ordinal))
            return;

        if (!e.Result && condition.StartsWith("verb ", StringComparison.Ordinal))
            return;

        Write($"  ? {condition} -> {(e.Result ? "yes" : "no")}");
    }

    // Every saved game is also kept next to the report, together with a copy of the report up to this moment. So it's
    // possible to look at the exact state later, even if the slot has been overwritten.
    void OnSaved(SaveGameEvent e)
    {
        if (SaveSlots.IsAutosave(e.Id))
            return;

        try
        {
            var source = Resolve<IPathResolver>().ResolvePath($"$(SAVES)/SAVE.{e.Id:D3}");
            var target = Path.Combine(_directory, SavesDirectory, $"{DateTime.Now.ToString("HH-mm-ss", CultureInfo.InvariantCulture)}_SAVE.{e.Id:D3}");
            Directory.CreateDirectory(Path.Combine(_directory, SavesDirectory));
            File.Copy(source, target, true);
            if (File.Exists(source + ".words"))
                File.Copy(source + ".words", target + ".words", true);
            if (File.Exists(source + ".chests"))
                File.Copy(source + ".chests", target + ".chests", true);

            Write($"Copy of the saved game \"{e.Name}\": {target}");
            Flush();
            using var log = new FileStream(Path.Combine(_directory, "game.txt"), FileMode.Open, FileAccess.Read, FileShare.ReadWrite); // It's still open for writing
            using var copy = File.Create(target + ".log.txt");
            log.CopyTo(copy);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            Write($"The saved game could not be copied: {ex.Message}");
        }
    }

    void AddProblem(string problem)
    {
        if (_problems.Count < 50 && !_problems.Contains(problem))
            _problems.Add(problem);
    }

    void OnFrame()
    {
        double now = _clock.Elapsed.TotalSeconds;
        double frame = _isRunning ? now - _lastFrame : 0;
        _isRunning = true;
        Volatile.Write(ref _lastFrame, now);
        _frames++;
        _worstFrame = Math.Max(_worstFrame, frame);

        var state = TryResolve<IGameState>();
        if (state is not { Loaded: true })
            return;

        if (state.MapId != _lastMap)
            _ignoreLagsUntil = now + 2; // Loading a map takes a moment

        if (frame > LagSeconds && now > _ignoreLagsUntil)
        {
            lock (_syncRoot)
                _lags++;
            Write($"STUTTER {(int)(frame * 1000)} ms");
        }

        // Small ones can be seen too, for example while walking. With or without the garbage collector of .NET?
        int collections = GC.CollectionCount(0) + GC.CollectionCount(1) + GC.CollectionCount(2);
        if (frame > JerkSeconds && now > _ignoreLagsUntil && _jerks++ < MaxJerkLines && frame <= LagSeconds)
            Write($"jerk {frame * 1000:F0} ms{(collections != _collections ? ", garbage collection" : "")}");
        _collections = collections;

        if (now >= _nextPlace || state.MapId != _lastMap)
        {
            _nextPlace = now + PlaceInterval;
            WritePlace(state);
        }

        if (now < _nextPerformance)
            return;

        if (_nextPerformance > 0)
            Write($"--- {_frames / PerformanceInterval:F0} pictures per second, slowest {(int)(_worstFrame * 1000)} ms, {_jerks} jerks, memory {GC.GetTotalMemory(false) / (1024 * 1024)} MB");
        _nextPerformance = now + PerformanceInterval;
        _frames = 0;
        _jerks = 0;
        _worstFrame = 0;
    }

    void WritePlace(IGameState state)
    {
        if (TryResolve<IParty>()?.Leader is not { } leader)
            return;

        var position = leader.GetPosition();
        bool is3D = TryResolve<IMapManager>()?.Current is Entities.Map3D.DungeonMap;
        int x = (int)position.X;
        int y = (int)(is3D ? position.Z : position.Y);
        if (state.MapId == _lastMap && x == _lastX && y == _lastY)
            return;

        (_lastMap, _lastX, _lastY) = (state.MapId, x, y);
        Write($"--- {state.MapId} ({x}, {y}), game time {state.Time.ToString("HH:mm", CultureInfo.InvariantCulture)}");
    }

    void OnTimer() // Runs on its own thread, so it even works while the game hangs.
    {
        double now = _clock.Elapsed.TotalSeconds;
        double lastFrame = Volatile.Read(ref _lastFrame);
        if (lastFrame != _lastSeenFrame)
        {
            if (_freezeReported)
                Write($"The game continues after {(int)(now - _frozenSince)} seconds");
            _freezeReported = false;
            _lastSeenFrame = lastFrame;
            _frozenSince = now;
        }
        else if (_isRunning && !_freezeReported && now - lastFrame > FreezeSeconds)
        {
            _freezeReported = true;
            lock (_syncRoot)
                AddProblem("The game was frozen");
            Write("FROZEN: no new picture for 5 seconds");
        }

        Flush();
    }

    void OnUnhandledException(object sender, UnhandledExceptionEventArgs e)
    {
        lock (_syncRoot)
        {
            _errors++;
            AddProblem("CRASH, see above");
            Write($"CRASH {e.ExceptionObject}");
            if (e.IsTerminating)
                Close("by a crash");
        }
    }

    void OnUnobservedTaskException(object sender, UnobservedTaskExceptionEventArgs e)
    {
        lock (_syncRoot)
        {
            _errors++;
            AddProblem($"ERROR in the background: {e.Exception?.InnerException?.Message}");
        }

        Write($"ERROR in the background: {e.Exception}");
    }

    void OnProcessExit(object sender, EventArgs e) => Close(_isQuitting ? "normally" : "without quitting");

    void Write(string message)
    {
        lock (_syncRoot)
        {
            if (_closed)
                return;

            if (message == _lastMessage)
            {
                _repetitions++;
                return;
            }

            WriteRepetitions();
            _lastMessage = message;
            WriteLine(message);
        }
    }

    void WriteRepetitions()
    {
        if (_repetitions > 0)
            WriteLine($"  (repeated {_repetitions} times)");
        _repetitions = 0;
    }

    void WriteLine(string message)
    {
        if (_characters > MaxCharacters)
            return;

        _characters += message.Length + 15;
        if (_characters > MaxCharacters)
            message = "The report is full, the rest is missing";

        _writer.Write(DateTime.Now.ToString("HH:mm:ss.fff", CultureInfo.InvariantCulture));
        _writer.Write(' ');
        _writer.WriteLine(message);
    }

    void Flush()
    {
        lock (_syncRoot)
            if (!_closed)
                _writer.Flush();
    }

    void Close(string how)
    {
        lock (_syncRoot)
        {
            if (_closed)
                return;

            WriteRepetitions();
            _characters = 0; // The summary always has to be written
            WriteLine($"=== Session ended {how} after {_clock.Elapsed.ToString(@"h\:mm\:ss", CultureInfo.InvariantCulture)} ===");
            WriteLine($"Errors: {_errors}, warnings: {_warnings}, stutters: {_lags}");
            foreach (var problem in _problems)
                WriteLine($"  {problem}");

            _closed = true;
            _timer.Dispose();
            _writer.Dispose();
        }
    }

    public void Dispose()
    {
        if (_writer == null)
            return;

        AppDomain.CurrentDomain.UnhandledException -= OnUnhandledException;
        TaskScheduler.UnobservedTaskException -= OnUnobservedTaskException;
        AppDomain.CurrentDomain.ProcessExit -= OnProcessExit;
        Close("normally");
    }
}
