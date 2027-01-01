using System;
using System.Collections.Generic;
using System.Linq;
using UAlbion.Game.State;

namespace UAlbion.Game.Extensions;

public record DiaryEntry(string Text, string Thought);

/// <summary>Something in a sketch. IsOpen = Tom doesn't know yet what comes there.</summary>
public record DiaryBox(string Title, bool IsOptional, bool IsOpen);

/// <summary>A page has either entries or a sketch</summary>
public record DiaryPage(string Title, IReadOnlyList<DiaryEntry> Entries, IReadOnlyList<DiaryBox> Sketch);

public static class DiaryPages
{
    const int MaxPageLength = 640; // Letters that fit onto a page
    const int ExtraPerEntry = 40; // The gaps between them
    public const int MaxBoxes = 18;

    public static List<DiaryPage> Create(IReadOnlyList<StoryStep> steps, IReadOnlyList<StoryState> states, Func<string, ExtensionText> find, bool hasThoughts, bool hasSketches)
    {
        ArgumentNullException.ThrowIfNull(steps);
        ArgumentNullException.ThrowIfNull(states);
        ArgumentNullException.ThrowIfNull(find);

        var pages = new List<DiaryPage>();
        foreach (var chapter in steps.Select((x, i) => (Step: x, State: states[i])).GroupBy(x => x.Step.Chapter))
        {
            var title = find($"#{chapter.Key.Split(' ')[0]}")?.Title ?? chapter.Key;
            var entries = new List<DiaryEntry>();
            var boxes = new List<DiaryBox>();
            int length = 0;
            foreach (var (step, state) in chapter)
            {
                bool isOptional = step.Kind == StoryKind.Optional;
                if (state != StoryState.Done)
                {
                    if (state == StoryState.Possible && !isOptional)
                        boxes.Add(new DiaryBox("?", false, true));
                    continue;
                }

                if (find(step.Id) is not { } text)
                    continue;

                boxes.Add(new DiaryBox(text.Title, isOptional, false));
                if (text.Text.Length == 0)
                    continue;

                var entry = new DiaryEntry(text.Text, hasThoughts ? text.Thought : "");
                int size = entry.Text.Length + entry.Thought.Length + ExtraPerEntry;
                if (entries.Count > 0 && length + size > MaxPageLength)
                {
                    pages.Add(new DiaryPage(title, entries, null));
                    entries = [];
                    length = 0;
                }

                entries.Add(entry);
                length += size;
            }

            if (entries.Count > 0)
                pages.Add(new DiaryPage(title, entries, null));

            if (hasSketches && boxes.Count(x => !x.IsOpen) > 1)
                pages.Add(new DiaryPage(title, null, boxes.Take(MaxBoxes).ToList()));
        }

        return pages;
    }
}
