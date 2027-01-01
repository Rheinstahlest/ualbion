using UAlbion.Core;
using UAlbion.Core.Events;
using UAlbion.Core.Visual;
using UAlbion.Formats.Assets;
using UAlbion.Formats.MapEvents;
using UAlbion.Game.Entities.Map2D;
using UAlbion.Game.Events;
using UAlbion.Game.Gui.Controls;
using UAlbion.Game.Gui.Text;
using UAlbion.Game.Text;

namespace UAlbion.Game.Gui.Status;

/// <summary>
/// Option "Compare light": shows how long the light takes, L changes between the new and the older light, K goes to the next
/// place with difficult light.
/// </summary>
public class LightTimingText : Dialog
{
    // Lamps and yellow-black stripes; fire, water and plants; torches and pillars. See ShowPlace.
    static readonly (int Map, int X, int Y)[] Places = [(300, 60, 60), (131, 21, 16), (111, 13, 50), (113, 50, 37)];

    readonly FixedPositionStacker _stacker;
    double _seconds;
    int _version = 1;
    int _place = -1;
    string _text = "", _frame = "";

    public LightTimingText() : base(DialogPositioning.TopLeft)
    {
        On<EngineUpdateEvent>(e => Update(e.DeltaSeconds));
        On<ToggleLightEvent>(_ =>
        {
            if (!ReadVar(V.Game.Graphics.CompareLight))
                return;
            V.Game.Graphics.NewLight.Write(Resolve<Api.Settings.ISettings>(), !ReadVar(V.Game.Graphics.NewLight));
            _seconds = 1;
        });
        On<NextLightPlaceEvent>(_ => ShowPlace());
        _stacker = AttachChild(new FixedPositionStacker()
            .Add(Line(() => _text), 4, 2, 352, 10)
            .Add(Line(() => _frame), 4, 11, 352, 10));
        _stacker.IsActive = false;
    }

    UiText Line(System.Func<string> getText) =>
        new(new DynamicText(() => [new TextBlock(getText()) { InkId = Base.Ink.Yellow }], _ => _version));

    void ShowPlace()
    {
        if (!ReadVar(V.Game.Graphics.CompareLight) || TryResolve<State.IGameState>() is not { Loaded: true })
            return;

        _place = (_place + 1) % Places.Length;
        var (map, x, y) = Places[_place];
        Raise(new TeleportEvent(new Formats.Ids.MapId(map), (byte)x, (byte)y, UAlbion.Formats.Direction.South, 255, 0));
    }

    void Update(float seconds)
    {
        bool isActive = ReadVar(V.Game.Graphics.CompareLight) && MapLights2D.Current is { HasLight: true };
        if (TryResolve<ILightTimes>() is { } times)
            times.IsMeasuring = isActive && MapLights2D.Current.IsNew;
        _stacker.IsActive = isActive;
        if (!isActive)
            return;

        _seconds += seconds;
        if (_seconds < 0.5)
            return;

        _seconds = 0;
        var light = MapLights2D.Current;
        _frame = $"Whole picture: {TryResolve<IEngine>()?.FrameTimeText}";
        _text = light.IsNew
            ? $"New light: {TryResolve<ILightTimes>()?.Times}"
            : $"Older light, processor: {light.OldMilliseconds:0} ms per round, 10 rounds";
        _version++;
    }
}
