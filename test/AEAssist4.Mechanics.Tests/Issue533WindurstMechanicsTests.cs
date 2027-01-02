using System.Numerics;
using AEAssist4.Mechanics;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests.Mechanics;

/// <summary>
/// Issue #533 pure-library tests for 24-man alliance tower occupancy (external alliance players).
/// </summary>
public sealed class Issue533WindurstMechanicsTests
{
    private sealed class TestModule : EncounterModule
    {
        public TestModule() : base(ArenaBoundsSpec.Circle(new Vector2(820f, -845f), 30f)) { }
    }

    private sealed class RecordingSink : IMechanicSink
    {
        public List<SlotAssignmentSpec> Assignments { get; } = [];
        public List<GoalHintSpec> Goals { get; } = [];
        public void SubmitHazard(in HazardSpec hazard) { }
        public void SetArenaBounds(in ArenaBoundsSpec bounds) { }
        public void SubmitGoal(in GoalHintSpec goal) => Goals.Add(goal);
        public void SubmitSlotAssignment(in SlotAssignmentSpec assignment) => Assignments.Add(assignment);
        public void SubmitCoupledBand(in CoupledBandSpec band) { }
        public void SubmitTemporalAnchor(in TemporalAnchorSpec anchor) { }
        public void SubmitCloneProjection(in CloneProjectionSpec clone) { }
        public void SubmitDebuffWave(in DebuffWaveSpec wave) { }
        public void SubmitTrailingWave(in TrailingWaveSpec wave) { }
        public void SubmitKinematicsOverride(in KinematicsSpec kinematics) { }
        public void SubmitSprintWindow(in SprintWindowSpec sprintWindow) { }
        public void SubmitPriorityTarget(in PriorityTargetSpec priorityTarget) { }
        public void SubmitRadarMarker(in RadarMarkerSpec marker) { }
        public void SubmitCombatHint(in CombatHintSpec hint) { }
        public void SetBranchState(byte activeBranchMask, bool hasResolvedBranch, byte resolvedBranchId) { }
    }

    [Fact]
    public void Towers_AllianceRaidExternalPlayerSoakingSingleTower_SkipsFilledTower()
    {
        var module = new TestModule();
        var towers = new Towers(module, 49140u, defaultRadiusYalms: 2f, defaultMinSoakers: 1, defaultMaxSoakers: 1, forbiddenStatusId: 2852u);
        var t1Pos = new Vector2(829f, -835f);
        var t2Pos = new Vector2(811f, -835f);
        towers.AddTower(new TowerSpec { SourceEntityId = 1001UL, PosXZ = t1Pos, RadiusYalms = 2f, MinSoakers = 1, MaxSoakers = 1, ResolveAtSec = 10f });
        towers.AddTower(new TowerSpec { SourceEntityId = 1002UL, PosXZ = t2Pos, RadiusYalms = 2f, MinSoakers = 1, MaxSoakers = 1, ResolveAtSec = 10f });

        var self = new EncounterActor { EntityId = 1UL, PositionYalms = new Vector3(820f, -879f, -815f), IsPlayer = true, IsLocalPlayer = true, PartySlot = 0 };
        var extSameFloor = new EncounterActor { EntityId = 2001UL, PositionYalms = new Vector3(829f, -879f, -835f), IsPlayer = true, IsLocalPlayer = false, PartySlot = -1 };
        var extOtherFloor = new EncounterActor { EntityId = 2002UL, PositionYalms = new Vector3(811f, -900f, -835f), IsPlayer = true, IsLocalPlayer = false, PartySlot = -1 };
        var party = new[] { self };
        var actors = new[] { self, extSameFloor, extOtherFloor };

        var world = new EncounterWorldView
        {
            NowSec = 2f,
            Player = self,
            PlayerSlot = 0,
            Party = party,
            Actors = actors
        };

        var sink = new RecordingSink();
        towers.Update(in world);
        towers.Emit(in world, sink);

        // t1 is filled by same-floor external player -> skipped; t2 has only other-floor player -> still requested.
        Assert.Empty(sink.Assignments);
        var goal = Assert.Single(sink.Goals);
        Assert.Equal(t2Pos, goal.TargetXZ);
    }

    [Fact]
    public void Towers_AllFilledByExternalPlayers_EmitsNoGoalOrAssignment()
    {
        var module = new TestModule();
        var towers = new Towers(module, 49140u, defaultRadiusYalms: 2f, defaultMinSoakers: 1, defaultMaxSoakers: 1, forbiddenStatusId: 2852u);
        var t1Pos = new Vector2(829f, -835f);
        towers.AddTower(new TowerSpec { SourceEntityId = 1001UL, PosXZ = t1Pos, RadiusYalms = 2f, MinSoakers = 1, MaxSoakers = 1, ResolveAtSec = 10f });

        var self = new EncounterActor { EntityId = 1UL, PositionYalms = new Vector3(820f, -879f, -815f), IsPlayer = true, IsLocalPlayer = true, PartySlot = 0 };
        var extPlayer = new EncounterActor { EntityId = 2001UL, PositionYalms = new Vector3(829f, -879f, -835f), IsPlayer = true, IsLocalPlayer = false, PartySlot = -1 };
        var party = new[] { self };
        var actors = new[] { self, extPlayer };
        var world = new EncounterWorldView { NowSec = 2f, Player = self, PlayerSlot = 0, Party = party, Actors = actors };

        var sink = new RecordingSink();
        towers.Update(in world);
        towers.Emit(in world, sink);

        Assert.Empty(sink.Goals);
        Assert.Empty(sink.Assignments);
    }

    [Fact]
    public void Towers_Standard8ManWithoutExternalPlayers_EmitsUnchanged()
    {
        var module = new TestModule();
        var towers = new Towers(module, 49140u, defaultRadiusYalms: 2f, defaultMinSoakers: 1, defaultMaxSoakers: 1);
        towers.AddTower(new TowerSpec { SourceEntityId = 1001UL, PosXZ = new Vector2(825f, -835f), RadiusYalms = 2f, MinSoakers = 1, MaxSoakers = 1, ResolveAtSec = 10f });
        towers.AddTower(new TowerSpec { SourceEntityId = 1002UL, PosXZ = new Vector2(815f, -835f), RadiusYalms = 2f, MinSoakers = 1, MaxSoakers = 1, ResolveAtSec = 10f });

        var self = new EncounterActor { EntityId = 1UL, PositionYalms = new Vector3(820f, -879f, -815f), IsPlayer = true, IsLocalPlayer = true, PartySlot = 0 };
        var ally = new EncounterActor { EntityId = 2UL, PositionYalms = new Vector3(825f, -879f, -835f), IsPlayer = true, IsLocalPlayer = false, PartySlot = 1 };
        var party = new[] { self, ally };
        var actors = new[] { self, ally };
        var world = new EncounterWorldView { NowSec = 2f, Player = self, PlayerSlot = 0, Party = party, Actors = actors };

        var sink = new RecordingSink();
        towers.Update(in world);
        towers.Emit(in world, sink);

        var assignment = Assert.Single(sink.Assignments);
        Assert.Equal((byte)2, assignment.SlotCount);
    }
}
