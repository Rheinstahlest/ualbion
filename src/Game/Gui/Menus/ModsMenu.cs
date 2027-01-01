using System;
using System.Collections.Generic;
using System.Linq;
using UAlbion.Api.Settings;
using UAlbion.Formats.Assets;
using UAlbion.Game.Events;
using UAlbion.Game.Extensions;
using UAlbion.Game.Gui.Controls;
using UAlbion.Game.Gui.Text;
using UAlbion.Game.Text;

namespace UAlbion.Game.Gui.Menus;

/// <summary>
/// The place for everything that changes the game itself, as opposed to the comforts in the "Quality of Life" menu:
/// the mod that is built in, and all directories in "mods" that have a file extension.json. Every mod can have a page with its own options.
/// </summary>
public class ModsMenu : ModalDialog
{
    const int Width = 300;
    const int ModsPerPage = 4;
    const int OptionsPerPage = 5;

    sealed record Row(string Name, string Description, Func<string> Get, Action Next, Extension Extension);

    public event EventHandler Closed;

    readonly Dictionary<string, object> _original = [];
    Extension _opened; // Its options are shown, null = the list of the mods
    int _page;

    public ModsMenu() : base(DialogPositioning.Center)
    {
        On<UiRightClickEvent>(e => { Back(); e.Propagating = false; });
        On<CloseWindowEvent>(e => { Back(); e.Propagating = false; });
    }

    protected override void Subscribed()
    {
        base.Subscribed();
        Rebuild();
    }

    void Rebuild()
    {
        RemoveAllChildren();
        var rows = _opened == null ? GetMods() : GetOptions(_opened);
        int perPage = _opened == null ? ModsPerPage : OptionsPerPage;
        int pages = Math.Max(1, (rows.Count + perPage - 1) / perPage);
        _page = Math.Clamp(_page, 0, pages - 1);

        var elements = new List<IUiElement>
        {
            new Spacing(Width, 2),
            new BoldHeader(new SimpleText(_opened?.Title ?? "Mods").Fat().Center()),
            new Divider(CommonColor.Yellow3),
            new Spacing(0, 3)
        };

        if (_opened == null)
        {
            elements.Add(new SimpleText("They change the game. Without them it is like in 1995.").Center());
            elements.Add(new Spacing(0, 5));
        }

        foreach (var row in rows.Skip(_page * perPage).Take(perPage))
        {
            var button = new Button($"{row.Name}: {row.Get()}").OnClick(() => { row.Next(); Rebuild(); });
            if (row.Extension?.Options.Count > 0)
            {
                var extension = row.Extension;
                elements.Add(new HorizontalStacker(
                    new FixedWidth(Width - 70, button),
                    new FixedWidth(70, new Button("Options").OnClick(() => Open(extension)))));
            }
            else
                elements.Add(button);

            if (!string.IsNullOrEmpty(row.Description))
                elements.Add(new FixedWidth(Width, new UiText(new LiteralText(new TextBlock(row.Description) { Alignment = TextAlignment.Center }), Width)));
            elements.Add(new Spacing(0, 5));
        }

        if (pages > 1)
            elements.Add(new Button($"More ({_page + 1} / {pages})").OnClick(() => { _page = (_page + 1) % pages; Rebuild(); }));

        if (_opened != null)
            elements.Add(new Button("Back").OnClick(Back));
        else
            elements.Add(new Button(Base.SystemText.MsgBox_OK).OnClick(SaveAndClose));

        elements.Add(new Spacing(0, 2));
        AttachChild(new DialogFrame(new VerticalStacker(elements)));
    }

    List<Row> GetMods()
    {
        var settings = Resolve<ISettings>();
        var randomChests = V.Game.Mods.RandomChests;
        var rows = new List<Row>
        {
            new("Random chests", "Some barrels, cupboards, baskets... have something in them",
                () => ReadVar(randomChests) ? "On" : "Off",
                () => { Remember(randomChests.Key); randomChests.Write(settings, !ReadVar(randomChests)); }, null)
        };

        foreach (var extension in TryResolve<IExtensionManager>()?.Extensions ?? [])
        {
            rows.Add(new Row(extension.Title, extension.Description,
                () => extension.IsActive(settings) ? "On" : "Off",
                () => Write(extension, Extension.OnOffId, extension.IsActive(settings) ? "Off" : "On"), extension));
        }

        return rows;
    }

    List<Row> GetOptions(Extension extension) => extension.Options.Select(option =>
        new Row(option.Name ?? option.Id, option.Description, () => extension.Get(Resolve<ISettings>(), option.Id), () =>
        {
            var values = extension.GetValues(option);
            if (values.Count == 0)
                return;

            int index = values.FindIndex(x => string.Equals(x, extension.Get(Resolve<ISettings>(), option.Id), StringComparison.OrdinalIgnoreCase));
            Write(extension, option.Id, values[(index + 1) % values.Count]);
        }, null)).ToList();

    void Write(Extension extension, string id, string value)
    {
        var key = extension.GetKey(id);
        Remember(key);
        Resolve<ISettings>().SetValue(key, value);
        Resolve<IExtensionManager>().SettingsChanged();
    }

    void Remember(string key)
    {
        if (!_original.ContainsKey(key))
            _original[key] = Resolve<ISettings>().TryGetValue(key, out var value) ? value : null;
    }

    void Open(Extension extension)
    {
        _opened = extension;
        _page = 0;
        Rebuild();
    }

    void Back()
    {
        if (_opened == null)
        {
            Cancel();
            return;
        }

        _opened = null;
        _page = 0;
        Rebuild();
    }

    void SaveAndClose()
    {
        Resolve<ISettings>().Save();
        Close();
    }

    void Cancel()
    {
        var settings = Resolve<ISettings>();
        foreach (var (key, value) in _original)
        {
            if (value == null) settings.ClearValue(key);
            else settings.SetValue(key, value);
        }

        Close();
    }

    void Close()
    {
        Closed?.Invoke(this, EventArgs.Empty);
        Remove();
    }
}
