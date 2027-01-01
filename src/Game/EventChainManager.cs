using System;
using System.Collections.Generic;
using UAlbion.Api.Eventing;
using UAlbion.Config;
using UAlbion.Core;
using UAlbion.Formats.MapEvents;
using UAlbion.Game.Diag;
using UAlbion.Game.Events;
using UAlbion.Game.State;

namespace UAlbion.Game;

public sealed class EventChainManager : ServiceComponent<IEventManager>, IEventManager, IDisposable
{
    readonly List<EventContext> _contexts = [];
    readonly List<Breakpoint> _breakpoints = [];
    public int CurrentDebugContextIndex { get; set; } = -1;
    public EventContext CurrentDebugContext =>
        CurrentDebugContextIndex >= 0 && CurrentDebugContextIndex < _contexts.Count
            ? _contexts[CurrentDebugContextIndex]
            : null;

    public IReadOnlyList<EventContext> Contexts => _contexts;
    public IReadOnlyList<Breakpoint> Breakpoints => _breakpoints;
    public bool IsRaisingScriptEvent { get; private set; }
    public bool IsScriptRunning
    {
        get
        {
            foreach (var context in _contexts)
                if (IsScript(context))
                    return true;
            return false;
        }
    }

    static bool IsScript(EventContext context) => context.EventSet?.Id.Type == AssetType.Script;

    public EventChainManager()
    {
        OnAsync<TriggerChainEvent>(Trigger);
        // A load / new game / scenario warp supersedes every live chain — without this the
        // old contexts (conversations waiting on clicks, PartySleeps scripts mid-run, etc.)
        // survive the load, keep showing in /chains, and can fire their remaining events
        // into the NEW game state if their awaited task ever completes (same bug class as
        // the stale-battle-survives-load fix in CombatManager).
        // Must happen before the new map is loaded: handling LoadGame/NewGame directly ran after
        // GameState had finished and killed the new game's own chains (e.g. Tom's dream text).
        On<AbortEventChainsEvent>(_ => AbortAllForLoad());
        Context = new EventContext(new EventSource(AssetId.None, 0), null);
    }

    void AbortAllForLoad()
    {
        if (_contexts.Count == 0)
            return;
        Info($"[ECM] aborting {_contexts.Count} live event context(s) — load/new game supersedes them");
        foreach (var context in _contexts)
        {
            // Null the node so a suspended Resume loop exits immediately (running no further
            // events) if its awaited task is ever completed by a stale component.
            context.Node = null;
            context.Status = EventContextStatus.Complete;
        }
        _contexts.Clear();
        _startClockWhenDone = false;
    }

    bool _startClockWhenDone;
    public bool DeferClockStart()
    {
        if (_contexts.Count == 0)
            return false;

        _startClockWhenDone = true;
        return true;
    }

    public void AddBreakpoint(Breakpoint bp) => _breakpoints.Add(bp);
    public void RemoveBreakpoint(int index) => _breakpoints.RemoveAt(index);
    public void ContinueExecution(EventContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (context.Status == EventContextStatus.Breakpoint)
            context.Status = EventContextStatus.Ready;
    }

    public void SingleStep(EventContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (context.Status == EventContextStatus.Breakpoint)
            context.Status = EventContextStatus.Ready;

        context.BreakOnReturn = true;
    }

    AlbionTask Trigger(TriggerChainEvent e)
    {
        // If the event chain is from a map, check if it's already been disabled in the game state
        var game = Resolve<IGameState>();
        if (e.EventSet.Id.Type == AssetType.Map && game.IsChainDisabled(e.EventSet.Id, e.EventSet.GetChainForEvent(e.EntryPoint)))
        {
            return AlbionTask.CompletedTask;
        }

        var wasClockRunning = Resolve<IClock>().IsRunning;
        var firstNode = e.EventSet.Events[e.EntryPoint];
        var context = new EventContext(e.Source, (EventContext)Context)
        {
            EntryPoint = e.EntryPoint,
            EventSet = e.EventSet,
            Node = firstNode,
            ClockWasRunning = wasClockRunning,
            LastAction = firstNode.Event as ActionEvent
        };

        if (wasClockRunning)
            Raise(StopClockEvent.Instance);

        ReadyContext(context);
        _contexts.Add(context);
        var task = Resume(context);
#if DEBUG
        if (!task.IsCompleted)
            task.Named($"ECM.Trigger C{context.Id}: {e}");
#endif
        return task;
    }

    void ReadyContext(EventContext context)
    {
        var breakpointHit = false;
        if (context.BreakOnReturn)
        {
            context.BreakOnReturn = false;
            breakpointHit = true;
        }
        else
        {
            foreach (var breakpoint in _breakpoints)
            {
                if (!breakpoint.Target.IsNone && breakpoint.Target != context.EventSet.Id)
                    continue;

                if (breakpoint.TriggerType.HasValue && breakpoint.TriggerType.Value != context.Source.Trigger)
                    continue;

                if (breakpoint.EventId.HasValue && breakpoint.EventId.Value != context.Node?.Id)
                    continue;

                breakpointHit = true;
                break;
            }
        }

        context.Status = breakpointHit ? EventContextStatus.Breakpoint : EventContextStatus.Ready;
    }

    async AlbionTask Resume(EventContext context)
    {
        if (context.Status != EventContextStatus.Ready)
            return;

        var oldContext = Context;
        Context = context; // Set thread-local context for all components

        while (context.Node != null)
        {
            var node = context.Node;
            context.Status = EventContextStatus.Running;
            try
            {
                AlbionTask task = node is IBranchNode branch && node.Event is IQueryEvent<bool> boolEvent
                    ? HandleBoolEvent(context, boolEvent, branch).AsUntyped
                    : HandleAsyncEvent(context, node.Event);

#if DEBUG
                _ = task.Named($"ECM.Resume for C{context.Id} {context.EventSet.Id}:{node.Id}: {node.Event}");
#endif
                await task;
            }
            catch (Exception ex)
            {
                // A single bad/edge event must not kill the whole game during a playthrough — log it
                // and skip past the faulty node so the chain continues (and isn't stuck spinning on
                // it). Surfaces the content/handler bug in the log without a hard crash. (Note:
                // StackOverflow/other corrupted-state exceptions remain fatal — uncatchable by design.)
                Error($"[ECM] Event threw in {context.EventSet.Id}:{node.Id} ({node.Event}) — skipping. {ex.Message}");
                if (context.Node == node) // handler didn't advance the node before throwing
                    context.Node = node.Next;
            }
        }

        context.Status = EventContextStatus.Completing;

        if (_contexts.Remove(context)) // Otherwise it has been aborted by loading a game
        {
            bool startClock = context.ClockWasRunning || _contexts.Count == 0 && _startClockWhenDone;
            if (_contexts.Count == 0)
                _startClockWhenDone = false;

            if (startClock)
                Raise(StartClockEvent.Instance); // The clock itself defers it if other chains are still running
        }

        // Go back to the events that are still running. Otherwise the texts of the next person would be searched for in
        // the event set of the last one.
        var parent = context.Parent;
        while (parent is { Status: EventContextStatus.Complete })
            parent = parent.Parent;
        Context = parent;

        context.Status = EventContextStatus.Complete;
    }

#pragma warning disable CA1508 // Avoid dead conditional code
    // context.Status can be modified due to the RaiseAsync calls, but the code analysis isn't figuring it out so
    // it was flagging the "context.Status == Waiting" check as always true.
    async AlbionTask HandleAsyncEvent(EventContext context, IEvent asyncEvent)
    {
        context.Status = EventContextStatus.Waiting;

        // These changes count as successful unless their handlers find something wrong (MAIN.EXE 0x3dab2, 0x3c40a)
        if (asyncEvent is ModifyEvent or IDataChangeEvent)
            context.LastEventResult = true;

        var wasRaisingScriptEvent = IsRaisingScriptEvent;
        IsRaisingScriptEvent = IsScript(context);
        AlbionTask task;
        try { task = RaiseA(asyncEvent); }
        finally { IsRaisingScriptEvent = wasRaisingScriptEvent; }
#if DEBUG
        _ = task.Named($"ECM.HandleAsyncEvent for C{context.Id} {context.EventSet.Id}:{context.Node.Id}: {context.Node.Event}");
#endif
        await task;

        context.Node = context.Node?.Next;
        ReadyContext(context);
    }

    async AlbionTask<bool> HandleBoolEvent(EventContext context, IQueryEvent<bool> boolEvent, IBranchNode branch) // Return value = whether to return.
    {
        context.Status = EventContextStatus.Waiting;
        var task = RaiseQueryA(boolEvent);
#if DEBUG
        _ = task.Named($"ECM.HandleBoolEvent for C{context.Id} {context.EventSet.Id}:{context.Node.Id}: {context.Node.Event}");
#endif

        var result = await task;

        Raise(new Diag.BranchResultEvent(boolEvent, result)); // For the session log
        context.Node = result ? branch.Next : branch.NextIfFalse;

        // LastEventResult belongs to the actions (chests, doors, fights, changes, ...), which have to set it themselves.
        // Queries never change it (MAIN.EXE 0x3165c is only called by actions).
        ReadyContext(context);
        return result;
    }
#pragma warning restore CA1508 // Avoid dead conditional code

    public void Dispose() { }
}