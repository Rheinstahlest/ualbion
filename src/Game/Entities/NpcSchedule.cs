using System;
using UAlbion.Formats.Assets;
using UAlbion.Formats.Assets.Maps;
using UAlbion.Game.State;

namespace UAlbion.Game.Entities;

/// <summary>
/// The daily routine of an NPC. The original has a list with 1152 places for every day (one per 75 seconds of
/// game time) and simply draws the NPC between the current and the next one. There is no walking speed and no
/// check for obstacles, so everybody is always where they are supposed to be.
/// Source: MAIN.EXE fcn.0003fafe / fcn.0004022a (2D) and fcn.000418b4 / fcn.000414cf (3D)
/// </summary>
public sealed class NpcSchedule
{
    const double SecondsPerSlot = 75;

    readonly NpcWaypoint[] _waypoints;
    readonly bool _hasOwnClock; // Type 4 starts at the beginning when the map is entered
    readonly bool _repeatsAtGap; // Only on 3D maps type 4 starts again at the first gap (0x415b4). On 2D maps it waits for the end of the list (0x402df)
    int _lastSlot = -1;
    int _index;

    public NpcSchedule(MapNpc npc, bool hasOwnClock, IMapData map)
    {
        ArgumentNullException.ThrowIfNull(npc);
        ArgumentNullException.ThrowIfNull(map);

        // "Not on the map" is 0/0 or 255/255 in the files. The original turns everything outside of the map into 0/0 when
        // the map is loaded (0x3f691). Otherwise the queries for the position of somebody see 255.
        _waypoints = npc.Waypoints == null ? [] : Array.ConvertAll(
            npc.Waypoints,
            x => x.X > map.Width || x.Y > map.Height || x.X == 255 || x.Y == 255 ? default : x);

        _hasOwnClock = hasOwnClock;
        _repeatsAtGap = hasOwnClock && map.MapType == MapType.ThreeD;
    }

    /// <summary>The number of the current section of the day and how much of it is over (0..1)</summary>
    public static (int Slot, float Fraction) GetSlot(IGameState game)
    {
        ArgumentNullException.ThrowIfNull(game);
        double slot = game.Time.TimeOfDay.TotalSeconds / SecondsPerSlot;
        int number = (int)slot;
        return (number, (float)(slot - number));
    }

    static bool IsNowhere(NpcWaypoint waypoint) => waypoint.X == 0 && waypoint.Y == 0;

    /// <summary>Get the current section of the way. Returns false if the NPC is not on the map at the moment.</summary>
    public bool TryGetStep(int slot, out NpcWaypoint from, out NpcWaypoint to)
    {
        from = to = default;
        if (_waypoints.Length == 0)
            return false;

        if (!_hasOwnClock)
            _index = slot;
        else if (_lastSlot != -1 && slot != _lastSlot)
            _index++;
        _lastSlot = slot;

        if (_index >= _waypoints.Length)
            _index = 0;

        from = _waypoints[_index];
        to = _waypoints[(_index + 1) % _waypoints.Length];

        if (_repeatsAtGap && (to.X == 0 || to.Y == 0))
        {
            _index = 0;
            from = _waypoints[0];
            to = _waypoints[Math.Min(1, _waypoints.Length - 1)];
        }

        return !IsNowhere(from) && !IsNowhere(to);
    }
}
