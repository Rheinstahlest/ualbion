using System;
using System.Collections.Generic;
using System.Numerics;
using UAlbion.Api.Visual;
using UAlbion.Config;
using UAlbion.Core.Events;
using UAlbion.Core.Visual;
using UAlbion.Formats.Assets;
using UAlbion.Formats.Assets.Maps;
using UAlbion.Formats.Ids;
using UAlbion.Game.Events;
using UAlbion.Game.State;

namespace UAlbion.Game.Entities.Map2D;

/// <summary>Small diamonds on everything that can be used or taken, as long as the key for it is held (option)</summary>
public class UsableMarkers : GameComponent
{
    const TriggerTypes Usable = TriggerTypes.Manipulate | TriggerTypes.Take | TriggerTypes.TalkTo;
    const float HoldSeconds = 0.15f; // The key repeats the event much faster than this
    const int Size = 9;
    const int RangeX = 14;
    const int RangeY = 10;

    readonly LogicalMap2D _map;
    readonly List<Sprite> _sprites = [];
    SimpleTexture<byte> _texture;
    float _secondsLeft;

    public UsableMarkers(LogicalMap2D map)
    {
        _map = map ?? throw new ArgumentNullException(nameof(map));
        On<ShowUsableEvent>(_ =>
        {
            if (!ReadVar(V.Game.Ui.ShowUsableKey))
                return;

            if (_secondsLeft <= 0)
                Show();
            _secondsLeft = HoldSeconds;
        });
        On<EngineUpdateEvent>(e =>
        {
            if (_secondsLeft <= 0)
                return;

            _secondsLeft -= e.DeltaSeconds;
            if (_secondsLeft <= 0)
                Hide();
        });
    }

    void Show()
    {
        Hide();
        if (TryResolve<IParty>()?.Leader?.GetPosition() is not { } leader)
            return;

        _texture ??= BuildTexture();
        for (int y = Math.Max(0, (int)leader.Y - RangeY); y <= Math.Min(_map.Height - 1, (int)leader.Y + RangeY); y++)
        for (int x = Math.Max(0, (int)leader.X - RangeX); x <= Math.Min(_map.Width - 1, (int)leader.X + RangeX); x++)
        {
            bool isUsable = _map.GetOffsetZone(x, y) is { Node: not null } zone && (zone.Trigger & Usable) != 0;
            if (!isUsable && TryResolve<IRandomChests>()?.Find(_map, x, y) == null)
                continue;

            var middle = new Vector2(x + 0.5f, y + 0.5f) * _map.TileSize;
            var sprite = AttachChild(new Sprite(SpriteId.None, DrawLayer.Info, SpriteKeyFlags.NoDepthTest, SpriteFlags.LeftAligned, _ => _texture));
            sprite.Size = new Vector2(Size, Size);
            sprite.Position = new Vector3(middle - new Vector2(Size, Size) / 2, 0);
            _sprites.Add(sprite);
        }
    }

    void Hide()
    {
        foreach (var sprite in _sprites)
            RemoveChild(sprite);
        _sprites.Clear();
    }

    static SimpleTexture<byte> BuildTexture()
    {
        var size = new Vector2(Size, Size);
        var texture = new SimpleTexture<byte>(
            new SpriteId(AssetType.CoreGfx, 996), "UsableMarker", Size, Size,
            [new Region(Vector2.Zero, size, size, 0)]);

        var buffer = texture.GetMutableLayerBuffer(0).Buffer;
        const int middle = Size / 2;
        for (int y = 0; y < Size; y++)
            for (int x = 0; x < Size; x++)
            {
                int distance = Math.Abs(x - middle) + Math.Abs(y - middle);
                buffer[y * Size + x] = (byte)(
                    distance == middle ? CommonColor.Black1
                    : distance == middle - 1 ? CommonColor.Yellow3
                    : distance < middle - 1 ? CommonColor.Yellow5
                    : 0);
            }

        return texture;
    }
}
