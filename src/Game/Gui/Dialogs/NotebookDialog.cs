using System;
using System.Collections.Generic;
using UAlbion.Core.Events;
using UAlbion.Game.Events;
using UAlbion.Game.Gui.Controls;
using UAlbion.Game.Gui.Text;
using UAlbion.Game.Text;

namespace UAlbion.Game.Gui.Dialogs;

/// <summary>The texts that were shown last, the newest page comes first</summary>
public class NotebookDialog : ModalDialog
{
    const int TextWidth = 320;
    const int MaxPageLength = 620; // Letters that fit onto a page
    readonly List<string> _pages = [];
    int _page;

    public event EventHandler Closed;

    public NotebookDialog(IReadOnlyList<string> entries) : base(DialogPositioning.Center, 20) // Also above a conversation
    {
        ArgumentNullException.ThrowIfNull(entries);
        On<UiRightClickEvent>(e => { Close(); e.Propagating = false; });
        On<CloseWindowEvent>(e => { Close(); e.Propagating = false; });
        On<AbortEventChainsEvent>(_ => Close()); // A game is loaded

        var page = "";
        foreach (var entry in entries)
        {
            var text = entry.Length > MaxPageLength ? entry[..MaxPageLength] + "..." : entry;
            if (page.Length > 0 && page.Length + text.Length > MaxPageLength)
            {
                _pages.Add(page);
                page = "";
            }

            page += (page.Length > 0 ? "\n" : "") + text;
        }

        if (page.Length > 0 || _pages.Count == 0)
            _pages.Add(page.Length > 0 ? page : "Nothing has been written down yet.");

        _page = _pages.Count - 1;
    }

    protected override void Subscribed()
    {
        base.Subscribed();
        Rebuild();
    }

    void Rebuild()
    {
        RemoveAllChildren();
        var lines = new List<IUiElement>
        {
            new Spacing(TextWidth, 2),
            new BoldHeader(new SimpleText("Notebook").Fat().Center()),
            new Spacing(0, 4)
        };

        foreach (var entry in _pages[_page].Split('\n'))
        {
            lines.Add(new FixedWidth(TextWidth, new UiText(new LiteralText(entry))));
            lines.Add(new Spacing(0, 4));
        }

        lines.Add(new HorizontalStacker(
            new FixedWidth(100, new Button("< Older").OnClick(() => Turn(-1))),
            new FixedWidth(120, new Button($"{_page + 1} / {_pages.Count}   Close").OnClick(Close)),
            new FixedWidth(100, new Button("Newer >").OnClick(() => Turn(1)))));
        lines.Add(new Spacing(0, 2));
        AttachChild(new DialogFrame(new Padding(new VerticalStacker(lines), 3)) { Background = DialogFrameBackgroundStyle.MainMenuPattern });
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
