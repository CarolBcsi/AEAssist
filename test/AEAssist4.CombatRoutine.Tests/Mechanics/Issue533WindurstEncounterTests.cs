using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Mechanics;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests.Mechanics;

/// <summary>
/// Regression tests for Issue #533 (Windurst Third Walk, a30shantoto, Territory 1368).
/// Covers Shantotto 6-node fire-ring queue cascade, Alexander rotating cone future preview &amp; 50478 attribution,
/// Shinryu Paradox P1 per-floor Starflare filtering, and P2 49140 alliance tower handling for ranged casters.
/// </summary>
public sealed class Issue533WindurstEncounterTests
{
    private const uint TerritoryT1368 = 1368u;
    private const ulong PlayerId = 1001UL;

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "AEAssist4.sln")))
                return dir.FullName;
            dir = dir.Parent;
        }
        throw new DirectoryNotFoundException("AEAssist4.sln not found.");
    }

    private static EncounterScriptLoadResult LoadScript(out string tempDir)
    {
        tempDir = Path.Combine(Path.GetTempPath(), $"ae4_i533_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        var path = Path.Combine(FindRepoRoot(), "data", "packs", "_official", "duties", "a30shantoto", "scripts", "A30shantotoEncounterScript.cs");
        var loaded = new EncounterScriptCompiler().CompileFromFiles([path], tempDir);
        Assert.True(loaded.Succeeded, $"A30shantoto compile failed: {loaded.ErrorSummary}");
        Assert.NotNull(loaded.Script);
        return loaded;
    }

    private static void TryDelete(string path)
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

    private static EntitySnapshot MakeNpc(ulong id, uint dataId, Vector3 pos, float facing = 0f,
        bool isBoss = false, bool isHostile = true, uint castId = 0u, long castRemMs = 0L, long castTotalMs = 0L,
        Vector3? castLoc = null, float? castRot = null) =>
        new(id, dataId, isHostile ? CombatEntityCategory.Hostile : CombatEntityCategory.Friendly, pos, isBoss ? 5f : 0.5f, facing,
            false, castId != 0u, castId != 0u ? castId : null, castId != 0u ? castRemMs : null,
            isBoss, isHostile, false, isHostile, 10_000_000u, 10_000_000u, 0u, 0u, null)
        {
            ObjectKind = EntityObjectKind.BattleNpc,
            IsBoss = isBoss,
            CastLocation = castLoc,
            CastRotation = castRot,
            CastTotalMs = castId != 0u ? castTotalMs : null
        };

    private static EntitySnapshot MakeAlliancePlayer(ulong id, Vector3 pos) =>
        new(id, 0u, CombatEntityCategory.Friendly, pos, 0.5f, 0f,
            false, false, null, null, true, false, false, true, 170_000u, 170_000u, 10_000u, 10_000u, null)
        {
            ObjectKind = EntityObjectKind.Player,
            IsPlayerCharacter = true
        };

    private static EncounterMechanicSink Step(
        MultiBossEncounterScript script,
        EncounterWorldTracker tracker,
        long nowMs,
        ref ulong frameIdx,
        Vector3 playerPos,
        EntitySnapshot[] entities,
        CombatEvent[]? events = null,
        PartyPosition selfPartyPos = PartyPosition.D4,
        (byte Index, uint State)[]? mapEffects = null)
    {
        var frame = new CombatFrame
        {
            Header = new CombatFrameHeader(nowMs, TerritoryT1368, frameIdx++),
            Player = new PlayerSnapshot(PlayerId, JobId.BlackMage, 100, playerPos, 0f,
                170_000u, 170_000u, 10_000u, 10_000u, InCombat: true, IsDead: false)
            {
                Role = JobRole.MagicDps
            },
            Entities = entities,
            Party = new PartyMemberSnapshot[]
            {
                new(0, PlayerId, JobId.BlackMage, 100, 170_000u, 170_000u, 10_000u, 10_000u, false)
                {
                    Role = JobRole.MagicDps,
                    PositionYalms = playerPos
                }
            },
            Statuses = Array.Empty<StatusSnapshot>(),
            Events = new CombatEventBatch(Math.Max(0L, nowMs - 16L), nowMs, new EventLoss(EventLossKind.Complete, null), events ?? [])
        };
        var active = script.SyncActiveBoss(in frame);
        Assert.NotNull(active);
        var world = tracker.ProcessFrame(in frame, active);
        if (mapEffects is not null)
        {
            for (var i = 0; i < mapEffects.Length; i++)
                active.DispatchMapEffect(new MapEffectEvent { Index = mapEffects[i].Index, State = mapEffects[i].State, ObservedAtSec = world.NowSec });
        }
        var sink = new EncounterMechanicSink();
        sink.BeginFrame(world.NowSec);
        script.Update(in world);
        script.Emit(in world, sink);
        return sink;
    }

    [Fact]
    public void Shantotto_DiagrammaticDoorway_6NodeCascade_NeverSkipsStep2()
    {
        using var loaded = LoadScript(out var tempDir);
        try
        {
            var script = Assert.IsAssignableFrom<MultiBossEncounterScript>(loaded.Script);
            var tracker = new EncounterWorldTracker();
            var frameIdx = 1UL;
            var playerPos = new Vector3(10.53f, 0f, -731.60f);
            var boss = MakeNpc(1073744209UL, 19871u, new Vector3(0f, 0f, -720f), isBoss: true);
            var n0 = MakeNpc(193UL, 19933u, new Vector3(12.5f, 0f, -738.75f), isHostile: false);
            var n1 = MakeNpc(192UL, 19933u, new Vector3(12.5f, 0f, -726.25f), isHostile: false);
            var n2 = MakeNpc(191UL, 19933u, new Vector3(12.5f, 0f, -713.75f), isHostile: false);
            var n3 = MakeNpc(190UL, 19933u, new Vector3(0f, 0f, -713.75f), isHostile: false);
            var n4 = MakeNpc(189UL, 19933u, new Vector3(0f, 0f, -701.25f), isHostile: false);
            var n5 = MakeNpc(188UL, 19933u, new Vector3(-12.5f, 0f, -701.25f), isHostile: false);
            EntitySnapshot[] nodes = [boss, n0, n1, n2, n3, n4, n5];

            // 5 tethers for 6 nodes (1s apart, matching fight 0001 round 2).
            Step(script, tracker, 227_866L, ref frameIdx, playerPos, nodes,
                [new CombatEvent(CombatEventKind.Tether, 193UL, 384u, 227_866L, 1, 1UL, TargetObjectId: 192UL)]);
            Step(script, tracker, 228_876L, ref frameIdx, playerPos, nodes,
                [new CombatEvent(CombatEventKind.Tether, 192UL, 384u, 228_876L, 1, 2UL, TargetObjectId: 191UL)]);
            Step(script, tracker, 229_869L, ref frameIdx, playerPos, nodes,
                [new CombatEvent(CombatEventKind.Tether, 191UL, 384u, 229_869L, 1, 3UL, TargetObjectId: 190UL)]);
            Step(script, tracker, 230_894L, ref frameIdx, playerPos, nodes,
                [new CombatEvent(CombatEventKind.Tether, 190UL, 384u, 230_894L, 1, 4UL, TargetObjectId: 189UL)]);
            Step(script, tracker, 231_966L, ref frameIdx, playerPos, nodes,
                [new CombatEvent(CombatEventKind.Tether, 189UL, 383u, 231_966L, 1, 5UL, TargetObjectId: 188UL)]);

            // Boss starts 50201 targeting node 0 (cascades subsequent node times).
            var bossCast1 = MakeNpc(1073744209UL, 19871u, new Vector3(0f, 0f, -720f), isBoss: true,
                castId: 50201u, castRemMs: 6959L, castTotalMs: 6700L, castLoc: new Vector3(12.5f, 0f, -738.75f));
            Step(script, tracker, 232_996L, ref frameIdx, playerPos, [bossCast1, n0, n1, n2, n3, n4, n5],
                [new CombatEvent(CombatEventKind.CastStarted, 1073744209UL, 50201u, 232_996L, 1, 6UL) { EffectPositionYalms = new Vector3(12.5f, 0f, -738.75f) }]);

            // Step 1 resolves at 239.946s.
            Step(script, tracker, 239_946L, ref frameIdx, playerPos, nodes,
                [new CombatEvent(CombatEventKind.ActionEffect, 1073744209UL, 50201u, 239_946L, 1, 7UL) { EffectPositionYalms = new Vector3(12.5f, 0f, -738.75f) }]);

            // Boss starts 50202 for step 2 at (12.5, -726.25); previously EntityId mismatch enqueued duplicate and Update evicted step 2.
            var bossCast2 = MakeNpc(1073744209UL, 19871u, new Vector3(0f, 0f, -720f), isBoss: true,
                castId: 50202u, castRemMs: 917L, castTotalMs: 1000L, castLoc: new Vector3(12.5f, 0f, -726.25f));
            Step(script, tracker, 242_142L, ref frameIdx, playerPos, [bossCast2, n0, n1, n2, n3, n4, n5],
                [new CombatEvent(CombatEventKind.CastStarted, 1073744209UL, 50202u, 242_142L, 1, 8UL) { EffectPositionYalms = new Vector3(12.5f, 0f, -726.25f) }]);

            // At 242.6s (previously evicted), current donut MUST still be step 2 (12.5, -726.25).
            var sink2426 = Step(script, tracker, 242_600L, ref frameIdx, playerPos, [bossCast2, n0, n1, n2, n3, n4, n5]);
            var donut2 = Assert.Single(sink2426.Hazards.ToArray(), h => h.Kind == HazardKind.Donut);
            Assert.True(Vector2.Distance(donut2.Origin, new Vector2(12.5f, -726.25f)) < 0.5f,
                $"Expected step 2 donut at (12.5, -726.25), got {donut2.Origin}.");

            // Step 2 resolves at 243.059s -> at 245.5s current donut MUST be step 3 (12.5, -713.75).
            Step(script, tracker, 243_059L, ref frameIdx, playerPos, nodes,
                [new CombatEvent(CombatEventKind.ActionEffect, 1073744209UL, 50202u, 243_059L, 1, 9UL) { EffectPositionYalms = new Vector3(12.5f, 0f, -726.25f) }]);
            var sink2455 = Step(script, tracker, 245_500L, ref frameIdx, playerPos, nodes);
            var donut3 = Assert.Single(sink2455.Hazards.ToArray(), h => h.Kind == HazardKind.Donut);
            Assert.True(Vector2.Distance(donut3.Origin, new Vector2(12.5f, -713.75f)) < 0.5f,
                $"Expected step 3 donut at (12.5, -713.75), got {donut3.Origin}.");
        }
        finally
        {
            TryDelete(tempDir);
        }
    }

    [Fact]
    public void Alexander_DivineArrowCone_Uses5FuturePreviews_And50478ActionIdAfterHit1()
    {
        using var loaded = LoadScript(out var tempDir);
        try
        {
            var script = Assert.IsAssignableFrom<MultiBossEncounterScript>(loaded.Script);
            var tracker = new EncounterWorldTracker();
            var frameIdx = 1UL;
            var boss = MakeNpc(2001UL, 19804u, new Vector3(0f, 0f, 360f), isBoss: true);
            var playerPos = new Vector3(-0.30f, 0f, 382.69f);

            // Headmarker 693 -> start +90 deg, -20 deg / 0.67s.
            Step(script, tracker, 24_500L, ref frameIdx, playerPos, [boss],
                [new CombatEvent(CombatEventKind.Headmarker, 2001UL, 693u, 24_500L, 1, 1UL, TargetObjectId: 2001UL)]);

            // Hit 1 (50130) resolves -> current becomes hit 2 (50478) with 5 future previews.
            var sinkAfterHit1 = Step(script, tracker, 37_800L, ref frameIdx, playerPos, [boss],
                [new CombatEvent(CombatEventKind.ActionEffect, 2001UL, 50130u, 37_800L, 1, 2UL)]);

            var currentCone = Assert.Single(sinkAfterHit1.Hazards.ToArray(), h => h.Kind == HazardKind.Cone);
            Assert.Equal(50478u, currentCone.ActionId);
            Assert.True(sinkAfterHit1.FutureHazards.Length >= 5,
                $"Expected at least 5 future cone previews, got {sinkAfterHit1.FutureHazards.Length}.");
        }
        finally
        {
            TryDelete(tempDir);
        }
    }

    [Fact]
    public void ShinryuParadox_P1Starflare_FiltersByPlayerFloor()
    {
        using var loaded = LoadScript(out var tempDir);
        try
        {
            var script = Assert.IsAssignableFrom<MultiBossEncounterScript>(loaded.Script);
            var tracker = new EncounterWorldTracker();
            var frameIdx = 1UL;
            var topBoss = MakeNpc(3001UL, 19858u, new Vector3(820f, -879f, -845f), isBoss: true);
            var botBoss = MakeNpc(3002UL, 19859u, new Vector3(820f, -899.975f, -845f), isBoss: true);
            var playerTop = new Vector3(820f, -879f, -815f);

            var entities = new List<EntitySnapshot> { topBoss, botBoss };
            var events = new List<CombatEvent>();
            for (var i = 0; i < 10; i++)
            {
                var topId = 4000UL + (ulong)i;
                var botId = 5000UL + (ulong)i;
                var x = 795f + (i * 5f);
                entities.Add(MakeNpc(topId, 19860u, new Vector3(x, -879f, -845f), isHostile: false, castId: 49126u, castRemMs: 5000L, castTotalMs: 5000L, castLoc: new Vector3(x, -879f, -845f), castRot: 0f));
                entities.Add(MakeNpc(botId, 19860u, new Vector3(x + 2.5f, -899.975f, -845f), isHostile: false, castId: 49126u, castRemMs: 5000L, castTotalMs: 5000L, castLoc: new Vector3(x + 2.5f, -899.975f, -845f), castRot: 0f));
                events.Add(new CombatEvent(CombatEventKind.CastStarted, topId, 49126u, 57_495L, 1, (ulong)(i + 1)) { EffectPositionYalms = new Vector3(x, -879f, -845f) });
                events.Add(new CombatEvent(CombatEventKind.CastStarted, botId, 49126u, 57_495L, 1, (ulong)(i + 101)) { EffectPositionYalms = new Vector3(x + 2.5f, -899.975f, -845f) });
            }

            var sink = Step(script, tracker, 57_495L, ref frameIdx, playerTop, entities.ToArray(), events.ToArray());
            Assert.Equal(10, sink.Hazards.ToArray().Count(h => h.ActionId == 49126u));
        }
        finally
        {
            TryDelete(tempDir);
        }
    }

    [Fact]
    public void ShinryuParadox_P2Towers49140_ExternalPlayersFillTowers_NoMandatoryGoalForD4()
    {
        using var loaded = LoadScript(out var tempDir);
        try
        {
            var script = Assert.IsAssignableFrom<MultiBossEncounterScript>(loaded.Script);
            var tracker = new EncounterWorldTracker();
            var frameIdx = 1UL;
            var playerPos = new Vector3(820f, -879f, -815f);
            var boss = MakeNpc(3001UL, 19858u, new Vector3(820f, -879f, -845f), isBoss: true);

            // Switch to P2 via MapEffect.
            Step(script, tracker, 200_000L, ref frameIdx, playerPos, [boss], mapEffects: [(0x00, 0x02000100u)]);

            var towerPos = new Vector3(828.98f, -879f, -835.02f);
            var extPlayer = MakeAlliancePlayer(268561257UL, towerPos);
            var towerHelper = MakeNpc(6001UL, 19861u, towerPos, isHostile: false, castId: 49140u, castRemMs: 8000L, castTotalMs: 8000L, castLoc: towerPos);

            var sink = Step(script, tracker, 229_458L, ref frameIdx, playerPos, [boss, extPlayer, towerHelper],
                [new CombatEvent(CombatEventKind.CastStarted, 6001UL, 49140u, 229_458L, 1, 1UL) { EffectPositionYalms = towerPos }]);

            Assert.False(sink.HasGoal);
            Assert.Empty(sink.SlotAssignments.ToArray());
        }
        finally
        {
            TryDelete(tempDir);
        }
    }
}
