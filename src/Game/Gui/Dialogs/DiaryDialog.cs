using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using UAlbion.Core.Events;
using UAlbion.Formats.Assets;
using UAlbion.Formats.Ids;
using UAlbion.Game.Events;
using UAlbion.Game.Extensions;
using UAlbion.Game.Gui.Controls;
using UAlbion.Game.Gui.Text;
using UAlbion.Game.Text;

namespace UAlbion.Game.Gui.Dialogs;

/// <summary>The diary of an extension: pages with entries and pages with a sketch of the way so far. The last page with text comes first.</summary>
public class DiaryDialog : ModalDialog
{
    const int TextWidth = 320;
    const int BoxWidth = 98, BoxHeight = 20, ColumnGap = 13, RowGap = 6, Columns = 3;
    readonly IReadOnlyList<DiaryPage> _pages;
    readonly Func<string, string> _getText;
    int _page;

    public event EventHandler Closed;

    /// <param name="pages">The pages, the oldest one first</param>
    /// <param name="getText">The words of the dialog itself: Name, Back, Next, Close, Empty</param>
    public DiaryDialog(IReadOnlyList<DiaryPage> pages, Func<string, string> getText) : base(DialogPositioning.Center, 20)
    {
        ArgumentNullException.ThrowIfNull(pages);
        On<UiRightClickEvent>(e => { Close(); e.Propagating = false; });
        On<CloseWindowEvent>(e => { Close(); e.Propagating = false; });
        On<AbortEventChainsEvent>(_ => Close()); // A game is loaded

        _getText = getText;
        _pages = pages.Count > 0 ? pages : [new DiaryPage(null, [new DiaryEntry(Word("Empty", "Nothing has been written down yet."), "")], null)];
        for (_page = _pages.Count - 1; _page > 0 && _pages[_page].Entries == null; _page--) { }
    }

    string Word(string id, string fallback) => _getText?.Invoke(id) is { Length: > 0 } text ? text : fallback;

    protected override void Subscribed()
    {
        base.Subscribed();
        Rebuild();
    }

    void Rebuild()
    {
        RemoveAllChildren();
        var page = _pages[_page];
        var name = Word("Name", "Diary");
        var lines = new List<IUiElement>
        {
            new Spacing(TextWidth, 2),
            new BoldHeader(new SimpleText(page.Title == null ? name : $"{name}: {page.Title}").Fat().Center()),
            new Spacing(0, 4)
        };

        foreach (var entry in page.Entries ?? [])
        {
            lines.Add(new FixedWidth(TextWidth, new UiText(new LiteralText(entry.Text))));
            if (entry.Thought.Length > 0)
            {
                lines.Add(new Spacing(0, 2));
                lines.Add(new FixedWidth(TextWidth, new UiText(new LiteralText(new TextBlock(entry.Thought) { InkId = Base.Ink.Yellow }))));
            }

            lines.Add(new Spacing(0, 6));
        }

        if (page.Sketch != null)
        {
            lines.Add(BuildSketch(page.Sketch));
            lines.Add(new Spacing(0, 6));
        }

        lines.Add(new HorizontalStacker(
            new FixedWidth(100, new Button("< " + Word("Back", "Back")).OnClick(() => Turn(-1))),
            new FixedWidth(120, new Button($"{_page + 1} / {_pages.Count}   {Word("Close", "Close")}").OnClick(Close)),
            new FixedWidth(100, new Button(Word("Next", "Next") + " >").OnClick(() => Turn(1)))));
        lines.Add(new Spacing(0, 2));
        AttachChild(new DialogFrame(new Padding(new VerticalStacker(lines), 3)) { Background = DialogFrameBackgroundStyle.MainMenuPattern });
    }

    // The way goes to and fro like a snake: 1 2 3, below it 6 5 4, below it 7 8 9
    static FixedPositionStacker BuildSketch(IReadOnlyList<DiaryBox> boxes)
    {
        var sketch = new FixedPositionStacker();
        for (int i = 0; i < boxes.Count; i++)
        {
            var (x, y) = position(i);
            if (i > 0)
            {
                var (lastX, lastY) = position(i - 1);
                if (lastY == y)
                    line(Math.Min(x, lastX) + BoxWidth, y + BoxHeight / 2, ColumnGap, 1);
                else
                    line(x + BoxWidth / 2, lastY + BoxHeight, 1, RowGap);
            }

            var box = boxes[i];
            line(x, y, BoxWidth, 1);
            line(x, y + BoxHeight - 1, BoxWidth, 1);
            line(x, y, 1, BoxHeight);
            line(x + BoxWidth - 1, y, 1, BoxHeight);
            var text = new UiText(new LiteralText(new TextBlock(box.Title)
            {
                Alignment = TextAlignment.Center,
                InkId = box.IsOpen ? Base.Ink.Yellow : box.IsOptional ? Base.Ink.YellowOrange : Base.Ink.White
            }), BoxWidth - 4);
            sketch.Add(new CentreContent(text), x + 2, y + 1, BoxWidth - 4, BoxHeight - 2);
        }

        return sketch;

        static (int X, int Y) position(int i)
        {
            int row = i / Columns, column = i % Columns;
            if (row % 2 == 1)
                column = Columns - 1 - column;
            return (column * (BoxWidth + ColumnGap), row * (BoxHeight + RowGap));
        }

        void line(int x, int y, int width, int height)
        {
            var size = new Vector2(width, height);
            sketch.Add(new UiRectangle(CommonColor.BlueGrey6) { DrawSize = size, MeasureSize = size }, x, y, width, height);
        }
    }

    void Turn(int direction)
    {
        int page = Math.Clamp(_page + direction, 0, _pages.Count - 1);
        if (page == _page)
            return;

        _page = page;
        Rebuild();
    }

    public void Close()
    {
        Remove();
        Closed?.Invoke(this, EventArgs.Empty);
    }
}
