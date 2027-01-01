using System;
using System.Collections.Generic;
using System.Numerics;
using UAlbion.Api;
using UAlbion.Api.Eventing;
using UAlbion.Config;
using UAlbion.Core;
using UAlbion.Core.Events;
using UAlbion.Formats;
using UAlbion.Formats.Assets;
using UAlbion.Formats.Assets.Maps;
using UAlbion.Formats.Assets.Sheets;
using UAlbion.Formats.Ids;
using UAlbion.Formats.MapEvents;
using UAlbion.Formats.ScriptEvents;
using UAlbion.Game.Events;
using UAlbion.Game.State;

namespace UAlbion.Game.Entities.Map2D;

public class FlatMap : GameComponent, IMap
{
    readonly MapData2D _mapData;
    readonly Container _sceneObjects;
    LogicalMap2D _logicalMap;
    readonly List<Action> _removePlayers = [];
    PartyCaterpillar _partyMovement;
    bool _partyHidden;
    int _partyJumps;

    public MapId MapId { get; }
    public MapType MapType => _logicalMap.UseSmallSprites ? MapType.TwoDOutdoors : MapType.TwoD;
    public Vector3 TileSize => new(16, 16, 1);
    public IMapData MapData => _mapData;
    public float BaseCameraHeight => 0.0f;
    public override string ToString() => $"FlatMap: {MapId} ({MapId.Id})";

    public FlatMap(MapId mapId, MapData2D mapData)
    {
        MapId = mapId;
        _mapData = mapData ?? throw new ArgumentNullException(nameof(mapData));
        _sceneObjects = new($"MapObjects_{mapId}");

        OnAsync<PlayerEnteredTileEvent>(OnPlayerEnteredTile);
        On<PartyJumpEvent>(_ => _partyJumps++);
        On<NpcEnteredTileEvent>(OnNpcEnteredTile);
        On<ChangeIconEvent>(ChangeIcon);
        OnAsync<MapInitEvent>(e => FireEventChains(TriggerType.MapInit, true, e.FromSavedGame));
        OnAsync<MTickElapsedEvent>(_ => FireEventChains(TriggerType.EveryStep, false));
        OnAsync<HourElapsedEvent>(_ => FireEventChains(TriggerType.EveryHour, true));
        OnAsync<DayElapsedEvent>(_ => FireEventChains(TriggerType.EveryDay, true));
        On<PartyChangedEvent>(_ => RebuildPartyMembers());
        On<PartyOffEvent>(_ => SetPartyHidden(true));
        On<PartyOnEvent>(_ => SetPartyHidden(false));
        On<TriggerMapTileEvent>(TileTriggered);
        // On<UnloadMapEvent>(_ => Unload());
    }

    void Setup()
    {
        var tileSize = new Vector2(TileSize.X, TileSize.Y);
        var state = Resolve<IGameState>();
        var gameFactory = Resolve<IGameFactory>();

        _logicalMap = AttachChild(new LogicalMap2D(Assets, _mapData, state.TemporaryMapChanges, state.PermanentMapChanges) { TileSize = tileSize });

        AttachChild(new ScriptManager());
        AttachChild(new Collider2D(
            // MAP-02: off-map tiles must read as Solid. Index(x,y)=y*Width+x is unclamped, so a
            // negative/overflowing X wrapped to a valid index on an adjacent row (the party could
            // walk off the west/east edge). Reject out-of-bounds before indexing.
            (x, y) => (x < 0 || y < 0 || x >= _logicalMap.Width || y >= _logicalMap.Height)
                ? UAlbion.Formats.Assets.Maps.Passability.Solid
                : _logicalMap.GetPassability(_logicalMap.Index(x, y)),
            !_logicalMap.UseSmallSprites));

        // The renderable and selector are children of the Scene, so we don't render the map when the player is in the main menu / inventory screen / combat
        var tileset = Assets.LoadTileGraphics(_logicalMap.TileData.Id.ToTilesetGfx());
        var renderable = new MapRenderable2D(
            _logicalMap,
            tileset,
            gameFactory,
            tileSize);

        var selector = new SelectionHandler2D(_logicalMap, renderable);
        selector.HighlightIndexChanged += (_, x) => renderable.SetHighlightIndex(x);

        _sceneObjects.Add(renderable);
        _sceneObjects.Add(selector);
        _sceneObjects.Add(new MapLights2D(_logicalMap, tileset, tileSize));
        if (WaterMap.HasChannels(_logicalMap))
            _sceneObjects.Add(new WaterWaves2D(_logicalMap, tileset, tileSize));
        if (_logicalMap.UseSmallSprites)
            _sceneObjects.Add(new CloudShadows2D(_logicalMap, tileSize));

        var movementSettings = _logicalMap.UseSmallSprites
            ? new MovementSettings(SmallSpriteAnimations.Frames)
            {
                MaxTrailDistance = ReadVar(V.Game.PartyMovement.MaxTrailDistanceSmall),
                MinTrailDistance = ReadVar(V.Game.PartyMovement.MinTrailDistanceSmall),
                TicksPerFrame = ReadVar(V.Game.PartyMovement.TicksPerFrame),
                TicksPerTile = ReadVar(V.Game.PartyMovement.TicksPerTile)
            }
            : new MovementSettings(LargeSpriteAnimations.Frames)
            {
                MaxTrailDistance = ReadVar(V.Game.PartyMovement.MaxTrailDistanceLarge),
                MinTrailDistance = ReadVar(V.Game.PartyMovement.MinTrailDistanceLarge),
                TicksPerFrame = ReadVar(V.Game.PartyMovement.TicksPerFrame),
                TicksPerTile = ReadVar(V.Game.PartyMovement.TicksPerTile)
            };

        var initialPos = new Vector2(_logicalMap.Width / 2.0f, _logicalMap.Height / 2.0f);
        _partyMovement = AttachChild(new PartyCaterpillar(initialPos, Direction.East, movementSettings, _logicalMap));
        Raise(new CameraJumpEvent((int)initialPos.X, (int)initialPos.Y));

        AttachChild(new NpcManager2D(_logicalMap, _sceneObjects));
        RebuildPartyMembers();
    }

    protected override void Subscribed()
    {
        Raise(new SetClearColourEvent(0,0,0, 1.0f));
        if (_logicalMap == null)
            Setup();

        var scene = Resolve<ISceneManager>().ActiveScene;
        scene.Add(_sceneObjects);
    }

    protected override void Unsubscribed()
    {
        if (_sceneObjects.Parent is IScene scene)
            scene.Remove(_sceneObjects);

        base.Unsubscribed();
    }

    // party_off / party_on: cutscenes hide the party while NPCs stand in for it (MAIN.EXE 0x6bba3)
    void SetPartyHidden(bool hidden)
    {
        if (_partyHidden == hidden || _logicalMap == null)
            return;

        _partyHidden = hidden;
        RebuildPartyMembers();
    }

    void RebuildPartyMembers()
    {
        // The players are children of the scene objects, not of this map.
        foreach (var remove in _removePlayers)
            remove();
        _removePlayers.Clear();

        if (_partyHidden)
            return;

        var state = Resolve<IGameState>();

        if (state.Party == null)
            return;

        int i = 0;
        foreach (var player in state.Party.StatusBarOrder)
        {
            var iCopy = i; // Make a copy to ensure each closure captures its own number.
            player.SetPositionFunc(() => _partyMovement.GetPositionHistory(iCopy).Item1);
            (Vector3, int) PositionFunc() => _partyMovement.GetPositionHistory(iCopy);

            if (_logicalMap.UseSmallSprites)
            {
                var small = new SmallPlayer(player.Id, PositionFunc, TileSize, _sceneObjects);
                _sceneObjects.Add(small);
                _removePlayers.Add(small.RemoveFromMap);
            }
            else
            {
                var large = new LargePlayer(player.Id, PositionFunc, TileSize, _sceneObjects);
                _sceneObjects.Add(large);
                _removePlayers.Add(large.RemoveFromMap);
            }

            i++;
        }
    }

    // ReSharper disable once UnusedParameter.Local
    async AlbionTask FireEventChains(TriggerType type, bool log, bool onlySounds = false)
    {
        var exchange = Exchange; // Still needed if an event leads to another map and this one is removed
        var zones = ZoneListPool.Shared.Borrow();
        _logicalMap.GetZonesOfType(zones, type.ToBitField());

        try
        {
            if (!log)
                Raise(new SetLogLevelEvent(LogLevel.Warning));

            foreach (var zone in zones)
            {
                // 0xFFFF = "no chain" sentinel: legitimate for zones whose trigger mask was
                // set by a change_icon Trigger without an event chain (e.g. cross-map lever
                // effects replayed on entry). The tile-entry paths skip these via the
                // zone.Node null-check; the bulk path must skip them too, not throw.
                if (zone.EventIndex == EventNode.UnusedEventId)
                    continue;

                if (onlySounds && !MapInitSounds.IsOnlySound(zone.Node))
                    continue;

                await RaiseA(
                    new TriggerChainEvent(
                        _logicalMap.EventSet,
                        zone.EventIndex,
                        new EventSource(_mapData.Id, type, zone.X, zone.Y)
                    )
                );

                // The original doesn't run the rest if the map has changed (MAIN.EXE 0x326fe)
                if (Exchange == null)
                    break;
            }

        }
        finally
        {
            if (!log)
                exchange?.Raise(new SetLogLevelEvent(LogLevel.Info), this);
            ZoneListPool.Shared.Return(zones);
        }
    }

    void OnNpcEnteredTile(NpcEnteredTileEvent e)
    {
        var zone = _logicalMap.GetOffsetZone(e.X, e.Y);
        if (zone?.Node == null)
            return;

        if ((zone.Trigger & TriggerTypes.Npc) == 0)
            return;

        if (e.NpcNum >= _mapData.Npcs.Count || !_mapData.Npcs[e.NpcNum].TriggersZones)
            return;

        var source = new EventSource(_mapData.Id, TriggerType.Npc, zone.X, zone.Y) { NpcNum = e.NpcNum };
        Raise(new TriggerChainEvent(_logicalMap.EventSet, zone.EventIndex, source));
    }

    async AlbionTask OnPlayerEnteredTile(PlayerEnteredTileEvent e)
    {
        int jumps = _partyJumps;
        await TriggerNormal(e.X, e.Y);

        // On the maps with large figures the party is two tiles wide. The original triggers the second tile too, unless the
        // events of the first one have moved the party or have put its leader out of action (MAIN.EXE 0x128e6).
        if (!IsSubscribed || _logicalMap.UseSmallSprites || jumps != _partyJumps || e.X + 1 >= _logicalMap.Width)
            return;

        const PlayerConditions mask = PlayerConditions.Unconscious | PlayerConditions.Paralysed | PlayerConditions.Fleeing | PlayerConditions.Asleep;
        if (((TryResolve<IParty>()?.Leader?.Effective?.Combat?.Conditions ?? 0) & mask) == 0)
            await TriggerNormal(e.X + 1, e.Y);
    }

    AlbionTask TriggerNormal(int x, int y)
    {
        var zone = _logicalMap.GetOffsetZone(x, y);
        if (zone?.Node == null || (zone.Trigger & TriggerTypes.Normal) == 0)
            return AlbionTask.CompletedTask;

        // Checked again when it is run, but this is asked with every tick of the clock and would fill the log
        if (Resolve<IGameState>().IsChainDisabled(_mapData.Id, _mapData.GetChainForEvent(zone.EventIndex)))
            return AlbionTask.CompletedTask;

        var source = new EventSource(_mapData.Id, TriggerType.Normal, zone.X, zone.Y);
        return RaiseA(new TriggerChainEvent(_mapData, zone.EventIndex, source));
    }

    void TileTriggered(TriggerMapTileEvent e)
    {
        var zone = _logicalMap.GetOffsetZone(e.X, e.Y);
        if (zone?.Node == null)
            return;

        // For UseItem the EventSource must carry the held item id (not the map id) so the
        // zone chain's `query used_item == X` matches (Querier.QueryUsedItem reads Source.AssetId).
        AssetId sourceId = _mapData.Id;
        if (e.Type == TriggerType.UseItem)
        {
            AssetId held = e.UsedItem.IsNone
                ? TryResolve<UAlbion.Game.State.Player.IInventoryManager>()?.ItemInHand.Item ?? AssetId.None
                : e.UsedItem;

            if (!held.IsNone)
                sourceId = held;
        }

        var source = new EventSource(sourceId, e.Type, zone.X, zone.Y);
        Raise(new TriggerChainEvent(_logicalMap.EventSet, zone.EventIndex, source));
    }

    void ChangeIcon(ChangeIconEvent e)
    {
        var context = (EventContext)Context;

        bool relative = e.Scope is EventScope.RelPerm or EventScope.RelTemp;
        bool temp = e.Scope is EventScope.AbsTemp or EventScope.RelTemp;

        // If an item was used on the tile then the source is that item, but it still has the coordinates of the tile
        if (relative && context.Source.AssetId.Type != AssetType.Map && context.Source.Trigger != TriggerType.UseItem)
        {
            ApiUtil.Assert($"Event {e} must be triggered from a map event if using relative coordinates");
            return;
        }

        byte x = relative ? (byte)(e.X + context.Source.X) : (byte)e.X;
        byte y = relative ? (byte)(e.Y + context.Source.Y) : (byte)e.Y;

        _logicalMap.Modify(x, y, e.ChangeType, temp, e.Layers, e.Value);
    }
}
