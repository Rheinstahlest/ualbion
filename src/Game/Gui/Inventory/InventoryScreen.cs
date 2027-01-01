using System;
using UAlbion.Api.Eventing;
using UAlbion.Core;
using UAlbion.Formats.Ids;
using UAlbion.Formats.MapEvents;
using UAlbion.Game.Events;
using UAlbion.Game.Events.Inventory;
using UAlbion.Game.Gui.Controls;

namespace UAlbion.Game.Gui.Inventory;

public class InventoryScreen : Dialog
{
    public InventoryScreen(
        IEvent modeEvent,
        PartyMemberId activeCharacter,
        Func<InventoryPage> getPage,
        bool isLocked = true) : base(DialogPositioning.TopLeft)
    {
        ArgumentNullException.ThrowIfNull(modeEvent);
        ArgumentNullException.ThrowIfNull(getPage);

        var leftPane =
            modeEvent switch
            {
                InventoryOpenEvent _ => new InventoryCharacterPane(activeCharacter, getPage),
                MerchantEvent me => new InventoryMerchantPane(me.MerchantId),
                ChestEvent ce => !isLocked ? (IUiElement)new InventoryChestPane(ce.ChestId) : new InventoryLockPane(ce),
                DoorEvent de => new InventoryLockPane(de),
                ShowBattleLootEvent _ => new InventoryLootPane(),
                _ => throw new InvalidOperationException($"Unexpected inventory mode event {modeEvent}")
            };

        var middlePane = new InventoryMidPane(activeCharacter);
        var merchant = modeEvent as MerchantEvent;
        var exitText = modeEvent switch // The name of the exit button, MAIN.EXE 0x13d06a
        {
            MerchantEvent _ => Base.SystemText.Shop_ExitMerchantScreen,
            ChestEvent _ => Base.SystemText.Chest_ExitChestScreen,
            DoorEvent _ => Base.SystemText.Door_ExitDoorScreen,
            ShowBattleLootEvent _ => Base.SystemText.Combat_ExitCombatScreen,
            _ => Base.SystemText.Inv_LeaveCharacterScreen
        };

        var rightPane = new InventoryRightPane(activeCharacter, merchant != null, exitText, merchant?.MerchantId ?? MerchantId.None);

        // var frameDivider = new FrameDivider(135, 0, 4, 192);

        AttachChild(new UiFixedPositionElement(Base.UiBackground.Slab, UiConstants.UiExtents));
        AttachChild(new FixedPosition(new Rectangle(0, 0, 135, UiConstants.ActiveAreaExtents.Height), leftPane));
        AttachChild(new FixedPosition(new Rectangle(142, 0, 134, UiConstants.ActiveAreaExtents.Height), middlePane));
        AttachChild(new FixedPosition(new Rectangle(280, 0, 71, UiConstants.ActiveAreaExtents.Height), rightPane));
    }
}