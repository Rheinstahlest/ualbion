using System;

namespace UAlbion.Game.State.Player;

/// <summary>
/// Merchant buy/sell pricing off an item's base <c>Value</c> (the "base resell value × 10",
/// stored in gold-tenths — the same unit party gold uses).
///
/// Buying costs <c>max(1, Value * percent / 100)</c> (MAIN.EXE 0x68174, 0x68328), but the merchant only pays
/// <c>max(1, Value * percent / 120)</c> (0x2b764, 0x2bf6a). Things that are worth less than 0.2 gold are useless to him.
/// The percent is the opening <c>PlaceActionEvent.Unk6</c> (≈38–130 %); 100 returns Value.
/// Pure + testable.
/// </summary>
public static class MerchantPricing
{
    public const int DefaultPercent = 100; // 100 % → price == Value (used until the shop percent is plumbed)

    public static int Price(int itemValue, int percent = DefaultPercent)
        => Math.Max(1, Math.Max(0, itemValue) * Math.Max(0, percent) / 100);

    public static int SellPrice(int itemValue, int percent = DefaultPercent)
        => Math.Max(1, Math.Max(0, itemValue) * Math.Max(0, percent) / 120);
}
