using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Mechanics;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests.Mechanics;

/// <summary>
/// 厄尔庇斯育体宝殿（<c>theshiftinggymnasionagonon</c>，Territory 1123）实机日志复现回归测试：
/// 1) 育体阿刻罗俄斯四连锤（CCW 168 / CW 167 / 丢头标反推）与二连锤（32859）多波提前预告与避险求解；
/// 2) 育体猛虎 32207 冰冷视线在锁向期及晚快照结算帧持续求解背对朝向并触发 FacingLock 接管。
/// </summary>
public sealed class TheShiftingGymnasionAgononTests
{
    private const uint TerritoryId = 1123u;
    private const uint OidTigris = 0x3D29u;
    private const uint OidAcheloios = 0x3D3Eu;
    private const uint OidHelper = 9020u;

    private const uint AidFrigidGaze = 32207u;
    private const uint AidQuadStartRight = 32280u;
    private const uint AidDoubleStartRight = 32281u;
    private const uint AidRightFollowVis = 32282u;
    private const uint AidQuadStartLeft = 32283u;
    private const uint AidDoubleStartLeft = 32284u;
    private const uint AidLeftFollowVis = 32285u;
    private const uint AidQuadFirst = 32858u;
    private const uint AidDoubleFirst = 32859u;
    private const uint AidRightFollow = 32860u;
    private const uint AidLeftFollow = 32861u;

    private const uint IconTurnRightCw = 167u;
    private const uint IconTurnLeftCcw = 168u;

    private const ulong SelfPlayerId = 268799721UL;
    private const ulong BossEntityId = 1073748039UL;
    private const ulong HelperEntityId = 1073748055UL;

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

    private static EncounterScriptLoadResult LoadScript(out string tempCacheDir)
    {
        tempCacheDir = Path.Combine(Path.GetTempPath(), $"ae4_gymnasion_test_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempCacheDir);
        var scriptPath = Path.Combine(
            FindRepoRoot(),
            "data", "packs", "_official", "duties", "theshiftinggymnasionagonon", "scripts",
            "TheshiftinggymnasionagononEncounterScript.cs");
        var compiler = new EncounterScriptCompiler();
        var loaded = compiler.CompileFromFiles([scriptPath], tempCacheDir);
        Assert.True(loaded.Succeeded, $"theshiftinggymnasionagonon script compile failed: {loaded.ErrorSummary}");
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
            // Ignore transient temp cleanup failures.
        }
    }

    private static bool ContainsId(ReadOnlySpan<uint> span, uint target)
    {
        for (var i = 0; i < span.Length; i++)
        {
            if (span[i] == target)
                return true;
        }
        return false;
    }

    private static EntitySnapshot MakeBoss(
        uint dataId,
        Vector2 posXZ,
        float facingRad = 0f,
        bool isCasting = false,
        uint? castActionId = null,
        long? castRemainingMs = null,
        Vector3? castLocation = null,
        float? castRotation = null) => new(
        ObjectId: BossEntityId,
        DataId: dataId,
        Category: CombatEntityCategory.Hostile,
        PositionYalms: new Vector3(posXZ.X, 0f, posXZ.Y),
        HitboxRadiusYalms: 4f,
        FacingRadians: facingRad,
        IsMoving: false,
        IsCasting: isCasting,
        CastActionId: castActionId,
        CastRemainingMs: castRemainingMs,
        IsTargetable: true,
        IsHostile: true,
        IsDead: false,
        InCombat: true,
        CurrentHp: 5_000_000u,
        MaxHp: 5_000_000u,
        CurrentMp: 0u,
        MaxMp: 0u,
        CurrentTargetObjectId: SelfPlayerId)
    {
        ObjectKind = EntityObjectKind.BattleNpc,
        IsBoss = true,
        CastLocation = castLocation,
        CastRotation = castRotation
    };

    private static EntitySnapshot MakeHelper(
        Vector2 posXZ,
        float facingRad = 0f,
        bool isCasting = false,
        uint? castActionId = null,
        long? castRemainingMs = null,
        Vector3? castLocation = null,
        float? castRotation = null) => new(
        ObjectId: HelperEntityId,
        DataId: OidHelper,
        Category: CombatEntityCategory.Hostile,
        PositionYalms: new Vector3(posXZ.X, 0f, posXZ.Y),
        HitboxRadiusYalms: 0.5f,
        FacingRadians: facingRad,
        IsMoving: false,
        IsCasting: isCasting,
        CastActionId: castActionId,
        CastRemainingMs: castRemainingMs,
        IsTargetable: false,
        IsHostile: true,
        IsDead: false,
        InCombat: true,
        CurrentHp: 44u,
        MaxHp: 44u,
        CurrentMp: 0u,
        MaxMp: 0u,
        CurrentTargetObjectId: null)
    {
        ObjectKind = EntityObjectKind.BattleNpc,
        CastLocation = castLocation,
        CastRotation = castRotation
    };

    private static float Step(
        MultiBossEncounterScript script,
        EncounterWorldTracker tracker,
        EncounterMechanicSink sink,
        long nowMs,
        ref ulong frameIdx,
        Vector2 playerXZ,
        float playerFacingRad,
        EntitySnapshot[] entities,
        CombatEvent[] events)
    {
        var frame = new CombatFrame
        {
            Header = new CombatFrameHeader(nowMs, TerritoryId, frameIdx++),
            Player = new PlayerSnapshot(
                ObjectId: SelfPlayerId,
                JobId: JobId.Warrior,
                Level: 100,
                PositionYalms: new Vector3(playerXZ.X, 0f, playerXZ.Y),
                FacingRadians: playerFacingRad,
                CurrentHp: 117_526u,
                MaxHp: 117_526u,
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
            },
            Entities = entities,
            Party = new PartyMemberSnapshot[]
            {
                new(0, SelfPlayerId, JobId.Warrior, 100, 117_526u, 117_526u, 10_000u, 10_000u, false)
                {
                    Role = JobRole.Tank,
                    PositionYalms = new Vector3(playerXZ.X, 0f, playerXZ.Y)
                }
            },
            Statuses = Array.Empty<StatusSnapshot>(),
            Events = new CombatEventBatch(Math.Max(0L, nowMs - 16L), nowMs, new EventLoss(EventLossKind.Complete, null), events)
        };
        var activeModule = script.SyncActiveBoss(in frame);
        Assert.NotNull(activeModule);
        var world = tracker.ProcessFrame(in frame, activeModule: activeModule);
        sink.BeginFrame(world.NowSec);
        script.Update(in world);
        script.Emit(in world, sink);
        return world.NowSec;
    }

    private static float AngleDiffAbs(float a, float b) =>
        MathF.Abs(MechanicsMath.WrapAngleRad(a - b));

    [Fact]
    public void AcheloiosQuadHammerCcw168EmitsEarlyNextWavesAndAvoidsFourthSlash()
    {
        var loaded = LoadScript(out var cacheDir);
        try
        {
            var script = Assert.IsAssignableFrom<MultiBossEncounterScript>(loaded.Script);
            var tracker = new EncounterWorldTracker();
            var sink = new EncounterMechanicSink();
            var frameIdx = 1UL;
            var arenaCenter = new Vector2(100f, 100f);
            var playerPos = new Vector2(100.31f, 94.22f);

            // t = 30.065s: Boss receives CCW headmarker 168.
            Step(script, tracker, sink, 30_065L, ref frameIdx, playerPos, 0f,
                [MakeBoss(OidAcheloios, arenaCenter), MakeHelper(arenaCenter)],
                [new CombatEvent(CombatEventKind.Headmarker, BossEntityId, IconTurnLeftCcw, 30_065L, 1, 1, TargetObjectId: BossEntityId)]);

            // Verify three-bucket ownership covers all 10 hammer actions and rotation headmarkers 167/168.
            foreach (var aid in new[]
                     {
                         AidQuadStartRight, AidDoubleStartRight, AidRightFollowVis,
                         AidQuadStartLeft, AidDoubleStartLeft, AidLeftFollowVis,
                         AidQuadFirst, AidDoubleFirst, AidRightFollow, AidLeftFollow
                     })
            {
                Assert.True(ContainsId(sink.EngineOwnedActionIds, aid), $"Missing owned actionId {aid}.");
            }
            Assert.True(ContainsId(sink.EngineOwnedHeadmarkerIds, IconTurnRightCw));
            Assert.True(ContainsId(sink.EngineOwnedHeadmarkerIds, IconTurnLeftCcw));

            // t = 30.228s: Helper casts first quad slash 32858 (East +pi/2, 4.7s).
            Step(script, tracker, sink, 30_228L, ref frameIdx, playerPos, 0f,
                [
                    MakeBoss(OidAcheloios, arenaCenter, facingRad: MathF.PI),
                    MakeHelper(arenaCenter, facingRad: MathF.PI * 0.5f, isCasting: true, castActionId: AidQuadFirst,
                        castRemainingMs: 4_700L, castLocation: new Vector3(100f, 0f, 100f), castRotation: MathF.PI * 0.5f)
                ],
                [new CombatEvent(CombatEventKind.CastStarted, HelperEntityId, AidQuadFirst, 30_228L, 1, 2) { EffectPositionYalms = new Vector3(100f, 0f, 100f) }]);

            Assert.Equal(1, sink.Hazards.Length);
            Assert.Equal(AidQuadFirst, sink.Hazards[0].ActionId);
            Assert.True(AngleDiffAbs(sink.Hazards[0].FacingRadians, MathF.PI * 0.5f) < 0.05f);
            Assert.Equal(2, sink.FutureHazards.Length);
            Assert.True(AngleDiffAbs(sink.FutureHazards[0].FacingRadians, 0f) < 0.05f);
            Assert.True(AngleDiffAbs(sink.FutureHazards[1].FacingRadians, -MathF.PI * 0.5f) < 0.05f);

            // t = 35.039s: Wave 1 resolves -> Wave 2 (South 0) is immediately promoted as active hazard.
            Step(script, tracker, sink, 35_039L, ref frameIdx, playerPos, 0f,
                [MakeBoss(OidAcheloios, arenaCenter), MakeHelper(arenaCenter)],
                [new CombatEvent(CombatEventKind.ActionEffect, HelperEntityId, AidQuadFirst, 35_039L, 1, 3)]);

            Assert.Equal(1, sink.Hazards.Length);
            Assert.True(AngleDiffAbs(sink.Hazards[0].FacingRadians, 0f) < 0.05f);
            Assert.Equal(2, sink.FutureHazards.Length);
            Assert.True(AngleDiffAbs(sink.FutureHazards[0].FacingRadians, -MathF.PI * 0.5f) < 0.05f);
            Assert.True(AngleDiffAbs(sink.FutureHazards[1].FacingRadians, MathF.PI) < 0.05f);

            // t = 37.249s: Wave 2 real cast 32861 (South 0, 0.7s) syncs, then resolves at 38.038s.
            Step(script, tracker, sink, 37_249L, ref frameIdx, playerPos, 0f,
                [
                    MakeBoss(OidAcheloios, arenaCenter),
                    MakeHelper(arenaCenter, facingRad: 0f, isCasting: true, castActionId: AidLeftFollow,
                        castRemainingMs: 700L, castLocation: new Vector3(100f, 0f, 100f), castRotation: 0f)
                ],
                [new CombatEvent(CombatEventKind.CastStarted, HelperEntityId, AidLeftFollow, 37_249L, 1, 4) { EffectPositionYalms = new Vector3(100f, 0f, 100f) }]);
            Step(script, tracker, sink, 38_038L, ref frameIdx, playerPos, 0f,
                [MakeBoss(OidAcheloios, arenaCenter), MakeHelper(arenaCenter)],
                [new CombatEvent(CombatEventKind.ActionEffect, HelperEntityId, AidLeftFollow, 38_038L, 1, 5)]);

            // t = 40.475s: Wave 3 real cast 32860 (West -pi/2, 0.7s) syncs, then resolves at 41.455s.
            Step(script, tracker, sink, 40_475L, ref frameIdx, playerPos, 0f,
                [
                    MakeBoss(OidAcheloios, arenaCenter),
                    MakeHelper(arenaCenter, facingRad: -MathF.PI * 0.5f, isCasting: true, castActionId: AidRightFollow,
                        castRemainingMs: 700L, castLocation: new Vector3(100f, 0f, 100f), castRotation: -MathF.PI * 0.5f)
                ],
                [new CombatEvent(CombatEventKind.CastStarted, HelperEntityId, AidRightFollow, 40_475L, 1, 6) { EffectPositionYalms = new Vector3(100f, 0f, 100f) }]);
            Step(script, tracker, sink, 41_455L, ref frameIdx, playerPos, 0f,
                [MakeBoss(OidAcheloios, arenaCenter), MakeHelper(arenaCenter)],
                [new CombatEvent(CombatEventKind.ActionEffect, HelperEntityId, AidRightFollow, 41_455L, 1, 7)]);

            // t = 41.500s: ~3.2s before wave 4 hits (far earlier than the 0.7s short cast!), North cone is already active.
            var worldNowSec = Step(script, tracker, sink, 41_500L, ref frameIdx, playerPos, 0f,
                [MakeBoss(OidAcheloios, arenaCenter), MakeHelper(arenaCenter)],
                []);

            Assert.Equal(1, sink.Hazards.Length);
            Assert.True(AngleDiffAbs(sink.Hazards[0].FacingRadians, MathF.PI) < 0.05f);
            Assert.Equal(0, sink.FutureHazards.Length);

            var solver = new HybridAvoidanceSolver();
            var workspace = new SolverWorkspace();
            var domain = WalkableDomain.FromArena(ArenaBounds.CreateUnbounded());
            var hazards = new HazardPrimitive[] { sink.Hazards[0] };
            var playerState = new SolverPlayerState
            {
                Position = playerPos,
                MoveSpeedYalmsPerSec = 6.0f,
                IsCasting = false
            };
            var result = solver.Solve(workspace, in domain, hazards, GoalSpec.None(), in playerState, worldNowSec, SolverConfig.Default);
            Assert.True(result.NeedsMove);
            Assert.NotEqual(SolveTier.Unavoidable, result.Tier);
            Assert.True(result.TargetPoint.Y > 100.0f, $"Expected safe South half (Z > 100), got {result.TargetPoint}.");
        }
        finally
        {
            TryDeleteTempDir(cacheDir);
        }
    }

    [Fact]
    public void AcheloiosQuadHammerCw167AndDoubleHammer32859PredictExactAngles()
    {
        var loaded = LoadScript(out var cacheDir);
        try
        {
            var script = Assert.IsAssignableFrom<MultiBossEncounterScript>(loaded.Script);
            var tracker = new EncounterWorldTracker();
            var sink = new EncounterMechanicSink();
            var frameIdx = 1UL;
            var center = new Vector2(100f, 100f);

            // 1) CW headmarker 167 + 32858 (+pi/2) -> +pi/2, pi, -pi/2, 0.
            Step(script, tracker, sink, 10_000L, ref frameIdx, center, 0f,
                [MakeBoss(OidAcheloios, center), MakeHelper(center)],
                [new CombatEvent(CombatEventKind.Headmarker, BossEntityId, IconTurnRightCw, 10_000L, 1, 1, TargetObjectId: BossEntityId)]);
            Step(script, tracker, sink, 10_200L, ref frameIdx, center, 0f,
                [
                    MakeBoss(OidAcheloios, center),
                    MakeHelper(center, facingRad: MathF.PI * 0.5f, isCasting: true, castActionId: AidQuadFirst,
                        castRemainingMs: 4_700L, castLocation: new Vector3(100f, 0f, 100f), castRotation: MathF.PI * 0.5f)
                ],
                [new CombatEvent(CombatEventKind.CastStarted, HelperEntityId, AidQuadFirst, 10_200L, 1, 2) { EffectPositionYalms = new Vector3(100f, 0f, 100f) }]);

            Assert.Equal(1, sink.Hazards.Length);
            Assert.True(AngleDiffAbs(sink.Hazards[0].FacingRadians, MathF.PI * 0.5f) < 0.05f);
            Assert.Equal(2, sink.FutureHazards.Length);
            Assert.True(AngleDiffAbs(sink.FutureHazards[0].FacingRadians, MathF.PI) < 0.05f);
            Assert.True(AngleDiffAbs(sink.FutureHazards[1].FacingRadians, -MathF.PI * 0.5f) < 0.05f);

            // Consume wave 1 -> wave 4 (0 rad) appears in FutureHazards[1].
            Step(script, tracker, sink, 15_000L, ref frameIdx, center, 0f,
                [MakeBoss(OidAcheloios, center), MakeHelper(center)],
                [new CombatEvent(CombatEventKind.ActionEffect, HelperEntityId, AidQuadFirst, 15_000L, 1, 3)]);
            Assert.Equal(2, sink.FutureHazards.Length);
            Assert.True(AngleDiffAbs(sink.FutureHazards[1].FacingRadians, 0f) < 0.05f);

            // 2) Missed headmarker fallback: 32858 (+pi/2) resolves, then wave 2 (0 rad) infers CCW (-pi/2).
            script.ResetRun();
            tracker.Reset();
            Step(script, tracker, sink, 20_000L, ref frameIdx, center, 0f,
                [
                    MakeBoss(OidAcheloios, center),
                    MakeHelper(center, facingRad: MathF.PI * 0.5f, isCasting: true, castActionId: AidQuadFirst,
                        castRemainingMs: 4_700L, castLocation: new Vector3(100f, 0f, 100f), castRotation: MathF.PI * 0.5f)
                ],
                [new CombatEvent(CombatEventKind.CastStarted, HelperEntityId, AidQuadFirst, 20_000L, 1, 4) { EffectPositionYalms = new Vector3(100f, 0f, 100f) }]);
            Assert.Equal(0, sink.FutureHazards.Length);
            Step(script, tracker, sink, 25_000L, ref frameIdx, center, 0f,
                [MakeBoss(OidAcheloios, center), MakeHelper(center)],
                [new CombatEvent(CombatEventKind.ActionEffect, HelperEntityId, AidQuadFirst, 25_000L, 1, 5)]);
            Step(script, tracker, sink, 27_200L, ref frameIdx, center, 0f,
                [
                    MakeBoss(OidAcheloios, center),
                    MakeHelper(center, facingRad: 0f, isCasting: true, castActionId: AidLeftFollow,
                        castRemainingMs: 700L, castLocation: new Vector3(100f, 0f, 100f), castRotation: 0f)
                ],
                [new CombatEvent(CombatEventKind.CastStarted, HelperEntityId, AidLeftFollow, 27_200L, 1, 6) { EffectPositionYalms = new Vector3(100f, 0f, 100f) }]);
            Assert.Equal(1, sink.Hazards.Length);
            Assert.True(AngleDiffAbs(sink.Hazards[0].FacingRadians, 0f) < 0.05f);
            Assert.Equal(2, sink.FutureHazards.Length);
            Assert.True(AngleDiffAbs(sink.FutureHazards[0].FacingRadians, -MathF.PI * 0.5f) < 0.05f);
            Assert.True(AngleDiffAbs(sink.FutureHazards[1].FacingRadians, MathF.PI) < 0.05f);

            // 3) Double hammer 32859 (-pi/2) predicts opposite half (+pi/2) immediately after wave 1 resolves.
            script.ResetRun();
            tracker.Reset();
            Step(script, tracker, sink, 30_000L, ref frameIdx, center, 0f,
                [
                    MakeBoss(OidAcheloios, center),
                    MakeHelper(center, facingRad: -MathF.PI * 0.5f, isCasting: true, castActionId: AidDoubleFirst,
                        castRemainingMs: 4_700L, castLocation: new Vector3(100f, 0f, 100f), castRotation: -MathF.PI * 0.5f)
                ],
                [new CombatEvent(CombatEventKind.CastStarted, HelperEntityId, AidDoubleFirst, 30_000L, 1, 7) { EffectPositionYalms = new Vector3(100f, 0f, 100f) }]);
            Assert.Equal(1, sink.FutureHazards.Length);
            Assert.True(AngleDiffAbs(sink.FutureHazards[0].FacingRadians, MathF.PI * 0.5f) < 0.05f);
            Step(script, tracker, sink, 35_000L, ref frameIdx, center, 0f,
                [MakeBoss(OidAcheloios, center), MakeHelper(center)],
                [new CombatEvent(CombatEventKind.ActionEffect, HelperEntityId, AidDoubleFirst, 35_000L, 1, 8)]);
            Assert.Equal(1, sink.Hazards.Length);
            Assert.True(AngleDiffAbs(sink.Hazards[0].FacingRadians, MathF.PI * 0.5f) < 0.05f);
        }
        finally
        {
            TryDeleteTempDir(cacheDir);
        }
    }

    [Fact]
    public void TigrisFrigidGaze32207LocksFacingAwayThroughLateSnapshotWindow()
    {
        var loaded = LoadScript(out var cacheDir);
        try
        {
            var script = Assert.IsAssignableFrom<MultiBossEncounterScript>(loaded.Script);
            var tracker = new EncounterWorldTracker();
            var sink = new EncounterMechanicSink();
            var frameIdx = 1UL;
            var bossPos = new Vector2(100.359f, 105.302f);
            var playerPos = new Vector2(105.05f, 109.276f);
            const float facingBossRad = -2.274f;

            // t = 15.563s: Fight 2 exact CastStarted 32207 (3.7s).
            Step(script, tracker, sink, 15_563L, ref frameIdx, playerPos, facingBossRad,
                [MakeBoss(OidTigris, bossPos, facingRad: 0.867f, isCasting: true, castActionId: AidFrigidGaze,
                    castRemainingMs: 3_700L, castLocation: new Vector3(bossPos.X, 0f, bossPos.Y), castRotation: 0.867f)],
                [new CombatEvent(CombatEventKind.CastStarted, BossEntityId, AidFrigidGaze, 15_563L, 1, 1)
                    { EffectPositionYalms = new Vector3(bossPos.X, 0f, bossPos.Y) }]);

            // Check both pre-lock window (18.800s) and ActionEffect snapshot frame (19.457s).
            foreach (var (nowMs, remMs) in new[] { (18_800L, 463L), (19_457L, 25L) })
            {
                var nowSec = Step(script, tracker, sink, nowMs, ref frameIdx, playerPos, facingBossRad,
                    [MakeBoss(OidTigris, bossPos, facingRad: 0.867f, isCasting: true, castActionId: AidFrigidGaze,
                        castRemainingMs: remMs, castLocation: new Vector3(bossPos.X, 0f, bossPos.Y), castRotation: 0.867f)],
                    []);

                Assert.NotEmpty(sink.Gazes.ToArray());
                Assert.Equal(AidFrigidGaze, sink.Gazes[0].ActionId);

                Span<ForbiddenFacingArc> arcs = new ForbiddenFacingArc[8];
                var arcCount = CombatObjectiveBuilder.BuildGazeForbiddenArcs(sink.Gazes, playerPos, arcs);
                Assert.True(arcCount > 0);

                var solved = SyncRealtimeGuard.TrySolveMinimumSafeFacing(
                    facingBossRad,
                    nowSec,
                    LatencyBudgetModel.Default,
                    arcs[..arcCount],
                    ReadOnlySpan<ForbiddenFacingArc>.Empty,
                    out var safeFacingRad);
                Assert.True(solved, $"Expected safe facing solution at {nowMs}ms.");
                Assert.True(AngleDiffAbs(safeFacingRad, facingBossRad) > 1.2f,
                    $"Expected facing away from boss at {nowMs}ms, got {safeFacingRad} (diff={AngleDiffAbs(safeFacingRad, facingBossRad)}).");

                var dummyResult = default(SolverResult);
                var playerState = new SolverPlayerState { Position = playerPos, MoveSpeedYalmsPerSec = 6.0f };
                var takeover = TacticalActuationBridge.ShouldTakeOverMovement(
                    controlMove: true,
                    isTurretMode: false,
                    in dummyResult,
                    GoalSpec.None(),
                    goalIsMandatory: false,
                    playerPos,
                    in playerState,
                    hasActiveHazardOrBranch: false,
                    isUnboundedArena: true,
                    lockedFacingRad: safeFacingRad,
                    knockbacks: ReadOnlySpan<KinematicsSpec>.Empty,
                    nowSec: nowSec,
                    localPlayerSlot: 0,
                    out var takeoverReason);
                Assert.True(takeover);
                Assert.Equal(MechanicsTakeoverReason.FacingLock, takeoverReason);
            }
        }
        finally
        {
            TryDeleteTempDir(cacheDir);
        }
    }
}
