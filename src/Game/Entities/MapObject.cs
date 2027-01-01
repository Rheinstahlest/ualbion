using System;
using System.Numerics;
using UAlbion.Core;
using UAlbion.Core.Events;
using UAlbion.Api;
using UAlbion.Api.Eventing;
using UAlbion.Api.Visual;
using UAlbion.Core.Visual;
using UAlbion.Formats;
using UAlbion.Formats.Assets.Labyrinth;
using UAlbion.Formats.Ids;

namespace UAlbion.Game.Entities;

public class MapObject : GameComponent
{
    readonly Vector3 _initialPosition;
    static readonly System.Collections.Generic.HashSet<MapObject> AllStanding = [];
    readonly Vector2 _size;
    readonly Vector3 _tileSize;
    readonly bool _onFloor;
    readonly bool _isBouncy;
    readonly bool _depthTest;
    MapSprite _sprite;
    IMeshInstance _mesh;
    int _frame;
    bool _initialised;
    Vector3 _position; // The real position, the picture can be moved a bit towards the camera

    /// <summary>Tells whether a tile (x, y) is a wall that hides what is behind it</summary>
    public Func<int, int, bool> IsWall { get; init; }

    public MapObject(MapObjectId id, Vector3 initialPosition, Vector2 size, Vector3 tileSize, bool onFloor, bool bouncy, bool depthTest)
    {
        Id = id;
        _initialPosition = initialPosition;
        _position = initialPosition;
        _size = size;
        _tileSize = tileSize;
        _onFloor = onFloor;
        _isBouncy = bouncy;
        _depthTest = depthTest;
        On<SlowClockEvent>(AdvanceFrame);
        On<EngineUpdateEvent>(_ => UpdatePicture());
    }

    const int DarknessShift = 16;
    const int TintShift = 22; // Shadow of a cloud or warm light
    const SpriteFlags DarknessMask = (SpriteFlags)(0x3f << DarknessShift) | (SpriteFlags)(3u << TintShift) | SpriteFlags.Haze;

    /// <summary>
    /// Objects always face the camera, so a pot next to a wall would reach into the wall and be cut off there. The original
    /// draws the objects of a tile after its walls. To get the same result the picture is moved towards the camera
    /// until it is in front of the wall, and made smaller so that it looks exactly the same.
    /// Also applies the darkness of the dungeons.
    /// </summary>
    void UpdatePicture()
    {
        if (_sprite == null || TryResolve<ICameraProvider>()?.Camera is not { } camera)
            return;

        var toObject = _position - camera.Position;
        var look = camera.LookDirection;
        float distance = Vector3.Dot(toObject, look);
        int step = UAlbion.Game.Magic.DungeonLighting.Current.GetStep(distance);
        if (step > 0 && !UAlbion.Game.Magic.DungeonLighting.IsHaze && UAlbion.Game.Magic.DungeonLighting.Lamps is { } lamps)
            step = (int)(step * (1 - 0.85f * lamps(_position)));
        var fog = UAlbion.Game.Magic.DungeonLighting.Fog;
        if (fog.W > 0)
        {
            float part = fog.W * Math.Clamp((distance - fog.X) / Math.Max(1, fog.Y - fog.X), 0, 1);
            step = (int)(63 - (63 - step) * (1 - part));
        }

        if (UAlbion.Game.Magic.DungeonLighting.Corners > 0 && IsWall != null)
            step = (int)(63 - (63 - step) * (1 - 0.35f * Math.Min(1, UAlbion.Game.Magic.DungeonLighting.Corners) * GetCorner()));

        int lowest = ReadVar(V.Game.Graphics.MinBrightness);
        if (lowest > 0)
            step = Math.Min(step, 63 * (100 - lowest) / 100);
        var darkness = (SpriteFlags)(step << DarknessShift);
        if (UAlbion.Game.Magic.DungeonLighting.IsHaze)
            darkness |= SpriteFlags.Haze;

        float tint = UAlbion.Game.Magic.DungeonLighting.IsHaze
            ? UAlbion.Game.Magic.DungeonLighting.Clouds?.Invoke(_position) * ReadVar(V.Game.Graphics.ShadowStrength) / 100f ?? 0
            : Math.Max(UAlbion.Game.Magic.DungeonLighting.IsTorch ? 1 : 0, UAlbion.Game.Magic.DungeonLighting.Lamps?.Invoke(_position) ?? 0);
        darkness |= (SpriteFlags)((uint)Math.Clamp((int)MathF.Round(tint * 3), 0, 3) << TintShift);

        _sprite.Flags = (_sprite.Flags & ~DarknessMask) | darkness;

        if (_onFloor || IsWall == null)
            return;

        float scale = GetScaleInFrontOfWalls(camera.Position, new Vector3(-look.Z, 0, look.X));
        _sprite.Position = camera.Position + toObject * scale;
        _sprite.Size = _size * scale;
    }

    // How much the walls beside it take away the light, 0..1
    float GetCorner()
    {
        float x = _position.X / _tileSize.X, y = _position.Z / _tileSize.Z;
        int tileX = (int)MathF.Floor(x), tileY = (int)MathF.Floor(y);
        x -= tileX;
        y -= tileY;
        float open = 1;
        if (IsWall(tileX - 1, tileY)) open *= Math.Clamp(x / 0.5f, 0, 1);
        if (IsWall(tileX + 1, tileY)) open *= Math.Clamp((1 - x) / 0.5f, 0, 1);
        if (IsWall(tileX, tileY - 1)) open *= Math.Clamp(y / 0.5f, 0, 1);
        if (IsWall(tileX, tileY + 1)) open *= Math.Clamp((1 - y) / 0.5f, 0, 1);
        return 1 - open;
    }

    float GetScaleInFrontOfWalls(Vector3 camera, Vector3 right)
    {
        // Not nearer than the front edge of its own tile, because the walls of the tiles in front of it are drawn later
        var look = new Vector3(right.Z, 0, -right.X);
        float nearest = float.MaxValue;
        for (int i = 0; i < 4; i++)
        {
            var corner = new Vector3(
                (MathF.Floor(_position.X / _tileSize.X) + (i & 1)) * _tileSize.X, 0,
                (MathF.Floor(_position.Z / _tileSize.Z) + (i >> 1)) * _tileSize.Z);
            nearest = Math.Min(nearest, Vector3.Dot(corner - camera, look));
        }

        float minScale = Math.Max(0.5f, (nearest - 1) / Math.Max(1, Vector3.Dot(_position - camera, look)));
        float length = right.Length();
        if (length < 0.001f)
            return 1;

        var side = right / length * (_size.X / 2);
        int tileX = (int)MathF.Floor(_position.X / _tileSize.X);
        int tileY = (int)MathF.Floor(_position.Z / _tileSize.Z);
        float left = tileX * _tileSize.X, top = tileY * _tileSize.Z;

        float scale = 1;
        for (int i = -1; i <= 1; i += 2)
        {
            var edge = _position + i * side;
            if (edge.X < left && IsWall(tileX - 1, tileY)) Limit(camera.X, edge.X, left);
            if (edge.X > left + _tileSize.X && IsWall(tileX + 1, tileY)) Limit(camera.X, edge.X, left + _tileSize.X);
            if (edge.Z < top && IsWall(tileX, tileY - 1)) Limit(camera.Z, edge.Z, top);
            if (edge.Z > top + _tileSize.Z && IsWall(tileX, tileY + 1)) Limit(camera.Z, edge.Z, top + _tileSize.Z);
        }

        return Math.Max(scale, minScale);

        void Limit(float from, float to, float wall)
        {
            float t = (wall - from) / (to - from); // Where the line from the camera to the edge reaches the wall
            if (t is > 0 and < 1)
                scale = Math.Min(scale, t * 0.995f);
        }
    }

    /// <summary>Everything that stands on the ground, for its shadow (option)</summary>
    public static System.Collections.Generic.IReadOnlyCollection<MapObject> Standing => AllStanding;
    public float ShadowRadius => _size.X * (_size.X > _tileSize.X * 0.9f ? 0.30f : 0.40f);

    protected override void Unsubscribed()
    {
        AllStanding.Remove(this);
        base.Unsubscribed();
    }

    protected override void Subscribed()
    {
        if (!_onFloor && _initialPosition.Y < _tileSize.Y * 0.08f)
            AllStanding.Add(this);

        if (_initialised)
            return;

        _initialised = true;
        var asset = Assets.LoadMapObject(Id);
        switch (asset)
        {
            case null:
                throw new AssetNotFoundException($"Could not find asset for id  {Id}");

            case ITexture:
                {
                    var keyFlags = _depthTest ? 0 : SpriteKeyFlags.NoDepthTest;
                    var flags =
                        SpriteFlags.FlipVertical |
                        (_onFloor
                            ? SpriteFlags.Floor | SpriteFlags.MidAligned
                            : SpriteFlags.Billboard);

                    _sprite = AttachChild(new MapSprite(Id, _tileSize, DrawLayer.Billboards, keyFlags, flags)
                    {
                        Size = _size,
                        Position = _position,
                        SelectionCallback = () => this
                    });
                    break;
                }

            case IMesh:
                {
                    // TODO: Load these from JSON or something
                    float widthCoefficient = 1 / 4.0f;
                    float heightCoefficient = 1 / 10.0f;

                    if (Id == Base.DungeonObject.Pylon)
                        widthCoefficient = 1 / 2.0f;

                    var manager = Resolve<IMeshManager>();
                    var adjustedSize = new Vector3(_size.X * widthCoefficient, _size.Y * heightCoefficient, _size.X * widthCoefficient);

                    _mesh = AttachChild(manager.BuildInstance(new MeshId(Id), _initialPosition, adjustedSize));
                    break;
                }

            default:
                throw new NotSupportedException($"Unsupported map object type {asset.GetType()} found for id {Id}");
        }
    }

    void AdvanceFrame(SlowClockEvent e)
    {
        if (_sprite != null)
        {
            if (_sprite.FrameCount <= 1) // Can't check this until after subscription
                Off<SlowClockEvent>();

            _frame++;
            _sprite.Frame = AnimUtil.GetFrame(_frame, _sprite.FrameCount, _isBouncy);
        }

        // No mesh-animation branch: RE 6 confirmed Albion's 3D renderer has NO polygonal
        // mesh path — every dungeon object is a screen-aligned BILLBOARD whose only
        // animation is sprite-frame cycling (handled by the _sprite path above, FrameCount
        // at ObjectInfo+6, Properties bit0 = ping-pong = _isBouncy). The _mesh field has no
        // 1:1 counterpart to animate, so there is nothing to do here.
    }

    public MapObjectId Id { get; }

    /// <summary>The position the object was built at (tile contribution + sub-object offset).
    /// Used by Npc3D to derive each part's offset so the group can be repositioned.</summary>
    public Vector3 InitialPosition => _initialPosition;

    [DiagEdit(Style = DiagEditStyle.Position)]
    public Vector3 Position
    {
        get
        {
            if (_sprite != null)
                return _position;
            if (_mesh != null)
                return _mesh.Position;
            return Vector3.Zero;
        }
        set
        {
            _position = value;
            if (_sprite != null)
                _sprite.Position = value;

            _mesh?.SetPosition(value);
        }
    }

    public void SetFlags(SpriteFlags flag, SpriteFlags mask)
    {
        if (_sprite != null)
            _sprite.Flags = (_sprite.Flags & ~mask) | flag;
    }

    public override string ToString()
    {
        if (_sprite != null)
            return $"MapObjSprite {Id} @ {_sprite.TilePosition} {_sprite.Size.X}x{_sprite.Size.Y}";

        return "MapObjMesh";
    }

    static Vector4 GetRelativeObjectPosition(LabyrinthData labyrinth, SubObject subObject, float objectYScaling)
    {
        // #53: divide by the map's ACTUAL tile size (EffectiveWallWidth = 1<<WallWidth, i.e. 128..
        // 1024) not a hardcoded 512. Maps whose wall width != 512 (WallWidth != 9) had every object
        // offset by a fraction of a tile because the sub-object coords are in wall-width units.
        float wallWidth = labyrinth.EffectiveWallWidth;
        var offset = new Vector4(
            subObject.X / wallWidth,
            subObject.Y * objectYScaling / labyrinth.WallHeight,
            labyrinth.GetSouthOffset(subObject) / wallWidth,
            0);

        return offset - new Vector4(0.5f, 0, 0.5f, 0);
    }

    public static MapObject Build(int tileX, int tileY, LabyrinthData labyrinth, SubObject subObject, TilemapRequest properties, bool depthTest = true, Func<int, int, bool> isWall = null)
    {
        ArgumentNullException.ThrowIfNull(labyrinth);
        ArgumentNullException.ThrowIfNull(properties);
        if (subObject == null) return null;
        if (subObject.ObjectInfoNumber >= labyrinth.Objects.Count)
        {
            ApiUtil.Assert(labyrinth.Objects.Count == 0
                ? $"Tried to place object with index {subObject.ObjectInfoNumber} in {labyrinth.Id}, but the labyrinth has no objects defined"
                : $"Tried to place object with index {subObject.ObjectInfoNumber} in {labyrinth.Id}, but the maximum defined index is {labyrinth.Objects.Count - 1}");
            return null;
        }

        if (labyrinth.Objects[subObject.ObjectInfoNumber] is not { } definition) return null;
        if (definition.Id.IsNone) return null;

        bool onFloor = (definition.Properties & LabyrinthObjectFlags.FloorObject) != 0;
        bool backAndForth = (definition.Properties & LabyrinthObjectFlags.Unk0) != 0;

        var offset = GetRelativeObjectPosition(labyrinth, subObject, properties.ObjectYScaling);

        // Cut down on z-fighting. TODO: Find a better solution, still happens sometimes.
        var tweak = onFloor ? subObject.ObjectInfoNumber * (offset.Y < float.Epsilon ? 0.0001f : -0.0001f) : 0;
        offset.Y += tweak;

        Vector3 pos3 =
            tileX * properties.HorizontalSpacing
            + tileY * properties.VerticalSpacing
            + new Vector3(offset.X, offset.Y, offset.Z) * properties.Scale
            + new Vector3(properties.Origin.X, 0, properties.Origin.Z);

        var size =
                new Vector2(definition.MapWidth, definition.MapHeight)
                / new Vector2(labyrinth.EffectiveWallWidth, labyrinth.WallHeight)
            ;

        size *= new Vector2(properties.Scale.X, properties.Scale.Y);

        return new MapObject(
            definition.Id,
            pos3,
            size,
            labyrinth.TileSize,
            onFloor,
            backAndForth,
            depthTest) { IsWall = isWall };
    }
}
