using UAlbion.Api.Eventing;
using UAlbion.Formats.MapEvents;

namespace UAlbion.Game.Entities;

/// <summary>
/// After loading a saved game the events of the map don't run again, see <see cref="Events.MapInitEvent.FromSavedGame"/>.
/// The looping sounds of the places (torches, machines, water ...) aren't stored in our saved games, so the
/// chains that do nothing else than start a sound are the exception.
/// </summary>
public static class MapInitSounds
{
    public static bool IsOnlySound(IEventNode node) =>
        node switch
        {
            null => false,
            IBranchNode branch => branch.NextIfFalse == null && IsOnlySound(branch.Next),
            _ => node.Event is SoundEvent && node.Next == null
        };
}
