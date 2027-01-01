using System;
using System.Collections.Generic;
using System.Numerics;
using UAlbion.Api;
using UAlbion.Api.Visual;
using UAlbion.Config;
using UAlbion.Core.Events;
using UAlbion.Core.Visual;
using UAlbion.Formats.Assets.Labyrinth;
using UAlbion.Formats.Assets.Maps;
using UAlbion.Formats.MapEvents;
using UAlbion.Formats.ScriptEvents;
using UAlbion.Game.Entities.Map2D;
using UAlbion.Game.Events;
using UAlbion.Game.State;

namespace UAlbion.Game.Entities.Map3D;

public class MapRenderable3D : GameComponent
{
    readonly LogicalMap3D _logicalMap;
    readonly LabyrinthData _labyrinthData;
    readonly TilemapRequest _properties;
    // readonly IDictionary<int, IList<int>> _tilesByDistance = new Dictionary<int, IList<int>>();
    readonly HashSet<int> _dirty = [];
    IExtrudedTilemap _tilemap;
    // bool _isSorting;
    bool _fullUpdate = true;
    int _frameCount;
    /// <summary>
    /// Recompute the effective dungeon light (RE 5C): mode = mapFlags &amp; 3; mode 1 →
    /// min(100, max(Light-spell pct, party light-item total)) + Iskai-leader bonus;
    /// other modes are fully lit. The light decides how quickly it gets dark with the distance.
    /// </summary>
    void RecomputeLight()
    {
        if (_tilemap == null)
            return;
        var state = TryResolve<IGameState>();
        var party = TryResolve<IParty>();
        var assets = TryResolve<UAlbion.Formats.IAssetManager>();
        var mapData = _logicalMap.Events as UAlbion.Formats.Assets.IMapData;
        int light = UAlbion.Game.Magic.DungeonLighting.EffectiveLight(state, party, mapData, assets);
        bool isDungeon = mapData != null && ((int)mapData.Flags & 3) == 1;
        _tilemap.AmbientLightLevel = 0; // No general dimming, only by distance

        // Everywhere, not only in dungeons: in the cities the fog colour is a light grey, so the distance looks hazy (MAIN.EXE 0x1a0e4)
        var darkness = UAlbion.Game.Magic.DungeonLighting.GetDarkness(light, _labyrinthData.FogDistance, _labyrinthData.FogMode, _labyrinthData.MaxLight, isDungeon);
        UAlbion.Game.Magic.DungeonLighting.IsHaze = mapData is { LightingMode: MapLightingMode.DayNightCycle };

        UAlbion.Game.Magic.DungeonLighting.Current = darkness;
        if (darkness == _darkness)
            return;

        _darkness = darkness;
        UpdateShade();
        if (isDungeon)
            Info($"[Light] light {light}%: completely dark after {darkness.EndDistance / _labyrinthData.TileSize.X:F1} tiles");
    }

    // The same clouds as GetCloudShade in ExtrudedTileMapSF.frag, for the people and objects. 0 = sunshine, 1 = under a cloud
    float GetCloudShadow(Vector3 position)
    {
        float time = TryResolve<UAlbion.Core.IClock>() is { } clock ? clock.ElapsedTime : 0;
        var p = (new Vector2(position.X / _labyrinthData.TileSize.X, position.Z / _labyrinthData.TileSize.Z) - new Vector2(0.83f, 0.56f) * 0.10f * time) / 5;
        float cloud = Math.Clamp((0.65f * GetNoise(p) + 0.35f * GetNoise(p * 2.7f + new Vector2(9)) - 0.5f) / 0.16f, 0, 1);
        return cloud * cloud * (3 - 2 * cloud) * (1 - (TryResolve<IPaletteManager>()?.Blend ?? 0));
    }

    static float GetNoise(Vector2 p)
    {
        int x = (int)MathF.Floor(p.X), y = (int)MathF.Floor(p.Y);
        float partX = p.X - x, partY = p.Y - y;
        partX *= partX * (3 - 2 * partX);
        partY *= partY * (3 - 2 * partY);
        float top = GetHash(x, y) * (1 - partX) + GetHash(x + 1, y) * partX;
        float bottom = GetHash(x, y + 1) * (1 - partX) + GetHash(x + 1, y + 1) * partX;
        return top * (1 - partY) + bottom * partY;
    }

    static float GetHash(int x, int y)
    {
        unchecked
        {
            uint n = ((uint)x * 1597334677u ^ (uint)y * 3812015801u) * 1597334677u;
            n ^= n >> 15;
            return ((n * 2246822519u) >> 8) / 16777215.0f;
        }
    }

    UAlbion.Game.Magic.DungeonLighting.Darkness _darkness;
    void UpdateShade() => _tilemap.Shade = new Vector4(
        _lastEffects < 0 ? 0 : _lastEffects,
        _darkness.Slope,
        _darkness.Start,
        _darkness.StepSize);

    Vector4 _lastFog = new(-1, -1, -1, -1);
    /// <summary>
    /// #39 (opt-in, default off): set the distance-fog parameters for the dungeon shader. When
    /// Game.Graphics.DungeonFog is on, distant geometry fades toward the map's fog/background colour
    /// across [far*0.35, far*0.9] (camera-relative, so it scales to any map). Off = vanilla full-bright.
    /// </summary>
    void RecomputeFog()
    {
        if (_tilemap == null)
            return;

        Vector4 fog;
        if (!ReadVar(V.Game.Graphics.DungeonFog))
        {
            fog = System.Numerics.Vector4.Zero; // z = enable = 0
        }
        else
        {
            // The shader measures the distance in world units (normally 512 per tile), so convert from tiles.
            // Ramp from ~2.5 to ~8 tiles ahead; strength capped at 0.8 so the farthest visible geometry
            // keeps some of its own colour.
            float tile = _labyrinthData.TileSize.X;
            bool hasDaylight = _logicalMap.Events is UAlbion.Formats.Assets.IMapData { LightingMode: UAlbion.Formats.Assets.Maps.MapLightingMode.DayNightCycle };
            fog = hasDaylight
                ? new Vector4(5f * tile, 20f * tile, 1f, 0.5f)
                : new Vector4(2.5f * tile, 8f * tile, 1f, 0.8f);
        }

        if (fog != _lastFog)
        {
            _tilemap.Fog = fog;
            UAlbion.Game.Magic.DungeonLighting.Fog = fog;
            _lastFog = fog;
        }

        UpdateStrengths();
        UpdateFigures();

        // Optional light effects, all off by default. The numbers are the EFFECT_ values in ExtrudedTileMapSF.frag.
        bool corners = ReadVar(V.Game.Graphics.CornerShadows);
        bool lamps = ReadVar(V.Game.Graphics.LightSources);
        bool isOutside = _logicalMap.Events is UAlbion.Formats.Assets.IMapData { LightingMode: MapLightingMode.DayNightCycle };
        int effects =
            (ReadVar(V.Game.Graphics.BumpMapping) ? 1 : 0)
            | (ReadVar(V.Game.Graphics.TorchLight) ? 2 : 0)
            | (corners ? 4 : 0)
            | (lamps ? 8 : 0)
            | (_hasCeilings ? 16 : 0)
            | (isOutside && ReadVar(V.Game.Graphics.CloudShadows) ? 32 : 0)
            | (ReadVar(V.Game.Graphics.WaterReflections) ? 64 : 0)
            | (_logicalMap.Events is UAlbion.Formats.Assets.IMapData flags && ((int)flags.Flags & 3) == 1 ? 0 : 128) // Not a dungeon
            | Math.Min(255, (int)_labyrinthData.Lighting) << 8; // How much the light depends on the direction of the wall

        if (_lastEffects == effects)
            return;

        _lastEffects = effects;
        if ((corners || lamps) && _lamps == null)
        {
            _lamps = new DungeonLamps(_logicalMap);
            _fullUpdate = true; // The tiles don't have the information for the shader yet
            Info($"[Light] {_lamps.Count} lamps");
        }

        bool isDungeon = (effects & 128) == 0;
        UAlbion.Game.Magic.DungeonLighting.Corners = isDungeon && (effects & 4) != 0 ? ReadVar(V.Game.Graphics.ShadowStrength) / 100f : 0;
        UAlbion.Game.Magic.DungeonLighting.IsTorch = isDungeon && (effects & 2) != 0;
        UAlbion.Game.Magic.DungeonLighting.Clouds = (effects & 32) != 0 ? GetCloudShadow : null;
        UAlbion.Game.Magic.DungeonLighting.Lamps = lamps
            ? position => _lamps.GetLight(new Vector2(position.X, position.Z) / _labyrinthData.TileSize.X)
            : null;
        UpdateShade();
    }

    Vector3 _lastStrengths = new(-1);
    void UpdateStrengths()
    {
        var strengths = new Vector3(
            ReadVar(V.Game.Graphics.LightStrength) / 100f,
            ReadVar(V.Game.Graphics.ShadowStrength) / 100f,
            Math.Clamp(ReadVar(V.Game.Graphics.MinBrightness) / 100f, 0, 0.9f));
        if (strengths == _lastStrengths)
            return;

        _lastStrengths = strengths;
        _tilemap.Strengths = strengths;
    }

    // The nearest people and things get a shadow on the floor
    bool _hasFigures;
    readonly Vector4[] _figures = new Vector4[8];
    readonly List<(float Distance, MapObject Item)> _nearFigures = [];
    void UpdateFigures()
    {
        bool isEnabled = ReadVar(V.Game.Graphics.FigureShadows);
        if (!isEnabled && !_hasFigures)
            return;

        _hasFigures = isEnabled;
        _nearFigures.Clear();
        Array.Clear(_figures);
        if (isEnabled && TryResolve<ICameraProvider>()?.Camera is { } camera)
        {
            float range = 9 * _labyrinthData.TileSize.X;
            var look = camera.LookDirection;
            foreach (var item in MapObject.Standing)
            {
                var offset = item.Position - camera.Position;
                offset.Y = 0;
                float distance = offset.Length();
                if (distance < range && Vector3.Dot(offset, look) > -item.ShadowRadius)
                    _nearFigures.Add((distance, item));
            }

            _nearFigures.Sort(static (x, y) => x.Distance.CompareTo(y.Distance));
            for (int i = 0; i < Math.Min(_figures.Length, _nearFigures.Count); i++)
            {
                var (distance, item) = _nearFigures[i];
                _figures[i] = new Vector4(item.Position.X, item.Position.Z, item.ShadowRadius, Math.Clamp((range - distance) / (0.3f * range), 0.01f, 1));
            }
        }

        _tilemap.SetFigures(_figures);
    }

    // Water and its edges around Jirinaar (3, 16-27) and Beloveno (142-154, 223-234)
    static bool IsWater(FloorAndCeiling floor) =>
        floor != null && floor.SpriteId.Type == AssetType.Floor && floor.SpriteId.Id is 3 or >= 16 and <= 27 or >= 142 and <= 154 or >= 223 and <= 234;

    int _lastEffects = -1;
    DungeonLamps _lamps;
    bool _hasCeilings;

    public MapRenderable3D(LogicalMap3D logicalMap, LabyrinthData labyrinthData, TilemapRequest properties)
    {
        ArgumentNullException.ThrowIfNull(logicalMap);
        ArgumentNullException.ThrowIfNull(labyrinthData);

        On<PrepareFrameEvent>(_ => Update());
        // The real dungeon light model (RE 5C fcn.0001473c): recompute whenever the
        // Light spell state changes, hourly (decay), and when inventories change
        // (light items = torches etc contribute their Activate byte).
        On<UAlbion.Game.Events.DungeonLightChangedEvent>(_ => RecomputeLight());
        On<HourElapsedEvent>(_ => RecomputeLight());
        On<UAlbion.Game.Events.Inventory.InventoryChangedEvent>(_ => RecomputeLight());
        On<AmbientLightEvent>(e =>
        {
            // Debug/script override: direct delta on top of the computed level.
            if (_tilemap == null) return;
            int level = (int)_tilemap.AmbientLightLevel + e.Delta;
            _tilemap.AmbientLightLevel = (uint)Math.Clamp(level, 0, 255);
        });
        // On<SortMapTilesEvent>(e => _isSorting = e.IsSorting);
        _logicalMap = logicalMap;
        _labyrinthData = labyrinthData;
        _properties = properties;

        _logicalMap.Dirty += (_, args) =>
        {
            if (args.Type is IconChangeType.Floor or IconChangeType.Ceiling or IconChangeType.Wall)
                _dirty.Add(_logicalMap.Index(args.X, args.Y));

            if (args.Type == IconChangeType.Wall && _lamps != null) // Light and shadows of the tiles around it change too
            {
                _lamps.Calculate();
                _fullUpdate = true;
            }
        };
    }

    protected override void Subscribed()
    {
        Raise(new LoadPaletteEvent(_logicalMap.PaletteId));

        if (_tilemap != null)
            return;

        _properties.TileCount = _logicalMap.Width * _logicalMap.Height;
        _properties.DayPalette = Assets.LoadPalette(_logicalMap.PaletteId);

        if (NightPalettes.TryGetValue(_logicalMap.PaletteId, out var nightPaletteId))
            _properties.NightPalette = Assets.LoadPalette(nightPaletteId);

        var etmManager = Resolve<IEtmManager>();
        _tilemap = etmManager.CreateTilemap(_properties);

        for (int i = 0; i < _labyrinthData.FloorAndCeilings.Count; i++)
        {
            var floorInfo = _labyrinthData.FloorAndCeilings[i];
            _tilemap.DefineFloor(i + 1, Assets.LoadTexture(floorInfo?.SpriteId ?? AssetId.None));
        }

        for (int i = 0; i < _labyrinthData.Walls.Count; i++)
        {
            var wallInfo = _labyrinthData.Walls[i];
            if (wallInfo == null)
                continue;

            ITexture wall = Assets.LoadTexture(wallInfo.SpriteId);
            if (wall == null)
                continue;

            bool isAlphaTested = (wallInfo.Properties & Wall.WallFlags.AlphaTested) != 0;
            _tilemap.DefineWall(i + 1, wall, 0, 0, wallInfo.TransparentColour, isAlphaTested);

            foreach(var overlayInfo in wallInfo.Overlays)
            {
                if (overlayInfo.SpriteId.IsNone)
                    continue;

                var overlay = Assets.LoadTexture(overlayInfo.SpriteId);
                _tilemap.DefineWall(i + 1, overlay, overlayInfo.XOffset, overlayInfo.YOffset, wallInfo.TransparentColour, isAlphaTested);
            }
        }

        int ceilings = 0;
        for (int i = 0; i < _logicalMap.Width * _logicalMap.Height; i++)
            if (_logicalMap.GetCeiling(i).Item1 != 0)
                ceilings++;
        _hasCeilings = ceilings > _logicalMap.Width * _logicalMap.Height / 4;

        _fullUpdate = true;
        UpdateShade();
        RecomputeLight(); // Otherwise the map stays too dark until the next full hour
    }

    protected override void Unsubscribed()
    {
        _tilemap?.Dispose();
        _tilemap = null;
        _darkness = default;
        _lastFog = new Vector4(-1, -1, -1, -1); // The next tilemap starts without fog and relief
        _lastStrengths = new Vector3(-1);
        _hasFigures = false;
        _lastEffects = -1;
        UAlbion.Game.Magic.DungeonLighting.Lamps = null;
        UAlbion.Game.Magic.DungeonLighting.Clouds = null;
        UAlbion.Game.Magic.DungeonLighting.Fog = default;
        UAlbion.Game.Magic.DungeonLighting.IsTorch = false;
        UAlbion.Game.Magic.DungeonLighting.Corners = 0;
    }

    void SetTile(int index, int order, int frameCount)
    {
        var (floorIndex, floor) = _logicalMap.GetFloor(index);
        var (ceilingIndex, ceiling) = _logicalMap.GetCeiling(index);
        var (wallIndex, wall) = _logicalMap.GetWall(index);

        EtmTileFlags flags = 0;
        if (floor != null)
        {
            if ((floor.Properties & FloorAndCeiling.FcFlags.Bouncy) != 0)
                flags |= EtmTileFlags.FloorBackAndForth;

            if ((floor.Properties & FloorAndCeiling.FcFlags.SelfIlluminating) != 0)
                flags |= EtmTileFlags.SelfIlluminating;
        }

        if (ceiling != null)
        {
            if ((ceiling.Properties & FloorAndCeiling.FcFlags.Bouncy) != 0)
                flags |= EtmTileFlags.CeilingBackAndForth;

            if ((ceiling.Properties & FloorAndCeiling.FcFlags.SelfIlluminating) != 0)
                flags |= EtmTileFlags.SelfIlluminating;
        }

        if (wall != null)
        {
            if ((wall.Properties & Wall.WallFlags.Bouncy) != 0)
                flags |= EtmTileFlags.WallBackAndForth;

            // AlphaTested = with holes (bars, arches), Transparent = like glass. Both have to be sorted.
            if ((wall.Properties & Wall.WallFlags.AlphaTested) != 0)
                flags |= EtmTileFlags.Translucent | EtmTileFlags.Masked;
            else if ((wall.Properties & Wall.WallFlags.Transparent) != 0)
                flags |= EtmTileFlags.Translucent;

            if ((wall.Properties & Wall.WallFlags.SelfIlluminating) != 0)
                flags |= EtmTileFlags.SelfIlluminating;
        }

        // #65 (opt-in, default off): brighten tiles the party can interact with (zones carrying an
        // action trigger), using the existing Highlight shader path.
        if (ReadVar(V.Game.Graphics.HighlightInteractableTiles))
        {
            const UAlbion.Formats.Assets.Maps.TriggerTypes actionMask =
                UAlbion.Formats.Assets.Maps.TriggerTypes.Examine | UAlbion.Formats.Assets.Maps.TriggerTypes.Manipulate |
                UAlbion.Formats.Assets.Maps.TriggerTypes.Take | UAlbion.Formats.Assets.Maps.TriggerTypes.TalkTo |
                UAlbion.Formats.Assets.Maps.TriggerTypes.UseItem;
            var zone = _logicalMap.GetZone(index);
            if (zone?.Node != null && (zone.Trigger & actionMask) != 0)
                flags |= EtmTileFlags.Highlight;
        }

        if (_lamps != null)
            flags |= _lamps.GetFlags(index);
        if (IsWater(floor))
            flags |= EtmTileFlags.Water;

        _tilemap.SetTile(order, floorIndex, ceilingIndex, wallIndex, frameCount, flags);
    }

    void Update()
    {
        RecomputeFog(); // #39: cheap; only writes the uniform when the fog params actually change

        var frameCount =  (Resolve<IGameState>()?.TickCount ?? 0) / ReadVar(V.Game.Time.FastTicksPerMapTileFrame);

        if (_frameCount != frameCount)
        {
            _dirty.UnionWith(_tilemap.AnimatedTiles);
            _frameCount = frameCount;
        }

        if (_fullUpdate)
        {
            using var _ = PerfTracker.FrameEvent("5.1 Update tilemap");
            for (int j = 0; j < _logicalMap.Height; j++)
            {
                for (int i = 0; i < _logicalMap.Width; i++)
                {
                    int index = _logicalMap.Index(i, j);
                    SetTile(index, index, _frameCount);
                }
            }

            _fullUpdate = false;
        }
        else if (_dirty.Count > 0)
        {
            foreach (var index in _dirty)
                SetTile(index, index, _frameCount);
        }
        _dirty.Clear();
    }

/*
    void SortingUpdate()
    {
        using var _ = PerfTracker.FrameEvent("5.1 Update tilemap (sorting)");

        foreach (var list in _tilesByDistance.Values)
            list.Clear();

        var camera = Resolve<ICameraProvider>().Camera;
        var cameraTilePosition = camera.Position;

        var map = Resolve<IMapManager>().Current;
        if (map != null)
            cameraTilePosition /= map.TileSize;

        int cameraTileX = (int)cameraTilePosition.X;
        int cameraTileY = (int)cameraTilePosition.Y;

        for (int j = 0; j < _logicalMap.Height; j++)
        {
            for (int i = 0; i < _logicalMap.Width; i++)
            {
                int distance = Math.Abs(j - cameraTileY) + Math.Abs(i - cameraTileX);
                if(!_tilesByDistance.TryGetValue(distance, out var list))
                {
                    list = new List<int>();
                    _tilesByDistance[distance] = list;
                }

                int index = j * _logicalMap.Width + i;
                list.Add(index);
            }
        }

        int order = 0;
        foreach (var distance in _tilesByDistance.OrderByDescending(x => x.Key).ToList())
        {
            if (distance.Value.Count == 0)
            {
                _tilesByDistance.Remove(distance.Key);
                continue;
            }

            foreach (var index in distance.Value)
            {
                SetTile(index, order, _frameCount);
                order++;
            }
        }
    }
*/
}
