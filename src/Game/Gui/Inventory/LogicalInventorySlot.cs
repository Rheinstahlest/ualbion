using System.Collections.Generic;
using UAlbion.Config;
using UAlbion.Core;
using UAlbion.Formats.Assets.Inv;
using UAlbion.Formats.Ids;
using UAlbion.Game.Events;
using UAlbion.Game.Events.Inventory;
using UAlbion.Game.Gui.Controls;
using UAlbion.Game.Input;
using UAlbion.Game.State;
using UAlbion.Game.State.Player;
using UAlbion.Game.Text;

namespace UAlbion.Game.Gui.Inventory;

public class LogicalInventorySlot : UiElement
{
    readonly InventorySlotId _id;
    readonly VisualInventorySlot _visual;
    readonly MerchantId _activeMerchant;
    int _version = 1;

    // The slot under the mouse. When the mouse moves straight from one slot to the next, the new slot is told
    // about it before the old one, so the old one must not take the name and the golden cursor away again.
    static LogicalInventorySlot _hoveredSlot;

    public LogicalInventorySlot(InventorySlotId id, MerchantId activeMerchant = default)
    {
        _activeMerchant = activeMerchant;
        On<InventoryChangedEvent>(e =>
        {
            if (e.Id == _id.Id)
                _version++;
        });

        _id = id;

        IText amountSource;
        if (id.Slot == ItemSlotId.Gold)
        {
            amountSource = new DynamicText(() =>
            {
                var gold = Inventory?.Gold.Amount ?? 0;
                return [new TextBlock($"{gold / 10}.{gold % 10}")]; // todo: i18n: May need to vary based on the current game language
            }, _ => _version);
        }
        else if (id.Slot == ItemSlotId.Rations)
        {
            amountSource = new DynamicText(() =>
            {
                var food = Inventory?.Rations.Amount ?? 0;
                return [new TextBlock(food.ToString())]; // todo: i18n: Will need to be changed if we support a language that doesn't use Hindu-Arabic numerals.
            }, _ => _version);
        }
        else
        {
            amountSource = new DynamicText(() =>
            {
                var slotInfo = Slot;
                return slotInfo == null || slotInfo.Amount < 2
                    ? []
                    : new[] { new TextBlock(slotInfo.Amount == ItemSlot.Unlimited ? "**" : slotInfo.Amount.ToString()) { // MAIN.EXE 0x7a919
                        Alignment = TextAlignment.Right } }; // todo: i18n: Will need to be changed if we support a language that doesn't use Hindu-Arabic numerals.
            }, _ => _version);
        }

        _visual = AttachChild(new VisualInventorySlot(_id, amountSource, () => Slot))
            .OnButtonDown(() =>
            {
                var im = Resolve<IInventoryManager>();
                var inputBinder = Resolve<IInputBinder>();
                if (!im.ItemInHand.Item.IsNone
                    || inputBinder.IsCtrlPressed
                    || inputBinder.IsShiftPressed
                    || inputBinder.IsAltPressed)
                {
                    _visual!.SuppressNextDoubleClick = true;
                }
            })
            .OnClick(() =>
            {
                var inputBinder = Resolve<IInputBinder>();
                if (inputBinder.IsCtrlPressed)
                    Raise(new InventoryPickupEvent(null, _id.Id, _id.Slot));
                else if (inputBinder.IsShiftPressed)
                    Raise(new InventoryPickupEvent(5, _id.Id, _id.Slot));
                else if (inputBinder.IsAltPressed)
                    Raise(new InventoryPickupEvent(1, _id.Id, _id.Slot));
                else
                    Raise(new InventorySwapEvent(_id.Id, _id.Slot));
            })
            .OnDoubleClick(() => Raise(new InventoryPickupEvent(null, _id.Id, _id.Slot)))
            .OnRightClick(OnRightClick)
            .OnHover(Hover)
            .OnBlur(Blur);
    }

    public override string ToString() => $"InventorySlot:{_id}";
    IInventory Inventory => Resolve<IGameState>().GetInventory(_id.Id);
    IReadOnlyItemSlot Slot => Inventory?.GetSlot(_id.Slot);

    // When the inventory is closed while the mouse is still over an item then there is no blur event, and the golden
    // cursor and the name of the item would stay on the next screen.
    protected override void Unsubscribed()
    {
        Blur();
        base.Unsubscribed();
    }

    void Blur()
    {
        if (_hoveredSlot != this)
            return;

        _hoveredSlot = null;
        ClearHover();
    }

    void ClearHover()
    {
        var inventoryManager = Resolve<IInventoryManager>();
        var hand = inventoryManager.ItemInHand;
        Raise(new SetCursorEvent(hand.Item.IsNone ? Base.CoreGfx.Cursor : Base.CoreGfx.CursorSmall));
        Raise(new HoverTextEvent(null));
    }

    void Hover()
    {
        _hoveredSlot = this;
        ClearHover(); // Whatever the previous slot was showing

        var inventoryManager = Resolve<IInventoryManager>();
        var inventory = Resolve<IGameState>().GetInventory(_id.Id);
        var tf = Resolve<ITextFormatter>();

        var slotInfo = Slot;
        string itemName = null;
        if (slotInfo?.Item.Type == AssetType.Item)
        {
            var item = Assets.LoadItem(slotInfo.Item);
            itemName = Assets.LoadStringSafe(item.Name);
            if (ReadVar(V.Game.Ui.ItemDetails))
                itemName += GetDetails(item);

            // Price hover (B5): a merchant ware shows its buy price; a sellable backpack item
            // while a shop is open shows its sell price.
            bool merchantWare = _id.Id.Type == InventoryType.Merchant;
            bool sellable = !_activeMerchant.IsNone && _id.Id.Type == InventoryType.Player
                            && (item.Flags & ItemFlags.PlotItem) == 0;
            if (merchantWare || sellable)
            {
                int price = merchantWare
                    ? MerchantPricing.Price(item.Value, inventoryManager.ActiveMerchantPercent)
                    : MerchantPricing.SellPrice(item.Value, inventoryManager.ActiveMerchantPercent);
                var priceText = merchantWare && Resolve<IParty>().TotalGold < price
                    ? Base.SystemText.Item_X_NGold // The one in the warning colour
                    : Base.SystemText.Item_X_NGold2;
                Raise(new HoverTextEvent(tf.Format(priceText, itemName, price / 10, price % 10)));
                Raise(new SetCursorEvent(Base.CoreGfx.CursorSelected));
                _visual.Hoverable = true;
                return;
            }
        }

        var hand = inventoryManager.ItemInHand;
        string itemInHandName = null;
        if (hand.Item.Type == AssetType.Item)
        {
            var itemInHand = Assets.LoadItem(hand.Item);
            itemInHandName = Assets.LoadStringSafe(itemInHand.Name);
        }

        var action = inventoryManager.GetInventoryAction(_id);
        _visual.Hoverable = true;
        switch (action)
        {
            case InventoryAction.Nothing:
                _visual.Hoverable = false;
                break;
            case InventoryAction.Pickup: // <Item name>
            {
                if (itemName != null)
                {
                    Raise(new HoverTextEvent(new LiteralText(itemName)));
                    Raise(new SetCursorEvent(Base.CoreGfx.CursorSelected));
                }
                else if(_id.Slot is ItemSlotId.Gold or ItemSlotId.Rations)
                {
                    bool isGold = _id.Slot == ItemSlotId.Gold;
                    int amount = isGold ? inventory.Gold.Amount : inventory.Rations.Amount;
                    var text = isGold
                        ? tf.Format(Base.SystemText.Gold_NNGold, amount / 10, amount % 10)
                        : tf.Format(Base.SystemText.Gold_NRations, amount);
                    Raise(new HoverTextEvent(text));
                    Raise(new SetCursorEvent(Base.CoreGfx.CursorSelected));
                }
                break;
            }
            case InventoryAction.PutDown: // Put down %s
            {
                if (itemInHandName != null)
                {
                    var text = tf.Format(Base.SystemText.Item_PutDownX, itemInHandName);
                    Raise(new HoverTextEvent(text));
                }
                break;
            }
            case InventoryAction.Swap: // Swap %s with %s
            {
                if (itemInHandName != null && itemName != null)
                {
                    var text = tf.Format(Base.SystemText.Item_SwapXWithX, itemInHandName, itemName);
                    Raise(new HoverTextEvent(text));
                }
                break;
            }
            case InventoryAction.Coalesce: // Add
            {
                Raise(new HoverTextEvent(tf.Format(Base.SystemText.Item_Add)));
                break;
            }
            case InventoryAction.NoCoalesceFullStack: // {YELLOW}This space is occupied!
            {
                Raise(new HoverTextEvent(tf.Format(Base.SystemText.Item_ThisSpaceIsOccupied)));
                break;
            }
        }
    }

    // E.g. " (dmg 5, 1.2 kg, 4.0 gold)"
    static string GetDetails(ItemData item)
    {
        var parts = new List<string>();
        var culture = System.Globalization.CultureInfo.InvariantCulture;
        if (item.Damage > 0) parts.Add($"dmg {item.Damage}");
        if (item.Protection > 0) parts.Add($"prot {item.Protection}");
        if (item.LpMaxBonus > 0) parts.Add($"LP +{item.LpMaxBonus}");
        if (item.SpMaxBonus > 0) parts.Add($"SP +{item.SpMaxBonus}");
        if (item.Weight > 0) parts.Add((item.Weight / 1000f).ToString("0.0", culture) + " kg");
        if (item.Value > 0) parts.Add((item.Value / 10f).ToString("0.0", culture) + " gold");
        return parts.Count > 0 ? $" ({string.Join(", ", parts)})" : "";
    }

    void OnRightClick()
    {
        var inventory = Resolve<IGameState>().GetInventory(_id.Id);
        var slotInfo = inventory.GetSlot(_id.Slot);
        if (slotInfo?.Item.Type != AssetType.Item)
        {
            OnRightClickSpecial(slotInfo);
            return;
        }

        var tf = Resolve<ITextFormatter>();
        var window = Resolve<IGameWindow>();
        var cursorManager = Resolve<ICursorManager>();

        var item = Assets.LoadItem(slotInfo.Item);
        var itemPosition = window.UiToNorm(slotInfo.LastUiPosition);
        var heading = tf.Center().NoWrap().Fat().Format(item.Name);

        IText S(TextId textId, bool disabled = false)
            => tf
                .Center()
                .NoWrap()
                .Ink(disabled ? Base.Ink.Yellow : Base.Ink.White)
                .Format(textId);

        // Drop (Yellow inactive when critical)
        // Examine
        // Use (e.g. torch)
        // Drink
        // Activate (compass, clock, monster eye)
        // Activate spell (if has spell, yellow if combat spell & not in combat etc)
        // Read (e.g. metal-magic knowledge, maps)

        bool isPlotItem = (item.Flags & ItemFlags.PlotItem) != 0;
        var options = new List<ContextMenuOption>();

        if (_id.Id.Type == InventoryType.Merchant)
        {
            var inventoryManager = Resolve<IInventoryManager>();
            var buyer = Resolve<IGameState>().CurrentInventory;
            int price = MerchantPricing.Price(item.Value, inventoryManager.ActiveMerchantPercent);
            TextId? problem = null; // MAIN.EXE 0x682a0
            if (Resolve<IParty>().TotalGold < price)
                problem = Base.SystemText.Shop_ThisIsTooExpensive;
            else if (buyer != null && inventoryManager.GetSpaceFor(new InventoryId(buyer.Id), item.Id) < 1)
                problem = Base.SystemText.Shop_XHasNoSpaceLeft;

            options.Add(new ContextMenuOption(
                S(Base.SystemText.Shop_Buy, problem != null),
                problem != null
                    ? new DescriptionTextEvent(tf.Format(problem.Value))
                    : new InventorySellEvent(_id.Id, _id.Slot),
                ContextMenuGroup.Actions,
                problem != null));
        }
        else if (!_activeMerchant.IsNone && _id.Id.Type == InventoryType.Player)
        {
            // Backpack item while a merchant screen is open: offer "Sell" (B5). Plot items
            // are vital and can't be sold (shown yellow, fires the warning instead).
            var inventoryManager = Resolve<IInventoryManager>();
            TextId? problem = null; // MAIN.EXE 0x2b6d9
            if (isPlotItem)
                problem = Base.SystemText.InvMsg_ThisIsAVitalItem;
            else if (inventoryManager.GetSpaceFor((InventoryId)_activeMerchant, item.Id) < 1)
                problem = Base.SystemText.Shop_TheMerchantHasNoStorageRoomLeft;
            else if (MerchantPricing.SellPrice(item.Value, inventoryManager.ActiveMerchantPercent) <= 1)
                problem = Base.SystemText.Shop_ThisIsAUselessItem;

            options.Add(new ContextMenuOption(
                S(Base.SystemText.InvPopup_Sell, problem != null),
                problem != null
                    ? new DescriptionTextEvent(tf.Format(problem.Value))
                    : new InventorySellToMerchantEvent((InventoryId)_activeMerchant, _id.Id, _id.Slot),
                ContextMenuGroup.Actions,
                problem != null));
        }
        else
        {
            options.Add(
                new ContextMenuOption(
                    S(Base.SystemText.InvPopup_Drop, isPlotItem),
                    isPlotItem
                        ? new DescriptionTextEvent(
                            tf.Format(
                                Base.SystemText.InvMsg_ThisIsAVitalItem))
                        : new InventoryDiscardEvent(itemPosition.X, itemPosition.Y, _id.Id, _id.Slot),
                    ContextMenuGroup.Actions,
                    isPlotItem));
        }

        options.Add(new ContextMenuOption(
            S(Base.SystemText.InvPopup_Examine),
            new InventoryExamineEvent(item.Id),
            ContextMenuGroup.Actions));

        if (item.TypeId == ItemType.Document && _id.Id.Type == InventoryType.Player)
        {
            options.Add(new ContextMenuOption(
                S(Base.SystemText.InvPopup_Read),
                new ReadItemEvent(_id),
                ContextMenuGroup.Actions));
        }

        if (item.TypeId == ItemType.SpellScroll && _id.Id.Type == InventoryType.Player)
        {
            options.Add(new ContextMenuOption(
                S(Base.SystemText.InvPopup_LearnSpell),
                new ReadSpellScrollEvent(_id),
                ContextMenuGroup.Actions));
        }

        if (item.TypeId == ItemType.Drink && _id.Id.Type == InventoryType.Player)
        {
            options.Add(new ContextMenuOption(
                S(Base.SystemText.InvPopup_Drink),
                new DrinkItemEvent(_id),
                ContextMenuGroup.Actions));
        }

        // The generic "Use" verb (torches, tools, quest items): offered when the item has a
        // UseItem chain in the InventoryItems event set. Documents/scrolls/drinks keep their
        // specialised verbs; anything chain-driven gets Use like the original.
        if (_id.Id.Type == InventoryType.Player
            && item.TypeId is not (ItemType.Document or ItemType.SpellScroll or ItemType.Drink)
            && (TryResolve<IInventoryManager>()?.HasUseChain(item.Id) ?? false))
        {
            options.Add(new ContextMenuOption(
                S(Base.SystemText.InvPopup_Use),
                new UseItemEvent(_id),
                ContextMenuGroup.Actions));
        }

        if (item.TypeId == ItemType.HeadsUpDisplayItem && _id.Id.Type == InventoryType.Player)
        {
            bool isActive = ((TryResolve<IGameState>()?.ActiveItems ?? 0) & GetActiveItem(item.Id)) != 0; // MAIN.EXE 0x2b57d
            options.Add(new ContextMenuOption(
                S(Base.SystemText.InvPopup_Activate, isActive),
                isActive
                    ? new DescriptionTextEvent(tf.Format(Base.SystemText.InvMsg_ThisItemIsAlreadyActivated))
                    : new ActivateItemEvent(_id),
                ContextMenuGroup.Actions));
        }

        // Gate on the SLOT's remaining charges (per-instance state), not the asset template's.
        // Stackable spell-items track uses in Amount (Charges stays 0), so honour either.
        bool hasSpellUses = (item.Flags & ItemFlags.Stackable) != 0 ? slotInfo.Amount > 0 : slotInfo.Charges > 0;
        if (!item.Spell.IsNone && _id.Id.Type == InventoryType.Player)
        {
            var spell = Assets.LoadSpell(item.Spell);
            Base.SystemText? problem = // MAIN.EXE 0x2b6a5
                !hasSpellUses ? Base.SystemText.InvMsg_HasNoChargesLeft
                : spell != null && UAlbion.Game.Combat.SpellTargeting.IsOffensive(spell.Targets) ? Base.SystemText.InvMsg_WrongSpellArea
                : null;

            options.Add(new ContextMenuOption(
                S(Base.SystemText.InvPopup_ActivateSpell, problem != null),
                problem != null
                    ? new DescriptionTextEvent(tf.Format(problem.Value))
                    : new ActivateItemSpellEvent(_id),
                ContextMenuGroup.Actions));
        }

        var uiPosition = window.PixelToUi(cursorManager.Position);
        Raise(new ContextMenuEvent(uiPosition, heading, options));
    }

    static UAlbion.Formats.Assets.Save.ActiveItems GetActiveItem(ItemId id) =>
        id == Base.Item.Clock ? UAlbion.Formats.Assets.Save.ActiveItems.Clock
        : id == Base.Item.Compass ? UAlbion.Formats.Assets.Save.ActiveItems.Compass
        : id == Base.Item.MonsterEye ? UAlbion.Formats.Assets.Save.ActiveItems.MonsterEye
        : 0;

    void OnRightClickSpecial(IReadOnlyItemSlot slotInfo)
    {
        if (slotInfo.Item.IsNone)
            return;

        var tf = Resolve<ITextFormatter>();
        var window = Resolve<IGameWindow>();
        var cursorManager = Resolve<ICursorManager>();
        var headingText = slotInfo.Item == AssetId.Gold
            ? Base.SystemText.Gold_Gold 
            : Base.SystemText.Gold_Rations;

        var itemPosition = window.UiToNorm(slotInfo.LastUiPosition);
        var heading = tf.Center().NoWrap().Fat().Format(headingText);

        IText S(TextId textId) => tf.Center().NoWrap().Ink(Base.Ink.White).Format(textId);
        var options = new List<ContextMenuOption>
        {
            new(S( Base.SystemText.Gold_ThrowAway),
                new InventoryDiscardEvent(itemPosition.X, itemPosition.Y, _id.Id, _id.Slot),
                ContextMenuGroup.Actions)
        };

        var uiPosition = window.PixelToUi(cursorManager.Position);
        Raise(new ContextMenuEvent(uiPosition, heading, options));
    }
}

