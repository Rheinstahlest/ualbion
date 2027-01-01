using System;
using System.Numerics;
using UAlbion.Api.Visual;
using UAlbion.Core;
using UAlbion.Core.Events;
using UAlbion.Core.Visual;

namespace UAlbion.Game.Gui.Controls;

/// <summary>Shows a picture that doesn't come from the assets of the game, e.g. the small one of a saved game</summary>
public class UiTextureElement : UiElement
{
    readonly ITexture _texture;
    readonly Vector2 _size;
    BatchLease<SpriteKey, SpriteInfo> _sprite;
    Vector3 _lastPosition;
    Vector2 _lastSize;
    bool _dirty = true;

    public UiTextureElement(ITexture texture, int width, int height)
    {
        ArgumentNullException.ThrowIfNull(texture);
        On<BackendChangedEvent>(_ => _dirty = true);
        _texture = texture;
        _size = new Vector2(width, height);
    }

    protected override void Subscribed() => _dirty = true;
    protected override void Unsubscribed()
    {
        _sprite?.Dispose();
        _sprite = null;
    }

    public override Vector2 GetSize() => _size;

    public override int Render(Rectangle extents, int order, LayoutNode parent)
    {
        if (!IsSubscribed)
            return order;

        _ = parent == null ? null : new LayoutNode(parent, this, extents, order);
        var window = Resolve<IGameWindow>();
        var position = new Vector3(window.UiToNorm(extents.X, extents.Y), 0);
        var size = window.UiToNormRelative((int)_size.X, (int)_size.Y);

        if (_sprite == null || _dirty || _sprite.Key.RenderOrder != (DrawLayer)order)
        {
            _sprite?.Dispose();
            var key = new SpriteKey(_texture, SpriteSampler.TriLinear, (DrawLayer)order, SpriteKeyFlags.NoDepthTest | SpriteKeyFlags.NoTransform);
            _sprite = Resolve<IBatchManager<SpriteKey, SpriteInfo>>().Borrow(key, 1, this);
        }
        else if (_lastPosition == position && _lastSize == size)
            return order;

        _lastPosition = position;
        _lastSize = size;
        _dirty = false;

        bool lockWasTaken = false;
        var instances = _sprite.Lock(ref lockWasTaken);
        try { instances[0] = new SpriteInfo(SpriteFlags.TopLeft, position, size, _texture.Regions[0]); }
        finally { _sprite.Unlock(lockWasTaken); }

        return order;
    }
}
