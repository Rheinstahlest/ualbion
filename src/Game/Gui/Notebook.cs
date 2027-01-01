using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UAlbion.Config;
using UAlbion.Core.Events;
using UAlbion.Game.Events;
using UAlbion.Game.Gui.Dialogs;
using UAlbion.Game.State;

namespace UAlbion.Game.Gui;

/// <summary>
/// Writes down all texts and conversations, e.g. to look up a code later (option). They are kept in the file
/// NOTEBOOK.TXT in the directory of the saved games, together for all saved games.
/// </summary>
public class Notebook : GameComponent
{
    const int MaxEntries = 2000;
    List<string> _entries;
    NotebookDialog _dialog;

    public Notebook()
    {
        On<TextShownEvent>(e =>
        {
            if (ReadVar(V.Game.Ui.Notebook))
                Add(e.Text);
        });
        On<ShowNotebookEvent>(_ => Toggle());
    }

    string FileName => Resolve<IPathResolver>().ResolvePath("$(SAVES)/NOTEBOOK.TXT");

    List<string> Load()
    {
        if (_entries != null)
            return _entries;

        try { _entries = File.Exists(FileName) ? File.ReadLines(FileName).TakeLast(MaxEntries).ToList() : []; }
        catch (IOException e)
        {
            Error($"Could not read the notebook: {e.Message}");
            _entries = [];
        }

        return _entries;
    }

    void Add(string text)
    {
        text = text?.ReplaceLineEndings(" ").Trim();
        if (string.IsNullOrEmpty(text))
            return;

        var place = TryResolve<IMapManager>()?.Current?.MapId.ToString() ?? "";
        place = place[(place.IndexOf('.', StringComparison.Ordinal) + 1)..];
        var entry = place.Length > 0 ? $"{place}: {text}" : text;
        var entries = Load();
        if (entries.TakeLast(20).Contains(entry)) // The same question again and again
            return;

        entries.Add(entry);
        try { File.AppendAllText(FileName, entry + Environment.NewLine); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Error($"Could not write the notebook: {e.Message}"); }
    }

    void Toggle()
    {
        if (_dialog != null)
        {
            _dialog.Close();
            return;
        }

        if (!ReadVar(V.Game.Ui.Notebook)
            || TryResolve<IGameState>() is not { Loaded: true }
            || TryResolve<ISceneManager>()?.ActiveSceneId is not (Scenes.SceneId.World2D or Scenes.SceneId.World3D))
            return;

        _dialog = new NotebookDialog(Load());
        _dialog.Closed += (_, _) =>
        {
            _dialog = null;
            Raise(new StartClockEvent());
        };
        Raise(new StopClockEvent());
        Exchange.Attach(_dialog);
    }
}
