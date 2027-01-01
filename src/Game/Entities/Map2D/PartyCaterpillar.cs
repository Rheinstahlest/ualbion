using System;
using System.Collections.Generic;
using System.Numerics;
using UAlbion.Api.Eventing;
using UAlbion.Formats;
using UAlbion.Formats.Assets.Maps;
using UAlbion.Formats.Assets.Save;
using UAlbion.Formats.ScriptEvents;
using UAlbion.Game.Events;
using UAlbion.Game.Settings;
using UAlbion.Game.State;

namespace UAlbion.Game.Entities.Map2D;

public class PartyCaterpillar : ServiceComponent<IMovement>, IMovement
{
    readonly MovementSettings _settings;
    readonly PlayerMovementState _state;

    readonly (Vector3, int)[] _trail; // Positions (tile coordinates) and frame numbers.
    readonly (int, bool)[] _playerOffsets = new (int, bool)[SavedGame.MaxPartySize]; // int = trail offset, bool = isMoving
    readonly LogicalMap2D _logicalMap;
    readonly Queue<(int X, int Y)> _scriptedSteps = new(); // party_move steps from a cutscene script
    Vector2 _direction;
    bool _overloadNotified;
    int _trailOffset;
    int TrailLength => SavedGame.MaxPartySize * _settings.MaxTrailDistance; // Number of past positions to store

    public PartyCaterpillar(Vector2 initialPosition, Direction initialDirection, MovementSettings settings, LogicalMap2D logicalMap)
    {
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _logicalMap = logicalMap ?? throw new ArgumentNullException(nameof(logicalMap));

        _state = new PlayerMovementState
        {
            X = (ushort)initialPosition.X,
            Y = (ushort)initialPosition.Y,
            FacingDirection = initialDirection,
            MovementTick = settings.TicksPerFrame // At first they stand on both feet
        };

        _trail = new (Vector3, int)[TrailLength];
        _trailOffset = _trail.Length - 1;
        for (int i = 0; i < _playerOffsets.Length; i++)
            _playerOffsets[i] = (_trailOffset - i * _settings.MinTrailDistance, false);

        var offset = initialDirection switch
        {
            Direction.West => new Vector2(1.0f, 0.0f),
            Direction.East => new Vector2(-1.0f, 0.0f),
            Direction.North => new Vector2(0.0f, -1.0f),
            Direction.South => new Vector2(0.0f, 1.0f),
            _ => Vector2.Zero
        } / _settings.TicksPerTile;

        for (int i = 0; i < _trail.Length; i++)
        {
            var position = initialPosition + offset * i;
            _trail[_trailOffset - i] = (To3D(position), settings.GetSpriteFrame(_state, GetSitMode));
        }

        var oldTicksPerTile = _settings.TicksPerTile;
        var oldTicksPerFrame = _settings.TicksPerFrame;

        After<DebugFlagEvent>(_ =>
        {
            var debugFlags = ReadVar(V.User.Debug.DebugFlags);
            if ((debugFlags & DebugFlags.FastMovement) != 0)
            {
                _settings.TicksPerTile = (oldTicksPerTile + 3) / 4;
                _settings.TicksPerFrame = (oldTicksPerFrame + 3) / 4;
            }
            else
            {
                _settings.TicksPerTile = oldTicksPerTile;
                _settings.TicksPerFrame = oldTicksPerFrame;
            }

        });

        On<FastClockEvent>(_ => Update());
        On<PartyMoveEvent>(OnPartyMove);
        On<PartyJumpEvent>(e =>
        {
            _scriptedSteps.Clear();
            var position = new Vector2(e.X, e.Y);
            _state.X = (ushort)e.X;
            _state.Y = (ushort)e.Y;

            // MAP-03: clear any in-flight step, else a same-map teleport landing mid-walk lerps
            // from the new tile toward the STALE target and slides onto the wrong tile (firing
            // PlayerEnteredTile there). Snap solidly to the destination.
            _state.HasTarget = false;
            _state.MoveToX = (ushort)e.X;
            _state.MoveToY = (ushort)e.Y;
            _state.PixelX = _settings.TileWidth * e.X;
            _state.PixelY = _settings.TileHeight * e.Y;

            if (TryResolve<IEventManager>()?.IsScriptRunning == true)
            {
                for (int i = 0; i < _trail.Length; i++)
                    _trail[i] = (To3D(position), _settings.GetSpriteFrame(_state, GetSitMode));
            }
            else ResetTrail(position);
        });

        On<PartyTurnEvent>(e =>
        {
            var (position3d, _) = _trail[_trailOffset];
            var position = new Vector2(position3d.X, position3d.Y);
            _state.FacingDirection = e.Direction;
            if (_isTrailFresh && e.Direction != Direction.Unchanged)
                ResetTrail(position);
            else
                MoveLeader(position);
        });

        On<NoClipEvent>(_ =>
        {
            _state.NoClip = !_state.NoClip;
            Info($"Clipping {(_state.NoClip ? "off" : "on")}");
        });
    }

    bool _isTrailFresh; // Nobody has moved since the party has arrived

    // After arriving on a map the members stand close behind each other, like in the original: one pixel for every step of the trail
    void ResetTrail(Vector2 position)
    {
        var behind = _state.FacingDirection switch
        {
            Direction.West => new Vector2(1, 0),
            Direction.East => new Vector2(-1, 0),
            Direction.North => new Vector2(0, 1),
            Direction.South => new Vector2(0, -1),
            _ => Vector2.Zero
        } / _settings.TileWidth;

        int frame = _settings.GetSpriteFrame(_state, GetSitMode);
        int frameBehind = _settings.GetSpriteFrame(_state, (_, _) => SitMode.None);
        _trailOffset = _trail.Length - 1;
        for (int i = 0; i < _trail.Length; i++)
            _trail[_trailOffset - i] = (To3D(position + behind * i), i == 0 ? frame : frameBehind);

        for (int i = 0; i < _playerOffsets.Length; i++)
            _playerOffsets[i] = (_trailOffset - i * _settings.MinTrailDistance, false);

        _isTrailFresh = true;
    }

    int OffsetAge(int offset) => offset > _trailOffset ? _trailOffset - (offset - _trail.Length) : _trailOffset - offset;

    // Keyboard, mouse and cutscene scripts all raise PartyMoveEvent. While a script is running the
    // original (MAIN.EXE) discards player input, and its own party_move always moves the party.
    void OnPartyMove(PartyMoveEvent e)
    {
        var events = TryResolve<IEventManager>();
        if (events is { IsScriptRunning: true })
        {
            if (events.IsRaisingScriptEvent)
                _scriptedSteps.Enqueue((e.X, e.Y));
            return;
        }

        _direction += new Vector2(e.X, e.Y);
    }

    // As in the original (0x6aa0b): face the new direction at once and take the step without
    // a separate turning tick, collision test or tile trigger.
    void BeginScriptedStep(int dx, int dy)
    {
        if (dx == 0 && dy == 0)
            return;

        _state.FacingDirection =
            dx > 0 ? Direction.East :
            dx < 0 ? Direction.West :
            dy > 0 ? Direction.South : Direction.North;

        _state.MoveToX = (ushort)(_state.X + dx);
        _state.MoveToY = (ushort)(_state.Y + dy);
        _state.StartTick = _state.MovementTick;
        _state.HasTarget = true;
    }

    void Update()
    {
        if (_scriptedSteps.Count > 0)
        {
            _direction = Vector2.Zero;
            if (!_state.HasTarget)
            {
                var (dx, dy) = _scriptedSteps.Dequeue();
                BeginScriptedStep(dx, dy);
            }
        }

        // #47: an over-encumbered party can't move (the original halts movement + warns). Allow
        // turning/standing; only block an actual step. Drop items via the inventory to recover.
        if (_direction != Vector2.Zero)
        {
            var overloaded = State.Player.PartyEncumbrance.FirstOverloaded(TryResolve<IParty>());
            if (overloaded != null)
            {
                if (!_overloadNotified) { ShowOverloadWarning(overloaded); _overloadNotified = true; }
                _direction = Vector2.Zero;
                MoveFollowers();
                return;
            }
        }
        _overloadNotified = false;

        var detector = Resolve<ICollisionManager>();
        if (Movement2D.Update(_state,
                _settings,
                detector,
                (int)_direction.X,
                (int)_direction.Y,
                OnEnteredTile))
        {
            MoveLeader(new Vector2(
                _state.PixelX / _settings.TileWidth,
                _state.PixelY / _settings.TileHeight));
        }

        _direction = Vector2.Zero;
        MoveFollowers();
    }

    void OnEnteredTile(int x, int y) => Raise(new PlayerEnteredTileEvent(x, y));

    void ShowOverloadWarning(IPlayer member)
    {
        Raise(new SetContextEvent(UAlbion.Game.Text.ContextType.Subject, member.Id));
        var tf = TryResolve<UAlbion.Game.Text.ITextFormatter>();
        if (tf != null)
            Raise(new DescriptionTextEvent(tf.Format(UAlbion.Base.SystemText.Misc_XIsCarryingTooMuch)));
    }

    SitMode GetSitMode(int x, int y)
    {
        var underlay = _logicalMap.GetUnderlay(x, y)?.SitMode ?? 0;
        var overlay = _logicalMap.GetOverlay(x, y)?.SitMode ?? 0;
        return overlay == 0 ? underlay : overlay;
    }

    void MoveLeader(Vector2 position)
    {
        _isTrailFresh = false;
        _trailOffset++;
        if (_trailOffset >= _trail.Length)
            _trailOffset = 0;

        _trail[_trailOffset] = (To3D(position), _settings.GetSpriteFrame(_state, GetSitMode));
        _playerOffsets[0] = (_trailOffset, true);
    }

    void MoveFollowers()
    {
        for (int i = 1; i < _playerOffsets.Length; i++)
        {
            int predecessorAge = OffsetAge(_playerOffsets[i - 1].Item1);
            int myAge = OffsetAge(_playerOffsets[i].Item1);

            if (_playerOffsets[i].Item2 || myAge - predecessorAge > _settings.MaxTrailDistance)
            {
                int newOffset = _playerOffsets[i].Item1 + 1;
                if (newOffset >= _trail.Length)
                    newOffset = 0;

                bool keepMoving = (OffsetAge(newOffset) - predecessorAge) > _settings.MinTrailDistance;
                _playerOffsets[i] = (newOffset, keepMoving);
            }
        }
    }

    public (Vector3, int) GetPositionHistory(int followerIndex)
        => followerIndex >= _playerOffsets.Length
            ? (Vector3.Zero, 0)
            : _trail[_playerOffsets[followerIndex].Item1];

    Vector3 To3D(Vector2 position) => new(position, _settings.GetDepth(position.Y));
}