using System.Linq;
using UAlbion.Api.Eventing;
using UAlbion.Config;
using UAlbion.Formats;
using UAlbion.Formats.Assets;
using UAlbion.Formats.Assets.Maps;
using UAlbion.Formats.Assets.Sheets;
using UAlbion.Formats.Ids;
using UAlbion.Formats.MapEvents;
using UAlbion.Game.Events;
using UAlbion.Game.State;

namespace UAlbion.Game;

public class Querier : Component // : ServiceComponent<IQuerier>, IQuerier
{
#pragma warning disable CA1506 // '.ctor' is coupled with '66' different types from '15' different namespaces. Rewrite or refactor the code to decrease its class coupling below '41'.
    public Querier()
    {
        OnQuery<          QueryVerbEvent, bool>(q => ((EventContext)Context).Source.Trigger == q.TriggerType);
        OnQuery<          QueryGoldEvent, bool>(q => FormatUtil.Compare(q.Operation, Resolve<IGameState>().Party.TotalGold, q.Argument));
        OnQuery<       QueryRationsEvent, bool>(q => FormatUtil.Compare(q.Operation, Resolve<IGameState>().Party.TotalRations, q.Argument));
        OnQuery<       QueryHasItemEvent, bool>(q => FormatUtil.Compare(q.Operation, Resolve<IGameState>().Party.GetItemCount(q.ItemId), q.Immediate));
        OnQuery<QueryHasPartyMemberEvent, bool>(q => Resolve<IGameState>().Party.StatusBarOrder.Any(x => x.Id == q.PartyMemberId));
        OnQuery<          QueryHourEvent, bool>(q => FormatUtil.Compare(q.Operation, Resolve<IGameState>().Time.Hour, q.Argument));
        OnQuery<        QueryLeaderEvent, bool>(q => Resolve<IGameState>().Party.Leader.Id == q.PartyMemberId);
        OnQuery<           QueryMapEvent, bool>(q => FormatUtil.Compare(q.Operation, Resolve<IGameState>().MapId.Id, q.MapId.Id));
        OnQuery<QueryPreviousActionResultEvent, bool> (_ => ((EventContext)Context).LastEventResult);
        OnQuery<   QueryRandomChanceEvent, bool>(q => // 0x3d061
            q.Operation != QueryOperation.NonZero && FormatUtil.Compare(q.Operation, Resolve<IRandom>().Generate(100), q.Argument));
        OnQuery<         QuerySwitchEvent, bool>(q => FormatUtil.Compare(q.Operation, Resolve<IGameState>().GetSwitch(q.SwitchId) ? 1 : 0, q.Immediate));
        OnQuery<         QueryTickerEvent, bool>(q => FormatUtil.Compare(q.Operation, Resolve<IGameState>().GetTicker(q.TickerId), q.Immediate));
        OnQuery<    QueryTriggerTypeEvent, bool>(q => ((EventContext)Context).Source.Trigger == (TriggerType)q.Argument);
        OnQuery<       QueryUsedItemEvent, bool>(q =>
        {
            var ctx = (EventContext)Context;
            var used = ctx.UsedItemOverride ?? ctx.Source.AssetId; // change_used_item override, else the UseItem source
            return used == (AssetId)q.ItemId;
        });
        // change_used_item (RE docs/re/RE_OPCODES_FLAGS.md, handler 0x3bed3): the original CONSUMES one
        // of the tool the player just applied and GIVES one of the event's ItemId — an inventory
        // transformation (consume tool → receive product), guarded so the give only happens if the
        // consume succeeded. (We also keep the query-override so a later query used_item==X matches.)
        On<UAlbion.Formats.MapEvents.ChangeUsedItemEvent>(e =>
        {
            if (Context is not EventContext c) return;
            var used = c.UsedItemOverride ?? c.Source.AssetId; // the tool being applied
            c.UsedItemOverride = (AssetId)e.ItemId;
            if (used.Type != AssetType.Item || e.ItemId.IsNone)
                return;
            var party = Resolve<IGameState>().Party;
            if (party.GetItemCount((ItemId)used) <= 0) // consume must succeed
                return;
            Raise(new ModifyItemCountEvent(NumericOperation.SubtractAmount, 1, (ItemId)used));
            Raise(new ModifyItemCountEvent(NumericOperation.AddAmount, 1, e.ItemId));
        });
        // Asks which NPC triggered the chain (0x3cf5f), e.g. "if it was NPC 3 then switch NPC 3 off". For an item that is
        // used on the map the original has the number of the item there, for the party it's 0. Never true in conversations.
        OnQuery<      QueryNpcActiveEvent, bool>(q =>
        {
            var source = ((EventContext)Context).Source;
            return source.AssetId.Type switch
            {
                AssetType.Map => source.NpcNum == q.NpcNum,
                AssetType.Item => source.AssetId.Id == q.NpcNum,
                _ => false
            };
        });
        OnQuery<QueryScriptDebugModeEvent, bool>(_ => false);
        OnQuery<  QueryIsCurrentMap2DEvent, bool>(_ =>
        {
            var t = TryResolve<IMapManager>()?.Current?.MapData?.MapType;
            return t is UAlbion.Formats.Assets.Maps.MapType.TwoD or UAlbion.Formats.Assets.Maps.MapType.TwoDOutdoors;
        });
        OnQuery<   QueryDoorUnlockedEvent, bool>(q => FormatUtil.Compare(q.Operation, Resolve<IGameState>().IsDoorOpen(q.DoorId) ? 1 : 0, q.Immediate));
        OnQuery<  QueryChestUnlockedEvent, bool>(q => FormatUtil.Compare(q.Operation, Resolve<IGameState>().IsChestOpen(q.ChestId) ? 1 : 0, q.Immediate));
        // QRY-02: gender/class/race queries match if ANY party member qualifies (the original
        // opcode loops members 1..6), not just the current leader.
        OnQuery<         QueryGenderEvent, bool>(q => Resolve<IGameState>().Party.StatusBarOrder.Any(m => FormatUtil.Compare(q.Operation, (int)m.Effective.Gender, q.Immediate)));
        OnQuery<          QueryClassEvent, bool>(q => Resolve<IGameState>().Party.StatusBarOrder.Any(m => FormatUtil.Compare(q.Operation, (int)m.Effective.PlayerClass, q.Immediate)));
        OnQuery<           QueryRaceEvent, bool>(q => Resolve<IGameState>().Party.StatusBarOrder.Any(m => FormatUtil.Compare(q.Operation, (int)m.Effective.Race, q.Immediate)));
        OnQuery<            QueryDayEvent, bool>(q =>
        {
            int days = (int)(Resolve<IGameState>().Time - UAlbion.Formats.Assets.Save.SavedGame.Epoch).TotalDays;
            int modulo = q.Immediate == 0 ? 1 : q.Immediate;
            return FormatUtil.Compare(q.Operation, days % modulo, q.Argument);
        });

        OnQuery<QueryConsciousEvent, bool>(q =>
        {
            // Someone who isn't in the party never counts as conscious (MAIN.EXE 0x3d154, 0x358d1)
            var member = Resolve<IGameState>().Party.StatusBarOrder.FirstOrDefault(x => x.Id == q.PartyMemberId);
            if (member == null)
                return false;
            const PlayerConditions mask = PlayerConditions.Unconscious | PlayerConditions.Paralysed | PlayerConditions.Fleeing | PlayerConditions.Asleep;
            return ((member.Effective?.Combat?.Conditions ?? 0) & mask) == 0;
        });

        OnQuery<QueryEventUsedEvent, bool>(_ =>
        {
            var context = (EventContext)Context;
            if (context.EventSet.Id.Type != AssetType.EventSet)
                return false;

            var game = Resolve<IGameState>();
            return game.IsEventUsed(context.EventSet.Id, context.LastAction);
        });

        // UAlbion always plays the full game data — never the demo. (The demo build of
        // the original gated some content behind this query.)
        OnQuery<QueryDemoVersionEvent, bool>(_ => false);

        OnQueryAsync<PromptPlayerEvent, bool>(async q =>
        {
            var context = (EventContext)Context;
            if (context.Source == null)
                return false;

            var innerEvent = new YesNoPromptEvent(new StringId(context.EventSet.StringSetId, q.Argument));
            return await RaiseQueryA(innerEvent);
        });

        OnQueryAsync<PromptPlayerNumericEvent, bool>(async q =>
        {
            var context = (EventContext)Context;
            if (context?.Source == null)
                return false;

            var innerEvent = new NumericPromptEvent(Base.SystemText.MsgBox_EnterNumber, 0, 9999);
            var result = await RaiseQueryA(innerEvent);
            return result == q.Argument;
        });

        // Both return the bit that EventChainOffEvent and ModifyNpcOffEvent set, so they are true if it's switched OFF (0x3cb79, 0x3cbe6)
        OnQuery<QueryChainActiveEvent, bool>(q => Resolve<IGameState>().IsChainDisabled(q.MapId, q.ChainNum));
        OnQuery<QueryNpcActiveOnMapEvent, bool>(q => Resolve<IGameState>().IsNpcDisabled(q.MapId, q.NpcNum));
        // QRY-01: guard the NPC array against OOB (q.Immediate is a byte, Npcs is fixed-size) and
        // null slots, mirroring the QueryUnkC handler below.
        OnQuery<QueryNpcXEvent, bool>(q => GetPosition(q.Immediate) is { } position && FormatUtil.Compare(q.Operation, position.X, q.Argument));
        OnQuery<QueryNpcYEvent, bool>(q => GetPosition(q.Immediate) is { } position && FormatUtil.Compare(q.Operation, position.Y, q.Argument));

        // The four formerly-unknown opcodes, RE batch 5C (dispatcher table 0x3ca53):

        // 0x0C = FACING: imm 0xFF → the party's facing quadrant (camera yaw, 0..3);
        // else NPC #imm's facing. Compared with the usual comparator.
        OnQuery<QueryUnkCEvent, bool>(q =>
        {
            var state = Resolve<IGameState>();
            int facing;
            if (q.Immediate == 0xFF)
            {
                facing = PartyFacingQuadrant();
            }
            else
            {
                var npc = q.Immediate < state.Npcs.Count ? state.Npcs[q.Immediate] : null;
                // Only on 2D maps, on 3D maps it's always false (MAIN.EXE 0x3ce07)
                if (npc == null || npc.Id.IsNone || TryResolve<IMapManager>()?.Current?.MapData?.MapType == UAlbion.Formats.Assets.Maps.MapType.ThreeD)
                    return false;
                facing = (int)npc.FacingDirection;
            }
            return FormatUtil.Compare(q.Operation, facing, q.Argument);
        });

        // 0x19 = LEADER SPEAKS LANGUAGE: leaderSheet[+8] & (1 << arg); op/imm ignored.
        OnQuery<QueryUnk19Event, bool>(q =>
        {
            var langs = Resolve<IGameState>().Leader?.Languages ?? 0;
            return ((int)langs & (1 << q.Argument)) != 0;
        });

        // 0x1E = TIME-OF-DAY SCHEDULE TICK: Compare(tickOfDay % 1152, op, arg) — the
        // same 48-per-hour M-tick the NPC waypoint tables use.
        OnQuery<QueryUnk1EEvent, bool>(q =>
            FormatUtil.Compare(q.Operation, Resolve<IGameState>().MTicksToday, q.Argument));

        // 0x21 = "IS IT LIGHT ENOUGH": true unless the map uses dungeon lighting (map
        // flags & 3 == 1) and the effective light (max(Light-spell pct, party light-item
        // total), cap 100) is below 25. Operands ignored by the original.
        OnQuery<QueryUnk21Event, bool>(_ => Magic.DungeonLighting.IsLightEnough(
            Resolve<IGameState>(),
            Resolve<IParty>(),
            TryResolve<IMapManager>()?.Current?.MapData,
            Resolve<IAssetManager>()));

        // Query subtypes decoded in RE batch 7 (docs/re/RE_MISC7.md §A, dispatcher 0x3ca53).

        // 0x0B = MAP LIGHT-ENVIRONMENT: Compare(mapFlags & 3, op, arg) — 0 always-light,
        // 1 dungeon-lighting, 2 day/night. (fcn @0x3cdbb)
        OnQuery<QueryUnkBEvent, bool>(q =>
        {
            int env = (int)(TryResolve<IMapManager>()?.Current?.MapData?.Flags ?? 0) & 3;
            return FormatUtil.Compare(q.Operation, env, q.Argument);
        });

        // 0x13 = LEADER LEVEL: Compare(leader.Level, op, arg). (fcn @0x3d0ca)
        OnQuery<QueryUnk13Event, bool>(q =>
            FormatUtil.Compare(q.Operation, Resolve<IGameState>().Leader?.Level ?? 0, q.Argument));

        // 0x25 = unconditional TRUE (its jump-table entry falls straight through to the merge —
        // the original never branches false here). The old `false` stub had the wrong polarity.
        OnQuery<QueryUnk25Event, bool>(_ => true);

        // 0x26 = LEADER SKILL[imm]: Compare(skill.Current, op, arg). imm 0 Melee / 1 Ranged /
        // 2 CriticalChance / 3 LockPicking. (fcn @0x3d…, word[sheet+imm*8+0x7A])
        OnQuery<QueryUnk26Event, bool>(q =>
        {
            var skills = Resolve<IGameState>().Leader?.Skills;
            int value = q.Immediate switch
            {
                0 => skills?.CloseCombat?.Current ?? 0,
                1 => skills?.RangedCombat?.Current ?? 0,
                2 => skills?.CriticalChance?.Current ?? 0,
                3 => skills?.LockPicking?.Current ?? 0,
                _ => 0
            };
            return FormatUtil.Compare(q.Operation, value, q.Argument);
        });

        // 0x27 = LEADER ATTRIBUTE[imm]: Compare(attr.Current, op, arg). imm 0..7 =
        // Strength..MagicTalent (word[sheet+imm*8+0x2A]). (CONFIRMED)
        OnQuery<QueryUnk27Event, bool>(q =>
        {
            var attrs = Resolve<IGameState>().Leader?.Attributes;
            int value = q.Immediate switch
            {
                0 => attrs?.Strength?.Current ?? 0,
                1 => attrs?.Intelligence?.Current ?? 0,
                2 => attrs?.Dexterity?.Current ?? 0,
                3 => attrs?.Speed?.Current ?? 0,
                4 => attrs?.Stamina?.Current ?? 0,
                5 => attrs?.Luck?.Current ?? 0,
                6 => attrs?.MagicResistance?.Current ?? 0,
                7 => attrs?.MagicTalent?.Current ?? 0,
                _ => 0
            };
            return FormatUtil.Compare(q.Operation, value, q.Argument);
        });

        // Still not implemented (need the chain's trigger context, which the current dispatch
        // doesn't thread through): 0x08 IsWordKnown(arg), 0x0D triggering-word match,
        // 0x24 triggering-item ItemType==arg. Default false = take the false branch. (docs/re/RE_MISC7 §A)
        OnQuery<QueryUnk8Event, bool>(_ => false);
        OnQuery<QueryUnkDEvent, bool>(_ => false);
        OnQuery<QueryUnk24Event, bool>(_ => false);
    }

    /// <summary>The tile of an NPC, or of the party if the number is 255 (0x3d834)</summary>
    (int X, int Y)? GetPosition(byte npcNum)
    {
        if (npcNum != 0xff)
        {
            var state = Resolve<IGameState>();
            if (npcNum >= state.Npcs.Count || state.Npcs[npcNum] is not { } npc || state.IsNpcDisabled(MapId.None, npcNum))
                return null;

            return (npc.X, npc.Y);
        }

        if (TryResolve<IParty>()?.Leader is not { } leader)
            return null;

        var position = leader.GetPosition();
        return TryResolve<IMapManager>()?.Current?.MapData?.MapType == UAlbion.Formats.Assets.Maps.MapType.ThreeD
            ? ((int)position.X, (int)position.Z)
            : ((int)System.MathF.Round(position.X), (int)System.MathF.Round(position.Y));
    }

    /// <summary>Camera yaw → facing quadrant 0..3 (the original's 0x153b38 word).</summary>
    int PartyFacingQuadrant()
    {
        var camera = TryResolve<UAlbion.Core.Visual.ICameraProvider>()?.Camera;
        if (camera == null)
            return 0;
        var look = camera.LookDirection;
        double angle = System.Math.Atan2(look.X, -look.Z);
        int quadrant = (int)System.Math.Round(angle / (System.Math.PI / 2), System.MidpointRounding.AwayFromZero);
        return (quadrant % 4 + 4) % 4;
    }
#pragma warning restore CA1506 // '.ctor' is coupled with '66' different types from '15' different namespaces. Rewrite or refactor the code to decrease its class coupling below '41'.

/*
        bool Query(QueryEvent query, Action<bool> continuation)
        {
            var context = Resolve<IEventManager>().Context;
            return InnerQuery(context, query, false, continuation);
        }

        public bool? QueryDebug(QueryEvent query)
        {
            if (query == null) throw new ArgumentNullException(nameof(query));
            var context = Resolve<IEventManager>().Context;
            bool result = true;
            InnerQuery(context, query, true, x => result = x);
            return result;
        }
*/
}
