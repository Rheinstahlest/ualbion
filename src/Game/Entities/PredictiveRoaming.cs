using System;
using UAlbion.Formats.Assets.Maps;

namespace UAlbion.Game.Entities;

public class PredictiveRoaming : UAlbion.Api.Eventing.Component
{
    public static (int X, int Y, int Index) GetExpectedPosition(MapNpc mapNpc, int hour, int minute)
    {
        if (mapNpc?.Waypoints == null || mapNpc.Waypoints.Length == 0)
            return (0, 0, 0);

        if (mapNpc.Waypoints.Length == 1)
            return (mapNpc.Waypoints[0].X, mapNpc.Waypoints[0].Y, 0);

        // Umrechnung von Spielminuten (0..59) auf Waypoint-Ticks (0..47)
        int minuteTick = (minute * 48) / 60;
        int time = hour * 100 + minuteTick;

        int targetIndex = MapNpc.TimeToWaypointIndex(time);
        int index = targetIndex % mapNpc.Waypoints.Length;
        if (index < 0)
            index += mapNpc.Waypoints.Length;

        var wp = mapNpc.Waypoints[index];
        return (wp.X, wp.Y, index);
    }
}