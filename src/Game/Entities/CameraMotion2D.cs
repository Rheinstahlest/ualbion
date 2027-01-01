using System;
using System.Linq;
using System.Numerics;
using UAlbion.Api;
using UAlbion.Api.Eventing;
using UAlbion.Core;
using UAlbion.Core.Events;
using UAlbion.Core.Visual;
using UAlbion.Formats.ScriptEvents;
using UAlbion.Game.State;

namespace UAlbion.Game.Entities;

public class CameraMotion2D : Component
{
    readonly ICamera _camera;
    Vector3 _position;
    Vector3 _velocity;
    bool _locked;
    float _zoom; // the last value of the setting that was passed on to the camera

    // Scripts give their camera positions in pixels of the original 360x192 view (MAIN.EXE 0x6b9ac, 0x6b94c)
    const float ScriptStepSeconds = 0.1f; // about the length of one "update"
    const float MaxSmoothStep = 16;       // longer moves are cuts to a different place
    static readonly Vector2 HalfView = new(196, 136); // from the top left corner to the point where the party stands
    bool _scriptRunning;
    Vector2 _scriptMove; // still to be done
    float _scriptMoveSeconds;

    readonly bool _stopAtEdges;

    public CameraMotion2D(ICamera camera, bool stopAtEdges = false)
    {
        _stopAtEdges = stopAtEdges;
        _camera = camera ?? throw new ArgumentNullException(nameof(camera));

        On<EngineUpdateEvent>(Update);
        On<BeginFrameEvent>(_ => _velocity = Vector3.Zero);
        On<CameraLockEvent>(_ => _locked = true);
        On<CameraUnlockEvent>(_ => _locked = false);
        // Map scripts (e.g. ShuttleCrashed_166) often camera_lock for a cutscene and then change
        // map without unlocking; the original engine resumes following the party on map load.
        On<Events.MapInitEvent>(_ => _locked = false);

        On<CameraJumpEvent>(e =>
        {
            var map = TryResolve<IMapManager>()?.Current;
            _scriptMove = Vector2.Zero;
            if (_scriptRunning && map?.MapData != null && (e.X >= map.MapData.Width || e.Y >= map.MapData.Height))
            {
                // Only the script command can point outside of the map: pixel position of the top left corner
                _position = new Vector3(e.X + HalfView.X, e.Y + HalfView.Y, map.BaseCameraHeight);
                UpdateCamera();
                return;
            }

            _position = map == null
                ? new Vector3(e.X, e.Y, e.Z ?? _camera.Position.Z)
                : _stopAtEdges ? PartyView(e.X, e.Y, map) : new Vector3(e.X * map.TileSize.X + 0.1f, e.Y * map.TileSize.Y + 0.1f, e.Z ?? map.BaseCameraHeight);

            UpdateCamera();
        });

        On<Events.CameraGlideEvent>(e =>
        {
            _locked = true;
            _scriptMove = new Vector2(e.X - _position.X, e.Y - _position.Y);
            _scriptMoveSeconds = Math.Max(0.001f, e.Seconds);
        });
        On<Events.ScriptRunningEvent>(e =>
        {
            _scriptRunning = e.IsRunning;
            if (!e.IsRunning)
                _locked = false; // The original always does this at the end of a script (MAIN.EXE 0x6a44a), some rely on it
        });
        On<UAlbion.Formats.ScriptEvents.PartyJumpEvent>(e =>
        {
            // In a script the camera always jumps with the party, even if it is locked (MAIN.EXE 0x131c8, 0x146cc)
            if (!_scriptRunning || TryResolve<IMapManager>()?.Current is not { } map)
                return;

            _scriptMove = Vector2.Zero;
            _position = PartyView(e.X, e.Y, map);
            UpdateCamera();
        });
        On<CameraMoveEvent>(e =>
        {
            if (_scriptRunning)
            {
                FinishScriptMove();
                var move = new Vector2(e.X, e.Y);
                if (Math.Abs(move.X) > MaxSmoothStep || Math.Abs(move.Y) > MaxSmoothStep)
                {
                    _position += new Vector3(move, 0);
                    UpdateCamera();
                }
                else
                {
                    _scriptMove = move;
                    _scriptMoveSeconds = ScriptStepSeconds;
                }
                return;
            }

            var map = TryResolve<IMapManager>()?.Current;
            if (map == null)
                _velocity += new Vector3(e.X, e.Y, e.Z ?? 0);
            else
                _velocity += new Vector3(e.X * map.TileSize.X, e.Y * map.TileSize.Y, e.Z ?? 0);
        });
    }

    /// <summary>
    /// Like in the original, the view stops at the edges of the map (MAIN.EXE 0x17cb9, 0x6c7d9). If the map is
    /// smaller than the window it is shown in the middle.
    /// </summary>
    void UpdateCamera()
    {
        var position = _position;
        var map = TryResolve<IMapManager>()?.Current;
        var window = TryResolve<IGameWindow>();
        if (_stopAtEdges && map?.MapData != null && window != null && _camera.Magnification > 0 && _camera.Viewport.X > 1)
        {
            var view = _camera.Viewport / _camera.Magnification;
            float statusBar = UiConstants.StatusBarExtents.Height * window.GuiScale * window.PartyBarScale / _camera.Magnification;
            position.X = Clamp(position.X, map.TileSize.X, map.MapData.Width * map.TileSize.X, view.X);
            position.Y = Clamp(position.Y, map.TileSize.Y, map.MapData.Height * map.TileSize.Y + statusBar, view.Y);
        }

        if (_camera.Position != position)
            _camera.Position = position;
    }

    // The first row and column of the map don't exist, the tiles are counted from 1
    static float Clamp(float centre, float from, float to, float viewSize)
    {
        float min = from + viewSize / 2;
        float max = to - viewSize / 2;
        return max < min ? (min + max) / 2 : Math.Clamp(centre, min, max);
    }

    // The position of the camera while the party stands on the tile, so that it doesn't have to glide there after a jump
    Vector3 PartyView(float x, float y, Entities.IMap map) => new(
        (x + ReadVar(V.Game.Visual.Camera2D.TileOffsetX)) * map.TileSize.X,
        (y + ReadVar(V.Game.Visual.Camera2D.TileOffsetY)) * map.TileSize.Y,
        map.BaseCameraHeight);

    void FinishScriptMove()
    {
        _position += new Vector3(_scriptMove, 0);
        _scriptMove = Vector2.Zero;
    }

    void ApplyZoomSetting()
    {
        // Only pass on changes, so that the zoom keys keep working
        var zoom = Math.Clamp(ReadVar(V.Game.Visual.Camera2D.Zoom), 1.0f, 8.0f);
        if (Math.Abs(zoom - _zoom) < 0.01f)
            return;

        _zoom = zoom;
        Raise(new CameraMagnificationEvent(zoom));
    }

    void Update(EngineUpdateEvent e)
    {
        ApplyZoomSetting();

        if (_scriptMove != Vector2.Zero)
        {
            // Spread the step over the time until the next one, so that the picture glides instead of jumping
            var step = _scriptMove * Math.Min(1.0f, e.DeltaSeconds / _scriptMoveSeconds);
            _scriptMove -= step;
            _scriptMoveSeconds = Math.Max(0.001f, _scriptMoveSeconds - e.DeltaSeconds);
            _position += new Vector3(step, 0);
        }

        var map = TryResolve<IMapManager>()?.Current;
        if (map == null)
            _locked = true;

        if (_locked)
        {
            _position += _velocity * e.DeltaSeconds;
        }
        else
        {
            var party = Resolve<IParty>();
            if (map == null || party == null || party.StatusBarOrder.Count == 0)
                return;

            var leader = party.Leader;
            if (leader == null)
                return;

            var tileOffset = new Vector3(
                ReadVar(V.Game.Visual.Camera2D.TileOffsetX),
                ReadVar(V.Game.Visual.Camera2D.TileOffsetY),
                0);

            var tilePosition = leader.GetPosition() + tileOffset;
            var posXyz = tilePosition * map.TileSize;
            var curPosXy = new Vector2(_position.X, _position.Y);
            var posXy = new Vector2(posXyz.X, posXyz.Y);
            var len2 = (curPosXy - posXy).LengthSquared();

            if (len2 < 0.25f)
            {
                if (len2 < 0.001f) // Stop updating the position if we're close enough
                {
                    UpdateCamera(); // The size of the window or the zoom may have changed
                    return;
                }

                _position = new Vector3(posXy, _position.Z);
            }
            else
            {
                var lerpRate = ReadVar(V.Game.Visual.Camera2D.LerpRate);
                _position = new Vector3(
                    ApiUtil.Lerp(_position.X, posXy.X, lerpRate * e.DeltaSeconds),
                    ApiUtil.Lerp(_position.Y, posXy.Y, lerpRate * e.DeltaSeconds),
                    map.BaseCameraHeight);
            }
        }

        UpdateCamera();
    }
}