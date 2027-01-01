using System;
using System.Threading.Tasks;
using UAlbion.Api;
using UAlbion.Api.Visual;

namespace UAlbion.Core.Visual;

/// <summary>
/// Enlarges pixel graphics 2 to 4 times. Slanted edges are found by comparing the colours around every corner of a pixel (the
/// rules are those of the xBR filter by Hyllian), and the parts of the pixel behind the edge get the colour of the neighbour.
/// No new colours are made, so it also works for pictures with a palette, and the animation of the palette goes on.
/// </summary>
public static class PixelScaler
{
    const int Border = 2;
    const float Similar = 15;

    /// <summary>What a pixel looks like, for the comparison</summary>
    readonly record struct Shade(float Y, float U, float V, bool IsVisible);

    static Shade GetShade(uint colour)
    {
        var (r, g, b, a) = ApiUtil.UnpackColor(colour);
        float y = 0.299f * r + 0.587f * g + 0.114f * b;
        return new Shade(y, 0.492f * (b - y), 0.877f * (r - y), a > 127);
    }

    static float Distance(in Shade a, in Shade b)
    {
        if (!a.IsVisible || !b.IsVisible)
            return a.IsVisible == b.IsVisible ? 0 : 200;
        return 0.9f * MathF.Abs(a.Y - b.Y) + 0.35f * MathF.Abs(a.U - b.U) + 0.3f * MathF.Abs(a.V - b.V);
    }

    /// <param name="texture">8 bits per pixel</param>
    /// <param name="factor">2 to 4</param>
    /// <param name="palette">256 colours. Number 0 is transparent.</param>
    /// <param name="wrap">Do the pictures continue on the other side?</param>
    public static ITexture Scale(IReadOnlyTexture<byte> texture, int factor, ReadOnlySpan<uint> palette, bool wrap)
    {
        ArgumentNullException.ThrowIfNull(texture);
        var shades = new Shade[256];
        for (int i = 1; i < Math.Min(256, palette.Length); i++)
            shades[i] = GetShade(palette[i] | 0xff000000);
        return Scale(texture, factor, x => shades[x], wrap);
    }

    public static ITexture Scale(IReadOnlyTexture<uint> texture, int factor, bool wrap) => Scale(texture, factor, GetShade, wrap);

    static ITexture Scale<T>(IReadOnlyTexture<T> texture, int factor, Func<T, Shade> getShade, bool wrap) where T : unmanaged
    {
        ArgumentNullException.ThrowIfNull(texture);
        ArgumentOutOfRangeException.ThrowIfLessThan(factor, 2);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(factor, 4);

        int width = texture.Width, height = texture.Height, layers = texture.ArrayLayers;
        var source = texture.PixelData.ToArray();
        var target = new T[source.Length * factor * factor];
        var regions = texture.Regions;
        if (regions.Count == 0)
        {
            for (int layer = 0; layer < layers; layer++)
                Enlarge(0, 0, width, height, layer);
        }
        else
        {
            Parallel.For(0, regions.Count, i =>
            {
                var region = regions[i];
                Enlarge(region.X, region.Y, Math.Min(region.Width, width - region.X), Math.Min(region.Height, height - region.Y), region.Layer);
            });
        }

        return layers > 1
            ? new ArrayTexture<T>(texture.Id, texture.Name, width * factor, height * factor, layers, target)
            : new SimpleTexture<T>(texture.Id, texture.Name, width * factor, height * factor, target);

        void Enlarge(int left, int top, int w, int h, int layer)
        {
            if (w <= 0 || h <= 0)
                return;

            // With a border, so that there is always a neighbour
            int stride = w + 2 * Border;
            var pixels = new T[stride * (h + 2 * Border)];
            var shades = new Shade[pixels.Length];
            int layerStart = layer * width * height;
            for (int y = -Border; y < h + Border; y++)
            {
                int fromY = wrap ? ((y % h) + h) % h : Math.Clamp(y, 0, h - 1);
                for (int x = -Border; x < w + Border; x++)
                {
                    int fromX = wrap ? ((x % w) + w) % w : Math.Clamp(x, 0, w - 1);
                    int to = (y + Border) * stride + x + Border;
                    pixels[to] = source[layerStart + (top + fromY) * width + left + fromX];
                    shades[to] = getShade(pixels[to]);
                }
            }

            int targetStride = width * factor;
            int targetStart = layerStart * factor * factor + top * factor * targetStride + left * factor;
            for (int y = 0; y < h; y++)
            {
                for (int x = 0; x < w; x++)
                {
                    int at = (y + Border) * stride + x + Border;
                    int to = targetStart + y * factor * targetStride + x * factor;
                    for (int j = 0; j < factor; j++)
                        target.AsSpan(to + j * targetStride, factor).Fill(pixels[at]);

                    // The four corners: lower right, lower left, upper left, upper right
                    CutCorner(pixels, shades, at, 1, stride, target, to, targetStride, factor, 0);
                    CutCorner(pixels, shades, at, stride, -1, target, to, targetStride, factor, 1);
                    CutCorner(pixels, shades, at, -1, -stride, target, to, targetStride, factor, 2);
                    CutCorner(pixels, shades, at, -stride, 1, target, to, targetStride, factor, 3);
                }
            }
        }
    }

    // The names of the neighbours, the corner is between F and H:
    //     B  C
    //  D  E  F  F4
    //  G  H  I  I4
    //     H5 I5
    static void CutCorner<T>(T[] pixels, Shade[] shades, int at, int right, int down, T[] target, int to, int targetStride, int factor, int turn)
    {
        ref readonly var e = ref shades[at];
        ref readonly var f = ref shades[at + right];
        ref readonly var h = ref shades[at + down];
        if (e == f || e == h)
            return;

        ref readonly var b = ref shades[at - down];
        ref readonly var c = ref shades[at - down + right];
        ref readonly var d = ref shades[at - right];
        ref readonly var g = ref shades[at + down - right];
        ref readonly var i = ref shades[at + down + right];
        ref readonly var f4 = ref shades[at + 2 * right];
        ref readonly var i4 = ref shades[at + down + 2 * right];
        ref readonly var h5 = ref shades[at + 2 * down];
        ref readonly var i5 = ref shades[at + 2 * down + right];

        float along = Distance(e, c) + Distance(e, g) + Distance(i, h5) + Distance(i, f4) + 4 * Distance(h, f);
        float across = Distance(h, d) + Distance(h, i5) + Distance(f, i4) + Distance(f, b) + 4 * Distance(e, i);
        if (along >= across)
            return;

        bool isEdge = !IsSame(f, b) && !IsSame(f, c)
            || !IsSame(h, d) && !IsSame(h, g)
            || IsSame(e, i) && (!IsSame(f, f4) && !IsSame(f, i4) || !IsSame(h, h5) && !IsSame(h, i5))
            || IsSame(e, g) || IsSame(e, c);
        if (!isEdge)
            return;

        var neighbour = pixels[Distance(e, f) <= Distance(e, h) ? at + right : at + down];
        float fg = Distance(f, g), hc = Distance(h, c);
        bool isFlat = 2 * fg <= hc && e != g && d != g;
        bool isSteep = fg >= 2 * hc && e != c && b != c;
        for (int j = 0; j < factor; j++)
        {
            for (int k = 0; k < factor; k++)
            {
                float x = (k + 0.5f) / factor, y = (j + 0.5f) / factor;
                if (x + y < 1.49f && !(isFlat && 0.5f * x + y >= 0.99f) && !(isSteep && x + 0.5f * y >= 0.99f))
                    continue;

                int last = factor - 1;
                var (column, row) = turn switch
                {
                    0 => (k, j),
                    1 => (last - j, k),
                    2 => (last - k, last - j),
                    _ => (j, last - k)
                };
                target[to + row * targetStride + column] = neighbour;
            }
        }
    }

    static bool IsSame(in Shade a, in Shade b) => Distance(a, b) < Similar;
}
