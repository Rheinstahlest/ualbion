using System.Collections.Generic;
using UAlbion.Api.Eventing;
using UAlbion.Formats.Assets;
using UAlbion.Formats.Ids;

namespace UAlbion.Game.Events;

/// <summary>
/// Lets the player choose one of the given items. The result is None if they don't want any of them.
/// </summary>
public class ItemPromptEvent(StringId prompt, IReadOnlyList<ItemId> items) : GameEvent, IQueryEvent<ItemId>
{
    public StringId Prompt { get; } = prompt;
    public IReadOnlyList<ItemId> Items { get; } = items;
}
