using System;
using System.Collections.Generic;
using UAlbion.Game.Gui.Controls;
using UAlbion.Game.Gui.Text;

namespace UAlbion.Game.Gui.Dialogs;

/// <summary>
/// A list of buttons that always fits on the screen: long lists get several columns and can be scrolled page by page.
/// </summary>
public class PagedList : UiElement
{
    const int Rows = 10;
    const int Columns = 3;
    const int PageSize = Rows * Columns;

    readonly IReadOnlyList<IUiElement> _items;
    int _page;

    public PagedList(IReadOnlyList<IUiElement> items)
    {
        _items = items ?? throw new ArgumentNullException(nameof(items));
        On<Events.UiScrollEvent>(e => Turn(e.Delta > 0 ? -1 : 1));
        Build();
    }

    int PageCount => (_items.Count + PageSize - 1) / PageSize;

    void Turn(int direction)
    {
        int page = Math.Clamp(_page + direction, 0, Math.Max(0, PageCount - 1));
        if (page == _page)
            return;

        _page = page;
        Build();
    }

    void Build()
    {
        RemoveAllChildren();

        var columns = new List<IUiElement>();
        int end = Math.Min(_items.Count, (_page + 1) * PageSize);
        for (int start = _page * PageSize; start < end; start += Rows)
        {
            var column = new List<IUiElement>();
            for (int i = start; i < end && i < start + Rows; i++)
                column.Add(_items[i]);

            columns.Add(new VerticalStacker(column) { Greedy = false });
        }

        IUiElement contents = columns.Count == 1 ? columns[0] : new HorizontalStacker(columns);
        if (PageCount > 1)
        {
            contents = new VerticalStacker(
                contents,
                new Spacing(0, 2),
                new HorizontalStacker(
                    new Button("<").OnClick(() => Turn(-1)),
                    new SimpleText($"{_page + 1} / {PageCount}").Center(),
                    new Button(">").OnClick(() => Turn(1))));
        }

        AttachChild(contents);
    }
}
