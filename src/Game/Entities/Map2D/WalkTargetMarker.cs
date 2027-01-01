using System;
using System.Numerics;
using UAlbion.Api.Visual;
using UAlbion.Config;
using UAlbion.Core.Events;
using UAlbion.Core.Visual;
using UAlbion.Formats.Assets;
using UAlbion.Formats.Ids;

namespace UAlbion.Game.Entities.Map2D;

/// <summary>Three rings that spread out like a wave and show where the party is walking to</summary>
public class WalkTargetMarker : GameComponent
{
    const int Width = 32;
    const int Height = 20; // Flatter than wide, because the rings lie on the ground
    const int FrameCount = 12;
    const int RingCount = 3;
    const float SecondsPerFrame = 0.07f;

    SimpleTexture<byte> _texture;
    Sprite _sprite;
    float _seconds;

    public WalkTargetMarker() => On<EngineUpdateEvent>(e =>
    {
        if (_sprite == null)
            return;

        _seconds += e.DeltaSeconds;
        _sprite.Frame = (int)(_seconds / SecondsPerFrame) % FrameCount;
    });

    /// <param name="middle">The middle of the tile, in pixels of the map</param>
    public void Show(Vector2 middle)
    {
        _texture ??= BuildTexture();
        _sprite ??= AttachChild(new Sprite(
            SpriteId.None,
            DrawLayer.Info,
            SpriteKeyFlags.NoDepthTest,
            SpriteFlags.LeftAligned,
            _ => _texture));

        _sprite.Size = new Vector2(Width, Height);
        _sprite.Position = new Vector3(middle - new Vector2(Width, Height) / 2, 0);
        _seconds = 0;
    }

    public void Hide()
    {
        if (_sprite == null)
            return;

        RemoveChild(_sprite);
        _sprite = null;
    }

    static SimpleTexture<byte> BuildTexture()
    {
        var textureSize = new Vector2(Width * FrameCount, Height);
        var regions = new Region[FrameCount];
        for (int i = 0; i < FrameCount; i++)
            regions[i] = new Region(new Vector2(i * Width, 0), new Vector2(Width, Height), textureSize, 0);

        var texture = new SimpleTexture<byte>(
            new SpriteId(AssetType.CoreGfx, 997), "WalkTargetMarker",
            Width * FrameCount, Height,
            regions);

        var buffer = texture.GetMutableLayerBuffer(0).Buffer;
        for (int frame = 0; frame < FrameCount; frame++)
            for (int y = 0; y < Height; y++)
                for (int x = 0; x < Width; x++)
                    buffer[y * Width * FrameCount + frame * Width + x] = GetColour(x, y, frame / (float)FrameCount);

        return texture;
    }

    static byte GetColour(int x, int y, float progress)
    {
        const float radius = Width / 2.0f - 1;
        float dx = x + 0.5f - Width / 2.0f;
        float dy = (y + 0.5f - Height / 2.0f) * Width / Height;
        float distance = MathF.Sqrt(dx * dx + dy * dy);

        // Every frame the rings move a bit, after the last one each ring is where the next one started
        for (int i = 0; i < RingCount; i++)
        {
            float t = (i + progress) / RingCount;
            if (MathF.Abs(distance - t * radius) < 0.8f)
                return (byte)(t < 0.4f ? CommonColor.White : t < 0.75f ? CommonColor.Yellow5 : CommonColor.Yellow3);
        }

        return 0;
    }
}
