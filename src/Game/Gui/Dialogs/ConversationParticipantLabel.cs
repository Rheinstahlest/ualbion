using System;
using UAlbion.Formats.Assets.Sheets;
using UAlbion.Formats.Assets;
using UAlbion.Game.Gui.Controls;
using UAlbion.Game.Gui.Text;
using UAlbion.Game.Text;

namespace UAlbion.Game.Gui.Dialogs;

public class ConversationParticipantLabel : Dialog
{
    public ConversationParticipantLabel(ICharacterSheet sheet, bool isRight)
        : base(isRight ? DialogPositioning.TopRight : DialogPositioning.TopLeft)
    {
        ArgumentNullException.ThrowIfNull(sheet);
        var name = GetName(sheet, isRight);

        // The bar with the name and the box with the portrait form one piece, the portrait is on the outer side
        int boxX = isRight ? 315 : 9;
        int nameX = isRight ? 236 : 45;
        var bar = new FixedPositionStacker();
        bar.Add(new RepeatedBackground(new ButtonFrame(new Spacing(0, 0)) { Theme = BarTheme }), isRight ? nameX : boxX, 4, 115, 12);

        var box = new FixedPositionStacker();
        box.Add(new RepeatedBackground(isRight ? new Spacing(0, 0) : new ButtonFrame(new Spacing(0, 0)) { Theme = EdgeTheme }),
            boxX, isRight ? 16 : 4, 36, isRight ? 27 : 39);
        if (isRight) // The left edge of the box starts below the bar
            box.Add(new ButtonFrame(new Spacing(0, 0)) { Theme = EdgeTheme }, boxX, 16, 1, 27);

        var content = new FixedPositionStacker();
        content.Add(new UiSpriteElement(sheet.PortraitId), boxX + 1, 5);
        content.Add(new UiText(name), nameX + 2, 6, 77, 9);
        content.Add(new Spacing(1, 1), 359, 0); // so that the window isn't moved to the side
        AttachChild(new LayerStacker(bar, box, content));
        /*
        Portrait background
        Portrait background drop shadow
        Portrait
        Text

        Frame:
        (9,4)   (45,4)                 (124,4)
        /-------x---------------------\
        |        Name  (79x12)        |
        |       /---------------------/ (124,16)
        |       |
        |(36x39)|
        |       |
        \-------/ (45, 43)

        (236, 4)              (315, 4)
        /---------------------x-------\
        |Name   (79x12)               |
        \-------------------- \       |
                              |(36x39)|
                              |       |
                              |       |
                              \-------/ (351, 43)

         */
    }

    static ButtonColorScheme EdgeTheme(ButtonState _) => new() { Alpha = 0.3f, TopLeft = CommonColor.White };
    static ButtonColorScheme BarTheme(ButtonState _) => new()
    {
        Alpha = 0.3f,
        TopLeft = CommonColor.White,
        BottomRight = CommonColor.Black2,
        Corners = CommonColor.Grey8
    };

    DynamicText GetName(ICharacterSheet sheet, bool isRight) => new(() =>
    {
        var name = sheet.GetName(ReadVar(V.User.Gameplay.Language));
        return
        [
            new TextBlock(name)
            {
                Alignment = isRight ? TextAlignment.Right : TextAlignment.Left,
                ArrangementFlags = TextArrangementFlags.NoWrap,
                InkId = Base.Ink.White,
            }
        ];
    });
}