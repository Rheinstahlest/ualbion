using UAlbion.Api.Eventing;

namespace UAlbion.Game.Events;

/// <summary>
/// Drops all event chains left over from the previous game. Raised once at the start of a
/// load / new game, BEFORE the new map is loaded, so chains started by the new game survive.
/// </summary>
[Event("abort_event_chains", "Abort all running event chains")]
public class AbortEventChainsEvent : GameEvent { }
