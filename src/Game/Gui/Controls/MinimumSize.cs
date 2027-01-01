namespace UAlbion.Game.Gui.Controls;

public class MinimumSize : UiElement, IFixedSizeUiElement
{
    readonly System.Numerics.Vector2 _minimum;

    public MinimumSize(IUiElement contents) => AttachChild(contents);
    public MinimumSize(int width, int height, IUiElement contents)
    {
        _minimum = new System.Numerics.Vector2(width, height);
        AttachChild(contents);
    }

    public override System.Numerics.Vector2 GetSize() => System.Numerics.Vector2.Max(_minimum, base.GetSize());
}