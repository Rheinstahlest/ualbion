using UAlbion.Api.Eventing;
using UAlbion.Formats.Ids;
using UAlbion.Formats.MapEvents;
using UAlbion.Formats.ScriptEvents;
using UAlbion.Game.Events;
using UAlbion.Game.Gui;
using UAlbion.Game.Scenes;
using UAlbion.Game.State;

namespace UAlbion.Game.Combat;

public class CombatManager : GameComponent
{
    /*
    CombatManager
    |--Battle
      |--List<Mob> _mobs
      |--Mob[] _tiles
      |--Sprite (background)
      |-- Mobs contain a Monster, created by the Battle
    |--CombatDialog (owned by DialogManager, but CombatManager asks for it to be created)


     */
    public CombatManager()
    {
        OnAsync<EncounterEvent>(BeginCombat);
        OnAsync<EndCombatEvent>(OnCombatEnded);
        OnAsync<GameCompleteEvent>(_ => PlayEndgameAsync());
        // A load / new game / scenario warp mid-combat must tear the battle down — the old
        // battle otherwise survives with stale sheet references and eats every combat event.
        On<LoadGameEvent>(_ => AbortActiveBattle());
        On<NewGameEvent>(_ => AbortActiveBattle());
        On<SyntheticScenarioEvent>(_ => AbortActiveBattle());
    }

    Battle _currentBattle;

    void AbortActiveBattle()
    {
        if (_currentBattle == null)
            return;
        Info("[Combat] aborting live battle (load/new game supersedes it)");
        _currentBattle.AbortForLoad();
        _currentBattle = null;
    }

    // The events after an encounter are only run when the fight is over, and "result" tells them if it was won
    // (MAIN.EXE 0x3aee5: outcome 1 = victory and 4 = surrender are a success, a defeat ends the event chain).
    AlbionTask BeginCombat(EncounterEvent e)
    {
        MonsterGroupId groupId = e.GroupId;
        SpriteId backgroundId = e.BackgroundId;
        var context = Context as EventContext;
        // Guard against empty/missing monster groups — e.g. a saved NPC slot typed MonsterGroup but
        // set to MonsterGroup.Empty (seen on Jirinaar save loads), or an encounter referencing a
        // group that doesn't load. Without this we'd push the combat scene, flash it, then instantly
        // "win" against nobody (Battle logs an error and ends). There is nothing to fight — bail.
        if (groupId.IsNone || Assets.LoadMonsterGroup(groupId) == null)
        {
            Warn($"Ignoring encounter with empty/missing monster group {groupId}");
            return AlbionTask.CompletedTask;
        }

        if (backgroundId.IsNone)
            backgroundId = Resolve<IMapManager>().Current.MapData.CombatBackgroundId;

        // The original engine asserts fatally when no combat background loads (combat.c:419
        // in MAIN.EXE fcn.0004ac00) — every original fight supplies one, and the combat
        // PALETTE is looked up from the background index. Monster combat gfx are painted
        // for the combat palettes (default pal.24 DungeonCombat), so without this fallback
        // any map lacking a CombatBackgroundId renders the monsters in the map palette
        // (e.g. all-white in Jirinaar). Deliberate deviation (ledger §8): Dungeon chosen as
        // the generic fallback because it uses the monster gfx default palette; the original
        // has no fallback at all (it fatally asserts) — fail-soft is strictly better here.
        if (backgroundId.IsNone)
            backgroundId = (SpriteId)(CombatBackgroundId)Base.CombatBackground.Dungeon;

        Raise(new PushSceneEvent(SceneId.Combat));

        // Combat music (docs/re/RE_COMBATAUDIO.md, fcn.0004ac00): entry stops music AND the ambient
        // bed, then plays the FIXED battle track Song 26 (CombatMusic2) — no terrain/background
        // selection exists in the original. Exit restores both via SetMapMusic (0x4ae1a).
        Raise(new AmbientEvent(SongId.None)); // stop the ambient bed
        Raise(new PlayTrackEvent((SongId)Base.Song.CombatMusic2));

        var info = Assets.GetAssetInfo(backgroundId);
        if (info != null)
            Raise(new LoadPaletteEvent(info.PaletteId));

        var scene = Resolve<ISceneManager>().ActiveScene;
        var battle = new Battle(groupId, backgroundId);
        var bars = new CombatBorder();
        scene.Add(battle);
        scene.Add(bars);
        _currentBattle = battle;

        Raise(new DialogManager.CombatDialogEvent(battle));

        var source = new AlbionTaskCore("CombatManager.BeginCombat");
        battle.Complete += () =>
        {
            scene.Remove(battle);
            scene.Remove(bars);

            // If a game was loaded during the fight then its map is already shown, and there is nothing to go back to
            if (TryResolve<ISceneManager>()?.ActiveSceneId != SceneId.Combat)
                return;

            if (battle.Result == CombatResult.PartyKilled)
                return; // The game is over. The map stays asleep and the rest of the events isn't run any more

            Raise(new PopSceneEvent());
            // Restore music + ambient like the original's SetMapMusic on combat exit.
            Raise(new ResumeMapMusicEvent());

            if (context != null && battle.Result is CombatResult.Victory or CombatResult.Surrender)
                context.LastEventResult = true;
            source.Complete();
        };
        return source.UntypedTask;
    }

    // Drive the post-combat sequence on EndCombatEvent. PartyKilled → play the GameOver
    // video then bounce back to the main menu (matches the original Albion's behaviour on
    // total-party-kill). Victory / Retreat fall through to whatever the Battle hooked up
    // via its Complete callback in BeginCombat.
    AlbionTask OnCombatEnded(EndCombatEvent e)
    {
        if (e.Result == CombatResult.PartyKilled)
            return PartyWipedAsync();
        // Surrender (docs/re/RE_ASK_SURRENDER.md) only ends the fight. The events of the map go on with the ending,
        // the script EndSequence1 contains the videos itself.
        return AlbionTask.CompletedTask;
    }

    async AlbionTask PartyWipedAsync()
    {
        Raise(new GameOverEvent());
        // Game-over music (fcn.00035541 plays Song 43 with ambient + samples stopped).
        Raise(new AmbientEvent(SongId.None));
        Raise(new PlayTrackEvent((SongId)Base.Song.HalfBrokenMidi)); // = the game-over track (Song 43)
        // Animation x/y/unk are unused for full-screen videos like GameOver — pass 0s.
        await RaiseA(new PlayAnimationEvent(Base.Video.GameOver, 0, 0, 0, 0, 0, 0));
        if (TryResolve<IGameState>() is { Loaded: false }) // Otherwise another game has been loaded during the video
            Raise(new PushSceneEvent(SceneId.MainMenu));
    }

    // The end-of-game sequence: the four Endgame FLICs (Seed detonation / outro / credits) in
    // order, then a terminal return to the main menu. Mirrors PartyWipedAsync's video→menu shape.
    // Reached on boss surrender or an explicit game_complete script opcode. (B3 terminal win-state.)
    async AlbionTask PlayEndgameAsync()
    {
        foreach (var video in new[] { Base.Video.Endgame1, Base.Video.Endgame2, Base.Video.Endgame3, Base.Video.Endgame4 })
            await RaiseA(new PlayAnimationEvent(video, 0, 0, 0, 0, 0, 0));
        Raise(new PushSceneEvent(SceneId.MainMenu));
    }
}
