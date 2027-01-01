using System;
using UAlbion.Api.Visual;

namespace UAlbion.Core.Events;

/// <summary>Pictures have to be sent to the graphics card again</summary>
/// <param name="filter">Which ones, null = all</param>
public class RefreshTexturesEvent(Func<ITexture, bool> filter = null) : EngineEvent
{
    public Func<ITexture, bool> Filter { get; } = filter;
}
