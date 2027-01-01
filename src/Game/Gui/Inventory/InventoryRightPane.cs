using System.Linq;
using UAlbion.Core.Visual;
using UAlbion.Formats.Assets.Inv;
using UAlbion.Formats.Ids;
using UAlbion.Game.Events.Inventory;
using UAlbion.Game.Gui.Controls;
using UAlbion.Game.Gui.Text;
using UAlbion.Game.State;
using UAlbion.Game.Text;

namespace UAlbion.Game.Gui.Inventory;

public class InventoryRightPane : UiElement
{
    const int InventoryWidth = 4;
    const int InventoryHeight = 6;

#pragma warning disable CA1506 // '.ctor' is coupled with '41' different types from '15' different namespaces. Rewrite or refactor the code to decrease its class coupling below '41'.
    public InventoryRightPane(PartyMemberId activeCharacter, bool showTotalPartyGold, Base.SystemText exitText, MerchantId activeMerchant = default)
    {
        var header = new Header(Base.SystemText.Inv_Backpack);

        var sheetId = activeCharacter.ToSheet();
        var slotSpans = new IUiElement[InventoryHeight];
        for (int j = 0; j < InventoryHeight; j++)
        {
            var slotsInRow = new IUiElement[InventoryWidth];
            for (int i = 0; i < InventoryWidth; i++)
            {
                int index = j * InventoryWidth + i;
                slotsInRow[i] = new LogicalInventorySlot(new InventorySlotId(sheetId, (ItemSlotId)((int)ItemSlotId.Slot0 + index)), activeMerchant);
            }
            slotSpans[j] = new HorizontalStacker(slotsInRow);
        }

        var slotStack = new VerticalStacker(slotSpans);
        var slotFrame = new ButtonFrame(slotStack) { State = ButtonState.Pressed, Padding = -1 };

        // Positions like in the original
        var stack = new FixedPositionStacker()
            .Add(header, 1, 1, 69, 9)
            .Add(slotFrame, 0, 12, 70, 128);

        int exitY = 170;
        if (showTotalPartyGold)
        {
            // Built lazily: services can't be resolved from a constructor (not attached
            // yet) — this crashed every merchant screen with an NRE.
            stack.Add(new PartyGoldSummary(), 1, 141);
            exitY = 175;
        }
        else
        {
            stack.Add(new LogicalInventorySlot(new InventorySlotId(activeCharacter, ItemSlotId.Gold)), 0, 141, 35, 20);
            stack.Add(new LogicalInventorySlot(new InventorySlotId(activeCharacter, ItemSlotId.Rations)), 35, 141, 35, 20);
        }

        stack.Add(new InventoryExitButton(exitText).OnClick(() => Raise(new InventoryCloseEvent())), 9, exitY);
        AttachChild(stack);
    }
#pragma warning restore CA1506 // '.ctor' is coupled with '41' different types from '15' different namespaces. Rewrite or refactor the code to decrease its class coupling below '41'.

    /// <summary>Total-party-gold display for merchant screens. Builds its content on
    /// subscription because it needs ITextFormatter / IParty from the exchange.</summary>
    sealed class PartyGoldSummary : UiElement
    {
        int _version;

        public PartyGoldSummary() => On<InventoryChangedEvent>(_ => _version++);

        protected override void Subscribed()
        {
            if (Children.Count > 0)
                return;

            var tf = Resolve<ITextFormatter>();
            AttachChild(new Button(
                    new VerticalStacker(
                        new Spacing(64, 0),
                        new UiSpriteElement(Base.CoreGfx.UiGold) { Flags = SpriteFlags.Highlight },
                        new UiText(tf.Format(Base.SystemText.Shop_GoldAll)),
                        new UiText(new DynamicText(() =>
                        {
                            int total = Resolve<IParty>().TotalGold;
                            return [new TextBlock($"{total / 10}.{total % 10}") { Alignment = TextAlignment.Center }];
                        }, _ => _version))
                    ) { Greedy = false })
                { IsPressed = true });
        }
    }
}