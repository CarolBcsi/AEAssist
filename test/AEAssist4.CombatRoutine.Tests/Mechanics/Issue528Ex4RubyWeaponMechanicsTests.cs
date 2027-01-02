using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Mechanics;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests.Mechanics;

/// <summary>
/// Regression tests for Issue #528 (Cinder Drift Extreme, ex4rubyweapon, Territory 912).
/// Covers Helicoclaw 9-step spiral arms (19155/19247 and 19716/19717) combined with Magitek Ray (19154),
/// Liquefaction (19151) curved ridge navigation from n4fe pcb geometry, exact 6y Ruby Orb (19146/19147/11599)
/// avoidance and instant cleanup, and Undermine (19152) ridge hazard avoidance.
/// </summary>
public sealed class Issue528Ex4RubyWeaponMechanicsTests
{
    private const uint TerritoryEx4 = 912u;
    private const uint OidBoss = 0x2CE2u;
    private const uint OidHelper = 9020u;
    private const uint OidRubyOrb = 11599u;

    private const uint AidCutAndRun = 19096u;
    private const uint AidOrbDrop = 19146u;
    private const uint AidOrbExplode = 19147u;
    private const uint AidBurstLarge = 19149u;
    private const uint AidLiquefaction = 19151u;
    private const uint AidUndermine = 19152u;
    private const uint AidMagitekRay = 19154u;
    private const uint AidSpiralW1First = 19155u;
    private const uint AidSpiralW1Follow = 19247u;
    private const uint AidSpiralW2First = 19716u;
    private const uint AidSpiralW2Follow = 19717u;

    private const ulong LocalPlayerId = 0x10000001UL;
    private const ulong BossEntityId = 0x40000100UL;
    private const ulong OrbEntityId = 0x40000900UL;

    private static readonly float[] StepRadius = [2.28f, 7.42f, 11.45f, 15.87f, 18.11f, 18.87f, 19.45f, 19.88f, 20.00f];
    private static readonly float[] StepAngleDeg = [0.0f, -15.6f, -36.9f, -68.4f, -96.3f, -118.1f, -139.2f, -159.7f, -180.0f];
    private static readonly float[] ArmOffsetsDeg = [0.0f, 120.0f, -120.0f];

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "AEAssist4.sln")))
                return dir.FullName;
            dir = dir.Parent;
        }
        throw new DirectoryNotFoundException("Unable to locate repository root (AEAssist4.sln).");
    }

    private static EncounterScriptLoadResult LoadEx4Script(out string tempCacheDir)
    {
        tempCacheDir = Path.Combine(Path.GetTempPath(), $"ae4_ex4r_test_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempCacheDir);
        var scriptPath = Path.Combine(
            FindRepoRoot(), "data", "packs", "_official", "duties", "ex4rubyweapon", "scripts", "Ex4rubyweaponEncounterScript.cs");
        var loaded = new EncounterScriptCompiler().CompileFromFiles([scriptPath], tempCacheDir);
        Assert.True(loaded.Succeeded, $"ex4rubyweapon script compile failed: {loaded.ErrorSummary}");
        Assert.NotNull(loaded.Script);
        return loaded;
    }

    private static void TryDeleteTempDir(string path)
    {
        try
        {
            if (Directory.Exists(path))
                Directory.Delete(path, recursive: true);
        }
        catch
        {
            // Ignore transient cleanup failures.
        }
    }

    private static PlayerSnapshot MakePlayer(Vector2 posXZ) => new(
        ObjectId: LocalPlayerId,
        JobId: JobId.Paladin,
        Level: 80,
        PositionYalms: new Vector3(posXZ.X, 0f, posXZ.Y),
        FacingRadians: 0f,
        CurrentHp: 130_000u,
        MaxHp: 130_000u,
        CurrentMp: 10_000u,
        MaxMp: 10_000u,
        IsMoving: false,
        IsCasting: false,
        CastActionId: null,
        CastRemainingMs: null,
        IsDead: false,
        InCombat: true,
        CurrentTargetObjectId: BossEntityId)
    {
        Role = JobRole.Tank
    };

    private static EntitySnapshot MakeNpc(
        ulong objectId,
        uint dataId,
        Vector2 pos,
        float facing = 0f,
        bool isHostile = false,
        bool isTargetable = false,
        bool isCasting = false,
        uint castId = 0u,
        long castRemMs = 0L,
        long castTotalMs = 0L,
        Vector2? castLoc = null) => new(
        ObjectId: objectId,
        DataId: dataId,
        Category: isHostile ? CombatEntityCategory.Hostile : CombatEntityCategory.Friendly,
        PositionYalms: new Vector3(pos.X, 0f, pos.Y),
        HitboxRadiusYalms: isHostile ? 8f : 0.5f,
        FacingRadians: facing,
        IsMoving: false,
        IsCasting: isCasting,
        CastActionId: isCasting ? castId : null,
        CastRemainingMs: isCasting ? castRemMs : null,
        IsTargetable: isTargetable,
        IsHostile: isHostile,
        IsDead: false,
        InCombat: isHostile,
        CurrentHp: 1_000_000u,
        MaxHp: 1_000_000u,
        CurrentMp: 0u,
        MaxMp: 0u,
        CurrentTargetObjectId: null)
    {
        ObjectKind = EntityObjectKind.BattleNpc,
        CastLocation = castLoc is { } cl ? new Vector3(cl.X, 0f, cl.Y) : null,
        CastTotalMs = isCasting ? castTotalMs : null
    };

    private static float Step(
        EncounterModule module,
        EncounterWorldTracker tracker,
        EncounterMechanicSink sink,
        long nowMs,
        ref ulong frameIdx,
        Vector2 playerPos,
        EntitySnapshot[] entities,
        CombatEvent[] events)
    {
        var frame = new CombatFrame
        {
            Header = new CombatFrameHeader(nowMs, TerritoryEx4, frameIdx++),
            Player = MakePlayer(playerPos),
            Entities = entities,
            Party = new PartyMemberSnapshot[]
            {
                new(0, LocalPlayerId, JobId.Paladin, 80, 130_000u, 130_000u, 10_000u, 10_000u, false)
                {
                    Role = JobRole.Tank,
                    PositionYalms = new Vector3(playerPos.X, 0f, playerPos.Y)
                }
            },
            Statuses = Array.Empty<StatusSnapshot>(),
            Events = new CombatEventBatch(Math.Max(0L, nowMs - 16L), nowMs, new EventLoss(EventLossKind.Complete, null), events)
        };

        var world = tracker.ProcessFrame(in frame, activeModule: module);
        sink.BeginFrame(world.NowSec);
        module.Update(in world);
        module.Emit(in world, sink);
        return world.NowSec;
    }

    private static void AssertOutsideAllSpiralCircles(Vector2 target, float baseRotRad)
    {
        const float degToRad = MathF.PI / 180f;
        var center = new Vector2(100f, 100f);
        for (var s = 0; s < StepRadius.Length; s++)
        {
            for (var a = 0; a < ArmOffsetsDeg.Length; a++)
            {
                var rad = ((StepAngleDeg[s] + ArmOffsetsDeg[a]) * degToRad) + baseRotRad;
                var c = new Vector2(center.X + (StepRadius[s] * MathF.Sin(rad)), center.Y + (StepRadius[s] * MathF.Cos(rad)));
                var dist = Vector2.Distance(target, c);
                Assert.True(dist >= 5.95f,
                    $"Target {target} is inside spiral circle step={s} arm={a} center={c} dist={dist:F2}.");
            }
        }
    }

    [Fact]
    public void HelicoclawWave1_WithMagitekBitBeams_FindsStaticSafePocket_ZeroHits()
    {
        using var loaded = LoadEx4Script(out var tempDir);
        try
        {
            var module = Assert.IsAssignableFrom<EncounterModule>(loaded.Script);
            var tracker = new EncounterWorldTracker();
            var sink = new EncounterMechanicSink();
            var frameIdx = 1UL;
            var selfPos = new Vector2(93.945f, 108.501f);
            var boss = MakeNpc(BossEntityId, OidBoss, new Vector2(100f, 100f), isHostile: true, isTargetable: true);

            // 3 helpers simultaneously start 19155 (rot=0, tot=6.4s).
            var h1 = MakeNpc(0x4001UL, OidHelper, new Vector2(99.99f, 102.25f), facing: 0f, isCasting: true, castId: AidSpiralW1First, castRemMs: 6400, castTotalMs: 6400, castLoc: new Vector2(99.99f, 102.25f));
            var h2 = MakeNpc(0x4002UL, OidHelper, new Vector2(101.98f, 98.89f), facing: 0f, isCasting: true, castId: AidSpiralW1First, castRemMs: 6400, castTotalMs: 6400, castLoc: new Vector2(101.98f, 98.89f));
            var h3 = MakeNpc(0x4003UL, OidHelper, new Vector2(97.98f, 98.86f), facing: 0f, isCasting: true, castId: AidSpiralW1First, castRemMs: 6400, castTotalMs: 6400, castLoc: new Vector2(97.98f, 98.86f));

            Step(module, tracker, sink, 38_095L, ref frameIdx, selfPos, [boss, h1, h2, h3],
            [
                new CombatEvent(CombatEventKind.CastStarted, 0x4001UL, AidSpiralW1First, 38_095L, 1, 1UL) { EffectPositionYalms = new Vector3(99.99f, 0f, 102.25f) },
                new CombatEvent(CombatEventKind.CastStarted, 0x4002UL, AidSpiralW1First, 38_095L, 1, 2UL) { EffectPositionYalms = new Vector3(101.98f, 0f, 98.89f) },
                new CombatEvent(CombatEventKind.CastStarted, 0x4003UL, AidSpiralW1First, 38_095L, 1, 3UL) { EffectPositionYalms = new Vector3(97.98f, 0f, 98.86f) }
            ]);
            Assert.Equal(27, sink.Hazards.Length);

            // Overlay the 4 actual Magitek Rays from fight 0004 @42.998s.
            var b1 = MakeNpc(0x5001UL, OidHelper, new Vector2(85.83f, 114.12f), facing: 2.180f, isCasting: true, castId: AidMagitekRay, castRemMs: 3000, castTotalMs: 3000, castLoc: new Vector2(85.83f, 114.12f));
            var b2 = MakeNpc(0x5002UL, OidHelper, new Vector2(114.12f, 114.12f), facing: -1.843f, isCasting: true, castId: AidMagitekRay, castRemMs: 3000, castTotalMs: 3000, castLoc: new Vector2(114.12f, 114.12f));
            var b3 = MakeNpc(0x5003UL, OidHelper, new Vector2(85.83f, 85.83f), facing: 0.343f, isCasting: true, castId: AidMagitekRay, castRemMs: 3000, castTotalMs: 3000, castLoc: new Vector2(85.83f, 85.83f));
            var b4 = MakeNpc(0x5004UL, OidHelper, new Vector2(114.12f, 85.83f), facing: -0.728f, isCasting: true, castId: AidMagitekRay, castRemMs: 3000, castTotalMs: 3000, castLoc: new Vector2(114.12f, 85.83f));

            var nowSec = Step(module, tracker, sink, 42_998L, ref frameIdx, selfPos, [boss, b1, b2, b3, b4],
            [
                new CombatEvent(CombatEventKind.CastStarted, 0x5001UL, AidMagitekRay, 42_998L, 2, 11UL) { EffectPositionYalms = new Vector3(85.83f, 0f, 114.12f) },
                new CombatEvent(CombatEventKind.CastStarted, 0x5002UL, AidMagitekRay, 42_998L, 2, 12UL) { EffectPositionYalms = new Vector3(114.12f, 0f, 114.12f) },
                new CombatEvent(CombatEventKind.CastStarted, 0x5003UL, AidMagitekRay, 42_998L, 2, 13UL) { EffectPositionYalms = new Vector3(85.83f, 0f, 85.83f) },
                new CombatEvent(CombatEventKind.CastStarted, 0x5004UL, AidMagitekRay, 42_998L, 2, 14UL) { EffectPositionYalms = new Vector3(114.12f, 0f, 85.83f) }
            ]);
            Assert.Equal(31, sink.Hazards.Length);

            var solver = new HybridAvoidanceSolver();
            var ws = new SolverWorkspace();
            var domain = WalkableDomain.FromArena(ArenaBounds.CreateCircle(new Vector2(100f, 100f), 20f));
            var playerState = new SolverPlayerState { Position = selfPos, MoveSpeedYalmsPerSec = 6.0f };
            var sol = solver.Solve(ws, in domain, sink.Hazards, GoalSpec.None(), in playerState, nowSec, SolverConfig.Default);

            Assert.NotEqual(SolveTier.Unavoidable, sol.Tier);
            AssertOutsideAllSpiralCircles(sol.TargetPoint, 0f);
            for (var i = 0; i < sink.Hazards.Length; i++)
            {
                if (sink.Hazards[i].ActionId == AidMagitekRay)
                    Assert.True(sink.Hazards[i].SignedDistance(sol.TargetPoint) >= 0f);
            }

            // Step through all 9 hits and verify hazard count decays cleanly to 0.
            Step(module, tracker, sink, 44_774L, ref frameIdx, sol.TargetPoint, [boss],
                [new CombatEvent(CombatEventKind.ActionEffect, 0x4001UL, AidSpiralW1First, 44_774L, 3, 20UL)]);
            Assert.Equal(24, sink.Hazards.Length);
            for (var s = 1; s < 9; s++)
            {
                var ts = 44_774L + (s * 370L);
                Step(module, tracker, sink, ts, ref frameIdx, sol.TargetPoint, [boss],
                    [new CombatEvent(CombatEventKind.ActionEffect, 0x4001UL, AidSpiralW1Follow, ts, (ushort)(3 + s), (ulong)(20 + s))]);
            }
            Assert.Equal(0, sink.Hazards.Length);
        }
        finally
        {
            TryDeleteTempDir(tempDir);
        }
    }

    [Fact]
    public void HelicoclawWave2_Rotated45Deg_WithBeams_FindsSafePocket_ZeroHits()
    {
        using var loaded = LoadEx4Script(out var tempDir);
        try
        {
            var module = Assert.IsAssignableFrom<EncounterModule>(loaded.Script);
            var tracker = new EncounterWorldTracker();
            var sink = new EncounterMechanicSink();
            var frameIdx = 1UL;
            var selfPos = new Vector2(104.948f, 107.579f);
            var boss = MakeNpc(BossEntityId, OidBoss, new Vector2(100f, 100f), isHostile: true, isTargetable: true);

            var h1 = MakeNpc(0x4101UL, OidHelper, new Vector2(101.58f, 101.58f), facing: 0.7854f, isCasting: true, castId: AidSpiralW2First, castRemMs: 6400, castTotalMs: 6400, castLoc: new Vector2(101.58f, 101.58f));
            var h2 = MakeNpc(0x4102UL, OidHelper, new Vector2(100.63f, 97.80f), facing: 0.7854f, isCasting: true, castId: AidSpiralW2First, castRemMs: 6400, castTotalMs: 6400, castLoc: new Vector2(100.63f, 97.80f));
            var h3 = MakeNpc(0x4103UL, OidHelper, new Vector2(97.77f, 100.60f), facing: 0.7854f, isCasting: true, castId: AidSpiralW2First, castRemMs: 6400, castTotalMs: 6400, castLoc: new Vector2(97.77f, 100.60f));

            Step(module, tracker, sink, 46_247L, ref frameIdx, selfPos, [boss, h1, h2, h3],
            [
                new CombatEvent(CombatEventKind.CastStarted, 0x4101UL, AidSpiralW2First, 46_247L, 1, 1UL) { EffectPositionYalms = new Vector3(101.58f, 0f, 101.58f) },
                new CombatEvent(CombatEventKind.CastStarted, 0x4102UL, AidSpiralW2First, 46_247L, 1, 2UL) { EffectPositionYalms = new Vector3(100.63f, 0f, 97.80f) },
                new CombatEvent(CombatEventKind.CastStarted, 0x4103UL, AidSpiralW2First, 46_247L, 1, 3UL) { EffectPositionYalms = new Vector3(97.77f, 0f, 100.60f) }
            ]);
            Assert.Equal(27, sink.Hazards.Length);

            var b1 = MakeNpc(0x5101UL, OidHelper, new Vector2(85.83f, 114.12f), facing: 1.902f, isCasting: true, castId: AidMagitekRay, castRemMs: 3000, castTotalMs: 3000, castLoc: new Vector2(85.83f, 114.12f));
            var b2 = MakeNpc(0x5102UL, OidHelper, new Vector2(114.12f, 114.12f), facing: -2.191f, isCasting: true, castId: AidMagitekRay, castRemMs: 3000, castTotalMs: 3000, castLoc: new Vector2(114.12f, 114.12f));
            var b3 = MakeNpc(0x5103UL, OidHelper, new Vector2(85.83f, 85.83f), facing: -0.400f, isCasting: true, castId: AidMagitekRay, castRemMs: 3000, castTotalMs: 3000, castLoc: new Vector2(85.83f, 85.83f));
            var b4 = MakeNpc(0x5104UL, OidHelper, new Vector2(114.12f, 85.83f), facing: 0.721f, isCasting: true, castId: AidMagitekRay, castRemMs: 3000, castTotalMs: 3000, castLoc: new Vector2(114.12f, 85.83f));

            var nowSec = Step(module, tracker, sink, 50_834L, ref frameIdx, selfPos, [boss, b1, b2, b3, b4],
            [
                new CombatEvent(CombatEventKind.CastStarted, 0x5101UL, AidMagitekRay, 50_834L, 2, 11UL) { EffectPositionYalms = new Vector3(85.83f, 0f, 114.12f) },
                new CombatEvent(CombatEventKind.CastStarted, 0x5102UL, AidMagitekRay, 50_834L, 2, 12UL) { EffectPositionYalms = new Vector3(114.12f, 0f, 114.12f) },
                new CombatEvent(CombatEventKind.CastStarted, 0x5103UL, AidMagitekRay, 50_834L, 2, 13UL) { EffectPositionYalms = new Vector3(85.83f, 0f, 85.83f) },
                new CombatEvent(CombatEventKind.CastStarted, 0x5104UL, AidMagitekRay, 50_834L, 2, 14UL) { EffectPositionYalms = new Vector3(114.12f, 0f, 85.83f) }
            ]);

            var solver = new HybridAvoidanceSolver();
            var ws = new SolverWorkspace();
            var domain = WalkableDomain.FromArena(ArenaBounds.CreateCircle(new Vector2(100f, 100f), 20f));
            var playerState = new SolverPlayerState { Position = selfPos, MoveSpeedYalmsPerSec = 6.0f };
            var sol = solver.Solve(ws, in domain, sink.Hazards, GoalSpec.None(), in playerState, nowSec, SolverConfig.Default);

            Assert.NotEqual(SolveTier.Unavoidable, sol.Tier);
            AssertOutsideAllSpiralCircles(sol.TargetPoint, MathF.PI * 0.25f);
            Assert.True(Vector2.Distance(sol.TargetPoint, new Vector2(103.64f, 106.47f)) >= 5.95f);
            Assert.True(Vector2.Distance(sol.TargetPoint, new Vector2(101.61f, 111.33f)) >= 5.95f);
        }
        finally
        {
            TryDeleteTempDir(tempDir);
        }
    }

    [Fact]
    public void Liquefaction_CardinalLongLines_GuidesPlayerOntoCurvedRidge_AndEscapes6yOrbs()
    {
        using var loaded = LoadEx4Script(out var tempDir);
        try
        {
            var module = Assert.IsAssignableFrom<EncounterModule>(loaded.Script);
            var tracker = new EncounterWorldTracker();
            var sink = new EncounterMechanicSink();
            var frameIdx = 1UL;
            var selfPos = new Vector2(98.694f, 108.898f);
            var boss = MakeNpc(BossEntityId, OidBoss, new Vector2(100f, 100f), isHostile: true, isTargetable: true);

            // Cardinal 19149 large burst locks ridge orientation to 0 deg.
            Step(module, tracker, sink, 95_391L, ref frameIdx, selfPos, [boss],
                [new CombatEvent(CombatEventKind.CastStarted, BossEntityId, AidBurstLarge, 95_391L, 1, 1UL) { EffectPositionYalms = new Vector3(100f, 0f, 119f) }]);

            var nowSec = Step(module, tracker, sink, 97_445L, ref frameIdx, selfPos, [boss],
                [new CombatEvent(CombatEventKind.CastStarted, BossEntityId, AidLiquefaction, 97_445L, 2, 2UL)]);

            Assert.Contains(sink.Hazards.ToArray(), h => h.ActionId == AidLiquefaction && h.IsInvertedSafeZone);

            var solver = new HybridAvoidanceSolver();
            var ws = new SolverWorkspace();
            var domain = WalkableDomain.FromArena(ArenaBounds.CreateCircle(new Vector2(100f, 100f), 20f));
            var playerState = new SolverPlayerState { Position = selfPos, MoveSpeedYalmsPerSec = 6.0f };
            var sol1 = solver.Solve(ws, in domain, sink.Hazards, GoalSpec.None(), in playerState, nowSec, SolverConfig.Default);

            Assert.NotEqual(SolveTier.Unavoidable, sol1.Tier);
            Assert.True(sol1.NeedsMove);
            var p1 = sol1.TargetPoint;
            // Nearest curved spine point from (98.69, 108.90) is ck272 (99.19, 109.96) or adjacent ck271/ck281.
            Assert.True(Vector2.Distance(p1, new Vector2(99.19f, 109.96f)) < 1.5f,
                $"Expected target near curved south ridge ck272 (99.19, 109.96), got {p1}.");

            // Ruby Orb drops at p1 with real 6.0y blast radius.
            var orbActor = MakeNpc(OrbEntityId, OidRubyOrb, p1);
            var orbNow = Step(module, tracker, sink, 104_682L, ref frameIdx, p1, [boss, orbActor],
                [new CombatEvent(CombatEventKind.ActionEffect, BossEntityId, AidOrbDrop, 104_682L, 3, 3UL) { EffectPositionYalms = new Vector3(p1.X, 0f, p1.Y) }]);

            var orbHazard = Assert.Single(sink.Hazards.ToArray(), h => h.ActionId == AidOrbExplode);
            Assert.Equal(6.0f, orbHazard.Param1);

            var orbPlayer = playerState with { Position = p1 };
            var sol2 = solver.Solve(ws, in domain, sink.Hazards, GoalSpec.None(), in orbPlayer, orbNow, SolverConfig.Default);
            Assert.NotEqual(SolveTier.Unavoidable, sol2.Tier);
            Assert.True(Vector2.Distance(sol2.TargetPoint, p1) >= 6.25f,
                $"Expected player to escape 6.0y orb at {p1}, got {sol2.TargetPoint}.");

            // Orb explosion immediately removes the orb hazard.
            Step(module, tracker, sink, 107_876L, ref frameIdx, sol2.TargetPoint, [boss],
                [new CombatEvent(CombatEventKind.ActionEffect, OrbEntityId, AidOrbExplode, 107_876L, 4, 4UL) { EffectPositionYalms = new Vector3(p1.X, 0f, p1.Y) }]);
            Assert.DoesNotContain(sink.Hazards.ToArray(), h => h.ActionId == AidOrbExplode);

            // Cut and Run (19096) clears Liquefaction safe zone.
            Step(module, tracker, sink, 112_000L, ref frameIdx, sol2.TargetPoint, [boss],
                [new CombatEvent(CombatEventKind.CastStarted, BossEntityId, AidCutAndRun, 112_000L, 5, 5UL)]);
            Assert.DoesNotContain(sink.Hazards.ToArray(), h => h.ActionId == AidLiquefaction);
        }
        finally
        {
            TryDeleteTempDir(tempDir);
        }
    }

    [Fact]
    public void Liquefaction_IntercardinalLongLines_Rotates45DegCorrectly()
    {
        using var loaded = LoadEx4Script(out var tempDir);
        try
        {
            var module = Assert.IsAssignableFrom<EncounterModule>(loaded.Script);
            var tracker = new EncounterWorldTracker();
            var sink = new EncounterMechanicSink();
            var frameIdx = 1UL;
            var selfPos = new Vector2(102.93f, 105.72f);
            var boss = MakeNpc(BossEntityId, OidBoss, new Vector2(100f, 100f), isHostile: true, isTargetable: true);

            // Intercardinal 19149 locks ridge orientation to +45 deg.
            Step(module, tracker, sink, 95_391L, ref frameIdx, selfPos, [boss],
                [new CombatEvent(CombatEventKind.CastStarted, BossEntityId, AidBurstLarge, 95_391L, 1, 1UL) { EffectPositionYalms = new Vector3(113.43f, 0f, 113.43f) }]);
            Step(module, tracker, sink, 97_445L, ref frameIdx, selfPos, [boss],
                [new CombatEvent(CombatEventKind.CastStarted, BossEntityId, AidLiquefaction, 97_445L, 2, 2UL)]);

            var safe = Assert.Single(sink.Hazards.ToArray(), h => h.ActionId == AidLiquefaction && h.IsInvertedSafeZone);
            // Should lie near the SE diagonal (dx > 0, dz > 0).
            Assert.True(safe.Origin.X > 100f && safe.Origin.Y > 100f,
                $"Expected rotated +45 deg SE ridge point, got {safe.Origin}.");
        }
        finally
        {
            TryDeleteTempDir(tempDir);
        }
    }

    [Fact]
    public void Undermine_19152_PushesPlayerOffRidges()
    {
        using var loaded = LoadEx4Script(out var tempDir);
        try
        {
            var module = Assert.IsAssignableFrom<EncounterModule>(loaded.Script);
            var tracker = new EncounterWorldTracker();
            var sink = new EncounterMechanicSink();
            var frameIdx = 1UL;
            var onRidge = new Vector2(99.19f, 109.96f);
            var boss = MakeNpc(BossEntityId, OidBoss, new Vector2(100f, 100f), isHostile: true, isTargetable: true);

            Step(module, tracker, sink, 95_391L, ref frameIdx, onRidge, [boss],
                [new CombatEvent(CombatEventKind.CastStarted, BossEntityId, AidBurstLarge, 95_391L, 1, 1UL) { EffectPositionYalms = new Vector3(100f, 0f, 119f) }]);
            var nowSec = Step(module, tracker, sink, 97_445L, ref frameIdx, onRidge, [boss],
                [new CombatEvent(CombatEventKind.CastStarted, BossEntityId, AidUndermine, 97_445L, 2, 2UL)]);

            Assert.Equal(3, sink.Hazards.Length);
            var solver = new HybridAvoidanceSolver();
            var ws = new SolverWorkspace();
            var domain = WalkableDomain.FromArena(ArenaBounds.CreateCircle(new Vector2(100f, 100f), 20f));
            var playerState = new SolverPlayerState { Position = onRidge, MoveSpeedYalmsPerSec = 6.0f };
            var sol = solver.Solve(ws, in domain, sink.Hazards, GoalSpec.None(), in playerState, nowSec, SolverConfig.Default);

            Assert.NotEqual(SolveTier.Unavoidable, sol.Tier);
            Assert.True(sol.NeedsMove);
            for (var i = 0; i < sink.Hazards.Length; i++)
                Assert.True(sink.Hazards[i].SignedDistance(sol.TargetPoint) >= 0f);
        }
        finally
        {
            TryDeleteTempDir(tempDir);
        }
    }
}
