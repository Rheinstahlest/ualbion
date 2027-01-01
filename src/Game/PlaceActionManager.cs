using System;
using System.Collections.Generic;
using System.Linq;
using UAlbion.Api.Eventing;
using UAlbion.Config;
using UAlbion.Formats;
using UAlbion.Formats.Assets;
using UAlbion.Formats.Assets.Inv;
using UAlbion.Formats.Assets.Sheets;
using UAlbion.Formats.Ids;
using UAlbion.Formats.MapEvents;
using UAlbion.Game.Events;
using UAlbion.Game.Gui.Controls;
using UAlbion.Game.State;
using UAlbion.Game.Text;

namespace UAlbion.Game;

/// <summary>
/// The services that people offer in conversations: trainers, healers, inns, shops, ... (MAIN.EXE 0x666e9, table at 0x13eaf0).
/// Every service follows the same pattern: the player chooses, is asked if he agrees with the price, pays, and gets a message.
///   Unk2 = own text instead of the standard question (255 = none)
///   Unk3 = own text instead of "That'll be x coins. Do you want to buy it?" (255 = none)
///   Unk4 = own text after a successful deal (255 = none)
///   Unk5 = skill or spell class
///   Unk6 = price in tenths of a gold piece, or percent of the value of the item
///   Unk8 = merchant
/// </summary>
public class PlaceActionManager : GameComponent
{
    // Price of the healing of each condition in percent of Unk6, in the order of PlayerCondition. 0 = can't be healed (MAIN.EXE 0x13eb24)
    static readonly int[] CurePrices = [0, 75, 150, 0, 0, 0, 40, 100, 0, 0, 120, 0];

    PlaceActionEvent _service;
    StringSetId _textSet;
    EventContext _context;
    AlbionTaskCore<int> _choice;
    int _chosen;

    public PlaceActionManager()
    {
        OnAsync<PlaceActionEvent>(OnPlaceAction);
        OnQueryAsync<PayForServiceEvent, bool>(e => Pay(e.Price));
        OnAsync<ShowServiceTextEvent>(e => Success(e.DefaultText));
        On<ChooseServiceOptionEvent>(e => _chosen = e.Number);
        On<ContextMenuClosedEvent>(_ =>
        {
            var choice = _choice;
            _choice = null;
            choice?.SetResult(_chosen);
        });
    }

    [Event("choose_service_option")]
    public record ChooseServiceOptionEvent([property: EventPart("number")] int Number) : EventRecord;

    async AlbionTask OnPlaceAction(PlaceActionEvent e)
    {
        _service = e;
        _context = Context as EventContext;
        _textSet = _context?.EventSet?.StringSetId ?? StringSetId.None;

        var leader = Resolve<IParty>().Leader;
        if (leader == null)
            return;

        SetSubject(leader);
        switch (e.Type)
        {
            case PlaceActionType.LearnCloseCombat: await Train(leader); break;
            case PlaceActionType.Heal: await Heal(); break;
            case PlaceActionType.Cure: await Cure(); break;
            case PlaceActionType.RemoveCurse: await RemoveCurse(); break;
            case PlaceActionType.AskOpinion: await Identify(leader); break;
            case PlaceActionType.RestoreItemEnergy: await Recharge(leader); break;
            case PlaceActionType.SleepInRoom: await Sleep(); break;
            case PlaceActionType.Merchant:
            case PlaceActionType.ScrollMerchant: await Trade(); break;
            case PlaceActionType.OrderFood: await BuyFood(); break;
            case PlaceActionType.LearnSpells: await LearnSpell(); break;
            case PlaceActionType.RepairItem: await Repair(leader); break;
        }

        _service = null;
    }

    // --- Common parts ---

    ITextFormatter Tf => Resolve<ITextFormatter>();
    void SetSubject(IPlayer member) => Raise(new SetContextEvent(ContextType.Subject, member.Id));
    AlbionTask Show(TextId id, params object[] arguments) => RaiseA(new ShowMessageWindowEvent(Tf.Format(id, arguments)));
    bool HasText(byte id) => id != 255 && !_textSet.IsNone;
    StringId Prompt(TextId defaultText) => HasText(_service.Unk2) ? new StringId(_textSet, _service.Unk2) : new StringId(defaultText);

    AlbionTask Success(TextId defaultText) => _service != null && HasText(_service.Unk4)
        ? RaiseA(new ShowMessageWindowEvent(Tf.Format(new StringId(_textSet, _service.Unk4))))
        : Show(defaultText);

    // MAIN.EXE 0x67b9c
    async AlbionTask<bool> Pay(int price)
    {
        if (price > 0)
        {
            var party = Resolve<IParty>();
            if (party.TotalGold < price)
            {
                await Show(Base.SystemText.Shop_ThePartyDoesNotHaveEnoughGold);
                return false;
            }

            Raise(new SetTextPriceEvent(price));
            var question = _service != null && HasText(_service.Unk3)
                ? Tf.Format(new StringId(_textSet, _service.Unk3))
                : Tf.Format(Base.SystemText.Shop_ThatllBeNNCoinsDoYouWantToBuyIt, price / 10, price % 10);

            if (!await RaiseQueryA(new YesNoPromptEvent(question)))
                return false;

            foreach (var member in party.StatusBarOrder)
            {
                int amount = Math.Min(price, member.Effective.Inventory.Gold.Amount);
                if (amount <= 0)
                    continue;

                Raise(new DataChangeEvent(Target(member), ChangeProperty.Gold, NumericOperation.SubtractAmount, (ushort)amount));
                price -= amount;
            }
        }

        if (_context != null) // Tells the following events that it worked (MAIN.EXE 0x3165c)
            _context.LastEventResult = true;

        return true;
    }

    // How many can the party afford?
    int Affordable(int wanted) => _service.Unk6 == 0 ? wanted : Math.Min(wanted, Resolve<IParty>().TotalGold / _service.Unk6);

    async AlbionTask<int> AskAmount(StringId prompt, int max)
    {
        if (max > 0)
            return await RaiseQueryA(new ItemQuantityPromptEvent(prompt, SpriteId.None, 0, max, false));

        await Show(Base.SystemText.Shop_ThePartyDoesNotHaveEnoughGold);
        return 0;
    }

    // null if nobody is suitable or if the player doesn't want to choose
    async AlbionTask<IPlayer> AskMember(StringId prompt, Func<IPlayer, bool> predicate, TextId nobody)
    {
        var members = Resolve<IParty>().StatusBarOrder.Where(predicate).ToArray();
        if (members.Length == 0)
        {
            await Show(nobody);
            return null;
        }

        var id = await RaiseQueryA(new PartyMemberPromptEvent(prompt, members.Select(x => x.Id).ToArray()));
        var member = members.FirstOrDefault(x => x.Id == id);
        if (member != null)
            SetSubject(member);

        return member;
    }

    // Lets the player choose one of the leader's items. The unsuitable ones are refused with a reason.
    async AlbionTask<(ItemSlotId Slot, ItemData Item)?> AskItem(IPlayer member, StringId prompt, Func<IReadOnlyItemSlot, ItemData, TextId?> getProblem)
    {
        var inventory = member.Effective.Inventory;
        var slots = Enumerable.Range(0, (int)ItemSlotId.FullSlotCount)
            .Select(x => (Id: (ItemSlotId)x, Slot: inventory.GetSlot((ItemSlotId)x)))
            .Where(x => x.Slot?.Item.Type == AssetType.Item)
            .Select(x => (x.Id, x.Slot, Item: Assets.LoadItem(x.Slot.Item)))
            .Where(x => x.Item != null)
            .ToArray();

        while (slots.Length > 0)
        {
            var id = await RaiseQueryA(new ItemPromptEvent(prompt, slots.Select(x => x.Item.Id).Distinct().ToArray()));
            if (id.IsNone)
                return null;

            var candidates = slots.Where(x => x.Item.Id == id).ToArray();
            foreach (var (slotId, slot, item) in candidates)
                if (getProblem(slot, item) == null)
                    return (slotId, item);

            await Show(getProblem(candidates[0].Slot, candidates[0].Item)!.Value);
        }

        return null;
    }

    AlbionTask<int> AskOption(IText heading, IEnumerable<(int Number, string Text)> options)
    {
        _chosen = -1;
        _choice = new AlbionTaskCore<int>("PlaceActionManager.AskOption");
        var window = Resolve<UAlbion.Core.IGameWindow>();
        var cursor = Resolve<Input.ICursorManager>();
        Raise(new ContextMenuEvent(
            window.PixelToUi(cursor.Position),
            heading,
            options.Select(x => new ContextMenuOption(new LiteralText(x.Text), new ChooseServiceOptionEvent(x.Number), ContextMenuGroup.Actions)).ToList()));

        return _choice.Task;
    }

    static TargetId Target(IPlayer member) => new(AssetType.PartyMember, member.Id.Id);

    // --- The services ---

    async AlbionTask Train(IPlayer member) // MAIN.EXE 0x667ea
    {
        var skill = _service.Unk5 switch
        {
            1 => Skill.Ranged,
            2 => Skill.CriticalChance,
            3 => Skill.LockPicking,
            _ => Skill.Melee
        };

        int points = member.Effective.Combat.TrainingPoints;
        if (points == 0)
        {
            await Show(Base.SystemText.Shop_ThereAreNoTrainingPointsLeft);
            return;
        }

        var skills = member.Effective.Skills;
        var value = skill switch
        {
            Skill.Ranged => skills.RangedCombat,
            Skill.CriticalChance => skills.CriticalChance,
            Skill.LockPicking => skills.LockPicking,
            _ => skills.CloseCombat
        };

        int missing = value.Max - value.Current;
        if (missing <= 0)
        {
            await Show(Base.SystemText.Shop_ThereIsNothingICanTeachYouNow);
            return;
        }

        int amount = await AskAmount(
            Prompt(Base.SystemText.Shop_ByHowManyPointsDoYouWantToImproveYourSkill),
            Affordable(Math.Min(missing, points)));

        if (amount < 1 || !await Pay(amount * _service.Unk6))
            return;

        Raise(new ChangeSkillEvent(Target(member), skill, NumericOperation.AddAmount, (ushort)amount));
        Raise(new DataChangeEvent(Target(member), ChangeProperty.TrainingPoints, NumericOperation.SubtractAmount, (ushort)amount));
        await Success(Base.SystemText.Shop_LeaderTakesIntensiveTraining);
    }

    async AlbionTask Heal() // MAIN.EXE 0x66a0e
    {
        var member = await AskMember(
            Prompt(Base.SystemText.Shop_WhoDoYouWantMeToHeal),
            x => x.Effective.Combat.LifePoints.Current < x.Effective.Combat.LifePoints.Max,
            Base.SystemText.Shop_NoOneInThisPartyNeedsHealing);

        if (member == null)
            return;

        var life = member.Effective.Combat.LifePoints;
        int amount = await AskAmount(new StringId((TextId)Base.SystemText.Shop_HowManyLifePointsDoYouWantMeToHeal), Affordable(life.Max - life.Current));
        if (amount < 1 || !await Pay(amount * _service.Unk6))
            return;

        Raise(new DataChangeEvent(Target(member), ChangeProperty.Health, NumericOperation.AddAmount, (ushort)amount));
        await Success(Base.SystemText.Shop_XsLifePointsHaveBeenRestored);
    }

    static IEnumerable<int> CurableConditions(IPlayer member) =>
        Enumerable.Range(0, CurePrices.Length)
            .Where(x => CurePrices[x] != 0 && ((int)member.Effective.Combat.Conditions >> x & 1) != 0);

    async AlbionTask Cure() // MAIN.EXE 0x66c36
    {
        var member = await AskMember(
            Prompt(Base.SystemText.Shop_WhoDoYouWantMeToHeal),
            x => CurableConditions(x).Any(),
            Base.SystemText.Shop_NoOneInThisPartyNeedsHealing);

        if (member == null)
            return;

        int condition = await AskOption(
            Tf.Format(Base.SystemText.Shop_HealWhichCondition),
            CurableConditions(member).Select(x => (x, Assets.LoadStringSafe((TextId)(Base.SystemText)((int)Base.SystemText.Condition_Unconscious + x)))));

        if (condition < 0 || !await Pay(CurePrices[condition] * _service.Unk6 / 100))
            return;

        Raise(new ChangeStatusEvent(Target(member), (PlayerCondition)condition, NumericOperation.SubtractAmount, 1));
        await Success(Base.SystemText.Shop_XIsHealed);
    }

    async AlbionTask RemoveCurse() // MAIN.EXE 0x66f04
    {
        var member = await AskMember(
            new StringId((TextId)Base.SystemText.Shop_WhoseCursedItemsDoYouWantMeToRemove),
            x => x.Effective.Inventory.EnumerateBodyParts().Any(y => !y.Item.IsNone && (y.Flags & ItemSlotFlags.Cursed) != 0),
            Base.SystemText.Shop_NoneOfYouCarriesAnyCursedItems);

        if (member == null || !await Pay(_service.Unk6))
            return;

        Raise(new DestroyCursedEquipmentEvent(member.Id));
        await Success(Base.SystemText.Shop_XsCursedItemsHaveBeenRemoved);
    }

    async AlbionTask Identify(IPlayer member) // MAIN.EXE 0x67018
    {
        var choice = await AskItem(member, Prompt(Base.SystemText.Shop_WhichItemDoYouWantMeToExamine),
            (slot, _) => (slot.Flags & ItemSlotFlags.ExtraInfo) != 0 ? Base.SystemText.Shop_ThisItemHasAlreadyBeenExamined : null);

        if (choice is not var (slotId, item) || !await Pay(item.Value * _service.Unk6 / 100))
            return;

        Raise(new IdentifyInventorySlotEvent(member.Id, slotId));
        await Success(Base.SystemText.Shop_TheItemHasBeenExaminedInformationIsNowAvailable);
    }

    async AlbionTask Recharge(IPlayer member) // MAIN.EXE 0x671ff
    {
        var choice = await AskItem(member, Prompt(Base.SystemText.Shop_WhichItemDoYouWantToBeRecharged), (slot, item) =>
            item.Spell.IsNone ? (TextId)(Base.SystemText)93
            : slot.Charges >= item.MaxCharges ? Base.SystemText.Shop_ThisItemIsAlreadyFullyCharged
            : slot.Enchantment >= item.MaxEnchantmentCount ? Base.SystemText.Shop_ThisItemCannotBeRechargedAnymore
            : null);

        if (choice is not var (slotId, item))
            return;

        int missing = item.MaxCharges - member.Effective.Inventory.GetSlot(slotId).Charges;
        int amount = await AskAmount(new StringId((TextId)Base.SystemText.Shop_RestoreHowManyCharges), Affordable(missing));
        if (amount < 1 || !await Pay(amount * _service.Unk6))
            return;

        Raise(new RechargeInventorySlotEvent(member.Id, slotId, (ushort)amount));
        await Success(Base.SystemText.Shop_ThisItemHasBeenChargedWithMagicalEnergy);
    }

    async AlbionTask Repair(IPlayer member) // MAIN.EXE 0x679b5
    {
        var choice = await AskItem(member, Prompt(Base.SystemText.Shop_RepairWhichItem),
            (slot, _) => (slot.Flags & ItemSlotFlags.Broken) == 0 ? Base.SystemText.Shop_ThisItemIsNotBroken : null);

        if (choice is not var (slotId, item) || !await Pay(item.Value * _service.Unk6 / 100))
            return;

        Raise(new RepairInventorySlotEvent(member.Id, slotId));
        await Success(Base.SystemText.Shop_TheItemHasBeenRepaired);
    }

    async AlbionTask Sleep() // MAIN.EXE 0x67483: every conscious member pays
    {
        int guests = Resolve<IParty>().StatusBarOrder.Count(x => (x.Effective.Combat.Conditions & PlayerConditions.UnconsciousMask) == 0);
        if (guests == 0 || !await Pay(guests * _service.Unk6))
            return;

        await Success(Base.SystemText.Shop_LeaderAndHisCompanionsAreLedToTheirRoomsWhereTheySpendAPeacefulNight);
        // The original takes the recovery from the event (0x68c72), but there it's 0 or 1 percent in all four inns
        int percentage = Math.Max(ReadVar(V.Game.Bugfixes.InnsHeal) ? 50 : 1, (int)_service.Unk8);
        await RaiseA(new RestEvent(0, percentage));
    }

    async AlbionTask Trade() // MAIN.EXE 0x6750c
    {
        var shop = RaiseA(new MerchantEvent(new MerchantId(AssetType.Merchant, _service.Unk8), PartyMemberId.None, _service.Unk6));
        if (HasText(_service.Unk2))
            Raise(new ShowMessageWindowEvent(Tf.Format(new StringId(_textSet, _service.Unk2))));

        await shop;
    }

    async AlbionTask BuyFood() // MAIN.EXE 0x67530
    {
        int amount = await AskAmount(Prompt(Base.SystemText.Shop_HowManyRationsDoYouWantToBuy), Affordable(short.MaxValue));
        if (amount < 1 || !await Pay(amount * _service.Unk6))
            return;

        var members = Resolve<IParty>().StatusBarOrder; // Shared evenly (0x38bbb)
        for (int i = 0; i < members.Count && amount > 0; i++)
        {
            int share = (amount + members.Count - i - 1) / (members.Count - i);
            Raise(new DataChangeEvent(Target(members[i]), ChangeProperty.Food, NumericOperation.AddAmount, (ushort)share));
            amount -= share;
        }

        await Success(Base.SystemText.Shop_TheRationsHaveBeenBought);
    }

    async AlbionTask LearnSpell() // MAIN.EXE 0x6768c
    {
        var school = (SpellClass)_service.Unk5;
        var member = Resolve<IParty>().StatusBarOrder.LastOrDefault(x =>
            (x.Effective.Combat.Conditions & PlayerConditions.UnconsciousMask) == 0
            && (x.Effective.Magic.SpellClasses & (SpellClasses)(1 << (int)school)) != 0);

        if (member == null)
        {
            await Show(Base.SystemText.Shop_NoOneInYourPartyCanLearnMyKindOfMagic);
            return;
        }

        SetSubject(member);
        var spells = Resolve<ISpellManager>();
        var known = member.Effective.Magic.KnownSpells;
        var options = new List<(int, string)>();
        for (byte i = 0; i < 30; i++)
        {
            var id = spells.GetSpellId(school, i);
            var spell = id.IsNone ? null : spells.GetSpellOrDefault(id);
            if (spell == null || spell.LevelRequirement == 0 || spell.LevelRequirement > member.Effective.Level || known.Contains(id))
                continue;

            int cost = spell.LevelRequirement * _service.Unk6;
            options.Add((i, $"{GetName(id, spell)} ({cost / 10}.{cost % 10})"));
        }

        if (options.Count == 0)
        {
            await Show(Base.SystemText.Shop_ThereIsNothingICanTeachYouNow);
            return;
        }

        int number = await AskOption(new LiteralText(member.Effective.GetName(ReadVar(V.User.Gameplay.Language))), options);
        if (number < 0)
            return;

        var chosenId = spells.GetSpellId(school, (byte)number);
        var chosen = spells.GetSpellOrDefault(chosenId);
        if (!await Pay(chosen.LevelRequirement * _service.Unk6))
            return;

        // Also sets the strength of the spell to 4 x magic talent, see SheetApplier
        Raise(new ChangeSpellsEvent(Target(member), school, (ushort)number, NumericOperation.SetToMaximum));
        await Success(Base.SystemText.InvMsg_XLearnedTheSpell);
    }

    string GetName(SpellId id, SpellData spell) => spell.Name.IsNone ? id.ToString() : Assets.LoadStringSafe(spell.Name);
}
