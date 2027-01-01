using System;
using UAlbion.Formats.Assets;
using UAlbion.Formats.Ids;
using UAlbion.Game.Events;
using UAlbion.Game.Events.Inventory;
using UAlbion.Game.Gui.Controls;
using UAlbion.Game.Gui.Text;
using UAlbion.Game.Text;

namespace UAlbion.Game.Gui.Dialogs;

/// <summary>
/// Show a yes/no dialog box. These should only be created by DialogManager, if any code
/// needs to prompt the player for a yes/no answer it should raise a YesNoPromptEvent.
/// </summary>
class YesNoMessageBox : ModalDialog
{
    void OnButton(bool isYes)
    {
        Result = isYes;
        Remove();
        Closed?.Invoke(this, EventArgs.Empty);
    }

    static TextFilter BuildButtonText(IText text, BlockId blockNumber, TextId fallback, ITextFormatter textFormatter) =>
        new(x => { x.Alignment = TextAlignment.Center; return true; })
            {
                Source = 
                    new TextFallback(
                        new TextFilter(x => x.BlockId == blockNumber) { Source = text },
                        textFormatter.Format(fallback))
            };

    public YesNoMessageBox(IText text, int depth, ITextFormatter textFormatter) : base(DialogPositioning.Center, depth)
    {
        On<RespondEvent>(e =>
        {
            if (e.Option != 1 && e.Option != 2) return;
            OnButton(e.Option == 1);
        });
        On<InventoryCloseEvent>(_ => OnButton(false)); // Escape in the inventory

        var body = new TextFilter(x => x.BlockId == BlockId.MainText) { Source = text };
        // Some questions bring their own answers, e.g. "{BLOK000} Yes, launch. {BLOK001}No, wait." (MAIN.EXE 0x3d43b)
        var yesText = BuildButtonText(text, (BlockId)0, Base.SystemText.MsgBox_Yes, textFormatter);
        var noText = BuildButtonText(text, (BlockId)1, Base.SystemText.MsgBox_No, textFormatter);

        var elements = new VerticalStacker(
            new Spacing(0, 5),
            new FixedSizePanel(234, 30, new UiText(body)),
            new Spacing(0, 5),
            new HorizontalStacker(
                new Spacing(11, 0),
                new FixedSize(102, 14, new Button(yesText) { DoubleFrame = true, Margin = 0 }
                    .OnClick(() => OnButton(true))),
                new Spacing(9, 0),
                new FixedSize(102, 14, new Button(noText) { DoubleFrame = true, Margin = 0 }
                    .OnClick(() => OnButton(false))),
                new Spacing(10, 0)
            ),
            new Spacing(0, 5)
        );

        var horizontalPad = new HorizontalStacker(
            new Spacing(6, 0),
            elements,
            new Spacing(6, 0)
        );

        AttachChild(new DialogFrame(horizontalPad));
    }

    public event EventHandler Closed;
    public bool Result { get; private set; }
}