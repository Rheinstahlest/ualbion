using UAlbion.Api.Eventing;

namespace UAlbion.Game.Events;

/// <summary>
/// Asks the player if he agrees with the price and takes the gold from the party (MAIN.EXE 0x67b9c).
/// The result is false if there isn't enough gold or if the player doesn't want to pay.
/// </summary>
public class PayForServiceEvent(int price) : GameEvent, IQueryEvent<bool>
{
    public int Price { get; } = price;
}
