using UAlbion.Api.Settings;
using System;
using System.Numerics;
using UAlbion.Api.Eventing;
using UAlbion.Core.Events;

namespace UAlbion.Core;

public class GameWindow : ServiceComponent<IGameWindow>, IGameWindow
{
    readonly GameWindowResizedEvent _resizedEvent = new();
    int _width;
    int _height;

    Vector2 _uiOffset;
    Vector2 _uiToNorm;
    Vector2 _normToUi;
    Vector2 _normToPixel;
    Vector2 _pixelToNorm;

    public GameWindow(int width, int height, int uiWidth, int uiHeight)
    {
        _width = width;
        _height = height;
        UiWidth = uiWidth;
        UiHeight = uiHeight;

        On<EngineUpdateEvent>(_ =>
        {
            if (_fillWindow != ShouldFillWindow()) // Changed in the menu
                Resize(_width, _height);
        });
    }

    bool _fillWindow;
    bool ShouldFillWindow() => TryResolve<IVarSet>() is { } vars && CoreVars.Instance.Ui.FillWindow.Read(vars);

    public void Resize(int width, int height)
    {
        _width = width;
        _height = height;
        Recalculate();
        Raise(_resizedEvent);
    }

    public float GuiScale { get; private set; }

    float _partyBarSize = 1; // What was asked for
    public float PartyBarScale { get; private set; } = 1;
    public bool IsPartyBar { get; set; }
    Vector2 PartyBarAnchor => new(UiWidth / 2.0f, UiHeight); // It stays in the middle of the lower edge
    public Vector2 PartyBarToUi(Vector2 pos) => PartyBarAnchor + (pos - PartyBarAnchor) * PartyBarScale;
    public Vector2 UiToPartyBar(Vector2 pos) => PartyBarAnchor + (pos - PartyBarAnchor) / PartyBarScale;

    public void SetPartyBarScale(float scale)
    {
        if (_partyBarSize == scale)
            return;

        _partyBarSize = scale;
        float before = PartyBarScale;
        CalculatePartyBar();
        if (PartyBarScale != before)
            Raise(_resizedEvent); // Everything in the bar has to be drawn again
    }

    // Whole multiples of the original pixels, otherwise the small letters would get uneven
    void CalculatePartyBar() => PartyBarScale = _partyBarSize >= 1 ? 1 : Math.Min(1, Math.Max(1, MathF.Round(GuiScale * _partyBarSize)) / GuiScale);

    public int UiWidth { get; }
    public int UiHeight { get; }
    public int PixelWidth => _width;
    public int PixelHeight => _height;
    public Vector2 Size => new(_width, _height);

    // UI Coordinates:
    // Top left corner in original game = (0,0)
    // Bottom right corner in original game = (360, 240)
    // + bottom 48 pixels reserved for status bar, so viewport is 192 high.
    // Scaled up as far as it fits (or to the nearest whole multiple if Core.UI.FillWindow is off)
    // w/ letterboxing to compensate for aspect ratio differences.
    public Vector2 UiToNorm(Vector2 pos) => (IsPartyBar ? PartyBarToUi(pos) : pos) * _uiToNorm - _uiOffset;
    public Vector2 NormToUi(Vector2 pos) => NormToUiRelative(pos + _uiOffset);
    public Vector2 NormToPixel(Vector2 pos) => NormToPixelRelative(new Vector2(pos.X + 1.0f, pos.Y - 1.0f));
    public Vector2 PixelToNorm(Vector2 pos) => PixelToNormRelative(pos - Size / 2.0f);
    public Vector2 UiToNormRelative(Vector2 pos) => (IsPartyBar ? pos * PartyBarScale : pos) * _uiToNorm;
    public Vector2 NormToUiRelative(Vector2 pos) => pos * _normToUi;
    public Vector2 NormToPixelRelative(Vector2 pos) => pos * _normToPixel;
    public Vector2 PixelToNormRelative(Vector2 pos) => pos * _pixelToNorm;
    public Vector2 PixelToUi(Vector2 pos) => NormToUi(PixelToNorm(pos));

    public Rectangle UiToPixel(Rectangle rect)
    {
        var pos = NormToPixel(UiToNorm(rect.Position));
        var size = NormToPixelRelative(UiToNormRelative(rect.Size));
        return new Rectangle(
            (int)pos.X,
            (int)pos.Y,
            (int)size.X,
            (int)size.Y);
    }

    void Recalculate()
    {
        float widthRatio = (float)_width / UiWidth;
        float heightRatio = (float)_height / UiHeight;
        float scale = Math.Min(widthRatio, heightRatio);
        _fillWindow = ShouldFillWindow();
        GuiScale = _fillWindow && scale > 1 ? scale : Math.Max(1, (int)scale);
        CalculatePartyBar();

        _uiToNorm = new Vector2(
            2.0f * GuiScale / _width,
            -2.0f * GuiScale / _height);

        _normToUi = new Vector2(
            _width / (2.0f * GuiScale),
            -_height / (2.0f * GuiScale));

        _normToPixel = new Vector2(
            _width / 2.0f,
            -_height / 2.0f);

        _pixelToNorm = new Vector2(
            2.0f / _width,
            -2.0f / _height);

        _uiOffset = new Vector2(
            (float)UiWidth * GuiScale / _width,
            1.0f - 2 * GuiScale * (float)UiHeight / _height);

        // Snap to the nearest pixel
        var uiPos = NormToUiRelative(_uiOffset);
        _uiOffset = UiToNormRelative(new Vector2((int)uiPos.X, (int)uiPos.Y));
    }
}
