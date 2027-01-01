using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UAlbion.Api;
using UAlbion.Api.Visual;
using UAlbion.Config;
using UAlbion.Core.Visual;
using UAlbion.Formats;
using UAlbion.Formats.Assets;
using UAlbion.Formats.Assets.Save;
using UAlbion.Formats.Ids;
using UAlbion.Game.Events;
using UAlbion.Game.Gui.Controls;
using UAlbion.Game.Gui.Dialogs;
using UAlbion.Game.Gui.Text;
using UAlbion.Game.State;
using UAlbion.Game.Text;

namespace UAlbion.Game.Gui.Menus;

public class PickSaveSlotMenu : ModalDialog
{
    readonly bool _showEmptySlots;
    readonly StringId _stringId;
    const ushort MaxSaveNumber = SaveSlots.Last;
    const int SlotsPerPage = 10;
    const int PictureWidth = 48;
    const int PictureHeight = 30;
    const int SlotsPerPageWithPictures = 5;
    readonly Dictionary<string, ITexture> _pictures = [];
    int _page;

    public PickSaveSlotMenu(bool showEmptySlots, TextId textId, int depth) : this(showEmptySlots, new StringId(textId), depth) { }
    public PickSaveSlotMenu(bool showEmptySlots, StringId stringId, int depth) : base(DialogPositioning.Center, depth)
    {
        On<UiRightClickEvent>(e =>
        {
            Remove();
            Closed?.Invoke(this, null);
            e.Propagating = false;
        });
        On<CloseWindowEvent>(e =>
        {
            Remove();
            Closed?.Invoke(this, null);
            e.Propagating = false;
        });

        _showEmptySlots = showEmptySlots;
        _stringId = stringId;
    }

    public event EventHandler<ushort?> Closed;

    void PickSlot(ushort slotNumber)
    {
        Closed?.Invoke(this, slotNumber);
        Remove();
    }

    string BuildSaveFilename(ushort i) => SaveSlots.GetPath(Resolve<IPathResolver>(), i);

    // Made when the game was saved, see SaveThumbnailManager. The ones of the original have none.
    ITexture GetPicture(IFileSystem disk, string path)
    {
        if (_pictures.TryGetValue(path, out var picture))
            return picture;

        if (disk.FileExists(path))
            picture = TryResolve<IRgbaImageLoader>()?.LoadPng(disk.ReadAllBytes(path));
        _pictures[path] = picture;
        return picture;
    }

    IUiElement BuildSlotButton(IFileSystem disk, ushort slotNumber, string label, bool withDate)
    {
        var filename = BuildSaveFilename(slotNumber);
        string name;
        try
        {
            using var s = AlbionSerdes.CreateReader(disk.OpenRead(filename));
            name = SavedGame.GetName(s) ?? "Invalid";
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException)
        {
            name = "Damaged";
        }

        var date = File.GetLastWriteTime(filename).ToString("dd.MM. HH:mm", System.Globalization.CultureInfo.InvariantCulture);
        var text = $"{label}    {name}";
        if (ReadVar(V.Game.Ui.SavePictures))
        {
            var picture = GetPicture(disk, filename + ".png");
            return new Button(new HorizontalStacker(
                new FixedSize(PictureWidth, PictureHeight, picture == null
                    ? new Spacing(PictureWidth, PictureHeight)
                    : new UiTextureElement(picture, PictureWidth, PictureHeight)),
                new Spacing(5, 0),
                new VerticalStacker(
                    new Spacing(MaxSaveSlotWidth - PictureWidth - 5, 4),
                    new SimpleText(text),
                    new Spacing(0, 2),
                    new SimpleText($"        {date}")))) { Theme = ButtonTheme.Frameless }
                .OnClick(() => PickSlot(slotNumber));
        }

        if (withDate)
            text += "   " + date;
        return new ConversationOption(new LiteralText(text), MaxSaveSlotWidth, null, () => PickSlot(slotNumber));
    }

    const int MaxSaveSlotWidth = 280;
    protected override void Subscribed() => Rebuild();

    // The save dialog always offers all 99 slots, the load dialog only the ones that have a file. There the ones of the
    // game itself come first, the newest at the top.
    ushort[] GetSlots(IFileSystem disk)
    {
        var slots = Enumerable.Range(1, MaxSaveNumber).Select(x => (ushort)x);
        return _showEmptySlots
            ? slots.ToArray()
            : SaveSlots.GetAutomatic(Resolve<IPathResolver>())
                .Concat(slots.Where(x => disk.FileExists(BuildSaveFilename(x))))
                .ToArray();
    }

    void Rebuild()
    {
        RemoveAllChildren();
        var disk = Resolve<IFileSystem>();
        var slots = GetSlots(disk);
        int slotsPerPage = ReadVar(V.Game.Ui.SavePictures) ? SlotsPerPageWithPictures : SlotsPerPage;
        int pageCount = Math.Max(1, (slots.Length + slotsPerPage - 1) / slotsPerPage);
        if (_page >= pageCount) _page = pageCount - 1;
        if (_page < 0) _page = 0;

        IText BuildEmptySlotText(int x) =>
            new DynamicText(() =>
            {
                var textFormatter = Resolve<ITextFormatter>();
                var block = textFormatter
                    .Ink(Base.Ink.Gray)
                    .Format(Base.SystemText.MainMenu_EmptyPosition)
                    .GetBlocks().Single();
                block.Text = $"{x,2}    {block.Text}";
                return [block];
            });

        var buttons = new List<IUiElement>();
        foreach (var i in slots.Skip(_page * slotsPerPage).Take(slotsPerPage))
        {
            var filename = BuildSaveFilename(i);
            if (disk.FileExists(filename))
            {
                buttons.Add(SaveSlots.IsAutomatic(i)
                    ? BuildSlotButton(disk, i, " *", true)
                    : BuildSlotButton(disk, i, $"{i,2}", ReadVar(V.Game.Ui.SaveDetails)));
            }
            else if (_showEmptySlots)
            {
                var text = BuildEmptySlotText(i);
                ushort slotNumber = i;
                buttons.Add(new ConversationOption(text, MaxSaveSlotWidth, null, () => PickSlot(slotNumber)));
            }
        }

        var elements = new List<IUiElement> { new Spacing(MaxSaveSlotWidth, 0) };
        elements.AddRange(buttons);
        elements.Add(new Spacing(0, 4));

        if (pageCount > 1)
        {
            elements.Add(new HorizontalStacker(
                new Button("<").OnClick(() => { if (_page > 0) { _page--; Rebuild(); } }),
                new Spacing(4, 0),
                new SimpleText($"{_page + 1} / {pageCount}").Center(),
                new Spacing(4, 0),
                new Button(">").OnClick(() => { if (_page < pageCount - 1) { _page++; Rebuild(); } })));
            elements.Add(new Spacing(0, 4));
        }

        var header = new UiTextBuilder(_stringId).Center().NoWrap();
        elements.Add(new ButtonFrame(new Padding(header, 2)) { State = ButtonState.Pressed });

        var stack = new VerticalStacker(elements);
        AttachChild(new DialogFrame(new Padding(stack, 4, 5, 6, 5)));
    }
}
