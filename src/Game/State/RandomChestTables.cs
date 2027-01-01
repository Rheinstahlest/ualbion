using System.Collections.Generic;
using UAlbion.Formats.Ids;

namespace UAlbion.Game.State;

/// <summary>What the mod "Random chests" can put where</summary>
static class RandomChestTables
{
    /// <summary>
    /// The areas. Chance = percent of the containers that have something in them, Gold in tenths. The items are the ones that
    /// the real chests and the merchants of the area have as well; an item that is listed twice is found twice as often.
    /// </summary>
    public sealed record Area(int Chance, int MinGold, int MaxGold, int MaxRations, (ItemId Item, int Max)[] Items);

    static readonly Area Iskai = new(30, 15, 100, 4,
    [
        (Base.Item.Torch, 3), (Base.Item.Torch, 3), (Base.Item.GreenHealingPotion, 2), (Base.Item.GreenHealingPotion, 1),
        (Base.Item.Arrow, 10), (Base.Item.TriifalaiSeed, 6), (Base.Item.Rope, 1), (Base.Item.IskaiDagger, 1),
        (Base.Item.IskaiLeatherCap, 1), (Base.Item.Spice, 1), (Base.Item.Lockpick, 1)
    ]);

    static readonly Area Drinno = new(50, 30, 140, 4, // There are only a few containers down there
    [
        (Base.Item.Torch, 4), (Base.Item.Torch, 4), (Base.Item.GreenHealingPotion, 3), (Base.Item.TurqHealingPotion, 1),
        (Base.Item.PoisonAntidote, 2), (Base.Item.Lockpick, 2), (Base.Item.Arrow, 12), (Base.Item.Rope, 1),
        (Base.Item.SmallLeatherShield, 1), (Base.Item.SilverRing, 1), (Base.Item.Jewel, 1)
    ]);

    static readonly Area Celts = new(18, 20, 150, 5,
    [
        (Base.Item.Torch, 4), (Base.Item.Torch, 3), (Base.Item.GreenHealingPotion, 3), (Base.Item.TurqHealingPotion, 1),
        (Base.Item.PoisonAntidote, 1), (Base.Item.Arrow, 12), (Base.Item.Bolt, 12), (Base.Item.Rope, 1),
        (Base.Item.ShortDagger, 1), (Base.Item.LeatherCap, 1), (Base.Item.Boots, 1), (Base.Item.RedPotion, 1),
        (Base.Item.Lockpick, 1), (Base.Item.SilverRing, 1)
    ]);

    static readonly Area Umajo = new(18, 30, 200, 4,
    [
        (Base.Item.Torch, 5), (Base.Item.Torch, 3), (Base.Item.GreenHealingPotion, 3), (Base.Item.TurqHealingPotion, 2),
        (Base.Item.PickAxe, 1), (Base.Item.Bolt, 15), (Base.Item.LongArrow, 10), (Base.Item.ThrowingDagger, 3),
        (Base.Item.Lockpick, 2), (Base.Item.Rope, 1), (Base.Item.VioletPotion, 1), (Base.Item.SilverChain, 1),
        (Base.Item.RingWithGold, 1), (Base.Item.Jewel, 1)
    ]);

    static readonly Area UmajoRuins = new(35, 40, 250, 5,
    [
        (Base.Item.Torch, 5), (Base.Item.TurqHealingPotion, 2), (Base.Item.BlueHealingPotion, 1), (Base.Item.RedPotion, 2),
        (Base.Item.Lockpick, 2), (Base.Item.Bolt, 15), (Base.Item.PoisonBolt, 6), (Base.Item.BluePotion, 1),
        (Base.Item.RingWithGold, 1), (Base.Item.Jewel, 1)
    ]);

    static readonly Area Magicians = new(18, 20, 150, 4,
    [
        (Base.Item.TriifalaiSeed, 8), (Base.Item.GreenHealingPotion, 3), (Base.Item.TurqHealingPotion, 2), (Base.Item.VioletPotion, 1),
        (Base.Item.VioletPotion, 1), (Base.Item.BluePotion, 1), (Base.Item.InsanityAntidote, 1), (Base.Item.SicknessAntidote, 1),
        (Base.Item.Herbs, 1), (Base.Item.LightStaff, 1)
    ]);

    static readonly Area Toronto = new(12, 10, 60, 3,
    [
        (Base.Item.Stimdrink, 1), (Base.Item.Stimdrink, 1), (Base.Item.Stimdrink, 1), (Base.Item.Can, 1), (Base.Item.Can, 1),
        (Base.Item.Canister, 1), (Base.Item.Lockpick, 1)
    ]);

    static readonly Area Kenget = new(18, 50, 300, 8,
    [
        (Base.Item.Torch, 6), (Base.Item.TurqHealingPotion, 3), (Base.Item.BlueHealingPotion, 2), (Base.Item.RedPotion, 2),
        (Base.Item.VioletPotion, 2), (Base.Item.BluePotion, 1), (Base.Item.PoisonAntidote, 2), (Base.Item.InsanityAntidote, 1),
        (Base.Item.SicknessAntidote, 1), (Base.Item.LongArrow, 12), (Base.Item.LightStaff, 1), (Base.Item.Lockpick, 1)
    ]);

    public static Area GetArea(int mapId) => mapId switch
    {
        >= 111 and <= 121 => Iskai,
        >= 143 and <= 149 => Drinno,
        >= 230 and <= 241 => Umajo,
        >= 243 and <= 247 => UmajoRuins,
        >= 278 and <= 282 or 322 => Magicians,
        >= 300 and <= 305 => Toronto,
        >= 310 and <= 313 => Kenget,
        _ => Celts
    };

    /// <summary>
    /// The numbers of the texts that describe a container when it is examined: barrels, baskets, cupboards, shelves, chests,
    /// jugs... The numbers are the same in every language. Left out is everything where the text says that it is empty.
    /// </summary>
    public static readonly Dictionary<int, byte[]> ContainerTexts = new()
    {
        [111] = [3, 30, 41],
        [112] = [3, 41],
        [113] = [3, 40, 41],
        [114] = [3, 30, 40, 41],
        [115] = [40, 41],
        [116] = [3, 40, 41],
        [118] = [3, 40],
        [119] = [3, 41],
        [120] = [3, 41],
        [121] = [3, 30, 41],
        [127] = [2, 4, 22, 51, 55],
        [128] = [2, 4, 22, 27, 28, 51, 55],
        [129] = [2, 4, 21, 55],
        [130] = [2, 3, 4, 21, 51],
        [131] = [3, 4, 21, 22, 27, 55],
        [132] = [2, 4, 27, 28, 51, 55],
        [133] = [2, 3, 27],
        [134] = [2, 4, 22],
        [135] = [2, 51],
        [136] = [2, 3, 4, 51],
        [137] = [27, 28, 55],
        [138] = [2, 3, 21, 27, 28, 51, 55],
        [139] = [4, 55],
        [141] = [2, 3, 4, 21, 22, 27, 28, 51, 55, 100],
        [142] = [2, 100],
        [143] = [2],
        [144] = [20],
        [145] = [20],
        [146] = [20],
        [147] = [20],
        [149] = [2, 3, 4],
        [213] = [2, 3, 4, 22, 27, 28, 55],
        [230] = [2, 3, 4, 21, 22, 27, 28, 51, 104, 151],
        [231] = [2, 3, 4, 21, 22, 27, 28, 51, 104, 151],
        [232] = [2, 4, 21, 22, 27, 28, 104],
        [233] = [2, 3, 4, 21, 22, 27, 28, 51, 55, 104],
        [236] = [2, 3, 4, 21, 22, 27, 28, 51, 104],
        [237] = [4, 21, 22, 27, 104, 151],
        [239] = [2, 3, 4, 21, 22, 51],
        [240] = [2, 3, 4, 21, 27, 28, 51, 104],
        [241] = [2, 3, 4, 21, 22, 27, 28, 51, 55, 104],
        [243] = [2, 4],
        [247] = [2, 4, 21, 22, 27, 51, 55],
        [260] = [2, 3, 4, 21, 22, 27, 28, 51, 55, 126],
        [261] = [2, 3, 4, 21, 27, 28, 51],
        [262] = [2, 3, 4, 21, 27, 28, 51],
        [263] = [2, 3, 4, 21, 22, 27, 28, 55],
        [264] = [2, 3, 4, 21, 22, 27, 28, 51],
        [265] = [2, 3, 4, 22, 27, 51],
        [266] = [2, 3, 4, 21, 27, 28, 51, 55],
        [267] = [2, 3, 4, 21, 22, 27, 28, 51, 55],
        [268] = [2, 3, 4, 21, 22, 27, 28, 51],
        [269] = [2, 3, 4, 21, 22, 27, 28],
        [270] = [2, 22, 51],
        [271] = [2, 27, 28],
        [273] = [2, 3, 4, 21, 22],
        [274] = [2, 3, 4, 21],
        [275] = [2, 3, 4, 21, 51, 55],
        [278] = [41],
        [279] = [3, 41],
        [280] = [3, 30, 40, 41],
        [281] = [30, 40, 41],
        [282] = [3, 30, 41],
        [300] = [10, 43],
        [304] = [10, 43],
        [310] = [3, 12, 16, 17, 19, 21],
        [311] = [3, 12, 16, 17, 19, 21, 32],
        [312] = [3, 12, 16, 19, 21],
        [313] = [3, 17, 19, 21],
        [322] = [4, 5, 6, 20, 24],
    };
}
