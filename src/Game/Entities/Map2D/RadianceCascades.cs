using System;
using System.Numerics;
using System.Threading.Tasks;

namespace UAlbion.Game.Entities.Map2D;

/// <summary>
/// Calculates how light spreads over a flat map, with soft shadows and light that is thrown back by the walls.
/// The method is called radiance cascades and was developed by Alexander Sannikov for Path of Exile 2: many probes look
/// around over a short distance in a few directions, fewer probes look further away in more directions. Every level has
/// the same amount of work, no matter how many lights there are.
/// </summary>
public sealed class RadianceCascades
{
    const int Levels = 4; // They reach 1, 4, 16 and 64 cells further, together 85
    const int FirstDirections = 6;
    const float BounceStrength = 0.55f;

    readonly Vector4[][] _scenes = new Vector4[Levels][]; // Light that is given off per cell (XYZ) and density (W). Every level has half the size.
    readonly Vector4[][] _light = new Vector4[Levels][]; // For every probe and direction: XYZ = light that arrives
    readonly Vector2[][] _directions = new Vector2[Levels][];
    Vector3[] _previous;

    public int Width { get; }
    public int Height { get; }

    /// <summary>The scene for the next calculation: light that a cell gives off (XYZ), density (W, 0 = air)</summary>
    public Vector4[] Scene => _scenes[0];
    public Vector3[] Result { get; private set; }

    /// <summary>Where the light comes from. The longer, the more of it comes from one side (at most 1).</summary>
    public Vector2[] Direction { get; private set; }

    public RadianceCascades(int width, int height)
    {
        const int step = 1 << (Levels - 1);
        if (width % step != 0 || height % step != 0)
            throw new ArgumentException($"The size has to be a multiple of {step}");

        Width = width;
        Height = height;
        Result = new Vector3[width * height];
        Direction = new Vector2[width * height];
        _previous = new Vector3[width * height];
        for (int level = 0; level < Levels; level++)
        {
            int directions = FirstDirections << (2 * level);
            _scenes[level] = new Vector4[(width >> level) * (height >> level)];
            _light[level] = new Vector4[(width >> level) * (height >> level) * directions];
            _directions[level] = new Vector2[directions];
            for (int i = 0; i < directions; i++)
            {
                float angle = (i + 0.5f) * 2 * MathF.PI / directions;
                _directions[level][i] = new Vector2(MathF.Cos(angle), MathF.Sin(angle));
            }
        }
    }

    /// <summary>Moves the last result, so that it still fits after the visible part of the map has changed</summary>
    public void Scroll(int cellsX, int cellsY)
    {
        for (int y = 0; y < Height; y++)
        {
            for (int x = 0; x < Width; x++)
            {
                int oldX = Math.Clamp(x + cellsX, 0, Width - 1), oldY = Math.Clamp(y + cellsY, 0, Height - 1);
                _previous[y * Width + x] = Result[oldY * Width + oldX];
            }
        }

        (_previous, Result) = (Result, _previous);
    }

    /// <summary>The light at a position in cells</summary>
    public Vector3 GetLight(Vector2 position)
    {
        float x = Math.Clamp(position.X - 0.5f, 0, Width - 1.001f), y = Math.Clamp(position.Y - 0.5f, 0, Height - 1.001f);
        int i = (int)y * Width + (int)x;
        x -= (int)x;
        y -= (int)y;
        return Vector3.Lerp(Vector3.Lerp(Result[i], Result[i + 1], x), Vector3.Lerp(Result[i + Width], Result[i + Width + 1], x), y);
    }

    public void Calculate()
    {
        // Walls that are lit give off a part of that light themselves
        for (int i = 0; i < Scene.Length; i++)
        {
            float density = Scene[i].W;
            if (density > 0.05f)
                Scene[i] += new Vector4(BounceStrength * Math.Min(1, density) * density * Result[i], 0);
        }

        for (int level = 1; level < Levels; level++)
            Shrink(level);
        for (int level = Levels - 1; level >= 0; level--)
        {
            int current = level;
            Parallel.For(0, Height >> level, y => CalculateRow(current, y));
        }

        var light = _light[0];
        for (int i = 0; i < _previous.Length; i++)
        {
            var sum = Vector4.Zero;
            var flow = Vector2.Zero;
            for (int k = 0; k < FirstDirections; k++)
            {
                var value = light[i * FirstDirections + k];
                sum += value;
                flow += (value.X + value.Y + value.Z) * _directions[0][k];
            }

            Direction[i] = flow / Math.Max(1e-6f, sum.X + sum.Y + sum.Z);
            sum /= FirstDirections;
            _previous[i] = Vector3.Lerp(Result[i], new Vector3(sum.X, sum.Y, sum.Z), 0.5f); // Calms down small jumps
        }

        (_previous, Result) = (Result, _previous);
    }

    void Shrink(int level)
    {
        var source = _scenes[level - 1];
        var target = _scenes[level];
        int width = Width >> level, height = Height >> level, sourceWidth = width * 2;
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                int i = y * 2 * sourceWidth + x * 2;
                target[y * width + x] = (source[i] + source[i + 1] + source[i + sourceWidth] + source[i + sourceWidth + 1]) / 4;
            }
        }
    }

    void CalculateRow(int level, int y)
    {
        int width = Width >> level;
        var light = _light[level];
        var directions = _directions[level];
        var next = level == Levels - 1 ? null : _light[level + 1];
        int nextWidth = width >> 1, nextHeight = (Height >> level) >> 1;

        // All lengths are in cells of this level
        float cell = 1 << level;
        float start = ((1 << (2 * level)) - 1) / 3.0f / cell;
        float end = ((1 << (2 * (level + 1))) - 1) / 3.0f / cell;

        for (int x = 0; x < width; x++)
        {
            var probe = new Vector2(x + 0.5f, y + 0.5f);
            int target = (y * width + x) * directions.Length;
            if (next == null)
            {
                for (int i = 0; i < directions.Length; i++)
                    light[target + i] = Trace(level, probe + directions[i] * start, probe + directions[i] * end, out _);
                continue;
            }

            Array.Clear(light, target, directions.Length);
            int nextX = (int)MathF.Floor((x + 0.5f) / 2 - 0.5f), nextY = (int)MathF.Floor((y + 0.5f) / 2 - 0.5f);
            float partX = (x + 0.5f) / 2 - 0.5f - nextX, partY = (y + 0.5f) / 2 - 0.5f - nextY;

            // The four probes of the next level around this one. The rays end exactly where the rays of those probes begin,
            // otherwise there would be rings around the lights.
            for (int corner = 0; corner < 4; corner++)
            {
                int offsetX = corner & 1, offsetY = corner >> 1;
                int cornerX = Math.Clamp(nextX + offsetX, 0, nextWidth - 1), cornerY = Math.Clamp(nextY + offsetY, 0, nextHeight - 1);
                float part = (offsetX == 1 ? partX : 1 - partX) * (offsetY == 1 ? partY : 1 - partY);
                var nextProbe = new Vector2(cornerX * 2 + 1, cornerY * 2 + 1);
                int far = (cornerY * nextWidth + cornerX) * directions.Length * 4;
                for (int i = 0; i < directions.Length; i++, far += 4)
                {
                    var sum = Trace(level, probe + directions[i] * start, nextProbe + directions[i] * end, out float open);
                    if (open > 0.01f)
                        sum += (next[far] + next[far + 1] + next[far + 2] + next[far + 3]) * (open / 4);
                    light[target + i] += sum * part;
                }
            }
        }
    }

    Vector4 Trace(int level, Vector2 from, Vector2 to, out float open)
    {
        int width = Width >> level, height = Height >> level;
        var scene = _scenes[level];
        var way = to - from;
        int steps = Math.Max(1, (int)(way.Length() + 0.5f));
        way /= steps;
        float length = way.Length() * (1 << level);

        var sum = Vector4.Zero;
        var position = from + way * 0.5f;
        open = 1;
        for (int step = 0; step < steps; step++, position += way)
        {
            int x = (int)position.X, y = (int)position.Y;
            if (position.X < 0 || position.Y < 0 || x >= width || y >= height)
            {
                open = 0;
                break;
            }

            var value = scene[y * width + x];
            float loss = 1 + value.W * length;
            sum += value * (open * length / loss); // Dense cells also hold back their own light, so walls never throw back more than they get
            open /= loss;
            if (open < 0.01f)
                break;
        }

        return sum;
    }
}
