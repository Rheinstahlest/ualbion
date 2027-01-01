using System.Linq;
using UAlbion.Api.Eventing;
using UAlbion.Config;
using UAlbion.Core.Events;
using UAlbion.Formats.Assets.Inv;
using UAlbion.Formats.Ids;
using UAlbion.Formats.MapEvents;
using UAlbion.Game.Events;
using UAlbion.Game.Events.Inventory;
using UAlbion.Game.Scenes;
using UAlbion.Game.State;
using UAlbion.Game.State.Player;
using UAlbion.Game.Text;

namespace UAlbion.Game.Gui.Inventory;

public class InventoryScreenManager : GameComponent
{
    AlbionTaskCore<bool> _source;
    EventContext _context; // of the event that has opened the chest or the door
    bool _lockIsTrapped; // the current chest/door has a false-branch (trap) chain — RE docs/re/RE_CHEST_TRAP.md
    bool _unlocked; // the current chest has been unlocked while its window was open
    IEvent _modeEvent = new InventoryOpenEvent(PartyMemberId.None); // Should never be null.
    InventoryPage _page;
    PartyMemberId _activeCharacter;
    InventoryScreen _screen;

    public InventoryScreenManager()
    {
        OnQueryAsync<ChestEvent, bool>(OpenChest);
        OnQueryAsync<DoorEvent, bool>(OpenDoor);
        OnAsync<MerchantEvent>(TalkToMerchant);
        On<InventoryOpenEvent>(e => SetDisplayedPartyMember(e.PartyMemberId));
        On<InventorySetPageEvent>(e => _page = e.Page);
        On<InventoryOpenPositionEvent>(e =>
        {
            var party = Resolve<IParty>();
            if (party?.StatusBarOrder.Count > e.Position)
                SetDisplayedPartyMember(party.StatusBarOrder[e.Position].Id);
        });
        OnAsync<ShowBattleLootEvent>(ShowLoot);
        OnAsync<InventoryCloseEvent>(_ => Close());
        On<InventoryChangedEvent>(_ => // The booty screen closes by itself when nothing is left (MAIN.EXE 0x64dae)
        {
            if (_modeEvent is ShowBattleLootEvent
                && Loot.IsEmpty
                && Resolve<IInventoryManager>().ItemInHand.Item.IsNone)
            {
                InventoryClosed(false, false);
            }
            else if (_modeEvent is ChestEvent { IsFoundOnce: true } chest
                && Resolve<IGameState>().GetInventory(new InventoryId(chest.ChestId)).IsEmpty
                && Resolve<IInventoryManager>().ItemInHand.Item.IsNone)
            {
                FoundEverything();
            }
        });
        On<LockOpenedEvent>(_ => LockOpened());
        On<LockPickFailedEvent>(_ => OnLockPickFailed());
        On<TakeAllEvent>(_ =>
        {
            if (_modeEvent is ChestEvent chest)
                Raise(new InventoryTakeAllEvent(chest.ChestId));
            else if (_modeEvent is ShowBattleLootEvent)
                Raise(new TakeCombatLootEvent());
        });
    }

    // In the original this counts as a success and switches off the chain, so that the place can't be searched again (MAIN.EXE 0x3a4b3, 0x316d6)
    void FoundEverything()
    {
        if (_context is { EventSet: { } set } context && set.Id.Type == AssetType.Map)
        {
            var chain = set.GetChainForEvent(context.EntryPoint);
            if (chain < byte.MaxValue)
                Raise(new EventChainOffEvent(SwitchOperation.Set, (byte)chain, set.Id));
        }

        InventoryClosed(false, true);
    }

    IInventory Loot => Resolve<IGameState>().GetInventory(new InventoryId(InventoryType.CombatLoot, 0));

    AlbionTask ShowLoot(ShowBattleLootEvent e)
    {
        _source?.SetResult(false);
        _source = new AlbionTaskCore<bool>("InventoryScreenManager.ShowLoot");
        Raise(new SetCombatLootEvent(e.Items, e.Gold, e.Rations));
        SetMode(e);
        return _source.Task.AsUntyped;
    }

    async AlbionTask Close()
    {
        // A question about the amount or the price has to be answered first, it would turn up again in the next inventory
        if (Resolve<IDialogManager>().IsDialogOpen)
            return;

        // Whatever is still in the hand goes back first, otherwise it would be lost when the game is saved
        if (!Resolve<IInventoryManager>().ItemInHand.Item.IsNone)
        {
            Raise(new InventoryStowItemInHandEvent());
            return;
        }

        if (_modeEvent is ShowBattleLootEvent && !Loot.IsEmpty) // MAIN.EXE 0x64e13
        {
            foreach (var slot in Loot.EnumerateAll())
            {
                if (slot.Item.Type != AssetType.Item || (Assets.LoadItem(slot.Item).Flags & ItemFlags.PlotItem) == 0)
                    continue;

                await RaiseA(new ShowMessageWindowEvent(Resolve<ITextFormatter>().Format(Base.SystemText.Combat_YouveLeftAVitalItem)));
                return;
            }

            if (_isAskingAboutLoot)
                return;

            _isAskingAboutLoot = true;
            bool leave = await RaiseQueryA(new YesNoPromptEvent(Base.SystemText.Combat_DoYouWantToLeaveTheRestOfTheItems));
            _isAskingAboutLoot = false;
            if (!leave || _modeEvent is not ShowBattleLootEvent)
                return;
        }

        if (_modeEvent is ChestEvent { IsFoundOnce: true } chest && Resolve<IGameState>().GetInventory(new InventoryId(chest.ChestId)).IsEmpty)
        {
            FoundEverything(); // Already emptied in an old saved game, before this worked
            return;
        }

        InventoryClosed(false, _unlocked);
    }

    bool _isAskingAboutLoot;

    AlbionTask TalkToMerchant(MerchantEvent e)
    {
        _source?.SetResult(false);
        _source = new AlbionTaskCore<bool>("InventoryScreenManager.TalkToMerchant");
        SetMode(e);
        return _source.Task.AsUntyped;
    }

    AlbionTask<bool> OpenDoor(DoorEvent e)
    {
        // A door that was unlocked once stays unlocked
        if (!e.DoorId.IsNone && Resolve<IGameState>().IsDoorOpen(e.DoorId))
        {
            if (Context is EventContext context)
                context.LastEventResult = true;
            return AlbionTask.FromResult(true);
        }

        _source?.SetResult(false);
        _source = new AlbionTaskCore<bool>("InventoryScreenManager.OpenDoor");
        _context = Context as EventContext;
        _lockIsTrapped = CurrentLockIsTrapped();
        Raise(new PushSceneEvent(SceneId.Inventory));
        SetMode(e);
        return _source.Task;
    }

    AlbionTask<bool> OpenChest(ChestEvent e)
    {
        _source?.SetResult(false);
        _source = new AlbionTaskCore<bool>("InventoryScreenManager.OpenChest");
        _context = Context as EventContext;
        _lockIsTrapped = CurrentLockIsTrapped();
        Raise(new PushSceneEvent(SceneId.Inventory));
        SetMode(e);
        return _source.Task;
    }

    // A chest/door is "trapped" iff its event node has a false branch — the per-chest trap chain
    // (RE'd docs/re/RE_CHEST_TRAP.md: there is no trap byte; the NextIfFalse link IS the arm signal). The
    // chain interpreter parks this node on the context while the open query is awaited, so it's
    // readable here. Returning false from the query (triggeredTrap) routes the chain down that
    // false branch, exactly as the original fires the trap.
    static bool CurrentLockIsTrapped() =>
        (Context as EventContext)?.Node is IBranchNode branch && branch.NextIfFalse != null;

    // A failed SKILL pick (LockPickFailedEvent): trapped locks roll the leader's Dexterity to evade
    // (PercentRoll(Dex,100), fcn at door.c 0x5ab33); a failed evade springs the trap = close with
    // triggeredTrap so the event chain takes the false (trap) branch. Untrapped locks no-op here →
    // unlimited free retries. The key/Lockpick-item path never reaches this (it bypasses the trap).
    void OnLockPickFailed()
    {
        if (!_lockIsTrapped)
            return;

        var leader = Resolve<IParty>().Leader;
        int dex = leader?.Effective?.Attributes?.Dexterity?.Current ?? 0;
        int roll = Resolve<UAlbion.Game.IRandom>().Generate(100);
        if (UAlbion.Game.Combat.DamageCalculator.PercentRoll(dex, roll))
            return; // evaded — free retry

        InventoryClosed(triggeredTrap: true, unlocked: false); // springs the trap (false branch)
    }

    void SetMode(IEvent e)
    {
        _modeEvent = e;
        _unlocked = false;
        SetDisplayedPartyMember(null);
        ShowLockText();
    }

    // A chest that was unlocked once stays open (MAIN.EXE 0x584e8)
    bool IsLocked => _modeEvent switch
    {
        ChestEvent chest => !chest.IsFoundOnce && chest.PickDifficulty != 0 && !Resolve<IGameState>().IsChestOpen(chest.ChestId),
        DoorEvent => true,
        _ => false
    };

    // Byte +4 belongs to the lock (0x58660), byte +5 to the contents of the chest (0x58c59).
    void ShowLockText()
    {
        if (_modeEvent is not ILockedInventoryEvent locked)
            return;

        var textId = IsLocked ? locked.OpenedText : locked.UnlockedText;
        if (textId == 255)
            return;

        // Texts about a lock are always shown, only the ones about the contents can be skipped
        if (!IsLocked
            && _modeEvent is ChestEvent chest
            && !Resolve<IGameState>().MarkChestTextRead(chest.ChestId, textId)
            && ReadVar(V.Game.Ui.SkipReadChestTexts))
        {
            return;
        }

        Raise(new TextEvent(textId, TextLocation.NoPortrait, SheetId.None));
    }

    void SetDisplayedPartyMember(PartyMemberId? member)
    {
        if (Resolve<ISceneManager>().ActiveSceneId != SceneId.Inventory)
        {
            Raise(new PushSceneEvent(SceneId.Inventory));
            Raise(new SetClearColourEvent(0, 0, 0, 1));
        }

        var party = Resolve<IParty>();
        member ??= party.Leader.Id;
        if (party.WalkOrder.All(x => x.Id != member.Value))
            member = party.Leader.Id;

        _activeCharacter = member.Value;

        Raise(new SetContextEvent(ContextType.Inventory, member.Value));
        Rebuild();
    }

    void Rebuild()
    {
        _screen?.Remove();
        var scene = Resolve<ISceneManager>().GetScene(SceneId.Inventory);
        _screen = new InventoryScreen(_modeEvent, _activeCharacter, () => _page, IsLocked);
        scene.Add(_screen);
    }

    void LockOpened()
    {
        if (_modeEvent is ChestEvent chest)
        {
            // The lock window turns into the contents of the chest
            _unlocked = true;
            Raise(new SetChestOpenEvent(SwitchOperation.Set, chest.ChestId));
            Rebuild();
            ShowLockText();
            return;
        }

        if (_modeEvent is ILockedInventoryEvent locked && locked.UnlockedText != 255)
            Raise(new TextEvent(locked.UnlockedText, TextLocation.NoPortrait, SheetId.None));

        if (_modeEvent is DoorEvent door && !door.DoorId.IsNone)
            Raise(new SetDoorOpenEvent(SwitchOperation.Set, door.DoorId));

        InventoryClosed(false, true);
    }

    void InventoryClosed(bool triggeredTrap, bool unlocked)
    {
        _modeEvent = new InventoryOpenEvent(PartyMemberId.None);
        _screen?.Remove();
        _screen = null;
        Raise(new PopSceneEvent());

        var source = _source;
        _source = null;
        if ((_context ?? Context as EventContext) is { } context)
            context.LastEventResult = unlocked;
        _context = null;
        // triggeredTrap=false → query returns true → chain takes the Next branch (normal). A sprung
        // trap returns false → the chain takes NextIfFalse (the trap chain). RE docs/re/RE_CHEST_TRAP.md.
        source?.SetResult(!triggeredTrap);
    }
}
