using System.Collections.Generic;
using UAlbion.Api.Eventing;
using UAlbion.Config;
using UAlbion.Core;
using UAlbion.Formats;
using UAlbion.Formats.Assets;
using UAlbion.Formats.Assets.Maps;
using UAlbion.Formats.Assets.Sheets;
using UAlbion.Formats.Ids;
using UAlbion.Formats.MapEvents;
using UAlbion.Game.Events;
using UAlbion.Game.State;

namespace UAlbion.Game;

/// <summary>
/// Something has happened (or is about to happen) that the event sets can react to: a signal, an item is taken, put on
/// or shown to somebody, a spell is cast... (MAIN.EXE 0x2fce1).
/// The result is false if the events have forbidden the normal reaction with "execute 1".
/// </summary>
public class TriggerActionEvent(ActionType type, byte block, AssetId argument, PartyMemberId subject = default) : GameEvent, IQueryEvent<bool>, IVerboseEvent
{
    public ActionType Type { get; } = type;
    public byte Block { get; } = block;
    public AssetId Argument { get; } = argument;
    public PartyMemberId Subject { get; } = subject; // The party member who does it, or none
}

public class ActionManager : GameComponent
{
    /// <summary>"Any item", "any word"...</summary>
    const int AnyArgument = 32000;
    const PlayerConditions Incapable = PlayerConditions.Unconscious | PlayerConditions.Paralysed | PlayerConditions.Fleeing | PlayerConditions.Asleep;
    readonly Stack<bool> _isAllowed = new();

    public ActionManager()
    {
        OnAsync<SignalEvent>(OnSignal);
        OnQueryAsync<TriggerActionEvent, bool>(OnAction);
        On<ExecuteEvent>(e => // MAIN.EXE 0x3b78f: 1 = the normal reaction must not happen, 0 = it happens
        {
            if (_isAllowed.Count == 0)
                return;

            _isAllowed.Pop();
            _isAllowed.Push(e.Unk1 == 0);
        });
        On<AbortEventChainsEvent>(_ => _isAllowed.Clear());
    }

    // MAIN.EXE 0x3af2d. The targets are in the event set of the hourly events (e.g. the festival of Jirinaar)
    // and on the maps (levers and switches).
    async AlbionTask OnSignal(SignalEvent e)
    {
        foreach (var (set, eventIndex) in FindChains(a => a.ActionType == ActionType.SignalTarget && a.Argument.Id == e.SignalId, default))
            await RaiseA(new TriggerChainEvent(set, eventIndex, new EventSource(set.Id, TriggerType.Action)));
    }

    async AlbionTask<bool> OnAction(TriggerActionEvent e)
    {
        var chains = FindChains(a =>
            a.ActionType == e.Type
            && (a.Block == e.Block || a.Block == 255)
            && (a.Argument == e.Argument || a.Argument.Id == AnyArgument || e.Argument.IsNone), e.Subject);

        if (chains.Count == 0)
            return true;

        _isAllowed.Push(true);
        int depth = _isAllowed.Count;
        foreach (var (set, eventIndex) in chains)
            await RaiseA(new TriggerChainEvent(set, eventIndex, new EventSource(e.Argument.IsNone ? set.Id : e.Argument, TriggerType.Action)));

        return _isAllowed.Count < depth || _isAllowed.Pop(); // Another game may have been loaded in the meantime
    }

    // First the party members, then the common event sets and then the map (MAIN.EXE 0x13d70c)
    List<(IEventSet Set, ushort EventIndex)> FindChains(System.Func<ActionEvent, bool> matches, PartyMemberId subject)
    {
        var result = new List<(IEventSet, ushort)>();
        var state = TryResolve<IGameState>();
        if (state?.Loaded != true)
            return result;

        if (state.Party != null)
        {
            foreach (var member in state.Party.StatusBarOrder)
            {
                if (member == null || (member.Effective.Combat.Conditions & Incapable) != 0)
                    continue;

                var setId = state.GetSheet(member.Id.ToSheet())?.EventSetId ?? default;
                if (!setId.IsNone) // 1 = the member itself does it, 2 = somebody else does it
                    Add(Assets.LoadEventSet(setId), a => matches(a) && (subject.IsNone || a.Unk2 == 1 == (member.Id == subject)));
            }
        }

        Add(Assets.LoadEventSet(Base.EventSet.FestivalTime), matches);
        Add(Assets.LoadEventSet(Base.EventSet.InventoryItems), matches);
        Add(TryResolve<IMapManager>()?.Current?.MapData, matches);
        return result;

        void Add(IEventSet set, System.Func<ActionEvent, bool> filter)
        {
            if (set?.Chains == null)
                return;

            foreach (var x in set.Chains)
            {
                if (x >= set.Events.Count || set.Events[x].Event is not ActionEvent action || !filter(action))
                    continue;

                result.Add((set, x));
                break;
            }
        }
    }
}
