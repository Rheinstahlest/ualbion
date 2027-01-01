using UAlbion.Api.Eventing;
using UAlbion.Core.Events;
using UAlbion.Formats;
using UAlbion.Formats.Assets.Maps;
using UAlbion.Formats.Ids;
using UAlbion.Formats.MapEvents;
using UAlbion.Formats.ScriptEvents;
using UAlbion.Game.Entities;
using UAlbion.Game.Events;
using UAlbion.Game.Scenes;
using UAlbion.Game.State;

namespace UAlbion.Game;

public class MapManager : GameServiceComponent<IMapManager>, IMapManager
{
    public IMap Current { get; private set; }

    TeleportEvent _arrival; // Where the party has to be put on the map that is being loaded
    (IMap Map, int X, int Y)? _enteredTile; // The tile under the party still has to be triggered

    public MapManager()
    {
        On<ShowMapEvent>(e =>
        {
            foreach (var child in Children)
                child.IsActive = e.Show ?? true;
        });

        On<DumpMapZonesEvent>(_ => OnDumpMapZones());
        OnAsync<TeleportEvent>(Teleport);
        On<PartyJumpEvent>(e => // Not called for the ones raised by this class. A script has moved the party somewhere else.
        {
            if (_enteredTile is { } tile)
                _enteredTile = (tile.Map, e.X, e.Y);
        });
        On<EngineUpdateEvent>(_ => TriggerEnteredTile());
        On<MTickElapsedEvent>(_ => TriggerCurrentTile());
        OnAsync<LoadMapEvent>(async e =>
        {
            if (!Resolve<IGameState>().Loaded)
            {
                await RaiseA(new NewGameEvent(e.MapId, 32, 32));
                return;
            }

            var isTeleport = _arrival != null;
            await LoadMap(e.MapId, e.FromSavedGame);
            if (!isTeleport && Current?.MapId == e.MapId)
                Raise(new CameraJumpEvent(0, 0));
        });
    }

    [Event("dump_map_zones", "Diagnostic: log every event zone on the current map")]
    public class DumpMapZonesEvent : Event { }

    void OnDumpMapZones()
    {
        if (Current?.MapData is not BaseMapData mapData)
        {
            Warn("[DumpMapZones] no map loaded");
            return;
        }

        for (int i = 0; i < mapData.Width * mapData.Height; i++)
        {
            var zone = mapData.GetZone(i);
            if (zone == null)
                continue;
            Info($"[Zone] ({zone.X},{zone.Y}) {zone.Trigger} chain={zone.Chain} node={zone.Node?.Id}: {zone.Node?.Event}");
        }
    }

    async AlbionTask LoadMap(MapId mapId, bool fromSavedGame)
    {
        var arrival = _arrival;
        _arrival = null;
        _enteredTile = null;

        await RaiseA(new UnloadMapEvent());
        if (mapId == MapId.None) // 0 = Build a blank scene for testing / debugging
        {
            await RaiseA(new SetSceneEvent(SceneId.World2D));
            return;
        }

        // Remove old map
        RemoveAllChildren();

        // Only stop the sounds of the old map: the original keeps the music running if it's the same on the new map.
        await RaiseA(new StopSoundsEvent());
        var map = BuildMap(mapId);
        Current = map;

        if (map == null) 
            return;

        // Set the scene first to ensure scene-local components from other scenes are disabled.
        await RaiseA(new SetSceneEvent(map is Entities.Map3D.DungeonMap ? SceneId.World3D : SceneId.World2D));
        AttachChild(map);

        // Before the events of the map are started, like in the original (MAIN.EXE 0x3a1ba): they can take long and
        // even lead to further maps, e.g. the flight to Albion. Afterwards it would move the party on the wrong map.
        if (arrival != null)
            Arrive(arrival);

        Info($"Loaded map {mapId.Id}: {mapId}");
        await RaiseA(new MapInitEvent { FromSavedGame = fromSavedGame });

        // The music is started by the MapMusic component. (The last header byte of the 3D maps isn't an ambient
        // song, it's the animation speed, just like in the 2D maps)
    }

    IMap BuildMap(MapId mapId)
    {
        var mapData = Assets.LoadMap(mapId);
        if (mapData == null)
            return null;

        var scene3d = Resolve<ISceneManager>().GetScene(SceneId.World3D);

        return mapData switch
        {
            MapData2D map2d => new Entities.Map2D.FlatMap(mapId, map2d),
            MapData3D map3d => new Entities.Map3D.DungeonMap(mapId, map3d, scene3d.Camera),
            _ => null
        };
    }

    async AlbionTask Teleport(TeleportEvent e)
    {
        // Raise event rather than calling directly so that GameState.Map will get updated.
        // Need to explicitly pass null sender as this class handles the event.
        // Map 0 (None) means "stay on the current map". Loading it instead used to change the game's
        // current map to None, which also ended up in saved games.
        if (e.Unk5 == (byte)MapExitType.EndSequence)
        {
            // This is the end of the game: after the credits, and in many places where the party dies without a fight (MAIN.EXE 0x3a073)
            Info("The game is over");
            Raise(new AbortEventChainsEvent());
            Raise(new GameOverEvent());
            Raise(new PushSceneEvent(SceneId.MainMenu));
            return;
        }

        e = ToAbsolute(e);
        if (!e.MapId.IsNone && e.MapId != Current?.MapId)
        {
            _arrival = e;
            await Exchange.RaiseA(new LoadMapEvent(e.MapId), null);
        }
        else Arrive(e);
    }

    void Arrive(TeleportEvent e)
    {
        Raise(new PartyJumpEvent(e.X, e.Y));

        if (e.Direction != Direction.Unchanged)
            Raise(new PartyTurnEvent(e.Direction));

        Raise(new CameraJumpEvent(e.X, e.Y));
        _enteredTile = (Current, e.X, e.Y);
    }

    // The original triggers the tile on which the party arrives, unless the map's own events have led to another map
    // (MAIN.EXE 0x11ca4, 0x128e6). A lot of scenes start this way, e.g. waking up in the house of the hunters.
    void TriggerEnteredTile()
    {
        if (_enteredTile is not { } tile)
            return;

        if (tile.Map != Current)
        {
            _enteredTile = null;
            return;
        }

        if (Resolve<IEventManager>().Contexts.Count > 0)
            return; // Wait until the running events are finished

        _enteredTile = null;
        Raise(new PlayerEnteredTileEvent(tile.X, tile.Y));
    }

    // As long as the party stands on a tile, the original triggers it again with every tick of the clock (MAIN.EXE 0x439a5)
    void TriggerCurrentTile()
    {
        if (Current == null || _enteredTile != null || Resolve<IEventManager>().Contexts.Count > 0)
            return;

        if (GetPartyTile() is var (x, y))
            Raise(new PlayerEnteredTileEvent(x, y));
    }

    // A coordinate of 0 keeps the one of the party, and the types 8 to 10 contain relative coordinates (MAIN.EXE 0x39e7d).
    // Used at the borders between the outdoor maps.
    TeleportEvent ToAbsolute(TeleportEvent e)
    {
        bool isRelativeX = e.Unk5 is 8 or 10;
        bool isRelativeY = e.Unk5 is 9 or 10;
        if (!isRelativeX && !isRelativeY && e.X != 0 && e.Y != 0)
            return e;

        if (GetPartyTile() is not var (partyX, partyY))
            return e;

        int x = isRelativeX ? partyX + (sbyte)e.X : e.X == 0 ? partyX : e.X;
        int y = isRelativeY ? partyY + (sbyte)e.Y : e.Y == 0 ? partyY : e.Y;
        return new TeleportEvent(e.MapId, (byte)x, (byte)y, e.Direction, e.Unk4, 0);
    }

    (int X, int Y)? GetPartyTile()
    {
        // The events of a tile are started when the step begins, so the party itself isn't there yet
        if (Context is EventContext { Source: { Trigger: TriggerType.Normal, X: > 0, Y: > 0 } source })
            return (source.X, source.Y);

        if (TryResolve<IParty>()?.Leader is not { } leader)
            return null;

        var position = leader.GetPosition();
        return Current is Entities.Map3D.DungeonMap
            ? ((int)position.X, (int)position.Z)
            : ((int)System.MathF.Round(position.X), (int)System.MathF.Round(position.Y));
    }
}
