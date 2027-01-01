using System.Collections.Generic;

namespace UAlbion.Game.Extensions;

public interface IExtensionManager
{
    IReadOnlyList<Extension> Extensions { get; }
    /// <summary>An option or the switch of an extension was changed in the menu</summary>
    void SettingsChanged();
}
