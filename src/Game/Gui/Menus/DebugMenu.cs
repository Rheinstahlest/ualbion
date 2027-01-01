using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using UAlbion.Api;
using UAlbion.Api.Eventing;
using UAlbion.Config;
using UAlbion.Formats;
using UAlbion.Formats.Assets;
using UAlbion.Formats.Assets.Maps;
using UAlbion.Formats.Ids;
using UAlbion.Formats.MapEvents;
using UAlbion.Game.Events;
using UAlbion.Game.Gui.Controls;
using UAlbion.Game.Gui.Text;
using UAlbion.Game.State;
using UAlbion.Game.Text;

namespace UAlbion.Game.Gui.Menus;

/// <summary>
/// For testing (F10, only with the option "Developer keys"): change the party, the items and the switches of the story, and go
/// to any map. The places come from the file mods/Common/places.csv.
/// </summary>
public class DebugMenu : ModalDialog
{
    enum Tab { Party, Items, Switches, Places, Here, Story, Other }

    const int MenuWidth = 340;
    const int Rows = 7;
    static readonly string[] Letters = ["A-C", "D-G", "H-L", "M-P", "Q-S", "T-Z"];
    static readonly int[] Amounts = [1, 5, 20, 99];
    static readonly (string Name, Base.Item Id)[] Items = Enum.GetValues<Base.Item>().Select(x => (Split(x.ToString()), x)).OrderBy(x => x.Item1, StringComparer.OrdinalIgnoreCase).ToArray();
    static readonly (string Name, Base.Switch Id)[] Switches = Enum.GetValues<Base.Switch>().Distinct().Select(x => (Split(x.ToString()), x)).OrderBy(x => x.Item1, StringComparer.OrdinalIgnoreCase).ToArray();

    static Tab _tab; // Opens again where it was closed
    static int _letters;
    static int _page;
    static int _amount;
    static bool _isRemoving;
    int _x = -1, _y; // Goal of the tab Here
    static int _chapter = -1;
    StoryGuide _story;
    (string Name, MapId Map, byte X, byte Y)[] _places = [];
    string _message = "";
    int _version = 1;

    public event EventHandler Closed;

    public DebugMenu() : base(DialogPositioning.Center, 20)
    {
        On<UiRightClickEvent>(e => { Close(); e.Propagating = false; });
        On<CloseWindowEvent>(e => { Close(); e.Propagating = false; });
        On<UiScrollEvent>(e => Turn(e.Delta > 0 ? -1 : 1));
    }

    static string Split(string name) // "TorchBig2" -> "Torch Big 2"
    {
        var result = new StringBuilder();
        for (int i = 0; i < name.Length; i++)
        {
            char c = name[i];
            if (i > 0 && (char.IsUpper(c) && !char.IsUpper(name[i - 1]) || char.IsDigit(c) && char.IsLetter(name[i - 1])))
                result.Append(' ');
            result.Append(c);
        }

        return result.ToString();
    }

    protected override void Subscribed()
    {
        base.Subscribed();
        _places = LoadPlaces();
        Rebuild();
    }

    (string, MapId, byte, byte)[] LoadPlaces()
    {
        var path = Resolve<IPathResolver>().ResolvePath("$(MODS)/Common/places.csv");
        var disk = Resolve<IFileSystem>();
        if (!disk.FileExists(path))
            return [];

        try
        {
            var result = new List<(string, MapId, byte, byte)>();
            foreach (var line in disk.ReadAllLines(path).Skip(1)) // The first line has the names of the columns
            {
                var cells = line.Split(line.Contains(';', StringComparison.Ordinal) ? ';' : ',');
                if (cells.Length >= 4
                    && int.TryParse(cells[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out int map)
                    && byte.TryParse(cells[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out byte x)
                    && byte.TryParse(cells[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out byte y))
                {
                    result.Add((cells[3].Trim(' ', '"'), new MapId(map), x, y));
                }
            }

            return result.ToArray();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Warn($"places.csv can't be read, is it open in Excel? {e.Message}");
            return [];
        }
    }

    void Rebuild()
    {
        RemoveAllChildren();
        _version++;
        var elements = new List<IUiElement>
        {
            new Spacing(MenuWidth, 2),
            new BoldHeader(new SimpleText("Debug menu").Fat().Center()),
            new Spacing(0, 1)
        };
        foreach (var tabs in Enum.GetValues<Tab>().Chunk(4))
            elements.Add(Row(tabs.Select(x => ((string, Action))(Mark(x.ToString(), x == _tab), () => Open(x)))));

        if (_tab is Tab.Items or Tab.Switches or Tab.Places)
            elements.Add(Row(Letters.Select((x, i) => ((string, Action))(Mark(x, i == _letters), () => { _letters = i; _page = 0; Rebuild(); }))));

        elements.Add(new Spacing(0, 2));
        switch (_tab)
        {
            case Tab.Party: AddParty(elements); break;
            case Tab.Items:
                elements.Add(Row([
                    (_isRemoving ? "Take away" : "Add", () => { _isRemoving = !_isRemoving; Rebuild(); }),
                    ($"Amount: {Amounts[_amount]}", () => { _amount = (_amount + 1) % Amounts.Length; Rebuild(); })
                ]));
                elements.Add(new Spacing(0, 3));
                AddList(elements, Filter(Items, x => x.Name), 3, x => () => x.Name, x => ChangeItem(x.Id, x.Name));
                break;
            case Tab.Switches:
                AddList(elements, Filter(Switches, x => x.Name), 2, x => () => $"{(Resolve<IGameState>().GetSwitch(x.Id) ? "ON" : "off")}  {x.Name}", x =>
                {
                    Raise(new SwitchEvent(SwitchOperation.Toggle, x.Id, 0));
                    Show($"{x.Name}: {(Resolve<IGameState>().GetSwitch(x.Id) ? "on" : "off")}");
                });
                break;
            case Tab.Places:
                AddList(elements, Filter(_places, x => x.Name), 3, x => () => x.Name, x =>
                {
                    var exchange = Exchange; // Gone after closing
                    Close(); // First, so that the clock runs again
                    exchange.Raise(new TeleportEvent(x.Map, x.X, x.Y, Direction.Unchanged, 255, 0), null);
                });
                break;
            case Tab.Here: AddHere(elements); break;
            case Tab.Story: AddStory(elements); break;
            case Tab.Other: AddOther(elements); break;
        }

        elements.Add(new Spacing(0, 3));
        elements.Add(new UiText(new DynamicText(() => [new TextBlock(_message.Length > 0 ? _message : " ") { Alignment = TextAlignment.Center }], _ => _version)));
        elements.Add(new Spacing(0, 2));
        elements.Add(new Button("Close").OnClick(Close));
        elements.Add(new Spacing(0, 2));
        AttachChild(new DialogFrame(new VerticalStacker(elements)) { Background = DialogFrameBackgroundStyle.MainMenuPattern });
    }

    static string Mark(string name, bool isActive) => isActive ? $"> {name} <" : name;

    void Open(Tab tab)
    {
        if (_tab == tab)
            return;
        _tab = tab;
        _page = 0;
        _message = "";
        Rebuild();
    }

    void Show(string message)
    {
        _message = message;
        _version++;
    }

    static HorizontalStacker Row(IEnumerable<(string Name, Action Action)> buttons)
    {
        var list = buttons.ToArray();
        return new HorizontalStacker(list.Select(IUiElement (x) => new FixedWidth(MenuWidth / list.Length, new Button(x.Name).OnClick(x.Action))).ToArray());
    }

    static T[] Filter<T>(IEnumerable<T> all, Func<T, string> getName)
    {
        char from = Letters[_letters][0], to = Letters[_letters][2];
        return all.Where(x =>
        {
            var name = getName(x);
            char first = name.Length == 0 ? 'Z' : char.ToUpperInvariant(name[0]);
            return first >= from && first <= to || first is < 'A' or > 'Z' && _letters == Letters.Length - 1;
        }).ToArray();
    }

    void Turn(int direction)
    {
        _page += direction; // Checked in AddList
        Rebuild();
    }

    void AddList<T>(List<IUiElement> elements, T[] items, int columns, Func<T, Func<string>> getText, Action<T> action, int rows = Rows)
    {
        int width = MenuWidth / columns, maxLength = width / 6;
        int pageSize = rows * columns, pages = Math.Max(1, (items.Length + pageSize - 1) / pageSize);
        _page = Math.Clamp(_page, 0, pages - 1);
        for (int row = 0; row < rows; row++)
        {
            var line = new List<IUiElement>();
            for (int column = 0; column < columns; column++)
            {
                int index = _page * pageSize + column * rows + row;
                if (index >= items.Length)
                    continue;

                var item = items[index];
                var text = getText(item);
                line.Add(new FixedWidth(width, new Button(new DynamicText(
                    () => [new TextBlock(Shorten(text(), maxLength)) { Alignment = TextAlignment.Center }], _ => _version)).OnClick(() => action(item))));
            }

            if (line.Count > 0)
                elements.Add(new HorizontalStacker(line.ToArray()));
        }

        if (items.Length == 0)
            elements.Add(new SimpleText("Nothing here").Center());
        if (pages > 1)
            elements.Add(Row([("<", () => Turn(-1)), ($"{_page + 1} / {pages}", () => { }), (">", () => Turn(1))]));
    }

    static string Shorten(string text, int length) => text.Length <= length ? text : text[..(length - 2)] + "..";

    void AddParty(List<IUiElement> elements)
    {
        foreach (var pair in Enum.GetValues<Base.PartyMember>().Chunk(2))
        {
            elements.Add(Row(pair.Select(member =>
            {
                PartyMemberId id = member;
                bool isIn = TryResolve<IParty>()?.StatusBarOrder.Any(x => x.Id == id) == true;
                return ((string, Action))($"{member}: {(isIn ? "take away" : "add")}", () => ChangeParty(id, member.ToString(), isIn));
            })));
        }
    }

    void ChangeParty(PartyMemberId id, string name, bool isIn)
    {
        var party = Resolve<IParty>();
        if (isIn && party.StatusBarOrder.Count == 1)
        {
            Show("Somebody has to stay");
            return;
        }

        if (isIn)
            Raise(new RemovePartyMemberEvent(id, 0, 0));
        else
            Raise(new AddPartyMemberEvent(id, NumericOperation.SetAmount, 0));

        bool isInNow = party.StatusBarOrder.Any(x => x.Id == id);
        _message = isInNow == isIn ? $"{name}: not possible, the party is full" : isInNow ? $"{name} has joined" : $"{name} has left";
        Rebuild();
    }

    void ChangeItem(ItemId id, string name)
    {
        int amount = Amounts[_amount];
        Raise(new ChangeItemEvent(Base.Target.Leader, id, _isRemoving ? NumericOperation.SubtractAmount : NumericOperation.AddAmount, (ushort)amount));
        Show($"{(_isRemoving ? "Taken from" : "Given to")} the leader: {amount} x {name}");
    }

    // Where am I, go to any tile of this map, and all things that can happen on it. A click on one of them puts the party
    // on the tile beside it, so that one step or one click is enough to test it.
    void AddHere(List<IUiElement> elements)
    {
        var map = Resolve<IMapManager>().Current;
        if (map?.MapData is not BaseMapData data)
        {
            elements.Add(new SimpleText("No map").Center());
            return;
        }

        var (partyX, partyY) = GetPartyTile(map.MapType);
        if (_x < 0)
            (_x, _y) = (partyX, partyY);

        elements.Add(new SimpleText($"Map {map.MapId.Id}: {map.MapId.ToString().Replace("Map.", "", StringComparison.Ordinal)}. The party is at {partyX} / {partyY}").Center());
        elements.Add(Row([
            ("-10", () => Move(-10, 0)), ("-1", () => Move(-1, 0)), ($"X = {_x}", () => { }), ("+1", () => Move(1, 0)), ("+10", () => Move(10, 0))]));
        elements.Add(Row([
            ("-10", () => Move(0, -10)), ("-1", () => Move(0, -1)), ($"Y = {_y}", () => { }), ("+1", () => Move(0, 1)), ("+10", () => Move(0, 10))]));
        elements.Add(Row([("Go there", () => Jump(_x, _y))]));
        elements.Add(new Spacing(0, 1));

        var zones = new List<MapEventZone>();
        for (int i = 0; i < data.Width * data.Height; i++)
        {
            // Everything can be looked at, that would only make the list long. Of an area with the same events one tile is enough
            if (data.GetZone(i) is { Node: not null } zone
                && (zone.Trigger & ~TriggerTypes.Examine) != 0
                && zones.All(x => x.Node.Id != zone.Node.Id))
                zones.Add(zone);
        }

        AddList(elements, zones.ToArray(), 2, x => () => $"{x.X}/{x.Y} {Shorten((x.Trigger & ~TriggerTypes.Examine).ToString(), 10)}: {Describe(x.Node)}", x =>
        {
            var (goalX, goalY) = FindTileBeside(data, x.X, x.Y);
            Jump(goalX, goalY);
        }, 5);
        return;

        void Move(int x, int y)
        {
            _x = Math.Clamp(_x + x, 0, data.Width - 1);
            _y = Math.Clamp(_y + y, 0, data.Height - 1);
            Rebuild();
        }

        void Jump(int x, int y)
        {
            var exchange = Exchange; // Gone after closing
            Close(); // First, so that the clock runs again
            exchange.Raise(new TeleportEvent(map.MapId, (byte)x, (byte)y, Direction.Unchanged, 255, 0), null);
        }
    }

    // The most important thing that can happen in these events
    static string Describe(IEventNode start)
    {
        var seen = new HashSet<ushort>();
        var open = new Queue<IEventNode>();
        IEvent best = null;
        int bestRank = int.MaxValue;
        open.Enqueue(start);
        while (open.TryDequeue(out var node))
        {
            if (node == null || !seen.Add(node.Id))
                continue;

            int rank = node.Event switch
            {
                TeleportEvent => 0,
                EncounterEvent => 1,
                AddPartyMemberEvent => 2,
                DoScriptEvent => 3,
                StartDialogueEvent => 4,
                ILockedInventoryEvent => 5,
                TrapEvent => 6,
                PlaceActionEvent => 7,
                PromptPlayerEvent => 8,
                ChangeIconEvent => 9,
                SwitchEvent => 10,
                QueryEvent => 99,
                _ => 20
            };
            if (rank < bestRank)
                (best, bestRank) = (node.Event, rank);

            open.Enqueue(node.Next);
            if (node is IBranchNode branch)
                open.Enqueue(branch.NextIfFalse);
        }

        return best switch
        {
            TeleportEvent { MapId.IsNone: true } e => $"to {e.X}/{e.Y}",
            TeleportEvent e => $"to {Split(e.MapId.ToString().Replace("Map.", "", StringComparison.Ordinal))}",
            EncounterEvent => "fight",
            _ => (best ?? start.Event).ToString()
        };
    }

    (int X, int Y) GetPartyTile(MapType type)
    {
        if (TryResolve<IParty>()?.Leader?.GetPosition() is not { } position)
            return (0, 0);

        return type == MapType.ThreeD
            ? ((int)MathF.Floor(position.X), (int)MathF.Floor(position.Z))
            : ((int)MathF.Round(position.X), (int)MathF.Round(position.Y));
    }

    // A free tile without events of its own, if there is one
    (int X, int Y) FindTileBeside(BaseMapData data, int x, int y) => FindTileBeside(data, x, y, TryResolve<ICollisionManager>());

    internal static (int X, int Y) FindTileBeside(BaseMapData data, int x, int y, ICollisionManager collisions)
    {
        for (int distance = 1; distance <= 3; distance++)
        {
            foreach (var (dx, dy) in new[] { (0, 1), (1, 0), (-1, 0), (0, -1), (1, 1), (-1, 1), (1, -1), (-1, -1) })
            {
                int nx = x + dx * distance, ny = y + dy * distance;
                if (nx < 1 || ny < 1 || nx >= data.Width - 1 || ny >= data.Height - 1
                    || data.GetZone(nx, ny) is { Node: not null } zone && (zone.Trigger & TriggerTypes.Normal) != 0
                    || collisions?.IsOccupied(nx, ny, nx, ny) == true)
                    continue;

                return (nx, ny);
            }
        }

        return (x, y);
    }

    // All steps of the story, what is done and what is possible now. A click goes there, the button beside it explains the step.
    void AddStory(List<IUiElement> elements)
    {
        _story ??= StoryGuide.Load(Resolve<IPathResolver>(), Resolve<IFileSystem>(), x => Warn(x));
        var steps = _story.Steps;
        if (steps.Count == 0)
        {
            elements.Add(new SimpleText("The file mods/Common/story.csv is missing").Center());
            return;
        }

        var states = _story.GetStates(Resolve<IGameState>(), x => Warn(x));
        var chapters = steps.Select(x => x.Chapter).Distinct().ToArray();
        if (_chapter < 0 || _chapter >= chapters.Length) // First time: the chapter where the party is
        {
            int now = Enumerable.Range(0, steps.Count).Where(i => steps[i].Kind != StoryKind.Optional && states[i] == StoryState.Possible).DefaultIfEmpty(steps.Count - 1).First();
            _chapter = Array.IndexOf(chapters, steps[now].Chapter);
        }

        elements.Add(Row(chapters.Select((x, i) => ((string, Action))(i == _chapter ? $">{i + 1}<" : $"{i + 1}", () => { _chapter = i; _page = 0; _message = ""; Rebuild(); }))));
        elements.Add(new Spacing(0, 2));
        elements.Add(new SimpleText($"{chapters[_chapter]}: yellow is possible now").Center());
        elements.Add(new Spacing(0, 2));

        var list = Enumerable.Range(0, steps.Count).Where(i => steps[i].Chapter == chapters[_chapter]).ToArray();
        const int rows = 6, helpWidth = 26;
        int pages = Math.Max(1, (list.Length + rows - 1) / rows);
        _page = Math.Clamp(_page, 0, pages - 1);
        foreach (var i in list.Skip(_page * rows).Take(rows))
        {
            var step = steps[i];
            InkId ink = states[i] switch
            {
                StoryState.Done => Base.Ink.White,
                StoryState.Possible => Base.Ink.Yellow,
                _ => Base.Ink.Gray
            };
            var title = step.Kind == StoryKind.Optional ? $"({step.Title})" : step.Title;
            if (states[i] == StoryState.Done)
                title += " - done";
            elements.Add(new HorizontalStacker(
                new FixedWidth(MenuWidth - helpWidth, new Button(new DynamicText(() => [new TextBlock(title) { Alignment = TextAlignment.Center, InkId = ink }], _ => 1)).OnClick(() =>
                {
                    var exchange = Exchange; // Gone after closing
                    Close(); // First, so that the clock runs again
                    exchange.Raise(new GoToStoryStepEvent(step.Map, step.X, step.Y), null);
                })),
                new FixedWidth(helpWidth, new Button("?").OnClick(() => Show(
                    $"{Name(states[i])}, map {step.Map.Id}, {step.X} / {step.Y}. {step.Hint}")))));
        }

        if (pages > 1)
            elements.Add(Row([("<", () => Turn(-1)), ($"{_page + 1} / {pages}", () => { }), (">", () => Turn(1))]));
        return;

        static string Name(StoryState state) => state switch
        {
            StoryState.Done => "Done",
            StoryState.Possible => "Possible now",
            StoryState.Unknown => "Optional, not known if it is done",
            _ => "Not possible yet"
        };
    }

    void AddOther(List<IUiElement> elements)
    {
        Add("Heal everybody", () =>
        {
            Change(ChangeProperty.Health, NumericOperation.SetToMaximum, 0);
            Change(ChangeProperty.Mana, NumericOperation.SetToMaximum, 0);
        });
        Add("100 gold for the leader", () => Raise(new DataChangeEvent(Base.Target.Leader, ChangeProperty.Gold, NumericOperation.AddAmount, 1000))); // In tenths
        Add("20 food for everybody", () => Change(ChangeProperty.Food, NumericOperation.AddAmount, 20));
        Add("1000 experience for everybody", () => Change(ChangeProperty.Experience, NumericOperation.AddAmount, 1000));
        Add("One hour later", () => Raise(new ModifyHoursEvent(NumericOperation.AddAmount, 1)));
        Add("Six hours later", () => Raise(new ModifyHoursEvent(NumericOperation.AddAmount, 6)));
        Add("Walk through walls: on / off", () => Raise(new NoClipEvent()));
        return;

        void Add(string name, Action action) => elements.Add(Row([(name, () => { action(); Show($"Done: {name}"); })]));
        void Change(ChangeProperty property, NumericOperation operation, ushort amount) =>
            Raise(new DataChangeEvent(Base.Target.Everyone, property, operation, amount));
    }

    public void Close()
    {
        Remove();
        Closed?.Invoke(this, EventArgs.Empty);
    }
}

[Event("debug_menu", "Developer keys: change the party, items and switches, go to any map")]
public class ShowDebugMenuEvent : Event { }

/// <summary>To a free tile beside this place. The place itself could start a fight or a scene at once</summary>
[Event("go_to_story_step", "Developer keys: go beside a place of the story")]
public class GoToStoryStepEvent : Event
{
    public GoToStoryStepEvent(MapId map, byte x, byte y) { Map = map; X = x; Y = y; }
    [EventPart("map")] public MapId Map { get; }
    [EventPart("x")] public byte X { get; }
    [EventPart("y")] public byte Y { get; }
}

[Event("story_states", "Writes the state of every step of the story into the log")]
public class ShowStoryStatesEvent : Event { }

/// <summary>Opens and closes the debug menu</summary>
public class DebugMenuManager : GameComponent
{
    DebugMenu _menu;

    public DebugMenuManager()
    {
        On<ShowDebugMenuEvent>(_ => Toggle());
        On<GoToStoryStepEvent>(GoTo);
        On<ShowStoryStatesEvent>(_ =>
        {
            var story = StoryGuide.Load(Resolve<IPathResolver>(), Resolve<IFileSystem>(), x => Warn(x));
            var states = story.GetStates(Resolve<IGameState>(), x => Warn(x));
            Info("Story: " + string.Join(" ", story.Steps.Zip(states, (step, state) => $"{step.Id}={state}")));
        });
    }

    void GoTo(GoToStoryStepEvent e)
    {
        // The free tiles are only known when the map is loaded, so there are two jumps: into the corner and beside the place
        if (Resolve<IMapManager>().Current?.MapId != e.Map)
            Raise(new TeleportEvent(e.Map, 1, 1, Direction.Unchanged, 255, 0));

        if (Resolve<IMapManager>().Current is not { } map || map.MapId != e.Map || map.MapData is not BaseMapData data)
            return;

        var (x, y) = DebugMenu.FindTileBeside(data, e.X, e.Y, TryResolve<ICollisionManager>());
        Raise(new TeleportEvent(e.Map, (byte)x, (byte)y, Direction.Unchanged, 255, 0));
    }

    void Toggle()
    {
        if (_menu != null)
        {
            _menu.Close();
            return;
        }

        if (!ReadVar(V.Game.Ui.DeveloperKeys)
            || TryResolve<IGameState>() is not { Loaded: true }
            || TryResolve<ISceneManager>()?.ActiveSceneId is not (Scenes.SceneId.World2D or Scenes.SceneId.World3D)
            || TryResolve<IConversationManager>()?.Conversation != null)
            return;

        _menu = new DebugMenu();
        _menu.Closed += (_, _) =>
        {
            _menu = null;
            Raise(new StartClockEvent());
        };
        Raise(new StopClockEvent());
        Exchange.Attach(_menu);
    }
}
