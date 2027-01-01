using System;
using System.Collections.Generic;
using System.Linq;
using UAlbion.Api.Eventing;
using UAlbion.Config;
using UAlbion.Core;
using UAlbion.Formats.Assets.Inv;
using UAlbion.Formats.Assets.Save;
using UAlbion.Formats.Assets.Sheets;
using UAlbion.Formats.Ids;
using UAlbion.Game.Combat;
using UAlbion.Game.Events;
using UAlbion.Game.Gui.Controls;
using UAlbion.Game.Input;
using UAlbion.Game.Scenes;
using UAlbion.Game.Text;

namespace UAlbion.Game.Gui.Combat;

public class LogicalCombatTile : UiElement
{
    class NopEvent : Event { }

    readonly int _tileIndex;
    readonly IReadOnlyBattle _battle;

    public LogicalCombatTile(int tileIndex, IReadOnlyBattle battle)
    {
        _tileIndex = tileIndex;
        _battle = battle ?? throw new ArgumentNullException(nameof(battle));

        AttachChild(new VisualCombatTile(tileIndex, battle))
            .OnClick(() => Raise(new CombatTilePickedEvent(_tileIndex))) // Completes any pending Move/Cast/UseItem target pick
            .OnRightClick(OnRightClick)
            .OnHover(Hover)
            .OnBlur(Blur);
    }

    public override string ToString() => $"CombatTile:{_tileIndex}";

    void Blur()
    {
        // Raise(new SetCursorEvent(hand.Item.IsNone ? Base.CoreGfx.Cursor : Base.CoreGfx.CursorSmall));
        // Raise(new HoverTextEvent(null));
    }

    void Hover()
    {
        // _visual.Hoverable = true;
    }

    bool IsMagicItem(IReadOnlyItemSlot slot)
    {
        if (slot.Item.IsNone || slot.Item.Type != AssetType.Item)
            return false;

        var item = Assets.LoadItem(slot.Item);
        if (item == null)
            return false;

        return !item.Spell.IsNone;
    }

    void OnRightClick()
    {
        Raise(new CancelCombatTargetPickEvent());
        var contents = _battle.GetTile(_tileIndex);
        var sheet = contents?.Effective;

        var tf = Resolve<ITextFormatter>();
        var window = Resolve<IGameWindow>();
        var cursorManager = Resolve<ICursorManager>();

        var playerName = sheet?.GetName(ReadVar(V.User.Gameplay.Language));
        IText heading = playerName == null
            ? tf.Center().NoWrap().Fat().Format(Base.SystemText.Combat_Combat)
            : tf.Center().NoWrap().Fat().Format(playerName);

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

        var options = new List<ContextMenuOption>();

        // An entry that is not possible at the moment is yellow and tells the reason (MAIN.EXE 0x567a4)
        void Add(TextId text, IEvent action, bool isPossible = true, Base.SystemText reason = default) =>
            options.Add(new ContextMenuOption(
                S(text, !isPossible),
                isPossible ? action : new DescriptionTextEvent(tf.Format(reason)),
                ContextMenuGroup.Actions));

        const PlayerConditions helpless = PlayerConditions.Unconscious | PlayerConditions.Paralysed | PlayerConditions.Asleep;
        const PlayerConditions outOfControl = PlayerConditions.Panicking | PlayerConditions.Insane;
        var conditions = contents == null ? PlayerConditions.None : _battle.GetConditions(contents);

        if (sheet?.Type == CharacterType.Party && (conditions & outOfControl) == 0)
        {
            var actor = contents.SheetId;

            options.Add(new ContextMenuOption(
                S(Base.SystemText.Combat_DoNothing),
                new QueueCombatActionEvent(actor, CombatAction.None, -1),
                ContextMenuGroup.Actions));

            bool canFight = (conditions & (helpless | PlayerConditions.Fleeing)) == 0;
            Add(Base.SystemText.Combat_Attack,
                new BeginCombatTargetPickEvent(actor, CombatAction.Melee), // Next left-click on a monster chooses the target
                canFight && sheet.DisplayDamage > 0,
                canFight ? Base.SystemText.Combat_CannotCauseDamage : Base.SystemText.Combat_CannotAttack);

            Add(Base.SystemText.Combat_Move,
                new BeginCombatTargetPickEvent(actor, CombatAction.Move), // Next left-click on a tile completes the move
                canFight,
                Base.SystemText.Combat_UnableToMove);

            if (sheet.Magic.SpellClasses != 0 && canFight && (conditions & PlayerConditions.Irritated) == 0)
            {
                Add(Base.SystemText.Combat_UseMagic,
                    new ShowCombatSpellMenuEvent(actor), // Spell list menu → target tile pick
                    sheet.Magic.KnownSpells.Count > 0,
                    Base.SystemText.PartyPopup_DoesNotKnowAnySpellsYet);
            }

            if (sheet.Inventory.EnumerateAll().Any(IsMagicItem))
            {
                options.Add(new ContextMenuOption(
                    S(Base.SystemText.Combat_UseMagicItem),
                    new ShowCombatItemMenuEvent(actor), // Item list menu → target tile pick
                    ContextMenuGroup.Actions));
            }

            // Flee is the back-row Retreat action (party occupies the bottom row in the
            // combat grid → row index CombatRows-1). The original engine's gate is at
            // fcn.0004f5d3: only members in row 0/CombatRows-1 can flee.
            if (_tileIndex / SavedGame.CombatColumns == SavedGame.CombatRows - 1)
            {
                Add(Base.SystemText.Combat_Flee,
                    new QueueCombatActionEvent(actor, CombatAction.Retreat, -1),
                    (conditions & helpless) == 0,
                    Base.SystemText.Combat_CannotGetAway);
            }
        }

        if (sheet?.Type == CharacterType.Party && _battle.CanAdvance)
        {
            options.Add(new ContextMenuOption(
                S(Base.SystemText.Combat_AdvanceParty, _battle.HasAdvanced),
                _battle.HasAdvanced
                    ? new DescriptionTextEvent(tf.Format(Base.SystemText.Combat_PartyHasAlreadyAdvanced))
                    : new CombatAdvancePartyEvent(), // The monsters come one row closer
                ContextMenuGroup.Actions2));
        }

        options.Add(new ContextMenuOption(
            S(Base.SystemText.Combat_Observe),
            new ObserveCombatEvent(),
            ContextMenuGroup.System));

        options.Add(new ContextMenuOption(
            S(Base.SystemText.MapPopup_MainMenu),
            new PushSceneEvent(SceneId.MainMenu),
            ContextMenuGroup.System));

        // "End combat" is only shown in the debug mode of the original (0x56a92)

        var uiPosition = window.PixelToUi(cursorManager.Position);
        Raise(new ContextMenuEvent(uiPosition, heading, options));
    }
}
