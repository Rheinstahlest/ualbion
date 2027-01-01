using UAlbion.Game.Gui.Text;
using UAlbion.Game.Combat;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using UAlbion.Config;
using UAlbion.Core;
using UAlbion.Core.Events;
using UAlbion.Core.Visual;
using UAlbion.Formats.Ids;
using UAlbion.Formats.MapEvents;
using UAlbion.Game.Events;
using UAlbion.Game.Events.Inventory;
using UAlbion.Game.Gui.Controls;
using UAlbion.Game.Input;
using UAlbion.Game.State;
using UAlbion.Game.State.Player;
using UAlbion.Game.Text;

using UAlbion.Formats.Assets.Sheets;

namespace UAlbion.Game.Gui.Status;

public class StatusBarPortrait : UiElement
{
    readonly UiSpriteElement _portrait;
    readonly UiSpriteElement _conditionEffect;
    readonly StatusBarHealthBar _health;
    readonly StatusBarHealthBar _mana;
    readonly int _order;
    bool _isClickTimerPending;
    static StatusBarPortrait _hoveredPortrait;

    const float HitDuration = 0.7f; // seconds
    readonly UiSpriteElement _hit;
    readonly SimpleText _hitText;
    float _hitSeconds;
    bool _isActing;
    readonly SimpleText _life; // Option, not in the original

    public StatusBarPortrait(int order)
    {
        _order = order;
        _portrait = AttachChild(new UiSpriteElement(Base.Portrait.Tom));
        _conditionEffect = AttachChild(new UiSpriteElement((SpriteId)Base.CoreGfx.CharEffect3) { IsActive = false });
        _hit = AttachChild(new UiSpriteElement((SpriteId)Base.CoreGfx.CharEffect1) { IsActive = false });
        _hitText = AttachChild(new SimpleText(string.Empty).Center());
        _hitText.IsActive = false;
        _life = AttachChild(new SimpleText(string.Empty).Center());
        _life.IsActive = false;
        _health = AttachChild(new StatusBarHealthBar(order, true));
        _mana = AttachChild(new StatusBarHealthBar(order, false));

        On<PartyChangedEvent>(_ => { LoadSprite(); UpdateConditionEffect(); }); // refresh the overlay on swap/load too
        On<SlowClockEvent>(_ => UpdateConditionEffect());
        On<CombatPortraitEvent>(OnCombatPortrait);
        On<CombatActorEvent>(e =>
        {
            bool isActing = ReadVar(V.Game.Ui.ShowFighter) && PartyMember is { } member && member.SheetId == e.Actor;
            if (isActing != _isActing)
                _portrait.Flags = isActing ? SpriteFlags.Highlight : 0;
            _isActing = isActing;
        });
        On<EngineUpdateEvent>(e =>
        {
            UpdateHit(e.DeltaSeconds);
            UpdateLife();
            UpdateConditionEffect(); // The slow clock doesn't run in fights and menus
        });
        On<UiLeftClickEvent>(OnClick);
        On<UiRightClickEvent>(OnRightClick);
        On<HoverEvent>(Hover);
        On<BlurEvent>(_ =>
        {
            _portrait.Flags = 0;
            if (_hoveredPortrait != this) // The next portrait already shows its name
                return;

            _hoveredPortrait = null;
            Raise(new HoverTextEvent(null));
        });
    }

    void OnRightClick(UiRightClickEvent e)
    {
        if (TryResolve<Text.IConversationManager>()?.Conversation != null)
            return;

        var member = PartyMember;
        if (member == null)
            return;

        e.Propagating = false;
        var party = Resolve<IParty>();
        var window = Resolve<IGameWindow>();
        var cursorManager = Resolve<ICursorManager>();
        var tf = Resolve<ITextFormatter>();

        var heading = new LiteralText(
            new TextBlock(member.Apparent.GetName(ReadVar(V.User.Gameplay.Language)))
            {
                Style = TextStyle.Fat,
                Alignment = TextAlignment.Center
            });

        IText S(TextId textId) => tf.Center().NoWrap().Format(textId);

        var uiPosition = window.PixelToUi(cursorManager.Position);
        var options = new List<ContextMenuOption>
        {
            new(
                S(Base.SystemText.PartyPopup_CharacterScreen),
                new InventoryOpenEvent(member.Id),
                ContextMenuGroup.Actions)
        };

        if (member.Apparent.Magic.SpellStrengths.Count > 0)
        {
            options.Add(new ContextMenuOption(
                S(Base.SystemText.PartyPopup_UseMagic),
                new Magic.ShowMagicMenuEvent(member.Id),
                ContextMenuGroup.Actions));
        }

        if (member.Id != party.Leader.Id)
        {
            options.Add(new ContextMenuOption(
                S(Base.SystemText.PartyPopup_MakeLeader),
                new SetPartyLeaderEvent(member.Id, 3, 0), // unk2/3 are engine-ignored (RE 5D: handler reads only the member id)
                ContextMenuGroup.Actions));
        }

        if (member.Id != Base.PartyMember.Tom)
        {
            options.Add(new ContextMenuOption(
                S(Base.SystemText.PartyPopup_TalkTo),
                new StartPartyDialogueEvent(member.Id), 
                ContextMenuGroup.Actions));
        }

        Raise(new ContextMenuEvent(uiPosition, heading, options));
    }

    protected override void Subscribed() => LoadSprite();
    public override Vector2 GetSize() => _portrait.GetSize() + new Vector2(0,6); // Add room for health + mana bars
    IPlayer PartyMember
    {
        get
        {
            var ordered = TryResolve<IParty>()?.StatusBarOrder;
            return ordered == null || _order >= ordered.Count ? null : ordered[_order];
        }
    }

    protected override int DoLayout<T>(Rectangle extents, int order, T context, LayoutFunc<T> func)
    {
        ArgumentNullException.ThrowIfNull(func);
        var party = Resolve<IParty>();
        var member = PartyMember;
        if (member == null)
            return order;

        bool highlighted = member.Id == party.Leader.Id;
        int maxOrder = order;
        var portraitExtents = new Rectangle(extents.X, extents.Y + (_isActing ? -3 : highlighted ? 0 : 3), extents.Width, extents.Height - 6);

        var centre = Resolve<IGameWindow>().PartyBarToUi(new Vector2( // Items fly to this place, also if the bar is smaller
            (portraitExtents.Left + portraitExtents.Right) / 2,
            (portraitExtents.Top + portraitExtents.Bottom) / 2));
        int centreX = (int)centre.X, centreY = (int)centre.Y;
        if ((int)PartyMember.StatusBarUiPosition.X != centreX || 
            (int)PartyMember.StatusBarUiPosition.Y != centreY)
        {
            Raise(new SetPlayerStatusUiPositionEvent(PartyMember.Id, centreX, centreY));
        }

        maxOrder = Math.Max(maxOrder, func(_portrait, portraitExtents, order, context));
        if (_conditionEffect.IsActive)
            maxOrder = Math.Max(maxOrder, func(_conditionEffect, new Rectangle(portraitExtents.X + 14, portraitExtents.Y + 11, 14, 13), order + 1, context));
        if (_life.IsActive)
            maxOrder = Math.Max(maxOrder, func(_life, new Rectangle(portraitExtents.X, portraitExtents.Bottom - 10, portraitExtents.Width, 10), order + 2, context));
        if (_hit.IsActive)
        {
            maxOrder = Math.Max(maxOrder, func(_hit, new Rectangle(extents.X - 1, extents.Y + 2, 32, 32), order + 10, context));
            maxOrder = Math.Max(maxOrder, func(_hitText, new Rectangle(extents.X - 3, extents.Y + 16, 32, 10), order + 11, context));
        }

        maxOrder = Math.Max(maxOrder, func(_health, new Rectangle(
                extents.X + 5,
                extents.Y + extents.Height - 7,
                extents.Width - 12,
                4),
            order, context));

        if (member.Apparent.Magic.SpellPoints.Max > 0)
        {
            maxOrder = Math.Max(maxOrder, func(_mana, new Rectangle(
                    extents.X + 5,
                    extents.Y + extents.Height - 4,
                    extents.Width - 12,
                    4),
                order, context));
        }

        return maxOrder;
    }

    void LoadSprite()
    {
        var portraitId = PartyMember?.Apparent.PortraitId;
        _portrait.IsActive = portraitId.HasValue;
        if (portraitId.HasValue)
            _portrait.Id = portraitId.Value;
    }

    // Like in the original every condition (exhausted, poisoned, unconscious...) puts a small face with crosses for eyes
    // onto the portrait (MAIN.EXE 0x2ea28).
    void UpdateConditionEffect()
    {
        var conditions = PartyMember?.Apparent?.Combat?.Conditions ?? UAlbion.Formats.Assets.Sheets.PlayerConditions.None;
        _conditionEffect.IsActive = _portrait.IsActive && conditions != UAlbion.Formats.Assets.Sheets.PlayerConditions.None;
    }

    // In a fight the lost life points are shown on a star over the portrait for a moment (MAIN.EXE 0x2ed69)
    void OnCombatPortrait(CombatPortraitEvent e)
    {
        if (PartyMember?.SheetId != e.Member)
            return;

        _hit.Id = e.Heal ? Base.CoreGfx.CharEffect2 : Base.CoreGfx.CharEffect1;
        _hitText.Text = e.Amount.ToString(System.Globalization.CultureInfo.InvariantCulture);
        _hit.IsActive = true;
        _hitText.IsActive = true;
        _hitSeconds = HitDuration;
    }

    void UpdateLife()
    {
        var member = PartyMember;
        _life.IsActive = member != null && !_hit.IsActive && ReadVar(V.Game.Ui.LifeAsNumbers);
        if (!_life.IsActive)
            return;

        var text = member.Apparent.Combat.LifePoints.Current.ToString(System.Globalization.CultureInfo.InvariantCulture);
        if (_life.Text != text)
            _life.Text = text;
    }

    void UpdateHit(float deltaSeconds)
    {
        if (!_hit.IsActive)
            return;

        _hitSeconds -= deltaSeconds;
        if (_hitSeconds > 0)
            return;

        _hit.IsActive = false;
        _hitText.IsActive = false;
    }

    // Unconscious, paralysed, fleeing, panicking, asleep and insane members can't lead the party (MAIN.EXE 0x35603)
    const PlayerConditions CannotLead = (PlayerConditions)0x731;

    void MakeLeader()
    {
        if (PartyMember is not { } member || ((member.Effective?.Combat?.Conditions ?? 0) & CannotLead) != 0)
            return;

        if (TryResolve<Text.IConversationManager>()?.Conversation is { } conversation)
            conversation.ChangeSpeaker(member.Id);
        else
            Raise(new SetPartyLeaderEvent(member.Id, 3, 0)); // unk2/3 are engine-ignored (RE 5D)
    }

    void OnClick(UiLeftClickEvent e)
    {
        e.Propagating = false;
        if (TryResolve<Text.IConversationManager>()?.Conversation != null)
        {
            MakeLeader();
            return;
        }

        if (_isClickTimerPending) // If they double-clicked...
        {
            var memberId = PartyMember?.Id;
            if(memberId.HasValue)
                Raise(new InventoryOpenEvent(memberId.Value));
            _isClickTimerPending = false; // Ensure the single-click behaviour doesn't happen.
        }
        else // For the first click, just start the double-click timer.
        {
            RaiseA(new WallClockTimerEvent(ReadVar(V.Game.Ui.ButtonDoubleClickIntervalSeconds))).OnCompleted(OnTimer);
            _isClickTimerPending = true;
        }
    }

    void OnTimer()
    {
        if (!_isClickTimerPending) // They've already double-clicked
            return;

        _isClickTimerPending = false;

        var inventoryManager = Resolve<IInventoryManager>();
        // ItemInHand.Item is a non-nullable ItemId struct, so the old `!= null` was ALWAYS
        // true — the give-item branch always fired and "make leader" never ran. Only divert
        // to give-item when an item is genuinely held.
        if (inventoryManager != null && !inventoryManager.ItemInHand.Item.IsNone)
        {
            Raise(new InventoryGiveItemEvent(PartyMember.Id));
            return;
        }

        MakeLeader();
    }

    void Hover(HoverEvent e)
    {
        e.Propagating = false;
        _portrait.Flags = SpriteFlags.Highlight;
        _hoveredPortrait = this;
        var member = PartyMember;
        if (member == null)
            return;

        var inventoryManager = Resolve<IInventoryManager>();
        var tf = Resolve<ITextFormatter>();

        IText text;
        switch (inventoryManager.ItemInHand.Item.Type)
        {
            case AssetType.Item:
            {
                // Give %s to %s
                var item = Assets.LoadItem(inventoryManager.ItemInHand.Item);
                text = tf.Format(
                    Base.SystemText.PartyPortrait_GiveXToX,
                    Assets.LoadStringSafe(item.Name),
                    member.Apparent.GetName(ReadVar(V.User.Gameplay.Language)));
                break;
            }
            case AssetType.Gold:
                // Give gold to %s
                text = tf.Format(
                    Base.SystemText.PartyPortrait_GiveGoldToX,
                    member.Apparent.GetName(ReadVar(V.User.Gameplay.Language)));
                break;
            case AssetType.Rations:
                // Give food to %s
                text = tf.Format(
                    Base.SystemText.PartyPortrait_GiveFoodToX,
                    member.Apparent.GetName(ReadVar(V.User.Gameplay.Language)));
                break;
            default:
                // %s (LP:%d, SP:%d)
                text = tf.Format(
                    Base.SystemText.PartyPortrait_XLifeMana,
                    member.Apparent.GetName(ReadVar(V.User.Gameplay.Language)),
                    member.Apparent.Combat.LifePoints.Current,
                    member.Apparent.Magic.SpellPoints.Current);
                break;
        }

        Raise(new HoverTextEvent(text));
    }
}
