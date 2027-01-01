using System;
using System.Collections.Generic;
using UAlbion.Formats.Ids;
using UAlbion.Game.Events;
using UAlbion.Game.Gui.Controls;
using UAlbion.Game.Gui.Text;
using UAlbion.Game.Text;

namespace UAlbion.Game.Gui.Dialogs;

/// <summary>
/// Shows a list of items as pictures and lets the player choose one of them (MAIN.EXE 0x7ec65).
/// </summary>
public class ItemPromptDialog : ModalDialog
{
    const int Columns = 9;

    public ItemPromptDialog(IText prompt, int depth, IReadOnlyList<ItemId> items) : base(DialogPositioning.Center, depth)
    {
        ArgumentNullException.ThrowIfNull(items);
        On<DismissMessageEvent>(_ => Close());
        On<UiRightClickEvent>(e => { e.Propagating = false; Close(); });
        On<CloseWindowEvent>(_ => Close());
        _prompt = prompt;
        _items = items;
    }

    readonly IText _prompt;
    readonly IReadOnlyList<ItemId> _items;
    bool _isBuilt;

    public event EventHandler Closed;
    public ItemId Result { get; private set; }

    protected override void Subscribed()
    {
        base.Subscribed();
        if (_isBuilt)
            return;
        _isBuilt = true;

        var rows = new List<IUiElement>();
        for (int start = 0; start < _items.Count; start += Columns)
        {
            var row = new List<IUiElement>();
            for (int i = start; i < _items.Count && i < start + Columns; i++)
            {
                row.Add(BuildItem(_items[i]));
                row.Add(new Spacing(2, 0));
            }

            rows.Add(new NonGreedy(new HorizontalStacker(row)));
            rows.Add(new Spacing(0, 2));
        }

        var contents = new VerticalStacker(
            new FixedSizePanel(Columns * 22 + 8, 15, new UiText(_prompt)),
            new Spacing(0, 4),
            new VerticalStacker(rows),
            new Spacing(0, 2),
            new NonGreedy(new Button(Base.SystemText.MsgBox_CloseWindow) { DoubleFrame = true }.OnClick(Close)));

        AttachChild(new DialogFrame(new Padding(contents, 6)) { Background = DialogFrameBackgroundStyle.MainMenuPattern });
    }

    NonGreedy BuildItem(ItemId id)
    {
        var item = Assets.LoadItem(id);
        var picture = new FixedSize(16, 16, new UiSpriteElement(item.Icon) { SubId = item.IconSubId });
        return new NonGreedy(new Button(picture) { Padding = 1, Margin = 0 }
            .OnClick(() =>
            {
                Result = id;
                Close();
            })
            .OnHover(() =>
            {
                Raise(new HoverTextEvent(new LiteralText(Assets.LoadStringSafe(item.Name))));
                Raise(new SetCursorEvent(Base.CoreGfx.CursorSelected));
            })
            .OnBlur(() =>
            {
                Raise(new HoverTextEvent(null));
                Raise(new SetCursorEvent(Base.CoreGfx.Cursor));
            }));
    }

    void Close()
    {
        Raise(new HoverTextEvent(null));
        Raise(new SetCursorEvent(Base.CoreGfx.Cursor));
        Remove();
        Closed?.Invoke(this, EventArgs.Empty);
    }
}
