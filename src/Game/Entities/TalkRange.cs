using System;
using System.Numerics;
using UAlbion.Api.Eventing;
using UAlbion.Game.Events;
using UAlbion.Game.Text;

namespace UAlbion.Game.Entities;

/// <summary>
/// People can only be talked to from up to 3 tiles away, otherwise the original just says
/// "Too far away to talk to." (MAIN.EXE 0x1f8b4). It doesn't care about walls in between.
/// </summary>
public static class TalkRange
{
    const int MaxTiles = 3;

    public static IEvent Check(IEvent talkEvent, Vector2 party, Vector2 npc, ITextFormatter formatter)
    {
        ArgumentNullException.ThrowIfNull(formatter);
        return Math.Round(Vector2.Distance(party, npc)) <= MaxTiles
            ? talkEvent
            : new DescriptionTextEvent(formatter.Format(Base.SystemText.MapPopup_TooFarAwayToTalkTo));
    }
}
