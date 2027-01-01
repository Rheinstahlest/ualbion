using System.Collections.Generic;
using System.Linq;
using UAlbion.Api.Settings;

namespace UAlbion.Game.Gui.Menus;

/// <summary>A slider, the setting is Step times its position. The values are percent, if there is no other unit.</summary>
public record ExtrasSlider(string Name, IntVar Var, int Min, int Max, int Step, string Unit = " %");

public record ExtrasTab(string Name, (string Name, BoolVar Var)[] Toggles, ExtrasSlider[] Sliders = null, bool HasZoomAndGamma = false, bool IsBugfixes = false);

/// <summary>
/// The options that the original doesn't have, for both menus (the classic one and the one with F8). The default of every
/// option is the original game, except for the bugfixes: they are on at first.
/// </summary>
public static class ExtrasOptions
{
    public static readonly ExtrasTab[] Graphics =
    [
        new("Light",
        [
            ("Lamps and fires", V.Game.Graphics.LightSources),
            ("Torch light (3D)", V.Game.Graphics.TorchLight),
            ("Fire flickers (3D)", V.Game.Graphics.FireFlicker),
            ("Glow", V.Game.Graphics.Bloom),
            ("Corner shadows (3D)", V.Game.Graphics.CornerShadows),
            ("Shadows of people (3D)", V.Game.Graphics.FigureShadows),
            ("Soft shadows (2D)", V.Game.Graphics.SoftShadows),
            ("New light (2D)", V.Game.Graphics.NewLight),
            ("Compare light: L, K", V.Game.Graphics.CompareLight),
            ("Cloud shadows", V.Game.Graphics.CloudShadows),
        ],
        [
            new("Light in the air (2D)", V.Game.Graphics.LightHaze, 0, 10, 10),
            new("Light (3D)", V.Game.Graphics.LightStrength, 4, 20, 10),
            new("Shadows (3D)", V.Game.Graphics.ShadowStrength, 0, 20, 10),
            new("Lowest brightness (3D)", V.Game.Graphics.MinBrightness, 0, 12, 5),
        ]),
        new("World",
        [
            ("Living water", V.Game.Graphics.WaterReflections),
            ("Mirrors in the water", V.Game.Graphics.WaterMirror),
            ("Better sky (3D)", V.Game.Graphics.BetterSky),
            ("Mist", V.Game.Graphics.Mist),
            ("Dust and fireflies", V.Game.Graphics.Dust),
            ("Smoke and sparks (2D)", V.Game.Graphics.Smoke),
            ("Leaves in the wind (2D)", V.Game.Graphics.PlantWind),
            ("Rain", V.Game.Graphics.Rain),
            ("Heat haze", V.Game.Graphics.HeatHaze),
            ("Distance fog (3D)", V.Game.Graphics.DungeonFog),
        ]),
        new("Surfaces",
        [
            ("Fine structure", V.Game.Graphics.TextureDetail),
            ("Rounded pixels", V.Game.Graphics.RoundedPixels),
            ("Relief and metal", V.Game.Graphics.BumpMapping),
            ("Real depth (3D)", V.Game.Graphics.DepthRelief),
            ("Materials (3D)", V.Game.Graphics.Materials),
            ("Smooth (3D)", V.Game.Graphics.SmoothDungeonTextures),
        ],
        [
            new("More pixels", V.Game.Graphics.TextureScale, 1, 4, 1, "x"),
        ]),
        new("Picture",
        [
            ("Fine picture", V.Game.Graphics.FinePicture),
            ("Colour mood", V.Game.Graphics.ColourMood),
            ("Wide view (3D)", V.Game.Graphics.WideView3D),
            ("Free look (3D)", V.Game.Graphics.FreeLook),
            ("Monitor of 1995", V.Game.Graphics.OldMonitor),
        ], [], true),
    ];

    public static readonly ExtrasTab[] QualityOfLife =
    [
        new("Play",
        [
            ("Click to walk", V.Game.Ui.ClickToWalk),
            ("Walk to use (2D)", V.Game.Ui.WalkToUse),
            ("Limited reach", V.Game.Ui.ContextMenuReachLimit),
            ("Show usable: hold H", V.Game.Ui.ShowUsableKey),
            ("Fast scenes, fights: V", V.Game.Ui.FastSceneKey),
            ("Notebook: key N", V.Game.Ui.Notebook),
            ("Skip read chest texts", V.Game.Ui.SkipReadChestTexts),
            ("Mouse look (3D)", V.User.Gameplay.UseMouseLook),
            ("Automatic saving", V.Game.Ui.Autosave),
            ("Developer keys", V.Game.Ui.DeveloperKeys),
        ]),
        new("Display",
        [
            ("Bigger letters", V.Game.Ui.LargeText),
            ("Life as numbers", V.Game.Ui.LifeAsNumbers),
            ("Show who is fighting", V.Game.Ui.ShowFighter),
            ("Item details", V.Game.Ui.ItemDetails),
            ("Dates of saved games", V.Game.Ui.SaveDetails),
            ("Pictures of saves", V.Game.Ui.SavePictures),
            ("Continue after start", V.Game.Ui.ContinueButton),
            ("Darker text windows", V.Game.Ui.DarkTextWindows),
            ("Clock and compass", V.Game.Ui.ClockAndCompass),
            ("Mark clickable things", V.Game.Ui.ShowClickable),
            ("Minimap (3D)", V.Game.Graphics.Minimap),
            ("Highlight tiles (3D)", V.Game.Graphics.HighlightInteractableTiles),
            ("Fill the window", V.Core.Ui.FillWindow),
        ],
        [
            new("Party bar", V.Game.Ui.PartyBarSize, 4, 10, 10),
        ]),
        new("Sound",
        [
            ("Real instruments", V.Game.Ui.RealInstruments),
            ("More combat sounds", V.Game.Ui.CombatSounds),
            ("Quieter animals", V.Game.Ui.QuietAnimals),
            ("Quiet in background", V.Game.Ui.QuietInBackground),
        ]),
        new("Bugfixes", // Mistakes of the original, see OriginalFixes
        [
            ("Vris answers", V.Game.Bugfixes.VrisAnswer),
            ("Edjirr takes his gold", V.Game.Bugfixes.EdjirrGold),
            ("Trap eats the fruit", V.Game.Bugfixes.FruitTrap),
            ("Magic leaves the loot", V.Game.Bugfixes.MagicKeepsLoot),
            ("Weight of cup, ladle", V.Game.Bugfixes.CupAndLadle),
            ("Khamulon portcullis", V.Game.Bugfixes.Portcullis),
            ("Monsters keep weapons", V.Game.Bugfixes.MonsterWeapons),
            ("Inns heal", V.Game.Bugfixes.InnsHeal),
        ], [], false, true),
    ];

    public static IEnumerable<ExtrasTab> All => Graphics.Concat(QualityOfLife);

    /// <summary>Asked before a single bugfix is switched off</summary>
    public const string BugfixQuestion = "Do you really want to? This just makes your life more difficult.";

    /// <summary>Everything like the original game: every option back to its default, the bugfixes off</summary>
    public static void ResetToOriginal(ISettings settings)
    {
        foreach (var tab in All)
        {
            foreach (var (_, option) in tab.Toggles)
                option.Write(settings, !tab.IsBugfixes && option.DefaultValue);
            foreach (var slider in tab.Sliders ?? [])
                slider.Var.Write(settings, slider.Var.DefaultValue);
        }

        V.Core.Gfx.Gamma.Write(settings, V.Core.Gfx.Gamma.DefaultValue);
        V.Game.Visual.Camera2D.Zoom.Write(settings, V.Game.Visual.Camera2D.Zoom.DefaultValue);
    }

    public static ExtrasTab[] Get(ExtrasPage page) => page == ExtrasPage.Graphics ? Graphics : QualityOfLife;
}
