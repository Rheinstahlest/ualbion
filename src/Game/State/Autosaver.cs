using System;
using System.Globalization;
using System.IO;
using UAlbion.Config;
using UAlbion.Core;
using UAlbion.Core.Events;
using UAlbion.Formats.Assets.Save;
using UAlbion.Game.Events;
using UAlbion.Game.Gui;
using UAlbion.Game.Gui.Text;
using UAlbion.Game.Scenes;
using UAlbion.Game.Text;

namespace UAlbion.Game.State;

/// <summary>
/// QoL: saves by itself after the party has come to another map and every ten minutes, and saves and loads with a key
/// (Ctrl+F5 / Ctrl+F9 in mods/Common/input.json). The places are described in <see cref="SaveSlots"/>.
/// A saved game doesn't contain running events, so nothing is ever saved in the middle of a scene, a conversation or a
/// fight: after loading, the rest of it would be missing.
/// </summary>
public class Autosaver : GameComponent
{
    const float Interval = 10 * 60; // Seconds
    const float CalmSeconds = 1; // The events of a new map can start a moment later
    const float WorthSaving = 10; // Seconds
    const double SlotMinutes = 5; // Going in and out of a house shouldn't use up all places at once

    ushort _slot;
    DateTime _slotSince;
    float _sinceSave;
    float _calm;
    float _played; // Seconds since the last time that something was saved or loaded
    bool _wasCalm; // Before the menu was opened
    bool _isDue;
    bool _hasFailed; // Tell it only once, not after every map

    public Autosaver()
    {
        On<MapInitEvent>(e =>
        {
            _calm = 0;
            if (!e.FromSavedGame)
                _isDue = true;
        });

        // Another game: don't replace the autosave of the one before
        On<LoadGameEvent>(_ => Restart());
        On<NewGameEvent>(_ => Restart());
        On<EngineUpdateEvent>(e => Update(e.DeltaSeconds));
        On<QuickSaveEvent>(_ => QuickSave());
        On<QuickLoadEvent>(_ => QuickLoad());
        On<GameSavedEvent>(OnSaved);
        On<QuitEvent>(_ => SaveBeforeEnd());
        On<SaveBeforeEndEvent>(_ => SaveBeforeEnd()); // The window was closed
    }

    void Restart()
    {
        _slot = 0;
        _sinceSave = 0;
        _calm = 0;
        _isDue = false;
        _played = 0;
        _wasCalm = false;
    }

    // The player walks around freely. The clock stands still during messages, scenes, conversations and in the menus.
    bool IsCalm =>
        TryResolve<IGameState>() is { Loaded: true } state
        && !state.MapId.IsNone
        && TryResolve<ISceneManager>()?.ActiveSceneId is SceneId.World2D or SceneId.World3D
        && TryResolve<IClock>() is { IsRunning: true }
        && TryResolve<IDialogManager>() is not { IsDialogOpen: true }
        && TryResolve<IConversationManager>()?.Conversation == null
        && TryResolve<IEventManager>() is not { Contexts.Count: > 0 };

    void Update(float seconds)
    {
        bool isCalm = IsCalm;
        if (TryResolve<ISceneManager>()?.ActiveSceneId != SceneId.MainMenu)
            _wasCalm = isCalm;

        if (!isCalm)
        {
            _calm = 0;
            return;
        }

        _calm += seconds;
        _played += seconds;
        _sinceSave += seconds;
        if (_calm < CalmSeconds || !_isDue && _sinceSave < Interval)
            return;

        _isDue = false;
        _sinceSave = 0;
        Autosave();
    }

    void Autosave()
    {
        if (!ReadVar(V.Game.Ui.Autosave))
            return;

        if (_slot == 0 || (DateTime.UtcNow - _slotSince).TotalMinutes >= SlotMinutes)
        {
            _slot = SaveSlots.GetNextAutosave(Resolve<IPathResolver>());
            _slotSince = DateTime.UtcNow;
        }

        Raise(new SaveGameEvent(_slot, GetName("Autosave")));
    }

    void SaveBeforeEnd()
    {
        if (_wasCalm && _played >= WorthSaving && TryResolve<IGameState>() is { Loaded: true })
            Autosave();
    }

    string GetName(string kind)
    {
        var time = Resolve<IGameState>().Time;
        return string.Create(CultureInfo.InvariantCulture, $"{kind}, day {(time.Date - SavedGame.Epoch).Days + 1}, {time:HH:mm}");
    }

    void QuickSave()
    {
        if (IsCalm)
            Raise(new SaveGameEvent(SaveSlots.Quicksave, GetName("Quicksave")));
        else if (TryResolve<IGameState>() is { Loaded: true })
            Show("The game can't be saved right now");
    }

    void QuickLoad()
    {
        if (File.Exists(SaveSlots.GetPath(Resolve<IPathResolver>(), SaveSlots.Quicksave)))
            Raise(new LoadGameEvent(SaveSlots.Quicksave));
        else
            Show("There is no quicksave yet: Ctrl+F5");
    }

    void OnSaved(GameSavedEvent e)
    {
        if (e.Error == null)
        {
            _hasFailed = false;
            _sinceSave = 0;
            _played = 0;
            if (e.Id == SaveSlots.Quicksave)
                Show("Game saved");
            return;
        }

        if (SaveSlots.IsAutosave(e.Id) && _hasFailed)
            return;

        _hasFailed = true;
        Raise(new ShowMessageWindowEvent(new LiteralText($"The game could not be saved: {e.Error}")));
    }

    void Show(string text) => Raise(new DescriptionTextEvent(new LiteralText(text)));
}
