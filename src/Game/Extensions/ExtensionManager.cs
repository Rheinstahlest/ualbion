using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using UAlbion.Api;
using UAlbion.Api.Eventing;
using UAlbion.Api.Settings;
using UAlbion.Config;
using UAlbion.Core.Events;
using UAlbion.Formats.Ids;
using UAlbion.Formats.MapEvents;
using UAlbion.Game.Events;
using UAlbion.Core;
using UAlbion.Game.Gui.Dialogs;
using UAlbion.Game.Scenes;
using UAlbion.Game.State;
using UAlbion.Game.Text;

namespace UAlbion.Game.Extensions;

/// <summary>Runs the rules of the extensions that are switched on, and shows their diary</summary>
public class ExtensionManager : GameServiceComponent<IExtensionManager>, IExtensionManager
{
    const string Say = "say ";
    readonly HashSet<string> _triggers = []; // What has happened since the rules were looked at the last time
    List<Extension> _extensions;
    StoryGuide _story;
    DiaryDialog _diary;
    HashSet<string> _knownSteps; // null = a game was just loaded, its steps are no news
    bool _isRunning;

    public ExtensionManager()
    {
        On<ReloadExtensionsEvent>(_ =>
        {
            _extensions = null;
            _story = null;
            Info($"{Extensions.Count} mods: {string.Join(", ", Extensions.Select(x => x.Name))}");
        });
        On<ShowDiaryEvent>(_ => ToggleDiary());
        On<MapInitEvent>(e =>
        {
            if (e.FromSavedGame)
                _knownSteps = null;
            else
                _triggers.Add("map");
        });
        On<EngineUpdateEvent>(e =>
        {
            // Only if nothing else is going on. The scenes and conversations of the game stop the clock.
            if (_triggers.Count == 0 || _isRunning || !IsOnMap || TryResolve<IClock>() is not { IsRunning: true })
                return;

            var triggers = _triggers.ToList();
            _triggers.Clear();
            _ = Run(triggers);
        });
        On<MinuteElapsedEvent>(_ => { CheckDiary(); _triggers.Add("minute"); });
        On<HourElapsedEvent>(_ => _triggers.Add("hour"));
        On<AbortEventChainsEvent>(_ => _triggers.Clear()); // A game is loaded
        OnAsync<TestExtensionEvent>(async e =>
        {
            var extension = Extensions.FirstOrDefault(x => string.Equals(x.Name, e.Name, StringComparison.OrdinalIgnoreCase));
            if (extension == null || e.Rule < 0 || e.Rule >= extension.Rules.Count)
                Error($"There is no rule {e.Rule} in the mod {e.Name}");
            else
                await Run(extension, extension.Rules[e.Rule]);
        });
    }

    public IReadOnlyList<Extension> Extensions
    {
        get
        {
            if (_extensions != null)
                return _extensions;

            _extensions = Extension.LoadAll(Resolve<IPathResolver>(), Resolve<IFileSystem>(), Resolve<IJsonUtil>(), x => Warn(x));
            foreach (var extension in _extensions) // Mistakes are shown at once and not only when the rule is used
            foreach (var line in extension.Rules.SelectMany(x => x.Do))
                if (!line.StartsWith(Say, StringComparison.OrdinalIgnoreCase) && Event.Parse(line, out var error) == null)
                    Warn($"{extension.Name}: \"{line}\" is not an event of the game. {error}");

            return _extensions;
        }
    }

    IVarSet Settings => Resolve<IVarSet>();
    StoryGuide Story => _story ??= StoryGuide.Load(Resolve<IPathResolver>(), Resolve<IFileSystem>(), x => Warn(x));
    Extension Diary => Extensions.FirstOrDefault(x => x.IsDiary && x.IsActive(Settings));
    public void SettingsChanged() => _knownSteps = null;

    bool IsOnMap =>
        TryResolve<IGameState>() is { Loaded: true }
        && TryResolve<ISceneManager>()?.ActiveSceneId is SceneId.World2D or SceneId.World3D;

    bool Check(Extension extension, string condition)
    {
        var state = TryResolve<IGameState>();
        return state != null && StoryGuide.Check(condition, state, x => Warn($"{extension.Name}: {x}"), option =>
        {
            var parts = option.Split('=', 2);
            var value = extension.Get(Settings, parts[0]);
            if (value == null)
                Warn($"{extension.Name}: there is no option {parts[0]}");
            return string.Equals(value, parts.Length > 1 ? parts[1] : "On", StringComparison.OrdinalIgnoreCase);
        });
    }

    async AlbionTask Run(List<string> triggers)
    {
        foreach (var extension in Extensions)
        {
            if (!extension.IsActive(Settings))
                continue;

            foreach (var rule in extension.Rules)
            {
                if (!triggers.Contains(rule.On, StringComparer.OrdinalIgnoreCase)
                    || rule.Once > 0 && Resolve<IGameState>().GetSwitch(new SwitchId(rule.Once))
                    || !Check(extension, rule.If))
                    continue;

                await Run(extension, rule);
                if (!IsOnMap)
                    return;
            }
        }
    }

    async AlbionTask Run(Extension extension, ExtensionRule rule)
    {
        _isRunning = true;
        Raise(StopClockEvent.Instance);
        try
        {
            if (rule.Once > 0) // First, because the rule may load a map
                await RaiseA((IEvent)new SwitchEvent(SwitchOperation.Set, new SwitchId(rule.Once), 0));

            foreach (var line in rule.Do)
            {
                if (line.StartsWith(Say, StringComparison.OrdinalIgnoreCase))
                {
                    await ShowText(extension, line[Say.Length..].Trim());
                    continue;
                }

                var action = Event.Parse(line, out var error);
                if (action == null)
                    Error($"{extension.Name}: \"{line}\" is not an event of the game. {error}");
                else
                    await RaiseA(action);
            }
        }
        finally
        {
            _isRunning = false;
            Raise(StartClockEvent.Instance);
        }
    }

    async AlbionTask ShowText(Extension extension, string id)
    {
        SpriteId portrait = default;
        int colon = id.IndexOf(':', StringComparison.Ordinal);
        if (colon > 0 && Enum.TryParse<Base.PartyMember>(id[..colon].Trim(), true, out var speaker))
        {
            portrait = Resolve<IGameState>().GetSheet(((PartyMemberId)speaker).ToSheet())?.PortraitId ?? default;
            id = id[(colon + 1)..].Trim();
        }

        var text = ExtensionText.Find(extension.GetTexts(extension.GetLanguage(Settings)), id, x => Check(extension, x));
        var dialog = new TextDialog(new LiteralText(text?.Text ?? id), portrait);
        Exchange.Attach(dialog);
        await dialog.Task;
    }

    HashSet<string> GetDoneSteps()
    {
        var states = Story.GetStates(Resolve<IGameState>(), x => Warn(x));
        return Story.Steps.Where((_, i) => states[i] == StoryState.Done).Select(x => x.Id).ToHashSet();
    }

    void CheckDiary()
    {
        if (Diary is not { } diary || !IsOnMap)
        {
            _knownSteps = null;
            return;
        }

        var steps = GetDoneSteps();
        if (_knownSteps != null && diary.Get(Settings, "Message") is null or "On")
        {
            var texts = diary.GetTexts(diary.GetLanguage(Settings));
            bool isNew = _knownSteps != null && steps.Any(x => !_knownSteps.Contains(x) && ExtensionText.Find(texts, x, y => Check(diary, y)) != null);
            if (isNew && ExtensionText.Find(texts, "New", y => Check(diary, y)) is { } message)
                Raise(new DescriptionTextEvent(new LiteralText(message.Text)));
        }

        _knownSteps = steps;
    }

    void ToggleDiary()
    {
        if (_diary != null)
        {
            _diary.Close();
            return;
        }

        if (Diary is not { } diary || _isRunning || !IsOnMap)
            return;

        var states = Story.GetStates(Resolve<IGameState>(), x => Warn(x));
        var texts = diary.GetTexts(diary.GetLanguage(Settings));
        var pages = DiaryPages.Create(
            Story.Steps, states, id => ExtensionText.Find(texts, id, x => Check(diary, x)),
            diary.Get(Settings, "Thoughts") != "Off", diary.Get(Settings, "Sketches") != "Off");

        _diary = new DiaryDialog(pages, id => ExtensionText.Find(texts, id, x => Check(diary, x))?.Text);
        _diary.Closed += (_, _) =>
        {
            _diary = null;
            Raise(StartClockEvent.Instance);
        };
        Raise(StopClockEvent.Instance);
        Exchange.Attach(_diary);
    }
}
