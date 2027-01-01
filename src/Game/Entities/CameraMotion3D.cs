using System;
using System.Numerics;
using UAlbion.Api.Eventing;
using UAlbion.Core.Events;
using UAlbion.Core.Visual;
using UAlbion.Formats.ScriptEvents;
using UAlbion.Game.Events;

namespace UAlbion.Game.Entities;

public class CameraMotion3D : Component
{
    readonly ICamera _camera;
    Vector3 _velocity;
    Vector3 _worldVelocity;
    static readonly float[] Distances = [0.3f, 0.4f, 0.48f]; // In tiles, from the middle
    static readonly (int X, int Y)[] Sides = [(0, 1), (0, -1), (1, 0), (-1, 0), (1, 1), (-1, 1), (1, -1), (-1, -1)];

    public CameraMotion3D(ICamera camera)
    {
        _camera = camera ?? throw new ArgumentNullException(nameof(camera));
        On<BeginFrameEvent>(_ => { _velocity = Vector3.Zero; _worldVelocity = Vector3.Zero; });
        On<CameraJumpEvent>(e =>
        {
            var map = TryResolve<IMapManager>()?.Current;
            if (map == null)
                return;

            // Z world coord scales by TileSize.Z (tile width), NOT TileSize.Y (which is wall
            // HEIGHT) — otherwise the jump lands on a fractional tile vs GetPosition()=Pos/TileSize
            // and the continuous-move scale (both use .Z), desyncing collision/tile-cross.
            // Half a tile is added to arrive in the middle of the tile, not on its corner.
            var pos = FindFreePosition(TryResolve<ICollisionManager>(), e.X, e.Y);
            _camera.Position = new Vector3(pos.X * map.TileSize.X, map.BaseCameraHeight, pos.Y * map.TileSize.Z);
        });

        On<CameraMoveEvent>(e =>
        {
            var map = Resolve<IMapManager>().Current;
            if (map == null)
                return;

            // The camera looks along -Z at yaw 0 (CalculateView transforms -UnitZ), so a
            // positive "forward" input must advance along -Z. Without the negation the
            // party walked AWAY from whatever the camera was showing.
            _velocity += new Vector3(e.X, 0, -e.Y) * map.TileSize;
        });

        On<CameraMove3DWorldEvent>(e =>
        {
            // World-axis movement in tile units; no yaw transform (Movement3D has already
            // rotated and collision-filtered the velocity per world axis).
            var map = Resolve<IMapManager>().Current;
            if (map == null)
                return;

            _worldVelocity += new Vector3(e.X, 0, e.Z) * map.TileSize;
        });

        On<CameraRotateEvent>(e =>
        {
            if (TryResolve<UAlbion.Core.IClock>()?.IsRunning == false) // See Movement3D
                return;

            _camera.Yaw += e.Yaw;
            _camera.Pitch += e.Pitch;
        });

        On<EngineUpdateEvent>(OnEngineUpdate);
    }

    // Anti-tunnelling cap. Movement3D.FilterCollision zeroes a blocked axis using a look-ahead of
    // ~0.25 + speed*0.05 tiles (a ~20fps assumption). If a real frame is longer (a hitch, or a sub-
    // 20fps machine) velocity*DeltaSeconds can exceed that look-ahead and skip THROUGH a one-tile
    // wall that wasn't yet adjacent (the filter only checks ~half a tile ahead). Capping the per-
    // frame movement step at this dt budget keeps displacement within the look-ahead; the remainder
    // is applied next frame, re-filtered at the new position. No effect at >=20fps (DeltaSeconds is
    // already below the cap), so normal-speed play is unchanged — only frame hitches are slowed.
    const float MaxMoveStepSeconds = 0.05f;

    void OnEngineUpdate(EngineUpdateEvent e)
    {
        if (_velocity == Vector3.Zero && _worldVelocity == Vector3.Zero)
            return;

        float dt = MathF.Min(e.DeltaSeconds, MaxMoveStepSeconds);
        var lookRotation = Quaternion.CreateFromYawPitchRoll(_camera.Yaw, 0f, 0f);
        _camera.Position += (Vector3.Transform(_velocity, lookRotation) + _worldVelocity) * dt;
    }

    // A saved game only contains the number of the tile. When the party stood beside a pillar while saving then the middle
    // of the tile is inside of the pillar, and nobody could walk away from there. So take the nearest free place of the tile.
    static Vector2 FindFreePosition(ICollisionManager detector, float tileX, float tileY)
    {
        const int partyClass = 0;
        var middle = new Vector2(tileX + 0.5f, tileY + 0.5f);
        if (detector == null || !detector.HitsObjectAt(middle.X, middle.Y, partyClass))
            return middle;

        // First the sides where the party can walk on
        for (int pass = 0; pass < 2; pass++)
        {
            foreach (float distance in Distances)
            {
                foreach (var (x, y) in Sides)
                {
                    var pos = middle + new Vector2(x, y) * distance;
                    if (detector.HitsObjectAt(pos.X, pos.Y, partyClass))
                        continue;

                    if (pass > 0 || !detector.IsTileBlocked((int)tileX + x, (int)tileY + y, partyClass))
                        return pos;
                }
            }
        }

        return middle;
    }
}
