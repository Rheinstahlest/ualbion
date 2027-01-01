using System;
using System.Collections.Generic;
using System.Linq;
using UAlbion.Formats.Ids;

namespace UAlbion.Game.Text;

/// <summary>Letters in changing colours, for things that a mod has added</summary>
public class RainbowText : IText
{
    const int MillisecondsPerStep = 110;
    static readonly InkId[] Inks =
    [
        Base.Ink.Yellow, Base.Ink.Orange, Base.Ink.Red, Base.Ink.Violet, Base.Ink.Blue, Base.Ink.Green
    ];

    readonly string _text;

    public RainbowText(IText source)
    {
        ArgumentNullException.ThrowIfNull(source);
        _text = string.Concat(source.GetBlocks().Select(x => x.Text)).Trim();
    }

    public int Version => (int)(Environment.TickCount64 / MillisecondsPerStep % int.MaxValue);

    public IEnumerable<TextBlock> GetBlocks()
    {
        int step = Version;
        for (int i = 0; i < _text.Length; i++)
        {
            yield return new TextBlock(_text[i].ToString())
            {
                InkId = Inks[(step + _text.Length - i) % Inks.Length], // The colours run from the left to the right
                Alignment = TextAlignment.Center,
                ArrangementFlags = TextArrangementFlags.NoWrap,
                IsJoined = i < _text.Length - 1
            };
        }
    }

    public override string ToString() => _text;
}
