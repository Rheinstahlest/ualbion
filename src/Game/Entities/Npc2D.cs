using System;
using System.Collections.Generic;
using System.Numerics;
using UAlbion.Api;
using UAlbion.Api.Eventing;
using UAlbion.Api.Visual;
using UAlbion.Config;
using UAlbion.Core;
using UAlbion.Core.Visual;
using UAlbion.Formats;
using UAlbion.Formats.Assets.Maps;
using UAlbion.Formats.Assets.Save;
using UAlbion.Formats.Ids;
using UAlbion.Formats.MapEvents;
using UAlbion.Formats.ScriptEvents;
using UAlbion.Game.Entities.Map2D;
using UAlbion.Game.Events;
using UAlbion.Game.Gui.Controls;
using UAlbion.Game.Scenes;
using UAlbion.Game.State;
using UAlbion.Game.Text;

namespace UAlbion.Game.Entities;

public class Npc2D : Component
{
    static readonly Vector2 LargeTileOffset = new(1, 1);
    readonly Func<(int, int), (int, int)> _getDesiredDirectionDelegate = x => x;
    readonly Action<int, int> _onTileEnteredDelegate;
    readonly NpcState _state;
    readonly MapNpc _mapData;
    readonly MapSprite _sprite;
    readonly Container _sceneObjects;
    readonly byte _npcNumber;
    readonly bool _isLarge;
    readonly Vector3 _tileSize;
    bool _isLocked;
    bool _scriptedMovePending; // #90: a scripted NpcMove is in flight; suppress movement-type AI until done

    MovementSettings _moveSettings;
    // int _frameCount;
    int _targetX;
    int _targetY;

    static readonly (int X, int Y)[] WanderDirections = [(0, -1), (1, -1), (1, 0), (1, 1), (0, 1), (-1, 1), (-1, 0), (-1, -1)];
    static readonly int[] WanderTurns = [0, 0, 1, 1, 1, 2, 2, 2, 3, 3, 4, 5, 5, 6, 6, 6, 7, 7, 7]; // Eighths of a circle, MAIN.EXE 0x3ec29
    NpcSchedule _schedule;
    int _lastSlot = -1;
    bool _isOnMap = true;
    int _stepFromX;
    int _stepFromY;
    int _stepToX;
    int _stepToY;
    int _wanderDirection;
    int _wanderSteps;

    public override string ToString() => $"Npc {_npcNumber} @ ({_state.X},{_state.Y}) {_state.Id} {_sprite.Id}";

    public Npc2D(Container sceneObjects, NpcState state, MapNpc definition, byte npcNumber, bool isLarge, Vector3 tileSize, Func<int, int, SitMode> getSitMode = null)
    {
        _sceneObjects = sceneObjects ?? throw new ArgumentNullException(nameof(sceneObjects));
        _state = state ?? throw new ArgumentNullException(nameof(state));
        _mapData = definition ?? throw new ArgumentNullException(nameof(definition));
        _npcNumber = npcNumber;
        _isLarge = isLarge;
        _tileSize = tileSize;
        _getSitMode = getSitMode ?? GetSitModeDelegate;

        _sprite = new MapSprite(
            _state.SpriteOrGroup,
            tileSize,
            DrawLayer.Character,
            0,
            SpriteFlags.BottomAligned)
        {
            SelectionCallback = () => this
        };

        _onTileEnteredDelegate = (x, y) => Raise(new NpcEnteredTileEvent(_npcNumber, x, y));

        On<FastClockEvent>(_ => Update());
        On<Combat.EndCombatEvent>(e =>
        {
            if (!_inContactCombat)
                return;
            _inContactCombat = false;
            if (e.Result == Combat.CombatResult.Victory)
                Raise(new NpcOffEvent(_npcNumber));
            else
                // Fled/retreated with the chaser still adjacent: without re-arming, the very
                // next tick re-raises the encounter — an inescapable combat loop. Latch the
                // contact trigger; it resets once the party breaks contact (MovementChaseParty),
                // so the chaser must genuinely catch the party again.
                _contactTriggered = true;
        });
        OnDirectCall<ShowMapMenuEvent>(OnRightClick);
        OnDirectCall<NpcJumpEvent>(OnJump);
        OnDirectCall<NpcMoveEvent>(OnMove);
        OnDirectCall<NpcTurnEvent>(OnTurn);
        OnDirectCall<ChangeNpcMovementEvent>(OnChangeMovement);
        OnDirectCall<ChangeNpcSpriteEvent>(OnChangeIcon);
        OnDirectCall<NpcLockEvent>(_ => _isLocked = true);
        OnDirectCall<NpcUnlockEvent>(_ => _isLocked = false);
    }

    public void Unlock() => _isLocked = false;

    /// <summary>
    /// Scripts also lock and place people who are switched off, often right before npc_on (MAIN.EXE 0x43084, 0x4315e).
    /// Without the lock they would start to stroll around in the middle of the scene.
    /// </summary>
    public void ReceiveWhileOff(INpcEvent e)
    {
        switch (e)
        {
            case NpcLockEvent: _isLocked = true; break;
            case NpcUnlockEvent: _isLocked = false; break;
            case NpcTurnEvent turn: _state.NpcMoveState.Direction = turn.Direction; break;
            case NpcJumpEvent jump: JumpTo(jump); break;
        }
    }

    void OnChangeMovement(ChangeNpcMovementEvent e)
    {
        _state.MovementType = e.Mode;
        _schedule = null;
        _lastSlot = -1;
    }

    void OnChangeIcon(ChangeNpcSpriteEvent e)
    {
        _state.SpriteOrGroup = e.SpriteOrGroup;
        _sprite.Id = e.SpriteOrGroup;
    }

    void Update()
    {
        // TODO: Fix this hacky solution to the issue where
        // a component gets removed from the exchange, but it
        // was already in the dispatch list for an event in progress.
        if (Exchange == null) 
            return;

        // #90: a scripted NpcMove (OnMove) sets a relative target the NPC should walk to (e.g.
        // Christine approaching the party in the Toronto intro). The per-tick movement-type AI -
        // especially MovementStationary, which re-targets the NPC to its OWN tile every tick - would
        // clobber that target before Movement2D acts on it, so the NPC never moved unless the script
        // happened to NpcLock first. Suppress the AI while a scripted move is outstanding.
        if (_scriptedMovePending && _state.X == _targetX && _state.Y == _targetY)
            _scriptedMovePending = false;

        CheckTouch();

        if (_isLocked || _scriptedMovePending)
        {
            _lastSlot = -1; // Continue from the new place afterwards
        }
        else
        {
            switch (_state.MovementType)
            {
                case NpcMovement.Waypoints:
                case NpcMovement.Waypoints2:
                    UpdateSchedule();
                    return;
                case NpcMovement.RandomWander:
                    UpdateWandering();
                    return;
                case NpcMovement.ChaseParty:
                    MovementChaseParty();
                    break;
                default:
                    MovementStationary();
                    CheckMonsterContact(); // Monsters that stand still attack too
                    break;
            }
        }

        if (Movement2D.Update(_state,
                _moveSettings,
                _scriptedMovePending ? null : Resolve<ICollisionManager>(), // npc_move ignores walls in the original
                (_targetX - _state.X, _targetY - _state.Y),
                _getDesiredDirectionDelegate,
                _onTileEnteredDelegate))
        {
            SyncSprite();
        }
    }

    void SyncSprite()
    {
        var pos = new Vector2(
            _state.PixelX / _moveSettings.TileWidth,
            _state.PixelY / _moveSettings.TileHeight);

        if (_isLarge)
            pos += LargeTileOffset;

        _sprite.TilePosition = new Vector3(pos.X, pos.Y, _moveSettings.GetDepth(pos.Y));
        _sprite.Frame = _moveSettings.GetSpriteFrame(_state, _getSitMode);
    }

    readonly Func<int, int, SitMode> _getSitMode; // Provided by NpcManager2D (map tile sit flags)
    static readonly Func<int, int, SitMode> GetSitModeDelegate = (_, _) => SitMode.None; // fallback when no map context
    void OnTurn(NpcTurnEvent e)
    {
        _state.NpcMoveState.Direction = e.Direction;
        SyncSprite();
    }

    void OnMove(NpcMoveEvent e)
    {
        // Continue from the previous scripted target if that move hasn't quite finished yet, so no
        // step gets lost when the script issues them back-to-back.
        int fromX = _scriptedMovePending ? _targetX : _state.X;
        int fromY = _scriptedMovePending ? _targetY : _state.Y;
        SetTarget(fromX + e.X, fromY + e.Y);

        // Face the new direction at once: "npc_move; update 4" leaves exactly enough ticks for the
        // step itself, a separate turning tick would make the NPC fall behind the script.
        if (!_state.HasTarget)
        {
            if (e.X > 0) _state.FacingDirection = Direction.East;
            else if (e.X < 0) _state.FacingDirection = Direction.West;
            else if (e.Y > 0) _state.FacingDirection = Direction.South;
            else if (e.Y < 0) _state.FacingDirection = Direction.North;
        }

        _scriptedMovePending = true; // #90: hold off the movement-type AI until this move completes
    }

    void OnJump(NpcJumpEvent e)
    {
        JumpTo(e);
        SyncSprite();
    }

    void JumpTo(NpcJumpEvent e)
    {
        _state.X = (ushort)(e.X ?? _state.X);
        _state.Y = (ushort)(e.Y ?? _state.Y);
        _state.PixelX = _state.X * _tileSize.X;
        _state.PixelY = _state.Y * _tileSize.Y;

        // Cancel any step in progress (as the original npc_jump does), otherwise the NPC slides
        // back to the tile it was walking to before the jump.
        _lastSlot = -1;
        _state.HasTarget = false;
        _state.MoveToX = _state.X;
        _state.MoveToY = _state.Y;
        _scriptedMovePending = false;
        SetTarget(_state.X, _state.Y);
    }

    protected override void Subscribed()
    {
        _moveSettings ??= new MovementSettings(_isLarge ? LargeSpriteAnimations.Frames : SmallSpriteAnimations.Frames)
        {
            TicksPerFrame = ReadVar(V.Game.NpcMovement.TicksPerFrame),
            TicksPerTile = ReadVar(V.Game.NpcMovement.TicksPerTile)
        };

        SyncSprite();
        _sceneObjects.Add(_sprite);
    }

    // The sprite lives in the scene rather than below this component, so it has to be taken out by
    // hand when the NPC gets switched off - otherwise it would stay on screen as a lifeless figure.
    protected override void Unsubscribed() => _sceneObjects.Remove(_sprite);

    public bool CanTalk => 
        _state.Id.Type is AssetType.NpcSheet or AssetType.MapTextIndex 
        || _state.EventIndex != EventNode.UnusedEventId;

    void OnRightClick(ShowMapMenuEvent e)
    {
        if (!CanTalk)
            return;

        var window = Resolve<IGameWindow>();
        var camera = Resolve<ICameraProvider>().Camera;
        var tf = Resolve<ITextFormatter>();

        var normPosition = camera.ProjectWorldToNorm(_sprite.Position);
        var uiPosition = window.NormToUi(normPosition.X, normPosition.Y);

        // TODO: NPC type check.
        IText S(TextId textId) => tf.NoWrap().Center().Format(textId);
        var heading = S(Base.SystemText.MapPopup_Person);

        var options = new List<ContextMenuOption>();
        if (_state.Type == NpcType.Npc)
        {
            var talkEvent = BuildInteractionEvent();
            if (talkEvent != null)
            {
                if (ReadVar(V.Game.Ui.ContextMenuReachLimit) && TryResolve<IParty>()?.Leader?.GetPosition() is { } party)
                {
                    var checkedEvent = TalkRange.Check(talkEvent, new Vector2(party.X, party.Y), new Vector2(_state.X, _state.Y), tf);
                    talkEvent = checkedEvent != talkEvent && ReadVar(V.Game.Ui.WalkToUse)
                        ? new WalkToActionEvent(talkEvent, () => new Vector2(_state.X, _state.Y), InteractionReach.Talk)
                        : checkedEvent;
                }

                options.Add(new ContextMenuOption(
                    S(Base.SystemText.MapPopup_TalkTo),
                    talkEvent,
                    ContextMenuGroup.Actions));
            }
        }

        options.Add(new ContextMenuOption(
            S(Base.SystemText.MapPopup_MainMenu),
            new PushSceneEvent(SceneId.MainMenu),
            ContextMenuGroup.System
        ));

        Raise(new ContextMenuEvent(uiPosition, heading, options));
        e.Propagating = false;
    }

    IEvent BuildInteractionEvent()
    {
        if (_state.EventIndex != EventNode.UnusedEventId)
            return new TriggerChainEvent(
                _state.EventSet,
                _state.EventIndex,
                new EventSource(_state.Id, TriggerType.TalkTo));

        if (_state.Id.Type == AssetType.NpcSheet)
            return new StartDialogueEvent(_state.Id);

        if (_state.Id.Type == AssetType.MapTextIndex)
            return new TextEvent((ushort)_state.Id.Id, TextLocation.NoPortrait, SheetId.None);

        // Party-companion NPC (Drirr, Sira, …): its id IS the recruitment EventSet — talking
        // runs it from entry 0 (`action StartDialogue` → the join/leave flow).
        if (_state.Id.Type == AssetType.EventSet)
        {
            var set = Resolve<UAlbion.Formats.IAssetManager>().LoadEventSet((EventSetId)_state.Id);
            if (set != null && set.Events.Count > 0)
                return new TriggerChainEvent(set, 0, new EventSource(_state.Id, TriggerType.TalkTo));
        }

        return null;
    }

    void SetTarget(int x, int y)
    {
        if (_targetX == x && _targetY == y)
            return;

        GameTrace.Log.SetNpcMoveTarget(_npcNumber, x, y);
        _targetX = x;
        _targetY = y;
    }

    // One tile per section of the day. Position and time are coupled, see NpcSchedule.
    void UpdateSchedule()
    {
        var (slot, fraction) = NpcSchedule.GetSlot(Resolve<IGameState>());
        _schedule ??= new NpcSchedule(_mapData, _state.MovementType == NpcMovement.Waypoints2, Resolve<IMapManager>().Current.MapData);
        if (slot != _lastSlot)
        {
            _isOnMap = _schedule.TryGetStep(slot, out var from, out var to);
            _lastSlot = slot;
            StartStep(from.X, from.Y, to.X, to.Y);
        }

        MoveAlongStep(_isOnMap ? fraction : 0);
    }

    // Walk straight ahead for one to seven tiles, then (or when something is in the way) choose a new direction.
    void UpdateWandering()
    {
        var (slot, fraction) = NpcSchedule.GetSlot(Resolve<IGameState>());
        if (slot != _lastSlot)
        {
            // Start at the end of the previous step
            int x = _lastSlot == -1 ? _state.X : _stepToX;
            int y = _lastSlot == -1 ? _state.Y : _stepToY;
            _lastSlot = slot;

            if (_wanderSteps <= 0 || !CanWander(x, y, _wanderDirection))
            {
                var random = Resolve<IRandom>();
                _wanderDirection = (_wanderDirection + WanderTurns[random.Generate(WanderTurns.Length)]) % WanderDirections.Length;
                _wanderSteps = random.Generate(7) + 1;
            }

            var (dx, dy) = CanWander(x, y, _wanderDirection) ? WanderDirections[_wanderDirection] : (0, 0);
            _wanderSteps--;
            StartStep(x, y, x + dx, y + dy);
        }

        MoveAlongStep(fraction);
    }

    bool CanWander(int x, int y, int direction)
    {
        var (dx, dy) = WanderDirections[direction];
        int toX = x + dx;
        int toY = y + dy;
        var detector = _state.NoClip ? null : TryResolve<ICollisionManager>();
        if (detector != null)
        {
            if (detector.IsOccupied(x, y, toX, toY))
                return false;

            // Don't cut corners
            if (dx != 0 && dy != 0 && (detector.IsOccupied(x, y, toX, y) || detector.IsOccupied(x, y, x, toY)))
                return false;
        }

        // Don't walk into each other or into the party
        var game = Resolve<IGameState>();
        for (int i = 0; i < game.Npcs.Count; i++)
        {
            var other = game.Npcs[i];
            if (other == null || other == _state || other.Id.IsNone || game.IsNpcDisabled(MapId.None, (byte)i))
                continue;

            if (other.X == toX && other.Y == toY || other.MoveToX == toX && other.MoveToY == toY)
                return false;
        }

        var leader = TryResolve<IParty>()?.Leader?.GetPosition();
        return leader == null || (int)leader.Value.X != toX || (int)leader.Value.Y != toY;
    }

    void StartStep(int fromX, int fromY, int toX, int toY)
    {
        (_stepFromX, _stepFromY, _stepToX, _stepToY) = (fromX, fromY, toX, toY);
        _state.HasTarget = false;
        _state.MoveToX = (ushort)toX;
        _state.MoveToY = (ushort)toY;
        SetTarget(toX, toY);

        // Diagonal steps are drawn as north / south (table at 0x134c16)
        if (toY < fromY) _state.FacingDirection = Direction.North;
        else if (toY > fromY) _state.FacingDirection = Direction.South;
        else if (toX < fromX) _state.FacingDirection = Direction.West;
        else if (toX > fromX) _state.FacingDirection = Direction.East;
    }

    void MoveAlongStep(float fraction)
    {
        float x = ApiUtil.Lerp(_stepFromX, _stepToX, fraction);
        float y = ApiUtil.Lerp(_stepFromY, _stepToY, fraction);
        if (_stepFromX != _stepToX || _stepFromY != _stepToY)
            _state.MovementTick++;

        _state.PixelX = x * _moveSettings.TileWidth;
        _state.PixelY = y * _moveSettings.TileHeight;
        var tileX = (ushort)MathF.Round(x);
        var tileY = (ushort)MathF.Round(y);
        if (tileX != _state.X || tileY != _state.Y)
        {
            _state.X = tileX;
            _state.Y = tileY;
            if (tileX != 0 || tileY != 0)
                _onTileEnteredDelegate(tileX, tileY);
        }

        SyncSprite();
    }

    void MovementStationary() => SetTarget(_state.X, _state.Y);

    bool _inContactCombat;
    bool _contactTriggered;
    bool _wasTouching;

    /// <summary>People and things that share a tile with the leader of the party, see <see cref="NpcTouch"/></summary>
    void CheckTouch()
    {
        if (NpcTouch.GetEvent(_state) is not { } touch || (TryResolve<IEventManager>()?.IsScriptRunning ?? false))
            return;

        if (TryResolve<IParty>()?.Leader?.GetPosition() is not { } leader)
            return;

        bool isTouching = (int)leader.X == _state.X && (int)leader.Y == _state.Y;
        bool isNew = isTouching && !_wasTouching;
        _wasTouching = isTouching;
        if (isNew)
            Raise(touch);
    }

    /// <summary>
    /// "Attack!" has to be clicked away before the fight begins (MAIN.EXE 0x423be)
    /// </summary>
    async UAlbion.Api.Eventing.AlbionTask StartFight()
    {
        var formatter = Resolve<UAlbion.Game.Text.ITextFormatter>();
        await RaiseA(new UAlbion.Game.Events.ShowMessageWindowEvent(formatter.Format(Base.SystemText.Misc_Attack)));
        if (!IsSubscribed) // The map has been left in the meantime
            return;

        Raise(new UAlbion.Formats.MapEvents.EncounterEvent(
            (UAlbion.Formats.Ids.MonsterGroupId)_state.Id,
            UAlbion.Formats.Ids.CombatBackgroundId.None));
    }

    /// <summary>
    /// A MONSTER group on the same or a neighbouring tile (not diagonally, distance of one tile, MAIN.EXE 0x4232e), without a
    /// wall between them (0x4239b), starts combat (victory removes it via npc_off). In the original that
    /// doesn't depend on how the monsters move (MAIN.EXE 0x3feef and 0x41360 call 0x42237 for everybody on the map).
    /// </summary>
    bool CheckMonsterContact()
    {
        if (_state.Id.Type != AssetType.MonsterGroup
            || (TryResolve<IEventManager>()?.IsScriptRunning ?? false)
            || TryResolve<IParty>()?.Leader?.GetPosition() is not { } pos)
        {
            return false;
        }

        int dx = System.Math.Abs((int)pos.X - _state.X);
        int dy = System.Math.Abs((int)pos.Y - _state.Y);
        if (System.Math.Max(dx, dy) > 1)
        {
            _contactTriggered = false;
            return false;
        }

        if (dx + dy > 1 || _inContactCombat || _contactTriggered)
            return false;

        var detector = _state.NoClip ? null : TryResolve<ICollisionManager>();
        if (dx + dy == 1 && detector != null && detector.IsOccupied(_state.X, _state.Y, (int)pos.X, (int)pos.Y))
            return false;

        _inContactCombat = true;
        _ = StartFight();
        return true;
    }

    void MovementChaseParty()
    {
        // Chasers stand still during cutscenes (script freeze flag in the original, fcn.00041fbb)
        if (TryResolve<IEventManager>()?.IsScriptRunning ?? false)
        {
            SetTarget(_state.X, _state.Y);
            return;
        }

        var party = Resolve<IParty>();
        var pos = party.Leader.GetPosition();

        // Everybody who isn't a monster: see CheckTouch.
        if (CheckMonsterContact())
            return;

        // Re-aim after every completed step. This used to wait until the NPC reached the party's
        // OLD position, so a chaser (e.g. Rainer on the Toronto) walked past the party forever.
        if (_state.HasTarget)
            return;

        // Detection range, RE 5D (fcn.00041fbb): on 2D dungeon/wilderness maps a chaser
        // loses the party beyond round(sqrt(dx²+dy²)) > 10 tiles — 10 EUCLIDEAN; on
        // city/interior maps (RestMode 0/3) detection is unlimited. Scripted human
        // chasers (intro fetch sequences etc) always pursue.
        int dx = (int)pos.X - _state.X;
        int dy = (int)pos.Y - _state.Y;
        if (_state.Id.Type == AssetType.MonsterGroup)
        {
            var restMode = TryResolve<IMapManager>()?.Current?.MapData?.RestMode;
            bool limited = restMode is UAlbion.Formats.Assets.Maps.RestMode.RestEightHours
                                    or UAlbion.Formats.Assets.Maps.RestMode.RestUntilDawn;
            if (limited && Math.Round(Math.Sqrt(dx * dx + dy * dy)) > 10)
            {
                // Lost the party — stop where we are (the original drops to wander).
                SetTarget(_state.X, _state.Y);
                return;
            }
        }

        SetTarget((int)pos.X, (int)pos.Y);
    }
}
