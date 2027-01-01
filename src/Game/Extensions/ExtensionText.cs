using System;
using System.Collections.Generic;
using System.Linq;

namespace UAlbion.Game.Extensions;

/// <summary>
/// A text of an extension. The files look like this:
/// <code>
/// ; A remark for translators
/// [H3|589] The title of the text
/// The text itself. It can have several lines,
/// they are put together.
/// > The lines with an arrow are thoughts, they get another colour in the diary.
/// </code>
/// H3 is the name of the text. After the | is a condition (see <see cref="State.StoryGuide"/>). The first text whose condition is true is used.
/// </summary>
public record ExtensionText(string Id, string Condition, string Title, string Text, string Thought)
{
    public static List<ExtensionText> Parse(IEnumerable<string> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);
        var result = new List<ExtensionText>();
        string id = null, condition = "", title = "";
        List<string> text = [], thought = [];
        foreach (var raw in lines)
        {
            var line = raw.Trim().TrimStart('\uFEFF');
            if (line.Length == 0 || line[0] == ';')
                continue;

            int end = line[0] == '[' ? line.IndexOf(']', StringComparison.Ordinal) : -1;
            if (end > 0)
            {
                finish();
                var head = line[1..end].Split('|', 2);
                id = head[0].Trim();
                condition = head.Length > 1 ? head[1].Trim() : "";
                title = line[(end + 1)..].Trim();
            }
            else if (line[0] == '>') thought.Add(line[1..].Trim());
            else text.Add(line);
        }

        finish();
        return result;

        void finish()
        {
            if (id != null)
                result.Add(new ExtensionText(id, condition, title, string.Join(' ', text), string.Join(' ', thought)));
            text = [];
            thought = [];
        }
    }

    public static ExtensionText Find(IReadOnlyList<ExtensionText> texts, string id, Func<string, bool> check) =>
        texts?.FirstOrDefault(x => string.Equals(x.Id, id, StringComparison.OrdinalIgnoreCase) && (x.Condition.Length == 0 || check(x.Condition)));
}
