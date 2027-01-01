using System;
using System.Collections.Generic;
using System.Numerics;
using UAlbion.Api;
using UAlbion.Api.Visual;
using UAlbion.Formats.Assets.Maps;
using UAlbion.Formats.Ids;

namespace UAlbion.Game.Entities.Map2D;

/// <summary>
/// Finds out what kind of water is on a map, so that it can be drawn with matching waves (see ShineWater in TilesSF.frag):
/// - Sea and lakes: large areas. Their waves need to know how far away the shore is.
/// - Rivers: narrow water that is connected to a sea, a lake or the edge of the map. They get a current.
/// - Ponds: small and without a connection, so they are nearly still.
/// The current is calculated like the one of real water: every tile adds a little water, and all of it has to get to a mouth.
/// This way it follows the bends, splits up at islands and becomes stronger where the river is narrow.
/// </summary>
public static class WaterMap
{
    public const byte RiverFlag = 0x80; // Direction in bits 2-6 (32 steps, clockwise from the right), speed in bits 0-1 (0 = pond)
    public const byte LakeFlag = 0x40; // Otherwise it's the sea. The rest is the distance to the shore in quarters of a tile.
    const int MaxDistance = 0x3f;
    const float MinWater = 0.06f; // Share of a tile that has to be water, some rivers are only two thirds of a tile wide
    const float MinOpenRadius = 4.0f; // Water that is wider than two times this is a lake or the sea
    const int MinOpenTiles = 250;
    const int MinTiles = 6; // Less than that are only dark spots on the ground
    const int MinRiverLength = 20;
    const int MaxBayLength = 14; // Shorter pieces at the shore belong to the sea
    const int MaxGap = 7; // Tiles that a bridge or a waterfall may cover
    const int MaxGapWidth = 8;
    const int MaxCloseGap = 3;
    const float SeaLevel = 0, LakeLevel = 40, EdgeLevel = 80; // Rivers run from the edge of the map into lakes, and from there into the sea
    const float Slope = 0.05f; // Between two ends at the edge of the map the water runs to the south, per tile
    const float Rain = 0.0002f; // The water that every tile adds
    const int Directions = 32;

    const int OutletSize = 7;

    // The maps outside fit together. Where rivers leave a map on their way to the sea, but the map itself doesn't show that.
    // Found by calculating the rivers of all maps at once.
    static readonly Dictionary<MapId, (int X, int Y)[]> KnownOutlets = new()
    {
        [Base.Map.Maini2] = [(66, 119)],
        [Base.Map.Maini4] = [(68, 0), (0, 137)],
    };

    static readonly (int X, int Y, float Width)[] Neighbours =
        [(1, 0, 1), (0, 1, 1), (-1, 0, 1), (0, -1, 1), (1, 1, 0.5f), (-1, 1, 0.5f), (-1, -1, 0.5f), (1, -1, 0.5f)];

    /// <param name="width">Width of the map in tiles</param>
    /// <param name="height">Height of the map in tiles</param>
    /// <param name="water">For every tile the share of it that is water (0 to 1)</param>
    /// <param name="outlets">Places at the edge of the map where a river runs out of it, see GetOutlets</param>
    /// <returns>One byte per tile, 0 = no water</returns>
    public static byte[] Build(int width, int height, float[] water, (int X, int Y)[] outlets)
    {
        ArgumentNullException.ThrowIfNull(water);
        var result = new byte[width * height];
        var isOpen = FindOpenWater(width, height, water, out var isLake);
        var shore = GetDistances(width, height, i => water[i] < 0.5f);

        for (int i = 0; i < result.Length; i++)
            if (isOpen[i])
                result[i] = (byte)(Math.Clamp((int)MathF.Round((shore[i] - 0.5f) * 4), 1, MaxDistance) | (isLake[i] ? LakeFlag : 0));

        // The outer edge of the sea and of lakes, where the tiles are only partly water
        for (int i = 0; i < result.Length; i++)
        {
            if (isOpen[i] || water[i] < MinWater || shore[i] >= 1.5f)
                continue;
            foreach (var (neighbour, _, _) in GetNeighbours(i, width, height))
                if (isOpen[neighbour])
                    result[i] = (byte)(1 | (isLake[neighbour] ? LakeFlag : 0));
        }

        for (int i = 0; i < result.Length; i++)
        {
            isOpen[i] = result[i] != 0;
            isLake[i] = (result[i] & LakeFlag) != 0;
        }

        var toOpenWater = GetDistances(width, height, i => isOpen[i] || IsEdge(i, width, height));
        var areas = FindAreas(width, height, i => water[i] >= MinWater && result[i] == 0, true);
        foreach (var (area, bridges) in ConnectAreas(areas, width, height, water))
        {
            int count = 0;
            foreach (int i in area)
                if (water[i] > 0.95f)
                    count++;
            if (GetLength(area, width) < MaxBayLength && FindOpenNeighbour(area, width, height, isOpen) is { } open)
            {
                foreach (int i in area)
                    result[i] = (byte)(Math.Clamp((int)MathF.Round((shore[i] - 0.5f) * 4), 1, MaxDistance) | (isLake[open] ? LakeFlag : 0));
            }
            else if (count >= MinTiles)
                AddRiver(area, bridges, width, height, water, isOpen, isLake, toOpenWater, outlets, result);
        }

        return result;
    }

    // Bridges and waterfalls cut a river into pieces. Finds gaps that are short and not wider than a river.
    static List<(List<int> Area, List<(int From, int To, Vector2 Direction)> Bridges)> ConnectAreas(
        List<List<int>> areas, int width, int height, float[] water)
    {
        var owner = new int[width * height];
        Array.Fill(owner, -1);
        for (int k = 0; k < areas.Count; k++)
            foreach (int i in areas[k])
                owner[i] = k;

        var gaps = new Dictionary<(int, int, bool), List<(int From, int To, Vector2 Direction)>>();
        for (int i = 0; i < owner.Length; i++)
        {
            if (owner[i] < 0 || water[i] < 0.3f)
                continue;

            foreach (bool isVertical in new[] { false, true })
            {
                int step = isVertical ? width : 1;
                int room = isVertical ? height - 1 - i / width : width - 1 - i % width;
                for (int distance = 1; distance <= Math.Min(room, MaxGap); distance++)
                {
                    int other = i + distance * step;
                    if (water[other] < 0.3f)
                        continue;
                    if (distance > 1 && owner[other] >= 0 && owner[other] != owner[i])
                    {
                        var key = (owner[i], owner[other], isVertical);
                        if (!gaps.TryGetValue(key, out var gap))
                            gaps[key] = gap = [];
                        gap.Add((i, other, isVertical ? Vector2.UnitY : Vector2.UnitX));
                    }

                    break;
                }
            }
        }

        var closeAreas = FindCloseAreas(owner, width, height, water);
        var group = new int[areas.Count];
        for (int k = 0; k < group.Length; k++)
            group[k] = k;
        foreach (var ((a, b, _), gap) in gaps)
            if (gap.Count <= MaxGapWidth)
                Merge(a, b);
        foreach (var (a, b) in closeAreas.Keys)
            Merge(a, b);

        var result = new Dictionary<int, (List<int> Area, List<(int, int, Vector2)> Bridges)>();
        for (int k = 0; k < areas.Count; k++)
        {
            if (!result.TryGetValue(group[k], out var pair))
                result[group[k]] = pair = ([], []);
            pair.Area.AddRange(areas[k]);
        }

        foreach (var ((a, _, _), gap) in gaps)
            if (gap.Count <= MaxGapWidth)
                result[group[a]].Bridges.AddRange(gap);
        foreach (var ((a, _), bridge) in closeAreas)
            result[group[a]].Bridges.Add(bridge);

        return [.. result.Values];

        void Merge(int a, int b)
        {
            int from = group[a], to = group[b];
            for (int k = 0; k < group.Length; k++)
                if (group[k] == from)
                    group[k] = to;
        }
    }

    // Pieces of a river that nearly touch each other belong together, no matter how they lie. Finds the shortest way between them.
    static Dictionary<(int, int), (int From, int To, Vector2 Direction)> FindCloseAreas(int[] owner, int width, int height, float[] water)
    {
        var result = new Dictionary<(int, int), (int From, int To, Vector2 Direction)>();
        var lengths = new Dictionary<(int, int), float>();
        for (int i = 0; i < owner.Length; i++)
        {
            if (owner[i] < 0 || water[i] < 0.3f)
                continue;

            for (int y = Math.Max(0, i / width - MaxCloseGap); y <= Math.Min(height - 1, i / width + MaxCloseGap); y++)
            {
                for (int x = Math.Max(0, i % width - MaxCloseGap); x <= Math.Min(width - 1, i % width + MaxCloseGap); x++)
                {
                    int other = y * width + x;
                    if (owner[other] <= owner[i] || water[other] < 0.3f)
                        continue;

                    var way = new Vector2(x - i % width, y - i / width);
                    var key = (owner[i], owner[other]);
                    if (lengths.TryGetValue(key, out float length) && length <= way.Length())
                        continue;

                    lengths[key] = way.Length();
                    result[key] = (i, other, Vector2.Normalize(way));
                }
            }
        }

        return result;
    }

    public static (int X, int Y)[] GetOutlets(MapId id) => KnownOutlets.TryGetValue(id, out var outlets) ? outlets : [];

    // The water channels, basins and ponds of the Iskai (images in Tileset.Indoors): all with at least 10 pixels of water
    internal static readonly (int From, int To)[] ChannelImages =
    [
        (554, 555), (558, 559), (574, 585), (598, 609), (622, 639), (648, 649), (652, 653), (658, 663), (666, 670), (672, 677), (679, 680), (684, 684),
        (686, 687), (689, 690), (694, 709), (712, 715), (718, 718), (2128, 2129), (2134, 2137), (2465, 2474), (2489, 2498),
        (2513, 2515), (2517, 2518), (2520, 2522), (2525, 2525), (2535, 2544)
    ];
    internal static readonly (int From, int To) PondImages = (851, 1242);
    static readonly (int From, int To) FountainImages = (1791, 2084); // The big basin, 7 pictures of every tile
    static readonly (int From, int To) FountainArea = (1762, 2084); // With its stones and its golden edge
    static readonly (int From, int To) FountainEdges = (3005, 3018);
    const byte FountainFlag = 0x40; // In the houses. There the water covers a part of the stones, see TilesSF.frag
    static readonly (int From, int To) PumpImages = (1889, 1895); // The foot of the plant that pumps the water out of the ground
    // The same with their edges, with gates and without water
    static readonly (int From, int To)[] BasinImages = [(554, 559), (574, 718), (1791, 2084), (2128, 2137), (2464, 2545)];
    static readonly (int From, int To) SpringImages = (2128, 2129); // Where the water of a fountain runs into a channel

    public static bool HasChannels(LogicalMap2D map) => map?.TileData.Id == Base.Tileset.Indoors;

    // Gates and bridges: the water goes on below them
    static readonly (int From, int To)[] ImagesAboveWater = [(556, 573), (646, 661), (2527, 2534)];

    public static bool IsAboveWater(TileData tile) => IsOneOf(tile, ImagesAboveWater);
    public static bool IsWater(TileData tile) => IsOneOf(tile, ChannelImages) || IsOneOf(tile, [PondImages, FountainImages]);
    public static bool IsSpring(TileData tile) => IsOneOf(tile, [PumpImages]);
    static bool IsOneOf(TileData tile, ReadOnlySpan<(int From, int To)> images)
    {
        if (tile == null)
            return false;
        foreach (var (from, to) in images)
            if (tile.ImageNumber >= from && tile.ImageNumber <= to)
                return true;
        return false;
    }

    /// <summary>
    /// Nobody can walk into the channels and basins, but they are no walls: they lie in the ground, and light goes over them
    /// </summary>
    public static bool IsBasin(LogicalMap2D map, int x, int y)
    {
        if (!HasChannels(map))
            return false;

        var overlay = map.GetOverlay(x, y);
        if (IsBasin(overlay))
            return true;

        bool isCovered = overlay is { NoDraw: false, UseUnderlayFlags: false, Collision: Passability.Solid }; // e.g. a plant beside it
        return !isCovered && IsBasin(map.GetUnderlay(x, y));

        static bool IsBasin(TileData tile)
        {
            if (tile == null)
                return false;
            foreach (var (from, to) in BasinImages)
                if (tile.ImageNumber >= from && tile.ImageNumber <= to)
                    return true;
            return false;
        }
    }

    /// <summary>The same as Build for the houses of the Iskai: the water runs from the fountain through the channels to their ends</summary>
    public static byte[] BuildChannels(LogicalMap2D map)
    {
        ArgumentNullException.ThrowIfNull(map);
        int width = map.Width, height = map.Height;
        var result = new byte[width * height];
        var water = new float[result.Length];
        var isSpring = new bool[result.Length];
        for (int i = 0; i < result.Length; i++)
        {
            int underlay = map.GetUnderlay(i)?.ImageNumber ?? -1, overlay = map.GetOverlay(i)?.ImageNumber ?? -1;
            if (IsIn(underlay, PondImages) || IsIn(overlay, PondImages))
                result[i] = RiverFlag;
            if (IsIn(underlay, FountainArea) || IsIn(overlay, FountainEdges))
                result[i] = FountainFlag;
            foreach (var images in ChannelImages)
                if (IsIn(underlay, images) || IsIn(overlay, images))
                    water[i] = 1;
            isSpring[i] = IsIn(underlay, SpringImages) || IsIn(overlay, SpringImages);
        }

        var none = new bool[result.Length];
        var areas = FindAreas(width, height, i => water[i] > 0, true);
        foreach (var (area, bridges) in ConnectAreas(areas, width, height, water))
        {
            var springs = area.FindAll(i => isSpring[i]);
            if (springs.Count == 0) // Then it probably comes from another room. The fountains always are at the northern end.
                springs.Add(area[0]);
            AddRiver(area, bridges, width, height, water, none, none, water, [], result, springs);
        }

        return result;

        static bool IsIn(int image, (int From, int To) range) => image >= range.From && image <= range.To;
    }

    /// <summary>Measures for every tile of the map how much of its ground is water</summary>
    public static float[] Measure(LogicalMap2D map, ITileGraphics tileset, uint[] palette)
    {
        ArgumentNullException.ThrowIfNull(map);
        ArgumentNullException.ThrowIfNull(tileset);
        ArgumentNullException.ThrowIfNull(palette);

        var result = new float[map.Width * map.Height];
        if (tileset.Texture is not IReadOnlyTexture<byte> texture)
            return result;

        var images = new Dictionary<int, float>();
        for (int i = 0; i < result.Length; i++)
        {
            var tile = map.GetUnderlay(i);
            if (tile == null || tile.NoDraw || tile.ImageNumber >= texture.Regions.Count)
                continue;

            if (!images.TryGetValue(tile.ImageNumber, out float share))
                images[tile.ImageNumber] = share = MeasureImage(texture.GetRegionBuffer(tile.ImageNumber), palette);
            result[i] = share;
        }

        return result;
    }

    static float MeasureImage(ReadOnlyImageBuffer<byte> image, uint[] palette)
    {
        int count = 0;
        for (int y = 0; y < image.Height; y++)
        {
            foreach (byte value in image.GetRow(y))
            {
                var (r, g, b, _) = ApiUtil.UnpackColor(palette[value]);
                if (value != 0 && b > g && b - r > 30 && r < 31) // The same colours as in IsWater of TilesSF.frag
                    count++;
            }
        }

        return (float)count / Math.Max(1, image.Width * image.Height);
    }

    static bool[] FindOpenWater(int width, int height, float[] water, out bool[] isLake)
    {
        var isOpen = new bool[water.Length];
        isLake = new bool[water.Length];
        var shore = GetDistances(width, height, i => water[i] < 0.3f);
        var middle = GetDistances(width, height, i => shore[i] >= MinOpenRadius);
        foreach (var area in FindAreas(width, height, i => water[i] >= 0.3f && middle[i] < MinOpenRadius + 1, false))
        {
            if (area.Count < MinOpenTiles)
                continue;

            bool touchesEdge = false;
            foreach (int i in area)
                touchesEdge |= IsEdge(i, width, height);

            foreach (int i in area)
            {
                isOpen[i] = true;
                isLake[i] = !touchesEdge;
            }
        }

        return isOpen;
    }

    static bool IsEdge(int i, int width, int height) => i % width == 0 || i % width == width - 1 || i < width || i >= width * (height - 1);

    static IEnumerable<(int Index, float Width, Vector2 Direction)> GetNeighbours(int i, int width, int height)
    {
        foreach (var (dx, dy, size) in Neighbours)
        {
            int x = i % width + dx, y = i / width + dy;
            if (x >= 0 && y >= 0 && x < width && y < height)
                yield return (y * width + x, size, Vector2.Normalize(new Vector2(dx, dy)));
        }
    }

    static int? FindOpenNeighbour(List<int> area, int width, int height, bool[] isOpen)
    {
        foreach (int i in area)
            foreach (var (neighbour, _, _) in GetNeighbours(i, width, height))
                if (isOpen[neighbour])
                    return neighbour;

        return null;
    }

    static List<List<int>> FindAreas(int width, int height, Func<int, bool> isInside, bool diagonal)
    {
        var areas = new List<List<int>>();
        var visited = new bool[width * height];
        for (int start = 0; start < visited.Length; start++)
        {
            if (visited[start] || !isInside(start))
                continue;

            var area = new List<int> { start };
            visited[start] = true;
            for (int k = 0; k < area.Count; k++)
            {
                foreach (var (neighbour, size, _) in GetNeighbours(area[k], width, height))
                {
                    if (visited[neighbour] || size < 1 && !diagonal || !isInside(neighbour))
                        continue;
                    visited[neighbour] = true;
                    area.Add(neighbour);
                }
            }

            areas.Add(area);
        }

        return areas;
    }

    // Distance of every tile to the next one that fulfils the condition (Felzenszwalb and Huttenlocher)
    static float[] GetDistances(int width, int height, Func<int, bool> isTarget)
    {
        const float infinite = 1e6f;
        var result = new float[width * height];
        for (int i = 0; i < result.Length; i++)
            result[i] = isTarget(i) ? 0 : infinite;

        int longest = Math.Max(width, height);
        var values = new float[longest];
        var parabolas = new int[longest];
        var limits = new float[longest + 1];
        for (int x = 0; x < width; x++)
            Transform(result, x, width, height);
        for (int y = 0; y < height; y++)
            Transform(result, y * width, 1, width);
        for (int i = 0; i < result.Length; i++)
            result[i] = MathF.Sqrt(result[i]);
        return result;

        void Transform(float[] data, int offset, int step, int count)
        {
            for (int i = 0; i < count; i++)
                values[i] = data[offset + i * step];

            int k = 0;
            parabolas[0] = 0;
            limits[0] = float.NegativeInfinity;
            limits[1] = float.PositiveInfinity;
            for (int i = 1; i < count; i++)
            {
                float crossing = GetCrossing(i, parabolas[k]);
                while (crossing <= limits[k])
                    crossing = GetCrossing(i, parabolas[--k]);

                parabolas[++k] = i;
                limits[k] = crossing;
                limits[k + 1] = float.PositiveInfinity;
            }

            k = 0;
            for (int i = 0; i < count; i++)
            {
                while (limits[k + 1] < i)
                    k++;
                float distance = i - parabolas[k];
                data[offset + i * step] = distance * distance + values[parabolas[k]];
            }
        }

        float GetCrossing(int a, int b) => (values[a] + a * a - values[b] - b * b) / (2.0f * (a - b));
    }

    static void AddRiver(
        List<int> area, List<(int From, int To, Vector2 Direction)> bridges, int width, int height,
        float[] water, bool[] isOpen, bool[] isLake, float[] toOpenWater, (int X, int Y)[] outlets, byte[] result, List<int> springs = null)
    {
        var index = new Dictionary<int, int>();
        for (int k = 0; k < area.Count; k++)
            index[area[k]] = k;

        // Water that comes from a spring takes the same ways as rain that runs to that place, only in the other direction
        bool isReversed = springs != null;

        // Find the mouths: neighbours in open water, or the edge of the map
        var levels = new float?[area.Count];
        bool hasOpenWater = FindOpenNeighbour(area, width, height, isOpen) != null;
        bool hasMouth = false;
        var outside = new List<(Vector2 Direction, float Width)>[area.Count];
        for (int k = 0; k < area.Count; k++)
        {
            float slope = area[k] / width * Slope;
            foreach (var (neighbour, size, direction) in GetNeighbours(area[k], width, height))
            {
                if (!isOpen[neighbour])
                    continue;
                levels[k] = isLake[neighbour] ? LakeLevel : SeaLevel;
                (outside[k] ??= []).Add((direction, size));
            }

            if (isReversed && springs.Contains(area[k]))
                levels[k] = SeaLevel;
            else if (!isReversed && levels[k] == null && IsEdge(area[k], width, height) && (hasOpenWater || area.Count >= MinTiles * 4))
                levels[k] = IsOutlet(area[k] % width, area[k] / width) ? SeaLevel : EdgeLevel - slope;
            hasMouth |= levels[k] != null;
        }

        if (!hasMouth)
        {
            // Long rivers that end somewhere on the land seep away where they come closest to the open water or the edge
            if (GetLength(area, width) < MinRiverLength)
            {
                foreach (int i in area)
                    result[i] = RiverFlag;
                return;
            }

            int end = 0;
            for (int k = 0; k < area.Count; k++)
                if (toOpenWater[area[k]] < toOpenWater[area[end]])
                    end = k;
            levels[end] = SeaLevel;
        }

        var links = new List<(int To, float Width, Vector2 Direction)>[area.Count];
        for (int k = 0; k < area.Count; k++)
        {
            links[k] = [];
            foreach (var (neighbour, size, direction) in GetNeighbours(area[k], width, height))
                if (index.TryGetValue(neighbour, out int to))
                    links[k].Add((to, size * MathF.Sqrt(water[area[k]] * water[neighbour]), direction));
        }

        foreach (var (from, to, direction) in bridges)
        {
            links[index[from]].Add((index[to], 1, direction));
            links[index[to]].Add((index[from], 1, -direction));
        }

        var heights = Solve(links, levels);
        var currents = new Vector2[area.Count];
        for (int k = 0; k < area.Count; k++)
        {
            foreach (var (to, size, direction) in links[k])
                currents[k] += size * (float)(heights[k] - heights[to]) * direction;

            if (outside[k] == null)
                continue;

            // The mouths have a fixed height, so the current goes on as it came in, or straight from or to the open water
            var mouth = Vector2.Zero;
            foreach (var (direction, size) in outside[k])
                mouth += size * direction;
            if (mouth.LengthSquared() > 0.01f)
                currents[k] += Vector2.Dot(currents[k], mouth) >= 0 ? mouth * currents[k].Length() : -mouth * currents[k].Length();
        }

        // Take the neighbours into account, a single tile is too rough
        var smooth = new Vector2[area.Count];
        var speeds = new float[area.Count];
        for (int k = 0; k < area.Count; k++)
        {
            smooth[k] = 2 * currents[k];
            foreach (var (to, size, _) in links[k])
                smooth[k] += size * currents[to];
            speeds[k] = smooth[k].Length() / MathF.Max(0.2f, water[area[k]]);
        }

        var sorted = (float[])speeds.Clone();
        Array.Sort(sorted);
        float usual = Math.Max(1e-6f, sorted[sorted.Length / 2]);
        for (int k = 0; k < area.Count; k++)
        {
            if (isReversed)
                smooth[k] = -smooth[k];
            float angle = MathF.Atan2(smooth[k].Y, smooth[k].X) / (2 * MathF.PI) * Directions;
            int step = ((int)MathF.Round(angle) + Directions) % Directions;
            int speed = speeds[k] < 0.5f * usual ? 1 : speeds[k] < 1.6f * usual ? 2 : 3;
            result[area[k]] = (byte)(RiverFlag | step << 2 | speed);
        }

        bool IsOutlet(int x, int y)
        {
            foreach (var (outletX, outletY) in outlets)
                if (Math.Abs(x - outletX) <= OutletSize && Math.Abs(y - outletY) <= OutletSize)
                    return true;

            return false;
        }
    }

    static int GetLength(List<int> area, int width)
    {
        int minX = int.MaxValue, maxX = 0, minY = int.MaxValue, maxY = 0;
        foreach (int i in area)
        {
            minX = Math.Min(minX, i % width);
            maxX = Math.Max(maxX, i % width);
            minY = Math.Min(minY, i / width);
            maxY = Math.Max(maxY, i / width);
        }

        return Math.Max(maxX - minX, maxY - minY) + 1;
    }

    // Conjugate gradients: the height of the water at which everything that flows in also flows out
    static double[] Solve(List<(int To, float Width, Vector2 Direction)>[] links, float?[] levels)
    {
        int count = links.Length;
        var x = new double[count];
        var residual = new double[count];
        var direction = new double[count];
        var product = new double[count];
        for (int i = 0; i < count; i++)
            x[i] = levels[i] ?? 0;

        Multiply(x, product);
        double error = 0;
        for (int i = 0; i < count; i++)
        {
            residual[i] = levels[i] == null ? Rain - product[i] : 0;
            direction[i] = residual[i];
            error += residual[i] * residual[i];
        }

        double limit = error * 1e-14;
        for (int step = 0; step < 4 * count && error > limit && error > 0; step++)
        {
            Multiply(direction, product);
            double curvature = 0;
            for (int i = 0; i < count; i++)
                curvature += direction[i] * product[i];
            if (curvature <= 0)
                break;

            double length = error / curvature, next = 0;
            for (int i = 0; i < count; i++)
            {
                x[i] += length * direction[i];
                residual[i] -= length * product[i];
                next += residual[i] * residual[i];
            }

            for (int i = 0; i < count; i++)
                direction[i] = residual[i] + next / error * direction[i];
            error = next;
        }

        return x;

        void Multiply(double[] input, double[] output)
        {
            for (int i = 0; i < count; i++)
            {
                output[i] = 0;
                if (levels[i] != null) // Fixed
                    continue;
                foreach (var (to, size, _) in links[i])
                    output[i] += size * (input[i] - input[to]);
            }
        }
    }
}
