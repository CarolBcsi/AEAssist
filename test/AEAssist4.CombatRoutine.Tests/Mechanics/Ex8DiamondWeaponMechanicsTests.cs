using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Mechanics;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests.Mechanics;

/// <summary>
/// Regression tests for Issue #527 (The Cloud Deck Extreme, ex8diamondweapon, Territory 951).
/// </summary>
public sealed class Ex8DiamondWeaponMechanicsTests
{
    private const uint TerritoryEx8 = 951u;
    private const uint OidBoss = 0x32DFu;
    private const uint AidAirshipsBane = 24531u;
    private const uint AidRestoringArmor = 24494u;
    private const uint AidVerticalCleaveKb = 24528u;
    private const uint AidAuriCycloneA = 24529u;
    private const uint AidAuriCycloneB = 24530u;
    private const uint AidAuriArtsZigZag = 24495u;
    private const uint AidAuriArtsHang = 24498u;
    private const uint AidAuriArtsSlam = 24501u;
    private const uint AidDashFirst = 24921u;
    private const uint AidDashRest = 24525u;
    private const uint AidHangLaser = 24526u;
    private const uint AidSlamCircle = 24527u;
    private const uint SidSystemLock = 2578u;

    private const ulong LocalPlayerId = 0x10000001UL;
    private const ulong BossEntityId = 0x40000100UL;
    private const ulong SecondBossEntityId = 0x40000101UL;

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

    private static EncounterScriptLoadResult LoadEx8Script(out string tempCacheDir)
    {
        tempCacheDir = Path.Combine(Path.GetTempPath(), $"ae4_ex8d_test_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempCacheDir);
        var scriptPath = Path.Combine(
            FindRepoRoot(), "data", "packs", "_official", "duties", "ex8diamondweapon", "scripts", "Ex8diamondweaponEncounterScript.cs");
        var loaded = new EncounterScriptCompiler().CompileFromFiles([scriptPath], tempCacheDir);
        Assert.True(loaded.Succeeded, $"ex8diamondweapon script compile failed: {loaded.ErrorSummary}");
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

    private static EntitySnapshot MakeBoss(ulong id, Vector2 pos, float facing = 0f, bool isCasting = false, uint castId = 0u, int? castRemMs = null) => new(
        ObjectId: id,
        DataId: OidBoss,
        Category: CombatEntityCategory.Hostile,
        PositionYalms: new Vector3(pos.X, 0f, pos.Y),
        HitboxRadiusYalms: 8f,
        FacingRadians: facing,
        IsMoving: false,
        IsCasting: isCasting,
        CastActionId: castId == 0u ? null : castId,
        CastRemainingMs: castRemMs,
        IsTargetable: true,
        IsHostile: true,
        IsDead: false,
        InCombat: true,
        CurrentHp: 100_000_000u,
        MaxHp: 100_000_000u,
        CurrentMp: 0u,
        MaxMp: 0u,
        CurrentTargetObjectId: null)
    {
        ObjectKind = EntityObjectKind.BattleNpc
    };

    private static PartyMemberSnapshot[] MakeParty(Vector2 selfPos) =>
    [
        new(0, LocalPlayerId, JobId.Paladin, 80, 130_000u, 130_000u, 10_000u, 10_000u, false)
        {
            Role = JobRole.Tank,
            PositionYalms = new Vector3(selfPos.X, 0f, selfPos.Y)
        }
    ];

    private static float Step(
        EncounterModule module,
        EncounterWorldTracker tracker,
        EncounterMechanicSink sink,
        long nowMs,
        ref ulong frameIdx,
        Vector2 playerPos,
        EntitySnapshot[] entities,
        PartyMemberSnapshot[] party,
        CombatEvent[] events,
        StatusSnapshot[]? statuses = null,
        (byte Index, uint State)[]? mapEffects = null)
    {
        var frame = new CombatFrame
        {
            Header = new CombatFrameHeader(nowMs, TerritoryEx8, frameIdx++),
            Player = MakePlayer(playerPos),
            Entities = entities,
            Party = party,
            Statuses = statuses ?? [],
            Events = new CombatEventBatch(Math.Max(0L, nowMs - 16L), nowMs, new EventLoss(EventLossKind.Complete, null), events)
        };

        var world = tracker.ProcessFrame(in frame, activeModule: module);
        if (mapEffects is not null)
        {
            for (var i = 0; i < mapEffects.Length; i++)
                module.DispatchMapEffect(new MapEffectEvent { Index = mapEffects[i].Index, State = mapEffects[i].State, ObservedAtSec = world.NowSec });
        }
        sink.BeginFrame(world.NowSec);
        module.Update(in world);
        module.Emit(in world, sink);
        return world.NowSec;
    }

    [Fact]
    public void Teleporters_RespectPlanmapCoordinates_AndSystemLock2578ValidFrom()
    {
        using var loaded = LoadEx8Script(out var tempDir);
        try
        {
            var module = Assert.IsAssignableFrom<EncounterModule>(loaded.Script);
            var tracker = new EncounterWorldTracker();
            var sink = new EncounterMechanicSink();
            var frameIdx = 1UL;
            var selfPos = new Vector2(111.99f, 109.97f);
            var entities = new[] { MakeBoss(BossEntityId, new Vector2(100f, 100f)) };
            var party = MakeParty(selfPos);
            (byte Index, uint State)[] mapEffects =
            [
                (3, 0x00020001u),
                (4, 0x00020001u),
                (5, 0x00020001u),
                (6, 0x00020001u)
            ];
            StatusSnapshot[] statuses =
            [
                new(LocalPlayerId, SidSystemLock, 0UL, RemainingMs: 19_000L, Stacks: null)
            ];

            var nowSec = Step(module, tracker, sink, 125_000L, ref frameIdx, selfPos, entities, party, [], statuses, mapEffects);

            Assert.Equal(4, sink.Affordances.Length);
            Assert.Contains(sink.Affordances.ToArray(), a => a.TriggerXZ == new Vector2(112f, 110f) && MathF.Abs(a.TriggerRadiusYalms - 1.2f) < 0.01f);
            Assert.Contains(sink.Affordances.ToArray(), a => a.TriggerXZ == new Vector2(112f, 90f));
            Assert.Contains(sink.Affordances.ToArray(), a => a.TriggerXZ == new Vector2(88f, 110f));
            Assert.Contains(sink.Affordances.ToArray(), a => a.TriggerXZ == new Vector2(88f, 90f));
            for (var i = 0; i < sink.Affordances.Length; i++)
                Assert.True(MathF.Abs(sink.Affordances[i].ValidFromSec - (nowSec + 19.0f)) < 0.25f);
        }
        finally
        {
            TryDeleteTempDir(tempDir);
        }
    }

    [Fact]
    public void AirshipsBane24531_CollapsesRightDeck_AndRestrictsVerticalCleaveKnockbackToSingleDeck()
    {
        using var loaded = LoadEx8Script(out var tempDir);
        try
        {
            var module = Assert.IsAssignableFrom<EncounterModule>(loaded.Script);
            var tracker = new EncounterWorldTracker();
            var sink = new EncounterMechanicSink();
            var frameIdx = 1UL;
            var selfPos = new Vector2(80f, 100f);
            var entities = new[] { MakeBoss(BossEntityId, new Vector2(80f, 100f)) };
            var party = MakeParty(selfPos);
            (byte Index, uint State)[] mapEffects =
            [
                (3, 0x00020001u),
                (5, 0x00020001u)
            ];

            Step(module, tracker, sink, 180_000L, ref frameIdx, selfPos, entities, party,
                [new CombatEvent(CombatEventKind.CastStarted, BossEntityId, AidAirshipsBane, 180_000L, 1, 1UL) { EffectPositionYalms = new Vector3(120f, 0f, 80f) }],
                mapEffects: mapEffects);
            Step(module, tracker, sink, 192_697L, ref frameIdx, selfPos, entities, party,
                [new CombatEvent(CombatEventKind.ActionEffect, BossEntityId, AidAirshipsBane, 192_697L, 2, 2UL)]);

            Assert.Equal(ArenaBoundsKind.Rect, sink.ArenaBounds.Kind);
            Assert.Equal(new Vector2(80f, 100f), sink.ArenaBounds.Center);
            Assert.Equal(0, sink.Affordances.Length);
            Assert.Equal(2, sink.PlatformIslands.Length);
            Assert.True(sink.PlatformIslands[0].IsWalkableNow);
            Assert.False(sink.PlatformIslands[1].IsWalkableNow);

            Step(module, tracker, sink, 200_000L, ref frameIdx, selfPos, entities, party,
                [new CombatEvent(CombatEventKind.CastStarted, BossEntityId, AidVerticalCleaveKb, 200_000L, 3, 3UL) { EffectPositionYalms = new Vector3(80f, 0f, 100f) }]);
            Assert.Equal(1, sink.Knockbacks.Length);

            var singleDeck = ArenaBounds.CreateRect(new Vector2(80f, 100f), 10f, 20f);
            var kb = sink.Knockbacks[0];
            var preImage = KnockbackPreImage.CreateRadial(kb.OriginXZ, kb.DistanceYalms, kb.EndSec);
            var landing = preImage.ComputeLandingPoint(new Vector2(86f, 100f));
            Assert.False(singleDeck.ContainsRawPoint(landing));

            Step(module, tracker, sink, 210_000L, ref frameIdx, selfPos, entities, party,
                [new CombatEvent(CombatEventKind.ActionEffect, BossEntityId, AidRestoringArmor, 210_000L, 4, 4UL)]);
            Assert.Equal(ArenaBoundsKind.ComplexPolygon, sink.ArenaBounds.Kind);
            Assert.Equal(2, sink.Affordances.Length);
        }
        finally
        {
            TryDeleteTempDir(tempDir);
        }
    }

    [Fact]
    public void AuriArtsZigZag24495_AndHang24498_PreEmitSafeZones()
    {
        using var loaded = LoadEx8Script(out var tempDir);
        try
        {
            var module = Assert.IsAssignableFrom<EncounterModule>(loaded.Script);
            var tracker = new EncounterWorldTracker();
            var sink = new EncounterMechanicSink();
            var frameIdx = 1UL;
            var selfPos = new Vector2(83.42f, 104.28f);
            var bossPos = new Vector2(79.97f, 99.99f);
            var idleBoss = new[] { MakeBoss(BossEntityId, bossPos) };
            var entities = new[] { MakeBoss(BossEntityId, bossPos, facing: 0.733f, isCasting: true, castId: AidAuriArtsZigZag, castRemMs: 6900) };
            var party = MakeParty(selfPos);

            Step(module, tracker, sink, 180_000L, ref frameIdx, selfPos, idleBoss, party,
                [new CombatEvent(CombatEventKind.CastStarted, BossEntityId, AidAirshipsBane, 180_000L, 1, 1UL) { EffectPositionYalms = new Vector3(120f, 0f, 80f) }]);
            Step(module, tracker, sink, 192_697L, ref frameIdx, selfPos, idleBoss, party,
                [new CombatEvent(CombatEventKind.ActionEffect, BossEntityId, AidAirshipsBane, 192_697L, 2, 2UL)]);

            Step(module, tracker, sink, 221_375L, ref frameIdx, selfPos, entities, party,
                [new CombatEvent(CombatEventKind.CastStarted, BossEntityId, AidAuriArtsZigZag, 221_375L, 3, 3UL)]);
            Assert.Equal(5, sink.Hazards.Length);

            // Advance into the solver 6.0s horizon (cast remaining ~2.3s; all 5 dashes hit within +2.5s..+5.6s).
            var midCastEntities = new[] { MakeBoss(BossEntityId, bossPos, facing: 0.733f, isCasting: true, castId: AidAuriArtsZigZag, castRemMs: 2290) };
            var nowSec = Step(module, tracker, sink, 226_000L, ref frameIdx, selfPos, midCastEntities, party, []);
            Assert.Equal(5, sink.Hazards.Length);

            var solver = new HybridAvoidanceSolver();
            var ws = new SolverWorkspace();
            var domain = WalkableDomain.FromArena(ArenaBounds.CreateRect(new Vector2(80f, 100f), 10f, 20f));
            var playerState = new SolverPlayerState
            {
                Position = selfPos,
                MoveSpeedYalmsPerSec = 6.0f
            };
            var sol = solver.Solve(ws, in domain, sink.Hazards, GoalSpec.None(), in playerState, nowSec, SolverConfig.Default);
            Assert.NotEqual(SolveTier.Unavoidable, sol.Tier);
            Assert.InRange(sol.TargetPoint.X, 70f, 90f);
            Assert.InRange(sol.TargetPoint.Y, 80f, 120f);
            for (var i = 0; i < sink.Hazards.Length; i++)
                Assert.True(sink.Hazards[i].SignedDistance(sol.TargetPoint) >= 0f);

            // Pop all 5 dashes.
            Step(module, tracker, sink, 228_860L, ref frameIdx, selfPos, entities, party,
                [new CombatEvent(CombatEventKind.ActionEffect, BossEntityId, AidDashFirst, 228_860L, 4, 4UL)]);
            Assert.Equal(4, sink.Hazards.Length);
            for (var k = 0; k < 4; k++)
            {
                Step(module, tracker, sink, 229_696L + (k * 760L), ref frameIdx, selfPos, entities, party,
                    [new CombatEvent(CombatEventKind.ActionEffect, BossEntityId, AidDashRest, 229_696L + (k * 760L), (ushort)(5 + k), (ulong)(5 + k))]);
            }
            Assert.Equal(0, sink.Hazards.Length);

            // Hang laser telegraph (facing -0.18 -> west half hitX = 75).
            var hangEntities = new[] { MakeBoss(BossEntityId, bossPos, facing: -0.18f, isCasting: true, castId: AidAuriArtsHang, castRemMs: 2000) };
            Step(module, tracker, sink, 233_126L, ref frameIdx, selfPos, hangEntities, party,
                [new CombatEvent(CombatEventKind.CastStarted, BossEntityId, AidAuriArtsHang, 233_126L, 10, 10UL)]);
            Assert.Equal(1, sink.Hazards.Length);
            Assert.Equal(AidHangLaser, sink.Hazards[0].ActionId);
            Assert.True(sink.Hazards[0].SignedDistance(new Vector2(75f, 100f)) < 0f);
            Assert.True(sink.Hazards[0].SignedDistance(new Vector2(85f, 100f)) > 0f);
        }
        finally
        {
            TryDeleteTempDir(tempDir);
        }
    }

    [Fact]
    public void AuriArtsSlam24501_PreEmitsCenterDashAndSlamCircle_AvoidsKnockbackWipe()
    {
        using var loaded = LoadEx8Script(out var tempDir);
        try
        {
            var module = Assert.IsAssignableFrom<EncounterModule>(loaded.Script);
            var tracker = new EncounterWorldTracker();
            var sink = new EncounterMechanicSink();
            var frameIdx = 1UL;
            var selfPos = new Vector2(86.19f, 106.50f);
            var bossPos = new Vector2(79.97f, 127.98f);
            var idleBoss = new[] { MakeBoss(BossEntityId, bossPos) };
            var entities = new[] { MakeBoss(BossEntityId, bossPos, facing: MathF.PI, isCasting: true, castId: AidAuriArtsSlam, castRemMs: 4900) };
            var party = MakeParty(selfPos);

            Step(module, tracker, sink, 180_000L, ref frameIdx, selfPos, idleBoss, party,
                [new CombatEvent(CombatEventKind.CastStarted, BossEntityId, AidAirshipsBane, 180_000L, 1, 1UL) { EffectPositionYalms = new Vector3(120f, 0f, 80f) }]);
            Step(module, tracker, sink, 192_697L, ref frameIdx, selfPos, idleBoss, party,
                [new CombatEvent(CombatEventKind.ActionEffect, BossEntityId, AidAirshipsBane, 192_697L, 2, 2UL)]);

            var nowSec = Step(module, tracker, sink, 265_610L, ref frameIdx, selfPos, entities, party,
                [new CombatEvent(CombatEventKind.CastStarted, BossEntityId, AidAuriArtsSlam, 265_610L, 3, 3UL)]);

            Assert.Equal(2, sink.Hazards.Length);
            Assert.Contains(sink.Hazards.ToArray(), h => h.ActionId == AidDashRest && h.Kind == HazardKind.Rect);
            Assert.Contains(sink.Hazards.ToArray(), h => h.ActionId == AidSlamCircle && h.Kind == HazardKind.Circle && MathF.Abs(h.Param1 - 16f) < 0.01f && Vector2.Distance(h.Origin, new Vector2(80f, 112f)) < 0.1f);

            var solver = new HybridAvoidanceSolver();
            var ws = new SolverWorkspace();
            var domain = WalkableDomain.FromArena(ArenaBounds.CreateRect(new Vector2(80f, 100f), 10f, 20f));
            var playerState = new SolverPlayerState
            {
                Position = selfPos,
                MoveSpeedYalmsPerSec = 6.0f
            };
            var sol = solver.Solve(ws, in domain, sink.Hazards, GoalSpec.None(), in playerState, nowSec, SolverConfig.Default);
            Assert.NotEqual(SolveTier.Unavoidable, sol.Tier);
            Assert.True(Vector2.Distance(sol.TargetPoint, new Vector2(80f, 112f)) >= 16.0f,
                $"Expected target outside slam circle (80,112) r=16, got {sol.TargetPoint}.");
            Assert.True(MathF.Abs(sol.TargetPoint.X - 80f) >= 5.0f,
                $"Expected target outside center dash X=[75..85], got {sol.TargetPoint}.");
        }
        finally
        {
            TryDeleteTempDir(tempDir);
        }
    }

    [Fact]
    public void AuriCyclone24529And24530_ScopedToOwnPlatform()
    {
        using var loaded = LoadEx8Script(out var tempDir);
        try
        {
            var module = Assert.IsAssignableFrom<EncounterModule>(loaded.Script);
            var tracker = new EncounterWorldTracker();
            var sink = new EncounterMechanicSink();
            var frameIdx = 1UL;
            var rightPlayerPos = new Vector2(118.62f, 94.06f);
            var entities = new[]
            {
                MakeBoss(BossEntityId, new Vector2(120f, 100f)),
                MakeBoss(SecondBossEntityId, new Vector2(80f, 100f))
            };
            var party = MakeParty(rightPlayerPos);

            Step(module, tracker, sink, 175_000L, ref frameIdx, rightPlayerPos, entities, party,
            [
                new CombatEvent(CombatEventKind.CastStarted, BossEntityId, AidAuriCycloneA, 175_000L, 1, 1UL) { EffectPositionYalms = new Vector3(120f, 0f, 100f) },
                new CombatEvent(CombatEventKind.CastStarted, SecondBossEntityId, AidAuriCycloneB, 175_000L, 2, 2UL) { EffectPositionYalms = new Vector3(80f, 0f, 100f) }
            ]);

            Assert.Equal(2, sink.Knockbacks.Length);
            var leftKb = sink.Knockbacks.ToArray().Single(k => k.ActionId == AidAuriCycloneB);
            var rightKb = sink.Knockbacks.ToArray().Single(k => k.ActionId == AidAuriCycloneA);
            Assert.NotNull(leftKb.ScopeShape);
            Assert.NotNull(rightKb.ScopeShape);
            Assert.True(leftKb.ScopeShape!.Value.ToPrimitive().SignedDistance(rightPlayerPos) > 0f);
            Assert.True(rightKb.ScopeShape!.Value.ToPrimitive().SignedDistance(rightPlayerPos) <= 0f);
        }
        finally
        {
            TryDeleteTempDir(tempDir);
        }
    }
}
