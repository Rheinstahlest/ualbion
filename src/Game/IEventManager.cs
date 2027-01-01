using System.Collections.Generic;
using UAlbion.Formats.MapEvents;
using UAlbion.Game.Diag;

namespace UAlbion.Game;

public interface IEventManager
{
    EventContext CurrentDebugContext { get; }
    int CurrentDebugContextIndex { get; set; }
    IReadOnlyList<EventContext> Contexts { get; }
    IReadOnlyList<Breakpoint> Breakpoints { get; }
    bool IsScriptRunning { get; } // True while a cutscene script (do_script) is active
    bool IsRaisingScriptEvent { get; } // True only while the event being dispatched comes from such a script
    bool DeferClockStart(); // True if the clock has to stay stopped because of a running event chain. It's started when the last one ends.
    void AddBreakpoint(Breakpoint bp);
    void RemoveBreakpoint(int index);
    void ContinueExecution(EventContext context);
    void SingleStep(EventContext context);
}