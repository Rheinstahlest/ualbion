using UAlbion.Formats.Ids;

namespace UAlbion.Game.Events;

/// <summary>
/// Shows the text of the current shop or service after a successful deal, or the given one if it has none of its own.
/// </summary>
public class ShowServiceTextEvent(TextId defaultText) : GameEvent
{
    public TextId DefaultText { get; } = defaultText;
}
