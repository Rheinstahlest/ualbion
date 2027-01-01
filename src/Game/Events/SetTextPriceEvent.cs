namespace UAlbion.Game.Events;

/// <summary>
/// Sets the price that is shown for {PRIC} in the following texts (in tenths of a gold piece).
/// </summary>
public class SetTextPriceEvent(int price) : GameEvent
{
    public int Price { get; } = price;
}
