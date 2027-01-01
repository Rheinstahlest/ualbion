using System;
using System.Linq;
using System.Numerics;
using UAlbion.Formats.Assets;
using UAlbion.Core;
using UAlbion.Core.Events;
using UAlbion.Core.Visual;
using UAlbion.Formats.Ids;
using UAlbion.Game.Combat;
using UAlbion.Game.Events;
using UAlbion.Game.Gui.Controls;
using UAlbion.Game.Gui.Text;
using UAlbion.Game.State;

namespace UAlbion.Game.Gui.Combat;

public class VisualCombatTile : UiElement
{
    const int Width = 32;
    const int Height = 24;
    // const int SpriteHeight = 48;

    readonly int _tileIndex;
    readonly IReadOnlyBattle _battle;
    readonly UiSpriteElement _sprite;
    readonly Button _button;
    readonly SimpleText _feedback; // The damage of the last hit...
    readonly UiSpriteElement _damage; // ...and the star behind it
    readonly SimpleText _hpText;
    readonly UiSpriteElement _actionIcon; // What the party member is going to do in the next round
    bool _isChoice;

    public SpriteId Icon
    {
        get => _sprite.Id;
        set
        {
            if (_sprite.Id == value) return;
            _sprite.Id = value;
            _sprite.SubId = 0; // frame index is per-texture; reset when the occupant changes
            _sprite.IsActive = !value.IsNone;
        }
    }

    public VisualCombatTile(int tileIndex, IReadOnlyBattle battle)
    {
        On<PostEngineUpdateEvent>(_ => OnPostUpdate());
        On<CombatTurnHighlightEvent>(e =>
        {
            // New active combatant: highlight them
            _sprite.Flags = e.TileIndex == _tileIndex
                ? _sprite.Flags | SpriteFlags.Highlight
                : _sprite.Flags & ~SpriteFlags.Highlight;
        });
        On<CombatTargetHighlightEvent>(e =>
        {
            // Planning-phase marker: tint the tile a queued action targets (distinct from the
            // active-turn Highlight). -1 clears every tile's mark.
            if (e.TileIndex == _tileIndex)
                _sprite.Flags |= SpriteFlags.BlueTint;
            else if (e.TileIndex == -1)
                _sprite.Flags &= ~SpriteFlags.BlueTint;
        });
        On<CombatTargetChoicesEvent>(e =>
        {
            _isChoice = e.Tiles?.Contains(_tileIndex) ?? false;
            _button.Theme = _isChoice ? ChoiceTheme : ButtonTheme.Default;
        });
        On<QueueCombatActionEvent>(e =>
        {
            if (_battle.GetTile(_tileIndex)?.SheetId != e.Actor)
                return;

            _actionIcon.Id = GetActionIcon(e.Action);
            _actionIcon.IsActive = !_actionIcon.Id.IsNone;
        });
        On<ClearCombatActionIconsEvent>(_ => _actionIcon.IsActive = false);
        _tileIndex = tileIndex;
        _battle = battle ?? throw new ArgumentNullException(nameof(battle));
        _sprite = new UiSpriteElement(SpriteId.None) { IsActive = false, Flags = SpriteFlags.BottomAligned };
        _feedback = new SimpleText(string.Empty).Center();
        _damage = new UiSpriteElement(Base.CoreGfx.CharEffect1) { IsActive = false };
        _hpText = new SimpleText(string.Empty);

        var stack =
            new VerticalStacker(
                    new Spacing(Width, Height),
                    _sprite
            )
            {
                Greedy = false
            };

        // The damage of the last round covers the figure like in the original (MAIN.EXE 0x5739a);
        // the View of Life LP readout stacks above it.
        _actionIcon = new UiSpriteElement(SpriteId.None) { IsActive = false };
        var layers = new LayerStacker(
            stack,
            new FixedPositionStacker().Add(_damage, 0, -8, 32, 32),
            new FixedPositionStacker().Add(_feedback, 0, 6, 32, 10),
            _hpText,
            new FixedPositionStacker().Add(_actionIcon, 0, 0, 16, 16));

        _button = new Button(layers) { Margin = 0 }
            .OnHover(() =>
            {
                if (_isChoice)
                    Raise(new SetCursorEvent(Base.CoreGfx.CursorSelected));
                Hover?.Invoke();
            })
            .OnBlur(() =>
            {
                Raise(new SetCursorEvent(Base.CoreGfx.Cursor));
                Blur?.Invoke();
            })
            .OnClick(() => Click?.Invoke())
            .OnRightClick(() => RightClick?.Invoke())
            .OnDoubleClick(() => DoubleClick?.Invoke())
            .OnButtonDown(() => ButtonDown?.Invoke());
        AttachChild(_button);
    }

    static ButtonColorScheme ChoiceTheme(ButtonState state) => new()
    {
        Alpha = 0.6f,
        TopLeft = CommonColor.Yellow4,
        BottomRight = CommonColor.Yellow4,
        Corners = CommonColor.Yellow4,
        Background = state is ButtonState.Hover or ButtonState.Clicked ? CommonColor.Yellow5 : CommonColor.Yellow2
    };

    SpriteId GetActionIcon(CombatAction action)
    {
        switch (action)
        {
            case CombatAction.Move: return Base.CoreGfx.CombatMove;
            case CombatAction.Retreat: return Base.CoreGfx.CombatRetreat;
            case CombatAction.CastSpell: return Base.CoreGfx.CombatMagic;
            case CombatAction.UseItem: return Base.CoreGfx.CombatMagicItem;
            case CombatAction.Melee:
            {
                var weaponId = _battle.GetTile(_tileIndex)?.Effective?.Inventory?.RightHand?.Item ?? ItemId.None;
                var weapon = weaponId.Type == UAlbion.Config.AssetType.Item ? Assets.LoadItem(weaponId) : null;
                return weapon?.TypeId == UAlbion.Formats.Assets.Inv.ItemType.LongRangeWeapon
                    ? Base.CoreGfx.CombatAttackRange
                    : Base.CoreGfx.CombatAttackMelee;
            }
            default: return SpriteId.None;
        }
    }

    // Idle animation: cycle the tactical sprite's frames like the original's combat grid.
    // PostEngineUpdate fires per render frame; stepping every 15 gives ~4 fps at 60 Hz.
    const int FramesPerAnimStep = 15;
    int _frameCounter;

    void OnPostUpdate()
    {
        ICombatParticipant mob = _battle.GetTile(_tileIndex);
        Icon = mob == null ? SpriteId.None : mob.Effective.TacticalGfx;

        int damage = _battle.GetLastDamage(mob);
        _damage.IsActive = damage > 0;
        _feedback.Text = damage > 0 ? damage.ToString(System.Globalization.CultureInfo.InvariantCulture) : string.Empty;

        // View of Life: show monster LP on the grid while the spell is active.
        _hpText.Text =
            CombatBuffs.ViewOfLife
            && mob != null
            && mob.SheetId.Type == UAlbion.Config.AssetType.MonsterSheet
                ? _battle.GetLifePoints(mob).ToString(System.Globalization.CultureInfo.InvariantCulture)
                : string.Empty;

        if (_sprite.Id.IsNone || ++_frameCounter % FramesPerAnimStep != 0)
            return;

        var texture = Assets.LoadTexture(_sprite.Id);
        int frames = texture?.Regions?.Count ?? 1;
        if (frames > 1)
            _sprite.SubId = (_sprite.SubId + 1) % frames;
    }

    // public ButtonState State { get => _frame.State; set => _frame.State = value; }
    public override Vector2 GetSize() => new(Width, Height);
    public VisualCombatTile OnClick(Action callback) { Click += callback; return this; }
    public VisualCombatTile OnRightClick(Action callback) { RightClick += callback; return this; }
    public VisualCombatTile OnDoubleClick(Action callback) { DoubleClick += callback; return this; }
    public VisualCombatTile OnButtonDown(Action callback) { ButtonDown += callback; return this; }
    public VisualCombatTile OnHover(Action callback) { Hover += callback; return this; }
    public VisualCombatTile OnBlur(Action callback) { Blur += callback; return this; }

    event Action Click;
    event Action DoubleClick;
    event Action RightClick;
    event Action ButtonDown;
    event Action Hover;
    event Action Blur;

    public bool Hoverable { get => _button.Hoverable; set => _button.Hoverable = value; }
    public bool SuppressNextDoubleClick { get => _button.SuppressNextDoubleClick; set => _button.SuppressNextDoubleClick = value; }

    // ReSharper disable once UnusedParameter.Local
    static void Rebuild(in Rectangle extents)
    {
    }

    public override int Render(Rectangle extents, int order, LayoutNode parent)
    {
        Rebuild(extents);
        return base.Render(extents, order, parent);
    }
}