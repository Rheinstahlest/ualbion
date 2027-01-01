using UAlbion.Api.Eventing;

namespace UAlbion.Game.Diag;

/// <summary>
/// The outcome of a condition in an event chain. Only for the session log, the console ignores verbose events.
/// </summary>
public sealed class BranchResultEvent(IEvent condition, bool result) : Event, IVerboseEvent
{
    public IEvent Condition { get; } = condition;
    public bool Result { get; } = result;
}
