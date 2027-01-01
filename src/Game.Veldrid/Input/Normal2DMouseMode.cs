using System.Collections.Generic;
using System.Numerics;
using Veldrid.Sdl2;
using UAlbion.Core.Visual;
using UAlbion.Formats.Assets.Maps;
using UAlbion.Formats.Ids;
using UAlbion.Formats.ScriptEvents;
using UAlbion.Game.Gui;
using UAlbion.Game.Gui.Controls;
using UAlbion.Game.Input;
using UAlbion.Game.State;
using UAlbion.Game.State.Player;
using UAlbion.Game.Entities;
using UAlbion.Game.Entities.Map2D;
using UAlbion.Api.Eventing;
using UAlbion.Core;
using UAlbion.Core.Events;
using UAlbion.Core.Veldrid.Events;
using UAlbion.Game.Events;

namespace UAlbion.Game.Veldrid.Input;

public class Normal2DMouseMode : Component
{
    readonly List<Selection> _hits = [];
    readonly UiMouseMoveEvent _moveEvent = new(0, 0);
    readonly UiScrollEvent _scrollEvent = new(0);
    readonly UiLeftClickEvent _leftClickEvent = new();
    readonly UiRightClickEvent _rightClickEvent = new();
    readonly UiLeftReleaseEvent _leftReleaseEvent = new();
    readonly UiRightReleaseEvent _rightReleaseEvent = new();

    Vector2 _lastPosition;

    // Cursors for the nine directions around the party, like in the original (MAIN.EXE 0x141df, table 0x134cf4)
    static readonly Base.CoreGfx[] Cursors =
    [
        Base.CoreGfx.Cursor2dUpLeft,   Base.CoreGfx.Cursor2dUp,     Base.CoreGfx.Cursor2dUpRight,
        Base.CoreGfx.Cursor2dLeft,     Base.CoreGfx.CursorSelected, Base.CoreGfx.Cursor2dRight,
        Base.CoreGfx.Cursor2dDownLeft, Base.CoreGfx.Cursor2dDown,   Base.CoreGfx.Cursor2dDownRight
    ];

    bool _isDirectionShown;
    const float ClickSeconds = 0.2f; // A shorter click sends the party to the tile, a longer one walks in the direction
    float _pressedSeconds;
    Vector2? _pressedTile; // Only if click-to-walk is on
    bool _isWalking; // While the left button is held the party walks in the direction of the mouse

    public Normal2DMouseMode()
    {
        On<MouseInputEvent>(OnInput);
        On<FastClockEvent>(_ => Walk());
        On<EngineUpdateEvent>(e => _pressedSeconds += e.DeltaSeconds);
    }

    protected override void Subscribed()
    {
        _isDirectionShown = false;
        _isWalking = false;
        _pressedTile = null;
        Raise(new SetCursorEvent(Base.CoreGfx.Cursor));
    }

    void Walk()
    {
        if (!_isWalking || _pressedTile.HasValue && _pressedSeconds < ClickSeconds)
            return;

        if (!CanWalk() || GetDirection(_lastPosition) is not { } direction)
        {
            _isWalking = false;
            return;
        }

        ShowDirection(direction, false);
        if (direction != (0, 0))
            Raise(new PartyMoveEvent(direction.X, direction.Y));
    }

    bool CanWalk() =>
        TryResolve<IEventManager>() is not { Contexts.Count: > 0 } // Scenes ignore the player
        && (TryResolve<IInventoryManager>()?.ItemInHand.Item.IsNone ?? true);

    /// <summary>Is the mouse on the map, not on the status bar or a window?</summary>
    bool IsOverMap()
    {
        bool result = false;
        foreach (var hit in _hits)
        {
            if (hit.Target is ContextMenu) // Covers the whole window, but only does something while it is open
                continue;
            if (hit.Target is IUiElement or ISelectionBlocker)
                return false;
            result |= hit.Target is MapTileHit;
        }
        return result;
    }

    /// <summary>The direction from the party to the mouse, (0, 0) if the mouse is on the party leader</summary>
    (int X, int Y)? GetDirection(Vector2 mousePosition)
    {
        if (TryResolve<IMapManager>()?.Current is not { MapType: MapType.TwoD or MapType.TwoDOutdoors } map)
            return null;
        if (TryResolve<IParty>()?.Leader is not { } leader || TryResolve<ICameraProvider>()?.Camera is not { } camera)
            return null;

        var window = Resolve<IGameWindow>();
        var position = leader.GetPosition(); // The tile where the leader is standing
        var tile = new Vector2(map.TileSize.X, map.TileSize.Y);
        var size = map.MapType == MapType.TwoDOutdoors ? new Vector2(16, 32) : new Vector2(32, 48);
        var middle = new Vector2(position.X + 0.5f, position.Y + 1) * tile;

        Vector2 ToPixel(float x, float y)
        {
            var norm = camera.ProjectWorldToNorm(new Vector3(x, y, 0));
            return window.NormToPixel(new Vector2(norm.X, norm.Y));
        }

        var a = ToPixel(middle.X - size.X / 2, middle.Y - size.Y);
        var b = ToPixel(middle.X + size.X / 2, middle.Y);
        var (min, max) = (Vector2.Min(a, b), Vector2.Max(a, b));

        // At the edge of the map the leader is at the edge of the window: some pixels have to remain for the arrows
        var edge = window.UiToNormRelative(4, 4) * new Vector2(window.PixelWidth, window.PixelHeight) / 2;
        edge = Vector2.Abs(edge);
        min = Vector2.Max(min, edge);
        max = Vector2.Min(max, new Vector2(window.PixelWidth, window.PixelHeight) - edge);

        return (
            mousePosition.X < min.X ? -1 : mousePosition.X >= max.X ? 1 : 0,
            mousePosition.Y < min.Y ? -1 : mousePosition.Y >= max.Y ? 1 : 0);
    }

    void ShowDirection((int X, int Y) direction, bool isClickable)
    {
        _isDirectionShown = true;
        SpriteId cursor = Cursors[(direction.Y + 1) * 3 + direction.X + 1];
        if (ReadVar(V.Game.Ui.ShowClickable))
        {
            if (isClickable)
                cursor = Base.CoreGfx.CursorSelected;
            else if (direction == (0, 0)) // Golden would mean that there is something to do
                cursor = Base.CoreGfx.Cursor;
        }

        if (Resolve<ICursorManager>().CursorId != cursor)
            Raise(new SetCursorEvent(cursor));
    }

    Vector2? GetTile()
    {
        foreach (var hit in _hits)
            if (hit.Target is MapTileHit tile)
                return tile.Tile;
        return null;
    }

    bool IsClickable()
    {
        foreach (var hit in _hits)
            if (hit.Target is SelectionHandler2D { IsActionAvailable: true } or Npc2D { CanTalk: true })
                return true;
        return false;
    }

    void HideDirection()
    {
        if (!_isDirectionShown)
            return;

        _isDirectionShown = false;

        // If something else (e.g. a text) has already set another cursor then leave it alone
        if (System.Array.IndexOf(Cursors, (Base.CoreGfx)Resolve<ICursorManager>().CursorId.Id) >= 0)
            Raise(new SetCursorEvent(Base.CoreGfx.Cursor));
    }

    void OnInput(MouseInputEvent e)
    {
        _hits.Clear();
        Resolve<ISelectionManager>()?.CastRayFromScreenSpace(_hits, e.MousePosition, false, true);

        bool isOverMap = IsOverMap() && CanWalk();
        if (isOverMap && GetDirection(e.MousePosition) is { } direction)
        {
            ShowDirection(direction, !_isWalking && IsClickable());
            if (e.CheckMouse(MouseButton.Left, true))
            {
                _isWalking = true;
                _pressedSeconds = 0;
                _pressedTile = ReadVar(V.Game.Ui.ClickToWalk) ? GetTile() : null;
            }
        }
        else if (!_isWalking)
            HideDirection();

        if (e.CheckMouse(MouseButton.Left, false))
        {
            if (_isWalking && _pressedTile is { } tile && _pressedSeconds < ClickSeconds)
                Raise(new PartyGotoEvent((int)tile.X, (int)tile.Y));

            _isWalking = false;
            _pressedTile = null;
        }

        // Clicks are targeted, releases are broadcast. e.g. if you click and drag a slider and move outside
        // its hover area, then it should switch to "ClickedBlurred". If you then release the button while
        // still outside its hover area and releases were broadcast, it would never receive the release and
        // it wouldn't be able to transition back to Normal
        if (_hits.Count > 0)
        {
            if (e.CheckMouse(MouseButton.Right, true))
                Distribute(_rightClickEvent, _hits, x => x.Target as IComponent);

            if (e.CheckMouse(MouseButton.Left, true))
                Distribute(_leftClickEvent, _hits, x => x.Target as IComponent);

            if ((int)e.WheelDelta.Y != 0)
            {
                _scrollEvent.Delta = (int)e.WheelDelta.Y;
                Distribute(_scrollEvent, _hits, x => x.Target as IComponent);
            }
        }

        if (e.CheckMouse(MouseButton.Left, false))
            Raise(_leftReleaseEvent);

        if (e.CheckMouse(MouseButton.Right, false))
            Raise(_rightReleaseEvent);

        if (_lastPosition != e.MousePosition)
        {
            _lastPosition = e.MousePosition;
            var window = Resolve<IGameWindow>();
            var uiPosition = window.NormToUi(window.PixelToNorm(e.MousePosition));
            _moveEvent.X = (int)uiPosition.X;
            _moveEvent.Y = (int)uiPosition.Y;
            Raise(_moveEvent);
        }
    }
}
