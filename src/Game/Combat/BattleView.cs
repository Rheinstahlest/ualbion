using System;
using System.Collections.Generic;
using System.Numerics;
using UAlbion.Api.Eventing;
using UAlbion.Api.Visual;
using UAlbion.Core.Events;
using UAlbion.Core.Visual;
using UAlbion.Formats.Assets.Save;
using UAlbion.Formats.Assets.Sheets;
using UAlbion.Formats.Ids;
using UAlbion.Game.State;

namespace UAlbion.Game.Combat;

/// <summary>
/// The animated battle view: draws each monster's big combat graphic over the backdrop
/// using the original's CONFIRMED mini-3D projection (RE'd from MAIN.EXE — see
/// docs/re/RE_COMBAT.md "Battle view rendering"): camera height 83, focal length 148,
/// tile→world x = 64·col − 160, z = 128 − 64·row (row 3 ⇒ z = −21.33), screen
/// = (180 + 148x/(z+148), 96 + 148·83/(z+148)), sprite scale 148/(z+148) on top of the
/// monster's Width/HeightPercentage, bottom-centre anchored. Physical gfx frames are
/// animation-list frame ×2 (odd frames are shadow masks, drawn as the ground shadow).
/// Idle is the static Move[0] frame; the acting combatant plays Melee or Ranged, damaged ones
/// play Hit (with the file-0x28 #46/#47 damage splash at 200%+4·damage), killed ones play Die
/// and freeze on the last frame as a corpse — all at the original's animation
/// rate (effects at 2 engine frames per gfx frame). Party members are never drawn (the
/// original has no party battle sprites). Render classes 2/3/4 (MONCHAR +0x0D) get the
/// RE'd sine hover bob (±4-6 world units, 3.0-4.95 s, random phase; 2/4 add an X sway);
/// class 2 (ghostly) draws translucent; multi-tile moves WalkPath-lerp along their
/// waypoints. Banished demonic corpses play the soul-rise lift/shrink/fade with 3 wisps
/// (RE 6 worker 0xa1b20). Shadows are 50 %-opacity silhouettes instead of the darkening
/// LUT blit (deliberate deviation).
/// </summary>
public class BattleView : GameComponent
{
    sealed class Mob
    {
        public Sprite Sprite;
        public Sprite Shadow;
        public ICombatParticipant Participant;
        public CombatAnimationId Animation = CombatAnimationId.Move;
        public int AnimationStep;
        public bool OneShot;
        public bool Dying; // Die anim pending/playing; on tile clear the mob becomes a corpse
        public int Tile;
        public float PushZ; // How far a hit throws it back

        // Hover bob (RE 5A, oscillator cb 0x54eeb): render classes 2 (ghostly) / 3
        // (flying) / 4 (sway) attach true-sine oscillators at 20 Hz — amplitude uniform
        // 4.00..5.99 world units (tile = 64), period 60..99 ticks (3.0..4.95 s), random
        // phase; classes 2/4 add an equal X sway. Ground monsters (class 1) hold still.
        public int RenderClass = 1;
        public float BobAmplitude;
        public int BobPeriod;
        public int BobPhase;
        public float SwayAmplitude;
        public int SwayPeriod;
        public int SwayPhase;

        public float BobOffset =>
            RenderClass >= 2 && BobPeriod > 0
                ? BobAmplitude * MathF.Sin(2 * MathF.PI * BobPhase / BobPeriod)
                : 0;

        public float SwayOffset =>
            RenderClass is 2 or 4 && SwayPeriod > 0
                ? SwayAmplitude * MathF.Sin(2 * MathF.PI * SwayPhase / SwayPeriod)
                : 0;

        // Soul-rise dissolve (RE 6 worker 0xa1b20): a banished demon's body rises in
        // world-Y at 250 units/frame toward 26000, shrinking by 3%/frame (floor 10%),
        // drawn translucent, then is removed. Spawns 3 rising soul wisps. Replaces the
        // normal Die-and-freeze for that mob.
        public bool SoulRising;
        public float SoulRiseWorldY;     // world units risen so far
        public float SoulRiseScale = 1f; // shrinks toward 0.1

        // WalkPath lerp (RE 5A, vtable_2 sub 3 @0x52019): the sprite interpolates along
        // the waypoints at N engine frames per tile (N = Move anim length), stepping
        // the Move animation every engine frame while walking.
        public List<int> WalkPath;       // [start, wp1, wp2, ...] tile indices
        public int WalkSegment;          // index of the segment's START waypoint
        public int WalkFrame;            // engine frames into the current segment
        public int WalkFramesPerTile = 9;
        public bool Walking => WalkPath != null;

        public (float Col, float Row) WalkPosition(int columns)
        {
            if (WalkPath == null || WalkSegment + 1 >= WalkPath.Count)
                return (Tile % columns, Tile / (float)columns);
            int a = WalkPath[WalkSegment], b = WalkPath[WalkSegment + 1];
            float t = WalkFramesPerTile <= 0 ? 1 : Math.Clamp(WalkFrame / (float)WalkFramesPerTile, 0, 1);
            float col = (a % columns) + ((b % columns) - (a % columns)) * t;
            float row = (a / columns) + ((b / columns) - (a / columns)) * t;
            return (col, row);
        }
    }

    sealed class Effect
    {
        public Sprite Sprite;
        public Vector2 Centre; // UI pixels
        public float Scale;    // total scale (projection × 200%+4·damage)
        public int Frame;
        public int FrameCount;
        public int Counter;

        // Projectile flight (spell casts): the effect glides from Centre toward Target over
        // FlightFrames; on arrival OnArrive fires (spawn the impact) and the projectile is
        // removed. Non-projectile effects leave FlightFrames 0.
        public Vector2 Target;
        public int FlightFrames;
        public int FlightElapsed;
        public Vector2 CentreNow; // current interpolated position while flying
        public System.Action OnArrive;
        public bool Loop; // impact bursts play once; projectiles loop their frames while flying

        // Projectiles of weapons fly in a straight line through the world and shrink with the distance.
        public bool InWorld;
        public Vector3 From;
        public Vector3 To;
        public int FramesPerStep = FramesPerEffectStep;
    }

    const float UiW = 360f, UiH = 240f;
    const float SecondsPerFrame = 1f / 60f; // The view runs at a fixed rate, whatever the frame rate of the game is
    const int MaxFramesPerUpdate = 6;

    // MAIN.EXE 0x4af0b adds the passed 60 Hz timer ticks PLUS ONE on every frame it draws, takes three of them for a logic
    // tick, and steps the animations on every third logic tick. At 60 frames per second this makes 40 logic ticks and 13.3
    // animation steps per second, twice of what the timer alone would give (a recording of the original shows 14 to 15).
    const int TimerTicksPerFrame = 2;
    const int TimerTicksPerLogicTick = 3;
    const int LogicTicksPerAnimStep = 3;
    const float FramesPerLogicTick = (float)TimerTicksPerLogicTick / TimerTicksPerFrame;
    const int MaxWaitFrames = 600; // The fight must go on, even if an animation never ends

    const int FramesPerEffectStep = 2; // hit-splash etc run at 2 engine frames per gfx frame (CONFIRMED)

    // Draw-order: the world's render passes end at 0x202 and the UI layout assigns
    // orders from Interface+1 (0x302) upward, so the combat presentation slots into the
    // unused 0x203..0x300 band: backdrop, then shadows (the original's "pass 1"), then
    // monster rows back-to-front (painter's algorithm, like the original's
    // worldZ-descending qsort), then hit effects on top. These sprites are NoDepthTest,
    // so the DrawLayer IS the draw order — rows must get distinct layers or overlapping
    // monsters with different textures would sort arbitrarily.
    public const DrawLayer BackdropLayer = (DrawLayer)0x2F0;
    const DrawLayer ShadowLayer = (DrawLayer)0x2F1;
    const DrawLayer EffectLayer = (DrawLayer)0x2FE;
    static DrawLayer RowLayer(int row) => (DrawLayer)(0x2F2 + row); // rows 0..3 => 0x2F2..0x2F5

    const float PushBack = 20f; // world units (0x7d0 / 100)

    // Soul-rise tuning, RE 6 worker 0xa1b20 (world units; tile = 64): body lifts at
    // 250 u/frame to 26000, shrinks 3%/frame (floor 10%); 3 wisps rise at 100-150 u/frame.
    const float SoulRiseSpeed = 250f;
    const float SoulRiseTargetY = 26000f;
    const float SoulRiseShrinkPerFrame = 0.03f;
    const float SoulRiseMinScale = 0.10f;

    sealed class Wisp { public Sprite Sprite; public float UiX; public float UiY; public float VelUiY; public int Frames; }

    readonly IReadOnlyBattle _battle;
    readonly Dictionary<int, Mob> _mobs = [];
    readonly List<Mob> _corpses = [];
    readonly List<Mob> _soulRisers = []; // banished demons mid-dissolve (detached from their cleared tile)
    readonly List<Effect> _effects = [];
    readonly List<Wisp> _wisps = [];
    readonly List<Waiter> _waiters = [];
    readonly HashSet<int> _impacts = []; // tiles whose current hit was already shown by a CombatImpactEvent
    float _elapsed;
    int _timerTicks;
    int _logicTicks;

    sealed class Waiter
    {
        public System.Func<bool> IsDone;
        public int Frames;
        public AlbionTaskCore Task;
    }

    float _fastSeconds;

    public BattleView(IReadOnlyBattle battle)
    {
        _battle = battle ?? throw new System.ArgumentNullException(nameof(battle));
        On<EngineUpdateEvent>(e =>
        {
            _fastSeconds -= e.DeltaSeconds;
            _elapsed = Math.Min(_elapsed + e.DeltaSeconds * (_fastSeconds > 0 ? 3 : 1), MaxFramesPerUpdate * SecondsPerFrame);
            while (_elapsed >= SecondsPerFrame && IsSubscribed)
            {
                _elapsed -= SecondsPerFrame;
                Update();
            }
        });
        On<UAlbion.Game.Events.FastForwardEvent>(_ =>
        {
            if (ReadVar(V.Game.Ui.FastSceneKey)) // The key is held
                _fastSeconds = 0.15f;
        });
        OnAsync<CombatStrikeEvent>(OnStrike);
        OnAsync<CombatImpactEvent>(OnImpact);
        OnAsync<CombatDeathEvent>(OnDeath);
        OnAsync<CombatSettleEvent>(_ => WaitUntil(IsSettled));
        On<CombatHitEvent>(OnHit);
        On<CombatWalkEvent>(OnWalk);
        On<CombatSoulRiseEvent>(OnSoulRise);
        On<CombatSpellCastEvent>(OnSpellCast);
    }

    AlbionTask WaitUntil(System.Func<bool> isDone)
    {
        if (isDone())
            return AlbionTask.CompletedTask;

        var waiter = new Waiter { IsDone = isDone, Task = new AlbionTaskCore("BattleView.WaitUntil") };
        _waiters.Add(waiter);
        return waiter.Task.UntypedTask;
    }

    void UpdateWaiters()
    {
        for (int i = 0; i < _waiters.Count;)
        {
            var waiter = _waiters[i];
            if (!waiter.IsDone() && ++waiter.Frames < MaxWaitFrames)
            {
                i++;
                continue;
            }

            _waiters.RemoveAt(i);
            waiter.Task.Complete(); // The fight goes on right here, and may even end
            if (!IsSubscribed)
                return;
        }
    }

    bool IsSettled()
    {
        if (_effects.Count > 0)
            return false;

        foreach (var mob in _mobs.Values)
            if (mob.OneShot || mob.Walking)
                return false;

        foreach (var corpse in _corpses)
            if (!IsLying(corpse))
                return false;

        return true;
    }

    /// <summary>
    /// The swing of a monster (MAIN.EXE 0x52189) or of a party member, who is not visible (0x51b51), or a shot (0x521d5, 0x51c91).
    /// </summary>
    AlbionTask OnStrike(CombatStrikeEvent e)
    {
        _mobs.TryGetValue(e.TileIndex, out var mob);
        bool ranged = e.Missile >= 0;
        if (mob != null)
            SetAnimation(e.TileIndex, ranged ? CombatAnimationId.Ranged : CombatAnimationId.Melee);

        Effect effect = null;
        if (ranged)
            effect = LaunchMissile(e.Missile, e.TileIndex, e.TargetTile);
        else if (mob == null)
        {
            var (x, y, scale) = Project(GetAimPoint(e.TargetTile));
            effect = SpawnBurst(Base.CombatGfx.DamageSwipe, new Vector2(x, y), scale * 1.5f, 1);
        }

        return WaitUntil(() => mob is not { OneShot: true } && (effect == null || !_effects.Contains(effect)));
    }

    /// <summary>
    /// The victim is thrown back a bit while the splash plays (MAIN.EXE 0x522f4)
    /// </summary>
    AlbionTask OnImpact(CombatImpactEvent e)
    {
        _impacts.Add(e.TileIndex);
        SetAnimation(e.TileIndex, CombatAnimationId.Hit);
        if (_mobs.TryGetValue(e.TileIndex, out var mob))
            mob.PushZ = PushBack;

        var effect = SpawnSplash(e.TileIndex, e.Amount);
        return WaitUntil(() =>
        {
            if (effect != null && _effects.Contains(effect))
                return false;
            if (mob != null)
                mob.PushZ = 0;
            return true;
        });
    }

    AlbionTask OnDeath(CombatDeathEvent e)
    {
        if (!_mobs.TryGetValue(e.TileIndex, out var mob))
            return AlbionTask.CompletedTask;

        StartDying(mob);
        return WaitUntil(() => IsLying(mob));
    }

    static void StartDying(Mob mob)
    {
        mob.Animation = CombatAnimationId.Die;
        mob.AnimationStep = 0;
        mob.OneShot = false;
        mob.Dying = true;
        mob.PushZ = PushBack;
    }

    static bool IsLying(Mob corpse)
        => corpse.AnimationStep >= GetSequenceLength(corpse.Participant?.Effective?.Monster, CombatAnimationId.Die) - 1;

    // The original plays some animations forwards and then backwards, depending on the monster (MAIN.EXE 0x4d36f)
    static bool IsPingPong(MonsterData monster, CombatAnimationId animation, int frameCount)
        => frameCount > 2 && (monster.Unk37 & (1 << (int)animation)) != 0;

    static int GetSequenceLength(MonsterData monster, CombatAnimationId animation)
    {
        if (monster?.Animations == null || !monster.Animations.TryGetValue(animation, out var frames) || frames == null)
            return 0;
        return IsPingPong(monster, animation, frames.Length) ? 2 * frames.Length - 2 : frames.Length;
    }

    static int GetSequenceFrame(MonsterData monster, CombatAnimationId animation, int step)
    {
        int length = GetSequenceLength(monster, animation);
        if (length == 0)
            return 0;

        var frames = monster.Animations[animation];
        step %= length;
        return frames[step < frames.Length ? step : length - step];
    }

    // The projectiles of MAIN.EXE 0x13e370: the pictures for flying away to the right, away to the left, towards the party
    // to the right and to the left, and the speed in world units per logic tick.
    static readonly (Base.CombatGfx AwayRight, Base.CombatGfx AwayLeft, Base.CombatGfx NearRight, Base.CombatGfx NearLeft, int Speed)[] Missiles =
    [
        (Base.CombatGfx.Arrow2Away, Base.CombatGfx.ArrowGreenUp, Base.CombatGfx.ArrowGreenDown, Base.CombatGfx.Arrow2Towards, 10),
        (Base.CombatGfx.Arrow1Away, Base.CombatGfx.ArrowRedUp, Base.CombatGfx.ArrowRedDown, Base.CombatGfx.Arrow1Towards, 10),
        (Base.CombatGfx.CrystalAxe, Base.CombatGfx.CrystalAxe, Base.CombatGfx.CrystalAxe, Base.CombatGfx.CrystalAxe, 10),
        (Base.CombatGfx.DaggerAway, Base.CombatGfx.DaggerUp, Base.CombatGfx.DaggerDown, Base.CombatGfx.DaggerTowards, 10),
        (Base.CombatGfx.RedSpotAway, Base.CombatGfx.RedSpot4, Base.CombatGfx.RedSpot3, Base.CombatGfx.RedSpotTowards, 15),
        (Base.CombatGfx.GreenMissileDown, Base.CombatGfx.GreenMissileTowards, Base.CombatGfx.GreenMissileDown, Base.CombatGfx.GreenMissileTowards, 15),
        (Base.CombatGfx.SmallRock1, Base.CombatGfx.SmallRock1, Base.CombatGfx.SmallRock1, Base.CombatGfx.SmallRock1, 7),
        (Base.CombatGfx.SmallRock2, Base.CombatGfx.SmallRock2, Base.CombatGfx.SmallRock2, Base.CombatGfx.SmallRock2, 7),
        (Base.CombatGfx.BoltGreenAway, Base.CombatGfx.BoltGreenUp, Base.CombatGfx.BoltGreenDown, Base.CombatGfx.BoltGreenTowards, 12),
        (Base.CombatGfx.BoltOrangeAway, (Base.CombatGfx)85, Base.CombatGfx.BoltRedDown, Base.CombatGfx.BoltOrangeTowards, 12)
    ];

    Effect LaunchMissile(int kind, int fromTile, int toTile)
    {
        if (kind >= Missiles.Length)
            return null;

        var missile = Missiles[kind];
        var from = GetAimPoint(fromTile);
        var to = GetAimPoint(toTile);
        bool right = Project(to).X >= Project(from).X;
        bool away = to.Z >= from.Z;
        SpriteId gfxId = away
            ? right ? missile.AwayRight : missile.AwayLeft
            : right ? missile.NearRight : missile.NearLeft;

        var tex = Assets.LoadTexture(gfxId);
        if (tex?.Regions is not { Count: > 0 })
            return null;

        int ticks = Math.Max(1, (int)(Vector3.Distance(from, to) / missile.Speed));
        var effect = new Effect
        {
            Sprite = AttachChild(new Sprite(gfxId, EffectLayer,
                SpriteKeyFlags.NoTransform | SpriteKeyFlags.NoDepthTest, SpriteFlags.LeftAligned)),
            InWorld = true,
            From = from,
            To = to,
            FlightFrames = Math.Max(1, (int)(ticks * FramesPerLogicTick)),
            FrameCount = tex.Regions.Count,
        };
        LayoutMissile(effect);
        _effects.Add(effect);
        return effect;
    }

    void LayoutMissile(Effect effect)
    {
        float t = Math.Clamp(effect.FlightElapsed / (float)effect.FlightFrames, 0f, 1f);
        var (x, y, scale) = Project(Vector3.Lerp(effect.From, effect.To, t));
        effect.Scale = 1.5f * scale;
        LayoutEffectAt(effect, new Vector2(x, y), null);
    }

    /// <summary>
    /// Where strikes and projectiles start and end (MAIN.EXE 0x53208): three quarters up the body of a monster, and for the
    /// party, who is not visible, a point just in front of the camera.
    /// </summary>
    Vector3 GetAimPoint(int tile)
    {
        int col = tile % SavedGame.CombatColumns, row = tile / SavedGame.CombatColumns;
        if (_mobs.TryGetValue(tile, out var mob))
        {
            float height = 0.75f * GetBodyHeight(mob, 1.0f) - (mob.Participant?.Effective?.Monster?.Unk152 ?? 0);
            return new Vector3(TileToWorldX(col), height, TileToWorldZ(row) + mob.PushZ);
        }

        return row >= SavedGame.CombatRowsForMobs
            ? new Vector3(16f * col - 40f, 80f, -109.99f)
            : new Vector3(TileToWorldX(col), 0, TileToWorldZ(row));
    }

    Effect SpawnBurst(SpriteId gfxId, Vector2 centre, float scale, int framesPerStep)
    {
        var tex = Assets.LoadTexture(gfxId);
        if (tex?.Regions is not { Count: > 0 })
            return null;

        var effect = new Effect
        {
            Sprite = AttachChild(new Sprite(gfxId, EffectLayer,
                SpriteKeyFlags.NoTransform | SpriteKeyFlags.NoDepthTest, SpriteFlags.LeftAligned)),
            Centre = centre,
            Scale = scale,
            FrameCount = tex.Regions.Count,
            FramesPerStep = framesPerStep
        };
        LayoutEffect(effect, tex);
        _effects.Add(effect);
        return effect;
    }

    // Cast VISUAL (RE'd in docs/re/RE_SPELLANIM.md, table in CombatSpellFx): the Dji-Kas school
    // orb, the caster→target projectile, and the on-target impact. Fire-and-forget: the
    // sprites animate over the following frames (the original blocks the round; the remake
    // overlaps them with the hit playback — approximate timing, faithful visuals).
    void OnSpellCast(CombatSpellCastEvent e)
    {
        SetAnimation(e.CasterTile, CombatAnimationId.Magic); // vtable_2 sub 7, 0x522ba

        var fx = CombatSpellFxTable.Get(e.SpellId);
        if (fx == null || e.TargetTiles == null)
            return;

        Vector2 CentreOf(int tile)
        {
            int col = tile % SavedGame.CombatColumns, row = tile / SavedGame.CombatColumns;
            if (row >= SavedGame.CombatRowsForMobs) // party rows: the virtual aim point
                return new Vector2(24f + 62.4f * col, 108f);
            var (x, y, rowScale) = TileToScreen(col, row);
            return new Vector2(x, y - 0.4f * GetBodyHeightAt(tile, rowScale));
        }

        var casterCentre = CentreOf(e.CasterTile);

        foreach (var targetTile in e.TargetTiles)
        {
            var targetCentre = CentreOf(targetTile);
            int tile = targetTile; // capture for the closure

            // Dji-Kas school orb flies caster→target first, then the impact.
            if (fx.Orb is { } orb)
                SpawnProjectile(orb, casterCentre, targetCentre, 24, () => SpawnImpact(fx, tile, targetCentre));
            else if (fx.Projectile is { } proj)
                SpawnProjectile(proj, fx.CasterOrigin ? casterCentre : targetCentre + new Vector2(0, -60), targetCentre, 18,
                    () => SpawnImpact(fx, tile, targetCentre));
            else
                SpawnImpact(fx, tile, targetCentre); // condition/flash spells: straight to the impact
        }
    }

    void SpawnImpact(CombatSpellFx fx, int tile, Vector2 centre)
    {
        var gfxId = (SpriteId)fx.Impact;
        var tex = Assets.LoadTexture(gfxId);
        if (tex?.Regions is not { Count: > 0 })
            return;

        int row = tile / SavedGame.CombatColumns;
        float scale = row >= SavedGame.CombatRowsForMobs ? 2.5f : TileToScreen(tile % SavedGame.CombatColumns, row).Scale * 2.0f;

        var sprite = AttachChild(new Sprite(gfxId, EffectLayer,
            SpriteKeyFlags.NoTransform | SpriteKeyFlags.NoDepthTest, SpriteFlags.LeftAligned));
        var effect = new Effect { Sprite = sprite, Centre = centre, Scale = scale, FrameCount = tex.Regions.Count };
        LayoutEffect(effect, tex);
        _effects.Add(effect);
    }

    void SpawnProjectile(Base.CombatGfx gfx, Vector2 from, Vector2 to, int flightFrames, System.Action onArrive)
    {
        var gfxId = (SpriteId)gfx;
        var tex = Assets.LoadTexture(gfxId);
        if (tex?.Regions is not { Count: > 0 })
        {
            onArrive?.Invoke(); // no gfx — still show the impact
            return;
        }

        var sprite = AttachChild(new Sprite(gfxId, EffectLayer,
            SpriteKeyFlags.NoTransform | SpriteKeyFlags.NoDepthTest, SpriteFlags.LeftAligned));
        var effect = new Effect
        {
            Sprite = sprite,
            Centre = from,
            Target = to,
            FlightFrames = Math.Max(1, flightFrames),
            Scale = 1.5f,
            FrameCount = tex.Regions.Count,
            Loop = true,
            OnArrive = onArrive,
        };
        LayoutEffect(effect, tex);
        _effects.Add(effect);
    }

    float GetBodyHeightAt(int tile, float rowScale)
        => _mobs.TryGetValue(tile, out var mob) ? GetBodyHeight(mob, rowScale) : 32f * rowScale;

    /// <summary>
    /// Banish dissolve (RE 6): mark the mob soul-rising (it lifts/shrinks/fades and is
    /// then removed instead of becoming a corpse) and spawn 3 rising translucent wisps
    /// (combat-gfx #40). Arrives before the kill's CombatHitEvent, which OnHit then skips.
    /// </summary>
    void OnSoulRise(CombatSoulRiseEvent e)
    {
        if (!_mobs.TryGetValue(e.TileIndex, out var mob))
            return;

        mob.SoulRising = true;
        mob.Sprite.Flags = mob.Sprite.Flags.SetOpacity(0.6f);

        // Spawn 3 rising translucent soul wisps (RE 6: comgfx #40, render kind 8) near the
        // body's feet point, drifting up. Velocity is in UI pixels (the exact world-unit
        // figure isn't player-distinguishable; the body lift/shrink below uses the RE
        // constants verbatim).
        var (x, y, _) = TileToScreen(e.TileIndex % SavedGame.CombatColumns, e.TileIndex / SavedGame.CombatColumns);
        var rng = TryResolve<IRandom>();
        int Roll(int n) => rng?.Generate(n) ?? 0;
        for (int i = 0; i < 3; i++)
        {
            var sprite = AttachChild(new Sprite(
                (SpriteId)Base.CombatGfx.HGradientBlue, // comgfx #40 = soul sprite (RE 6)
                EffectLayer,
                SpriteKeyFlags.NoTransform | SpriteKeyFlags.NoDepthTest,
                SpriteFlags.LeftAligned.SetOpacity(0.6f)));
            _wisps.Add(new Wisp
            {
                Sprite = sprite,
                UiX = x + (Roll(21) - 10),  // ±10 UI px jitter
                UiY = y - Roll(20),         // staggered over the body's lower band
                VelUiY = 2f + Roll(2)       // 2-3 UI px/frame up
            });
        }
    }

    /// <summary>
    /// A combatant walked: re-key its mob to the destination tile and start the
    /// WalkPath lerp (the battle state has already committed the final tile).
    /// </summary>
    void OnWalk(CombatWalkEvent e)
    {
        if (e.Waypoints is not { Count: > 0 } || !_mobs.TryGetValue(e.FromTile, out var mob))
            return;

        int dest = e.Waypoints[^1];
        _mobs.Remove(e.FromTile);
        _mobs[dest] = mob;
        mob.Tile = dest;

        var path = new List<int>(e.Waypoints.Count + 1) { e.FromTile };
        path.AddRange(e.Waypoints);
        mob.WalkPath = path;
        mob.WalkSegment = 0;
        mob.WalkFrame = 0;

        // N engine frames per tile, N = Move anim length (RE 5A).
        var monster = mob.Participant?.Effective?.Monster;
        int moveLen = 9;
        if (monster?.Animations != null
            && monster.Animations.TryGetValue(CombatAnimationId.Move, out var frames)
            && frames is { Length: > 0 })
        {
            moveLen = frames.Length;
        }
        mob.WalkFramesPerTile = Math.Max(1, moveLen);

        mob.Animation = CombatAnimationId.Move;
        mob.AnimationStep = 0;
        mob.OneShot = false;
    }

    void OnHit(CombatHitEvent e)
    {
        if (_impacts.Remove(e.TileIndex))
            return; // The recoil was already shown, and the death gets its own event

        if (e.Heal || e.Amount <= 0)
            return; // Nobody recoils from a miss

        if (e.Killed)
        {
            // Die-and-freeze: vtable_2 sub 9 plays Die then leaves the sprite on the LAST
            // Die frame as a corpse (non-demonic ground monsters — the common case).
            // A banished demon is already soul-rising — leave it to that path, don't
            // overwrite it with the corpse freeze or splash.
            if (_mobs.TryGetValue(e.TileIndex, out var mob))
            {
                if (mob.SoulRising)
                    return;
                StartDying(mob);
            }
        }
        else
            SetAnimation(e.TileIndex, CombatAnimationId.Hit);

        SpawnSplash(e.TileIndex, e.Amount);
    }

    void SetAnimation(int tileIndex, CombatAnimationId animation)
    {
        if (_mobs.TryGetValue(tileIndex, out var mob) && !mob.Dying && HasFrames(mob, animation))
        {
            mob.Animation = animation;
            mob.AnimationStep = 0;
            mob.OneShot = true; // revert to idle once the sequence completes
        }
    }

    /// <summary>
    /// Hit feedback effect — RE'd from vtable_2 sub 8: monsters get the impact splash
    /// (file 0x28 #46) over the victim's chest point (feet + 3/4 of the scaled height);
    /// party members get the cast-burst (#47) at their virtual aim point
    /// (24 + 62.4·col, 108 — the party "stands just behind the camera" at z=-110,
    /// projection scale 3.89). Both at scale (200 + 4·damage)% on top of the projection.
    /// </summary>
    Effect SpawnSplash(int tileIndex, int amount)
    {
        bool isMonster = _mobs.ContainsKey(tileIndex); // Monsters can also stand in the first row of the party
        if (!isMonster && tileIndex / SavedGame.CombatColumns < SavedGame.CombatRowsForMobs)
            return null;

        var (x, y, scale) = Project(GetAimPoint(tileIndex));
        return SpawnBurst(
            isMonster ? Base.CombatGfx.DamageSplat : Base.CombatGfx.DamageScratch,
            new Vector2(x, y),
            scale * (200f + 4f * amount) / 100f,
            FramesPerEffectStep);
    }

    float GetBodyHeight(Mob mob, float rowScale)
    {
        var monster = mob.Participant?.Effective?.Monster;
        float hPct = monster == null || monster.HeightPercentage <= 0 ? 100 : monster.HeightPercentage;
        var tex = Assets.LoadTexture(mob.Participant?.Effective?.CombatGfx ?? SpriteId.None);
        float frameH = tex?.Regions is { Count: > 0 } ? tex.Regions[mob.Sprite.Frame % tex.Regions.Count].Height : 32;
        return frameH * hPct / 100f * rowScale;
    }

    /// <summary>
    /// Tile (col,row) → (screen UI x, baseline y, scale): the original's mini-3D
    /// projection (CONFIRMED). World x = 64·col − 160, ground z = 128 − 64·row except
    /// row 3 which sits at z = −21.33; camera height 83, focal length 148;
    /// screenX = 180 + 148·x/(z+148), baselineY = 96 + 148·83/(z+148),
    /// scale = 148/(z+148). Resulting row scales: 0.536 / 0.698 / 1.0 / 1.168.
    /// </summary>
    static (float X, float Y, float Scale) TileToScreen(float col, float row, float pushZ = 0)
        => Project(new Vector3(TileToWorldX(col), 0, TileToWorldZ(row) + pushZ));

    static float TileToWorldX(float col) => 64f * col - 160f;
    static float TileToWorldZ(float row) => row > 2 ? -21.33f * (row - 2) : 128f - 64f * row;

    static (float X, float Y, float Scale) Project(Vector3 world)
    {
        const float Focal = 148f, CameraHeight = 83f;
        float invDepth = Focal / (world.Z + Focal);
        return (180f + world.X * invDepth, 96f + (CameraHeight - world.Y) * invDepth, invDepth);
    }

    void Update()
    {
        _timerTicks += TimerTicksPerFrame;
        bool stepBob = _timerTicks >= TimerTicksPerLogicTick; // on logic ticks (oscillator cb 0x54eeb)
        bool stepAnims = false;
        if (stepBob)
        {
            _timerTicks -= TimerTicksPerLogicTick;
            stepAnims = ++_logicTicks % LogicTicksPerAnimStep == 0;
        }

        if (stepBob)
        {
            foreach (var m in _mobs.Values)
            {
                if (m.RenderClass < 2) continue;
                if (m.BobPeriod > 0) m.BobPhase = (m.BobPhase + 1) % m.BobPeriod;
                if (m.SwayPeriod > 0) m.SwayPhase = (m.SwayPhase + 1) % m.SwayPeriod;
            }
        }

        for (int tile = 0; tile < SavedGame.CombatRows * SavedGame.CombatColumns; tile++)
        {
            int row = tile / SavedGame.CombatColumns;
            if (row > SavedGame.CombatRowsForMobs)
                continue; // party rows aren't drawn; monsters may advance into row 3 (z=-21.33)

            var occupant = _battle.GetTile(tile);
            var monster = occupant?.Effective?.Monster;

            // Monsters only — the original never draws party battle sprites (no back-view
            // gfx exist), and party sheets can carry junk Monster/CombatGfx data.
            if (occupant == null || monster == null || occupant.Effective.CombatGfx.IsNone
                || occupant.SheetId.Type != UAlbion.Config.AssetType.MonsterSheet)
            {
                if (_mobs.Remove(tile, out var stale))
                {
                    // A dying monster's tile is cleared by Battle the moment it's killed.
                    if (stale.SoulRising)
                    {
                        // Banished: keep dissolving upward as a detached sprite.
                        stale.Shadow?.Remove();
                        stale.Shadow = null;
                        _soulRisers.Add(stale);
                    }
                    else if (stale.Dying && HasFrames(stale, CombatAnimationId.Die))
                    {
                        // Keep the sprite as a corpse frozen on its last Die frame.
                        _corpses.Add(stale);
                    }
                    else
                    {
                        stale.Sprite.Remove();
                        stale.Shadow?.Remove();
                    }
                }
                continue;
            }

            if (!_mobs.TryGetValue(tile, out var mob) || !ReferenceEquals(mob.Participant, occupant))
            {
                if (mob != null)
                {
                    mob.Sprite.Remove();
                    mob.Shadow?.Remove();
                }

                // Render class (MONCHAR +0x0D): class 2 (ghostly) draws translucent
                // (the original's render kind 8) — resolved before sprite creation.
                int renderClass = Math.Max((int)occupant.Effective.UnkownD, 1);
                var bodyFlags = SpriteFlags.LeftAligned;
                if (renderClass == 2)
                    bodyFlags = bodyFlags.SetOpacity(0.6f);

                mob = new Mob
                {
                    Participant = occupant,
                    Tile = tile,
                    Sprite = AttachChild(new Sprite(
                        occupant.Effective.CombatGfx,
                        RowLayer(row), // above the backdrop+shadows, below the UI; back rows draw first
                        SpriteKeyFlags.NoTransform | SpriteKeyFlags.NoDepthTest,
                        bodyFlags)),
                    // The ground shadow: the odd physical frame is the mask, drawn in the
                    // original's pass 1 (under every body sprite) centred on the feet
                    // (anchor 50,50). Deliberate deviation (ledger §8): drawn as a
                    // half-opacity BLACK silhouette (DropShadow renders every opaque mask
                    // pixel black — the mask's own palette colour is a light grey); the
                    // original darkens the backdrop through a dest-pixel LUT the sprite
                    // pipeline can't express. Visually identical minus palette quantisation.
                    Shadow = AttachChild(new Sprite(
                        occupant.Effective.CombatGfx,
                        ShadowLayer,
                        SpriteKeyFlags.NoTransform | SpriteKeyFlags.NoDepthTest,
                        (SpriteFlags.LeftAligned | SpriteFlags.DropShadow).SetOpacity(0.5f))),
                };
                // Hover-bob oscillators (RE 5A): classes 2/3/4 bob, 2/4 sway.
                mob.RenderClass = renderClass;
                if (mob.RenderClass >= 2)
                {
                    var rng = TryResolve<IRandom>();
                    int Roll(int n) => rng?.Generate(n) ?? 0;
                    mob.BobPeriod = Roll(40) + 60;             // 60..99 logic ticks (20 Hz)
                    mob.BobPhase = Roll(mob.BobPeriod);
                    mob.BobAmplitude = (Roll(200) + 400) / 100f; // 4.00..5.99 world units
                    mob.SwayPeriod = Roll(40) + 60;
                    mob.SwayPhase = Roll(mob.SwayPeriod);
                    mob.SwayAmplitude = (Roll(200) + 400) / 100f;
                }
                _mobs[tile] = mob;
                Info($"[BattleView] tile {tile} ({tile % SavedGame.CombatColumns},{row}): {occupant.SheetId} gfx {occupant.Effective.CombatGfx} class {mob.RenderClass}");
            }

            if (stepAnims && mob.OneShot)
                mob.AnimationStep++;
            else if (mob.Walking)
            {
                // WalkPath steps the Move anim EVERY engine frame (RE 5A) and advances
                // the lerp; arrival drops back to the static idle frame.
                mob.AnimationStep++;
                if (++mob.WalkFrame >= mob.WalkFramesPerTile)
                {
                    mob.WalkFrame = 0;
                    mob.WalkSegment++;
                    if (mob.WalkSegment + 1 >= mob.WalkPath.Count)
                    {
                        mob.WalkPath = null;
                        mob.AnimationStep = 0;
                    }
                }
            }

            // Idle is the STATIC Move[0] frame (the original doesn't cycle idles);
            // one-shot animations (Melee/Hit) play through then revert to idle.
            if (mob.OneShot && mob.AnimationStep >= GetSequenceLength(monster, mob.Animation))
            {
                mob.Animation = CombatAnimationId.Move;
                mob.AnimationStep = 0;
                mob.OneShot = false;
            }

            LayoutMob(mob, GetSequenceFrame(monster, mob.Animation, mob.AnimationStep));
        }

        UpdateCorpses(stepAnims);
        UpdateSoulRisers();
        UpdateWisps();
        UpdateEffects(stepAnims);
        UpdateWaiters();
    }

    /// <summary>
    /// Banished demons (RE 6 worker 0xa1b20 phase C): the body rises in world-Y at
    /// 250 units/frame toward 26000, shrinking 3%/frame (floor 10%) and drawn translucent,
    /// then is removed. The grid tile is already cleared, so these are detached sprites.
    /// </summary>
    void UpdateSoulRisers()
    {
        for (int i = _soulRisers.Count - 1; i >= 0; i--)
        {
            var m = _soulRisers[i];
            m.SoulRiseWorldY = Math.Min(SoulRiseTargetY, m.SoulRiseWorldY + SoulRiseSpeed);
            m.SoulRiseScale = Math.Max(SoulRiseMinScale, m.SoulRiseScale - SoulRiseShrinkPerFrame);

            LayoutMob(m, 0); // idle frame; the rise offset + shrink come from the soul-rise state

            if (m.SoulRiseWorldY >= SoulRiseTargetY)
            {
                m.Sprite.Remove();
                _soulRisers.RemoveAt(i);
            }
        }
    }

    void UpdateWisps()
    {
        for (int i = _wisps.Count - 1; i >= 0; i--)
        {
            var w = _wisps[i];
            w.UiY -= w.VelUiY;
            w.Frames++;
            if (w.UiY < -12 || w.Frames > 120)
            {
                w.Sprite.Remove();
                _wisps.RemoveAt(i);
                continue;
            }

            var tex = Assets.LoadTexture(w.Sprite.Id);
            float ww = tex?.Regions is { Count: > 0 } ? tex.Regions[0].Width : 8;
            float wh = tex?.Regions is { Count: > 0 } ? tex.Regions[0].Height : 8;
            w.Sprite.Position = new Vector3(-1 + 2 * (w.UiX - ww / 2) / UiW, 1 - 2 * (w.UiY - wh) / UiH, 0);
            w.Sprite.Size = new Vector2(2 * ww / UiW, -2 * wh / UiH);
        }
    }

    static bool HasFrames(Mob mob, CombatAnimationId animation)
    {
        var anims = mob.Participant?.Effective?.Monster?.Animations;
        return anims != null && anims.TryGetValue(animation, out var f) && f is { Length: > 0 };
    }

    /// <summary>
    /// Corpses play their Die animation through once and freeze on the LAST frame
    /// (vtable_2 sub 9 for non-demonic ground monsters), staying for the rest of the
    /// battle like the original's corpse sprites.
    /// </summary>
    void UpdateCorpses(bool stepAnims)
    {
        foreach (var corpse in _corpses)
        {
            if (!HasFrames(corpse, CombatAnimationId.Die))
                continue;

            if (stepAnims && !IsLying(corpse))
                corpse.AnimationStep++;

            var monster = corpse.Participant.Effective.Monster;
            LayoutMob(corpse, IsLying(corpse)
                ? monster.Animations[CombatAnimationId.Die][^1]
                : GetSequenceFrame(monster, CombatAnimationId.Die, corpse.AnimationStep));
        }
    }

    void UpdateEffects(bool stepAnims)
    {
        for (int i = _effects.Count - 1; i >= 0; i--)
        {
            var effect = _effects[i];

            if (effect.InWorld)
            {
                if (++effect.FlightElapsed >= effect.FlightFrames)
                {
                    effect.Sprite.Remove();
                    _effects.RemoveAt(i);
                    continue;
                }

                if (stepAnims)
                    effect.Frame = (effect.Frame + 1) % effect.FrameCount;
                LayoutMissile(effect);
                continue;
            }

            // Projectile flight: glide from Centre toward Target; on arrival fire OnArrive
            // (spawns the impact) and remove the projectile.
            if (effect.FlightFrames > 0)
            {
                effect.FlightElapsed++;
                float t = Math.Clamp(effect.FlightElapsed / (float)effect.FlightFrames, 0f, 1f);
                var start = effect.Centre;
                effect.CentreNow = Vector2.Lerp(start, effect.Target, t);
                if (effect.Counter++ % FramesPerEffectStep == 0)
                    effect.Frame = (effect.Frame + 1) % Math.Max(1, effect.FrameCount);
                LayoutEffectAt(effect, effect.CentreNow, null);
                if (t >= 1f)
                {
                    effect.Sprite.Remove();
                    _effects.RemoveAt(i);
                    effect.OnArrive?.Invoke();
                }
                continue;
            }

            if (++effect.Counter % effect.FramesPerStep != 0)
                continue;

            effect.Frame++;
            if (effect.Frame >= effect.FrameCount)
            {
                effect.Sprite.Remove();
                _effects.RemoveAt(i);
                continue;
            }

            LayoutEffect(effect, null);
        }
    }

    void LayoutEffect(Effect effect, ITexture tex) => LayoutEffectAt(effect, effect.Centre, tex);

    void LayoutEffectAt(Effect effect, Vector2 centre, ITexture tex)
    {
        tex ??= Assets.LoadTexture(effect.Sprite.Id);
        if (tex?.Regions is not { Count: > 0 })
            return;

        effect.Sprite.Frame = effect.Frame;
        var region = tex.Regions[effect.Frame % tex.Regions.Count];
        float w = region.Width * effect.Scale;
        float h = region.Height * effect.Scale;

        // Centred on the aim point (anchor 50,50 in the original).
        effect.Sprite.Position = new Vector3(
            -1 + 2 * (centre.X - w / 2) / UiW,
            1 - 2 * (centre.Y - h / 2) / UiH,
            0);
        effect.Sprite.Size = new Vector2(2 * w / UiW, -2 * h / UiH);
    }

    /// <summary>
    /// Project the mob's tile and update its body sprite (bottom-centre anchored on the
    /// tile point) and ground shadow (odd physical frame, centred on the feet).
    /// Physical gfx frame = animation-list frame ×2 (odd frames are shadow masks).
    /// </summary>
    void LayoutMob(Mob mob, int listFrame)
    {
        var monster = mob.Participant?.Effective?.Monster;
        if (monster == null)
            return;

        int physicalFrame = listFrame * 2;
        var animTex = Assets.LoadTexture(mob.Participant.Effective.CombatGfx);
        if (animTex?.Regions is { Count: > 0 } && physicalFrame >= animTex.Regions.Count)
            physicalFrame = 0;
        mob.Sprite.Frame = physicalFrame;

        // Position: UI pixels → NDC, bottom-centre anchored (the original's anchor).
        // Walking mobs lerp along their waypoint path (RE 5A WalkPath).
        float fcol, frow;
        if (mob.Walking)
            (fcol, frow) = mob.WalkPosition(SavedGame.CombatColumns);
        else
            (fcol, frow) = (mob.Tile % SavedGame.CombatColumns, mob.Tile / SavedGame.CombatColumns);
        var (x, y, scale) = TileToScreen(fcol, frow, mob.PushZ);
        float wPct = monster.WidthPercentage <= 0 ? 100 : monster.WidthPercentage;
        float hPct = monster.HeightPercentage <= 0 ? 100 : monster.HeightPercentage;

        float frameW = animTex?.Regions is { Count: > 0 } ? animTex.Regions[physicalFrame].Width : 32;
        float frameH = animTex?.Regions is { Count: > 0 } ? animTex.Regions[physicalFrame].Height : 32;

        float w = frameW * wPct / 100f * scale * mob.SoulRiseScale;
        float h = frameH * hPct / 100f * scale * mob.SoulRiseScale;

        // Vertical offset: the original sets slot.y = -Unk152 world units (ShowCombatant,
        // sheet+0x4B8) — flying monsters have NEGATIVE values, lifting the body above the
        // ground; the shadow slot stays at y = 0. Classes 2/3/4 add the sine bob (and
        // 2/4 the X sway) — world units project through the same scale factor. A banished
        // demon additionally lifts by its accumulated soul-rise world-Y (RE 6).
        float bodyY = y + (monster.Unk152 - mob.BobOffset - mob.SoulRiseWorldY) * scale;
        float bodyX = x + mob.SwayOffset * scale;

        // Bottom-centre at (bodyX, bodyY): top-left = (bodyX - w/2, bodyY - h).
        mob.Sprite.Position = new Vector3(-1 + 2 * (bodyX - w / 2) / UiW, 1 - 2 * (bodyY - h) / UiH, 0);
        mob.Sprite.Size = new Vector2(2 * w / UiW, -2 * h / UiH);

        if (mob.Shadow != null)
        {
            // The odd physical frame is a small pre-squashed ground-shadow blob (e.g.
            // Skrinn frame 1 is 39x23 vs the 57x97 body) — drawn at its OWN frame size
            // scaled like the body, centred on the feet point (anchor 50,50).
            int shadowFrame = physicalFrame + 1;
            if (animTex?.Regions is { Count: > 0 } && shadowFrame < animTex.Regions.Count)
            {
                float sw = animTex.Regions[shadowFrame].Width * wPct / 100f * scale;
                float sh = animTex.Regions[shadowFrame].Height * hPct / 100f * scale;
                mob.Shadow.Frame = shadowFrame;
                mob.Shadow.Position = new Vector3(-1 + 2 * (x - sw / 2) / UiW, 1 - 2 * (y - sh / 2) / UiH, 0);
                mob.Shadow.Size = new Vector2(2 * sw / UiW, -2 * sh / UiH);
            }
        }
    }

    protected override void Unsubscribed()
    {
        foreach (var mob in _mobs.Values)
        {
            mob.Sprite.Remove();
            mob.Shadow?.Remove();
        }

        foreach (var corpse in _corpses)
        {
            corpse.Sprite.Remove();
            corpse.Shadow?.Remove();
        }

        foreach (var riser in _soulRisers)
            riser.Sprite.Remove();

        foreach (var wisp in _wisps)
            wisp.Sprite.Remove();

        foreach (var effect in _effects)
            effect.Sprite.Remove();

        _mobs.Clear();
        _corpses.Clear();
        _soulRisers.Clear();
        _wisps.Clear();
        _effects.Clear();
        _impacts.Clear();
        _waiters.Clear();
    }
}
