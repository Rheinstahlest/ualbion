using UAlbion.Game.Entities.Map2D;
using System;
using System.Linq;
using System.Numerics;
using UAlbion.Api;
using UAlbion.Api.Eventing;
using UAlbion.Config;
using UAlbion.Core;
using UAlbion.Formats.Assets;
using UAlbion.Formats.Assets.Inv;
using UAlbion.Formats.Assets.Maps;
using UAlbion.Formats.Assets.Sheets;
using UAlbion.Formats.Ids;
using UAlbion.Formats.MapEvents;
using UAlbion.Game.Events;
using UAlbion.Game.Events.Inventory;
using UAlbion.Game.Events.Transitions;
using UAlbion.Game.Input;
using UAlbion.Game.Text;

namespace UAlbion.Game.State.Player;

// TODO: Refactor / break this class up if possible
public class InventoryManager : GameServiceComponent<IInventoryManager>, IInventoryManager
{
    readonly Func<InventoryId, Inventory> _getInventory;
    readonly Func<ItemId, ItemData> _getItem;
    readonly ItemSlot _hand = new(new InventorySlotId(InventoryType.Temporary, 0, ItemSlotId.None));
    IEvent _returnItemInHandEvent;
    int _activeMerchantPercent = MerchantPricing.DefaultPercent; // per-shop buy/sell percent while a merchant is open
    public int ActiveMerchantPercent => _activeMerchantPercent;

    ItemSlot GetSlot(InventorySlotId id) => _getInventory(id.Id)?.GetSlot(id.Slot);
    public ReadOnlyItemSlot ItemInHand { get; }
    public InventoryManager(Func<InventoryId, Inventory> getInventory, Func<ItemId, ItemData> getItem)
    {
        _getInventory = getInventory ?? throw new ArgumentNullException(nameof(getInventory));
        _getItem = getItem ?? throw new ArgumentNullException(nameof(getItem));

        On<InventoryReturnItemInHandEvent>(_ => ReturnItemInHand());
        On<InventoryStowItemInHandEvent>(_ => StowItemInHand());
        On<InventoryDestroyItemInHandEvent>(_ =>
        {
            if (_hand.Amount > 0)
                _hand.Amount--;
            ReturnItemInHand();
        });
        OnAsync<InventorySwapEvent>(OnSlotEvent);
        OnAsync<InventoryPickupEvent>(OnSlotEvent);
        On<InventoryGiveItemEvent>(OnGiveItem);
        OnAsync<InventorySellEvent>(OnBuyFromMerchant);
        OnAsync<InventorySellToMerchantEvent>(OnSellToMerchant);
        // Capture the active shop's per-shop buy/sell percent (PlaceActionEvent.Unk6 → MerchantEvent)
        // so buy/sell and the price hover use it; reset to default when the screen closes.
        On<MerchantEvent>(e => _activeMerchantPercent = e.PricePercent <= 0 ? MerchantPricing.DefaultPercent : e.PricePercent);
        On<InventoryCloseEvent>(_ => _activeMerchantPercent = MerchantPricing.DefaultPercent);
        OnAsync<InventoryDiscardEvent>(OnDiscard);
        On<SetInventorySlotUiPositionEvent>(OnSetSlotUiPosition);
        On<ActivateItemEvent>(OnActivateItem);
        On<ActivateItemSpellEvent>(OnActivateItemSpell);
        OnAsync<DrinkItemEvent>(OnDrinkItem);
        OnAsync<ReadItemEvent>(OnReadItem);
        OnAsync<UseItemEvent>(OnUseItem);
        OnAsync<UseItemOnMapEvent>(OnUseItemOnMap);
        On<ReadSpellScrollEvent>(OnReadSpellScroll);
        On<ConsumeItemChargeEvent>(OnConsumeCharge);
        On<ConsumeItemSlotChargeEvent>(OnConsumeSlotCharge);
        On<ConsumeAmmoEvent>(OnConsumeAmmo);
        On<BreakInventorySlotEvent>(OnBreakSlot);
        On<RepairInventorySlotEvent>(OnRepairSlot);
        On<IdentifyInventorySlotEvent>(OnIdentifySlot);
        On<RechargeInventorySlotEvent>(OnRechargeSlot);
        On<DestroyCursedEquipmentEvent>(OnDestroyCursed);

        ItemInHand = new ReadOnlyItemSlot(_hand);
    }

    void ReturnItemInHand()
    {
        if (_returnItemInHandEvent == null || _hand.Item.IsNone)
            return;

        Receive(_returnItemInHandEvent, null);
    }

    void StowItemInHand()
    {
        if (_hand.Item.IsNone)
            return;

        var origin = _returnItemInHandEvent is InventorySlotEvent e ? GetSlot(new InventorySlotId(e.Id, e.SlotId)) : null;
        if (origin != null && (origin.Item.IsNone || origin.CanCoalesce(_hand, _getItem)))
        {
            ReturnItemInHand();
            return;
        }

        // Another item has taken the old place, e.g. a weapon that was exchanged
        var owner = Resolve<IGameState>().CurrentInventory;
        if (owner == null)
            return;

        OnGiveItem(new InventoryGiveItemEvent(new PartyMemberId(AssetType.PartyMember, owner.Id.Id)));
    }

    void OnSetSlotUiPosition(SetInventorySlotUiPositionEvent e)
    {
        var inventory = _getInventory(e.InventorySlotId.Id);
        inventory.SetSlotUiPosition(e.InventorySlotId.Slot, new Vector2(e.X, e.Y));
    }

    public InventoryAction GetInventoryAction(InventorySlotId id)
    {
        var slot = GetSlot(id);
        if (slot == null || slot.Id.Slot == ItemSlotId.None)
            return InventoryAction.Nothing;

        // Merchant stock is never free to grab — buying goes through the "Sell" context option
        // (InventorySellEvent → OnBuyFromMerchant), which charges gold. Block the drag-pickup.
        if (id.Id.Type == InventoryType.Merchant)
            return InventoryAction.Nothing;

        return (_hand.Item.Type, slot.Item.Type) switch
        {
            (AssetType.None, AssetType.None) => InventoryAction.Nothing,
            (AssetType.None, _) => InventoryAction.Pickup,
            (AssetType.Gold, AssetType.Gold) => InventoryAction.Coalesce,
            (AssetType.Rations, AssetType.Rations) => InventoryAction.Coalesce,
            (AssetType.Gold, AssetType.None) =>
                id.Slot == ItemSlotId.Gold
                    ? InventoryAction.PutDown
                    : InventoryAction.Nothing,
            (AssetType.Rations, AssetType.None) => 
                id.Slot == ItemSlotId.Rations
                    ? InventoryAction.PutDown
                    : InventoryAction.Nothing,
            (AssetType.Item, AssetType.None) => InventoryAction.PutDown,
            (AssetType.Item, AssetType.Item) when slot.CanCoalesce(_hand, _getItem) =>
                slot.Amount >= ItemSlot.MaxItemCount
                    ? InventoryAction.NoCoalesceFullStack
                    : InventoryAction.Coalesce,
            // Only a single item can be worn, so several can't be exchanged for the one that is there (MAIN.EXE 0x2a4fd)
            (AssetType.Item, AssetType.Item) when id.Slot.IsBodyPart() && _hand.Amount > 1 => InventoryAction.NoCoalesceFullStack,
            (AssetType.Item, AssetType.Item) => InventoryAction.Swap,
            _ => InventoryAction.Nothing
        };
    }

    void Update(InventoryId id) => Raise(new InventoryChangedEvent(id));

    void PickupItem(ItemSlot slot, ushort? quantity)
    {
        if (!CanItemBeTaken(slot))
        {
            ShowCannotTakeMessage(slot);
            return;
        }

        _hand.TransferFrom(slot, quantity, _getItem);
        _returnItemInHandEvent = new InventorySwapEvent(slot.Id.Id, slot.Id.Slot);
    }

    void ShowCannotTakeMessage(ItemSlot slot)
    {
        // CanItemBeTaken currently only blocks on cursed equipped items; if that ever expands,
        // pick a more specific message here. Surface the same hover text the original engine
        // shows when you try to pull a cursed item off a character.
        if (slot.Item.Type != AssetType.Item)
            return;
        ShowMessage(Base.SystemText.InvMsg_ThisItemIsCursed);
    }

    /// <summary>
    /// The reason why the item can't be equipped, or null (MAIN.EXE 0x49387)
    /// </summary>
    Base.SystemText? GetEquipProblem(ICharacterSheet sheet, ItemSlotId slotId, ItemSlot hand, ItemData item)
    {
        if ((hand.Flags & ItemSlotFlags.Broken) != 0)
            return Base.SystemText.InvMsg_ThisItemIsBroken;

        if (!item.Class.IsAllowed(sheet.PlayerClass))
            return Base.SystemText.InvMsg_ThisCharacterHasTheWrongClassForThisItem;

        var gender = sheet.Gender switch
        {
            Gender.Male => Genders.Male,
            Gender.Female => Genders.Female,
            _ => Genders.Neutral
        };

        if ((item.AllowedGender & gender) == 0)
            return Base.SystemText.InvMsg_ThisCharacterHasTheWrongGenderForThisItem;

        // Only the number of hands counts, it doesn't matter which one is free. The tail of an Iskai is a third one.
        int hands = item.Hands;
        foreach (var handId in new[] { ItemSlotId.RightHand, ItemSlotId.LeftHand, ItemSlotId.Tail })
            if (handId != slotId && sheet.Inventory.GetSlot(handId) is { Item.Type: AssetType.Item } slot)
                hands += _getItem(slot.Item)?.Hands ?? 0;

        return hands > (sheet.Race == PlayerRace.Iskai ? 3 : 2)
            ? Base.SystemText.InvMsg_NotEnoughHandsFree
            : null;
    }

    void ShowMessage(Base.SystemText text, params object[] arguments) =>
        Raise(new DescriptionTextEvent(Resolve<ITextFormatter>().Format(text, arguments)));

    bool DoesSlotAcceptItemInHand(InventoryId id, ItemSlotId slotId)
    {
        switch (_hand?.Item.Type ?? AssetType.None)
        {
            case AssetType.None: return true;
            case AssetType.Gold: return slotId == ItemSlotId.Gold;
            case AssetType.Rations: return slotId == ItemSlotId.Rations;
            case AssetType.Item when slotId < ItemSlotId.NormalSlotCount: return true;
            case AssetType.Item when id.Type != InventoryType.Player: return false;
            case AssetType.Item: return false; // GetBestSlot finds the right place

            default:
                throw new InvalidOperationException($"Unexpected item type in hand: {_hand?.GetType()}");
        }
    }

    ItemSlotId GetBestSlot(InventorySlotId id)
    {
        if (_hand.Item.Type == AssetType.Gold) return ItemSlotId.Gold;
        if (_hand.Item.Type == AssetType.Rations) return ItemSlotId.Rations;
        if (_hand.Item.Type != AssetType.Item) return id.Slot; // Shouldn't be possible

        if (id.Id.Type != InventoryType.Player || !id.Slot.IsBodyPart())
            return ItemSlotId.None;

        // It doesn't matter which part of the body was clicked (MAIN.EXE 0x48e7b)
        var inventory = _getInventory(id.Id);
        var item = _getItem(_hand.Item);
        bool IsFree(ItemSlotId slot) => inventory.GetSlot(slot).Item.IsNone;
        return item.SlotType switch
        {
            ItemSlotId.RightHandOrTail when
                !IsFree(ItemSlotId.RightHand)
                && IsFree(ItemSlotId.Tail)
                && Resolve<IGameState>().GetSheet(id.Id.ToSheetId()).Race == PlayerRace.Iskai => ItemSlotId.Tail,
            ItemSlotId.RightHandOrTail => ItemSlotId.RightHand,
            ItemSlotId.RightFinger when !IsFree(ItemSlotId.RightFinger) && IsFree(ItemSlotId.LeftFinger) => ItemSlotId.LeftFinger,
            ItemSlotId.LeftFinger when !IsFree(ItemSlotId.LeftFinger) && IsFree(ItemSlotId.RightFinger) => ItemSlotId.RightFinger,
            _ => item.SlotType
        };
    }

    static bool CanItemBeTaken(ItemSlot slot)
    {
        // Vital plot items can be moved between members but never discarded (the
        // discard path blocks ItemFlags.PlotItem); cursed equipped gear can't be taken.
        switch (slot.Item.Type)
        {
            case AssetType.Gold:
            case AssetType.Rations: return true;
            case AssetType.Item:
                bool curseActive = (slot.Flags & ItemSlotFlags.Cursed) != 0 &&
                                   slot.Id.Slot.IsBodyPart();
                return !curseActive;
            default: return true;
        }
    }

    // How many items of this kind still fit into the backpack or the merchant's stock (MAIN.EXE 0x49969, 0x68902)
    public int GetSpaceFor(InventoryId id, ItemId itemId)
    {
        var item = _getItem(itemId);
        var inventory = _getInventory(id);
        if (item == null || inventory == null)
            return 0;

        int space = 0;
        for (int i = 0; i < (int)ItemSlotId.NormalSlotCount; i++)
        {
            var slot = inventory.Slots[i];
            if (slot.Item.IsNone)
                space += item.IsStackable ? ItemSlot.MaxItemCount : 1;
            else if (item.IsStackable && slot.Item == itemId && slot.Amount < ItemSlot.MaxItemCount)
                space += ItemSlot.MaxItemCount - slot.Amount;
        }

        if (id.Type == InventoryType.Player && item.Weight > 0)
        {
            var sheet = TryResolve<IParty>()?.StatusBarOrder.FirstOrDefault(x => x.Id.Id == id.Id)?.Effective;
            if (sheet != null)
                space = Math.Min(space, Math.Max(0, (sheet.MaxWeight - sheet.TotalWeight) / item.Weight));
        }

        return space;
    }

    async AlbionTask<int> GetTradeQuantity(ItemId itemId, int available, int max, TextId prompt)
    {
        if (available <= 1)
            return 1;

        var item = _getItem(itemId);
        return await RaiseQueryA(new ItemQuantityPromptEvent(new StringId(prompt), item.Icon, item.IconSubId, max, false));
    }

    // "Buy" in a shop (MAIN.EXE 0x683bf). The item goes to the person whose inventory is shown.
    async AlbionTask OnBuyFromMerchant(InventorySellEvent e)
    {
        var slot = _getInventory(e.Id)?.GetSlot(e.SlotId);
        var party = TryResolve<IParty>();
        var buyer = Resolve<IGameState>().CurrentInventory;
        if (party == null || buyer == null || slot == null || slot.Item.Type != AssetType.Item || slot.Amount == 0)
            return;

        var itemId = slot.Item;
        var buyerId = new InventoryId(buyer.Id);
        int price = MerchantPricing.Price(_getItem(itemId).Value, _activeMerchantPercent);
        int max = Math.Min(Math.Min(slot.Amount, party.TotalGold / price), GetSpaceFor(buyerId, itemId));
        if (max < 1)
            return;

        int amount = await GetTradeQuantity(itemId, slot.Amount, max, Base.SystemText.Shop_BuyHowManyItems);
        if (amount < 1 || !await RaiseQueryA(new PayForServiceEvent(amount * price)))
            return;

        var donor = new ItemSlot(new InventorySlotId(InventoryType.Temporary, 0, ItemSlotId.None))
            .Set(itemId, (ushort)amount, slot.Flags, slot.Charges, slot.Enchantment);
        TryGiveItems(buyerId, donor, (ushort)amount);

        if (slot.Amount != ItemSlot.Unlimited)
        {
            slot.Amount -= (ushort)amount;
            if (slot.Amount == 0)
                slot.Clear();
        }

        Update(e.Id);
        Update(buyerId);
        Raise(new ShowServiceTextEvent(Base.SystemText.Shop_TheItemsHaveBeenBought));
    }

    // "Sell" in a shop (MAIN.EXE 0x2bf20)
    async AlbionTask OnSellToMerchant(InventorySellToMerchantEvent e)
    {
        if (e.Merchant.Type != InventoryType.Merchant)
            return;

        var slot = GetSlot(new InventorySlotId(e.Id, e.SlotId));
        if (slot == null || slot.Item.Type != AssetType.Item || slot.Amount == 0)
            return;

        var itemId = slot.Item;
        var item = _getItem(itemId);
        if (item == null || (item.Flags & ItemFlags.PlotItem) != 0) // vital items can't be sold
            return;

        int price = MerchantPricing.SellPrice(item.Value, _activeMerchantPercent);
        int max = Math.Min(slot.Amount, GetSpaceFor(e.Merchant, itemId));
        if (price <= 1 || max < 1)
            return;

        int amount = await GetTradeQuantity(itemId, slot.Amount, max, Base.SystemText.Shop_SellHowManyItems);
        if (amount < 1)
            return;

        int total = amount * price;
        var question = Resolve<ITextFormatter>().Format(Base.SystemText.Shop_IllGiveYouNNCoinsForThatDoYouWantToSellIt, total / 10, total % 10);
        if (!await RaiseQueryA(new YesNoPromptEvent(question)))
            return;

        var donor = new ItemSlot(new InventorySlotId(InventoryType.Temporary, 0, ItemSlotId.None))
            .Set(itemId, (ushort)amount, slot.Flags, slot.Charges, slot.Enchantment);
        TryGiveItems(e.Merchant, donor, (ushort)amount);
        slot.Amount -= (ushort)amount;
        if (slot.Amount == 0)
            slot.Clear();

        ShareGold(total);
        Update(e.Id);
        Update(e.Merchant);
        await RaiseA(new ShowMessageWindowEvent(Resolve<ITextFormatter>().Format(Base.SystemText.Shop_TheItemsHaveBeenSold)));
    }

    // Gold that the party earns is shared evenly (MAIN.EXE 0x388a0)
    void ShareGold(int amount)
    {
        var members = Resolve<IParty>().StatusBarOrder;
        for (int i = 0; i < members.Count && amount > 0; i++)
        {
            int share = (amount + members.Count - i - 1) / (members.Count - i);
            Raise(new DataChangeEvent(new TargetId(AssetType.PartyMember, members[i].Id.Id), ChangeProperty.Gold, NumericOperation.AddAmount, (ushort)share));
            amount -= share;
        }
    }

    void OnGiveItem(InventoryGiveItemEvent e)
    {
        var inventory = _getInventory((InventoryId)e.MemberId);
        switch (_hand.Item.Type)
        {
            case AssetType.Gold: inventory.Gold.TransferFrom(_hand, null, _getItem); break;
            case AssetType.Rations: inventory.Rations.TransferFrom(_hand, null, _getItem); break;
            case AssetType.Item:
            {
                var item = _getItem(_hand.Item);
                ItemSlot slot = null;
                if (item.IsStackable)
                    slot = inventory.BackpackSlots.FirstOrDefault(x => x.Item == _hand.Item);

                slot ??= inventory.BackpackSlots.FirstOrDefault(x => x.Item.IsNone);
                if (slot == null)
                {
                    var language = ReadVar(V.User.Gameplay.Language);
                    ShowMessage(Base.SystemText.PartyPortrait_XHasNoSpaceLeft,
                        Resolve<IGameState>().GetSheet(e.MemberId.ToSheet()).GetName(language));
                    return;
                }

                slot.TransferFrom(_hand, null, _getItem);
                break;
            }

            default: return; // Unknown or null
        }

        Update(inventory.Id);
        SetCursor();
    }

    AlbionTask<int> GetQuantity(bool discard, IInventory inventory, ItemSlotId slotId)
    {
        var slot = inventory.GetSlot(slotId);
        if (slot.Amount == 1)
            return AlbionTask.FromResult(1);

        var text = (slot.Item.Type, discard) switch
        {
            (AssetType.Gold, true) => Base.SystemText.Gold_ThrowHowMuchGoldAway,
            (AssetType.Gold, false) => Base.SystemText.Gold_TakeHowMuchGold,
            (AssetType.Rations, true) => Base.SystemText.Gold_ThrowHowManyRationsAway,
            (AssetType.Rations, false) => Base.SystemText.Gold_TakeHowManyRations,
            (AssetType.Item, true) => Base.SystemText.InvMsg_ThrowHowManyItemsAway,
            (AssetType.Item, false) => Base.SystemText.InvMsg_TakeHowManyItems,
            var x => throw new InvalidOperationException($"Unexpected item contents {x}")
        };

        var (sprite, subId, _) = GetSprite(slot.Item);
        var promptEvent = new ItemQuantityPromptEvent(new StringId(text), sprite, subId, slot.Amount, slotId == ItemSlotId.Gold);
        return RaiseQueryA(promptEvent);

        /* if (RaiseAsync(, continuation) == 0)
        {
            ApiUtil.Assert("ItemManager.GetQuantity tried to open a quantity dialog, but no-one was listening for the event.");
            return 0;
        } */
    }

    (SpriteId sprite, int subId, int frameCount) GetSprite(ItemId id)
    {
        switch (id.Type)
        {
            case AssetType.None: return (AssetId.None, 0, 1);
            case AssetType.Gold: return (Base.CoreGfx.UiGold, 0, 1);
            case AssetType.Rations: return (Base.CoreGfx.UiFood, 0, 1);
            case AssetType.Item:
                {
                    var item = _getItem(id);
                    return (item.Icon, item.IconSubId, item.IconAnim);
                }
            default:
                throw new ArgumentOutOfRangeException(
                    nameof(id),
                    id,
                    $"{id} was expected to be None, Gold, Rations or an Item");
        }
    }

    async AlbionTask OnSlotEvent(InventorySlotEvent e)
    {
        var slotId = new InventorySlotId(e.Id, e.SlotId);
        bool redirected = false;

        if (!DoesSlotAcceptItemInHand(e.Id, e.SlotId))
        {
            var best = GetBestSlot(slotId);
            redirected = best != e.SlotId;
            if (_hand.Item.Type == AssetType.Item && e.Id.Type == InventoryType.Player && e.SlotId.IsBodyPart())
            {
                var problem = best is ItemSlotId.None or < ItemSlotId.Neck
                    ? Base.SystemText.InvMsg_YouCannotEquipThisItem
                    : GetEquipProblem(Resolve<IGameState>().GetSheet(e.Id.ToSheetId()), best, _hand, _getItem(_hand.Item));

                var worn = problem == null ? GetSlot(new InventorySlotId(e.Id, best)) : null;
                if (worn != null && !CanItemBeTaken(worn))
                    problem = Base.SystemText.InvMsg_ThisItemIsCursed;

                if (problem != null)
                {
                    ShowMessage(problem.Value);
                    return;
                }
            }

            slotId = new InventorySlotId(slotId.Id, best);
        }

        if (slotId.Slot is ItemSlotId.None or ItemSlotId.CharacterBody)
            return;

        Inventory inventory = _getInventory(slotId.Id);
        ItemSlot slot = inventory?.GetSlot(slotId.Slot);
        if (slot == null)
            return;

        var action = GetInventoryAction(slotId);
        if (action is InventoryAction.Pickup or InventoryAction.Swap or InventoryAction.Coalesce && !await CanTake(slotId, slot))
            return;

        var cursorManager = Resolve<ICursorManager>();
        var window = Resolve<IGameWindow>();
        var cursorUiPosition = window.PixelToUi(cursorManager.Position);

        var itemInHand = _hand.Item;
        switch (GetInventoryAction(slotId))
        {
            case InventoryAction.Pickup:
                {
                    if (slot.Amount == 1)
                    {
                        PickupItem(slot, null);
                    }
                    else if (e is InventoryPickupEvent pickup)
                    {
                        PickupItem(slot, pickup.Amount);
                    }
                    else
                    {
                        var quantity = await GetQuantity(false, inventory, e.SlotId);
                        if (quantity > 0)
                            PickupItem(slot, (ushort)quantity);
                    }
                    break;
                }

            case InventoryAction.PutDown:
            {
                // Exactly one item goes on the body, whatever it is; the rest stays in the hand (MAIN.EXE 0x2a4fd).
                // Ammunition is refilled from the backpack.
                ushort? putQuantity = _hand.Item.Type == AssetType.Item && slotId.Slot.IsBodyPart()
                    ? (ushort)1
                    : null;

                if (!redirected)
                {
                    slot.TransferFrom(_hand, putQuantity, _getItem);
                }
                else
                {
                    var transitionEvent = new LinearItemTransitionEvent(
                        _hand.Item,
                        (int)cursorUiPosition.X,
                        (int)cursorUiPosition.Y,
                        (int)slot.LastUiPosition.X,
                        (int)slot.LastUiPosition.Y,
                        ReadVar(V.Game.Ui.Transitions.ItemMovementTransitionTimeSeconds));

                    ItemSlot temp = new(new InventorySlotId(InventoryType.Temporary, 0, 0));
                    temp.TransferFrom(_hand, putQuantity, _getItem);
                    SetCursor();
                    await RaiseA(transitionEvent);

                    slot.TransferFrom(temp, null, _getItem);
                }

                break;
            }

            case InventoryAction.Swap:
            {
                if (!redirected)
                {
                    SwapItems(slot);
                }
                else
                {
                    // Original game didn't handle this, but doesn't hurt.
                    var transitionEvent1 = new LinearItemTransitionEvent(
                        _hand.Item,
                        (int)cursorUiPosition.X,
                        (int)cursorUiPosition.Y,
                        (int)slot.LastUiPosition.X,
                        (int)slot.LastUiPosition.Y,
                        ReadVar(V.Game.Ui.Transitions.ItemMovementTransitionTimeSeconds));

                    var transitionEvent2 = new LinearItemTransitionEvent(
                        slot.Item,
                        (int)slot.LastUiPosition.X,
                        (int)slot.LastUiPosition.Y,
                        (int)cursorUiPosition.X,
                        (int)cursorUiPosition.Y,
                        ReadVar(V.Game.Ui.Transitions.ItemMovementTransitionTimeSeconds));

                    ItemSlot temp1 = new(new InventorySlotId(InventoryType.Temporary, 0, 0));
                    ItemSlot temp2 = new(new InventorySlotId(InventoryType.Temporary, 0, 0));
                    temp1.TransferFrom(_hand, null, _getItem);
                    temp2.TransferFrom(slot, null, _getItem);

                    var transition1 = RaiseA(transitionEvent1);
                    var transition2 = RaiseA(transitionEvent2);

                    await transition1;
                    await transition2;
                    slot.TransferFrom(temp1, null, _getItem);
                    _hand.TransferFrom(temp2, null, _getItem);
                    _returnItemInHandEvent = new InventorySwapEvent(slot.Id.Id, slot.Id.Slot);
                }

                break;
            }

            // Shouldn't be possible for this to be a redirect as redirects only happen between body parts and they don't allow stacks.
            case InventoryAction.Coalesce:
                {
                    if (e is InventoryPickupEvent pickup)
                        PickupItem(slot, pickup.Amount);
                    else
                        CoalesceItems(slot);
                    break;
                }
            case InventoryAction.NoCoalesceFullStack: break; // No-op
        }

        ApplyCurseOnEquip(slot);
        Update(slotId.Id);
        SetCursor();

        // Some things have a text for this, e.g. cursed weapons or the gun that Tom leaves in the locker
        if (action is InventoryAction.PutDown or InventoryAction.Swap && slot.Item == itemInHand && itemInHand.Type == AssetType.Item)
        {
            if (slotId.Id.Type == InventoryType.Player && slotId.Slot.IsBodyPart())
                await TriggerAction(ActionType.EquipItem, itemInHand, slotId.Id);
            else if (slotId.Id.Type == InventoryType.Chest)
                await TriggerAction(ActionType.PlacedItemInChest, itemInHand, default);
        }
    }

    AlbionTask<bool> TriggerAction(ActionType type, ItemId item, InventoryId id) =>
        RaiseQueryA(new TriggerActionEvent(type, (byte)(_getItem(item)?.TypeId ?? 0), item,
            id.Type == InventoryType.Player ? id.ToAssetId() : default));

    // Things like the seed or the amulet of the goddess stay where they are, somebody says why (MAIN.EXE 0x48fb2)
    AlbionTask<bool> CanTake(InventorySlotId slotId, ItemSlot slot) =>
        slotId.Id.Type != InventoryType.Player || slot == null || slot.Item.Type != AssetType.Item
            ? AlbionTask.FromResult(true)
            : TriggerAction(slotId.Slot.IsBodyPart() ? ActionType.UnequipItem : ActionType.DropItem, slot.Item, slotId.Id);

    // Equipping a cursed item traps it: the template's Cursed flag becomes the per-slot
    // Cursed flag the take-guard (CanItemBeTaken) already checks, so it can't be removed
    // until a Remove-curse service clears it. Previously only save-loaded curses stuck.
    void ApplyCurseOnEquip(ItemSlot slot)
    {
        if (slot == null
            || slot.Id.Id.Type != InventoryType.Player
            || !slot.Id.Slot.IsBodyPart()
            || slot.Item.Type != AssetType.Item)
            return;

        var item = _getItem(slot.Item);
        if (item != null && (item.Flags & ItemFlags.Cursed) != 0 && (slot.Flags & ItemSlotFlags.Cursed) == 0)
        {
            slot.Flags |= ItemSlotFlags.Cursed;
            Info($"[Inv] {slot.Item} is cursed and clings to {slot.Id.Id}!");
        }
    }

    async AlbionTask OnDiscard(InventoryDiscardEvent e)
    {
        var inventory = _getInventory(e.Id);

        var worn = inventory.GetSlot(e.SlotId);
        if (worn != null && !CanItemBeTaken(worn)) // A cursed item can't be got rid of that way either
        {
            ShowCannotTakeMessage(worn);
            return;
        }

        if (!await CanTake(new InventorySlotId(e.Id, e.SlotId), worn))
            return;

        // Vital plot items (ItemFlags.PlotItem — the Goddess' amulet, quest keys etc)
        // can never be thrown away: losing one would soft-lock the game.
        var discardSlot = inventory.GetSlot(e.SlotId);
        if (discardSlot?.Item.Type == AssetType.Item)
        {
            var itemData = _getItem(discardSlot.Item);
            if (itemData != null && (itemData.Flags & ItemFlags.PlotItem) != 0)
            {
                var tf = Resolve<ITextFormatter>();
                Raise(new DescriptionTextEvent(tf.Format(Base.SystemText.InvMsg_ThisIsAVitalItem)));
                return;
            }
        }

        var quantity = await GetQuantity(true, inventory, e.SlotId);

        if (quantity <= 0)
        {
            return;
        }

        var slot = inventory.GetSlot(e.SlotId);
        ushort itemsToDrop = Math.Min((ushort)quantity, slot.Amount);

        var prompt = slot.Item.Type switch
        {
            AssetType.Gold => Base.SystemText.Gold_ReallyThrowTheGoldAway,
            AssetType.Rations => Base.SystemText.Gold_ReallyThrowTheRationsAway,
            AssetType.Item when itemsToDrop == 1 => Base.SystemText.InvMsg_ReallyThrowThisItemAway,
            _ => Base.SystemText.InvMsg_ReallyThrowTheseItemsAway,
        };

        var response = await RaiseQueryA(new YesNoPromptEvent(prompt));

        if (!response)
            return;

        if (!slot.Item.IsNone)
        {
            var maxTransitions = ReadVar(V.Game.Ui.Transitions.MaxDiscardTransitions);
            var transitionsToShow = Math.Min(itemsToDrop, maxTransitions);

            for (int i = 0; i < transitionsToShow; i++)
                _ = RaiseA(new GravityItemTransitionEvent(slot.Item, e.NormX, e.NormY));
        }

        slot.Amount -= itemsToDrop;
        Update(e.Id);
        SetCursor();
    }

    void SetCursor()
    {
        var (sprite, subId, frameCount) = GetSprite(_hand.Item);
        Raise(new SetCursorEvent(_hand.Item.IsNone ? Base.CoreGfx.Cursor : Base.CoreGfx.CursorSmall));
        Raise(new SetHeldItemCursorEvent(sprite, subId, frameCount, _hand.Amount, _hand.Item == AssetId.Gold));
    }

    void CoalesceItems(ItemSlot slot)
    {
        ApiUtil.Assert(slot.CanCoalesce(_hand, _getItem));
        ApiUtil.Assert(slot.Amount < ItemSlot.MaxItemCount || slot.Item.Type is AssetType.Gold or AssetType.Rations);
        slot.TransferFrom(_hand, null, _getItem);
    }

    void SwapItems(ItemSlot slot)
    {
        // Check if the item can be taken
        if (!CanItemBeTaken(slot))
        {
            ShowCannotTakeMessage(slot);
            return;
        }

        _hand.Swap(slot);
        _returnItemInHandEvent = new InventorySwapEvent(slot.Id.Id, slot.Id.Slot);
    }

    // void RaiseStatusMessage(TextId textId) => Raise(new DescriptionTextEvent(Resolve<ITextFormatter>().Format(textId)));

    public int GetItemCount(InventoryId id, ItemId item) => _getInventory(id).EnumerateAll().Where(x => x.Item == item).Sum(x => (int?)x.Amount) ?? 0;
    public ushort TryGiveItems(InventoryId id, ItemSlot donor, ushort? amount)
    {
        ArgumentNullException.ThrowIfNull(donor);

        ushort totalTransferred = 0;
        ushort remaining = amount ?? ushort.MaxValue;

        // Carry-weight cap for party members: don't accept more than fits under
        // MaxWeight (Strength × grams-per-STR; the Effective sheet tracks totals).
        if (id.Type == InventoryType.Player && donor.Item.Type == AssetType.Item)
        {
            var member = TryResolve<IParty>()?.StatusBarOrder
                ?.FirstOrDefault(x => x.Id.Id == id.Id);
            var eff = member?.Effective;
            var itemData = _getItem(donor.Item);
            if (eff != null && itemData != null && itemData.Weight > 0)
            {
                long spare = (long)eff.MaxWeight - eff.TotalWeight;
                int fit = (int)Math.Max(0, spare / itemData.Weight);
                if (fit < remaining)
                    remaining = (ushort)fit;
                if (remaining == 0)
                    return 0;
            }
        }

        var inventory = _getInventory(id);

        if (donor.Item == AssetId.Gold)
            return inventory.Gold.TransferFrom(donor, remaining, _getItem);

        if (donor.Item == AssetId.Rations)
            return inventory.Rations.TransferFrom(donor, remaining, _getItem);

        for (int i = 0; i < (int)ItemSlotId.NormalSlotCount && amount != 0; i++)
        {
            if (!inventory.Slots[i].CanCoalesce(donor, _getItem))
                continue;

            ushort transferred = inventory.Slots[i].TransferFrom(donor, remaining, _getItem);
            remaining -= transferred;
            totalTransferred += transferred;
            if (remaining == 0 || donor.Item.IsNone)
                break;
        }

        return totalTransferred;
    }

    public ushort TryTakeItems(InventoryId id, ItemSlot acceptor, ItemId item, ushort? amount)
    {
        // A null acceptor means "remove / destroy" rather than transfer to a slot — the
        // items are absorbed into a throwaway scratch slot and discarded. Used by the
        // ChangeItem subtract map-event path (SheetApplier.ApplyItem), which has no
        // destination slot. Without this the subtract path would throw. The scratch is
        // cleared between transfers so it never caps at MaxItemCount on large removals.
        bool destroy = acceptor == null;
        acceptor ??= new ItemSlot(new InventorySlotId(InventoryType.Temporary, 0, ItemSlotId.None));

        ushort totalTransferred = 0;
        ushort remaining = amount ?? ushort.MaxValue;
        var inventory = _getInventory(id);

        if (item == AssetId.Gold)
            return acceptor.TransferFrom(inventory.Gold, remaining, _getItem);

        if (item == AssetId.Rations)
            return acceptor.TransferFrom(inventory.Rations, remaining, _getItem);

        for (int i = 0; i < (int)ItemSlotId.NormalSlotCount && remaining != 0; i++)
        {
            if (inventory.Slots[i].Item != item)
                continue;

            if (destroy) acceptor.Clear();
            ushort transferred = acceptor.TransferFrom(inventory.Slots[i], remaining, _getItem);
            totalTransferred += transferred;
            remaining -= transferred;
            if (remaining == 0)
                break;
        }

        return totalTransferred;
    }

    void OnActivateItem(ActivateItemEvent e)
    {
        var inv = _getInventory(e.SlotId.Id);
        var slot = inv.GetSlot(e.SlotId.Slot);
        if (slot.Item.Type != AssetType.Item)
            return;

        var item = _getItem(slot.Item);
        if (item.TypeId != ItemType.HeadsUpDisplayItem)
            return;

        var textId = TextId.None;
        if (item.Id == Base.Item.Clock)
            textId = Base.SystemText.SpecialItem_TheClockHasBeenActivated;
        if (item.Id == Base.Item.Compass)
            textId = Base.SystemText.SpecialItem_TheCompassHasBeenActivated;
        if (item.Id == Base.Item.MonsterEye)
            textId = Base.SystemText.SpecialItem_TheMonsterEyeHasBeenActivated;

        if (textId.IsNone)
            return;

        // INV-02: show the specific activation message (was Item_Add "Add"), and do NOT consume
        // the item — Compass/Clock/Monster-Eye are permanent toggleable HUD items.
        var tf = Resolve<ITextFormatter>();
        Raise(new SetSpecialItemActiveEvent(item.Id, true));
        Raise(new DescriptionTextEvent(tf.Format(textId)));
    }

    void OnActivateItemSpell(ActivateItemSpellEvent e)
    {
        var inv = _getInventory(e.SlotId.Id);
        var slot = inv.GetSlot(e.SlotId.Slot);
        if (slot.Item.Type != AssetType.Item || e.SlotId.Id.Type != InventoryType.Player)
            return;

        var item = _getItem(slot.Item);
        // Charges are PER-SLOT state (ItemSlot.Charges, save-serialized) — ItemData.Charges is
        // the asset template's initial value; mutating it would drain every item of the type.
        bool stackable = item != null && (item.Flags & ItemFlags.Stackable) != 0;
        if (item == null || item.Spell.IsNone || (stackable ? slot.Amount <= 0 : slot.Charges <= 0))
            return;

        // OFFENSIVE item spells (fireball wands etc.) have no valid target out of combat —
        // the original gates them to combat only. Refuse rather than self-cast, which would
        // damage the wielder (target defaults to the holder for non-party-target spells).
        var spell = Assets.LoadSpell(item.Spell);
        if (spell != null && UAlbion.Game.Combat.SpellTargeting.IsOffensive(spell.Targets))
        {
            ShowMessage(Base.SystemText.InvMsg_WrongSpellArea);
            return;
        }

        // Route through the field-cast machinery (PartyMagicMenu.CastInner) so the spell gets
        // the real out-of-combat hooks (ApplyHeal → sheets, active-spell entries, cast SFX) —
        // the old bare context meant a healing wand from the inventory couldn't heal anyone.
        // The holder is the inventory's owner; party-targeting spells pick a member first.
        var holder = new PartyMemberId(AssetType.PartyMember, e.SlotId.Id.Id);
        bool needsTarget = (spell?.Targets & (UAlbion.Formats.Assets.SpellTargets.Party | UAlbion.Formats.Assets.SpellTargets.DeadParty)) != 0;

        if (needsTarget)
            Raise(new Magic.PartyMagicMenu.ShowMagicTargetMenuEvent(holder, item.Spell, e.SlotId));
        else
            Raise(new Magic.CastPartyItemSpellEvent(holder, item.Spell, holder, e.SlotId));
    }

    // Wand/magic-item consumption applied to an exact slot (the field item-cast path):
    // stackables lose one from the stack; otherwise a charge, and a discharged
    // vanish-flagged item is destroyed — same rules as the combat ConsumeItemChargeEvent.
    void OnConsumeSlotCharge(ConsumeItemSlotChargeEvent e)
    {
        var inv = _getInventory(e.SlotId.Id);
        var slot = inv?.GetSlot(e.SlotId.Slot);
        if (slot == null || slot.Item.Type != AssetType.Item)
            return;

        var item = _getItem(slot.Item);
        if (item != null && (item.Flags & ItemFlags.Stackable) != 0)
        {
            slot.Amount--;
            if (slot.Amount == 0)
                slot.Clear();
        }
        else if (slot.Charges > 0)
        {
            slot.Charges--;
            if (slot.Charges == 0 && item != null && (item.Flags & ItemFlags.Unk4) != 0)
                slot.Clear(); // vanishes when discharged (thrown weapons, some wands)
        }
        Update(e.SlotId.Id);
    }

    async AlbionTask OnDrinkItem(DrinkItemEvent e)
    {
        var inv = _getInventory(e.SlotId.Id);
        var slot = inv.GetSlot(e.SlotId.Slot);
        if (slot.Item.Type != AssetType.Item)
            return;

        var item = _getItem(slot.Item);
        if (item.TypeId != ItemType.Drink)
            return;

        var result = await RaiseQueryA(new PartyMemberPromptEvent(Base.SystemText.InvMsg_WhoShouldDrinkThis));

        if (result == PartyMemberId.None)
            return;

        await RaiseA(new SetContextEvent(ContextType.Subject, result));
        await TriggerItemChain(slot.Item);

        slot.Amount--;
        Update(e.SlotId.Id);
    }

    void OnConsumeCharge(ConsumeItemChargeEvent e)
    {
        // Magic-item use, RE'd from MAIN.EXE fcn.00060013: items with the single-use
        // flag (ITEMLIST +0x1B bit 0x04 — UAlbion's Stackable: potions, scrolls etc)
        // lose one from the stack; otherwise a charge is decremented, and when charges
        // reach 0 an item with the vanish flag (bit 0x10) is destroyed.
        var invId = new InventoryId(InventoryType.Player, (ushort)e.MemberId.Id);
        var inv = _getInventory(invId);
        if (inv == null)
            return;

        foreach (var slot in inv.EnumerateAll())
        {
            if (slot.Item != e.ItemId)
                continue;

            var item = _getItem(slot.Item);
            if (item != null && (item.Flags & ItemFlags.Stackable) != 0)
            {
                slot.Amount--;
                if (slot.Amount == 0)
                    slot.Clear();
                Info($"[Inv] {e.MemberId} consumed one {e.ItemId} ({slot.Amount} left)");
                Raise(new InventoryChangedEvent(invId));
                return;
            }

            if (slot.Charges > 0)
            {
                slot.Charges--;
                if (slot.Charges == 0 && item != null && (item.Flags & ItemFlags.Unk4) != 0)
                {
                    // Vanishes when discharged (thrown weapons, some wands).
                    slot.Clear();
                    Info($"[Inv] {e.MemberId}'s {e.ItemId} was used up");
                }
                else
                {
                    Info($"[Inv] {e.MemberId} used a charge of {e.ItemId} ({slot.Charges} left)");
                }
                Raise(new InventoryChangedEvent(invId));
                return;
            }
        }
    }

    void OnConsumeAmmo(ConsumeAmmoEvent e)
    {
        // One round per ranged strike (fcn.0004f3e2/fcn.0004f4da): the backpack stack
        // depletes first (in the original it refills the equipped ammo slot), then the
        // equipped stack itself.
        var invId = new InventoryId(InventoryType.Player, (ushort)e.MemberId.Id);
        var inv = _getInventory(invId);
        if (inv == null)
            return;

        ItemSlot equipped = null;
        // Backpack slots first
        for (int i = 0; i < (int)ItemSlotId.NormalSlotCount; i++)
        {
            var slot = inv.Slots[i];
            if (IsMatchingAmmo(slot, e.AmmoType))
            {
                DecrementAmmo(slot, invId, e.MemberId);
                return;
            }
        }

        foreach (var slot in inv.EnumerateBodyParts())
            if (equipped == null && IsMatchingAmmo(slot, e.AmmoType))
                equipped = slot;

        if (equipped != null)
            DecrementAmmo(equipped, invId, e.MemberId);
    }

    bool IsMatchingAmmo(ItemSlot slot, AmmunitionType ammoType)
    {
        if (slot == null || slot.Item.Type != AssetType.Item || slot.Amount == 0)
            return false;
        if ((slot.Flags & ItemSlotFlags.Broken) != 0)
            return false;
        var item = _getItem(slot.Item);
        return item != null && item.TypeId == ItemType.Ammo && item.AmmoType == ammoType;
    }

    void DecrementAmmo(ItemSlot slot, InventoryId invId, PartyMemberId member)
    {
        slot.Amount--;
        if (slot.Amount == 0)
            slot.Clear();
        Info($"[Inv] {member} spends one round of ammo ({slot.Amount} left in slot)");
        Raise(new InventoryChangedEvent(invId));
    }

    void OnBreakSlot(BreakInventorySlotEvent e)
    {
        // Combat equipment wear (MAIN.EXE fcn.0004f920): flag the slot broken (the item
        // id never changes — RE batch 4 confirmed there is NO morph) and show the
        // "X is broken!" message. The original moves the broken item to the post-combat
        // loot list and empties the slot; we keep it equipped with the Broken flag — a
        // deliberate equivalent-outcome deviation. RepairItem clears the flag.
        var invId = new InventoryId(InventoryType.Player, (ushort)e.MemberId.Id);
        var inv = _getInventory(invId);
        var slot = inv?.GetSlot(e.SlotId);
        if (slot == null || slot.Item.Type != AssetType.Item || (slot.Flags & ItemSlotFlags.Broken) != 0)
            return;

        slot.Flags |= ItemSlotFlags.Broken;
        var item = _getItem(slot.Item);
        var tf = Resolve<ITextFormatter>();
        Raise(new DescriptionTextEvent(tf.Format(Base.SystemText.CombatMsg_XIsBroken, item)));
        Raise(new InventoryChangedEvent(invId));
    }

    void OnRepairSlot(RepairInventorySlotEvent e)
    {
        // RepairItem NPC service (RE batch 4): clears the Broken flag, item unchanged.
        var invId = new InventoryId(InventoryType.Player, (ushort)e.MemberId.Id);
        var slot = _getInventory(invId)?.GetSlot(e.SlotId);
        if (slot == null || slot.Item.Type != AssetType.Item || (slot.Flags & ItemSlotFlags.Broken) == 0)
            return;
        slot.Flags &= ~ItemSlotFlags.Broken;
        Info($"[Inv] Repaired {slot.Item} in {e.MemberId}'s {e.SlotId} slot");
        Raise(new InventoryChangedEvent(invId));
    }

    void OnIdentifySlot(IdentifyInventorySlotEvent e)
    {
        // AskOpinion NPC service (RE batch 4): sets the ExtraInfo (identified) flag.
        var invId = new InventoryId(InventoryType.Player, (ushort)e.MemberId.Id);
        var slot = _getInventory(invId)?.GetSlot(e.SlotId);
        if (slot == null || slot.Item.Type != AssetType.Item || (slot.Flags & ItemSlotFlags.ExtraInfo) != 0)
            return;
        slot.Flags |= ItemSlotFlags.ExtraInfo;
        Info($"[Inv] Identified {slot.Item} in {e.MemberId}'s {e.SlotId} slot");
        Raise(new InventoryChangedEvent(invId));
    }

    void OnRechargeSlot(RechargeInventorySlotEvent e)
    {
        // RestoreItemEnergy NPC service (RE batch 4): adds charges (capped at the item's
        // MaxCharges) and bumps the enchant counter once per service, capped by
        // MaxEnchantmentCount.
        var invId = new InventoryId(InventoryType.Player, (ushort)e.MemberId.Id);
        var slot = _getInventory(invId)?.GetSlot(e.SlotId);
        if (slot == null || slot.Item.Type != AssetType.Item || e.Charges == 0)
            return;
        var item = _getItem(slot.Item);
        if (item == null || item.MaxCharges == 0)
            return;

        slot.Charges = (byte)Math.Min(item.MaxCharges, slot.Charges + e.Charges);
        if (slot.Enchantment < item.MaxEnchantmentCount)
            slot.Enchantment++;
        Info($"[Inv] Recharged {slot.Item} to {slot.Charges}/{item.MaxCharges} charges (enchant {slot.Enchantment}/{item.MaxEnchantmentCount})");
        Raise(new InventoryChangedEvent(invId));
    }

    void OnDestroyCursed(DestroyCursedEquipmentEvent e)
    {
        // RemoveCurse NPC service (RE batch 4): cursed EQUIPPED items are DESTROYED,
        // not uncursed — the service frees the body slots.
        var invId = new InventoryId(InventoryType.Player, (ushort)e.MemberId.Id);
        var inv = _getInventory(invId);
        if (inv == null)
            return;

        bool any = false;
        foreach (var slot in inv.EnumerateBodyParts())
        {
            if (slot == null || slot.Item.Type != AssetType.Item || (slot.Flags & ItemSlotFlags.Cursed) == 0)
                continue;
            Info($"[Inv] Curse removal destroyed {slot.Item} ({e.MemberId}'s {slot.Id.Slot} slot)");
            slot.Clear();
            any = true;
        }

        if (any)
            Raise(new InventoryChangedEvent(invId));
    }

    AlbionTask OnReadItem(ReadItemEvent e)
    {
        var inv = _getInventory(e.SlotId.Id);
        var slot = inv.GetSlot(e.SlotId.Slot);
        if (slot.Item.Type != AssetType.Item)
            return AlbionTask.CompletedTask;

        var item = _getItem(slot.Item);
        if (item.TypeId != ItemType.Document)
            return AlbionTask.CompletedTask;

        return TriggerItemChain(item.Id);
    }

    // The generic "Use" verb: run the item's UseItem chain (torches, tools, quest items).
    // The menu only offers Use when a chain exists, so this is never a silent dead click.
    /// <summary>
    /// Like in the original the leader is asked "Use which item?" and can choose one of the worn items or one from the
    /// backpack (MAIN.EXE 0x22483 and 0x7ec65).
    /// </summary>
    async AlbionTask OnUseItemOnMap(UseItemOnMapEvent e)
    {
        var item = (AssetId)_hand.Item;
        if (item.Type != AssetType.Item)
        {
            var inventory = Resolve<IParty>().Leader?.Effective?.Inventory;
            if (inventory == null)
                return;

            var worn = inventory.EnumerateBodyParts().ToList();
            var items = worn
                .Concat(inventory.EnumerateAll().Except(worn))
                .Where(x => x.Item.Type == AssetType.Item && x.Amount > 0)
                .Select(x => (ItemId)x.Item)
                .Distinct()
                .ToList();

            item = await RaiseQueryA(new ItemPromptEvent(new StringId((TextId)Base.SystemText.MapPopup_UseWhichItem), items));
        }

        if (item.Type == AssetType.Item)
            Raise(new TriggerMapTileEvent(TriggerType.UseItem, e.X, e.Y) { UsedItem = item });
    }

    AlbionTask OnUseItem(UseItemEvent e)
    {
        var inv = _getInventory(e.SlotId.Id);
        var slot = inv.GetSlot(e.SlotId.Slot);
        if (slot.Item.Type != AssetType.Item)
            return AlbionTask.CompletedTask;

        var item = _getItem(slot.Item);
        return item == null ? AlbionTask.CompletedTask : TriggerItemChain(item.Id);
    }

    /// <summary>True when the InventoryItems event set has a UseItem chain for the item —
    /// gates the context menu's "Use" verb.</summary>
    public bool HasUseChain(ItemId itemId)
    {
        var eventSet = Assets.LoadEventSet(Base.EventSet.InventoryItems);
        if (eventSet == null)
            return false;
        foreach (var eventIndex in eventSet.Chains)
        {
            if (eventIndex >= eventSet.Events.Count) // 0xFFFF = unused chain slot
                continue;
            if (eventSet.Events[eventIndex].Event is ActionEvent action
                && action.ActionType == ActionType.UseItem
                && action.Argument == (AssetId)itemId)
                return true;
        }
        return false;
    }

    void OnReadSpellScroll(ReadSpellScrollEvent e)
    {
        var inv = _getInventory(e.SlotId.Id);
        var slot = inv.GetSlot(e.SlotId.Slot);
        if (slot.Item.Type != AssetType.Item)
            return;

        var item = _getItem(slot.Item);
        if (item.TypeId != ItemType.SpellScroll)
            return;

        var spell = Assets.LoadSpell(item.Spell);
        if (spell == null)
            return;

        var tf = Resolve<ITextFormatter>();
        var party = Resolve<IParty>();

        var target = party.StatusBarOrder
            .FirstOrDefault(x => (x.Effective.Magic.SpellClasses & spell.Class.ToFlag()) != 0);

        if (target == null)
        {
            ShowMessage(Base.SystemText.InvMsg_NoOneKnowsThisSpellClass);
            return;
        }

        if (target.Effective.Magic.KnownSpells.Contains(spell.Id))
        {
            ShowMessage(Base.SystemText.InvMsg_ThisSpellIsAlreadyKnown);
            return;
        }

        if (target.Effective.Level < spell.LevelRequirement)
        {
            ShowMessage(Base.SystemText.InvMsg_ThisSpellsLevelIsTooHigh);
            return;
        }

        // INV-02: teach the spell to the validated learner (target), not the scroll's holder.
        Raise(new LearnSpellEvent(target.Id.ToSheet(), item.Spell));
        Raise(new SetContextEvent(ContextType.Subject, target.Id)); // {SUBJ}
        ShowMessage(Base.SystemText.InvMsg_XLearnedTheSpell);
        
        slot.Amount--;
        Update(e.SlotId.Id);
    }

    async AlbionTask TriggerItemChain(ItemId itemId)
    {
        var eventSet = Assets.LoadEventSet(Base.EventSet.InventoryItems);
        foreach (var eventIndex in eventSet.Chains)
        {
            if (eventIndex >= eventSet.Events.Count) // 0xFFFF = unused chain slot
                continue;

            if (eventSet.Events[eventIndex].Event is not ActionEvent action)
                continue;

            if (action.ActionType != ActionType.UseItem || action.Argument != (AssetId)itemId)
                continue;

            // The source must carry the ITEM id (not the event-set id): change_used_item and
            // query used_item read Source.AssetId as "the tool being applied" — with the set
            // id there, the torch's Torch→TorchBurning transformation silently no-opped.
            var triggerEvent = new TriggerChainEvent(
                eventSet,
                eventIndex,
                new EventSource((AssetId)itemId, TriggerType.Action));

            await RaiseA(triggerEvent);
            return;
        }
    }
}
