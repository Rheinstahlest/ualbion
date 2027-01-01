using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using UAlbion.Config;

namespace UAlbion.Game.State;

/// <summary>
/// The places for saved games. The player has 1 to 99, the ones that the game fills by itself lie above, so they never
/// take or overwrite one of the player's.
/// </summary>
public static class SaveSlots
{
    public const ushort Last = 99;
    public const ushort Quicksave = 200;
    public const ushort FirstAutosave = 201;
    public const int AutosaveCount = 3;

    /// <summary>The version of a saved game before the last one, it's used if the file is damaged</summary>
    public const string BackupExtension = ".bak";

    public static bool IsAutosave(ushort id) => id is >= FirstAutosave and < FirstAutosave + AutosaveCount;
    public static bool IsAutomatic(ushort id) => id == Quicksave || IsAutosave(id);

    public static string GetPath(IPathResolver resolver, ushort id)
    {
        ArgumentNullException.ThrowIfNull(resolver);
        return resolver.ResolvePath($"$(SAVES)/SAVE.{id:D3}");
    }

    /// <summary>The filled places that belong to the game itself, the newest one first</summary>
    public static List<ushort> GetAutomatic(IPathResolver resolver) =>
        Enumerable.Range(Quicksave, AutosaveCount + 1)
            .Select(x => (ushort)x)
            .Where(x => File.Exists(GetPath(resolver, x)))
            .OrderByDescending(x => File.GetLastWriteTimeUtc(GetPath(resolver, x)))
            .ToList();

    /// <summary>Remember which one was played: the newest file can belong to another game that was only tried out</summary>
    public static void SetLastPlayed(IPathResolver resolver, ushort id)
    {
        try { File.WriteAllText(LastPlayedPath(resolver), id.ToString(CultureInfo.InvariantCulture)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } // It's only a comfort
    }

    /// <summary>The saved game that was loaded or written last</summary>
    public static ushort? GetLastPlayed(IPathResolver resolver)
    {
        try
        {
            var path = LastPlayedPath(resolver);
            if (File.Exists(path)
                && ushort.TryParse(File.ReadAllText(path).Trim(), out var id)
                && File.Exists(GetPath(resolver, id)))
            {
                return id;
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }

        return Enumerable.Range(1, Last - 2) // 98 and 99 were the automatic ones of older versions
            .Select(x => (ushort)x)
            .Where(x => File.Exists(GetPath(resolver, x)))
            .Concat(GetAutomatic(resolver))
            .OrderByDescending(x => File.GetLastWriteTimeUtc(GetPath(resolver, x)))
            .Select(x => (ushort?)x)
            .FirstOrDefault();
    }

    static string LastPlayedPath(IPathResolver resolver) => resolver.ResolvePath("$(SAVES)/LASTPLAYED.TXT");

    /// <summary>The next place for an autosave: an empty one, otherwise the oldest</summary>
    public static ushort GetNextAutosave(IPathResolver resolver) =>
        Enumerable.Range(FirstAutosave, AutosaveCount)
            .Select(x => (ushort)x)
            .OrderBy(x => File.Exists(GetPath(resolver, x)) ? File.GetLastWriteTimeUtc(GetPath(resolver, x)) : DateTime.MinValue)
            .First();
}
