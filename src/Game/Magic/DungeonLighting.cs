using System;
using UAlbion.Config;
using UAlbion.Formats;
using UAlbion.Formats.Assets;
using UAlbion.Formats.Assets.Inv;
using UAlbion.Formats.Assets.Sheets;
using UAlbion.Game.State;

namespace UAlbion.Game.Magic;

/// <summary>
/// The original's dungeon light formula (RE 5C, fcn.0001473c): light mode = mapFlags & 3.
/// Mode 1 (dungeon) → light = min(100, MAX(Light-spell pct, party light-item total)),
/// +25 when the leader is an Iskai (clamped 100). Modes 0/2 → always 100.
/// The light-item total is the SUM of the Activate byte over every LightSource (type 22)
/// item in any member's equipment or backpack, capped at 100 (fcn.00038f24).
/// </summary>
public static class DungeonLighting
{
    /// <summary>
    /// The darkness in front of the camera. In the original every pixel gets darker with its distance: 64 steps,
    /// step = (distance * Fade / 1024 - Start) / StepSize, where 63 is completely dark (MAIN.EXE 0x1aa22, 0x19e46,
    /// 0x1d520 and 0xbfb5f; the renderer uses half world units, shifted by 11 bits, see 0x945b4). Fade depends on the light, Start and StepSize are fixed values of the labyrinth.
    /// </summary>
    public readonly record struct Darkness(int Fade, float Start, float StepSize)
    {
        public const int Steps = 63;
        public float Slope => Fade / 1024.0f; // Per world unit (a tile normally has 512)
        public float EndDistance => (Steps * StepSize + Start) / Math.Max(Slope, 0.001f);
        public bool IsActive => StepSize > 0;

        /// <summary>0 = fully lit, 63 = black</summary>
        public int GetStep(float distance) => IsActive ? (int)Math.Clamp((distance * Slope - Start) / StepSize, 0, Steps) : 0;
    }

    const int FullRange = 0x448;

    /// <summary>The darkness of the 3D map that is currently shown, also used by the objects in it</summary>
    public static Darkness Current { get; set; }

    /// <summary>In the cities the distant things don't get darker but pale (the fog colour of the labyrinth)</summary>
    public static bool IsHaze { get; set; }

    /// <summary>Optional: the light of the lamps (0..1) at a position of the current 3D map, null = off</summary>
    public static Func<System.Numerics.Vector3, float> Lamps { get; set; }

    /// <summary>Optional: the shadow of the clouds (0..1) at a position of the current 3D map, null = off</summary>
    public static Func<System.Numerics.Vector3, float> Clouds { get; set; }

    /// <summary>Optional: distance fog (start, end, unused, strength), 0 = off</summary>
    public static System.Numerics.Vector4 Fog { get; set; }

    /// <summary>Optional: the corners of the rooms are darker (0..1)</summary>
    public static float Corners { get; set; }

    /// <summary>Optional: the party carries a warm light</summary>
    public static bool IsTorch { get; set; }

    /// <param name="light">Effective light, 0..100</param>
    /// <param name="fadeSpeed">Labyrinth offset 0xA: how quickly it gets dark with full light</param>
    /// <param name="start">Labyrinth offset 0x16</param>
    /// <param name="stepSize">Labyrinth offset 0x18</param>
    /// <param name="isDungeon">Only there it depends on the light how far one can see (MAIN.EXE 0x1aa6d, 0x1ab9e)</param>
    public static Darkness GetDarkness(int light, int fadeSpeed, int start, int stepSize, bool isDungeon = true)
    {
        int range = Math.Max(0, FullRange - fadeSpeed);
        int percent = light - light * light / 200; // 0 -> 0, 50 -> 38, 100 -> 50
        int visible = isDungeon ? range * 3 / 4 / 50 * percent + range / 4 : range;
        return new Darkness(FullRange - Math.Clamp(visible, 0, FullRange - 1), start, Math.Max(1, stepSize));
    }

    public static int PartyLightItemTotal(IParty party, IAssetManager assets)
    {
        if (party == null || assets == null)
            return 0;
        int total = 0;
        foreach (var member in party.StatusBarOrder)
        {
            var inv = member?.Effective?.Inventory;
            if (inv == null)
                continue;
            foreach (var slot in inv.EnumerateAll())
            {
                if (slot == null || slot.Item.Type != AssetType.Item)
                    continue;
                var item = assets.LoadItem(slot.Item);
                if (item?.TypeId == ItemType.LightSource)
                    total += item.Activate;
                if (total >= 100)
                    return 100;
            }
        }
        return total;
    }

    /// <summary>
    /// The pure light combination (no DI): outside dungeon mode (mapFlags &amp; 3 != 1) it's
    /// always full daylight; in mode 1 it's min(100, max(spellPct, lightItemTotal)) plus the
    /// +25 Iskai night-sight bonus, clamped to 100.
    /// </summary>
    public static int EffectiveLight(int mode, int spellPct, int lightItemTotal, bool isIskaiLeader)
    {
        if (mode != 1)
            return 100; // outdoor / non-dungeon lighting

        int light = Math.Min(100, Math.Max(spellPct, lightItemTotal));
        if (isIskaiLeader)
            light = Math.Min(100, light + 25);
        return light;
    }

    public static int EffectiveLight(IGameState state, IParty party, IMapData map, IAssetManager assets)
        => EffectiveLight(
            map != null ? (int)map.Flags & 3 : 0,
            state?.AmbientLightSpellPct ?? 0,
            PartyLightItemTotal(party, assets),
            state?.Leader?.Race == PlayerRace.Iskai);

    /// <summary>Query 0x21 semantics: light enough unless dungeon-lit and below 25.</summary>
    public static bool IsLightEnough(int mode, int spellPct, int lightItemTotal, bool isIskaiLeader)
        => EffectiveLight(mode, spellPct, lightItemTotal, isIskaiLeader) >= 25;

    public static bool IsLightEnough(IGameState state, IParty party, IMapData map, IAssetManager assets)
        => EffectiveLight(state, party, map, assets) >= 25;
}
