using System;
using System.Collections.Generic;
using UAlbion.Api.Eventing;
using UAlbion.Formats.Assets;
using UAlbion.Formats.Assets.Inv;
using UAlbion.Formats.Assets.Maps;
using UAlbion.Formats.Ids;
using UAlbion.Formats.MapEvents;

namespace UAlbion.Game.Assets;

/// <summary>
/// Corrects mistakes in the data of the original game when they are used, the files are never changed. Every correction has an
/// option (Quality of Life, page Bugfixes), they are on at first. An event is only changed while it looks like the one of the
/// original, so mods with their own events are left alone. Event sets and items stay in memory, so both directions have to work.
/// </summary>
public static class OriginalFixes
{
    const ushort EdjirrPrice = 800; // Tenths, he asks for 80 gold

    // Asked about the murder Vris shows text 0 (his profession, the window stays empty). His real answer is text 3 and it is
    // used nowhere else: the murderer fled to the southwest and smelled of seeds.
    public static void ApplyVris(EventSet set, bool isFixed)
    {
        if (set != null && Get<TextEvent>(set.Events, 7) is { SubId: 0 or 3 } text)
            text.SubId = isFixed ? (ushort)3 : (ushort)0;
    }

    // Edjirr asks for 80 gold in three places. In two of them the game checks for 8 gold and takes nothing.
    public static void ApplyEdjirr(EventSet set, bool isFixed)
    {
        if (set == null)
            return;

        foreach (var index in new[] { 22, 30 }) // Yes or no, the check of the gold, "not enough", the payment
        {
            if (Get<QueryGoldEvent>(set.Events, index + 1) is not { Argument: 80 or EdjirrPrice } query ||
                Get<ModifyGoldEvent>(set.Events, index + 3) is not { Amount: 0 or EdjirrPrice } payment)
                continue;

            query.Argument = isFixed ? EdjirrPrice : (ushort)80;
            payment.Amount = isFixed ? EdjirrPrice : (ushort)0;
        }
    }

    // The trap in the old building of the Former gets a fruit. Item and amount are mixed up: 140 times item 1 (knife)
    // is taken away instead of one time item 140 (fruit).
    public static void ApplyFruitTrap(IMapData map, bool isFixed)
    {
        if (!isFixed || map?.Events == null)
            return; // Maps are always loaded again

        ItemId fruit = Base.Item.Fruit;
        ItemId knife = Base.Item.Knife;
        if (Get<ChangeItemEvent>(map.Events, 64) is { Amount: 140 } change && change.ItemId == knife)
        {
            change.ItemId = fruit;
            change.Amount = 1;
        }
    }

    // The eight portcullises between the cages of the Beastmaster use the event of the Drinno. There wall 4 is an opened
    // portcullis, but in the walls of Khamulon it is solid stone and the opened portcullis is number 5. So opening one put a wall there.
    public static void ApplyPortcullis(IMapData map, bool isFixed)
    {
        const ushort stone = 104, open = 105;
        if (isFixed && map?.Events != null && Get<ChangeIconEvent>(map.Events, 47) is { ChangeType: IconChangeType.Wall, Value: stone } change)
            change.Value = open; // Maps are always loaded again
    }

    // A cup and a ladle weigh nothing and cost what they should weigh
    public static void ApplyItem(ItemData item, bool isFixed)
    {
        if (item == null)
            return;

        ushort number;
        if (item.Id == (ItemId)Base.Item.Ladle3) number = 70;
        else if (item.Id == (ItemId)Base.Item.Cup6) number = 300;
        else return;

        if (item.Weight + item.Value != number || item.Weight != 0 && item.Value != 0)
            return;

        item.Weight = isFixed ? number : (ushort)0;
        item.Value = isFixed ? (ushort)0 : number;
    }

    static T Get<T>(IList<EventNode> events, int index) where T : class, IEvent
        => index < events.Count ? events[index].Event as T : null;
}
