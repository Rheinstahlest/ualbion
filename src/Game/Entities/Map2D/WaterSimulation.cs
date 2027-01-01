using System;
using System.Collections.Generic;
using System.Numerics;

namespace UAlbion.Game.Entities.Map2D;

/// <summary>
/// Real waves on the water of a map: the wave equation on a grid. Deep water has fast waves, shallow water slow ones, the edges
/// throw them back, and the current carries them along. Knows nothing about the game, so it can be tested alone.
/// </summary>
public sealed class WaterSimulation
{
    public const int CellSize = 2; // Pixels of the map
    public const float StepSeconds = 1 / 60.0f;
    public const uint Still = 0x80808080; // No slope, no current

    const float ShallowSpeed = 0.012f, DeepSpeed = 0.040f; // Square of the speed, cells per step
    const float DeepWater = 9; // Cells from the edge
    const float WideWater = 7; // From here on it is a basin and no channel
    const float ChannelCurrent = 0.055f, BasinCurrent = 0.008f; // Cells per step
    const float MouthReach = 14;
    const int MaxGap = 60; // Cells. So far the water can run through walls and below the ground
    const float SlopeRange = 0.5f; // Slope at the ends of the scale in the texture

    readonly int[] _index; // Number of the water cell, or -1
    readonly int[] _cells; // Where the water cells are
    readonly int[] _left, _right, _up, _down; // Numbers of the neighbours, an edge is its own neighbour and so throws the wave back
    readonly float[] _height, _speed, _change, _damping, _next;
    readonly Vector2[] _current;
    readonly List<(int Cell, float Strength, float Phase)> _mouths = [];
    readonly int[] _springs; // Water cells where the plant of the fountain pumps
    readonly int[] _running; // Cells with a noticeable current
    uint _random = 12345;
    float _time;

    /// <param name="width">Cells</param>
    /// <param name="height">Cells</param>
    /// <param name="water">0 = no water, 1 = water, 2 = water below a gate</param>
    /// <param name="isBasinEdge">The purple edges of the basins</param>
    /// <param name="springs">Where the water comes from</param>
    public WaterSimulation(int width, int height, byte[] water, bool[] isBasinEdge, IReadOnlyList<int> springs)
    {
        ArgumentNullException.ThrowIfNull(water);
        ArgumentNullException.ThrowIfNull(isBasinEdge);
        ArgumentNullException.ThrowIfNull(springs);
        Width = width;
        Height = height;
        Pixels = new uint[width * height];
        Array.Fill(Pixels, Still);

        _index = new int[water.Length];
        var cells = new List<int>();
        for (int i = 0; i < water.Length; i++)
        {
            int x = i % width, y = i / width;
            bool isWater = water[i] != 0 && x > 0 && y > 0 && x < width - 1 && y < height - 1;
            _index[i] = isWater ? cells.Count : -1;
            if (isWater)
                cells.Add(i);
        }

        _cells = [.. cells];
        int count = _cells.Length;
        _left = new int[count];
        _right = new int[count];
        _up = new int[count];
        _down = new int[count];
        _height = new float[count];
        _speed = new float[count];
        _next = new float[count];
        _change = new float[count];
        _damping = new float[count];
        _current = new Vector2[count];
        var depth = GetDepth();
        for (int n = 0; n < count; n++)
        {
            int i = _cells[n];
            _left[n] = Neighbour(i - 1, n);
            _right[n] = Neighbour(i + 1, n);
            _up[n] = Neighbour(i - width, n);
            _down[n] = Neighbour(i + width, n);
            float deep = Math.Clamp((depth[n] - 1) / DeepWater, 0, 1);
            bool isGate = water[i] == 2;
            _speed[n] = (ShallowSpeed + (DeepSpeed - ShallowSpeed) * deep) * (isGate ? 0.4f : 1); // A gate lets little through
            _damping[n] = isGate ? 0.97f : 0.9925f;
        }

        var found = new List<int>();
        foreach (int i in springs)
            if (_index[i] >= 0)
                found.Add(_index[i]);
        _springs = [.. found];
        FindMouths(isBasinEdge);
        FindCurrent(springs, depth);
        var running = new List<int>();
        for (int n = 0; n < count; n++)
            if (_current[n].LengthSquared() > 0.03f * 0.03f)
                running.Add(n);
        _running = [.. running];
        return;

        int Neighbour(int i, int self) => _index[i] >= 0 ? _index[i] : self;
    }

    public int Width { get; }
    public int Height { get; }
    public int WaterCells => _cells.Length;
    public int Mouths => _mouths.Count;

    /// <summary>For the shader: slope to the right and down, current to the right and down. 128 = 0</summary>
    public uint[] Pixels { get; }

    public bool IsWater(int x, int y) => x >= 0 && y >= 0 && x < Width && y < Height && _index[y * Width + x] >= 0;
    public Vector2 GetCurrent(int x, int y) => IsWater(x, y) ? _current[_index[y * Width + x]] : Vector2.Zero;

    /// <summary>Somebody steps beside the water or something falls in. The position is in pixels of the map.</summary>
    public void Disturb(Vector2 position, float strength, float reach = 9)
    {
        int cx = (int)(position.X / CellSize), cy = (int)(position.Y / CellSize), r = (int)(reach / CellSize) + 3;
        int best = -1;
        float nearest = reach / CellSize;
        for (int y = Math.Max(0, cy - r); y <= Math.Min(Height - 1, cy + r); y++)
        {
            for (int x = Math.Max(0, cx - r); x <= Math.Min(Width - 1, cx + r); x++)
            {
                float distance = MathF.Sqrt((x - cx) * (x - cx) + (y - cy) * (y - cy));
                if (_index[y * Width + x] < 0 || distance > nearest)
                    continue;
                nearest = distance;
                best = y * Width + x;
            }
        }

        if (best >= 0)
            Push(best % Width, best / Width, strength * (1 - 0.6f * nearest * CellSize / reach), 2.2f);
    }

    void Push(int cx, int cy, float strength, float radius)
    {
        int r = (int)MathF.Ceiling(radius * 2);
        for (int y = Math.Max(0, cy - r); y <= Math.Min(Height - 1, cy + r); y++)
        {
            for (int x = Math.Max(0, cx - r); x <= Math.Min(Width - 1, cx + r); x++)
            {
                int n = _index[y * Width + x];
                if (n >= 0)
                    _change[n] -= strength * MathF.Exp(-((x - cx) * (x - cx) + (y - cy) * (y - cy)) / (radius * radius));
            }
        }
    }

    float Random() // 0..1
    {
        _random ^= _random << 13;
        _random ^= _random >> 17;
        _random ^= _random << 5;
        return (_random >> 8) / 16777216.0f;
    }

    public void Step()
    {
        _time += StepSeconds;

        // The water that comes in is never quite even
        foreach (var (cell, strength, phase) in _mouths)
            _change[cell] += strength * (0.008f * MathF.Sin(_time * 3.6f + phase) + 0.005f * MathF.Sin(_time * 5.9f + phase * 1.7f) + 0.010f * (Random() - 0.5f));

        // The plant pumps with slow, strong beats
        float beat = MathF.Sin(_time * 2.6f);
        beat = beat > 0 ? beat * beat * beat : 0;
        for (int i = 0; i < _springs.Length; i++)
            _change[_springs[i]] += 0.0016f * beat + 0.004f * (Random() - 0.5f);

        // Stones on the ground make small waves in the current
        for (int i = 0; i < _running.Length / 400; i++)
        {
            int cell = _cells[_running[(int)(Random() * _running.Length)]];
            Push(cell % Width, cell / Width, 0.045f * (Random() - 0.5f), 1.5f);
        }

        // And something always falls in or breathes on the water, so that small basins at the end of a channel don't look frozen
        for (int i = 0; i < 1 + _cells.Length / 1500; i++)
        {
            int cell = _cells[(int)(Random() * _cells.Length)];
            Push(cell % Width, cell / Width, 0.016f * (Random() - 0.5f), 2.6f);
        }

        for (int n = 0; n < _cells.Length; n++)
        {
            float here = _height[n], left = _height[_left[n]], right = _height[_right[n]], up = _height[_up[n]], down = _height[_down[n]];
            float change = (_change[n] + _speed[n] * (left + right + up + down - 4 * here)) * _damping[n];
            _change[n] = change;
            var current = _current[n];
            float carried = current.X * (current.X > 0 ? here - left : right - here) + current.Y * (current.Y > 0 ? here - up : down - here);
            _next[n] = (here + change - carried) * 0.9985f;
        }

        Array.Copy(_next, _height, _next.Length);
    }

    /// <summary>Writes the visible part into Pixels, in cells</summary>
    public void Draw(int left, int top, int right, int bottom)
    {
        for (int n = 0; n < _cells.Length; n++)
        {
            int i = _cells[n], x = i % Width, y = i / Width;
            if (x < left || y < top || x > right || y > bottom)
                continue;

            uint slopeX = Pack((_height[_right[n]] - _height[_left[n]]) / SlopeRange);
            uint slopeY = Pack((_height[_down[n]] - _height[_up[n]]) / SlopeRange);
            Pixels[i] = slopeX | slopeY << 8 | Pack(_current[n].X * 10) << 16 | Pack(_current[n].Y * 10) << 24;
        }

        static uint Pack(float value) => (uint)Math.Clamp((int)MathF.Round(128 + value * 127), 1, 255);
    }

    // Distance to the edge in cells
    float[] GetDepth()
    {
        var result = new float[Width * Height];
        for (int i = 0; i < result.Length; i++)
            result[i] = _index[i] >= 0 ? 1000 : 0;
        for (int i = Width + 1; i < result.Length; i++)
            if (result[i] > 0)
                result[i] = Math.Min(result[i], Math.Min(Math.Min(result[i - 1], result[i - Width]) + 1, Math.Min(result[i - Width - 1], result[i - Width + 1]) + 1.414f));
        for (int i = result.Length - Width - 2; i >= 0; i--)
            if (result[i] > 0)
                result[i] = Math.Min(result[i], Math.Min(Math.Min(result[i + 1], result[i + Width]) + 1, Math.Min(result[i + Width + 1], result[i + Width - 1]) + 1.414f));

        var depth = new float[_cells.Length];
        for (int n = 0; n < depth.Length; n++)
            depth[n] = result[_cells[n]];
        return depth;
    }

    // Where a channel runs into a basin: channel, purple edge, wall, basin. There the shader lets the water run down the wall.
    void FindMouths(bool[] isBasinEdge)
    {
        for (int n = 0; n < _cells.Length; n++)
        {
            int i = _cells[n], x = i % Width, y = i / Width;
            if (_down[n] != n || y < 4)
                continue;

            bool isPurple = false;
            int gap = 1;
            while (gap <= 14 && y + gap < Height - 2 && _index[i + gap * Width] < 0)
            {
                isPurple |= isBasinEdge[i + gap * Width];
                gap++;
            }

            if (!isPurple || gap > 14 || y + gap >= Height - 2)
                continue;
            if (IsWater(x - 8, y - 3) || IsWater(x + 8, y - 3)) // A bay of the basin itself
                continue;

            for (int k = 0; k < 3; k++)
                if (IsWater(x, y + gap + k))
                    _mouths.Add((_index[i + (gap + k) * Width], 1 - 0.3f * k, x * 0.9f));
        }
    }

    // The water runs from the spring through all channels and basins, also through pipes below walls. The way is searched like water would find it.
    void FindCurrent(IReadOnlyList<int> springs, float[] depth)
    {
        var way = new int[Width * Height];
        Array.Fill(way, -1);
        var queue = new Queue<int>();
        foreach (int spring in springs)
        {
            if (_index[spring] < 0 || way[spring] >= 0)
                continue;
            way[spring] = 0;
            queue.Enqueue(spring);
        }

        if (queue.Count == 0 && _cells.Length > 0) // The fountains are always in the north
        {
            way[_cells[0]] = 0;
            queue.Enqueue(_cells[0]);
        }

        while (true)
        {
            while (queue.TryDequeue(out int i))
                foreach (int next in (ReadOnlySpan<int>)[i - 1, i + 1, i - Width, i + Width])
                    if (_index[next] >= 0 && way[next] < 0)
                    {
                        way[next] = way[i] + 1;
                        queue.Enqueue(next);
                    }

            if (FindNextWater(way) is not { } found)
            {
                int other = Array.FindIndex(_cells, i => way[i] < 0);
                if (other < 0)
                    break;
                found = (_cells[other], 0);
            }

            way[found.Cell] = found.Way;
            queue.Enqueue(found.Cell);
        }

        var fromMouth = new float[_cells.Length];
        Array.Fill(fromMouth, 1000);
        var front = new Queue<int>();
        foreach (var (cell, _, _) in _mouths)
        {
            fromMouth[cell] = 0;
            front.Enqueue(cell);
        }

        while (front.TryDequeue(out int n))
            foreach (int next in (ReadOnlySpan<int>)[_left[n], _right[n], _up[n], _down[n]])
                if (fromMouth[next] > fromMouth[n] + 1)
                {
                    fromMouth[next] = fromMouth[n] + 1;
                    front.Enqueue(next);
                }

        // The way was counted in steps to the side and down. Evened out it only grows along the channel.
        var level = new float[_cells.Length];
        var even = new float[_cells.Length];
        for (int n = 0; n < level.Length; n++)
            level[n] = way[_cells[n]];
        for (int k = 0; k < 200; k++)
        {
            for (int n = 0; n < level.Length; n++)
                even[n] = 0.2f * (level[n] + level[_left[n]] + level[_right[n]] + level[_up[n]] + level[_down[n]]);
            (level, even) = (even, level);
        }

        for (int n = 0; n < _cells.Length; n++)
            _current[n] = new Vector2(
                Math.Clamp(level[_right[n]] - level[_left[n]], -2, 2),
                Math.Clamp(level[_down[n]] - level[_up[n]], -2, 2));

        var wide = Smooth(depth, 0); // Channels are narrow everywhere, basins only at their edges
        for (int k = 0; k < 14; k++)
            wide = Smooth(wide, 1);

        var smooth = new Vector2[_cells.Length];
        for (int k = 0; k < 6; k++)
        {
            for (int n = 0; n < _cells.Length; n++)
                smooth[n] = (2 * _current[n] + _current[_left[n]] + _current[_right[n]] + _current[_up[n]] + _current[_down[n]]) / 6;
            Array.Copy(smooth, _current, smooth.Length);
        }

        for (int n = 0; n < _cells.Length; n++)
        {
            float length = _current[n].Length();
            float basin = Math.Clamp((wide[n] - WideWater * 0.5f) / (WideWater * 0.5f), 0, 1);
            float speed = ChannelCurrent + (BasinCurrent - ChannelCurrent) * basin + 0.032f * basin * MathF.Exp(-fromMouth[n] / MouthReach);
            speed *= 0.35f + 0.65f * Math.Clamp(depth[n] / 3, 0, 1); // Slower at the edges
            _current[n] = length > 0.02f ? _current[n] / length * speed * Math.Min(1, length * 2) : Vector2.Zero;
        }
    }

    float[] Smooth(float[] values, int mode)
    {
        var result = new float[values.Length];
        for (int n = 0; n < values.Length; n++)
        {
            float most = Math.Max(Math.Max(values[_left[n]], values[_right[n]]), Math.Max(values[_up[n]], values[_down[n]]));
            result[n] = mode == 0 ? values[n] : Math.Max(values[n], most); // The deepest place close by
        }

        return result;
    }

    // The closest water that hasn't been reached yet, straight through the ground
    (int Cell, int Way)? FindNextWater(int[] way)
    {
        var from = new Dictionary<int, int>();
        var front = new Queue<(int Cell, int Steps)>();
        foreach (int i in _cells)
            if (way[i] >= 0)
            {
                from[i] = way[i];
                front.Enqueue((i, 0));
            }

        while (front.TryDequeue(out var item))
        {
            var (i, steps) = item;
            if (steps >= MaxGap)
                continue;
            int x = i % Width, y = i / Width;
            foreach (var (nx, ny) in (ReadOnlySpan<(int, int)>)[(x - 1, y), (x + 1, y), (x, y - 1), (x, y + 1)])
            {
                if (nx < 0 || ny < 0 || nx >= Width || ny >= Height)
                    continue;
                int next = ny * Width + nx;
                if (!from.TryAdd(next, from[i] + 1))
                    continue;
                if (_index[next] >= 0)
                    return (next, from[next]);
                front.Enqueue((next, steps + 1));
            }
        }

        return null;
    }
}
