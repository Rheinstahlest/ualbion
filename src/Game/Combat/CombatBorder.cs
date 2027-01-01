using System.Numerics;
using UAlbion.Formats.Assets;
using UAlbion.Core;
using UAlbion.Core.Events;
using UAlbion.Core.Visual;
using UAlbion.Game.Gui;

namespace UAlbion.Game.Combat;

/// <summary>
/// The picture of a fight is only 360 pixels wide. This covers the rest of a wide window with black, otherwise
/// the map would still be visible next to the picture.
/// </summary>
public class CombatBorder : GameComponent
{
    const int Size = 2000; // Wide enough for every window
    static readonly Rectangle[] Bars =
    [
        new(-Size, -Size, Size, 2 * Size),
        new(UiConstants.UiExtents.Width, -Size, Size, 2 * Size),
        new(0, -Size, UiConstants.UiExtents.Width, Size),
        new(0, UiConstants.UiExtents.Height, UiConstants.UiExtents.Width, Size)
    ];

    BatchLease<SpriteKey, SpriteInfo> _sprites;

    public CombatBorder()
    {
        On<BackendChangedEvent>(_ => Rebuild());
        On<GameWindowResizedEvent>(_ => Rebuild());
    }

    protected override void Subscribed() => Rebuild();
    protected override void Unsubscribed()
    {
        _sprites?.Dispose();
        _sprites = null;
    }

    void Rebuild()
    {
        var window = Resolve<IGameWindow>();
        var colors = Resolve<ICommonColors>();
        _sprites ??= Resolve<IBatchManager<SpriteKey, SpriteInfo>>().Borrow(
            new SpriteKey(colors.BorderTexture, SpriteSampler.Point, BattleView.BackdropLayer, SpriteKeyFlags.NoTransform | SpriteKeyFlags.NoDepthTest),
            Bars.Length,
            this);

        bool lockWasTaken = false;
        var instances = _sprites.Lock(ref lockWasTaken);
        try
        {
            for (int i = 0; i < Bars.Length; i++)
            {
                instances[i] = new SpriteInfo(
                    SpriteFlags.TopLeft,
                    new Vector3(window.UiToNorm(Bars[i].X, Bars[i].Y), 0),
                    window.UiToNormRelative(Bars[i].Width, Bars[i].Height),
                    colors.GetRegion(CommonColor.Black1));
            }
        }
        finally { _sprites.Unlock(lockWasTaken); }
    }
}
