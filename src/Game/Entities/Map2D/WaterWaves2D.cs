using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Numerics;
using UAlbion.Api;
using UAlbion.Api.Eventing;
using UAlbion.Api.Visual;
using UAlbion.Core.Events;
using UAlbion.Core.Visual;
using UAlbion.Formats.Assets.Maps;
using UAlbion.Game.State;

namespace UAlbion.Game.Entities.Map2D;

/// <summary>
/// Option: real waves in the basins and channels of the Iskai houses, see WaterSimulation. The water comes from the fountain of the
/// house, runs through the channels (the game calls them small brooks) and gates into the basins. People beside it make waves.
/// </summary>
public class WaterWaves2D : Component, IWaterField
{
    const int CellsPerTile = 8;
    const int MaxSteps = 4; // Per frame. If the computer is slower than that the water gets slower too
    const float StepStrength = 0.14f;

    readonly LogicalMap2D _map;
    readonly ITileGraphics _tileset;
    readonly Vector2 _tileSize;
    readonly Dictionary<int, (int X, int Y)> _people = [];
    WaterSimulation _simulation;
    bool _hasFailed;
    float _seconds;

    public WaterWaves2D(LogicalMap2D map, ITileGraphics tileset, Vector2 tileSize)
    {
        _map = map ?? throw new ArgumentNullException(nameof(map));
        _tileset = tileset ?? throw new ArgumentNullException(nameof(tileset));
        _tileSize = tileSize;
        On<EngineUpdateEvent>(e => Update(e.DeltaSeconds));
    }

    public static WaterWaves2D Current { get; private set; }

    public int Width => _simulation?.Width ?? 0;
    public int Height => _simulation?.Height ?? 0;
    public int CellSize => WaterSimulation.CellSize;
    public uint[] Pixels => _simulation?.Pixels;
    public int Version { get; private set; }
    public (int X, int Y, int Width, int Height) Window { get; private set; }

    protected override void Subscribed() => _people.Clear();
    protected override void Unsubscribed()
    {
        if (Current == this)
            Current = null;
    }

    void Update(float seconds)
    {
        bool isActive = !_hasFailed && ReadVar(V.Game.Graphics.WaterReflections) && ReadVar(V.Game.Graphics.WaterMirror) && WaterMap.HasChannels(_map);
        if (isActive && _simulation == null)
        {
            var watch = Stopwatch.StartNew();
            _simulation = Create();
            _hasFailed = _simulation == null;
            if (_simulation != null)
                Info($"[Water] {_map.Id}: {_simulation.WaterCells} cells, {_simulation.Mouths} at mouths, made in {watch.ElapsedMilliseconds} ms");
        }

        if (!isActive || _simulation == null || TryResolve<ICameraProvider>()?.Camera is not { } camera)
        {
            if (Current == this)
                Current = null;
            return;
        }

        FindSteps();
        _seconds = Math.Min(_seconds + seconds, MaxSteps * WaterSimulation.StepSeconds);
        for (; _seconds >= WaterSimulation.StepSeconds; _seconds -= WaterSimulation.StepSeconds)
            _simulation.Step();

        // The visible part of the map
        var size = camera.Viewport / Math.Max(0.01f, camera.Magnification) / CellSize;
        int left = Math.Clamp((int)(camera.Position.X / CellSize - size.X / 2) - 2, 0, Width - 1);
        int top = Math.Clamp((int)(camera.Position.Y / CellSize - size.Y / 2) - 2, 0, Height - 1);
        int right = Math.Clamp((int)(camera.Position.X / CellSize + size.X / 2) + 2, 0, Width - 1);
        int bottom = Math.Clamp((int)(camera.Position.Y / CellSize + size.Y / 2) + 2, 0, Height - 1);
        _simulation.Draw(left, top, right, bottom);
        Window = (left, top, right - left + 1, bottom - top + 1);
        Version++;
        Current = this;
    }

    // Everybody who gets to another tile shakes the ground a little
    void FindSteps()
    {
        if (TryResolve<IParty>() is { } party)
        {
            int number = -1;
            foreach (var member in party.StatusBarOrder)
            {
                var position = member.GetPosition();
                FindStep(number--, (int)position.X, (int)position.Y, StepStrength);
            }
        }

        if (TryResolve<IGameState>() is not { } game)
            return;

        for (int i = 0; i < _map.Npcs.Count && i < game.Npcs.Count; i++)
            if (!_map.Npcs[i].IsUnused && game.Npcs[i] is { } npc && !game.IsNpcDisabled(_map.Id, (byte)i))
                FindStep(i, npc.X, npc.Y, StepStrength * 0.8f);
    }

    void FindStep(int number, int x, int y, float strength)
    {
        bool isKnown = _people.TryGetValue(number, out var last);
        if (isKnown && last == (x, y))
            return;

        _people[number] = (x, y);
        if (isKnown)
            _simulation.Disturb(new Vector2(x + 0.5f, y + 0.8f) * _tileSize, strength, 22);
    }

    WaterSimulation Create()
    {
        if (_tileset.Texture is not IReadOnlyTexture<byte> texture || Resolve<UAlbion.Formats.IAssetManager>().LoadPalette(_map.PaletteId)?.Entries is not { } palette)
            return null;

        int width = _map.Width * CellsPerTile, height = _map.Height * CellsPerTile;
        var counts = new byte[width * height];
        var isEdge = new bool[counts.Length];
        var isGate = new bool[_map.Width * _map.Height];
        var springs = new List<int>();
        for (int y = 0; y < _map.Height; y++)
        {
            for (int x = 0; x < _map.Width; x++)
            {
                var underlay = _map.GetUnderlay(x, y);
                var overlay = _map.GetOverlay(x, y);
                isGate[y * _map.Width + x] = WaterMap.IsAboveWater(underlay) || WaterMap.IsAboveWater(overlay);
                AddPixels(underlay, overlay, x, y);
                AddPixels(overlay, null, x, y);
                if (WaterMap.IsSpring(underlay) || WaterMap.IsSpring(overlay))
                    for (int j = 0; j < CellsPerTile; j++)
                        for (int i = 0; i < CellsPerTile; i++)
                            springs.Add((y * CellsPerTile + j) * width + x * CellsPerTile + i);
            }
        }

        var water = new byte[counts.Length];
        for (int i = 0; i < water.Length; i++)
            water[i] = counts[i] >= 2 ? (byte)1 : (byte)0;
        FillHoles(water, width, height);
        Connect(water, width, height, isGate);
        RemoveSpecks(water, width, height);
        return Array.IndexOf(water, (byte)1) < 0 ? null : new WaterSimulation(width, height, water, isEdge, springs);

        void AddPixels(TileData tile, TileData above, int tileX, int tileY)
        {
            if (tile == null || tile.NoDraw || tile.ImageNumber >= texture.Regions.Count)
                return;

            bool isWater = WaterMap.IsWater(tile) || WaterMap.IsWater(above);
            var image = texture.GetRegionBuffer(tile.ImageNumber);
            bool hasCover = above is { NoDraw: false } && above.ImageNumber < texture.Regions.Count;
            var cover = hasCover ? texture.GetRegionBuffer(above.ImageNumber) : image;
            hasCover &= cover.Width == image.Width && cover.Height == image.Height;
            for (int y = 0; y < image.Height; y++)
            {
                var row = image.GetRow(y);
                var coverRow = cover.GetRow(hasCover ? y : 0);
                for (int x = 0; x < image.Width; x++)
                {
                    if (row[x] == 0 || hasCover && coverRow[x] != 0)
                        continue;

                    int cell = (tileY * CellsPerTile + y * CellsPerTile / image.Height) * width + tileX * CellsPerTile + x * CellsPerTile / image.Width;
                    var (r, g, b, _) = ApiUtil.UnpackColor(palette[row[x]]);
                    if (isWater && IsWaterColour(r, g, b))
                        counts[cell]++;
                    isEdge[cell] |= b > 50 && b > 1.06f * g && r > 1.02f * g; // Only the basins have purple edges
                }
            }
        }
    }

    // Light that is painted on the water has other colours
    static void FillHoles(byte[] water, int width, int height)
    {
        var before = (byte[])water.Clone();
        for (int y = 1; y < height - 1; y++)
        {
            for (int x = 1; x < width - 1; x++)
            {
                int i = y * width + x, count = 0;
                for (int j = -1; j <= 1; j++)
                    for (int k = -1; k <= 1; k++)
                        count += before[i + j * width + k];
                if (count >= 6)
                    water[i] = 1;
            }
        }
    }

    // The same as in TilesSF.frag
    static bool IsWaterColour(int r, int g, int b) =>
        Math.Min(g, b) > 1.04f * r && Math.Max(g, b) >= 43
        || b > 1.4f * r && g > 1.05f * r
        || Math.Max(g, b) < 43 && Math.Min(g, b) > 1.01f * r;

    // Below gates and bridges there is water too
    void Connect(byte[] water, int width, int height, bool[] isGate)
    {
        var visible = (byte[])water.Clone();
        for (int y = 0; y < height; y++)
            ConnectLine(y * width, 1, width);
        for (int x = 0; x < width; x++)
            ConnectLine(x, width, height);
        return;

        void ConnectLine(int start, int step, int length)
        {
            int last = -1;
            for (int k = 0; k < length; k++)
            {
                int i = start + k * step;
                if (visible[i] != 0)
                {
                    if (last >= 0 && k - last > 1 && k - last <= 28)
                        for (int n = last + 1; n < k; n++)
                            water[start + n * step] = Math.Max(water[start + n * step], (byte)2);
                    last = k;
                }
                else if (!isGate[i / width / CellsPerTile * _map.Width + i % width / CellsPerTile])
                    last = -1;
            }
        }
    }

    static void RemoveSpecks(byte[] water, int width, int height)
    {
        const int smallest = 12;
        var isSeen = new bool[water.Length];
        var area = new List<int>();
        for (int start = 0; start < water.Length; start++)
        {
            if (water[start] == 0 || isSeen[start])
                continue;

            area.Clear();
            Add(start);
            for (int k = 0; k < area.Count; k++)
            {
                int i = area[k], x = i % width, y = i / width;
                if (x > 0) Add(i - 1);
                if (x < width - 1) Add(i + 1);
                if (y > 0) Add(i - width);
                if (y < height - 1) Add(i + width);
            }

            if (area.Count < smallest)
                foreach (int i in area)
                    water[i] = 0;
        }

        void Add(int i)
        {
            if (water[i] == 0 || isSeen[i])
                return;
            isSeen[i] = true;
            area.Add(i);
        }
    }
}
