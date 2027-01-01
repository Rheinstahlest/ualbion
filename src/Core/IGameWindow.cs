using System;
using System.Numerics;

namespace UAlbion.Core;

public interface IGameWindow
{
    int PixelWidth { get; }
    int PixelHeight { get; }
    int UiWidth { get; }
    int UiHeight { get; }
    Vector2 Size { get; }
    float GuiScale { get; }

    /// <summary>Size of the bar with the portraits compared to the rest of the windows, 1 = like in the original</summary>
    float PartyBarScale { get; }
    void SetPartyBarScale(float scale);
    bool IsPartyBar { get; set; } // true while the bar is drawn: UiToNorm and UiToNormRelative make everything smaller then
    Vector2 UiToPartyBar(Vector2 pos); // From a place on the screen to the place in the bar at its full size
    Vector2 PartyBarToUi(Vector2 pos);
    Vector2 UiToNorm(Vector2 pos);
    Vector2 NormToUi(Vector2 pos);
    Vector2 NormToPixel(Vector2 pos);
    Vector2 PixelToNorm(Vector2 pos);
    Vector2 UiToNormRelative(Vector2 pos);
    Vector2 NormToUiRelative(Vector2 pos);
    Vector2 NormToPixelRelative(Vector2 pos);
    Vector2 PixelToNormRelative(Vector2 pos);
    Vector2 PixelToUi(Vector2 pos);
    Rectangle UiToPixel(Rectangle rect);
}

public static class WindowManagerExtensions
{
    public static Vector2 UiToNorm(this IGameWindow wm, float x, float y)
    {
        ArgumentNullException.ThrowIfNull(wm);
        return wm.UiToNorm(new Vector2(x, y));
    }

    public static Vector2 NormToUi(this IGameWindow wm, float x, float y)
    {
        ArgumentNullException.ThrowIfNull(wm);
        return wm.NormToUi(new Vector2(x, y));
    }

    public static Vector2 NormToPixel(this IGameWindow wm, float x, float y)
    {
        ArgumentNullException.ThrowIfNull(wm);
        return wm.NormToPixel(new Vector2(x, y));
    }

    public static Vector2 PixelToNorm(this IGameWindow wm, float x, float y)
    {
        ArgumentNullException.ThrowIfNull(wm);
        return wm.PixelToNorm(new Vector2(x, y));
    }

    public static Vector2 UiToNormRelative(this IGameWindow wm, float x, float y)
    {
        ArgumentNullException.ThrowIfNull(wm);
        return wm.UiToNormRelative(new Vector2(x, y));
    }

    public static Vector2 NormToUiRelative(this IGameWindow wm, float x, float y)
    {
        ArgumentNullException.ThrowIfNull(wm);
        return wm.NormToUiRelative(new Vector2(x, y));
    }

    public static Vector2 NormToPixelRelative(this IGameWindow wm, float x, float y)
    {
        ArgumentNullException.ThrowIfNull(wm);
        return wm.NormToPixelRelative(new Vector2(x, y));
    }

    public static Vector2 PixelToNormRelative(this IGameWindow wm, float x, float y)
    {
        ArgumentNullException.ThrowIfNull(wm);
        return wm.PixelToNormRelative(new Vector2(x, y));
    }
}