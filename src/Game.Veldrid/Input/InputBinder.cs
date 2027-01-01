using System;
using System.Collections.Generic;
using System.Linq;
using Veldrid.Sdl2;
using UAlbion.Api.Eventing;
using UAlbion.Config;
using UAlbion.Core.Veldrid.Events;
using UAlbion.Formats.Config;
using UAlbion.Formats.Ids;
using UAlbion.Game.Events;
using UAlbion.Game.Events.Inventory;
using UAlbion.Game.Input;
using UAlbion.Game.Scenes;
using UAlbion.Game.State;

namespace UAlbion.Game.Veldrid.Input;

public class InputBinder : GameServiceComponent<IInputBinder>, IInputBinder
{
    sealed class BindingSet : Dictionary<InputMode, IDictionary<KeyBinding, string>> { }

    readonly BindingSet _bindings = new();
    readonly HashSet<Key> _pressedKeys = [];
    bool _scriptRunning;
    MapId _mapId = Base.Map.TestMapIskai;

    public bool IsAltPressed => _pressedKeys.Contains(Key.LeftAlt) || _pressedKeys.Contains(Key.RightAlt);
    public bool IsCtrlPressed => _pressedKeys.Contains(Key.LeftControl) || _pressedKeys.Contains(Key.RightControl);
    public bool IsShiftPressed => _pressedKeys.Contains(Key.LeftShift) || _pressedKeys.Contains(Key.RightShift);

    public InputBinder()
    {
        On<KeyboardInputEvent>(OnKeyboard);
        On<MouseInputEvent>(e =>
        {
            for (int i = 0; i < e.MouseEvents.Count; i++)
                if (e.MouseEvents[i].Down)
                    Raise(new AnyInputEvent(true));
        });
        On<ScriptRunningEvent>(e => _scriptRunning = e.IsRunning);
        On<RebindInputEvent>(_ => Rebind());
        On<LoadMapEvent>(e => _mapId = e.MapId);
        On<AssetUpdatedEvent>(e =>
        {
            if (e.Id == AssetId.From(Base.Special.InputConfig))
                Rebind();
        });
    }

    protected override void Subscribed() => Rebind();

    void Rebind()
    {
        var config = Assets.LoadInputConfig();
        if (config == null)
            throw new InvalidOperationException("Input config could not be loaded");

        _bindings.Clear();

        foreach (var rawMode in config.Bindings)
        {
            if (!_bindings.ContainsKey(rawMode.Key))
                _bindings.Add(rawMode.Key, new Dictionary<KeyBinding, string>());

            var mode = _bindings[rawMode.Key];
            foreach (var rawBinding in rawMode.Value)
            {
                var parts = rawBinding.Key.Split('+').Select(x => x.Trim().ToUpperInvariant()).ToArray();
                Key key = Key.Unknown;
                var modifiers = ModifierKeys.None;
                for (int i = 0; i < parts.Length; i++)
                {
                    if (i == parts.Length - 1)
                    {
                        key = int.TryParse(parts[i], out var numeric)
                            ? KeyHelper.KeyForDigit(numeric)
                            : Enum.Parse<Key>(parts[i], true);
                    }
                    else
                    {
                        if (!Enum.TryParse(parts[i], true, out ModifierKeys modifier))
                        {
                            modifier = parts[i].ToUpperInvariant() switch
                            {
                                "SHIFT" => ModifierKeys.LeftShift,
                                "ALT" => ModifierKeys.LeftAlt,
                                "CTRL" or "CONTROL" => ModifierKeys.LeftControl,
                                "WIN" or "GUI" => ModifierKeys.LeftGui,
                                _ => modifier
                            };
                        }

                        modifiers |= modifier;
                    }
                }

                if (key != Key.Unknown)
                    mode[new KeyBinding(key, modifiers)] = rawBinding.Value;
            }
        }
    }

    public IEnumerable<(InputMode, IEnumerable<(string, string)>)> Bindings
    {
        get
        {
            foreach (var mode in _bindings)
                yield return (mode.Key, mode.Value.Select(x => (x.Key.ToString(), x.Value)));
        }
    }

    ModifierKeys Modifiers
    {
        get
        {
            ModifierKeys m = ModifierKeys.None;
            if (IsShiftPressed) m |= ModifierKeys.LeftShift;
            if (IsCtrlPressed) m |= ModifierKeys.LeftControl;
            if (IsAltPressed) m |= ModifierKeys.LeftAlt;
            return m;
        }
    }

    // Things for testing that nobody should start by accident
    static readonly string[] DeveloperActions =
    [
        "noclip", "toggle_clock", "update ", "debug_", "!load", "load_map_prompt", "new_game", "push_scene Editor", "engine_flag",
        "toggle_underlay", "toggle_overlay", "camera_move", "e:run_renderdoc", "push_mouse_mode", "show_cockpit", "eng:layout"
    ];

    static bool IsDeveloperAction(string action) => Array.Exists(DeveloperActions, x => action.StartsWith(x, StringComparison.OrdinalIgnoreCase));

    // If some event should ever hang then the menu can still be opened by pressing the key several times
    readonly Queue<DateTime> _blockedPresses = new();
    bool IsPressedAgain()
    {
        var now = DateTime.UtcNow;
        _blockedPresses.Enqueue(now);
        while (_blockedPresses.Count > 0 && now - _blockedPresses.Peek() > TimeSpan.FromSeconds(3))
            _blockedPresses.Dequeue();

        if (_blockedPresses.Count < 5)
            return false;

        _blockedPresses.Clear();
        return true;
    }

    static bool IsModifier(Key key) =>
        key switch
        {
            Key.LeftControl or Key.RightControl
            or Key.LeftShift or Key.RightShift
            or Key.LeftAlt or Key.RightAlt
            or Key.LeftGui or Key.RightGui => true,
            _ => false
        };

    void OnKeyboard(KeyboardInputEvent e)
    {
        var inputManager = Resolve<IInputManager>();

        // e.KeyEvents is IReadOnlyList, so using foreach will allocate an enumerator
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < e.KeyEvents.Count; index++)
        {
            var keyEvent = e.KeyEvents[index];
            if (!keyEvent.Down)
            {
                _pressedKeys.Remove(keyEvent.Physical);
                continue;
            }

            _pressedKeys.Add(keyEvent.Physical);

            if (IsModifier(keyEvent.Physical))
                continue;

            Raise(new AnyInputEvent(false));

            var binding = new KeyBinding(keyEvent.Physical, keyEvent.Modifiers);
            if (inputManager.InputMode == InputMode.TextEntry)
                continue; // The keys belong to the text, e.g. space must not close the window behind it

            var mode = _bindings.ContainsKey(inputManager.InputMode) ? inputManager.InputMode : InputMode.Global;

            if (!_bindings[mode].TryGetValue(binding, out var action))
                if (!_bindings[InputMode.Global].TryGetValue(binding, out action))
                    continue;

            action = action.Trim();
            if (action.StartsWith('+')) // Continuous actions are handled later
                continue;

            if (IsDeveloperAction(action) && !ReadVar(V.Game.Ui.DeveloperKeys))
            {
                Info($"{keyEvent.Physical}: \"{action}\" is only available with the developer keys");
                continue;
            }

            if (action == "!loadprevmap")
            {
                _mapId = MapId.FromUInt32(_mapId.ToUInt32() - 1);
                Raise(new LoadMapEvent(_mapId));
                continue;
            }

            if (action == "!loadnextmap")
            {
                _mapId = MapId.FromUInt32(_mapId.ToUInt32() + 1);
                Raise(new LoadMapEvent(_mapId));
                continue;
            }

            var actionEvent = Event.Parse(action, out var error);
            if (_scriptRunning && actionEvent is PushSceneEvent { SceneId: SceneId.MainMenu })
            {
                // The original doesn't open the menu in the middle of a cutscene either. But at least the text can be closed.
                Info($"{keyEvent.Physical}: no menu during a cutscene");
                Raise(new DismissMessageEvent());
                continue;
            }

            if (inputManager.InputMode is InputMode.World2D or InputMode.World3D
                && actionEvent is PushSceneEvent { SceneId: SceneId.MainMenu } or SaveGameEvent
                && TryResolve<IEventManager>() is { Contexts.Count: > 0 }
                && !IsPressedAgain())
            {
                // The original doesn't open the menu while a text or a question is open. The rest of the events would be lost in the saved game.
                Info($"{keyEvent.Physical}: not while events are running");
                Raise(new DismissMessageEvent());
                continue;
            }

            if (actionEvent is PushSceneEvent { SceneId: SceneId.MainMenu } && TryResolve<IGameState>() is { Loaded: false })
                continue; // The menu comes by itself after the video

            if (actionEvent is InventoryOpenEvent or InventoryOpenPositionEvent
                && TryResolve<IEventManager>() is { Contexts.Count: > 0 })
            {
                // Nor the inventory during cutscenes and texts: the scene would go on behind it
                Info($"{keyEvent.Physical}: no inventory during a scene or a text");
                continue;
            }

            Raise(actionEvent ?? new LogEvent(LogLevel.Error, $"The action \"{action}\" could not be parsed: {error}"));
        }

        // Handle continuous bindings
        foreach (var key in _pressedKeys)
        {
            var binding = new KeyBinding(key, Modifiers);
            var mode = _bindings.ContainsKey(inputManager.InputMode) ? inputManager.InputMode : InputMode.Global;
            if (!_bindings[mode].TryGetValue(binding, out var action))
                if (!_bindings[InputMode.Global].TryGetValue(binding, out action))
                    continue;

            action = action.Trim();
            if (!action.StartsWith('+'))
                continue;

            if (IsDeveloperAction(action[1..]) && !ReadVar(V.Game.Ui.DeveloperKeys))
                continue;

            var actionEvent = Event.Parse(action[1..], out _);
            if (actionEvent != null)
                Raise(actionEvent);
        }
    }

    /*
    void OnUpdate(FastClockEvent fastClockEvent)
    {
        // TODO: Re-emit any held events
    }

    public bool GetKey(Key key) { return CurrentlyPressedKeys.Contains(key); }
    public bool GetKeyDown(Key key) { return NewKeysThisFrame.Contains(key); }
    public bool GetMouseButton(MouseButton button) { return CurrentlyPressedMouseButtons.Contains(button); }
    public bool GetMouseButtonDown(MouseButton button) { return NewMouseButtonsThisFrame.Contains(button); }
    */
}
