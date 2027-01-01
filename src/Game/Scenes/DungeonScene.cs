using UAlbion.Api.Eventing;
using UAlbion.Api.Settings;
using UAlbion.Core;
using UAlbion.Core.Events;
using UAlbion.Core.Visual;
using UAlbion.Formats.Config;
using UAlbion.Game.Entities;
using UAlbion.Game.Events;

namespace UAlbion.Game.Scenes;

public interface IDungeonScene : IScene { }
[Scene(SceneId.World3D)]
public class DungeonScene : Container, IDungeonScene
{
    public ICamera Camera { get; }
    public DungeonScene() : base(nameof(SceneId.World3D))
    {
        var camera = AttachChild(new PerspectiveCamera(true));
        Camera = camera;
        On<BeginFrameEvent>(_ =>
        {
            var window = Resolve<IGameWindow>();
            camera.LensHeight = window.PixelHeight - UiConstants.StatusBarExtents.Height * window.GuiScale * window.PartyBarScale;
            camera.IsFreeLook = V.Game.Graphics.FreeLook.Read(Resolve<ISettings>());
            camera.LensScale = V.Game.Graphics.WideView3D.Read(Resolve<ISettings>()) ? 0.5f : 1;
        });
        AttachChild(new CameraMotion3D(Camera));
    }

    protected override void Subscribed()
    {
        var settings = Resolve<ISettings>();
        var mode = V.User.Gameplay.UseMouseLook.Read(settings) ? MouseMode.MouseLook : MouseMode.Normal3D;
        Raise(new PushMouseModeEvent(mode));
        Raise(new PushInputModeEvent(InputMode.World3D));
    }

    protected override void Unsubscribed()
    {
        Raise(new PopMouseModeEvent());
        Raise(new PopInputModeEvent());
    }
}