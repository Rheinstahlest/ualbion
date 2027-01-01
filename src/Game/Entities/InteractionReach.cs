using UAlbion.Formats.Assets.Maps;

namespace UAlbion.Game.Entities;

/// <summary>How far away things can be used, in tiles (MAIN.EXE 0x1f70a)</summary>
public static class InteractionReach
{
    public const int Examine = 4;
    public const int Talk = 3;
    public const int Touch = 2;

    /// <summary>Is there something to do on a tile with these triggers from this distance?</summary>
    public static bool HasAction(TriggerTypes triggers, double distance) =>
        (triggers & TriggerTypes.Examine) != 0 && distance <= Examine ||
        (triggers & TriggerTypes.TalkTo) != 0 && distance <= Talk ||
        (triggers & (TriggerTypes.Manipulate | TriggerTypes.Take)) != 0 && distance <= Touch;
}
