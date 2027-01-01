using UAlbion.Api.Eventing;
using UAlbion.Game.Text;

namespace UAlbion.Game.Events;

/// <summary>
/// Shows a text in a window until the player clicks it away. If there is already one then the new one is shown after it.
/// Without a text nothing is shown, but the event still only completes when all earlier windows are closed.
/// </summary>
public class ShowMessageWindowEvent(IText text) : GameEvent, IVerboseEvent
{
    public IText Text { get; } = text;
}
