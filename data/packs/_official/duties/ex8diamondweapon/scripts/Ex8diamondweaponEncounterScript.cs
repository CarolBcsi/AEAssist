using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Mechanics;

namespace AEAssist4.DutyScripts.Ex8diamondweapon;

/// <summary>
/// Generated ECS encounter script from BossModReborn CFC 782 for duty 'ex8diamondweapon' (Territory 951).
/// Backfilled with full Ex8DiamondWeapon mechanics (AdamantPurge, ClawSwipe, HomingLaser, AetherialBullet,
/// AuriCyclone, AuriArtsZigZag, DiamondShrapnel, AdamantSphere, FloodRay, CodeChiXiStigma).
/// </summary>
public sealed class Ex8diamondweaponEncounterScript : EcsEncounterModule
{
    public const string Key = "ex8diamondweapon";
    public const uint MapTerritoryId = 951u;

    public override string DutyKey => Key;
    public override uint TerritoryId => MapTerritoryId;

    private static readonly ArenaBoundsSpec LeftDeck = ArenaBoundsSpec.Rect(new Vector2(80f, 100f), 10f, 20f);
    private static readonly ArenaBoundsSpec RightDeck = ArenaBoundsSpec.Rect(new Vector2(120f, 100f), 10f, 20f);
    private static readonly ArenaBoundsSpec BothShips = ArenaBoundsSpec.FromComplexPolygon(ComplexPolygonArena.Create(
    [
        [new Vector2(70f, 80f), new Vector2(90f, 80f), new Vector2(90f, 120f), new Vector2(70f, 120f)],
        [new Vector2(110f, 80f), new Vector2(130f, 80f), new Vector2(130f, 120f), new Vector2(110f, 120f)]
    ]));

    public Ex8diamondweaponEncounterScript()
        : base(BothShips)
    {
        RegisterComponents();
    }

    protected override void BuildBlueprint(DutyEcsBuilder b)
    {
        // Source: Shadowbringers/Extreme/Ex8DiamondWeapon/Ex8DiamondWeapon.cs
        // 2-deck arena (BothShips): LeftDeck (80,100) 10x20, RightDeck (120,100) 10x20
        b.BaseArena(BothShips);
        b.Oid(0x32DFu, 10, isBoss: true);

        // Existing verified SimpleAOEs and hints (24525/24526/24527/24921 are owned by AuriArtsComponent)
        b.SimpleAoe(24531u, HazardShape.Rect, 42f, 11f, 0f, AoeOriginSource.CastLocation, isCharge: false);
        b.CombatHint(CombatHintKind.Raidwide, actionId: 24508u, statusId: 0u, severity: 3, hintCode: "raidwide");
        b.CombatHint(CombatHintKind.Raidwide, actionId: 24487u, statusId: 0u, severity: 3, hintCode: "raidwide");

        // ClawSwipe rects (22x42 -> halfWidth 21)
        b.SimpleAoe(24514u, HazardShape.Rect, 22f, 21f, 0f, AoeOriginSource.CastLocation, isCharge: false);
        b.SimpleAoe(24515u, HazardShape.Rect, 22f, 21f, 0f, AoeOriginSource.CastLocation, isCharge: false);

        // AetherialBullet rects (40x5 -> halfWidth 2.5)
        b.SimpleAoe(24491u, HazardShape.Rect, 40f, 2.5f, 0f, AoeOriginSource.CastLocation, isCharge: false);

        // AdamantSphere tower bursts (3y circle) & fail (100y circle)
        b.SimpleAoe(24518u, HazardShape.Circle, 100f, 0f, 0f, AoeOriginSource.SourceActor, isCharge: false);

        // DiamondRain hit & FloodRay visual/enrage tells
        b.CombatHint(CombatHintKind.Raidwide, actionId: 24521u, statusId: 0u, severity: 3, hintCode: "diamond_rain");
        b.Action(24493u, 100); // CodeChiXiStigma
        b.Action(24486u, 101); // FloodRayVisual
        b.Action(24557u, 102); // FloodRayEnrageVisual
        b.Action(24558u, 103); // FloodRayEnrage
        b.Action(24900u, 104); // AdamantSphere
        b.Action(24489u, 105); // ArticulatedBits
        b.Action(24513u, 106); // ArticulatedBits2
        b.Action(24490u, 107); // FistVisual
        b.Action(24494u, 108); // RestoringArmor
        b.Action(24495u, 109); // AuriArtsZigZag2
        b.Action(24568u, 110); // AuriArtsZigZag
        b.Action(24498u, 111); // AuriArtsHang
        b.Action(24501u, 112); // AuriArtsSlam
        b.Action(24503u, 113); // AuriArtsVerticalCleave

        // FloodRay order headmarkers (icons 79..86) and AuriDoom TB headmarker (243)
        b.Icon(79u, 110);
        b.Icon(86u, 111);
        b.Icon(243u, 112);

        // SystemLock status (teleporter lockout, SID 2578)
        b.Status(2578u, 120);
    }

    protected override void OnInitializeComponents()
    {
        base.OnInitializeComponents();
        RegisterComponents();
    }

    private void RegisterComponents()
    {
        // Existing verified components
        ActivatePersistentComponent(new TeleportersComponent(this));
        ActivatePersistentComponent(new AuriArtsComponent(this));
        ActivatePersistentComponent(new KnockbackComponent(this, 24528u, 18f, isRadial: true, ignoreImmunity: false, isDrawIn: false));
        ActivatePersistentComponent(new BaitAwayComponent(this, HazardShape.Circle, 20f, 0f, actionId: 24522u, iconId: 0u, tetherId: 0u, isTankBuster: true));
        ActivatePersistentComponent(new BaitAwayComponent(this, HazardShape.Circle, 5f, 0f, actionId: 24509u, iconId: 0u, tetherId: 0u, isTankBuster: true));
        ActivatePersistentComponent(new LineStackComponent(this, 0u, 24481u, lengthYalms: 40f, halfWidthYalms: 3f, durationSec: 5.1f, castActionId: 0u));

        // HomingLaser spread (5y circle, AID 24516)
        ActivatePersistentComponent(new SpreadFromCastComponent(this, 24516u, 5f));

        // AdamantPurge platform claw telegraphs (22x42 -> halfWidth 21)
        ActivatePersistentComponent(new AdamantPurgeComponent(this));

        // AuriCyclone platform knockbacks (24529/24530, 25y radial, scoped to caster deck)
        ActivatePersistentComponent(new ScopedCycloneKnockbackComponent(this, 24529u, 25f));
        ActivatePersistentComponent(new ScopedCycloneKnockbackComponent(this, 24530u, 25f));

        // Fist platform tethers (57 same platform, 1 other platform)
        ActivatePersistentComponent(new TetherComponent(this, 57u, TetherMechanicKind.StretchTether, distanceYalms: 20f, durationSec: 8f));
        ActivatePersistentComponent(new TetherComponent(this, 1u, TetherMechanicKind.StretchTether, distanceYalms: 20f, durationSec: 8f));

        // DiamondShrapnel chasing AoE (8y circle, 1s interval, 5 hits, icon 197)
        ActivatePersistentComponent(new ChasingAoeComponent(this, 24523u, 24524u, 8f, intervalSec: 1f, numHits: 5, iconId: 197u));

        // AdamantSphere towers (3y circle, 1-man soak)
        ActivatePersistentComponent(new TowerComponent(this, 24517u, defaultRadiusYalms: 3f, defaultMinSoakers: 1, defaultMaxSoakers: 1));

        // FloodRay sequential cone bait (40y, 45-deg half-angle = 0.785 rad)
        ActivatePersistentComponent(new BaitAwayComponent(this, HazardShape.Cone, 40f, 0.785f, actionId: 24519u, iconId: 0u, tetherId: 0u, isTankBuster: false));
    }

    private sealed class AdamantPurgeComponent : EncounterComponent
    {
        private bool _active;
        private bool _rightSide;
        private float _startSec;
        private float _endSec;

        public AdamantPurgeComponent(EncounterModule module) : base(module) { }

        public override void Reset() => _active = false;

        public override void RegisterOwnedIds(IMechanicSink sink)
        {
            sink.RegisterOwnedActionId(24474u);
            sink.RegisterOwnedActionId(24475u);
            sink.RegisterOwnedActionId(24476u);
            sink.RegisterOwnedActionId(24477u);
            sink.RegisterOwnedActionId(24482u);
            sink.RegisterOwnedActionId(24483u);
            sink.RegisterOwnedActionId(24484u);
            sink.RegisterOwnedActionId(24485u);
        }

        public override void OnCastStarted(in EncounterActor caster, in ActorCastInfo cast, float nowSec)
        {
            var id = cast.ActionId;
            if (id is not (24474u or 24475u or 24476u or 24477u or 24482u or 24483u or 24484u or 24485u))
                return;
            _active = true;
            _rightSide = (id & 1u) == 0u;
            _endSec = cast.EndSec > nowSec ? cast.EndSec + 10.9f : nowSec + 14.9f;
            _startSec = MathF.Max(nowSec, _endSec - 0.35f);
        }

        public override void OnEventCast(in EncounterActor caster, in ActorCastInfo cast, float nowSec)
        {
            if (cast.ActionId is 24514u or 24515u)
                _active = false;
        }

        public override void Update(in EncounterWorldView world)
        {
            if (_active && world.NowSec > _endSec + 1.0f)
                _active = false;
        }

        public override void Emit(in EncounterWorldView world, IMechanicSink sink)
        {
            if (!_active)
                return;
            var origin = new Vector2(_rightSide ? 109f : 91f, 100f);
            var facing = _rightSide ? MathF.PI * 0.5f : -MathF.PI * 0.5f;
            var startSec = MathF.Max(world.NowSec, _endSec - 0.35f);
            sink.SubmitHazard(HazardSpec.Rect(origin, facing, 22f, 21f, startSec, _endSec, id: _rightSide ? 24474u : 24475u, actionId: _rightSide ? 24474u : 24475u));
        }
    }

    private sealed class ScopedCycloneKnockbackComponent : EncounterComponent
    {
        private readonly uint _actionId;
        private readonly float _distanceYalms;
        private bool _active;
        private ulong _casterId;
        private Vector2 _originXZ;
        private float _startSec;
        private float _endSec;

        public ScopedCycloneKnockbackComponent(EncounterModule module, uint actionId, float distanceYalms)
            : base(module)
        {
            _actionId = actionId;
            _distanceYalms = distanceYalms;
        }

        public override void Reset()
        {
            _active = false;
            _casterId = 0UL;
            _originXZ = Vector2.Zero;
            _startSec = 0f;
            _endSec = 0f;
        }

        public override void RegisterOwnedIds(IMechanicSink sink) => sink.RegisterOwnedActionId(_actionId);

        public override void OnCastStarted(in EncounterActor caster, in ActorCastInfo cast, float nowSec)
        {
            if (cast.ActionId != _actionId)
                return;
            _active = true;
            _casterId = caster.EntityId;
            _originXZ = cast.HasLocation ? cast.LocationXZ : caster.PosXZ;
            _startSec = nowSec;
            _endSec = cast.EndSec > nowSec ? cast.EndSec : nowSec + 5.9f;
        }

        public override void OnCastFinished(in EncounterActor caster, in ActorCastInfo cast, float nowSec)
        {
            if (cast.ActionId == _actionId && caster.EntityId == _casterId)
                _active = false;
        }

        public override void OnCastCancelled(in EncounterActor caster, in ActorCastInfo cast, float nowSec)
        {
            if (cast.ActionId == _actionId && caster.EntityId == _casterId)
                _active = false;
        }

        public override void OnActorDeath(in EncounterActor actor, float nowSec)
        {
            if (actor.EntityId == _casterId)
                _active = false;
        }

        public override void OnActorDestroyed(in EncounterActor actor, float nowSec)
        {
            if (actor.EntityId == _casterId)
                _active = false;
        }

        public override void Update(in EncounterWorldView world)
        {
            if (_active && world.NowSec > _endSec + 0.1f)
                _active = false;
        }

        public override void Emit(in EncounterWorldView world, IMechanicSink sink)
        {
            if (!_active)
                return;
            var leftDeck = _originXZ.X < 100f;
            var scope = HazardSpec.Rect(
                new Vector2(leftDeck ? 80f : 120f, 80f),
                0f,
                40f,
                10f,
                _startSec,
                _endSec,
                actionId: _actionId);
            sink.SubmitKinematicsOverride(new KinematicsSpec
            {
                Kind = KinematicsKind.Knockback,
                ActionId = _actionId,
                SourceEntityId = _casterId,
                OriginXZ = _originXZ,
                DistanceYalms = _distanceYalms,
                StartSec = _startSec,
                EndSec = _endSec,
                IsRadial = true,
                ImmuneCanNegate = true,
                TargetPartyMask = PartyBitMask.All8,
                ScopeShape = scope
            });
        }
    }

    private sealed class AuriArtsComponent : EncounterComponent
    {
        private const uint AidZigZagA = 24495u;
        private const uint AidZigZagB = 24568u;
        private const uint AidHang = 24498u;
        private const uint AidSlam = 24501u;
        private const uint AidVerticalCleave = 24503u;
        private const uint AidDashFirst = 24921u;
        private const uint AidDashRest = 24525u;
        private const uint AidHangLaser = 24526u;
        private const uint AidSlamCircle = 24527u;
        private const uint AidAuriDoomHm = 243u;
        private const float HalfWidth = 5f;
        private const float SlamRadius = 16f;
        private const float SlamKnockbackDist = 18f;

        private struct DashSeg
        {
            public Vector2 Start;
            public Vector2 End;
            public float Facing;
            public float Length;
            public float EndSec;
            public uint ActionId;
            public uint HazardId;
        }

        private readonly DashSeg[] _zigZag = new DashSeg[5];
        private int _zigCount;
        private ulong _zigBossId;
        private float _zigCastEndSec;
        private bool _zigOrientationLocked;

        private bool _hangActive;
        private ulong _hangBossId;
        private float _hangDeckCenterX;
        private float _hangCastEndSec;
        private bool _hangSideLocked;
        private bool _hangHitWest;
        private bool _hangRealCastActive;
        private Vector2 _hangRealOrigin;
        private float _hangRealFacing;
        private float _hangRealLen;
        private float _hangRealEndSec;

        private bool _slamDashActive;
        private Vector2 _slamDashStart;
        private float _slamDashFacing;
        private float _slamDashLen;
        private float _slamDashEndSec;

        private bool _slamCircleActive;
        private ulong _slamBossId;
        private Vector2 _slamCircleCenter;
        private float _slamCircleStartSec;
        private float _slamCircleEndSec;

        public AuriArtsComponent(EncounterModule module) : base(module) { }

        public override void Reset()
        {
            _zigCount = 0;
            _zigBossId = 0UL;
            _zigCastEndSec = 0f;
            _zigOrientationLocked = false;
            _hangActive = false;
            _hangBossId = 0UL;
            _hangSideLocked = false;
            _hangRealCastActive = false;
            _slamDashActive = false;
            _slamCircleActive = false;
            _slamBossId = 0UL;
        }

        public override void RegisterOwnedIds(IMechanicSink sink)
        {
            sink.RegisterOwnedActionId(AidZigZagA);
            sink.RegisterOwnedActionId(AidZigZagB);
            sink.RegisterOwnedActionId(AidHang);
            sink.RegisterOwnedActionId(AidSlam);
            sink.RegisterOwnedActionId(AidVerticalCleave);
            sink.RegisterOwnedActionId(AidDashFirst);
            sink.RegisterOwnedActionId(AidDashRest);
            sink.RegisterOwnedActionId(AidHangLaser);
            sink.RegisterOwnedActionId(AidSlamCircle);
            sink.RegisterOwnedHeadmarkerId(AidAuriDoomHm);
        }

        public override void OnCastStarted(in EncounterActor caster, in ActorCastInfo cast, float nowSec)
        {
            var id = cast.ActionId;
            if (id is AidZigZagA or AidZigZagB)
            {
                _zigBossId = caster.EntityId;
                _zigCastEndSec = cast.EndSec > nowSec ? cast.EndSec : nowSec + 7.0f;
                _zigOrientationLocked = false;
                BuildZigZagSegments(caster.PosXZ.X < 100f ? 80f : 120f, caster.FacingRad, _zigCastEndSec);
                return;
            }

            if (id == AidHang)
            {
                _hangActive = true;
                _hangBossId = caster.EntityId;
                _hangDeckCenterX = caster.PosXZ.X < 100f ? 80f : 120f;
                _hangCastEndSec = cast.EndSec > nowSec ? cast.EndSec : nowSec + 2.0f;
                _hangSideLocked = false;
                _hangRealCastActive = false;
                TryLockHangSide(caster.FacingRad);
                return;
            }

            if (id == AidHangLaser)
            {
                _hangActive = true;
                _hangRealCastActive = true;
                _hangRealOrigin = cast.HasLocation ? cast.LocationXZ : caster.PosXZ;
                _hangRealFacing = float.IsFinite(cast.RotationRad) ? cast.RotationRad : caster.FacingRad;
                _hangRealLen = 50f;
                _hangRealEndSec = cast.EndSec > nowSec ? cast.EndSec : nowSec + 0.5f;
                return;
            }

            if (id == AidSlam)
            {
                var cx = caster.PosXZ.X < 100f ? 80f : 120f;
                var startFromSouth = caster.PosXZ.Y > 100f;
                var startZ = startFromSouth ? 128f : 72f;
                var dirZ = startFromSouth ? -1f : 1f;
                var castEnd = cast.EndSec > nowSec ? cast.EndSec : nowSec + 4.9f;

                _slamDashActive = true;
                _slamDashStart = new Vector2(cx, startZ);
                _slamDashFacing = startFromSouth ? MathF.PI : 0f;
                _slamDashLen = 56f;
                _slamDashEndSec = castEnd + 0.8f;

                _slamCircleActive = true;
                _slamBossId = caster.EntityId;
                _slamCircleCenter = new Vector2(cx, startZ + (dirZ * SlamRadius));
                _slamCircleStartSec = nowSec;
                _slamCircleEndSec = castEnd + 1.8f;
                return;
            }

            if (id == AidSlamCircle)
            {
                _slamCircleActive = true;
                _slamBossId = caster.EntityId;
                _slamCircleCenter = cast.HasLocation ? cast.LocationXZ : caster.PosXZ;
                _slamCircleStartSec = nowSec;
                _slamCircleEndSec = cast.EndSec > nowSec ? cast.EndSec : nowSec + 0.8f;
                return;
            }

            if (id is AidDashFirst or AidDashRest && _zigCount > 0)
            {
                ref var head = ref _zigZag[0];
                if (cast.HasLocation)
                    head.Start = cast.LocationXZ;
                if (float.IsFinite(cast.RotationRad))
                    head.Facing = cast.RotationRad;
                if (cast.EndSec > nowSec)
                    head.EndSec = cast.EndSec;
                head.ActionId = id;
                _zigOrientationLocked = true;
            }
        }

        public override void OnEventCast(in EncounterActor caster, in ActorCastInfo cast, float nowSec)
        {
            var id = cast.ActionId;
            if (id is AidDashFirst or AidDashRest)
            {
                if (_zigCount > 0)
                    PopZigZagHead();
                else if (_slamDashActive && id == AidDashRest)
                    _slamDashActive = false;
                return;
            }

            if (id == AidHangLaser)
            {
                _hangActive = false;
                _hangRealCastActive = false;
                return;
            }

            if (id == AidSlamCircle)
                _slamCircleActive = false;
        }

        public override void Update(in EncounterWorldView world)
        {
            var now = world.NowSec;

            if (_zigCount > 0)
            {
                if (!_zigOrientationLocked && _zigBossId != 0UL && world.TryFindActor(_zigBossId, out var zBoss))
                {
                    if (now < _zigCastEndSec - 5.0f && zBoss.IsCasting)
                        BuildZigZagSegments(zBoss.PosXZ.X < 100f ? 80f : 120f, zBoss.FacingRad, _zigCastEndSec);
                    else
                        _zigOrientationLocked = true;
                }
                while (_zigCount > 0 && now > _zigZag[0].EndSec + 0.6f)
                    PopZigZagHead();
            }

            if (_hangActive)
            {
                if (!_hangRealCastActive && !_hangSideLocked && _hangBossId != 0UL && world.TryFindActor(_hangBossId, out var hBoss))
                    TryLockHangSide(hBoss.FacingRad);
                var maxEnd = _hangRealCastActive ? _hangRealEndSec : _hangCastEndSec + 1.6f;
                if (now > maxEnd + 0.6f)
                {
                    _hangActive = false;
                    _hangRealCastActive = false;
                }
            }

            if (_slamDashActive && now > _slamDashEndSec + 0.6f)
                _slamDashActive = false;
            if (_slamCircleActive && now > _slamCircleEndSec + 0.6f)
                _slamCircleActive = false;
        }

        public override void Emit(in EncounterWorldView world, IMechanicSink sink)
        {
            var now = world.NowSec;

            for (var i = 0; i < _zigCount; i++)
            {
                ref readonly var seg = ref _zigZag[i];
                var startSec = MathF.Max(now, seg.EndSec - 0.35f);
                sink.SubmitHazard(HazardSpec.Rect(
                    seg.Start,
                    seg.Facing,
                    seg.Length,
                    HalfWidth,
                    startSec,
                    seg.EndSec,
                    id: seg.HazardId,
                    dangerWeight: 4.0f,
                    actionId: seg.ActionId));
            }

            if (_hangActive)
            {
                if (_hangRealCastActive)
                {
                    var startSec = MathF.Max(now, _hangRealEndSec - 0.35f);
                    sink.SubmitHazard(HazardSpec.Rect(
                        _hangRealOrigin,
                        _hangRealFacing,
                        _hangRealLen,
                        HalfWidth,
                        startSec,
                        _hangRealEndSec,
                        id: 245260u,
                        dangerWeight: 4.0f,
                        actionId: AidHangLaser));
                }
                else if (_hangSideLocked)
                {
                    var hitX = _hangDeckCenterX + (_hangHitWest ? -5f : 5f);
                    var endSec = _hangCastEndSec + 1.6f;
                    var startSec = MathF.Max(now, endSec - 0.35f);
                    sink.SubmitHazard(HazardSpec.Rect(
                        new Vector2(hitX, 75f),
                        0f,
                        50f,
                        HalfWidth,
                        startSec,
                        endSec,
                        id: 245260u,
                        dangerWeight: 4.0f,
                        actionId: AidHangLaser));
                }
            }

            if (_slamDashActive)
            {
                var startSec = MathF.Max(now, _slamDashEndSec - 0.35f);
                sink.SubmitHazard(HazardSpec.Rect(
                    _slamDashStart,
                    _slamDashFacing,
                    _slamDashLen,
                    HalfWidth,
                    startSec,
                    _slamDashEndSec,
                    id: 245250u,
                    dangerWeight: 4.0f,
                    actionId: AidDashRest));
            }

            if (_slamCircleActive)
            {
                var startSec = MathF.Max(now, _slamCircleEndSec - 0.35f);
                sink.SubmitHazard(HazardSpec.Circle(
                    _slamCircleCenter,
                    SlamRadius,
                    startSec,
                    _slamCircleEndSec,
                    id: 245270u,
                    dangerWeight: 5.0f,
                    actionId: AidSlamCircle));

                var scope = HazardSpec.Circle(
                    _slamCircleCenter,
                    SlamRadius,
                    _slamCircleStartSec,
                    _slamCircleEndSec,
                    actionId: AidSlamCircle);
                sink.SubmitKinematicsOverride(new KinematicsSpec
                {
                    Kind = KinematicsKind.Knockback,
                    ActionId = AidSlamCircle,
                    SourceEntityId = _slamBossId,
                    OriginXZ = _slamCircleCenter,
                    DistanceYalms = SlamKnockbackDist,
                    StartSec = _slamCircleStartSec,
                    EndSec = _slamCircleEndSec,
                    IsRadial = true,
                    ImmuneCanNegate = true,
                    TargetPartyMask = PartyBitMask.All8,
                    ScopeShape = scope
                });
            }
        }

        private void BuildZigZagSegments(float cx, float facingRad, float castEndSec)
        {
            var dir = MechanicsMath.DirectionFromFacing(facingRad);
            var sx = dir.X >= 0f ? 1f : -1f;
            var sz = dir.Y >= 0f ? 1f : -1f;

            var p0 = new Vector2(cx, 100f);
            var p1 = new Vector2(cx + (18f * sx), 100f + (20f * sz));
            var p2 = new Vector2(cx - (18f * sx), 100f + (10f * sz));
            var p3 = new Vector2(cx + (18f * sx), 100f);
            var p4 = new Vector2(cx - (18f * sx), 100f - (10f * sz));
            var p5 = new Vector2(cx + (18f * sx), 100f - (20f * sz));

            _zigZag[0] = MakeSeg(p0, p1, castEndSec + 0.57f, AidDashFirst, 1UL);
            _zigZag[1] = MakeSeg(p1, p2, castEndSec + 1.41f, AidDashRest, 2UL);
            _zigZag[2] = MakeSeg(p2, p3, castEndSec + 2.16f, AidDashRest, 3UL);
            _zigZag[3] = MakeSeg(p3, p4, castEndSec + 2.92f, AidDashRest, 4UL);
            _zigZag[4] = MakeSeg(p4, p5, castEndSec + 3.68f, AidDashRest, 5UL);
            _zigCount = 5;
        }

        private static DashSeg MakeSeg(Vector2 start, Vector2 end, float endSec, uint actionId, ulong seq)
        {
            var delta = end - start;
            return new DashSeg
            {
                Start = start,
                End = end,
                Facing = MathF.Atan2(delta.X, delta.Y),
                Length = delta.Length(),
                EndSec = endSec,
                ActionId = actionId,
                HazardId = HazardSpec.InstanceId(actionId, seq)
            };
        }

        private void PopZigZagHead()
        {
            if (_zigCount <= 0)
                return;
            for (var i = 1; i < _zigCount; i++)
                _zigZag[i - 1] = _zigZag[i];
            _zigCount--;
            _zigZag[_zigCount] = default;
        }

        private void TryLockHangSide(float facingRad)
        {
            var sinF = MathF.Sin(facingRad);
            if (MathF.Abs(sinF) <= 0.05f)
                return;
            _hangHitWest = sinF < 0f;
            _hangSideLocked = true;
        }
    }

    private sealed class TeleportersComponent : EncounterComponent
    {
        private const ushort ModIdShip = 10;
        private const short ModPrioShip = 20;
        private const uint AidAirshipsBane = 24531u;
        private const uint AidRestoringArmor = 24494u;
        private const uint SidSystemLock = 2578u;

        // Verified against planmap.lgb LVD_zone_01 EventRange/PopRange centers.
        private static readonly Vector2[] PadPositions =
        [
            new Vector2(112f, 110f),
            new Vector2(112f, 90f),
            new Vector2(88f, 110f),
            new Vector2(88f, 90f)
        ];

        private static readonly Vector2[] PadLandings =
        [
            new Vector2(88f, 110f),
            new Vector2(88f, 90f),
            new Vector2(112f, 110f),
            new Vector2(112f, 90f)
        ];

        private readonly bool[] _enabled = new bool[4];
        private bool _leftRemains;
        private bool _leftWalkable = true;
        private bool _rightWalkable = true;

        public TeleportersComponent(EncounterModule module) : base(module) { }

        public override ComponentLifetime Lifetime => ComponentLifetime.ModulePersistent;

        public override void Reset()
        {
            Array.Clear(_enabled, 0, _enabled.Length);
            _leftRemains = false;
            _leftWalkable = true;
            _rightWalkable = true;
            Module.ClearArenaModifier(ModIdShip);
        }

        public override void OnCastStarted(in EncounterActor caster, in ActorCastInfo cast, float nowSec)
        {
            if (cast.ActionId == AidAirshipsBane && cast.HasLocation)
                _leftRemains = cast.LocationXZ.X > 100f;
        }

        public override void OnEventCast(in EncounterActor caster, in ActorCastInfo cast, float nowSec)
        {
            if (cast.ActionId == AidAirshipsBane)
            {
                _leftWalkable = _leftRemains;
                _rightWalkable = !_leftRemains;
                var survivingDeck = _leftRemains ? LeftDeck : RightDeck;
                Module.SetArenaModifier(ModIdShip, ModPrioShip, ArenaModifierOp.ReplaceOuter, in survivingDeck);
            }
            else if (cast.ActionId == AidRestoringArmor)
            {
                _leftWalkable = true;
                _rightWalkable = true;
                Module.ClearArenaModifier(ModIdShip);
            }
        }

        public override void OnMapEffect(in MapEffectEvent mapEffect)
        {
            if (mapEffect.Index is < 0x03 or > 0x06)
                return;
            if (mapEffect.State == 0x00020001u)
                _enabled[mapEffect.Index - 3] = true;
            else if (mapEffect.State == 0x00080004u)
                _enabled[mapEffect.Index - 3] = false;
        }

        public override void Emit(in EncounterWorldView world, IMechanicSink sink)
        {
            var elevY = world.Player.PositionYalms.Y;
            sink.SubmitPlatformIsland(new PlatformIslandSpec { IslandId = 0, Bounds = LeftDeck, ElevationY = elevY, IsWalkableNow = _leftWalkable });
            sink.SubmitPlatformIsland(new PlatformIslandSpec { IslandId = 1, Bounds = RightDeck, ElevationY = elevY, IsWalkableNow = _rightWalkable });

            if (!_leftWalkable || !_rightWalkable)
                return;

            var validFromSec = 0f;
            if (world.TryGetStatus(world.Player.EntityId, SidSystemLock, out var sysLock))
                validFromSec = world.NowSec + MathF.Max(0.2f, sysLock.RemainingSec);

            for (var i = 0; i < 4; i++)
            {
                if (!_enabled[i])
                    continue;
                var fromRight = i < 2;
                sink.SubmitAffordance(new AffordanceSpec
                {
                    Id = 2400u + (uint)i,
                    TriggerKind = AffordanceTriggerKind.WalkInZone,
                    LaunchMode = AffordanceLaunchMode.FixedLanding,
                    FromIslandId = (byte)(fromRight ? 1 : 0),
                    ToIslandId = (byte)(fromRight ? 0 : 1),
                    TriggerXZ = PadPositions[i],
                    TriggerRadiusYalms = 1.2f,
                    LandingXZ = PadLandings[i],
                    ValidFromSec = validFromSec,
                    IsPortal = true
                });
            }
        }
    }
}
