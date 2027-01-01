using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using UAlbion.Api;
using UAlbion.Api.Eventing;
using UAlbion.Formats.Assets.Inv;
using UAlbion.Formats.Assets.Maps;
using UAlbion.Formats.Ids;
using UAlbion.Formats.MapEvents;
using UAlbion.Game.Entities.Map2D;
using UAlbion.Game.Events;

namespace UAlbion.Game.State;

/// <summary>
/// The mod "Random chests": some of the barrels, cupboards, baskets... that can only be examined in the original have something in them.
/// Which ones and what is in them depends on the area and on a random number that belongs to the game, so it is different in every
/// new game but stays the same when a game is loaded again. The number and the emptied containers are kept in a file of their own
/// beside the saved game (SAVE.nnn.loot), the saved game itself stays as it is.
/// </summary>
public class RandomChests : GameServiceComponent<IRandomChests>, IRandomChests
{
    const TriggerTypes OtherActions = TriggerTypes.Manipulate | TriggerTypes.Take | TriggerTypes.TalkTo;
    readonly HashSet<(int Map, int X, int Y)> _emptied = [];
    uint _seed = 1;

    public RandomChests() => OnAsync<OpenRandomChestEvent>(Open);

    public OpenRandomChestEvent Find(LogicalMap map, int x, int y)
    {
        ArgumentNullException.ThrowIfNull(map);
        if (!ReadVar(V.Game.Mods.RandomChests)
            || !RandomChestTables.ContainerTexts.TryGetValue(map.Id.Id, out var texts)
            || GetContainerText(map, x, y, texts) is not { } text)
        {
            return null;
        }

        // A wide shelf consists of many tiles but is only one container. Its first tile stands for all of them.
        var first = (X: x, Y: y);
        var known = new HashSet<(int X, int Y)> { first };
        var queue = new Queue<(int X, int Y)>();
        queue.Enqueue(first);
        while (queue.TryDequeue(out var tile))
        {
            if (tile.Y < first.Y || tile.Y == first.Y && tile.X < first.X)
                first = tile;

            for (int dy = -1; dy <= 1; dy++)
            for (int dx = -1; dx <= 1; dx++)
            {
                var next = (X: tile.X + dx, Y: tile.Y + dy);
                if (!known.Contains(next) && GetContainerText(map, next.X, next.Y, texts) == text)
                {
                    known.Add(next);
                    queue.Enqueue(next);
                }
            }
        }

        if (_emptied.Contains((map.Id.Id, first.X, first.Y)))
            return null;

        var random = new Dice(_seed, map.Id.Id, first.X, first.Y);
        return random.Next(100) < RandomChestTables.GetArea(map.Id.Id).Chance
            ? new OpenRandomChestEvent(map.Id, first.X, first.Y)
            : null;
    }

    static ushort? GetContainerText(LogicalMap map, int x, int y, byte[] texts)
    {
        if (x < 0 || y < 0 || x >= map.Width || y >= map.Height)
            return null;

        // Only things that have a description and nothing else
        return map.GetZone(x, y) is { Node: { Next: null, Event: TextEvent text } } zone
               && (zone.Trigger & TriggerTypes.Examine) != 0
               && (zone.Trigger & OtherActions) == 0
               && Array.IndexOf(texts, (byte)text.SubId) >= 0
            ? text.SubId
            : null;
    }

    async AlbionTask Open(OpenRandomChestEvent e)
    {
        if (!_emptied.Add((e.Map.Id, e.X, e.Y)))
            return;

        var area = RandomChestTables.GetArea(e.Map.Id);
        var random = new Dice(_seed, e.Map.Id, e.X, e.Y);
        random.Next(100); // This one has decided that there is something in it

        int gold = 0, rations = 0;
        var items = new List<ItemSlot>();
        switch (random.Next(20))
        {
            case < 7: gold = area.MinGold + random.Next(area.MaxGold - area.MinGold + 1); break;
            case < 12: rations = 1 + random.Next(area.MaxRations); break;
            case < 18: items.Add(GetItem(area, random)); break;
            default: // A lucky find
                gold = area.MinGold + random.Next(area.MaxGold - area.MinGold + 1);
                items.Add(GetItem(area, random));
                items.Add(GetItem(area, random));
                break;
        }

        Info($"Random chest at ({e.X}, {e.Y}): {gold} gold, {rations} rations, {string.Join(", ", items.Select(x => $"{x.Amount} {x.Item}"))}");
        await RaiseA(new ShowBattleLootEvent(items, gold, rations));
    }

    ItemSlot GetItem(RandomChestTables.Area area, Dice random)
    {
        var (id, max) = area.Items[random.Next(area.Items.Length)];
        var item = Assets.LoadItem(id);
        var amount = (ushort)(item.IsStackable ? 1 + random.Next(max) : 1);
        return new ItemSlot(new InventorySlotId(InventoryType.CombatLoot, 0, ItemSlotId.None)).Set(id, amount, 0, item.Charges);
    }

    public void NewGame()
    {
        _emptied.Clear();
        _seed = (uint)Random.Shared.Next(1, int.MaxValue);
    }

    static string GetPath(string savePath) => savePath + ".loot";

    // The first line is the random number, then one line for every emptied container: map, x, y
    public void Load(string savePath)
    {
        ArgumentNullException.ThrowIfNull(savePath);
        _emptied.Clear();

        // Saved without the mod: always the same number for the same saved game, so that loading again does not change anything
        _seed = 1;
        foreach (var c in Path.GetFileName(savePath))
            _seed = _seed * 31 + c;

        try
        {
            var disk = Resolve<IFileSystem>();
            var path = GetPath(savePath);
            if (!disk.FileExists(path))
                return;

            foreach (var line in disk.ReadAllLines(path))
            {
                var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length == 1 && uint.TryParse(parts[0], out var seed))
                    _seed = seed;
                else if (parts.Length == 3 && int.TryParse(parts[0], out var map) && int.TryParse(parts[1], out var x) && int.TryParse(parts[2], out var y))
                    _emptied.Add((map, x, y));
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Error($"Could not read the emptied containers: {e.Message}"); }
    }

    public void Save(string savePath)
    {
        try
        {
            var disk = Resolve<IFileSystem>();
            var path = GetPath(savePath);
            if (_emptied.Count > 0 || ReadVar(V.Game.Mods.RandomChests))
            {
                disk.WriteAllText(path, string.Join("\n",
                    _emptied.Select(x => $"{x.Map} {x.X} {x.Y}").Prepend(_seed.ToString(CultureInfo.InvariantCulture))));
            }
            else if (disk.FileExists(path)) // It belongs to an older game in the same place
                disk.DeleteFile(path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Error($"Could not write the emptied containers: {e.Message}"); }
    }

    /// <summary>Always gives the same numbers for the same container</summary>
    sealed class Dice(uint seed, int map, int x, int y)
    {
        ulong _state = ((ulong)seed << 32) ^ ((ulong)(uint)map << 16) ^ ((ulong)(uint)x << 8) ^ (uint)y;

        public int Next(int count)
        {
            unchecked // SplitMix64
            {
                _state += 0x9E3779B97F4A7C15;
                ulong z = _state;
                z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9;
                z = (z ^ (z >> 27)) * 0x94D049BB133111EB;
                return (int)((z ^ (z >> 31)) % (ulong)count);
            }
        }
    }
}
