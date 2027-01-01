using System;
using System.Collections.Generic;
using System.Globalization;
using System.Numerics;

namespace UAlbion.Game.Entities.Map2D;

/// <summary>One line of the table. Everything that is null stays as the game would do it without the table.</summary>
public record TileMaterial(Vector3 Colour, float? Strength, float Radius, bool IsFlickering, Vector3? Density);

/// <summary>
/// mods/Common/materials.csv: which tiles of the flat maps give off light and how much light they hold back, for everything
/// that can't be recognised by its picture, for example candles. The key is the tileset and the number of the picture. A line
/// with the number of a map only counts there and comes before the lines without one.
/// The file can be edited with Excel, so both ; and , are possible between the columns, and with ; also 0,5 instead of 0.5.
/// </summary>
public class MaterialTable
{
    readonly Dictionary<(int Tileset, int Image, int Map), TileMaterial> _materials = [];
    static readonly Vector3 DefaultColour = new(255, 170, 80);
    const float DefaultRadius = 4;

    public int Count => _materials.Count;

    /// <summary>Returns null if there is nothing in the table for this picture</summary>
    public TileMaterial Get(int tileset, int image, int map) =>
        _materials.TryGetValue((tileset, image, map), out var result) || _materials.TryGetValue((tileset, image, 0), out result)
            ? result
            : null;

    /// <param name="lines">The lines of the file</param>
    /// <param name="warn">Is called for every line that can't be used</param>
    public static MaterialTable Parse(IEnumerable<string> lines, Action<string> warn)
    {
        ArgumentNullException.ThrowIfNull(lines);
        var table = new MaterialTable();
        Dictionary<string, int> columns = null;
        char separator = ';';
        int number = 0;
        foreach (var raw in lines)
        {
            number++;
            var line = raw.Trim().Trim('\uFEFF');
            if (line.Length == 0 || line[0] == '#' || line.StartsWith("\"#", StringComparison.Ordinal))
                continue;

            if (columns == null) // The first line has the names of the columns, their order doesn't matter
            {
                separator = line.Contains(';', StringComparison.Ordinal) ? ';' : ',';
                columns = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                var names = line.Split(separator);
                for (int i = 0; i < names.Length; i++)
                    columns[names[i].Trim(' ', '"')] = i;
                continue;
            }

            var cells = line.Split(separator);
            if (line.Trim(separator, ' ').Length == 0) // Excel leaves such lines behind
                continue;

            try
            {
                if (Number("tileset") is not { } tileset || Number("image") is not { } image)
                {
                    warn?.Invoke($"line {number}: tileset and image are needed");
                    continue;
                }

                var density = Number("density_r") == null && Number("density_g") == null && Number("density_b") == null
                    ? (Vector3?)null
                    : Vector3.Clamp(new Vector3(Number("density_r") ?? 0, Number("density_g") ?? 0, Number("density_b") ?? 0), Vector3.Zero, Vector3.One);

                table._materials[((int)tileset, (int)image, (int)(Number("map") ?? 0))] = new TileMaterial(
                    Vector3.Clamp(new Vector3(
                        Number("light_r") ?? DefaultColour.X,
                        Number("light_g") ?? DefaultColour.Y,
                        Number("light_b") ?? DefaultColour.Z), Vector3.Zero, new Vector3(255)),
                    Number("strength") is { } strength ? Math.Clamp(strength, 0, 5) : null,
                    Math.Clamp(Number("radius") ?? DefaultRadius, 0.5f, 12),
                    Number("flicker") is > 0,
                    density);
            }
            catch (FormatException e)
            {
                warn?.Invoke($"line {number}: {e.Message}");
            }

            float? Number(string column)
            {
                if (!columns.TryGetValue(column, out int index) || index >= cells.Length)
                    return null;
                var text = cells[index].Trim(' ', '"');
                if (text.Length == 0)
                    return null;
                if (separator == ';')
                    text = text.Replace(',', '.');
                return float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out float value) && float.IsFinite(value)
                    ? value
                    : throw new FormatException($"\"{text}\" in the column {column} is not a number");
            }
        }

        return table;
    }
}
