using System;
using System.Numerics;
using UAlbion.Api.Eventing;
using UAlbion.Api.Visual;
using UAlbion.Core.Events;
using UAlbion.Core.Visual;
using Veldrid;

namespace UAlbion.Core.Veldrid.Etm;

/// <summary>
/// The tiles that are drawn together: either all solid ones, or all with see-through walls. They are sorted by their distance:
/// solid ones from near to far, so that the graphics card can skip what is hidden behind them, and see-through ones from far to
/// near, because what lies behind them has to be there already.
/// </summary>
public class EtmWindow : Component, IRenderable
{
    readonly bool _transparent;
    int _version = -1;
    (int X, int Y) _lastCamera = (int.MinValue, int.MinValue);
    float[] _distances = [];
    DungeonTile[] _sorted = [];

    public string Name { get; }
    public DrawLayer RenderOrder { get; }
    public MultiBuffer<DungeonTile> ActiveInstances { get; }
    public ExtrudedTilemap Tilemap { get; }
    public int ActiveCount { get; private set; }

    public EtmWindow(string name, ExtrudedTilemap tilemap, int maxCount, bool transparent)
    {
        Name = name;
        RenderOrder = transparent ? DrawLayer.TranslucentTerrain : DrawLayer.OpaqueTerrain;
        Tilemap = tilemap ?? throw new ArgumentNullException(nameof(tilemap));
        ActiveInstances = new MultiBuffer<DungeonTile>(maxCount, BufferUsage.VertexBuffer, $"B:EtmActive_{name}");
        _transparent = transparent;
        ActiveCount = maxCount;
        AttachChild(ActiveInstances);
        On<PrepareFrameEvent>(_ => Update());
    }

    void Update()
    {
        // The order only changes when the camera gets into another half of a tile
        var camera = TryResolve<ICameraProvider>()?.Camera?.Position ?? Vector3.Zero;
        var properties = Tilemap.Properties;
        var origin = new Vector2(properties.Origin.X, properties.Origin.Z);
        var right = new Vector2(properties.HorizontalSpacing.X, properties.HorizontalSpacing.Z);
        var down = new Vector2(properties.VerticalSpacing.X, properties.VerticalSpacing.Z);
        float step = Math.Max(1, right.Length() / 2);
        var place = ((int)MathF.Floor(camera.X / step), (int)MathF.Floor(camera.Z / step));
        if (_version == Tilemap.Version && place == _lastCamera)
            return;

        _version = Tilemap.Version;
        _lastCamera = place;

        var tiles = Tilemap.Tiles;
        if (_sorted.Length != tiles.Length)
        {
            _sorted = new DungeonTile[tiles.Length];
            _distances = new float[tiles.Length];
            ActiveInstances.Resize(tiles.Length);
        }

        int count = 0;
        int width = Math.Max(1, (int)properties.Width);
        for (int i = 0; i < tiles.Length; i++)
        {
            ref readonly var tile = ref tiles[i];
            if (tile.Textures == 0 || (tile.Flags & DungeonTileFlags.Transparent) != 0 != _transparent)
                continue;

            var position = origin + i % width * right + i / width * down;
            float distance = Vector2.DistanceSquared(position, new Vector2(camera.X, camera.Z));
            _distances[count] = _transparent ? -distance : distance;
            _sorted[count++] = tile;
        }

        Array.Sort(_distances, _sorted, 0, count);
        _sorted.AsSpan(0, count).CopyTo(ActiveInstances.Borrow());
        ActiveCount = count;
    }
}
