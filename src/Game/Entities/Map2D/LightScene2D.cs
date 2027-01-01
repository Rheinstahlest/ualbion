using System;
using System.Collections.Generic;
using System.Numerics;
using UAlbion.Api;
using UAlbion.Api.Visual;
using UAlbion.Core.Visual;
using UAlbion.Formats.Assets.Maps;

namespace UAlbion.Game.Entities.Map2D;

/// <summary>
/// Describes a map for the new light (LightFieldRenderer). The map is painted from the front and a bit from above, so a wall
/// covers more on the picture than on the ground: only its foot holds back light, and what is painted above the foot gets the
/// light of the ground in front of it.
/// </summary>
public sealed class LightScene2D : ILightScene
{
    public const int CellsPerTile = 8;
    const int WallHeight = 3; // So many tiles of a wall are painted above its foot
    const int MaxSide = 2; // Tiles
    const int MaxHearth = 3; // Tiles
    const float HearthDensity = 0.02f; // The edge of a fireplace is lower than its flames
    const float WallDensity = 0.9f; // Per cell
    const float LowDensity = 0.22f; // Tables, chairs: most of the light goes over them
    const float AirDensity = 0.0015f;
    const float MaxAlbedo = 0.89f; // With LightFieldRenderer.Bounce at most 85 % of the light come back
    static readonly Vector3 WaterDensity = new(0.012f, 0.005f, 0.003f); // Red is lost first
    static readonly Vector3 LeafDensity = new(0.06f, 0.02f, 0.06f); // Green gets through

    readonly LogicalMap2D _map;
    readonly ITileGraphics _tileset;
    readonly uint[] _palette;
    readonly Func<int, int, (Vector3 Emission, float GlowPart, bool IsLight, bool IsFire, bool IsWater, Vector3? Density)> _getTile;
    readonly Dictionary<TileData, (byte[] Mask, bool IsGreen)> _shapes = [];
    readonly Dictionary<(TileData Underlay, TileData Overlay), uint[]> _albedos = [];

    public LightScene2D(
        LogicalMap2D map,
        ITileGraphics tileset,
        uint[] palette,
        Func<int, int, (Vector3 Emission, float GlowPart, bool IsLight, bool IsFire, bool IsWater, Vector3? Density)> getTile)
    {
        _map = map ?? throw new ArgumentNullException(nameof(map));
        _tileset = tileset ?? throw new ArgumentNullException(nameof(tileset));
        _palette = palette;
        _getTile = getTile ?? throw new ArgumentNullException(nameof(getTile));
        Width = map.Width * CellsPerTile;
        Height = map.Height * CellsPerTile;
        Material = new uint[Width * Height];
        Emission = new uint[Width * Height];
        Receiver = new uint[Width * Height];
        Albedo = new uint[Width * Height];
        _structure = new int[map.Width * map.Height];
        Update(0, 0, map.Width - 1, map.Height - 1);
    }

    public int Width { get; }
    public int Height { get; }
    public int Version { get; private set; }
    public uint[] Material { get; }
    public uint[] Emission { get; }
    public uint[] Receiver { get; }
    public uint[] Albedo { get; }
    public (int X, int Y, int Width, int Height) Window { get; set; }
    public IReadOnlyList<(Vector4 Position, Vector4 Colour)> Lights { get; set; } = [];
    public IReadOnlyList<Vector4> People { get; set; } = [];

    /// <summary>Something has changed in this column, for example a door</summary>
    public void Update(int column, int row)
    {
        // A lamp that flickers only gets another picture. As long as nobody can walk or see differently there, its surroundings stay the same.
        if (column >= 0 && row >= 0 && column < _map.Width && row < _map.Height && GetStructure(column, row) == _structure[row * _map.Width + column])
            Update(column, row, column, row);
        else
            Update(Math.Max(0, column - MaxHearth), 0, Math.Min(_map.Width - 1, column + MaxHearth), _map.Height - 1);
    }

    // Everything that the neighbours want to know about a tile
    int GetStructure(int x, int y) =>
        1 | (IsVoid(x, y) ? 2 : 0) | (IsSolid(x, y) ? 4 : 0) | (IsCover(x, y) ? 8 : 0) | (_getTile(x, y).IsFire ? 16 : 0);

    void Update(int left, int top, int right, int bottom)
    {
        for (int x = left; x <= right; x++)
        {
            for (int y = top; y <= bottom; y++)
            {
                PaintTile(x, y);
                _structure[y * _map.Width + x] = GetStructure(x, y);
            }
        }

        Version++;
        _changes[Version % _changes.Length] = (
            left * CellsPerTile, top * CellsPerTile, (right - left + 1) * CellsPerTile, (bottom - top + 1) * CellsPerTile);
    }

    readonly int[] _structure;
    readonly (int X, int Y, int Width, int Height)[] _changes = new (int, int, int, int)[64]; // Of the last versions

    public (int X, int Y, int Width, int Height)? GetChange(int version) =>
        version > 0 && version <= Version && version > Version - _changes.Length ? _changes[version % _changes.Length] : null;

    bool IsVoid(int x, int y) =>
        x < 0 || y < 0 || x >= _map.Width || y >= _map.Height
        || _map.GetUnderlay(x, y) == null && _map.GetOverlay(x, y) == null;

    // Water isn't a wall, although nobody can walk there. Otherwise the left half of a basin got the light from the left side
    // and the right half the light from the right side, with a hard edge between them.
    bool IsSolid(int x, int y) =>
        !IsVoid(x, y)
        && _map.GetPassability(_map.Index(x, y)) == Passability.Solid
        && !WaterMap.IsBasin(_map, x, y)
        && !(WaterMap.HasChannels(_map) && _getTile(x, y).IsWater);

    // The tiles above each other that belong to the same wall or thing as this solid one
    (int Top, int Bottom) GetRun(int x, int y)
    {
        int top = y, bottom = y;
        while (IsSolid(x, bottom + 1)) bottom++;
        while (IsSolid(x, top - 1)) top--;
        while (IsCover(x, top - 1)) top--; // The upper part of a wall, people can walk behind it
        return (top, bottom);
    }

    // Painted over the people: they can walk behind it, for example behind the upper part of a wall
    bool IsCover(int x, int y) =>
        !IsVoid(x, y) && !IsSolid(x, y)
        && (_map.GetUnderlay(x, y) is { NoDraw: false, Layer: not TileLayer.Normal }
            || _map.GetOverlay(x, y) is { NoDraw: false, Layer: not TileLayer.Normal } tile && !GetShape(tile).IsGreen);

    // The foot of the wall that this tile belongs to, or -1
    int GetFootOfCover(int x, int y)
    {
        for (int i = 0; i <= WallHeight; i++, y++)
        {
            if (IsSolid(x, y))
                return GetRun(x, y).Bottom;
            if (!IsCover(x, y))
                return -1;
        }

        return -1;
    }

    /// <summary>The place on the ground below a light. Lamps on a wall are painted above the place where they really are.</summary>
    public Vector2 GetGround(int x, int y, bool isLamp)
    {
        int foot = IsSolid(x, y) ? GetRun(x, y).Bottom : GetFootOfCover(x, y);
        int top = foot < 0 ? y : GetRun(x, foot).Top;
        // Behind a wall people are covered by its upper part. If the ground can be seen there it's a fireplace in the open.
        bool isFree = !isLamp && !IsVoid(x, top - 1) && IsSolid(x, top);
        return foot < 0 || isFree || !isLamp && foot - top + 1 < WallHeight || IsVoid(x, foot + 1) || foot - y > WallHeight
            ? new Vector2(x + 0.5f, y + 0.5f)
            : new Vector2(x + 0.5f, foot + 1.4f);
    }

    // Belongs this solid tile to a fireplace? Then there is a fire close to it, without a gap.
    bool IsHearth(int x, int y)
    {
        for (int direction = -1; direction <= 1; direction += 2)
        {
            for (int i = 0; i <= MaxHearth && IsSolid(x + i * direction, y); i++)
                if (HasFire(x + i * direction, y, 1) || HasFire(x + i * direction, y, -1))
                    return true;
        }

        return false;

        bool HasFire(int column, int row, int step)
        {
            for (int i = 0; i <= MaxHearth && IsSolid(column, row); i++, row += step)
                if (_getTile(column, row).IsFire)
                    return true;
            return false;
        }
    }

    // Holds this tile back light on the ground?
    static bool IsFoot(int y, int top, int bottom, bool isBack) => isBack || y >= top + Math.Min(WallHeight, bottom - top);

    void PaintTile(int x, int y)
    {
        var (emission, glowPart, isLight, _, isWater, ownDensity) = _getTile(x, y);
        uint emit = Pack(MathF.Sqrt(emission.X), MathF.Sqrt(emission.Y), MathF.Sqrt(emission.Z), glowPart);
        var density = new Vector3(isWater ? 0 : AirDensity) + (isWater ? WaterDensity : Vector3.Zero);
        byte[] mask = null;
        byte[] shape = null; // The picture of a thing that stands on the ground. Beside it the ground can be seen.
        uint here = PackReceiver(0, 0, 0, 1), receiver = here;

        if (IsVoid(x, y))
        {
            density = new Vector3(WallDensity);
            receiver = PackReceiver(0, 0, 0, 0);
        }
        else if (IsSolid(x, y))
        {
            var (top, bottom) = GetRun(x, y);
            int length = bottom - top + 1;
            bool isBack = IsVoid(x, bottom + 1); // The wall at the lower edge of a room is seen from behind
            var overlay = _map.GetOverlay(x, y);
            bool isThing = overlay is { UseUnderlayFlags: false, NoDraw: false } && _map.GetUnderlay(x, y)?.Collision != Passability.Solid;
            bool isLow = length <= WallHeight && isThing;
            if (!isLight && IsFoot(y, top, bottom, isBack))
            {
                density = new Vector3(IsHearth(x, y) ? HearthDensity : isLow ? LowDensity : WallDensity);
                if (isThing && y == bottom)
                {
                    (mask, bool isGreen) = GetShape(overlay);
                    if (isGreen)
                        density = LeafDensity * 4;
                }
            }

            bool isLowThing = isLow && !isLight;
            if (isThing)
                shape = GetShape(overlay).Mask;

            if (!isLight || length > WallHeight)
                receiver = isLowThing ? GetSides(x, y, 1) ?? GetFront(bottom - y) : GetReceiver(x, y, top, bottom, isBack);
        }
        else if (_map.GetOverlay(x, y) is { NoDraw: false, Layer: not TileLayer.Normal } above && GetShape(above) is { IsGreen: true } leaves)
        {
            density = LeafDensity;
            mask = leaves.Mask;
        }
        else if (IsCover(x, y) && GetFootOfCover(x, y) is >= 0 and var foot && !IsVoid(x, foot + 1))
        {
            receiver = GetFront(foot - y);
            if (_map.GetUnderlay(x, y) is null or { Layer: TileLayer.Normal } && _map.GetOverlay(x, y) is { } cover)
                shape = GetShape(cover).Mask;
        }

        if (ownDensity is { } own && !IsVoid(x, y)) // From materials.csv, for example coloured glass
        {
            density = own;
            mask = _map.GetOverlay(x, y) is { NoDraw: false } thing ? GetShape(thing).Mask : null;
        }

        uint solid = Pack(MathF.Sqrt(density.X), MathF.Sqrt(density.Y), MathF.Sqrt(density.Z), 1);
        float air = MathF.Sqrt(AirDensity);
        var albedo = GetAlbedo(_map.GetUnderlay(x, y), _map.GetOverlay(x, y));
        uint empty = Pack(air, air, air, 1);
        for (int j = 0; j < CellsPerTile; j++)
        {
            for (int i = 0; i < CellsPerTile; i++)
            {
                int index = (y * CellsPerTile + j) * Width + x * CellsPerTile + i;
                bool isEmpty = mask != null && mask[j * CellsPerTile + i] == 0;
                Material[index] = isEmpty ? empty : solid;
                Emission[index] = emit;
                Albedo[index] = albedo[j * CellsPerTile + i];

                // Every row of a wall looks at the same line on the ground
                var (left, down, right, factor) = ApiUtil.UnpackColor(shape != null && shape[j * CellsPerTile + i] == 0 ? here : receiver);
                if (down != 128)
                    down = (byte)Math.Clamp(down + (down > 128 ? CellsPerTile - 1 - j : -j), 1, 255);
                if (left != 128)
                {
                    left = (byte)Math.Clamp(left + (left > 128 ? CellsPerTile - 1 - i : -i), 1, 255);
                    right = (byte)Math.Clamp(right + (right > 128 ? CellsPerTile - 1 - i : -i), 1, 255);
                }

                Receiver[index] = ApiUtil.PackColor(left, down, right, factor);
            }
        }
    }

    // The front of a wall gets the light of the ground half a tile in front of its foot
    static uint GetFront(int height) => PackReceiver(0, height * CellsPerTile + CellsPerTile / 2, 0, Math.Max(0.4f, 1 - 0.09f * height));

    uint GetReceiver(int x, int y, int top, int bottom, bool isBack)
    {
        const int near = CellsPerTile / 2;
        int height = bottom - y;
        if (!isBack && height <= WallHeight) // The front of a wall
            return GetFront(height);
        if (isBack && y - top <= WallHeight)
            return PackReceiver(0, -(y - top) * CellsPerTile - near, 0, 0.75f - 0.15f * (y - top));

        // The upper side of a wall that goes up and down on the picture, or the top of a thick one
        return GetSides(x, y, 0.7f, true) ?? (isBack ? PackReceiver(0, 0, 0, 0) : GetFront(Math.Min(height, 13)));
    }

    // The light of the ground on the left and on the right
    uint? GetSides(int x, int y, float factor, bool needsBoth = false)
    {
        const int near = CellsPerTile / 2;
        int left = GetOpen(-1), right = GetOpen(1);
        if (left == 0 && right == 0 || needsBoth && (left == 0 || right == 0))
            return null;

        left = left == 0 ? right : left;
        right = right == 0 ? left : right;
        return PackReceiver(Side(left), 0, Side(right), factor);

        static int Side(int tiles) => tiles > 0 ? (tiles - 1) * CellsPerTile + near : (tiles + 1) * CellsPerTile - near;

        int GetOpen(int direction)
        {
            for (int i = 1; i <= MaxSide; i++)
            {
                int other = x + i * direction;
                if (IsVoid(other, y))
                    return 0;
                if (!IsSolid(other, y))
                    return i * direction;
            }

            return 0;
        }
    }

    // How much of every colour the cells of a tile throw back. The graphics are painted with their own shadows and joints.
    // They would swallow the light a second time, so dark cells are lifted towards the brightness of the bright parts of the tile.
    uint[] GetAlbedo(TileData underlay, TileData overlay)
    {
        if (_albedos.TryGetValue((underlay, overlay), out var result))
            return result;

        result = new uint[CellsPerTile * CellsPerTile]; // Nothing between the rooms
        _albedos[(underlay, overlay)] = result;
        if (_palette == null || _tileset.Texture is not IReadOnlyTexture<byte> texture)
        {
            if (underlay != null || overlay != null)
                Array.Fill(result, Pack(0.7f, 0.7f, 0.7f, 1));
            return result;
        }

        var sums = new Vector3[result.Length];
        var counts = new int[result.Length];
        var brightness = new List<float>();
        AddPixels(overlay, null);
        AddPixels(underlay, overlay);
        if (brightness.Count == 0)
            return result;

        brightness.Sort();
        float reference = brightness[(int)(0.8f * (brightness.Count - 1))];
        for (int i = 0; i < result.Length; i++)
        {
            var colour = counts[i] == 0 ? new Vector3(reference) : sums[i] / counts[i];
            float own = Math.Max(0.001f, GetBrightness(colour));
            float target = own + 0.7f * (Math.Max(own, 0.85f * reference) - own);
            colour = Vector3.Lerp(Vector3.One, colour / own, 0.45f); // Otherwise the colours would get garish after a few rounds
            colour *= MathF.Pow(target, 0.2f); // The graphics are very dark because the rooms are, not because the stone is
            colour *= Math.Min(1, MaxAlbedo / Math.Max(0.001f, Math.Max(colour.X, Math.Max(colour.Y, colour.Z))));
            result[i] = Pack(colour.X, colour.Y, colour.Z, 1);
        }

        return result;

        static float GetBrightness(Vector3 colour) => Vector3.Dot(colour, new Vector3(0.299f, 0.587f, 0.114f));

        // Only the pixels that can be seen, those of the other tile lie above them
        void AddPixels(TileData tile, TileData above)
        {
            if (tile == null || tile.NoDraw || tile.ImageNumber >= texture.Regions.Count)
                return;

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

                    var (r, g, b, _) = ApiUtil.UnpackColor(_palette[row[x]]);
                    if (r > 150 && g > 50 && r - b > 90 && r >= g) // Flames and their painted glow
                        continue;

                    var colour = new Vector3(r, g, b) / 255;
                    int cell = y * CellsPerTile / image.Height * CellsPerTile + x * CellsPerTile / image.Width;
                    sums[cell] += colour;
                    counts[cell]++;
                    brightness.Add(GetBrightness(colour));
                }
            }
        }
    }

    // Which cells of a thing are really painted, and is it a plant?
    (byte[] Mask, bool IsGreen) GetShape(TileData tile)
    {
        if (_shapes.TryGetValue(tile, out var result))
            return result;

        result = (null, false);
        if (_tileset.Texture is IReadOnlyTexture<byte> texture && tile.ImageNumber < texture.Regions.Count && _palette != null)
        {
            var image = texture.GetRegionBuffer(tile.ImageNumber);
            var counts = new int[CellsPerTile * CellsPerTile];
            int green = 0, total = 0;
            for (int y = 0; y < image.Height; y++)
            {
                var row = image.GetRow(y);
                for (int x = 0; x < image.Width; x++)
                {
                    byte value = row[x];
                    if (value == 0)
                        continue;

                    counts[y * CellsPerTile / image.Height * CellsPerTile + x * CellsPerTile / image.Width]++;
                    var (r, g, b, _) = ApiUtil.UnpackColor(_palette[value]);
                    total++;
                    if (g > r + 8 && g > b + 12)
                        green++;
                }
            }

            int perCell = Math.Max(1, image.Width * image.Height / counts.Length);
            result = (Array.ConvertAll(counts, x => (byte)(x * 2 >= perCell ? 1 : 0)), total > 0 && green * 2 > total);
        }

        _shapes[tile] = result;
        return result;
    }

    static uint Pack(float r, float g, float b, float a) => ApiUtil.PackColor(ToByte(r), ToByte(g), ToByte(b), ToByte(a));
    static byte ToByte(float value) => (byte)MathF.Round(Math.Clamp(value, 0, 1) * 255);
    static uint PackReceiver(int left, int down, int right, float factor) =>
        ApiUtil.PackColor((byte)(left + 128), (byte)(down + 128), (byte)(right + 128), ToByte(factor));
}
