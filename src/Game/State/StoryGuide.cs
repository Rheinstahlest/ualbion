using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using UAlbion.Api;
using UAlbion.Config;
using UAlbion.Formats.Ids;

namespace UAlbion.Game.State;

public enum StoryState { Locked, Possible, Done, Unknown }
public enum StoryKind { Needed, Parallel, Optional, Choice }

public record StoryStep(string Chapter, string Id, StoryKind Kind, MapId Map, byte X, byte Y, string Title, string Done, string Open, string Hint);

/// <summary>
/// The steps of the story, from the file mods/Common/story.csv. The state of a step comes only from the saved game (switches,
/// tickers, party, items), so it is also right for old saved games.
///
/// Conditions: "501|502" one of these switches, "77&amp;48" both, "T:225>=2" a ticker, "P:Drirr" is in the party, "I:Document" somebody
/// has the item, "M:HunterClan" or "M:111" the map, "H:22-6" the hours of the clock, "O:Name=Value" an option of a mod,
/// "!" in front turns it round, "always". A "=" at the start of the column "done": this step and the others prove nothing about each other. Without a condition it is not known if the step is done, unless a later one is done.
/// </summary>
public class StoryGuide
{
    public IReadOnlyList<StoryStep> Steps { get; }
    StoryGuide(List<StoryStep> steps) => Steps = steps;

    public static StoryGuide Load(IPathResolver paths, IFileSystem disk, Action<string> warn)
    {
        var steps = new List<StoryStep>();
        var path = paths.ResolvePath("$(MODS)/Common/story.csv");
        if (!disk.FileExists(path))
            return new StoryGuide(steps);

        try
        {
            foreach (var line in disk.ReadAllLines(path).Skip(1)) // The first line has the names of the columns
            {
                var cells = line.Split(';').Select(x => x.Trim(' ', '"')).ToArray();
                if (cells.Length < 10
                    || !int.TryParse(cells[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out int map)
                    || !byte.TryParse(cells[4], NumberStyles.Integer, CultureInfo.InvariantCulture, out byte x)
                    || !byte.TryParse(cells[5], NumberStyles.Integer, CultureInfo.InvariantCulture, out byte y))
                {
                    if (!string.IsNullOrWhiteSpace(line))
                        warn($"story.csv: this line can't be read: {line}");
                    continue;
                }

                var kind = cells[2] switch { "o" => StoryKind.Optional, "c" => StoryKind.Choice, "p" => StoryKind.Parallel, _ => StoryKind.Needed };
                steps.Add(new StoryStep(cells[0], cells[1], kind, new MapId(map), x, y, cells[6], cells[7], cells[8], cells[9]));
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            warn($"story.csv can't be read, is it open in Excel? {e.Message}");
        }

        return new StoryGuide(steps);
    }

    /// <summary>The state of every step, in the same order as the steps</summary>
    public StoryState[] GetStates(IGameState state, Action<string> warn)
    {
        var result = new StoryState[Steps.Count];
        bool isLaterDone = false; // A needed step is also done when a later one is done, some switches are cleared again
        bool isLaterDoneHere = false; // The same for two chapters that can be played in any order
        for (int i = Steps.Count - 1; i >= 0; i--)
        {
            var step = Steps[i];
            if (i < Steps.Count - 1 && step.Chapter != Steps[i + 1].Chapter)
                isLaterDoneHere = false;

            bool isMain = step.Kind != StoryKind.Optional;
            bool isDone = Check(step.Done.TrimStart('='), state, warn) || isMain && !step.Done.StartsWith('=') && (isLaterDone || isLaterDoneHere);
            if (isDone)
            {
                result[i] = StoryState.Done;
                if (step.Kind == StoryKind.Parallel) isLaterDoneHere = true;
                else if (isMain && !step.Done.StartsWith('=')) isLaterDone = true;
            }
        }

        for (int i = 0; i < Steps.Count; i++)
        {
            if (result[i] == StoryState.Done)
                continue;

            var step = Steps[i];
            bool isOpen;
            if (step.Open.Length > 0)
                isOpen = Check(step.Open, state, warn);
            else
            {
                int previous = i - 1;
                while (previous >= 0 && Steps[previous].Kind == StoryKind.Optional)
                    previous--;
                isOpen = previous < 0 || result[previous] == StoryState.Done;
            }

            result[i] = !isOpen ? StoryState.Locked
                : step.Done.Length == 0 && step.Kind == StoryKind.Optional && isLaterChapterDone(i) ? StoryState.Unknown
                : StoryState.Possible;
        }

        return result;

        // For optional steps that leave no trace in the saved game
        bool isLaterChapterDone(int i) =>
            Steps.Select((x, j) => (x, j)).Any(p => p.j > i && p.x.Chapter != Steps[i].Chapter && result[p.j] == StoryState.Done);
    }

    /// <param name="condition">See above</param>
    /// <param name="state">The running game</param>
    /// <param name="warn">For conditions that can't be read</param>
    /// <param name="checkOption">Checks "Name=Value" for the mods</param>
    public static bool Check(string condition, IGameState state, Action<string> warn, Func<string, bool> checkOption = null) =>
        !string.IsNullOrEmpty(condition) && condition.Split('|').Any(x => x.Split('&').All(y => CheckOne(y.Trim(), state, warn, checkOption)));

    static bool CheckOne(string text, IGameState state, Action<string> warn, Func<string, bool> checkOption)
    {
        if (text == "always")
            return true;
        if (text.StartsWith('!'))
            return !CheckOne(text[1..], state, warn, checkOption);
        if (int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int number))
            return state.GetSwitch(new SwitchId(number));

        var name = text.Length > 2 ? text[2..] : "";
        if (text.StartsWith("P:", StringComparison.Ordinal) && Enum.TryParse<Base.PartyMember>(name, out var member))
            return state.Party?.StatusBarOrder.Any(x => x.Id == member) == true;

        if (text.StartsWith("I:", StringComparison.Ordinal) && Enum.TryParse<Base.Item>(name, out var item))
            return state.Party?.StatusBarOrder.Any(x => x.Apparent.Inventory.EnumerateAll().Any(y => y.Item == item)) == true;

        if (text.StartsWith("T:", StringComparison.Ordinal) && name.Split(">=") is { Length: 2 } parts
            && int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out int ticker)
            && int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int value))
            return state.GetTicker(new TickerId(ticker)) >= value;

        if (text.StartsWith("M:", StringComparison.Ordinal))
        {
            if (int.TryParse(name, NumberStyles.Integer, CultureInfo.InvariantCulture, out int map))
                return state.MapId == new MapId(map);
            if (Enum.TryParse<Base.Map>(name, out var mapName))
                return state.MapId == mapName;
        }

        if (text.StartsWith("H:", StringComparison.Ordinal) && name.Split('-') is { Length: 2 } hours
            && int.TryParse(hours[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out int from)
            && int.TryParse(hours[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int to))
        {
            int hour = state.Time.Hour;
            return from <= to ? hour >= from && hour < to : hour >= from || hour < to;
        }

        if (text.StartsWith("O:", StringComparison.Ordinal) && checkOption != null)
            return checkOption(name);

        warn($"unknown condition {text}");
        return false;
    }
}
