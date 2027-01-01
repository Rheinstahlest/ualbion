using UAlbion.Api.Eventing;
using UAlbion.Config;
using UAlbion.Formats.Assets;
using UAlbion.Formats.Assets.Inv;
using UAlbion.Formats.Assets.Maps;
using UAlbion.Formats.Ids;
using UAlbion.Formats.MapEvents;
using UAlbion.Formats.ScriptEvents;
using UAlbion.Game.Events;
using UAlbion.Game.State;

namespace UAlbion.Game;

public class ScriptManager : GameComponent
{
    int _runningScripts;
    int _generation; // Scripts of an earlier game don't count any more

    public ScriptManager()
    {
        OnAsync<DoScriptEvent>(Run);
        On<DumpScriptEvent>(Dump);
        On<AbortEventChainsEvent>(_ => // A game is loaded in the middle of a cutscene, its script never gets to its end
        {
            _generation++;
            if (_runningScripts == 0)
                return;

            _runningScripts = 0;
            Raise(new ScriptRunningEvent(false));
        });
        OnAsync<DoEventChainEvent>(RunMapChain);
        On<ClearQuestBitEvent>(e => Raise(new SwitchEvent(SwitchOperation.Clear, e.QuestId, 0)));
    }

    /// <summary>
    /// do_event_chain: lets a cutscene script run one of the event chains of the current map
    /// (MAIN.EXE 0x6ac27). Several party members join or leave this way.
    /// </summary>
    AlbionTask RunMapChain(DoEventChainEvent e)
    {
        var map = Resolve<IMapManager>().Current;
        var chains = map?.MapData?.Chains;
        if (chains == null || e.EventChainId < 0 || e.EventChainId >= chains.Count || chains[e.EventChainId] == EventNode.UnusedEventId)
        {
            Warn($"do_event_chain {e.EventChainId}: no such chain on {map?.MapId}");
            return AlbionTask.CompletedTask;
        }

        var source = new EventSource(map.MapId, TriggerType.Default);
        return RaiseA(new TriggerChainEvent(map.MapData, chains[e.EventChainId], source));
    }

    async AlbionTask Run(DoScriptEvent doScriptEvent)
    {
        var mapManager = Resolve<IMapManager>();

        var events = Assets.LoadScript(doScriptEvent.ScriptId);
        if (events == null)
        {
            Error($"Could not load script {doScriptEvent.ScriptId}");
            return;
        }

        var nodes = new EventNode[events.Count];

        // Create, link and add all the nodes.
        for (ushort i = 0; i < events.Count;     i++) nodes[i] = new EventNode(i, events[i]);
        for (ushort i = 0; i < events.Count - 1; i++) nodes[i].Next = nodes[i + 1];

        // The texts belong to whoever has started the script, e.g. the rest scene of Sira and Mellthas to Sira
        var textId = (Context as EventContext)?.EventSet?.StringSetId ?? default;
        if (textId.IsNone)
            textId = mapManager.Current.MapId.ToMapText();

        var set = new ScriptEventSet(doScriptEvent.ScriptId, textId, nodes);
        var source = new EventSource(mapManager.Current.MapId, TriggerType.Default); // TODO: Is there a better trigger type for this?
        var trigger = new TriggerChainEvent(set, 0, source);

        int generation = _generation;
        if (_runningScripts++ == 0)
            Raise(new ScriptRunningEvent(true));

        try { await RaiseA(trigger); }
        finally
        {
            if (generation == _generation && --_runningScripts == 0)
                Raise(new ScriptRunningEvent(false));
        }
    }

    void Dump(DumpScriptEvent dumpScriptEvent)
    {
        var events = Assets.LoadScript(dumpScriptEvent.ScriptId);
        int i = 0;
        foreach (var e in events)
        {
            Info(e.ToString());
            TraceLog.Emit("script_event", ("script", dumpScriptEvent.ScriptId), ("n", i++), ("event", e?.ToString() ?? ""));
        }
    }
}

[Event("dump_script")]
public class DumpScriptEvent : GameEvent
{
    public DumpScriptEvent(ScriptId scriptId) => ScriptId = scriptId;
    [EventPart("id")] public ScriptId ScriptId { get; }
}
