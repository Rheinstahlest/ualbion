using UAlbion.Formats.Assets.Inv;
using UAlbion.Formats.Ids;
using UAlbion.Game.Events.Inventory;
using UAlbion.Game.Gui.Controls;
using UAlbion.Game.Gui.Text;

namespace UAlbion.Game.Gui.Inventory;

/// <summary>
/// "Items left behind": the booty after a fight (MAIN.EXE 0x64bbf)
/// </summary>
public class InventoryLootPane : UiElement
{
    const int InventoryWidth = 6;
    const int InventoryHeight = 4;

    public InventoryLootPane()
    {
        var id = new InventoryId(InventoryType.CombatLoot, 0);

        var backgroundStack = new FixedPositionStacker();
        backgroundStack.Add(new UiSpriteElement(Base.Picture.LootPile), 0, 0);
        AttachChild(backgroundStack);

        var slotSpans = new IUiElement[InventoryHeight];
        for (int j = 0; j < InventoryHeight; j++)
        {
            var slotsInRow = new IUiElement[InventoryWidth];
            for (int i = 0; i < InventoryWidth; i++)
            {
                int index = j * InventoryWidth + i;
                slotsInRow[i] = new LogicalInventorySlot(new InventorySlotId(id, (ItemSlotId)((int)ItemSlotId.Slot0 + index)));
            }
            slotSpans[j] = new HorizontalStacker(slotsInRow);
        }

        var slotStack = new VerticalStacker(slotSpans);
        var slotHalfFrame = new ButtonFrame(slotStack) {Theme = ButtonTheme.InventoryOuterFrame, Padding = -1 };
        var goldButton = new LogicalInventorySlot(new InventorySlotId(id, ItemSlotId.Gold));
        var foodButton = new LogicalInventorySlot(new InventorySlotId(id, ItemSlotId.Rations));

        var takeAllButton =
            new Button(
                (UiElement)new UiTextBuilder(TextId.From(Base.UAlbionString.TakeAll)).Center()
            ).OnClick(() => Raise(new TakeCombatLootEvent()));

        var header = new Header(Base.SystemText.Combat_ItemsLeftBehind);
        var moneyAndFoodStack = new HorizontalStacker(goldButton, takeAllButton, foodButton);

        var stack = new VerticalStacker(
            new Spacing(0, 1),
            new FixedWidth(127, header),
            slotHalfFrame,
            new Spacing(0, 74),
            moneyAndFoodStack
        ) { Greedy = false };

        AttachChild(stack);
    }
}
