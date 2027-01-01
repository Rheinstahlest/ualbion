using UAlbion.Api.Eventing;
using UAlbion.Core.Events;
using UAlbion.Formats.Ids;
using UAlbion.Game.Events;
using UAlbion.Game.Gui.Controls;
using UAlbion.Game.Gui.Text;
using UAlbion.Game.Text;

namespace UAlbion.Game.Gui.Dialogs;

public class TextDialog : ModalDialog
{
    readonly AlbionTaskCore _source = new("TextDialog");
    public AlbionTask Task => _source.UntypedTask;

    readonly IText _text;
    bool _acceptsClicks;

    // Texts have to be above full-screen windows like the inventory (depth 0), otherwise they end up half hidden
    // and can't be clicked away.
    const int TextDepth = 10;

    // Like in the original, an hourglass is shown for 40/60 of a second and then a mouse with a pressed button (MAIN.EXE 0x9580b)
    const float HourglassSeconds = 40 / 60.0f;
    float _openSeconds;
    bool _isClickCursorShown;
    bool _isClosing;

    public TextDialog(IText text, SpriteId portraitId = default, int depth = TextDepth) : base(DialogPositioning.Top, depth)
    {
        On<DismissMessageEvent>(_ => Close());
        On<UiLeftClickEvent>(e => { CloseByMouse(); e.Propagating = false; });
        On<UiRightClickEvent>(e => { CloseByMouse(); e.Propagating = false; });

        // In the original a click anywhere closes the text, not only one on the window itself.
        // The click that opened this window (or closed the previous one) doesn't count.
        On<EngineUpdateEvent>(e =>
        {
            _acceptsClicks = true;
            _openSeconds += e.DeltaSeconds;
            if (_isClosing)
            {
                Close();
                return;
            }

            if (_isClickCursorShown || _openSeconds < HourglassSeconds)
                return;

            _isClickCursorShown = true;
            Raise(new SetCursorEvent(Base.CoreGfx.CursorMouseClick));
        });
        On<AnyInputEvent>(e =>
        {
            if (e.IsMouse)
                CloseByMouse();
        });
        On<CloseWindowEvent>(_ => Close());
        On<AbortEventChainsEvent>(_ => // A game is loaded, the text belongs to the old one
        {
            Raise(new SetCursorEvent(Base.CoreGfx.Cursor));
            Remove();
        });

        _text = text;
        var textSection = new UiText(text, portraitId.IsNone ? 300 : 263).Large(150);

        UiElement content;
        if (!portraitId.IsNone)
        {
            var portrait = new FixedSize(36, 38,
                new ButtonFrame(new UiSpriteElement(portraitId))
                {
                    State = ButtonState.Pressed,
                    Padding = 0
                });
            content = new HorizontalStacker(
                new CentreContent(portrait),
                new Spacing(2, 0),
                new CentreContent(new FixedWidth(263, textSection)));
        }
        else
            content = new CentreContent(new FixedWidth(300, textSection));

        // The window of the original is always 320 wide and at least 64 high, the text is in the middle of it (MAIN.EXE 0x7dc07, 0x7de99)
        var stack = new MinimumSize(306, 50, new Padding(content, 3, 3));
        AttachChild(new DialogFrame(stack) { Background = DialogFrameBackgroundStyle.DarkTint });
    }

    protected override void Subscribed()
    {
        base.Subscribed();
        Raise(new TextShownEvent(string.Concat(System.Linq.Enumerable.Select(_text.GetBlocks(), x => x.Text))));
        Raise(new SetCursorEvent(Base.CoreGfx.CursorWait));
    }

    void CloseByMouse()
    {
        // Closed with the next frame, so that the same click can't press a button of the window that follows
        if (_acceptsClicks)
            _isClosing = true;
    }

    void Close()
    {
        Raise(new SetCursorEvent(Base.CoreGfx.Cursor));
        Remove();
        _source.Complete();
    }
}