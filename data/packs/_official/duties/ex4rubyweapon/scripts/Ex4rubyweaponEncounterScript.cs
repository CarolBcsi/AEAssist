using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Mechanics;

namespace AEAssist4.DutyScripts.Ex4rubyweapon;

/// <summary>
/// Encounter script for Cinder Drift Extreme ('ex4rubyweapon', Territory 912, CFC 718).
/// Models Helicoclaw 9-step spiral arms (19155/19247 and 19716/19717), Ravensclaw curved ridges
/// from n4fe clw06/clw06_2 pcb geometry (19151 Liquefaction and 19152 Undermine), and exact 6y
/// Ruby Orb (19146/19147/11599) lifecycle with immediate detonation cleanup.
/// </summary>
public sealed class Ex4rubyweaponEncounterScript : EcsEncounterModule
{
    public const string Key = "ex4rubyweapon";
    public const uint MapTerritoryId = 912u;

    private const uint AidFlexiclawShell = 19090u;
    private const uint AidCutAndRunShell = 19096u;
    private const uint AidHelicoclawShell = 19097u;
    private const uint AidOrbDropShell = 19145u;
    private const uint AidOrbDrop = 19146u;
    private const uint AidOrbExplode = 19147u;
    private const uint AidRavensclawCast = 19148u;
    private const uint AidBurstLarge = 19149u;
    private const uint AidBurstSmall = 19150u;
    private const uint AidLiquefaction = 19151u;
    private const uint AidUndermine = 19152u;
    private const uint AidMagitekBitShell = 19153u;
    private const uint AidMagitekRay = 19154u;
    private const uint AidSpiralW1First = 19155u;
    private const uint AidSpiralW1Follow = 19247u;
    private const uint AidSpiralW2First = 19716u;
    private const uint AidSpiralW2Follow = 19717u;
    private const uint OidRubyOrb = 11599u;
    private const uint HmOrbTarget = 201u;

    public override string DutyKey => Key;
    public override uint TerritoryId => MapTerritoryId;

    public Ex4rubyweaponEncounterScript()
        : base(ArenaBoundsSpec.Circle(new Vector2(100f, 100f), 20f))
    {
        RegisterComponents();
    }

    protected override void BuildBlueprint(DutyEcsBuilder b)
    {
        // Source: Shadowbringers/Extreme/Ex4RubyWeapon/Ex4RubyWeapon.cs + Lumina/pcb verification
        b.BaseArena(ArenaBoundsSpec.Circle(new Vector2(100f, 100f), 20f));
        b.Oid(0x2CE2u, 10, isBoss: true);

        // Explicit Lumina cast durations (19155/19716 are owned by HelicoclawSpiralComponent).
        b.SimpleAoe(19186u, HazardShape.Circle, 6f, 0f, 0f, AoeOriginSource.CastLocation, isCharge: false, defaultDurationSec: 3.0f);
        b.SimpleAoe(20144u, HazardShape.Donut, 22f, 5f, 0f, AoeOriginSource.CastLocation, isCharge: false, defaultDurationSec: 4.0f);
        b.SimpleAoe(20145u, HazardShape.Circle, 9f, 0f, 0f, AoeOriginSource.CastLocation, isCharge: false, defaultDurationSec: 4.0f);
        b.SimpleAoe(19209u, HazardShape.Donut, 40f, 8.5f, 0f, AoeOriginSource.CastLocation, isCharge: false, defaultDurationSec: 5.0f);
        b.SimpleAoe(AidMagitekRay, HazardShape.Rect, 45f, 1f, 0f, AoeOriginSource.CastLocation, isCharge: false, defaultDurationSec: 3.0f);
        b.SimpleAoe(AidBurstSmall, HazardShape.Circle, 6f, 0f, 0f, AoeOriginSource.CastLocation, isCharge: false, defaultDurationSec: 0.5f);
        b.SimpleAoe(AidBurstLarge, HazardShape.Circle, 8f, 0f, 0f, AoeOriginSource.CastLocation, isCharge: false, defaultDurationSec: 0.5f);
        b.SimpleAoe(AidRavensclawCast, HazardShape.Circle, 8f, 0f, 0f, AoeOriginSource.CastLocation, isCharge: false, defaultDurationSec: 7.0f);
        b.SimpleAoe(19202u, HazardShape.Rect, 40f, 8.5f, 0f, AoeOriginSource.CastLocation, isCharge: false, defaultDurationSec: 5.0f);

        b.CombatHint(CombatHintKind.Mitigation, actionId: 19192u, statusId: 0u, severity: 3, hintCode: "mitigation");
        b.CombatHint(CombatHintKind.Mitigation, actionId: 19121u, statusId: 0u, severity: 3, hintCode: "mitigation");
        b.CombatHint(CombatHintKind.Mitigation, actionId: 19185u, statusId: 0u, severity: 3, hintCode: "mitigation");
        b.CombatHint(CombatHintKind.Mitigation, actionId: 19156u, statusId: 0u, severity: 3, hintCode: "mitigation");
        b.CombatHint(CombatHintKind.Mitigation, actionId: 19205u, statusId: 0u, severity: 3, hintCode: "mitigation");
        b.CombatHint(CombatHintKind.Mitigation, actionId: AidUndermine, statusId: 0u, severity: 3, hintCode: "mitigation");
        b.CombatHint(CombatHintKind.Mitigation, actionId: AidLiquefaction, statusId: 0u, severity: 3, hintCode: "mitigation");
        b.CombatHint(CombatHintKind.TankBuster, actionId: 19199u, statusId: 0u, severity: 4, hintCode: "tankbuster");
        b.CombatHint(CombatHintKind.TankBuster, actionId: 19203u, statusId: 0u, severity: 4, hintCode: "tankbuster");
        b.CombatHint(CombatHintKind.Mitigation, actionId: 19245u, statusId: 0u, severity: 3, hintCode: "mitigation");
        b.CombatHint(CombatHintKind.Raidwide, actionId: 19134u, statusId: 0u, severity: 3, hintCode: "raidwide");
        b.CombatHint(CombatHintKind.Raidwide, actionId: 19201u, statusId: 0u, severity: 3, hintCode: "raidwide");
        b.CombatHint(CombatHintKind.Raidwide, actionId: 19204u, statusId: 0u, severity: 3, hintCode: "raidwide");
        b.CombatHint(CombatHintKind.Raidwide, actionId: 19196u, statusId: 0u, severity: 3, hintCode: "raidwide");
    }

    protected override void OnInitializeComponents()
    {
        base.OnInitializeComponents();
        RegisterComponents();
    }

    private void RegisterComponents()
    {
        ActivatePersistentComponent(new Ex4OwnershipComponent(this));
        ActivatePersistentComponent(new HelicoclawSpiralComponent(this));
        ActivatePersistentComponent(new RavensclawGroundAndOrbsComponent(this));
        ActivatePersistentComponent(new KnockbackComponent(this, 19182u, 10f, isRadial: true, ignoreImmunity: false, isDrawIn: false));
        ActivatePersistentComponent(new Gaze(this, 19198u, invertLookAt: false));
        ActivatePersistentComponent(new SpreadFromIconComponent(this, 224u, 4f, durationSec: 4.1f, clearActionId: 20072u));
        ActivatePersistentComponent(new StackWithCastComponent(this, 19160u, 6f, isDonutStack: false, donutInnerRadiusYalms: 0f));
        ActivatePersistentComponent(new SpreadFromCastComponent(this, 19158u, 6f));
    }

    private sealed class Ex4OwnershipComponent : EncounterComponent
    {
        public Ex4OwnershipComponent(EncounterModule module) : base(module) { }

        public override ComponentLifetime Lifetime => ComponentLifetime.ModulePersistent;

        public override void RegisterOwnedIds(IMechanicSink sink)
        {
            sink.RegisterOwnedActionId(AidFlexiclawShell);
            sink.RegisterOwnedActionId(AidCutAndRunShell);
            sink.RegisterOwnedActionId(AidHelicoclawShell);
            sink.RegisterOwnedActionId(AidOrbDropShell);
            sink.RegisterOwnedActionId(AidMagitekBitShell);
        }
    }

    /// <summary>
    /// Tracks Helicoclaw 3-arm 9-step clockwise spirals (Step 0 cast + 8 instant follow-up explosions).
    /// </summary>
    private sealed class HelicoclawSpiralComponent : EncounterComponent
    {
        private const int MaxWaves = 4;
        private const int StepCount = 9;
        private const int ArmCount = 3;
        private const float CircleRadius = 6.0f;
        private const float DegToRad = MathF.PI / 180f;
        private const float SnapshotLeadSec = 0.35f;
        private const float TailHoldSec = 0.15f;
        private static readonly Vector2 ArenaCenter = new(100f, 100f);

        private static readonly float[] StepDt = [0.00f, 0.37f, 0.74f, 1.11f, 1.48f, 1.85f, 2.22f, 2.59f, 2.96f];
        private static readonly float[] StepRadius = [2.28f, 7.42f, 11.45f, 15.87f, 18.11f, 18.87f, 19.45f, 19.88f, 20.00f];
        private static readonly float[] StepAngleDeg = [0.0f, -15.6f, -36.9f, -68.4f, -96.3f, -118.1f, -139.2f, -159.7f, -180.0f];
        private static readonly float[] ArmOffsetsDeg = [0.0f, 120.0f, -120.0f];

        private struct SpiralWave
        {
            public bool Active;
            public uint FirstActionId;
            public uint FollowActionId;
            public float BaseRotRad;
            public float Step0HitSec;
            public int NextStep;
            public float LastAdvanceSec;
            public ulong WaveSeq;
        }

        private readonly SpiralWave[] _waves = new SpiralWave[MaxWaves];
        private ulong _seq;

        public HelicoclawSpiralComponent(EncounterModule module) : base(module) { }

        public override ComponentLifetime Lifetime => ComponentLifetime.ModulePersistent;

        public override void Reset()
        {
            Array.Clear(_waves, 0, _waves.Length);
            _seq = 0UL;
        }

        public override void RegisterOwnedIds(IMechanicSink sink)
        {
            sink.RegisterOwnedActionId(AidSpiralW1First);
            sink.RegisterOwnedActionId(AidSpiralW1Follow);
            sink.RegisterOwnedActionId(AidSpiralW2First);
            sink.RegisterOwnedActionId(AidSpiralW2Follow);
        }

        public override void OnCastStarted(in EncounterActor caster, in ActorCastInfo cast, float nowSec)
        {
            uint followAid;
            if (cast.ActionId == AidSpiralW1First)
                followAid = AidSpiralW1Follow;
            else if (cast.ActionId == AidSpiralW2First)
                followAid = AidSpiralW2Follow;
            else
                return;

            var hitSec = cast.EndSec > nowSec ? cast.EndSec : nowSec + 6.4f;
            var baseRot = ResolveBaseRotation(cast.ActionId, cast.RotationRad, cast.HasLocation ? cast.LocationXZ : caster.PosXZ);

            // Deduplicate the 3 helper casts that launch the same spiral wave simultaneously.
            for (var i = 0; i < _waves.Length; i++)
            {
                if (_waves[i].Active
                    && _waves[i].FirstActionId == cast.ActionId
                    && MathF.Abs(_waves[i].Step0HitSec - hitSec) <= 0.6f)
                {
                    return;
                }
            }

            var slot = -1;
            for (var i = 0; i < _waves.Length; i++)
            {
                if (!_waves[i].Active)
                {
                    slot = i;
                    break;
                }
            }
            if (slot < 0)
                return;

            _waves[slot] = new SpiralWave
            {
                Active = true,
                FirstActionId = cast.ActionId,
                FollowActionId = followAid,
                BaseRotRad = baseRot,
                Step0HitSec = hitSec,
                NextStep = 0,
                LastAdvanceSec = -100f,
                WaveSeq = ++_seq
            };
        }

        public override void OnEventCast(in EncounterActor caster, in ActorCastInfo cast, float nowSec)
        {
            var id = cast.ActionId;
            if (id is not (AidSpiralW1First or AidSpiralW1Follow or AidSpiralW2First or AidSpiralW2Follow))
                return;

            var isFirst = id is AidSpiralW1First or AidSpiralW2First;
            var bestIdx = -1;
            var bestErr = float.MaxValue;
            for (var i = 0; i < _waves.Length; i++)
            {
                ref readonly var w = ref _waves[i];
                if (!w.Active)
                    continue;
                if (isFirst ? w.FirstActionId != id : w.FollowActionId != id)
                    continue;
                var expected = w.Step0HitSec + StepDt[Math.Min(w.NextStep, StepCount - 1)];
                var err = MathF.Abs(nowSec - expected);
                if (err < bestErr)
                {
                    bestErr = err;
                    bestIdx = i;
                }
            }

            if (bestIdx < 0)
                return;

            ref var wave = ref _waves[bestIdx];
            if (nowSec - wave.LastAdvanceSec < 0.15f)
                return;

            var resolvedStep = wave.NextStep;
            wave.Step0HitSec = nowSec - StepDt[Math.Min(resolvedStep, StepCount - 1)];
            wave.LastAdvanceSec = nowSec;
            wave.NextStep = resolvedStep + 1;
            if (wave.NextStep >= StepCount)
                wave = default;
        }

        public override void Update(in EncounterWorldView world)
        {
            var now = world.NowSec;
            for (var i = 0; i < _waves.Length; i++)
            {
                if (_waves[i].Active && now > _waves[i].Step0HitSec + StepDt[StepCount - 1] + 0.65f)
                    _waves[i] = default;
            }
        }

        public override void Emit(in EncounterWorldView world, IMechanicSink sink)
        {
            var now = world.NowSec;
            for (var i = 0; i < _waves.Length; i++)
            {
                ref readonly var w = ref _waves[i];
                if (!w.Active)
                    continue;

                for (var step = w.NextStep; step < StepCount; step++)
                {
                    var hitAt = w.Step0HitSec + StepDt[step];
                    if (hitAt + TailHoldSec < now)
                        continue;

                    var startSec = MathF.Max(now, hitAt - SnapshotLeadSec);
                    var endSec = hitAt + TailHoldSec;
                    var actionId = step == 0 ? w.FirstActionId : w.FollowActionId;
                    var r = StepRadius[step];
                    var baseAngDeg = StepAngleDeg[step];
                    var stepKey = (w.WaveSeq * 64UL) + (ulong)(step * ArmCount);

                    for (var arm = 0; arm < ArmCount; arm++)
                    {
                        var rad = ((baseAngDeg + ArmOffsetsDeg[arm]) * DegToRad) + w.BaseRotRad;
                        var center = new Vector2(
                            ArenaCenter.X + (r * MathF.Sin(rad)),
                            ArenaCenter.Y + (r * MathF.Cos(rad)));
                        var id = HazardSpec.InstanceId(actionId, stepKey + (ulong)arm);
                        var spec = HazardSpec.Circle(
                            center,
                            CircleRadius,
                            startSec,
                            endSec,
                            id: id,
                            dangerWeight: step == 0 ? 4.0f : 3.5f,
                            actionId: actionId) with
                        {
                            IsTrailingWave = step > 0
                        };
                        sink.SubmitHazard(in spec);
                    }
                }
            }
        }

        private static float ResolveBaseRotation(uint firstAid, float castRotRad, Vector2 locXZ)
        {
            if (MathF.Abs(castRotRad) > 0.05f)
                return castRotRad;
            if (firstAid == AidSpiralW2First)
            {
                var d = locXZ - ArenaCenter;
                if (d.LengthSquared() > 1f)
                {
                    var ang = MathF.Atan2(d.X, d.Y);
                    var snap = MathF.Round(ang / (MathF.PI * 0.25f)) * (MathF.PI * 0.25f);
                    return snap;
                }
                return MathF.PI * 0.25f;
            }
            return 0f;
        }
    }

    /// <summary>
    /// Models n4fe clw06/clw06_2 curved ridges (from ck211..ck331.pcb) for Liquefaction (19151)
    /// and Undermine (19152), plus exact 6.0y Ruby Orb (19146/19147/11599) tracking.
    /// </summary>
    private sealed class RavensclawGroundAndOrbsComponent : EncounterComponent
    {
        private const int MaxOrbs = 16;
        private const float OrbRadius = 6.0f;
        private const float OrbSafeClearance = 6.6f;
        private const float OrbLifetimeSec = 3.2f;
        private const float OrbSnapshotLeadSec = 0.35f;
        private const float LiquefactionDurationSec = 25.0f;
        private const float RidgeSafeDiskRadius = 0.55f;
        private const uint HazardIdLiquefactionSafe = 0x74191510u;
        private const uint HazardIdUndermineLong = 0x74191521u;
        private const uint HazardIdUndermineShort = 0x74191522u;
        private const uint HazardIdUndermineCenter = 0x74191523u;
        private static readonly Vector2 ArenaCenter = new(100f, 100f);

        // 15 exact south-arm ridge spine offsets (lat, rad) from n4fe_a0_ck211..ck331.pcb.
        private static readonly Vector2[] SouthArmSpine =
        [
            new(0.00f, 0.00f),
            new(-0.01f, 2.12f),
            new(-0.01f, 3.78f),
            new(0.12f, 5.52f),
            new(0.71f, 7.02f),
            new(0.78f, 8.30f),
            new(-0.27f, 9.33f),
            new(-0.81f, 9.96f),
            new(-1.15f, 10.70f),
            new(-1.14f, 11.48f),
            new(-0.72f, 12.03f),
            new(-0.03f, 13.55f),
            new(1.25f, 14.56f),
            new(1.63f, 16.16f),
            new(0.63f, 17.44f)
        ];

        private static readonly Vector2[] CardinalRidgeOffsets = BuildRidgeOffsets(rotate45: false);
        private static readonly Vector2[] IntercardinalRidgeOffsets = BuildRidgeOffsets(rotate45: true);

        private struct OrbEntry
        {
            public bool Active;
            public ulong EntityId;
            public Vector2 PosXZ;
            public float EndSec;
            public uint HazardId;
        }

        private readonly OrbEntry[] _orbs = new OrbEntry[MaxOrbs];
        private ulong _orbSeq;

        private bool _hasRidgeOrientation;
        private bool _isIntercardinal;
        private bool _liquefactionActive;
        private float _liquefactionEndSec;
        private int _lockedRidgeIdx = -1;
        private bool _undermineActive;
        private float _undermineStartSec;
        private float _undermineEndSec;

        public RavensclawGroundAndOrbsComponent(EncounterModule module) : base(module) { }

        public override ComponentLifetime Lifetime => ComponentLifetime.ModulePersistent;

        public override void Reset()
        {
            Array.Clear(_orbs, 0, _orbs.Length);
            _orbSeq = 0UL;
            _hasRidgeOrientation = false;
            _isIntercardinal = false;
            _liquefactionActive = false;
            _liquefactionEndSec = 0f;
            _lockedRidgeIdx = -1;
            _undermineActive = false;
            _undermineStartSec = 0f;
            _undermineEndSec = 0f;
        }

        public override void RegisterOwnedIds(IMechanicSink sink)
        {
            sink.RegisterOwnedActionId(AidOrbDrop);
            sink.RegisterOwnedActionId(AidOrbExplode);
            sink.RegisterOwnedActionId(AidLiquefaction);
            sink.RegisterOwnedActionId(AidUndermine);
            sink.RegisterOwnedHeadmarkerId(HmOrbTarget);
        }

        public override void OnMapEffect(in MapEffectEvent mapEffect)
        {
            if (mapEffect.Index != 9)
                return;
            if (mapEffect.State == 0x00020001u)
            {
                _liquefactionActive = true;
                _liquefactionEndSec = MathF.Max(_liquefactionEndSec, mapEffect.ObservedAtSec + 18.0f);
            }
            else if (mapEffect.State is 0x00080004u or 0x00040004u)
            {
                _liquefactionActive = false;
                _lockedRidgeIdx = -1;
            }
        }

        public override void OnActorCreated(in EncounterActor actor, float nowSec)
        {
            if (actor.DataId != OidRubyOrb)
                return;
            UpsertOrb(actor.EntityId, actor.PosXZ, nowSec);
        }

        public override void OnActorDestroyed(in EncounterActor actor, float nowSec)
        {
            if (actor.DataId != OidRubyOrb && actor.EntityId == 0UL)
                return;
            RemoveOrb(actor.EntityId, actor.PosXZ, matchPos: actor.DataId == OidRubyOrb);
        }

        public override void OnCastStarted(in EncounterActor caster, in ActorCastInfo cast, float nowSec)
        {
            var id = cast.ActionId;
            if (id == AidBurstLarge)
            {
                var pos = cast.HasLocation ? cast.LocationXZ : caster.PosXZ;
                var d = pos - ArenaCenter;
                if (d.LengthSquared() > 16f)
                {
                    var ang = MathF.Atan2(d.X, d.Y);
                    _isIntercardinal = MathF.Abs(MathF.Sin(2f * ang)) >= 0.5f;
                    _hasRidgeOrientation = true;
                }
                return;
            }

            if (id == AidLiquefaction)
            {
                _liquefactionActive = true;
                _liquefactionEndSec = nowSec + LiquefactionDurationSec;
                _lockedRidgeIdx = -1;
                return;
            }

            if (id == AidUndermine)
            {
                _undermineActive = true;
                _undermineEndSec = cast.EndSec > nowSec ? cast.EndSec : nowSec + 4.0f;
                _undermineStartSec = MathF.Max(nowSec, _undermineEndSec - 0.35f);
                return;
            }

            if (id == AidCutAndRunShell)
            {
                _liquefactionActive = false;
                _lockedRidgeIdx = -1;
                _undermineActive = false;
            }
        }

        public override void OnCastFinished(in EncounterActor caster, in ActorCastInfo cast, float nowSec)
        {
            if (cast.ActionId == AidUndermine)
                _undermineActive = false;
            else if (cast.ActionId == AidOrbExplode)
                RemoveOrb(caster.EntityId, cast.HasLocation ? cast.LocationXZ : caster.PosXZ, matchPos: true);
        }

        public override void OnCastCancelled(in EncounterActor caster, in ActorCastInfo cast, float nowSec)
        {
            if (cast.ActionId == AidUndermine)
                _undermineActive = false;
        }

        public override void OnEventCast(in EncounterActor caster, in ActorCastInfo cast, float nowSec)
        {
            var id = cast.ActionId;
            if (id == AidOrbDrop)
            {
                var pos = cast.HasLocation ? cast.LocationXZ : caster.PosXZ;
                UpsertOrb(0UL, pos, nowSec);
                return;
            }

            if (id == AidOrbExplode)
            {
                var pos = cast.HasLocation ? cast.LocationXZ : caster.PosXZ;
                RemoveOrb(caster.EntityId, pos, matchPos: true);
                return;
            }

            if (id == AidCutAndRunShell)
            {
                _liquefactionActive = false;
                _lockedRidgeIdx = -1;
                _undermineActive = false;
            }
        }

        public override void Update(in EncounterWorldView world)
        {
            var now = world.NowSec;
            for (var i = 0; i < _orbs.Length; i++)
            {
                if (_orbs[i].Active && now > _orbs[i].EndSec + 0.5f)
                    _orbs[i] = default;
            }

            if (_liquefactionActive && now >= _liquefactionEndSec)
            {
                _liquefactionActive = false;
                _lockedRidgeIdx = -1;
            }

            if (_undermineActive && now > _undermineEndSec + 0.5f)
                _undermineActive = false;
        }

        public override void Emit(in EncounterWorldView world, IMechanicSink sink)
        {
            var now = world.NowSec;
            var bossId = world.HasPrimaryBoss ? world.PrimaryBoss.EntityId : 0UL;

            for (var i = 0; i < _orbs.Length; i++)
            {
                ref readonly var orb = ref _orbs[i];
                if (!orb.Active)
                    continue;
                var endSec = MathF.Max(now + 0.2f, orb.EndSec);
                var startSec = MathF.Max(now, endSec - OrbSnapshotLeadSec);
                sink.SubmitHazard(HazardSpec.Circle(
                    orb.PosXZ,
                    OrbRadius,
                    startSec,
                    endSec,
                    id: orb.HazardId,
                    dangerWeight: 4.5f,
                    actionId: AidOrbExplode));
            }

            if (_liquefactionActive && _hasRidgeOrientation)
            {
                var offsets = _isIntercardinal ? IntercardinalRidgeOffsets : CardinalRidgeOffsets;
                var idx = SelectSafeRidgeIndex(offsets, world.Player.PosXZ);
                if (idx >= 0)
                {
                    var targetPt = ArenaCenter + offsets[idx];
                    var safeDisk = HazardSpec.Circle(
                        targetPt,
                        RidgeSafeDiskRadius,
                        now,
                        MathF.Max(now + 0.5f, _liquefactionEndSec),
                        HazardCertainty.DeterministicStatic,
                        bossId,
                        HazardIdLiquefactionSafe,
                        dangerWeight: 5.0f,
                        actionId: AidLiquefaction) with
                    {
                        IsInvertedSafeZone = true,
                        IsContinuousAvoidance = true
                    };
                    sink.SubmitHazard(in safeDisk);
                }
            }

            if (_undermineActive && _hasRidgeOrientation)
            {
                var rot = _isIntercardinal ? MathF.PI * 0.25f : 0f;
                var startSec = MathF.Max(now, _undermineEndSec - 0.35f);
                sink.SubmitHazard(HazardSpec.Cross(
                    ArenaCenter, rot, 19.5f, 2.4f, startSec, _undermineEndSec,
                    id: HazardIdUndermineLong, dangerWeight: 4.0f, actionId: AidUndermine));
                sink.SubmitHazard(HazardSpec.Cross(
                    ArenaCenter, rot + (MathF.PI * 0.25f), 11.5f, 2.0f, startSec, _undermineEndSec,
                    id: HazardIdUndermineShort, dangerWeight: 4.0f, actionId: AidUndermine));
                sink.SubmitHazard(HazardSpec.Circle(
                    ArenaCenter, 4.5f, startSec, _undermineEndSec,
                    id: HazardIdUndermineCenter, dangerWeight: 4.0f, actionId: AidUndermine));
            }
        }

        private int SelectSafeRidgeIndex(Vector2[] offsets, Vector2 playerPos)
        {
            if (_lockedRidgeIdx >= 0 && _lockedRidgeIdx < offsets.Length)
            {
                var lockedPt = ArenaCenter + offsets[_lockedRidgeIdx];
                if (IsClearOfAllOrbs(lockedPt, OrbSafeClearance))
                    return _lockedRidgeIdx;
            }

            var bestIdx = -1;
            var bestScore = float.MaxValue;
            var fallbackIdx = -1;
            var fallbackMinOrbDistSq = -1f;

            for (var i = 0; i < offsets.Length; i++)
            {
                var pt = ArenaCenter + offsets[i];
                var minOrbSq = GetMinOrbDistanceSq(pt);
                if (minOrbSq > fallbackMinOrbDistSq)
                {
                    fallbackMinOrbDistSq = minOrbSq;
                    fallbackIdx = i;
                }
                if (minOrbSq < OrbSafeClearance * OrbSafeClearance)
                    continue;

                var distToPlayer = Vector2.Distance(playerPos, pt);
                var distToCenter = offsets[i].Length();
                var score = distToPlayer + (distToCenter > 11.2f ? (distToCenter - 11.2f) * 1.5f : 0f);
                if (score < bestScore)
                {
                    bestScore = score;
                    bestIdx = i;
                }
            }

            _lockedRidgeIdx = bestIdx >= 0 ? bestIdx : fallbackIdx;
            return _lockedRidgeIdx;
        }

        private bool IsClearOfAllOrbs(Vector2 pt, float clearance)
        {
            var clearanceSq = clearance * clearance;
            for (var i = 0; i < _orbs.Length; i++)
            {
                if (_orbs[i].Active && Vector2.DistanceSquared(pt, _orbs[i].PosXZ) < clearanceSq)
                    return false;
            }
            return true;
        }

        private float GetMinOrbDistanceSq(Vector2 pt)
        {
            var minSq = float.PositiveInfinity;
            for (var i = 0; i < _orbs.Length; i++)
            {
                if (!_orbs[i].Active)
                    continue;
                var dSq = Vector2.DistanceSquared(pt, _orbs[i].PosXZ);
                if (dSq < minSq)
                    minSq = dSq;
            }
            return minSq;
        }

        private void UpsertOrb(ulong entityId, Vector2 posXZ, float nowSec)
        {
            for (var i = 0; i < _orbs.Length; i++)
            {
                if (!_orbs[i].Active)
                    continue;
                var sameEntity = entityId != 0UL && _orbs[i].EntityId == entityId;
                var closePos = Vector2.DistanceSquared(_orbs[i].PosXZ, posXZ) <= 2.25f;
                if (sameEntity || closePos)
                {
                    if (entityId != 0UL)
                        _orbs[i].EntityId = entityId;
                    _orbs[i].PosXZ = posXZ;
                    return;
                }
            }

            for (var i = 0; i < _orbs.Length; i++)
            {
                if (_orbs[i].Active)
                    continue;
                _orbs[i] = new OrbEntry
                {
                    Active = true,
                    EntityId = entityId,
                    PosXZ = posXZ,
                    EndSec = nowSec + OrbLifetimeSec,
                    HazardId = HazardSpec.InstanceId(AidOrbExplode, ++_orbSeq)
                };
                return;
            }
        }

        private void RemoveOrb(ulong entityId, Vector2 posXZ, bool matchPos)
        {
            for (var i = 0; i < _orbs.Length; i++)
            {
                if (!_orbs[i].Active)
                    continue;
                if ((entityId != 0UL && _orbs[i].EntityId == entityId)
                    || (matchPos && Vector2.DistanceSquared(_orbs[i].PosXZ, posXZ) <= 2.25f))
                {
                    _orbs[i] = default;
                }
            }
        }

        private static Vector2[] BuildRidgeOffsets(bool rotate45)
        {
            // 1 center + 4 arms * 14 non-zero points = 57 exact spine sample points.
            var pts = new Vector2[1 + (4 * (SouthArmSpine.Length - 1))];
            pts[0] = Vector2.Zero;
            var write = 1;
            var cos45 = MathF.Cos(MathF.PI * 0.25f);
            var sin45 = MathF.Sin(MathF.PI * 0.25f);

            for (var q = 0; q < 4; q++)
            {
                var qRad = q * MathF.PI * 0.5f;
                var cosQ = MathF.Cos(qRad);
                var sinQ = MathF.Sin(qRad);
                for (var s = 1; s < SouthArmSpine.Length; s++)
                {
                    var p = SouthArmSpine[s];
                    // Rotate south-arm offset by q*90 deg in FFXIV XZ plane.
                    var dx = (p.X * cosQ) + (p.Y * sinQ);
                    var dz = (-p.X * sinQ) + (p.Y * cosQ);
                    if (rotate45)
                    {
                        var rx = (dx * cos45) + (dz * sin45);
                        var rz = (-dx * sin45) + (dz * cos45);
                        dx = rx;
                        dz = rz;
                    }
                    pts[write++] = new Vector2(dx, dz);
                }
            }
            return pts;
        }
    }
}
