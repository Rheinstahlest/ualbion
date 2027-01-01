using UAlbion.Api.Settings;

namespace UAlbion.Formats.Config;

public class GameVars
{
    GameVars() { }
    public static VarLibrary Library { get; } = new();
    public static GameVars Instance { get; } = new();

    public IntVar Version { get; } = new(Library, "ConfigVersion", 0);
    public AudioVars Audio { get; } = new();
    public class AudioVars
    {
        public FloatVar PollIntervalSeconds { get; } = new(Library, "Game.Audio.PollIntervalSeconds", 0.1f);
    }

    public CombatVars Combat { get; } = new();
    public class CombatVars
    {
        public IntVar StatRandomisationPercentage { get; }= new(Library, "Game.Combat.StatRandomizationPercentage", 10);
    }

    public InventoryVars Inventory { get; } = new();
    public class InventoryVars
    {
        public IntVar CarryWeightPerStrength { get; } = new(Library, "Game.Inventory.CarryWeightPerStrength", 1000);
        public IntVar GramsPerGold           { get; } = new(Library, "Game.Inventory.GramsPerGold", 20);
        public IntVar GramsPerRation         { get; } = new(Library, "Game.Inventory.GramsPerRation", 250);
    }

    public NpcMovementVars NpcMovement { get; } = new();
    public class NpcMovementVars
    {
        public IntVar TicksPerFrame { get; } = new(Library, "Game.NpcMovement.TicksPerFrame", 12); // Number of game ticks it takes to advance to the next animation frame
        public IntVar TicksPerTile  { get; } = new(Library, "Game.NpcMovement.TicksPerTile", 24); // Number of game ticks it takes to move across a map tile
    }

    public PartyMovementVars PartyMovement { get; } = new();
    public class PartyMovementVars
    {
        public IntVar MaxTrailDistanceLarge { get; } = new(Library, "Game.PartyMovement.MaxTrailDistanceLarge", 18);
        public IntVar MaxTrailDistanceSmall { get; } = new(Library, "Game.PartyMovement.MaxTrailDistanceSmall", 12);
        public IntVar MinTrailDistanceLarge { get; } = new(Library, "Game.PartyMovement.MinTrailDistanceLarge", 12);
        public IntVar MinTrailDistanceSmall { get; } = new(Library, "Game.PartyMovement.MinTrailDistanceSmall", 6);
        public IntVar TicksPerFrame         { get; } = new(Library, "Game.PartyMovement.TicksPerFrame", 9); // Number of game ticks it takes to advance to the next animation frame
        public IntVar TicksPerTile          { get; } = new(Library, "Game.PartyMovement.TicksPerTile", 12); // Number of game ticks it takes to move across a map tile
    }

    public TimeVars Time { get; } = new();
    public class TimeVars
    {
        public IntVar FastTicksPerAssetCacheCycle { get; } = new(Library, "Game.Time.FastTicksPerAssetCacheCycle", 3600);
        public IntVar FastTicksPerMapTileFrame    { get; } = new(Library, "Game.Time.FastTicksPerMapTileFrame", 10);
        public FloatVar FastTicksPerSecond        { get; } = new(Library, "Game.Time.FastTicksPerSecond", 60.0f);
        public IntVar FastTicksPerSlowTick        { get; } = new(Library, "Game.Time.FastTicksPerSlowTick", 8); // Used for palette cycling & 'every-step' events
        public FloatVar GameSecondsPerSecond      { get; } = new(Library, "Game.Time.GameSecondsPerSecond", 180.0f);
        public FloatVar IdleTicksPerSecond        { get; } = new(Library, "Game.Time.IdleTicksPerSecond", 8.0f);
    }

    public GraphicsVars Graphics { get; } = new();
    public class GraphicsVars
    {
        // Optional 3D rendering enhancements. ALL default to the vanilla look so the base
        // experience is unchanged; players opt in. (#34 etc.)
        public BoolVar SmoothDungeonTextures { get; } = new(Library, "Game.Graphics.SmoothDungeonTextures", false); // #34: trilinear vs point
        public BoolVar HighlightInteractableTiles { get; } = new(Library, "Game.Graphics.HighlightInteractableTiles", false); // #65: brighten 3D tiles with action zones
        public BoolVar Minimap { get; } = new(Library, "Game.Graphics.Minimap", false); // #43: small always-on automap in the corner of 3D levels
        public BoolVar DungeonFog { get; } = new(Library, "Game.Graphics.DungeonFog", false); // #39: opt-in distance fog/lighting in 3D levels
        public BoolVar BumpMapping { get; } = new(Library, "Game.Graphics.BumpMapping", false); // #33: opt-in synthetic relief on 3D textures
        public BoolVar TorchLight { get; } = new(Library, "Game.Graphics.TorchLight", false); // 3D: warm light from the party instead of the steps of darkness
        public BoolVar CornerShadows { get; } = new(Library, "Game.Graphics.CornerShadows", false); // 3D: darker corners between walls, floor and ceiling
        public BoolVar WideView3D { get; } = new(Library, "Game.Graphics.WideView3D", false); // 3D: a wider lens than the original
        public BoolVar LightSources { get; } = new(Library, "Game.Graphics.LightSources", false); // 2D and 3D: fires and lamps light up their surroundings
        public BoolVar CloudShadows { get; } = new(Library, "Game.Graphics.CloudShadows", false); // 2D and 3D: shadows of clouds drift over the land by day
        public BoolVar SoftShadows { get; } = new(Library, "Game.Graphics.SoftShadows", false); // 2D: the light of LightSources gets around corners, people throw shadows
        public BoolVar NewLight { get; } = new(Library, "Game.Graphics.NewLight", false); // 2D: LightSources with clear shadows and coloured light, calculated by the graphics card
        public IntVar LightHaze { get; } = new(Library, "Game.Graphics.LightHaze", 20); // 2D: percent, how much of the new light can be seen in the air
        public BoolVar CompareLight { get; } = new(Library, "Game.Graphics.CompareLight", false); // 2D: shows the times, key L = new or older light, key K = next test place
        public BoolVar FinePicture { get; } = new(Library, "Game.Graphics.FinePicture", false); // The world is drawn with twice as many pixels in both directions: even pixels, no jagged and flickering edges
        public BoolVar Bloom { get; } = new(Library, "Game.Graphics.Bloom", false); // Bright lamps and fires glow
        public BoolVar ColourMood { get; } = new(Library, "Game.Graphics.ColourMood", false); // Colours and contrast depending on the place and the time
        public BoolVar WaterMirror { get; } = new(Library, "Game.Graphics.WaterMirror", false); // Things and people are mirrored in the water, 2D and 3D
        public BoolVar Mist { get; } = new(Library, "Game.Graphics.Mist", false); // Mist in the woods and dungeons
        public BoolVar Dust { get; } = new(Library, "Game.Graphics.Dust", false); // Dust in the light of the dungeons, fireflies outside at night
        public BoolVar Smoke { get; } = new(Library, "Game.Graphics.Smoke", false); // 2D: smoke and sparks over fires
        public BoolVar Rain { get; } = new(Library, "Game.Graphics.Rain", false); // Sometimes it rains outside, not in the desert
        public BoolVar HeatHaze { get; } = new(Library, "Game.Graphics.HeatHaze", false); // The air flickers in the desert by day
        public BoolVar OldMonitor { get; } = new(Library, "Game.Graphics.OldMonitor", false); // Lines like on a monitor of 1995
        public IntVar TextureScale { get; } = new(Library, "Game.Graphics.TextureScale", 1); // The graphics of the world get 2 to 4 times as many pixels, 1 = off
        public BoolVar TextureDetail { get; } = new(Library, "Game.Graphics.TextureDetail", false); // Finer structure in the textures and no visible repetition
        public BoolVar RoundedPixels { get; } = new(Library, "Game.Graphics.RoundedPixels", false); // The steps of the pixels are rounded
        public BoolVar DepthRelief { get; } = new(Library, "Game.Graphics.DepthRelief", false); // 3D: joints and stones have real depth
        public BoolVar Materials { get; } = new(Library, "Game.Graphics.Materials", false); // 3D: metal, stone, plants and wood shine differently
        public BoolVar BetterSky { get; } = new(Library, "Game.Graphics.BetterSky", false); // 3D: moving clouds, stars, sun and moon
        public BoolVar FigureShadows { get; } = new(Library, "Game.Graphics.FigureShadows", false); // 3D: shadows below people and things
        public BoolVar FireFlicker { get; } = new(Library, "Game.Graphics.FireFlicker", false); // 3D: fire and torches flicker visibly
        public BoolVar PlantWind { get; } = new(Library, "Game.Graphics.PlantWind", false); // 2D: leaves move in the wind
        public BoolVar FreeLook { get; } = new(Library, "Game.Graphics.FreeLook", false); // 3D: look up and down as far as you like
        public IntVar MinBrightness { get; } = new(Library, "Game.Graphics.MinBrightness", 0); // 3D: percent, dark places are at least this bright
        public IntVar LightStrength { get; } = new(Library, "Game.Graphics.LightStrength", 100); // 3D: percent, lamps and torch
        public IntVar ShadowStrength { get; } = new(Library, "Game.Graphics.ShadowStrength", 100); // 3D: percent, corners, clouds and figures
        public BoolVar WaterReflections { get; } = new(Library, "Game.Graphics.WaterReflections", false); // 2D: rivers and the sea reflect their banks and the sky
    }

    public ModVars Mods { get; } = new();
    public class ModVars // Everything here changes the game itself, so all of it is off at first
    {
        public BoolVar RandomChests { get; } = new(Library, "Game.Mods.RandomChests", false); // Some barrels, cupboards... have something in them
    }

    public BugfixVars Bugfixes { get; } = new();
    public class BugfixVars // Mistakes in the data of the original game. On at first, off = the mistake is back (OriginalFixes)
    {
        public BoolVar VrisAnswer    { get; } = new(Library, "Game.Bugfixes.VrisAnswer", true); // Jirinaar: the witness of the murder says what he saw
        public BoolVar EdjirrGold    { get; } = new(Library, "Game.Bugfixes.EdjirrGold", true); // Srimalinar: he takes the 80 gold that he asks for
        public BoolVar FruitTrap     { get; } = new(Library, "Game.Bugfixes.FruitTrap", true); // Old Former building: the trap eats a fruit, not the knives
        public BoolVar MagicKeepsLoot { get; } = new(Library, "Game.Bugfixes.MagicKeepsLoot", true); // Monsters killed by Fungification, Goddess' Wrath etc. leave their things
        public BoolVar CupAndLadle   { get; } = new(Library, "Game.Bugfixes.CupAndLadle", true); // Price and weight are not mixed up
        public BoolVar Portcullis    { get; } = new(Library, "Game.Bugfixes.Portcullis", true); // Khamulon: an opened portcullis is open and not a wall
        public BoolVar MonsterWeapons { get; } = new(Library, "Game.Bugfixes.MonsterWeapons", true); // The second weapon of a monster got lost
        public BoolVar InnsHeal { get; } = new(Library, "Game.Bugfixes.InnsHeal", true); // All inns have a recovery of 0 or 1 percent, camping has 50
    }

    public UiVars Ui { get; } = new();
    public class UiVars
    {
        public FloatVar ButtonDoubleClickIntervalSeconds { get; } = new(Library, "Game.UI.ButtonDoubleClickIntervalSeconds", 0.35f);
        public FloatVar MouseLookSensitivity             { get; } = new(Library, "Game.UI.MouseLookSensitivity", 2.0f);
        // #36: enforce the original's right-click reach limits (touch 2 / talk 3 / examine 4 tiles,
        // Euclidean). Disable to allow interacting with any visible tile (the old behaviour + the
        // unintentional extended-reach "steal").
        public BoolVar ContextMenuReachLimit            { get; } = new(Library, "Game.UI.ContextMenuReachLimit", true);

        // Optional, not in the original:
        public BoolVar ClickToWalk         { get; } = new(Library, "Game.UI.ClickToWalk", false); // 2D: a short click sends the party to that tile
        public BoolVar ShowClickable       { get; } = new(Library, "Game.UI.ShowClickable", false); // Golden cursor over everything that has an action
        public BoolVar DeveloperKeys { get; } = new(Library, "Game.UI.DeveloperKeys", false); // Keys for testing: noclip (C), stop the time (F2), change the map...
        public BoolVar SkipReadChestTexts  { get; } = new(Library, "Game.UI.SkipReadChestTexts", false); // The text of a chest is only shown the first time
        public BoolVar CombatSounds        { get; } = new(Library, "Game.UI.CombatSounds", false); // More sounds in combat than the original has
        public BoolVar RealInstruments     { get; } = new(Library, "Game.UI.RealInstruments", false); // Music recorded with real instruments
        public BoolVar WalkToUse           { get; } = new(Library, "Game.UI.WalkToUse", false); // 2D: walk to things instead of "too far away"
        public BoolVar ShowUsableKey       { get; } = new(Library, "Game.UI.ShowUsableKey", false); // 2D: a key that marks everything that can be used
        public BoolVar FastSceneKey        { get; } = new(Library, "Game.UI.FastSceneKey", false); // A key that speeds up scenes
        public BoolVar ItemDetails         { get; } = new(Library, "Game.UI.ItemDetails", false); // Damage, protection, weight and value of the item under the mouse
        public BoolVar Autosave            { get; } = new(Library, "Game.UI.Autosave", true); // After a change of the map and every ten minutes, see Autosaver
        public BoolVar SavePictures        { get; } = new(Library, "Game.UI.SavePictures", false); // Small pictures in the list of saved games
        public BoolVar ContinueButton      { get; } = new(Library, "Game.UI.ContinueButton", false); // Loads the newest saved game right after the start
        public BoolVar SaveDetails         { get; } = new(Library, "Game.UI.SaveDetails", false); // Date and time in the list of saved games
        public BoolVar Notebook            { get; } = new(Library, "Game.UI.Notebook", false); // Writes down all texts
        public BoolVar LargeText           { get; } = new(Library, "Game.UI.LargeText", false); // Bigger letters in conversations and text windows, where there is enough space
        public IntVar PartyBarSize         { get; } = new(Library, "Game.UI.PartyBarSize", 100); // Percent, the bar with the portraits while walking around
        public BoolVar ShowFighter         { get; } = new(Library, "Game.UI.ShowFighter", false); // Combat: the portrait of the member who is acting shines
        public BoolVar ClockAndCompass     { get; } = new(Library, "Game.UI.ClockAndCompass", false); // Clock and compass are always visible, also without the items
        public BoolVar QuietInBackground   { get; } = new(Library, "Game.UI.QuietInBackground", false); // No sound while another window is active
        public BoolVar LifeAsNumbers       { get; } = new(Library, "Game.UI.LifeAsNumbers", false); // Life points as a number on the portraits
        public BoolVar DarkTextWindows     { get; } = new(Library, "Game.UI.DarkTextWindows", false); // Text windows let less of the background through
        public BoolVar QuietAnimals        { get; } = new(Library, "Game.UI.QuietAnimals", false); // Quieter animals in the background noise

        public TransitionsVars Transitions { get; } = new();
        public class TransitionsVars
        {
            public FloatVar DefaultTransitionTimeSeconds      { get; } = new(Library, "Game.UI.Transitions.DefaultTransitionTimeSeconds", 0.35f);
            public FloatVar DiscardItemGravity                { get; } = new(Library, "Game.UI.Transitions.DiscardItemGravity", 9.8f);
            public FloatVar DiscardItemMaxInitialX            { get; } = new(Library, "Game.UI.Transitions.DiscardItemMaxInitialX", 2.0f);
            public FloatVar DiscardItemMaxInitialY            { get; } = new(Library, "Game.UI.Transitions.DiscardItemMaxInitialY", 2.2f);
            public FloatVar InventoryChangLerpSeconds         { get; } = new(Library, "Game.UI.Transitions.InventoryChangLerpSeconds", 0.25f);
            public FloatVar ItemMovementTransitionTimeSeconds { get; } = new(Library, "Game.UI.Transitions.ItemMovementTransitionTimeSeconds", 0.2f);
            public IntVar   MaxDiscardTransitions             { get; } = new(Library, "Game.UI.Transitions.MaxDiscardTransitions", 24);
        }
    }

    public VisualVars Visual { get; } = new();
    public class VisualVars // added Vars suffix to avoid clashing with UAlbion.Api.Visual namespace etc
    {
        public Camera2DVars Camera2D { get; } = new();
        public class Camera2DVars
        {
            public FloatVar LerpRate    { get; } = new(Library, "Game.Visual.Camera2D.LerpRate", 3.0f);
            public FloatVar Zoom        { get; } = new(Library, "Game.Visual.Camera2D.Zoom", 3.0f); // Screen pixels per pixel of the graphics
            public FloatVar TileOffsetX { get; } = new(Library, "Game.Visual.Camera2D.TileOffsetX", 0.0f);
            public FloatVar TileOffsetY { get; } = new(Library, "Game.Visual.Camera2D.TileOffsetY", 0.0f);
        }
    }
}