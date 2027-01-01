using System;
using System.Numerics;
using UAlbion.Api.Visual;
using UAlbion.Api.Eventing;
using UAlbion.Config;
using UAlbion.Core;
using UAlbion.Core.Events;
using UAlbion.Core.Visual;
using UAlbion.Formats.Assets;
using UAlbion.Formats.Assets.Maps;
using UAlbion.Formats.Ids;
using UAlbion.Game.Entities.Map2D;
using UAlbion.Game.Scenes;
using UAlbion.Game.State;

namespace UAlbion.Game.Visual;

/// <summary>
/// Collects what the shaders have to know about the optional effects. All of them are off by default, then the picture
/// is drawn exactly as before.
/// </summary>
public class PostEffectManager : ServiceComponent<IPostEffectSource>, IPostEffectSource
{
    const int FireCount = 6;
    readonly Vector4[] _fires = new Vector4[FireCount];
    float _rain;

    float _seconds;

    public PostEffectManager()
    {
        On<EngineUpdateEvent>(e => _seconds = e.DeltaSeconds);
        On<PostEngineUpdateEvent>(_ => Update(_seconds)); // The camera has moved now
    }

    public bool HasEffects { get; private set; }
    public int RenderScale { get; private set; } = 1;
    public uint ShaderFlags { get; private set; }
    public int Effects { get; private set; }
    public int FinalEffects { get; private set; }
    public float Time { get; private set; }
    public float Night { get; private set; }
    public Vector4 World { get; private set; }
    public Vector4 Lens { get; private set; }
    public Vector4 Amounts { get; private set; }
    public ITexture LightPicture => MapLights2D.LightPicture;
    public ILightScene LightScene { get; private set; }
    public Vector4 LightArea { get; private set; }
    public Vector4 LightInfo { get; private set; }
    public Vector4 DepthInfo { get; private set; } = Vector4.One;
    public IWaterField Water => (Effects & 4) != 0 && (Effects & 512) == 0 ? WaterWaves2D.Current : null;
    public Vector4 GetFire(int index) => _fires[index];

    void Update(float seconds)
    {
        Time = (Time + seconds) % 3600;
        var g = V.Game.Graphics;
        FinalEffects = ReadVar(g.OldMonitor) ? 256 : 0;

        var sceneId = TryResolve<ISceneManager>()?.ActiveSceneId;
        bool is2D = sceneId == SceneId.World2D, is3D = sceneId == SceneId.World3D;
        var map = TryResolve<IMapManager>()?.Current;
        var camera = TryResolve<ICameraProvider>()?.Camera;
        if (!is2D && !is3D || map == null || camera == null)
        {
            HasEffects = false;
            RenderScale = 1;
            ShaderFlags = 0;
            Effects = 0;
            LightScene = null;
            return;
        }

        var mapData = map.MapData as IMapData;
        bool isOutside = mapData is { LightingMode: MapLightingMode.DayNightCycle };
        bool isDungeon = is3D && !isOutside;
        bool isDesert = map.MapData is MapData2D { TilesetId: var tileset } && tileset == Base.Tileset.Desert
            || map.MapId.Id is >= 200 and < 300 && map.MapData is MapData3D { LabDataId: var labyrinth } && labyrinth == Base.Labyrinth.UmajoKenta;
        Night = TryResolve<IPaletteManager>()?.Blend ?? 0;

        ShaderFlags =
            (ReadVar(g.TextureDetail) ? 0x10000u : 0)
            | (ReadVar(g.RoundedPixels) ? 0x20000u : 0)
            | (ReadVar(g.BetterSky) ? 0x40000u : 0)
            | (ReadVar(g.WaterMirror) ? 0x80000u : 0)
            | (ReadVar(g.DepthRelief) ? 0x100000u : 0)
            | (ReadVar(g.Materials) ? 0x200000u : 0)
            | (ReadVar(g.FireFlicker) ? 0x400000u : 0)
            | (is2D && isOutside && ReadVar(g.PlantWind) ? 0x800000u : 0);

        int scale = Math.Clamp(ReadVar(g.TextureScale), 1, 4);
        if (scale > 1)
            ShaderFlags |= 0x2000000u | (uint)(scale - 1) << 26;

        bool canRain = isOutside && !isDesert && ReadVar(g.Rain);
        float rainTarget = canRain ? GetRain(TryResolve<IGameState>()) : 0;
        _rain = canRain ? _rain + Math.Clamp(rainTarget - _rain, -seconds * 0.15f, seconds * 0.15f) : 0;

        Effects =
            (ReadVar(g.Bloom) ? 1 : 0)
            | (ReadVar(g.ColourMood) ? 2 : 0)
            | (ReadVar(g.WaterMirror) ? 4 : 0)
            | (!isDesert && (isOutside || is3D) && ReadVar(g.Mist) ? 8 : 0)
            | (ReadVar(g.Dust) ? 16 : 0)
            | (is2D && ReadVar(g.Smoke) ? 32 : 0)
            | (_rain > 0.01f ? 64 : 0)
            | (isDesert && Night < 0.5f && ReadVar(g.HeatHaze) ? 128 : 0);

        LightScene = null;
        if (is2D && MapLights2D.Current is { HasLight: true } lights)
        {
            Effects |= 2048 | (lights.IsNew ? 4096 : 0);
            LightScene = lights.Scene;
            ShaderFlags |= 0x1000000; // The figures are marked, so that they get the light of the place where they stand
            LightArea = lights.LightArea;
            LightInfo = lights.LightInfo;
        }

        RenderScale = ReadVar(g.FinePicture) ? 2 : 1;
        HasEffects = Effects != 0 || RenderScale > 1;
        if (Effects != 0)
            Effects |= (is3D ? 512 : 0) | (isOutside ? 1024 : 0);

        // Outside the mist comes at night and leaves in the morning
        float mist = isOutside ? 0.12f + 0.78f * Night : 0.6f;
        Amounts = new Vector4(_rain, mist, isDesert ? 1 : isDungeon ? 2 : 0, 1); // The last one: the whole height. The status bar is drawn later and leaves places free at its sides

        if (is2D)
        {
            float zoom = Math.Max(0.01f, camera.Magnification);
            var size = camera.Viewport / zoom;
            World = new Vector4(camera.Position.X - size.X / 2, camera.Position.Y - size.Y / 2, size.X, size.Y);
            FindFires((Effects & 32) != 0 ? MapLights2D.Current : null);
        }
        else if (camera is PerspectiveCamera lens)
        {
            Lens = new Vector4(-lens.Yaw, lens.HorizonY / Math.Max(1, lens.Viewport.Y), lens.TanHalfWidth, lens.TanHeight);
            float tileSize = map.TileSize.X;
            var projection = lens.ProjectionMatrix;
            float x = -projection.M33, y = projection.M43 / Math.Max(1, tileSize);
            DepthInfo = TryResolve<IEngine>() is { IsDepthRangeZeroToOne: false }
                ? new Vector4(0.5f + x / 2, y / 2, 0, 0)
                : new Vector4(x, y, 0, 0);
            World = new Vector4(lens.Position / Math.Max(1, tileSize), lens.IsFreeLook ? lens.Pitch : 0); // In tiles
        }
    }

    // It rains for a few hours now and then. Depends only on the date, so it is the same after loading a game.
    static float GetRain(IGameState state)
    {
        if (state is not { Loaded: true })
            return 0;

        uint part = (uint)(state.Time.DayOfYear * 24 + state.Time.Hour) / 4;
        uint n = part * 2654435761u;
        n ^= n >> 15;
        n *= 2246822519u;
        float value = (n >> 8) / 16777215.0f;
        return value < 0.22f ? 0.5f + value * 2.2f : 0;
    }

    void FindFires(MapLights2D lights)
    {
        Array.Clear(_fires);
        if (lights == null)
            return;

        int count = 0;
        foreach (var (position, strength) in lights.GetFires())
        {
            var pixel = position * lights.TileSize;
            if (pixel.X < World.X - 40 || pixel.X > World.X + World.Z + 40 || pixel.Y < World.Y - 20 || pixel.Y > World.Y + World.W + 100)
                continue;

            _fires[count++] = new Vector4(pixel, Math.Clamp(strength, 0.3f, 1), 0);
            if (count == FireCount)
                break;
        }
    }
}
