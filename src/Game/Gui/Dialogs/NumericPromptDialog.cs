using System;
using UAlbion.Game.Events;
using UAlbion.Game.Gui.Controls;
using UAlbion.Game.Gui.Text;
using UAlbion.Formats.Config;
using UAlbion.Game.Text;

namespace UAlbion.Game.Gui.Dialogs;

public class NumericPromptDialog : ModalDialog
{
    public NumericPromptDialog(IText text, int min, int max, int depth) : base(DialogPositioning.Center, depth)
    {
        On<CloseWindowEvent>(_ => Close());

        On<AnswerNumberEvent>(e => { Value = Math.Clamp(e.Value, min, max); Close(); });

        // The number can also be typed
        On<TextEntryCompleteEvent>(_ => Close());
        On<TextEntryAbortEvent>(_ => { Value = min; Close(); });
        On<TextEntryBackspaceEvent>(_ => Value = Math.Max(min, Value / 10));
        On<TextEntryCharEvent>(e =>
        {
            if (e.Character.Value is < '0' or > '9')
                return;

            int digit = e.Character.Value - '0';
            long value = Value * 10L + digit;
            Value = (int)Math.Clamp(value > max ? digit : value, min, max);
        });

        var textSection = new UiText(text);
        var slider = new Slider(() => Value, x => Value = x, min, max);
        var button = new Button(Base.SystemText.MsgBox_OK).OnClick(Close);
        Value = min;

        // 30
        var stack = new VerticalStacker(
            new ButtonFrame(
                new HorizontalStacker(
                    textSection,
                    new Spacing(0, 31)))
            {
                State = ButtonState.Pressed
            },
            new Spacing(0, 5),
            slider,
            new Spacing(0, 5),
            button,
            new Spacing(186, 0));
        AttachChild(new DialogFrame(stack) { Background = DialogFrameBackgroundStyle.MainMenuPattern });
    }

    protected override void Subscribed() => Raise(new PushInputModeEvent(InputMode.TextEntry));
    protected override void Unsubscribed() => Raise(new PopInputModeEvent());

    /*
    void Respond(int response)
    {
        Value = response;
        Close();
    }
    */

    void Close()
    {
        Remove();
        Closed?.Invoke(this, EventArgs.Empty);
    }

    public event EventHandler<EventArgs> Closed;
    public int Value { get; private set; }
}