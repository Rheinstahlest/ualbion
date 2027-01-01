using System;
using System.Collections.Generic;
using UAlbion.Api.Eventing;
using UAlbion.Formats.Ids;
using UAlbion.Game.Events;
using UAlbion.Game.Gui.Controls;
using UAlbion.Game.State;
using UAlbion.Game.Text;

namespace UAlbion.Game.Combat;

/// <summary>Opens a context menu listing the actor's known spells (UseMagic).</summary>
public record ShowCombatSpellMenuEvent(SheetId Actor) : EventRecord;

/// <summary>Opens a context menu listing the actor's charged magic items (UseMagicItem).</summary>
public record ShowCombatItemMenuEvent(SheetId Actor) : EventRecord;

/// <summary>Arms the target-tile picker: the next combat tile the player left-clicks
/// completes the pending action as a QueueCombatActionEvent.</summary>
public record BeginCombatTargetPickEvent(SheetId Actor, CombatAction Action, SpellId Spell = default, ItemId Item = default) : EventRecord;

/// <summary>Raised by LogicalCombatTile when a combat grid tile is left-clicked.</summary>
public record CombatTilePickedEvent(int TileIndex) : EventRecord;

/// <summary>Marks the tiles that can be chosen as a target, null = none</summary>
public record CombatTargetChoicesEvent(IReadOnlyCollection<int> Tiles) : EventRecord, IVerboseEvent;

/// <summary>The planned actions are carried out now, so their icons disappear</summary>
public record ClearCombatActionIconsEvent : EventRecord, IVerboseEvent;

/// <summary>A right click on the grid ends the target selection</summary>
public record CancelCombatTargetPickEvent : EventRecord;

/// <summary>
/// Drives the two-step combat action selections: "Move" / "Use magic" / "Use magic item"
/// from the per-tile context menu first pick a spell or item (via a second context menu),
/// then a target tile (via a left-click on the combat grid), and finally queue the
/// completed choice as a <see cref="QueueCombatActionEvent"/> for the next round.
/// Attached by <see cref="Battle"/> so its lifetime matches the combat.
/// </summary>
public class CombatActionPicker : GameComponent
{
    (SheetId Actor, CombatAction Action, SpellId Spell, ItemId Item)? _pending;
    readonly Dictionary<SheetId, int> _claimedTiles = []; // Where the others are going to move
    HashSet<int> _choices; // null = any tile

    IReadOnlyBattle Battle => Parent as IReadOnlyBattle;

    public CombatActionPicker()
    {
        On<QueueCombatActionEvent>(e =>
        {
            _claimedTiles.Remove(e.Actor);
            if (e.Action == CombatAction.Move)
                _claimedTiles[e.Actor] = e.TargetTile;
        });
        On<CancelCombatTargetPickEvent>(_ => EndPick());
        On<BeginCombatRoundEvent>(_ =>
        {
            EndPick();
            _claimedTiles.Clear();
        });

        On<BeginCombatTargetPickEvent>(e =>
        {
            EndPick();
            if (NeedsNoTarget(e.Spell)) // Everybody is hit anyway
            {
                Raise(new QueueCombatActionEvent(e.Actor, e.Action, -1, e.Spell, e.Item));
                return;
            }

            if (!FindChoices(e))
                return;

            _pending = (e.Actor, e.Action, e.Spell, e.Item);
            Raise(new CombatTargetChoicesEvent(_choices));
            Info($"[Combat] Pick a target tile for {e.Actor} {e.Action}" +
                 (e.Spell.IsNone ? "" : $" spell {e.Spell}") +
                 (e.Item.IsNone ? "" : $" item {e.Item}"));
        });

        On<CombatTilePickedEvent>(e =>
        {
            if (_pending == null)
                return;

            var (actor, action, spell, item) = _pending.Value;
            int tile = e.TileIndex;
            if (_choices != null && !_choices.Contains(tile))
            {
                // The figures are taller than their tile, so a click on the head is a click on the tile behind them
                int below = tile + UAlbion.Formats.Assets.Save.SavedGame.CombatColumns;
                if (action != CombatAction.Melee || !_choices.Contains(below))
                    return; // Not possible, keep waiting for another tile
                tile = below;
            }

            EndPick();
            _claimedTiles.Remove(actor);
            if (action == CombatAction.Move)
                _claimedTiles[actor] = tile;

            Raise(new QueueCombatActionEvent(actor, action, tile, spell, item));
            Info($"[Combat] {actor} queued {action} on tile {tile}");
        });

        On<ShowCombatSpellMenuEvent>(e => ShowSpellMenu(e.Actor));
        On<ShowCombatItemMenuEvent>(e => ShowItemMenu(e.Actor));
    }

    void EndPick()
    {
        if (_pending == null)
            return;

        _pending = null;
        _choices = null;
        Raise(new CombatTargetChoicesEvent(null));
        Raise(new DescriptionTextEvent(null));
        Raise(new SetCursorEvent(Base.CoreGfx.Cursor));
    }

    /// <summary>
    /// Finds the possible targets like the original (attack: MAIN.EXE 0x56adf, move: 0x56c1a and 0x4d85b) and asks
    /// the player for one of them. Returns false if there are none.
    /// </summary>
    bool FindChoices(BeginCombatTargetPickEvent e)
    {
        _choices = null;
        if (Battle is { } spellBattle && !e.Spell.IsNone)
            return FindSpellChoices(spellBattle, e.Spell);

        if (Battle is not { } battle || e.Action is not (CombatAction.Melee or CombatAction.Move))
            return true;

        const int columns = UAlbion.Formats.Assets.Save.SavedGame.CombatColumns;
        const int rows = UAlbion.Formats.Assets.Save.SavedGame.CombatRows;

        int from = -1;
        for (int i = 0; i < rows * columns; i++)
            if (battle.GetTile(i)?.SheetId == e.Actor)
                from = i;

        if (from < 0)
            return false;

        int Distance(int tile) => Math.Max(Math.Abs(tile % columns - from % columns), Math.Abs(tile / columns - from / columns));
        bool IsOccupied(int tile) => battle.GetTile(tile) is { } p && battle.GetLifePoints(p) > 0;

        var actor = battle.GetTile(from);
        var choices = new HashSet<int>();
        if (e.Action == CombatAction.Move)
        {
            int range = Math.Clamp((actor.Effective?.Attributes?.Speed?.Current ?? 0) / 30, 1, 3);
            for (int i = UAlbion.Formats.Assets.Save.SavedGame.CombatRowsForMobs * columns; i < rows * columns; i++)
                if (Distance(i) <= range && !IsOccupied(i) && !IsClaimed(e.Actor, i))
                    choices.Add(i);

            return Ask(choices, Base.SystemText.CombatMsg_MoveWhere, Base.SystemText.CombatMsg_NowhereToMove);
        }

        var weapon = GetLongRangeWeapon(actor);
        if (weapon != null && !HasAmmo(actor, weapon))
        {
            Show(Base.SystemText.CombatMsg_LongRangeWeaponHasNoAmmo);
            return false;
        }

        for (int i = 0; i < rows * columns; i++)
            if (IsOccupied(i) && battle.GetTile(i).SheetId.Type == UAlbion.Config.AssetType.MonsterSheet && (weapon != null || Distance(i) <= 1))
                choices.Add(i);

        return Ask(choices, Base.SystemText.CombatMsg_AttackWhom, weapon != null
            ? Base.SystemText.CombatMsg_NoTargetsForAttack
            : Base.SystemText.CombatMsg_NoTargetsInRange);
    }

    const UAlbion.Formats.Assets.SpellTargets PickedTargets =
        UAlbion.Formats.Assets.SpellTargets.Party
        | UAlbion.Formats.Assets.SpellTargets.Unk1
        | UAlbion.Formats.Assets.SpellTargets.OneMonster
        | UAlbion.Formats.Assets.SpellTargets.RowOfMonsters
        | UAlbion.Formats.Assets.SpellTargets.MapTile;

    bool NeedsNoTarget(SpellId id) =>
        !id.IsNone
        && Assets.LoadSpell(id) is { } spell
        && (spell.Targets & PickedTargets) == 0
        && spell.Targets != 0;

    /// <summary>
    /// The possible targets of a spell and the question for it (MAIN.EXE 0x5ef24)
    /// </summary>
    bool FindSpellChoices(IReadOnlyBattle battle, SpellId id)
    {
        const int columns = UAlbion.Formats.Assets.Save.SavedGame.CombatColumns;
        const int tiles = UAlbion.Formats.Assets.Save.SavedGame.CombatRows * columns;
        const int firstPartyTile = UAlbion.Formats.Assets.Save.SavedGame.CombatRowsForMobs * columns;
        const int endOfMonsterTiles = firstPartyTile + columns; // Monsters can come as far as the first row of the party

        var targets = Assets.LoadSpell(id)?.Targets ?? 0;
        bool Has(UAlbion.Formats.Assets.SpellTargets x) => (targets & x) != 0;
        bool Contains(int tile, bool isMonster) =>
            battle.GetTile(tile) is { } p
            && battle.GetLifePoints(p) > 0
            && p.SheetId.Type == UAlbion.Config.AssetType.MonsterSheet == isMonster;

        Func<int, bool> isPossible;
        Base.SystemText question;
        if (Has(UAlbion.Formats.Assets.SpellTargets.Party))
            (isPossible, question) = (i => Contains(i, false), Base.SystemText.Magic_CastSpellOnWhichMember);
        else if (Has(UAlbion.Formats.Assets.SpellTargets.OneMonster))
            (isPossible, question) = (i => Contains(i, true), Base.SystemText.Magic_CastSpellOnWhichMonster);
        else if (Has(UAlbion.Formats.Assets.SpellTargets.RowOfMonsters))
            (isPossible, question) = (i => i < endOfMonsterTiles, Base.SystemText.Magic_CastSpellOnWhichRowOfMonsters);
        else if (Has(UAlbion.Formats.Assets.SpellTargets.Unk1))
            (isPossible, question) = (i => i >= firstPartyTile, Base.SystemText.Magic_CastSpellOnWhichRowOfMonsters);
        else if (Has(UAlbion.Formats.Assets.SpellTargets.MapTile))
            (isPossible, question) = (i => i < endOfMonsterTiles, Base.SystemText.Magic_CastSpellOnWhatTacticalSquare);
        else
            return true;

        var choices = new HashSet<int>();
        for (int i = 0; i < tiles; i++)
            if (isPossible(i))
                choices.Add(i);

        if (choices.Count == 0)
            return false;

        Show(question);
        _choices = choices;
        return true;
    }

    bool IsClaimed(SheetId actor, int tile)
    {
        foreach (var kvp in _claimedTiles)
            if (kvp.Key != actor && kvp.Value == tile)
                return true;
        return false;
    }

    bool Ask(HashSet<int> choices, Base.SystemText question, Base.SystemText nothingFound)
    {
        Show(choices.Count > 0 ? question : nothingFound);
        if (choices.Count == 0)
            return false;

        _choices = choices;
        return true;
    }

    void Show(Base.SystemText text) => Raise(new DescriptionTextEvent(Resolve<ITextFormatter>().Format(text)));

    UAlbion.Formats.Assets.Inv.ItemData GetLongRangeWeapon(ICombatParticipant actor)
    {
        var slot = actor.Effective?.Inventory?.RightHand;
        if (slot == null || slot.Item.Type != UAlbion.Config.AssetType.Item)
            return null;

        var item = Assets.LoadItem(slot.Item);
        return item?.TypeId == UAlbion.Formats.Assets.Inv.ItemType.LongRangeWeapon ? item : null;
    }

    bool HasAmmo(ICombatParticipant actor, UAlbion.Formats.Assets.Inv.ItemData weapon)
    {
        if (weapon.AmmoType == UAlbion.Formats.Assets.Inv.AmmunitionType.Intrinsic)
            return true;

        foreach (var slot in actor.Effective.Inventory.EnumerateBodyParts())
        {
            if (slot == null || slot.Item.Type != UAlbion.Config.AssetType.Item || (slot.Flags & UAlbion.Formats.Assets.Inv.ItemSlotFlags.Broken) != 0)
                continue;

            var item = Assets.LoadItem(slot.Item);
            if (item?.TypeId == UAlbion.Formats.Assets.Inv.ItemType.Ammo && item.AmmoType == weapon.AmmoType)
                return true;
        }

        return false;
    }

    void ShowSpellMenu(SheetId actor)
    {
        var sheet = Resolve<IGameState>().GetSheet(actor);
        if (sheet == null)
            return;

        var tf = Resolve<ITextFormatter>();
        var options = new List<ContextMenuOption>();
        foreach (var spellId in sheet.Magic.KnownSpells)
        {
            var spell = Assets.LoadSpell(spellId);
            if (spell == null)
                continue;

            // Only combat-capable spells; SP gating: grey out unaffordable later (first
            // pass lists all known combat spells).
            if ((spell.Environments & UAlbion.Formats.Assets.SpellEnvironments.Combat) == 0)
                continue;

            var name = spell.Name.IsNone
                ? tf.Center().NoWrap().Format(spellId.ToString())
                : tf.Center().NoWrap().Format((TextId)spell.Name);
            options.Add(new ContextMenuOption(
                name,
                new BeginCombatTargetPickEvent(actor, CombatAction.CastSpell, spellId),
                ContextMenuGroup.Actions));
        }

        if (options.Count == 0)
            return;

        ShowMenu(tf.Center().NoWrap().Fat().Format(Base.SystemText.Combat_UseMagic), options);
    }

    void ShowItemMenu(SheetId actor)
    {
        var sheet = Resolve<IGameState>().GetSheet(actor);
        if (sheet == null)
            return;

        var tf = Resolve<ITextFormatter>();
        var options = new List<ContextMenuOption>();
        foreach (var slot in sheet.Inventory.EnumerateAll())
        {
            if (slot.Item.IsNone || slot.Item.Type != UAlbion.Config.AssetType.Item)
                continue;

            var item = Assets.LoadItem(slot.Item);
            if (item == null || item.Spell.IsNone || item.Charges == 0)
                continue;

            var name = tf.Center().NoWrap().Format(item.Name);
            options.Add(new ContextMenuOption(
                name,
                new BeginCombatTargetPickEvent(actor, CombatAction.UseItem, item.Spell, slot.Item),
                ContextMenuGroup.Actions));
        }

        if (options.Count == 0)
            return;

        ShowMenu(tf.Center().NoWrap().Fat().Format(Base.SystemText.Combat_UseMagicItem), options);
    }

    void ShowMenu(IText heading, List<ContextMenuOption> options)
    {
        var window = Resolve<UAlbion.Core.IGameWindow>();
        var cursorManager = Resolve<UAlbion.Game.Input.ICursorManager>();
        var uiPosition = window.PixelToUi(cursorManager.Position);
        Raise(new ContextMenuEvent(uiPosition, heading, options));
    }
}
