using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;
using UAlbion.Api;
using UAlbion.Api.Visual;
using UAlbion.Config;
using UAlbion.Core.Events;
using UAlbion.Core.Visual;
using UAlbion.Formats.Assets.Maps;
using UAlbion.Formats.Ids;
using UAlbion.Formats.MapEvents;
using UAlbion.Game.State;

namespace UAlbion.Game.Entities.Map2D;

/// <summary>
/// Optional: lets the light sources of a 2D map shine.
/// - Fires, candles and torches light up the room and the rest of it gets a bit darker.
/// - Water in rooms throws moving patterns of light around it.
/// - The lamps and screens of the Toronto light up the corridors and cabins.
/// - The plants that "gleam in fascinating shades of color" according to the game glow at night.
/// Fire and water are found by looking at the tiles: they are animated, and their changing pixels have the right colours.
/// With the option for soft shadows the light is calculated again whenever somebody moves, see RadianceCascades.
/// The results are pictures with a few pixels per tile that lie over the map, so they hardly cost any time while playing.
/// </summary>
public class MapLights2D : GameComponent
{
    enum LightKind { None, Fire, Water, Channel, Plant, SmallPlant, Flower, Lamp, Material }

    const int PixelsPerTile = 4;
    const float FireRadius = 7.0f; // Tiles
    const float WaterRadius = 5.5f;
    const float ChannelRadius = 3.5f; // Narrow, so the light stays close to them
    const float PlantRadius = 3.0f;
    const float SmallPlantRadius = 2.2f;
    const float ShadowDensity = 1.1f; // How much a solid tile holds back the light
    const float Darkness = 0.34f;
    const float MaxLampRadius = 6.5f;
    const float LampDarkness = 0.42f;
    const float LampGlow = 0.34f;
    const float FireGlow = 0.32f;
    const float WaterGlow = 0.50f;
    const float WaterMist = 0.15f;
    const float PlantGlow = 0.42f;
    const int MinFrames = 3;
    const int WaterFrames = 8;
    const float WaterFramesPerSecond = 0.5f;
    // The lamps of the Toronto (images in Tileset.Toronto): light tubes on the walls and on the pillars, bedside lamps, screens
    static readonly Dictionary<int, (Vector3 Colour, float Radius, float Strength)> TorontoLamps = new()
    {
        [66] = (new(205, 230, 255), 6.5f, 1.3f),
        [1494] = (new(205, 230, 255), 5.0f, 0.8f),
        [1503] = (new(205, 230, 255), 5.0f, 0.8f),
        [358] = (new(70, 185, 255), 5.0f, 1.2f),
        [766] = (new(255, 200, 90), 3.0f, 0.5f),
        [768] = (new(255, 120, 60), 3.0f, 0.5f),
        [769] = (new(255, 140, 70), 3.0f, 0.5f),
        [809] = (new(120, 170, 255), 3.0f, 0.5f),
        [811] = (new(200, 200, 140), 3.0f, 0.5f),
        [814] = (new(200, 200, 140), 3.0f, 0.5f),
    };
    // For the soft shadows
    const float SoftDarkness = 0.47f; // More than otherwise, so that the shadows can be seen
    const float SolidDensity = 0.35f; // per pixel
    const float BodyDensity = 1.0f;
    const float BodyRadius = 2.0f; // Pixels
    const float AirDensity = 0.03f;
    const int LampHeight = 2; // Lamps hang this many tiles over the ground, the wall below them doesn't hold back their light
    const int SoftMargin = 5; // Tiles around the visible part of the map, for lights that are just out of sight
    const int SoftStep = 2; // The size and position of the picture are a multiple of this, in tiles
    const int MaxSoftPixels = 200 * 200;
    static readonly Vector2 BodyOffset = new(0.5f, 0.75f);
    const float WaterClearness = 0.5f; // The water is only covered by this part of the glow, so that its ground can be seen
    const float SoftInterval = 0.03f; // Seconds
    const int SoftRepeats = 10; // It takes a few rounds until the light that is thrown back is complete

    static readonly Vector3 FireColour = new(255, 135, 35);
    static readonly Vector3 WaterColour = new(110, 225, 235);
    static readonly Vector3 MistColour = new(205, 235, 240);
    static readonly Vector3 SmallPlantColour = new(255, 200, 95);
    static readonly Vector3 FlowerColour = new(255, 185, 105); // Light orange, softer than a fire
    static readonly Vector3[] PlantColours = [new(120, 255, 90), new(255, 170, 40), new(60, 220, 230)];

    // The orange flowers in the houses of the Iskai (images in Tileset.Indoors)
    static readonly Dictionary<int, float> Flowers = new()
    {
        [2608] = 1.0f, [2617] = 0.8f, // The hearts of the two large ones
        [2627] = 0.5f, [2628] = 0.3f, [2630] = 0.5f, [2631] = 0.6f, [2634] = 0.4f, // Climbing plant
        [2649] = 0.6f, [2650] = 0.6f, [2652] = 0.6f, [2653] = 0.4f, [2654] = 0.4f, // Beside the fountains
    };

    readonly LogicalMap2D _map;
    readonly ITileGraphics _tileset;
    readonly Vector2 _tileSize;
    readonly Dictionary<TileData, (LightKind Kind, float Strength)> _lights = [];
    MaterialTable _materials; // Candles and everything else that can't be recognised, see materials.csv
    readonly List<BatchLease<SpriteKey, SpriteInfo>> _leases = [];
    BatchLease<SpriteKey, SpriteInfo> _fire;
    BatchLease<SpriteKey, SpriteInfo> _water;
    BatchLease<SpriteKey, SpriteInfo> _plants;
    BatchLease<SpriteKey, SpriteInfo> _lamps;
    readonly Dictionary<int, List<(int Pixel, float Distance)>> _lampAreas = [];
    (LightKind Kind, float Strength)[] _tileLights; // What the pictures were made for
    TileData[] _tileLamps;
    Vector3[] _lampLight;
    RadianceCascades _soft;
    Vector4[] _softTiles; // Light and density of every tile
    (int X, int Y) _softOrigin; // of the calculation, in tiles
    Task _softJob;
    int _softState;
    int _softRepeats;
    float _softTimer;
    bool _dirty;
    bool _isEnabled;
    bool _isSoft;
    bool _isNew; // Calculated by the graphics card, see LightFieldRenderer
    List<(Vector2 Position, float Radius, Vector3 Colour, bool IsFire)> _newLights;
    float[] _glowParts; // Less over the water
    float _time;

    public MapLights2D(LogicalMap2D map, ITileGraphics tileset, Vector2 tileSize)
    {
        _map = map ?? throw new ArgumentNullException(nameof(map));
        _tileset = tileset ?? throw new ArgumentNullException(nameof(tileset));
        _tileSize = tileSize;
        On<EngineUpdateEvent>(e => Update(e.DeltaSeconds));
        On<BackendChangedEvent>(_ => _dirty = true);
    }

    protected override void Subscribed()
    {
        Current = this;
        _map.Dirty += OnMapChanged;
        _dirty = true;
    }

    protected override void Unsubscribed()
    {
        _map.Dirty -= OnMapChanged;
        if (Current == this)
            Current = null;
        Clear();
    }

    /// <summary>The lights of the map that is shown at the moment, for smoke and sparks</summary>
    public static MapLights2D Current { get; private set; }
    public Vector2 TileSize => _tileSize;

    const int LightWidth = 384;
    const int LightHeight = 256;
    readonly uint[] _softPixels = new uint[2 * LightWidth * LightHeight];

    /// <summary>Is there light that the shader has to put together with the picture?</summary>
    public bool HasLight => _softTiles != null && LightArea.Z > 0;
    public bool IsNew => Scene != null;
    public LightScene2D Scene { get; private set; }
    public double OldMilliseconds { get; private set; } // of the older light, for the comparison
    public static SimpleTexture<uint> LightPicture { get; } = CreateLightPicture();
    public Vector4 LightArea { get; private set; } // Upper left corner on the map, size in cells
    public Vector4 LightInfo { get; private set; } // Size of a cell, darkness, relief (1 = metal), 1 = fire that flickers a little

    static SimpleTexture<uint> CreateLightPicture()
    {
        var texture = new SimpleTexture<uint>(null, "SoftLight", LightWidth, 2 * LightHeight);
        texture.AddRegion(0, 0, LightWidth, 2 * LightHeight);
        return texture;
    }
    List<(Vector2 Position, float Strength)> _fireTiles;

    /// <summary>The middle of every fire of the map in tiles. Tiles next to each other are one fire.</summary>
    public IReadOnlyList<(Vector2 Position, float Strength)> GetFires()
    {
        if (_fireTiles != null)
            return _fireTiles;

        _fireTiles = [];
        for (int y = 0; y < _map.Height; y++)
        {
            for (int x = 0; x < _map.Width; x++)
            {
                var ((kind, strength), _) = GetTileLight(x, y);
                if (kind != LightKind.Fire)
                    continue;

                var position = new Vector2(x + 0.5f, y + 0.5f);
                int near = _fireTiles.FindIndex(f => Vector2.Distance(f.Position, position) < 1.6f);
                if (near < 0)
                    _fireTiles.Add((position, strength));
                else if (strength > _fireTiles[near].Strength)
                    _fireTiles[near] = (position, strength);
            }
        }

        return _fireTiles;
    }

    void OnMapChanged(object _, DirtyTileEventArgs args)
    {
        if (_dirty || _tileLights == null || args.Type is not (IconChangeType.Underlay or IconChangeType.Overlay))
            return;

        int index = _map.Index(args.X, args.Y);
        if (index < 0 || index >= _tileLights.Length)
            return;

        // Doors open and close all the time, but most changes don't concern the light. And the broken lamps of the Toronto
        // flicker several times per second, so only the surroundings of the lamp are painted again.
        var (light, lamp) = GetTileLight(args.X, args.Y);
        if (light == _tileLights[index] && lamp == _tileLamps[index])
        {
            if (_softTiles != null) // For example a door
                UpdateSoftTiles(args.X, args.Y);
            return;
        }

        if (_softTiles != null)
        {
            _tileLights[index] = light;
            _tileLamps[index] = lamp;
            UpdateSoftTiles(args.X, args.Y);
            return;
        }

        if (_lamps == null || light.Kind is not (LightKind.None or LightKind.Lamp) || _tileLights[index].Kind is not (LightKind.None or LightKind.Lamp))
        {
            _dirty = true;
            return;
        }

        var texture = (SimpleTexture<uint>)_lamps.Key.Texture;
        var pixels = texture.GetMutableLayerBuffer(0).Buffer;
        foreach (var (pixel, distance) in GetLampArea(args.X, args.Y))
        {
            if (GetLamp(_tileLamps[index]) is { } before) _lampLight[pixel] -= GetLampLight(before, distance);
            if (GetLamp(lamp) is { } after) _lampLight[pixel] += GetLampLight(after, distance);
            pixels[pixel] = PaintLamp(_lampLight[pixel]);
        }

        _tileLights[index] = light;
        _tileLamps[index] = lamp;
        Raise(new TextureDirtyEvent(texture));
    }

    ((LightKind Kind, float Strength) Light, TileData Lamp) GetTileLight(int x, int y)
    {
        var overlay = _map.GetOverlay(x, y);
        var light = GetLight(overlay);
        if (light.Kind != LightKind.None)
            return (light, light.Kind == LightKind.Lamp ? overlay : null);

        var underlay = _map.GetUnderlay(x, y);
        light = GetLight(underlay);
        return (light, light.Kind == LightKind.Lamp ? underlay : null);
    }

    static Vector3 GetLampLight((Vector3 Colour, float Radius, float Strength) lamp, float distance)
    {
        float amount = Math.Max(0, 1 - distance / lamp.Radius);
        return lamp.Strength * amount * amount * lamp.Colour / 255;
    }

    void Clear()
    {
        foreach (var lease in _leases)
            lease.Dispose();
        _leases.Clear();
        _fire = _water = _plants = _lamps = null;
        LightArea = Vector4.Zero;
        _soft = null; // If it's still being calculated the result is not used any more
        _softJob = null;
        _softTiles = null;
        Scene = null;
        _newLights = null;
    }

    void Update(float seconds)
    {
        bool isEnabled = ReadVar(V.Game.Graphics.LightSources);
        bool isNew = isEnabled && !_map.UseSmallSprites && ReadVar(V.Game.Graphics.NewLight) && TryResolve<ILightTimes>() is { IsWorking: true };
        bool isSoft = isEnabled && !_map.UseSmallSprites && (isNew || ReadVar(V.Game.Graphics.SoftShadows) || ReadVar(V.Game.Graphics.CompareLight));
        if (isEnabled != _isEnabled || isSoft != _isSoft || isNew != _isNew || _dirty)
        {
            _isNew = isNew;
            _isEnabled = isEnabled;
            _isSoft = isSoft;
            _dirty = false;
            Clear();
            if (isEnabled)
                Build();
        }

        _time += seconds;
        if (_softTiles != null)
        {
            if (Scene != null)
                UpdateNewLight();
            else
                UpdateSoftLight(seconds);
        }

        if (_fire != null) // Flickers a little
            Draw(_fire, 0, 0, 0.95f + 0.05f * MathF.Sin(_time * 9.0f) * MathF.Sin(_time * 5.3f));

        if (_lamps != null)
            Draw(_lamps, 0, 0, 1);

        if (_water != null) // Fades from one picture to the next
        {
            float frame = _time * WaterFramesPerSecond % WaterFrames;
            float fade = frame - MathF.Floor(frame);
            Draw(_water, 0, (int)frame % WaterFrames, 1 - fade);
            Draw(_water, 1, ((int)frame + 1) % WaterFrames, fade);
        }

        if (_plants != null) // Outside only visible at night, with a slow pulse
        {
            float night = _map.UseSmallSprites ? TryResolve<IPaletteManager>()?.Blend ?? 0 : 1;
            Draw(_plants, 0, 0, night * (0.85f + 0.15f * MathF.Sin(_time * 1.3f)));
        }
    }

    void Draw(BatchLease<SpriteKey, SpriteInfo> lease, int index, int frame, float opacity) =>
        lease.Update(index, new SpriteInfo(
            SpriteFlags.TopLeft.SetOpacity(opacity),
            Vector3.Zero,
            _tileSize * new Vector2(_map.Width, _map.Height),
            lease.Key.Texture.Regions[frame]));

    void Build()
    {
        // The fires and the water outside don't light up anything, there the sun is shining or the sea is too large
        bool isOutdoors = _map.UseSmallSprites;
        LoadMaterials();
        int width = _map.Width * PixelsPerTile, height = _map.Height * PixelsPerTile;
        float[] fire = null, water = null;
        Vector3[] plants = null, lamps = null;
        _tileLights = new (LightKind, float)[_map.Width * _map.Height];
        _tileLamps = new TileData[_map.Width * _map.Height];
        int fires = 0, waters = 0, plantCount = 0, lampCount = 0, materialCount = 0;

        for (int y = 0; y < _map.Height; y++)
        {
            for (int x = 0; x < _map.Width; x++)
            {
                var (light, lampTile) = GetTileLight(x, y);
                var (kind, strength) = light;
                _tileLights[_map.Index(x, y)] = light;
                _tileLamps[_map.Index(x, y)] = lampTile;

                var position = new Vector2(x + 0.5f, y + 0.5f);
                switch (kind)
                {
                    case LightKind.Fire when !isOutdoors:
                        fire ??= new float[width * height];
                        AddLight(width, height, position, FireRadius, (i, amount) => fire[i] += strength * 1.5f * amount);
                        fires++;
                        break;

                    case LightKind.Material when !isOutdoors:
                        fire ??= new float[width * height];
                        AddLight(width, height, position, GetTileMaterial(x, y).Radius, (i, amount) => fire[i] += strength * 1.5f * amount);
                        materialCount++;
                        break;

                    case LightKind.Water when !isOutdoors:
                        water ??= new float[width * height];
                        AddLight(width, height, position, WaterRadius, (i, amount) => water[i] += strength * 0.6f * amount);
                        waters++;
                        break;

                    case LightKind.Channel when !isOutdoors:
                        water ??= new float[width * height];
                        AddLight(width, height, position, ChannelRadius, (i, amount) => water[i] += strength * 0.6f * amount);
                        waters++;
                        break;

                    case LightKind.Lamp:
                        lamps ??= new Vector3[width * height];
                        var lamp = GetLamp(lampTile) ?? default;
                        foreach (var (pixel, distance) in GetLampArea(x, y))
                            lamps[pixel] += GetLampLight(lamp, distance);
                        lampCount++;
                        break;

                    case LightKind.Plant:
                        plants ??= new Vector3[width * height];
                        var colour = PlantColours[(x / 3 + y / 3 * 2) % PlantColours.Length]; // Neighbouring plants get different colours
                        AddLight(width, height, position, PlantRadius, (i, amount) => plants[i] += 0.5f * amount * colour);
                        plantCount++;
                        break;

                    case LightKind.SmallPlant or LightKind.Flower:
                        plants ??= new Vector3[width * height];
                        var warm = kind == LightKind.Flower ? FlowerColour : SmallPlantColour;
                        AddLight(width, height, position, SmallPlantRadius, (i, amount) => plants[i] += 1.5f * strength * amount * warm);
                        plantCount++;
                        break;
                }
            }
        }

        Info($"[Light] {_map.Id}: tiles with fire {fires}, water {waters}, glowing plants {plantCount}, lamps {lampCount}, from the table {materialCount}");

        if (_isSoft && (fire != null || lamps != null || water != null))
        {
            _softTiles = new Vector4[_tileLights.Length];
            for (int y = 0; y < _map.Height; y++)
                for (int x = 0; x < _map.Width; x++)
                    _softTiles[_map.Index(x, y)] = GetSoftTile(x, y);
            if (_isNew)
                Scene = new LightScene2D(_map, _tileset, Assets.LoadPalette(_map.PaletteId)?.Entries, GetNewTile);
            fire = null;
            lamps = null;
            plants = null; // Always inside here
        }

        if (fire != null)
            _fire = AddPicture("Fire", width, height, 1, 1, (buffer, _) => PaintFire(buffer, fire, water));
        if (_softTiles != null && WaterMap.HasChannels(_map))
            water = null; // The mist covered whole tiles, also the ground beside the water
        var cover = water == null ? null : GetWaterCover(width, height);
        if (_softTiles != null && water != null)
            Array.Clear(water); // The glow comes from the other calculation, only the mist is left
        if (water != null)
            _water = AddPicture("Water", width, height, WaterFrames, 2, (buffer, frame) => PaintWater(buffer, water, cover, width, frame));
        _lampLight = lamps;
        if (lamps != null)
            _lamps = AddPicture("Lamps", width, height, 1, 1, (buffer, _) => PaintLamps(buffer, lamps));
        _softRepeats = SoftRepeats;
        if (plants != null)
            _plants = AddPicture("Plants", width, height, 1, 1, (buffer, _) => PaintPlants(buffer, plants));
    }

    void UpdateSoftTiles(int changedX, int changedY)
    {
        for (int y = Math.Max(0, changedY - 1); y <= Math.Min(_map.Height - 1, changedY + LampHeight); y++)
            for (int x = Math.Max(0, changedX - 1); x <= Math.Min(_map.Width - 1, changedX + 1); x++)
                _softTiles[_map.Index(x, y)] = GetSoftTile(x, y);
        _softRepeats = SoftRepeats;
        Scene?.Update(changedX, changedY);
        _newLights = null;
    }

    Vector4 GetSoftTile(int x, int y)
    {
        int index = _map.Index(x, y);
        var (kind, strength) = _tileLights[index];
        var light = kind switch
        {
            LightKind.Fire => 9.0f * strength * FireColour / 255,
            LightKind.Material when GetTileMaterial(x, y) is { } material => 9.0f * strength * material.Colour / 255,
            LightKind.Lamp when GetLamp(_tileLamps[index]) is { } lamp => 3.2f * lamp.Strength * lamp.Colour / 255,
            LightKind.Flower => 1.5f * strength * FlowerColour / 255,
            LightKind.Water or LightKind.Channel => 0.18f * strength * WaterColour / 255,
            _ => Vector3.Zero
        };

        if (_map.GetUnderlay(x, y) == null && _map.GetOverlay(x, y) == null)
            return new Vector4(0, 0, 0, 1); // Nothing between the rooms

        return new Vector4(light, kind != LightKind.Flower && IsSolid(x, y) && !IsBelowLamp(x, y) ? SolidDensity : AirDensity);
    }

    bool IsBelowLamp(int x, int y)
    {
        for (int lampY = Math.Max(0, y - LampHeight); lampY <= y; lampY++)
            for (int lampX = Math.Max(0, x - 1); lampX <= Math.Min(_map.Width - 1, x + 1); lampX++)
                if (_tileLights[_map.Index(lampX, lampY)].Kind is LightKind.Lamp or LightKind.Fire)
                    return true;

        return false;
    }

    // What a tile gives off itself. Fires and lamps are points, see GetNewLights.
    (Vector3 Emission, float GlowPart, bool IsLight, bool IsFire, bool IsWater, Vector3? Density) GetNewTile(int x, int y)
    {
        var (kind, strength) = _tileLights[_map.Index(x, y)];
        bool isWater = kind is LightKind.Water or LightKind.Channel;
        var emission = kind switch
        {
            LightKind.Flower => 0.35f * strength * FlowerColour / 255,
            LightKind.Water or LightKind.Channel => 0.035f * strength * WaterColour / 255,
            _ => Vector3.Zero
        };
        // In the houses of the Iskai the shader looks at every pixel, because the tiles have edges and ground in them too
        float glowPart = isWater && !WaterMap.HasChannels(_map) ? WaterClearness : 1;
        return (emission, glowPart, kind != LightKind.None, kind == LightKind.Fire, isWater, GetTileMaterial(x, y)?.Density);
    }

    LightScene2D _loggedScene;
    List<(Vector2 Position, float Radius, Vector3 Colour, bool IsFire)> GetNewLights()
    {
        var result = new List<(Vector2 Position, float Radius, Vector3 Colour, bool IsFire)>();
        foreach (var (position, strength) in GetFires())
            result.Add((Scene.GetGround((int)position.X, (int)position.Y, false), FireRadius + 1, 2.2f * strength * FireColour / 255, true));

        // Candles often stand close together, then they are one light
        int first = result.Count;
        for (int y = 0; y < _map.Height; y++)
        {
            for (int x = 0; x < _map.Width; x++)
            {
                if (_tileLights[_map.Index(x, y)].Kind != LightKind.Material || GetTileMaterial(x, y) is not { } material)
                    continue;

                var position = Scene.GetGround(x, y, false);
                var colour = 2.2f * _tileLights[_map.Index(x, y)].Strength * material.Colour / 255;
                int near = result.FindIndex(first, l => Vector2.Distance(l.Position, position) < 1.1f);
                if (near < 0)
                    result.Add((position, material.Radius + 1, colour, material.IsFlickering));
                else
                    result[near] = ((result[near].Position + position) / 2, Math.Max(result[near].Radius, material.Radius + 1), Vector3.Max(result[near].Colour, colour), material.IsFlickering);
            }
        }

        first = result.Count;
        for (int y = 0; y < _map.Height; y++)
        {
            for (int x = 0; x < _map.Width; x++)
            {
                if (GetLamp(_tileLamps[_map.Index(x, y)]) is not { } lamp)
                    continue;

                var position = Scene.GetGround(x, y, true);
                var colour = 1.6f * lamp.Strength * lamp.Colour / 255;
                int near = result.FindIndex(first, l => Vector2.Distance(l.Position, position) < 1.1f); // The same tube
                if (near < 0)
                    result.Add((position, lamp.Radius + 1, colour, false));
                else
                    result[near] = ((result[near].Position + position) / 2, Math.Max(result[near].Radius, lamp.Radius + 1), Vector3.Max(result[near].Colour, colour), false);
            }
        }

        if (_loggedScene == Scene) // Only once, not whenever a lamp flickers
            return result;

        _loggedScene = Scene;
        Info($"[Light] {_map.Id}: {string.Join(" ", result.Select(l => $"{(l.IsFire ? "fire" : "lamp")} {l.Position.X:0.0},{l.Position.Y:0.0}"))}");
        return result;
    }

    void UpdateNewLight()
    {
        if (TryResolve<ICameraProvider>()?.Camera is not OrthographicCamera camera)
            return;

        const int cells = LightScene2D.CellsPerTile;
        const int maxWidth = 64, maxHeight = 48; // Tiles
        const float bodyRadius = 0.26f, bodyDensity = 0.7f;
        var middle = new Vector2(camera.Position.X, camera.Position.Y) / _tileSize;
        var half = camera.Viewport / camera.Magnification / _tileSize / 2 + new Vector2(SoftMargin);
        int width = GetSize(half.X, _map.Width, maxWidth), height = GetSize(half.Y, _map.Height, maxHeight);
        Scene.Window = (GetWindowStart(middle.X, width, _map.Width) * cells, GetWindowStart(middle.Y, height, _map.Height) * cells, width * cells, height * cells);

        _newLights ??= GetNewLights();
        var lights = new List<(Vector4 Position, Vector4 Colour)>();
        foreach (var (position, radius, colour, isFire) in _newLights)
        {
            var distance = Vector2.Abs(position - middle) - half - new Vector2(radius - SoftMargin);
            if (distance.X > 0 || distance.Y > 0)
                continue;

            float phase = position.X * 1.7f + position.Y * 2.3f; // Every fire flickers on its own
            float strength = isFire ? 0.93f + 0.07f * MathF.Sin(_time * 9.0f + phase) * MathF.Sin(_time * 5.3f + phase) : 1;
            lights.Add((new Vector4(position * cells, radius * cells, 0), new Vector4(strength * colour, 0)));
        }

        var centre = middle * cells;
        lights.Sort((a, b) => GetDistance(a.Position).CompareTo(GetDistance(b.Position)));
        Scene.Lights = lights;

        var people = new List<Vector4>();
        foreach (var body in GetBodies())
            if (Math.Abs(body.X - middle.X) < half.X && Math.Abs(body.Y - middle.Y) < half.Y)
                people.Add(new Vector4(body * cells, bodyRadius * cells, bodyDensity));
        Scene.People = people;

        LightArea = new Vector4(Scene.Window.X * _tileSize.X / cells, Scene.Window.Y * _tileSize.Y / cells, Scene.Window.Width, Scene.Window.Height);
        LightInfo = new Vector4(_tileSize.X / cells, SoftDarkness, GetRelief(), ReadVar(V.Game.Graphics.LightHaze) / 100.0f);
        return;

        float GetDistance(Vector4 light) => Vector2.DistanceSquared(new Vector2(light.X, light.Y), centre);
        static int GetSize(float half, int mapSize, int max) =>
            Math.Min(max, Math.Min(((int)MathF.Ceiling(2 * half) + SoftStep) / SoftStep, (mapSize + SoftStep - 1) / SoftStep) * SoftStep);
        static int GetWindowStart(float middle, int size, int mapSize) =>
            Math.Clamp((int)MathF.Round((middle - size / 2.0f) / SoftStep) * SoftStep, 0, Math.Max(0, (mapSize - size + SoftStep - 1) / SoftStep * SoftStep));
    }

    float GetRelief() => ReadVar(V.Game.Graphics.BumpMapping) ? _map.TileData.Id == Base.Tileset.Toronto ? 1 : 0.35f : 0;

    void UpdateSoftLight(float seconds)
    {
        if (_softJob is { IsCompleted: true })
        {
            _softJob = null;
            ShowSoftLight();
        }

        _softTimer += seconds;
        if (_softJob == null && _softTimer >= SoftInterval && PrepareSoftLight())
        {
            _softTimer = 0;
            var soft = _soft;
            var glowParts = _glowParts;
            _softJob = Task.Run(() => // Takes longer than a frame may take
            {
                long start = System.Diagnostics.Stopwatch.GetTimestamp();
                soft.Calculate();
                OldMilliseconds = System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                PaintSoftLight(soft, glowParts);
            });
        }

    }

    // Collects everything that gives off or holds back light. Returns false if there is nothing to be done.
    bool PrepareSoftLight()
    {
        if (TryResolve<ICameraProvider>()?.Camera is not OrthographicCamera camera)
            return false;

        // The visible part of the map
        var middle = new Vector2(camera.Position.X, camera.Position.Y) / _tileSize;
        var half = camera.Viewport / camera.Magnification / _tileSize / 2 + new Vector2(SoftMargin);
        int width = ((int)MathF.Ceiling(2 * half.X) + SoftStep - 1) / SoftStep * SoftStep;
        int height = ((int)MathF.Ceiling(2 * half.Y) + SoftStep - 1) / SoftStep * SoftStep;
        width = Math.Min(width, (_map.Width + SoftStep - 1) / SoftStep * SoftStep);
        height = Math.Min(height, (_map.Height + SoftStep - 1) / SoftStep * SoftStep);
        width = Math.Min(width, LightWidth / PixelsPerTile);
        height = Math.Min(height, LightHeight / PixelsPerTile);
        while (width * height * PixelsPerTile * PixelsPerTile > MaxSoftPixels) // Very large windows only get the middle part
        {
            width -= width > height ? SoftStep : 0;
            height -= width <= height ? SoftStep : 0;
        }

        var origin = (X: GetStart(middle.X, width, _map.Width), Y: GetStart(middle.Y, height, _map.Height));
        if (_soft == null || _soft.Width != width * PixelsPerTile || _soft.Height != height * PixelsPerTile)
        {
            _soft = new RadianceCascades(width * PixelsPerTile, height * PixelsPerTile);
            _softOrigin = origin;
            _softRepeats = SoftRepeats;
        }
        else if (origin != _softOrigin)
        {
            _soft.Scroll((origin.X - _softOrigin.X) * PixelsPerTile, (origin.Y - _softOrigin.Y) * PixelsPerTile);
            _softOrigin = origin;
            _softRepeats = SoftRepeats;
        }

        var bodies = GetBodies();
        int state = 17;
        foreach (var body in bodies)
            state = HashCode.Combine(state, (int)(body.X * 2 * PixelsPerTile), (int)(body.Y * 2 * PixelsPerTile));
        if (state != _softState)
        {
            _softState = state;
            _softRepeats = SoftRepeats;
        }

        if (_softRepeats <= 0)
            return false;
        _softRepeats--;

        var scene = _soft.Scene;
        if (_glowParts?.Length != scene.Length)
            _glowParts = new float[scene.Length];
        for (int y = 0; y < _soft.Height; y++)
        {
            for (int x = 0; x < _soft.Width; x++)
            {
                int tileX = origin.X + x / PixelsPerTile, tileY = origin.Y + y / PixelsPerTile;
                if (tileX >= _map.Width || tileY >= _map.Height)
                {
                    scene[y * _soft.Width + x] = new Vector4(0, 0, 0, 1);
                    continue;
                }

                int index = _map.Index(tileX, tileY);
                var value = _softTiles[index];
                if (_tileLights[index].Kind is LightKind.Fire or LightKind.Lamp or LightKind.Material) // Small and bright, that makes clearer shadows
                {
                    bool isMiddle = x % PixelsPerTile is 1 or 2 && y % PixelsPerTile is 1 or 2;
                    value = new Vector4(isMiddle ? 4 * new Vector3(value.X, value.Y, value.Z) : Vector3.Zero, value.W);
                }

                scene[y * _soft.Width + x] = value;
                _glowParts[y * _soft.Width + x] = _tileLights[index].Kind is LightKind.Water or LightKind.Channel ? WaterClearness : 1;
            }
        }

        foreach (var body in bodies)
        {
            var position = (body - new Vector2(origin.X, origin.Y)) * PixelsPerTile;
            for (int y = Math.Max(0, (int)(position.Y - BodyRadius)); y <= Math.Min(_soft.Height - 1, (int)(position.Y + BodyRadius)); y++)
                for (int x = Math.Max(0, (int)(position.X - BodyRadius)); x <= Math.Min(_soft.Width - 1, (int)(position.X + BodyRadius)); x++)
                    if (Vector2.Distance(new Vector2(x + 0.5f, y + 0.5f), position) < BodyRadius)
                        scene[y * _soft.Width + x].W += BodyDensity;
        }

        return true;

        static int GetStart(float middle, int size, int mapSize) =>
            Math.Clamp((int)MathF.Round((middle - size / 2.0f) / SoftStep) * SoftStep, 0, Math.Max(0, (mapSize - size + SoftStep - 1) / SoftStep * SoftStep));
    }

    // Where people stand, in tiles
    List<Vector2> GetBodies()
    {
        var result = new List<Vector2>();
        if (TryResolve<IParty>() is { } party)
        {
            foreach (var member in party.StatusBarOrder)
            {
                var position = member.GetPosition();
                result.Add(new Vector2(position.X, position.Y) + BodyOffset);
            }
        }

        if (TryResolve<IGameState>() is not { } game)
            return result;

        for (int i = 0; i < Math.Min(_map.Npcs.Count, game.Npcs.Count); i++)
        {
            var npc = game.Npcs[i];
            if (npc == null || npc.Id.IsNone && npc.SpriteOrGroup.IsNone || game.IsNpcDisabled(MapId.None, (byte)i))
                continue;
            result.Add(new Vector2(npc.PixelX, npc.PixelY) / _tileSize + BodyOffset);
        }

        return result;
    }

    // How much of every pixel is water, with a soft edge
    float[] GetWaterCover(int width, int height)
    {
        var result = new float[width * height];
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                int count = 0;
                for (int dy = -1; dy <= 1; dy++)
                    for (int dx = -1; dx <= 1; dx++)
                        if (IsWater(x + dx, y + dy))
                            count++;
                result[y * width + x] = IsWater(x, y) ? count / 9.0f : 0;
            }
        }

        return result;

        bool IsWater(int x, int y) =>
            x >= 0 && y >= 0 && x < width && y < height
            && _tileLights[_map.Index(x / PixelsPerTile, y / PixelsPerTile)].Kind is LightKind.Water or LightKind.Channel;
    }

    // The light of the visible part for the shader (FullscreenQuadSF.frag): the upper half is the colour and strength, the lower half
    // says where the light comes from and how much of the glow is shown
    void PaintSoftLight(RadianceCascades soft, float[] glowParts)
    {
        var target = _softPixels;
        for (int y = 0; y < soft.Height; y++)
        {
            for (int x = 0; x < soft.Width; x++)
            {
                int i = y * soft.Width + x;
                var light = Vector3.Max(soft.Result[i], Vector3.Zero);
                float peak = Math.Max(light.X, Math.Max(light.Y, light.Z));
                target[y * LightWidth + x] = peak < 0.0001f ? 0 : Pack(light / peak * 255, peak / (1 + peak));
                var direction = (Vector2.Clamp(soft.Direction[i], -Vector2.One, Vector2.One) + Vector2.One) * 127.5f;
                target[(LightHeight + y) * LightWidth + x] = Pack(new Vector3(direction.X, direction.Y, glowParts[i] * 255), 1);
            }
        }
    }

    void ShowSoftLight()
    {
        _softPixels.CopyTo(LightPicture.GetMutableLayerBuffer(0).Buffer);
        var pixel = _tileSize / PixelsPerTile;
        LightArea = new Vector4(_softOrigin.X * _tileSize.X, _softOrigin.Y * _tileSize.Y, _soft.Width, _soft.Height);
        LightInfo = new Vector4(pixel.X, SoftDarkness, GetRelief(), GetFires().Count > 0 ? 1 : 0);
        Raise(new TextureDirtyEvent(LightPicture));
    }

    delegate void PaintMethod(Span<uint> buffer, int frame);

    BatchLease<SpriteKey, SpriteInfo> AddPicture(string name, int width, int height, int frames, int instances, PaintMethod paint)
    {
        var texture = new SimpleTexture<uint>(new SpriteId(AssetType.CoreGfx, 994 + _leases.Count), "MapLights" + name, width, height * frames);
        for (int i = 0; i < frames; i++)
        {
            texture.AddRegion(0, i * height, width, height);
            paint(texture.GetMutableLayerBuffer(0).Buffer.Slice(i * width * height, width * height), i);
        }

        var key = new SpriteKey(texture, SpriteSampler.TriLinear, DrawLayer.Info - 1, SpriteKeyFlags.NoDepthTest);
        var lease = Resolve<IBatchManager<SpriteKey, SpriteInfo>>().Borrow(key, instances, this);
        _leases.Add(lease);
        return lease;
    }

    static uint Pack(Vector3 colour, float alpha) =>
        ApiUtil.PackColor((byte)colour.X, (byte)colour.Y, (byte)colour.Z, (byte)(Math.Clamp(alpha, 0, 1) * 255));

    static void PaintFire(Span<uint> buffer, float[] fire, float[] water)
    {
        for (int i = 0; i < buffer.Length; i++)
        {
            float light = 1 - MathF.Exp(-fire[i]);
            float brightness = 1 - MathF.Exp(-fire[i] - (water?[i] ?? 0)); // It's not dark at the water either
            float dark = Darkness * (1 - brightness) * (1 - brightness);
            float glow = FireGlow * light * light;

            // One picture for both: first the darkness, then the glow over it
            float alpha = 1 - (1 - glow) * (1 - dark);
            buffer[i] = Pack(alpha > 0 ? FireColour * glow / alpha : Vector3.Zero, alpha);
        }
    }

    // The glow lies evenly around the water, the mist only drifts directly above it
    static void PaintWater(Span<uint> buffer, float[] water, float[] cover, int width, int frame)
    {
        float phase = frame * 2 * MathF.PI / WaterFrames; // The last picture leads back to the first one
        for (int i = 0; i < buffer.Length; i++)
        {
            float light = 1 - MathF.Exp(-water[i]);
            float glow = WaterGlow * 0.45f * light * (1 - (1 - WaterClearness) * cover[i]);
            float mist = 0;
            if (cover[i] > 0)
            {
                int x = i % width, y = i / width;
                float wisps =
                    (0.5f + 0.5f * MathF.Sin(x * 0.23f + 1.7f * MathF.Sin(y * 0.19f + phase) + 0.8f * MathF.Sin((x + y) * 0.13f - phase)))
                    * (0.5f + 0.5f * MathF.Sin(y * 0.37f - 1.3f * MathF.Sin(x * 0.17f + phase)));
                wisps = Math.Clamp((wisps - 0.3f) / 0.6f, 0, 1);
                mist = WaterMist * cover[i] * wisps * wisps * (3 - 2 * wisps);
            }

            float alpha = 1 - (1 - glow) * (1 - mist);
            if (alpha > 0.005f)
                buffer[i] = Pack(Vector3.Lerp(WaterColour, MistColour, mist / (mist + glow)), alpha);
        }
    }

    static void PaintLamps(Span<uint> buffer, Vector3[] lamps)
    {
        for (int i = 0; i < buffer.Length; i++)
            buffer[i] = PaintLamp(lamps[i]);
    }

    static uint PaintLamp(Vector3 lamps, float darkness = LampDarkness, float glowPart = 1)
    {
        float peak = Math.Max(lamps.X, Math.Max(lamps.Y, lamps.Z));
        if (peak < 0.001f)
            return Pack(Vector3.Zero, darkness);

        float light = 1 - MathF.Exp(-peak);
        float dark = darkness * (1 - light) * (1 - light);
        float glow = glowPart * LampGlow * light * light;
        float alpha = 1 - (1 - glow) * (1 - dark); // First the darkness, then the glow over it
        return Pack(Vector3.Max(lamps, Vector3.Zero) / peak * 255 * glow / alpha, alpha);
    }

    static void PaintPlants(Span<uint> buffer, Vector3[] plants)
    {
        for (int i = 0; i < buffer.Length; i++)
        {
            float peak = Math.Max(plants[i].X, Math.Max(plants[i].Y, plants[i].Z)) / 255;
            if (peak > 0)
                buffer[i] = Pack(plants[i] / peak, PlantGlow * (1 - MathF.Exp(-peak)));
        }
    }

    (LightKind Kind, float Strength) GetLight(TileData tile)
    {
        if (tile == null || tile.NoDraw)
            return (LightKind.None, 0);

        if (_lights.TryGetValue(tile, out var result))
            return result;

        result = (LightKind.None, 0);
        if (GetMaterial(tile)?.Strength is { } ownStrength) // The table comes first, 0 = no light
            result = ownStrength > 0 ? (LightKind.Material, ownStrength) : result;
        else if (IsGlowingPlant(tile))
            result = (LightKind.Plant, 1);
        else if (GetSmallPlant(tile) is > 0 and var plantStrength)
            result = (LightKind.SmallPlant, plantStrength);
        else if (_map.TileData.Id == Base.Tileset.Indoors && Flowers.TryGetValue(tile.ImageNumber, out float flowerStrength))
            result = (LightKind.Flower, flowerStrength);
        else if (GetLamp(tile) != null)
            result = (LightKind.Lamp, 1);
        else if (IsIskaiWater(tile, out bool isPond))
            result = isPond ? (LightKind.Water, _map.Id == Base.Map.HunterClanDownstairs ? 0.1f : 0.4f) // That one is described as sewage
                : (LightKind.Channel, 0.7f);
        else if (tile.FrameCount >= MinFrames
            && _tileset.Texture is IReadOnlyTexture<byte> texture
            && tile.ImageNumber + tile.FrameCount <= texture.Regions.Count
            && Assets.LoadPalette(_map.PaletteId) is { } palette)
        {
            result = Measure(texture, tile, palette.Entries);
        }

        _lights[tile] = result;
        return result;
    }

    TileMaterial GetMaterial(TileData tile) =>
        tile == null || tile.NoDraw ? null : _materials?.Get(_map.TileData.Id.Id, tile.ImageNumber, _map.Id.Id);

    TileMaterial GetTileMaterial(int x, int y) => GetMaterial(_map.GetOverlay(x, y)) ?? GetMaterial(_map.GetUnderlay(x, y));

    // Again for every map and whenever the light is switched, so changes can be seen without starting the game again
    void LoadMaterials()
    {
        _lights.Clear();
        var path = Resolve<IPathResolver>().ResolvePath("$(MODS)/Common/materials.csv");
        var disk = Resolve<IFileSystem>();
        if (!disk.FileExists(path))
        {
            _materials = null;
            return;
        }

        try
        {
            _materials = MaterialTable.Parse(disk.ReadAllLines(path), x => Warn($"[Light] materials.csv, {x}"));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Warn($"[Light] materials.csv can't be read, is it open in Excel? {e.Message}"); // The last table stays
        }
    }

    // The round plants with coloured rings
    bool IsGlowingPlant(TileData tile)
    {
        var id = _map.TileData.Id;
        if (id == Base.Tileset.Outdoors) return tile.ImageNumber is (>= 1514 and <= 1526) or (>= 1558 and <= 1560);
        if (id == Base.Tileset.Outdoors2) return tile.ImageNumber is >= 1507 and <= 1521;
        return false;
    }

    // The little yellow plants that look like lamps. They are painted with colours that the night palettes leave bright.
    float GetSmallPlant(TileData tile)
    {
        var id = _map.TileData.Id;
        int first = id == Base.Tileset.Outdoors ? 545 : id == Base.Tileset.Outdoors2 ? 497 : -1;
        int index = tile.ImageNumber - first;
        return first < 0 || index is < 0 or > 3 ? 0 : index == 3 ? 0.4f : 0.6f;
    }

    (Vector3 Colour, float Radius, float Strength)? GetLamp(TileData tile) =>
        tile != null && _map.TileData.Id == Base.Tileset.Toronto && TorontoLamps.TryGetValue(tile.ImageNumber, out var lamp)
            ? lamp
            : null;

    // The pixels that a lamp on this tile can reach. Walls make their distance larger.
    List<(int Pixel, float Distance)> GetLampArea(int x, int y)
    {
        int index = _map.Index(x, y);
        if (_lampAreas.TryGetValue(index, out var area))
            return area;

        area = [];
        AddLight(_map.Width * PixelsPerTile, _map.Height * PixelsPerTile, new Vector2(x + 0.5f, y + 0.5f), MaxLampRadius,
            (pixel, amount) =>
            {
                if (amount > 0.001f)
                    area.Add((pixel, MaxLampRadius * (1 - MathF.Sqrt(amount))));
            });
        _lampAreas[index] = area;
        return area;
    }

    bool IsIskaiWater(TileData tile, out bool isPond)
    {
        isPond = false;
        if (_map.TileData.Id != Base.Tileset.Indoors)
            return false;

        int image = tile.ImageNumber;
        isPond = image >= WaterMap.PondImages.From && image <= WaterMap.PondImages.To;
        if (isPond)
            return true;

        foreach (var (from, to) in WaterMap.ChannelImages) // Their water doesn't move, so it can't be recognised by its animation
            if (image >= from && image <= to)
                return true;

        return false;
    }

    static (LightKind, float) Measure(IReadOnlyTexture<byte> texture, TileData tile, uint[] palette)
    {
        var first = texture.GetRegionBuffer(tile.ImageNumber);
        int flames = 0, bright = 0, wet = 0;
        for (int y = 0; y < first.Height; y++)
        {
            for (int x = 0; x < first.Width; x++)
            {
                byte original = first.GetRow(y)[x];
                bool changes = false;
                int hot = 0, white = 0, blue = 0;
                for (int frame = 0; frame < tile.FrameCount; frame++)
                {
                    byte value = texture.GetRegionBuffer(tile.ImageNumber + frame).GetRow(y)[x];
                    changes |= value != original;
                    if (value == 0)
                        continue;

                    var (r, g, b, _) = ApiUtil.UnpackColor(palette[value]);
                    if (r > 150 && g > 50 && r - b > 90 && r >= g) hot++;
                    if (r > 235 && g > 200) white++;
                    if (b > r + 12 && b + 10 >= g) blue++;
                }

                if (!changes)
                    continue;
                if ((hot + white) * 5 > tile.FrameCount * 2) flames++;
                if (white * 4 > tile.FrameCount) bright++;
                if (blue * 2 > tile.FrameCount) wet++;
            }
        }

        // Glowing embers and walls that are lit by a fire don't have really bright pixels
        if (flames >= 12 && bright >= 4)
            return (LightKind.Fire, 0.25f + 0.75f * Math.Min(1, bright / 60.0f));
        if (flames >= 45) // Embers
            return (LightKind.Fire, 0.6f);
        return wet >= 40 ? (LightKind.Water, 1) : (LightKind.None, 0);
    }

    // Fireplaces and basins are solid too, but don't hold back their own light
    bool IsSolid(int x, int y) =>
        _map.GetPassability(_map.Index(x, y)) == Passability.Solid
        && GetLight(_map.GetOverlay(x, y)).Kind == LightKind.None
        && GetLight(_map.GetUnderlay(x, y)).Kind == LightKind.None;

    void AddLight(int width, int height, Vector2 position, float radius, Action<int, float> add)
    {
        int minX = Math.Max(0, (int)((position.X - radius) * PixelsPerTile)), maxX = Math.Min(width - 1, (int)((position.X + radius) * PixelsPerTile));
        int minY = Math.Max(0, (int)((position.Y - radius) * PixelsPerTile)), maxY = Math.Min(height - 1, (int)((position.Y + radius) * PixelsPerTile));
        for (int y = minY; y <= maxY; y++)
        {
            for (int x = minX; x <= maxX; x++)
            {
                var target = new Vector2(x + 0.5f, y + 0.5f) / PixelsPerTile;
                float distance = Vector2.Distance(position, target);
                float amount = 1 - distance / radius;
                if (amount > 0)
                    add(y * width + x, amount * amount * GetTransmission(position, target, distance));
            }
        }
    }

    float GetTransmission(Vector2 from, Vector2 to, float distance)
    {
        const float stepSize = 0.25f;
        const float source = 2.2f; // The fire itself mostly stands on solid tiles
        float solid = 0;
        var direction = distance > 0 ? (to - from) / distance : Vector2.Zero;
        for (float t = source; t < distance; t += stepSize)
        {
            var point = from + direction * t;
            if (IsSolid((int)point.X, (int)point.Y))
                solid += stepSize;
        }

        return MathF.Exp(-ShadowDensity * solid);
    }
}
