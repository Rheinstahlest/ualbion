using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using UAlbion.Api.Eventing;
using UAlbion.Api.Settings;
using UAlbion.Formats.Assets;
using UAlbion.Game.Events;
using UAlbion.Game.Gui.Controls;
using UAlbion.Game.Gui.Text;
using UAlbion.Game.Text;

namespace UAlbion.Game.Gui.Menus;

/// <summary>
/// The remake-specific "Graphics" and "Quality of Life" menus, deliberately SEPARATE from the vanilla
/// OptionsMenu so the original options screen stays pristine. Each control applies
/// its change live (so it can be previewed when opened over the world) and OK persists; cancelling
/// (right-click / close) reverts everything to the values that were in effect when it opened.
/// The options themselves are listed in ExtrasOptions.
/// </summary>
public class ExtrasMenu : ModalDialog
{
    public event EventHandler Closed;

    readonly ExtrasPage _page;
    readonly Dictionary<BoolVar, bool> _originalToggles = [];
    readonly Dictionary<IntVar, int> _originalSliders = [];
    float _originalGamma;
    float _originalZoom;
    bool _isAsking;
    int _tab;
    int _version = 1; // bumped on every toggle so the dynamic button labels refresh

    public ExtrasMenu(ExtrasPage page) : base(DialogPositioning.Center)
    {
        _page = page;
        On<UiRightClickEvent>(e => { if (!_isAsking) Cancel(); e.Propagating = false; });
        On<CloseWindowEvent>(e => { if (!_isAsking) Cancel(); e.Propagating = false; });
    }

    protected override void Subscribed()
    {
        _originalToggles.Clear();
        _originalSliders.Clear();
        foreach (var tab in ExtrasOptions.All)
        {
            foreach (var (_, option) in tab.Toggles)
                _originalToggles[option] = ReadVar(option);
            foreach (var slider in tab.Sliders ?? [])
                _originalSliders[slider.Var] = ReadVar(slider.Var);
        }

        _originalGamma = ReadVar(V.Core.Gfx.Gamma);
        _originalZoom = ReadVar(V.Game.Visual.Camera2D.Zoom);
        Rebuild();
    }

    void Rebuild()
    {
        RemoveAllChildren();
        var tabs = ExtrasOptions.Get(_page);
        var tab = tabs[_tab];
        var elements = new List<IUiElement>
        {
            new Spacing(300, 2),
            new BoldHeader(new SimpleText(_page == ExtrasPage.Graphics ? "Graphics" : "Quality of Life").Fat().Center()),
            new Divider(CommonColor.Yellow3),
            new Spacing(0, 3),
            new HorizontalStacker(tabs.Select(IUiElement (x, i) => TabButton(x.Name, i, 300 / tabs.Length)).ToArray()),
            new Spacing(0, 5)
        };

        for (int i = 0; i < tab.Toggles.Length; i += 2)
        {
            elements.Add(new HorizontalStacker(
                new FixedWidth(150, ToggleRow(tab.Toggles[i], tab.IsBugfixes)),
                new FixedWidth(150, i + 1 < tab.Toggles.Length ? ToggleRow(tab.Toggles[i + 1], tab.IsBugfixes) : new Spacing(0, 0))));
        }

        elements.Add(new Spacing(0, 3));
        foreach (var slider in tab.Sliders ?? [])
        {
            elements.Add(new HorizontalStacker(new Spacing(4, 0), new FixedWidth(106, new SimpleText(slider.Name)), new FixedWidth(190, new Slider(
                () => ReadVar(slider.Var) / slider.Step,
                x => slider.Var.Write(Resolve<ISettings>(), x * slider.Step), // live-apply (no save yet)
                slider.Min, slider.Max,
                x => $"{x * slider.Step}{slider.Unit}"))));
            elements.Add(new Spacing(0, 3));
        }

        if (tab.HasZoomAndGamma)
        {
            elements.Add(new SimpleText("Zoom (2D)").Center());
            elements.Add(new Slider(
                () => (int)Math.Round(Math.Clamp(ReadVar(V.Game.Visual.Camera2D.Zoom), 1.0f, 4.0f) * 2), // In steps of a half
                x => V.Game.Visual.Camera2D.Zoom.Write(Resolve<ISettings>(), x / 2f),
                2, 8, x => (x / 2f).ToString("0.0", CultureInfo.InvariantCulture)));
            elements.Add(new Spacing(0, 3));
            elements.Add(new SimpleText("Gamma").Center());
            elements.Add(new Slider(
                () => (int)Math.Round(Math.Clamp(ReadVar(V.Core.Gfx.Gamma), 0.5f, 2.5f) * 100),
                x => V.Core.Gfx.Gamma.Write(Resolve<ISettings>(), x / 100f),
                50, 250, x => (x / 100f).ToString("0.00", CultureInfo.InvariantCulture)));
            elements.Add(new Spacing(0, 3));
        }

        elements.Add(new Button("Everything like in 1995").OnClick(ResetToOriginal));
        elements.Add(new Button(Base.SystemText.MsgBox_OK).OnClick(SaveAndClose));
        elements.Add(new Spacing(0, 2));
        AttachChild(new DialogFrame(new VerticalStacker(elements)));
    }

    FixedWidth TabButton(string name, int index, int width) =>
        new FixedWidth(width, new Button(index == _tab ? $"> {name} <" : name).OnClick(() =>
        {
            if (_tab == index)
                return;
            _tab = index;
            Rebuild();
        }));

    Button ToggleRow((string Name, BoolVar Var) option, bool isBugfix) =>
        new Button(new DynamicText(
                () => [new TextBlock($"{option.Name}: {(ReadVar(option.Var) ? "On" : "Off")}") { Alignment = TextAlignment.Center }],
                _ => _version))
            .OnClick(() =>
            {
                if (isBugfix && ReadVar(option.Var))
                    _ = SwitchOffBugfix(option.Var);
                else
                    Write(option.Var, !ReadVar(option.Var));
            });

    void Write(BoolVar option, bool value)
    {
        option.Write(Resolve<ISettings>(), value); // live-apply (no save yet)
        _version++; // refresh the label
    }

    async AlbionTask SwitchOffBugfix(BoolVar option)
    {
        if (_isAsking)
            return;

        _isAsking = true; // The question also closes with Escape, this menu must not
        bool isSure = await RaiseQueryA(new YesNoPromptEvent(new LiteralText(ExtrasOptions.BugfixQuestion)));
        _isAsking = false;
        if (isSure)
            Write(option, false);
    }

    void ResetToOriginal()
    {
        ExtrasOptions.ResetToOriginal(Resolve<ISettings>());
        _version++;
    }

    void SaveAndClose()
    {
        Resolve<ISettings>().Save(); // persist whatever is currently applied
        Closed?.Invoke(this, EventArgs.Empty);
        Remove();
    }

    void Cancel()
    {
        var settings = Resolve<ISettings>();
        foreach (var (option, value) in _originalToggles)
            option.Write(settings, value); // revert live changes (without saving)
        foreach (var (option, value) in _originalSliders)
            option.Write(settings, value);
        V.Core.Gfx.Gamma.Write(settings, _originalGamma);
        V.Game.Visual.Camera2D.Zoom.Write(settings, _originalZoom);

        Closed?.Invoke(this, EventArgs.Empty);
        Remove();
    }
}
