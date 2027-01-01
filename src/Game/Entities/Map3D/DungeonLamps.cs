using System;
using System.Collections.Generic;
using System.Numerics;
using UAlbion.Core.Visual;
using UAlbion.Formats.Assets.Labyrinth;
using UAlbion.Formats.Ids;
using UAlbion.Game.Entities.Map2D;

namespace UAlbion.Game.Entities.Map3D;

/// <summary>
/// For the optional light effects in 3D: finds the lamps and fires of a map and calculates how much of their light gets to
/// the corners of every tile without being stopped by a wall. Also tells the shader which neighbours of a tile are walls,
/// because the corners in front of them get darker.
/// </summary>
public class DungeonLamps
{
    const int NeighbourShift = 12;
    const int LampShift = 20;
    const int MaxLevel = 7;

    // Radius of the light in tiles
    static readonly Dictionary<MapObjectId, float> LampRadius = BuildLampRadius();
    static readonly (int X, int Y)[] Neighbours = [(-1, 0), (1, 0), (0, -1), (0, 1), (-1, -1), (1, -1), (-1, 1), (1, 1)];

    readonly LogicalMap3D _map;
    readonly List<(Vector2 Position, float Radius)> _lamps = [];
    readonly float[] _light; // One value for every corner

    public DungeonLamps(LogicalMap3D map)
    {
        _map = map ?? throw new ArgumentNullException(nameof(map));
        _light = new float[(map.Width + 1) * (map.Height + 1)];
        FindLamps();
        Calculate();
    }

    public int Count => _lamps.Count;

    static Dictionary<MapObjectId, float> BuildLampRadius()
    {
        var result = new Dictionary<MapObjectId, float>();
        void Add(float radius, params Base.DungeonObject[] objects)
        {
            foreach (var x in objects)
                result[x] = radius;
        }

        Add(5.0f, Base.DungeonObject.FirePillar, Base.DungeonObject.FirePillar2, Base.DungeonObject.Fireball, Base.DungeonObject.Flames,
            Base.DungeonObject.FlamesGreen, Base.DungeonObject.FlamesBlue, Base.DungeonObject.GargoyleColumnFire, Base.DungeonObject.GargoyleColumnFire2);
        Add(4.5f, Base.DungeonObject.TorchPedestal, Base.DungeonObject.TorchPedestal2, Base.DungeonObject.TorchPedestal3,
            Base.DungeonObject.Lamp, Base.DungeonObject.CeilingLamp, Base.DungeonObject.RedLampOn, Base.DungeonObject.LanternRed,
            Base.DungeonObject.LanternGreen, Base.DungeonObject.VerticalLight);
        Add(2.5f, Base.DungeonObject.RedLampOvergrown);
        Add(3.0f, Base.DungeonObject.Tree4, // The lamp flower of Jirinaar, painted with colours that stay bright at night
            Base.DungeonObject.LampPlant, Base.DungeonObject.AnimatedOrb, Base.DungeonObject.AnimatedOrb2, Base.DungeonObject.Orb,
            Base.DungeonObject.Orb2, Base.DungeonObject.DiscoPlant, Base.DungeonObject.DiscoPlant2,
            Base.DungeonObject.GraspingTrap, Base.DungeonObject.JellySpirit); // Described as glowing in the game
        return result;
    }

    void FindLamps()
    {
        for (int y = 0; y < _map.Height; y++)
        {
            for (int x = 0; x < _map.Width; x++)
            {
                if (_map.GetObject(x, y) is not { } group)
                    continue;

                float best = 0;
                var position = Vector2.Zero;
                foreach (var part in group.SubObjects)
                {
                    if (part == null || part.ObjectInfoNumber >= _map.Labyrinth.Objects.Count
                        || _map.Labyrinth.Objects[part.ObjectInfoNumber] is not { } definition
                        || !LampRadius.TryGetValue(definition.Id, out var radius) || radius <= best)
                    {
                        continue;
                    }

                    best = radius;
                    position = new Vector2(x, y) + new Vector2(part.X, _map.Labyrinth.GetSouthOffset(part)) / _map.Labyrinth.EffectiveWallWidth;
                }

                if (best > 0)
                    _lamps.Add((position, best));
            }
        }
    }

    bool IsWall(int x, int y) =>
        x >= 0 && y >= 0 && x < _map.Width && y < _map.Height
        && _map.GetWall(x, y).Item2 is { } wall && (wall.Properties & Wall.WallFlags.AlphaTested) == 0;

    public void Calculate()
    {
        int width = _map.Width + 1;
        Array.Clear(_light);
        foreach (var (position, radius) in _lamps)
        {
            int minX = Math.Max(0, (int)(position.X - radius)), maxX = Math.Min(_map.Width, (int)(position.X + radius) + 1);
            int minY = Math.Max(0, (int)(position.Y - radius)), maxY = Math.Min(_map.Height, (int)(position.Y + radius) + 1);
            for (int y = minY; y <= maxY; y++)
            {
                for (int x = minX; x <= maxX; x++)
                {
                    float distance = Vector2.Distance(position, new Vector2(x, y));
                    float amount = 1 - distance / radius;
                    if (amount > 0 && IsVisible(position, new Vector2(x, y)))
                        _light[y * width + x] += amount * amount * 1.6f;
                }
            }
        }

        for (int i = 0; i < _light.Length; i++)
            _light[i] = Math.Min(_light[i], 1);
    }

    bool IsVisible(Vector2 from, Vector2 to)
    {
        const float stepSize = 0.2f;
        var way = to - from;
        float length = way.Length() - 0.15f; // The corner itself always touches the wall
        if (length <= 0)
            return true;

        way = Vector2.Normalize(way);
        for (float t = 0; t < length; t += stepSize)
        {
            var point = from + way * t;
            if (IsWall((int)MathF.Floor(point.X), (int)MathF.Floor(point.Y)))
                return false;
        }

        return true;
    }

    /// <summary>Light at a position in tiles, 0..1</summary>
    public float GetLight(Vector2 position)
    {
        int x = (int)MathF.Floor(position.X), y = (int)MathF.Floor(position.Y);
        if (x < 0 || y < 0 || x >= _map.Width || y >= _map.Height)
            return 0;

        int i = y * (_map.Width + 1) + x, below = i + _map.Width + 1;
        float fx = position.X - x, fy = position.Y - y;
        float top = _light[i] * (1 - fx) + _light[i + 1] * fx;
        float bottom = _light[below] * (1 - fx) + _light[below + 1] * fx;
        return top * (1 - fy) + bottom * fy;
    }

    /// <summary>The information for the shader, see EtmTileFlags.LightingMask</summary>
    public EtmTileFlags GetFlags(int index)
    {
        int x = index % _map.Width, y = index / _map.Width;
        uint result = 0;
        for (int i = 0; i < Neighbours.Length; i++)
            if (IsWall(x + Neighbours[i].X, y + Neighbours[i].Y))
                result |= 1u << (NeighbourShift + i);

        int corner = y * (_map.Width + 1) + x, below = corner + _map.Width + 1;
        result |= Level(corner) << LampShift;
        result |= Level(corner + 1) << (LampShift + 3);
        result |= Level(below) << (LampShift + 6);
        result |= Level(below + 1) << (LampShift + 9);
        return (EtmTileFlags)result;
    }

    uint Level(int corner) => (uint)MathF.Round(_light[corner] * MaxLevel);
}
