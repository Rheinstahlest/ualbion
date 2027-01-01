using System;
using System.Numerics;
using UAlbion.Api;
using UAlbion.Api.Visual;
using UAlbion.Config;
using UAlbion.Core.Events;
using UAlbion.Core.Visual;
using UAlbion.Formats.Ids;

namespace UAlbion.Game.Entities.Map2D;

/// <summary>Optional: the shadows of clouds drift over the maps outside. Only by day, and with the same wind as the waves.</summary>
public class CloudShadows2D : GameComponent
{
    const int PictureSize = 192; // Pixels
    const int TilesPerPicture = 96;
    const float Darkness = 0.34f;
    static readonly Vector2 Wind = new Vector2(0.83f, 0.56f) * 0.45f; // Tiles per second

    readonly LogicalMap2D _map;
    readonly Vector2 _tileSize;
    BatchLease<SpriteKey, SpriteInfo> _lease;
    float _time;

    public CloudShadows2D(LogicalMap2D map, Vector2 tileSize)
    {
        _map = map ?? throw new ArgumentNullException(nameof(map));
        _tileSize = tileSize;
        On<EngineUpdateEvent>(e => Update(e.DeltaSeconds));
        On<BackendChangedEvent>(_ => Clear());
    }

    protected override void Unsubscribed() => Clear();

    void Clear()
    {
        _lease?.Dispose();
        _lease = null;
    }

    int Columns => _map.Width / TilesPerPicture + 2;
    int Rows => _map.Height / TilesPerPicture + 2;

    void Update(float seconds)
    {
        _time += seconds;
        if (!ReadVar(V.Game.Graphics.CloudShadows))
        {
            Clear();
            return;
        }

        if (_lease == null)
        {
            var texture = new SimpleTexture<uint>(new SpriteId(AssetType.CoreGfx, 990), "CloudShadows", PictureSize, PictureSize);
            texture.AddRegion(0, 0, PictureSize, PictureSize);
            Paint(texture.GetMutableLayerBuffer(0).Buffer);
            var key = new SpriteKey(texture, SpriteSampler.TriLinear, DrawLayer.Info - 1, SpriteKeyFlags.NoDepthTest);
            _lease = Resolve<IBatchManager<SpriteKey, SpriteInfo>>().Borrow(key, Columns * Rows, this);
        }

        float day = 1 - (TryResolve<IPaletteManager>()?.Blend ?? 0);
        var start = Wind * _time;
        start = new Vector2(start.X % TilesPerPicture, start.Y % TilesPerPicture) - new Vector2(TilesPerPicture);
        for (int i = 0; i < Columns * Rows; i++)
        {
            var position = (start + new Vector2(i % Columns, i / Columns) * TilesPerPicture) * _tileSize;
            _lease.Update(i, new SpriteInfo(
                SpriteFlags.TopLeft.SetOpacity(day),
                new Vector3(position, 0),
                _tileSize * TilesPerPicture,
                _lease.Key.Texture.Regions[0]));
        }
    }

    static void Paint(Span<uint> buffer)
    {
        var random = new Random(1995);
        var large = MakeNoise(random, 7);
        var small = MakeNoise(random, 19);
        for (int i = 0; i < buffer.Length; i++)
        {
            var position = new Vector2(i % PictureSize, i / PictureSize) / PictureSize;
            float cloud = 0.65f * GetNoise(large, 7, position) + 0.35f * GetNoise(small, 19, position);
            float shadow = Math.Clamp((cloud - 0.50f) / 0.16f, 0, 1);
            buffer[i] = ApiUtil.PackColor(0, 0, 0, (byte)(255 * Darkness * shadow * shadow * (3 - 2 * shadow)));
        }
    }

    static float[] MakeNoise(Random random, int size)
    {
        var result = new float[size * size];
        for (int i = 0; i < result.Length; i++)
            result[i] = random.NextSingle();
        return result;
    }

    // Fits together at its borders
    static float GetNoise(float[] noise, int size, Vector2 position)
    {
        position *= size;
        int x = (int)position.X, y = (int)position.Y;
        float partX = position.X - x, partY = position.Y - y;
        partX *= partX * (3 - 2 * partX);
        partY *= partY * (3 - 2 * partY);
        int right = (x + 1) % size, below = (y + 1) % size;
        float top = noise[y * size + x] * (1 - partX) + noise[y * size + right] * partX;
        float bottom = noise[below * size + x] * (1 - partX) + noise[below * size + right] * partX;
        return top * (1 - partY) + bottom * partY;
    }
}
