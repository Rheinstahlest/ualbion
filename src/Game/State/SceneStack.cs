using System.Collections.Generic;
using System.Linq;
using UAlbion.Api.Eventing;
using UAlbion.Game.Events;
using UAlbion.Game.Gui.Controls;
using UAlbion.Game.Gui.Dialogs;
using UAlbion.Game.Scenes;

namespace UAlbion.Game.State;

#pragma warning disable CA1711 // Identifiers should not have incorrect suffix
public class SceneStack : Component
{
    readonly Stack<SceneId> _stack = new();
    public SceneStack()
    {
        On<PushSceneEvent>(e =>
        {
            // While a text or a question is open, Escape doesn't lead to the main menu: it closes the text, a question has to be answered
            if (e.SceneId == SceneId.MainMenu && IsPromptOpen())
            {
                Raise(new CloseWindowEvent());
                return;
            }

            var sceneManager = Resolve<ISceneManager>();
            _stack.Push(sceneManager.ActiveSceneId);
            Raise(new SetSceneEvent(e.SceneId));
        });
        On<PopSceneEvent>(_ =>
        {
            if (_stack.Count > 0)
            {
                var newSceneId = _stack.Pop();
                Raise(new SetSceneEvent(newSceneId));
            }
        });
    }

    bool IsPromptOpen()
    {
        var e = new CollectDialogsEvent();
        Raise(e);
        return e.Dialogs.Any(x => x is TextDialog or YesNoMessageBox or ItemPromptDialog or PartyMemberPromptDialog
            or NumericPromptDialog or UAlbion.Game.Gui.Inventory.ItemQuantityDialog or InvisibleWaitForClickDialog);
    }
}
#pragma warning restore CA1711 // Identifiers should not have incorrect suffix