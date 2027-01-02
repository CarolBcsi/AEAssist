using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Mechanics;

namespace AEAssist4.DutyScripts.Theshiftinggymnasionagonon;

/// <summary>
/// Generated ECS encounter script from BossModReborn CFC 909 for duty 'theshiftinggymnasionagonon' (Territory 1123).
/// </summary>
public sealed class TheshiftinggymnasionagononEncounterScript : MultiBossEncounterScript
{
    public const string Key = "theshiftinggymnasionagonon";
    public const uint MapTerritoryId = 1123u;

    public override string DutyKey => Key;
    public override uint TerritoryId => MapTerritoryId;

    public TheshiftinggymnasionagononEncounterScript()
    {
        RegisterBoss(new GymnasiouLeonModule(), [0x3D27u]);
        RegisterBoss(new GymnasiouTigrisModule(), [0x3D29u]);
        RegisterBoss(new GymnasiouPithekosModule(), [0x3D2Bu]);
        RegisterBoss(new GymnasiouSatyrosModule(), [0x3D2Du]);
        RegisterBoss(new GymnasiouTritonModule(), [0x3D30u]);
        RegisterBoss(new GymnasiouMegakanthaModule(), [0x3D33u]);
        RegisterBoss(new GymnasiouStyphnolobionModule(), [0x3D37u]);
        RegisterBoss(new GymnasiouMeganereisModule(), [0x3D39u]);
        RegisterBoss(new GymnasiouSphinxModule(), [0x3D3Bu]);
        RegisterBoss(new GymnasiouAcheloiosModule(), [0x3D3Eu]);
        RegisterBoss(new LampasChrysineModule(), [0x3D40u]);
        RegisterBoss(new GymnasiouMandragorasModule(), [0x3D41u]);
        RegisterBoss(new LyssaChrysineModule(), [0x3D43u]);
        RegisterBoss(new NarkissosModule(), [0x3D48u]);
        RegisterBoss(new HippomenesModule(), [0x3D49u]);
    }

    private sealed class GymnasiouLeonModule : EcsEncounterModule
    {
        public override string DutyKey => Key;
        public override uint TerritoryId => MapTerritoryId;

        public GymnasiouLeonModule()
            : base(ArenaBoundsSpec.Unbounded())
        {
        }

        protected override void BuildBlueprint(DutyEcsBuilder b)
        {
            // Source: Endwalker/TreasureHunt/TheShiftingGymnasionAgonon/GymnasiouLeon.cs
            b.BaseArena(ArenaBoundsSpec.Unbounded());
            b.Oid(0x3D27u, 10, isBoss: true);
            b.SimpleAoe(32302u, HazardShape.Circle, 7f, 0f, 0f, AoeOriginSource.CastLocation, isCharge: false);
            b.SimpleAoe(32301u, HazardShape.Circle, 7f, 0f, 0f, AoeOriginSource.CastLocation, isCharge: false);
            b.SimpleAoe(32304u, HazardShape.Circle, 7f, 0f, 0f, AoeOriginSource.CastLocation, isCharge: false);
            b.SimpleAoe(32303u, HazardShape.Circle, 7f, 0f, 0f, AoeOriginSource.CastLocation, isCharge: false);
            b.SimpleAoe(32305u, HazardShape.Circle, 7f, 0f, 0f, AoeOriginSource.CastLocation, isCharge: false);
            b.SimpleAoe(32317u, HazardShape.Circle, 6f, 0f, 0f, AoeOriginSource.CastLocation, isCharge: false);
            b.SimpleAoe(32203u, HazardShape.Circle, 8f, 0f, 0f, AoeOriginSource.CastLocation, isCharge: false);
            b.SimpleAoe(32205u, HazardShape.Cone, 8f, 1.047f, 0f, AoeOriginSource.CastLocation, isCharge: false);
            b.SimpleAoe(32816u, HazardShape.Circle, 12f, 0f, 0f, AoeOriginSource.CastLocation, isCharge: false);
            b.SimpleAoe(32201u, HazardShape.Circle, 12f, 0f, 0f, AoeOriginSource.CastLocation, isCharge: false);
            b.SimpleAoe(32204u, HazardShape.Rect, 46f, 10f, 0f, AoeOriginSource.CastLocation, isCharge: false);
            b.CombatHint(CombatHintKind.TankBuster, actionId: 32200u, statusId: 0u, severity: 4, hintCode: "tankbuster");
        }
    }

    private sealed class GymnasiouTigrisModule : EcsEncounterModule
    {
        public override string DutyKey => Key;
        public override uint TerritoryId => MapTerritoryId;

        public GymnasiouTigrisModule()
            : base(ArenaBoundsSpec.Unbounded())
        {
            RegisterComponents();
        }

        protected override void BuildBlueprint(DutyEcsBuilder b)
        {
            // Source: Endwalker/TreasureHunt/TheShiftingGymnasionAgonon/GymnasiouTigris.cs
            b.BaseArena(ArenaBoundsSpec.Unbounded());
            b.Oid(0x3D29u, 10, isBoss: true);
            b.SimpleAoe(32317u, HazardShape.Circle, 6f, 0f, 0f, AoeOriginSource.CastLocation, isCharge: false);
            b.SimpleAoe(32302u, HazardShape.Circle, 7f, 0f, 0f, AoeOriginSource.CastLocation, isCharge: false);
            b.SimpleAoe(32301u, HazardShape.Circle, 7f, 0f, 0f, AoeOriginSource.CastLocation, isCharge: false);
            b.SimpleAoe(32304u, HazardShape.Circle, 7f, 0f, 0f, AoeOriginSource.CastLocation, isCharge: false);
            b.SimpleAoe(32303u, HazardShape.Circle, 7f, 0f, 0f, AoeOriginSource.CastLocation, isCharge: false);
            b.SimpleAoe(32305u, HazardShape.Circle, 7f, 0f, 0f, AoeOriginSource.CastLocation, isCharge: false);
            b.SimpleAoe(32210u, HazardShape.Cone, 12f, 0.785f, 0f, AoeOriginSource.CastLocation, isCharge: false);
            b.SimpleAoe(32209u, HazardShape.Circle, 6f, 0f, 0f, AoeOriginSource.CastLocation, isCharge: false);
            b.SimpleAoe(32208u, HazardShape.Cone, 45f, 0.785f, 0f, AoeOriginSource.CastLocation, isCharge: false);
            b.CombatHint(CombatHintKind.TankBuster, actionId: 32206u, statusId: 0u, severity: 4, hintCode: "tankbuster");
        }

        protected override void OnInitializeComponents()
        {
            base.OnInitializeComponents();
            RegisterComponents();
        }

        private void RegisterComponents()
        {
            ActivatePersistentComponent(new Gaze(this, 32207u, invertLookAt: false));
        }
    }

    private sealed class GymnasiouPithekosModule : EcsEncounterModule
    {
        public override string DutyKey => Key;
        public override uint TerritoryId => MapTerritoryId;

        public GymnasiouPithekosModule()
            : base(ArenaBoundsSpec.Unbounded())
        {
        }

        protected override void BuildBlueprint(DutyEcsBuilder b)
        {
            // Source: Endwalker/TreasureHunt/TheShiftingGymnasionAgonon/GymnasiouPithekos.cs
            b.BaseArena(ArenaBoundsSpec.Unbounded());
            b.Oid(0x3D2Bu, 10, isBoss: true);
            b.SimpleAoe(32302u, HazardShape.Circle, 7f, 0f, 0f, AoeOriginSource.CastLocation, isCharge: false);
            b.SimpleAoe(32301u, HazardShape.Circle, 7f, 0f, 0f, AoeOriginSource.CastLocation, isCharge: false);
            b.SimpleAoe(32304u, HazardShape.Circle, 7f, 0f, 0f, AoeOriginSource.CastLocation, isCharge: false);
            b.SimpleAoe(32303u, HazardShape.Circle, 7f, 0f, 0f, AoeOriginSource.CastLocation, isCharge: false);
            b.SimpleAoe(32305u, HazardShape.Circle, 7f, 0f, 0f, AoeOriginSource.CastLocation, isCharge: false);
            b.SimpleAoe(32317u, HazardShape.Circle, 6f, 0f, 0f, AoeOriginSource.CastLocation, isCharge: false);
            b.SimpleAoe(32213u, HazardShape.Circle, 18f, 0f, 0f, AoeOriginSource.CastLocation, isCharge: false);
            b.SimpleAoe(32215u, HazardShape.Circle, 6f, 0f, 0f, AoeOriginSource.CastLocation, isCharge: false);
            b.SimpleAoe(32217u, HazardShape.Circle, 6f, 0f, 0f, AoeOriginSource.CastLocation, isCharge: false);
            b.SimpleAoe(32212u, HazardShape.Circle, 3f, 0f, 0f, AoeOriginSource.CastLocation, isCharge: false);
            b.SimpleAoe(32216u, HazardShape.Donut, 30f, 14f, 0f, AoeOriginSource.CastLocation, isCharge: false);
            b.CombatHint(CombatHintKind.TankBuster, actionId: 32211u, statusId: 0u, severity: 4, hintCode: "tankbuster");
        }
    }

    private sealed class GymnasiouSatyrosModule : EcsEncounterModule
    {
        public override string DutyKey => Key;
        public override uint TerritoryId => MapTerritoryId;

        public GymnasiouSatyrosModule()
            : base(ArenaBoundsSpec.Unbounded())
        {
            RegisterComponents();
        }

        protected override void BuildBlueprint(DutyEcsBuilder b)
        {
            // Source: Endwalker/TreasureHunt/TheShiftingGymnasionAgonon/GymnasiouSatyros.cs
            b.BaseArena(ArenaBoundsSpec.Unbounded());
            b.Oid(0x3D2Du, 10, isBoss: true);
            b.SimpleAoe(32317u, HazardShape.Circle, 6f, 0f, 0f, AoeOriginSource.CastLocation, isCharge: false);
            b.SimpleAoe(32225u, HazardShape.Circle, 15f, 0f, 0f, AoeOriginSource.CastLocation, isCharge: false);
            b.SimpleAoe(32222u, HazardShape.Circle, 6f, 0f, 0f, AoeOriginSource.CastLocation, isCharge: false);
            b.SimpleAoe(32221u, HazardShape.Cone, 40f, 0.785f, 0f, AoeOriginSource.CastLocation, isCharge: false);
            b.CombatHint(CombatHintKind.TankBuster, actionId: 32218u, statusId: 0u, severity: 4, hintCode: "tankbuster");
        }

        protected override void OnInitializeComponents()
        {
            base.OnInitializeComponents();
            RegisterComponents();
        }

        private void RegisterComponents()
        {
            ActivatePersistentComponent(new VoidzoneComponent(this, 4f, entityDataId: 15663u, dropActionId: 0u));
        }
    }

    private sealed class GymnasiouTritonModule : EcsEncounterModule
    {
        public override string DutyKey => Key;
        public override uint TerritoryId => MapTerritoryId;

        public GymnasiouTritonModule()
            : base(ArenaBoundsSpec.Unbounded())
        {
            RegisterComponents();
        }

        protected override void BuildBlueprint(DutyEcsBuilder b)
        {
            // Source: Endwalker/TreasureHunt/TheShiftingGymnasionAgonon/GymnasiouTriton.cs
            b.BaseArena(ArenaBoundsSpec.Unbounded());
            b.Oid(0x3D30u, 10, isBoss: true);
            b.SimpleAoe(32302u, HazardShape.Circle, 7f, 0f, 0f, AoeOriginSource.CastLocation, isCharge: false);
            b.SimpleAoe(32301u, HazardShape.Circle, 7f, 0f, 0f, AoeOriginSource.CastLocation, isCharge: false);
            b.SimpleAoe(32304u, HazardShape.Circle, 7f, 0f, 0f, AoeOriginSource.CastLocation, isCharge: false);
            b.SimpleAoe(32303u, HazardShape.Circle, 7f, 0f, 0f, AoeOriginSource.CastLocation, isCharge: false);
            b.SimpleAoe(32305u, HazardShape.Circle, 7f, 0f, 0f, AoeOriginSource.CastLocation, isCharge: false);
            b.SimpleAoe(32231u, HazardShape.Circle, 13f, 0f, 0f, AoeOriginSource.CastLocation, isCharge: false);
            b.SimpleAoe(32230u, HazardShape.Cone, 40f, 0.524f, 0f, AoeOriginSource.CastLocation, isCharge: false);
            b.CombatHint(CombatHintKind.TankBuster, actionId: 32228u, statusId: 0u, severity: 4, hintCode: "tankbuster");
        }

        protected override void OnInitializeComponents()
        {
            base.OnInitializeComponents();
            RegisterComponents();
        }

        private void RegisterComponents()
        {
            ActivatePersistentComponent(new VoidzoneComponent(this, 5f, entityDataId: 15666u, dropActionId: 32229u));
        }
    }

    private sealed class GymnasiouMegakanthaModule : EcsEncounterModule
    {
        public override string DutyKey => Key;
        public override uint TerritoryId => MapTerritoryId;

        public GymnasiouMegakanthaModule()
            : base(ArenaBoundsSpec.Unbounded())
        {
        }

        protected override void BuildBlueprint(DutyEcsBuilder b)
        {
            // Source: Endwalker/TreasureHunt/TheShiftingGymnasionAgonon/GymnasiouMegakantha.cs
            b.BaseArena(ArenaBoundsSpec.Unbounded());
            b.Oid(0x3D33u, 10, isBoss: true);
            b.SimpleAoe(32302u, HazardShape.Circle, 7f, 0f, 0f, AoeOriginSource.CastLocation, isCharge: false);
            b.SimpleAoe(32301u, HazardShape.Circle, 7f, 0f, 0f, AoeOriginSource.CastLocation, isCharge: false);
            b.SimpleAoe(32304u, HazardShape.Circle, 7f, 0f, 0f, AoeOriginSource.CastLocation, isCharge: false);
            b.SimpleAoe(32303u, HazardShape.Circle, 7f, 0f, 0f, AoeOriginSource.CastLocation, isCharge: false);
            b.SimpleAoe(32305u, HazardShape.Circle, 7f, 0f, 0f, AoeOriginSource.CastLocation, isCharge: false);
            b.SimpleAoe(32317u, HazardShape.Circle, 6f, 0f, 0f, AoeOriginSource.CastLocation, isCharge: false);
            b.SimpleAoe(32243u, HazardShape.Circle, 6f, 0f, 0f, AoeOriginSource.CastLocation, isCharge: false);
            b.SimpleAoe(32237u, HazardShape.Cone, 12f, 1.047f, 0f, AoeOriginSource.CastLocation, isCharge: false);
            b.SimpleAoe(32244u, HazardShape.Rect, 15f, 2f, 0f, AoeOriginSource.CastLocation, isCharge: false);
            b.SimpleAoe(32240u, HazardShape.Circle, 8f, 0f, 0f, AoeOriginSource.CastLocation, isCharge: false);
            b.CombatHint(CombatHintKind.TankBuster, actionId: 32238u, statusId: 0u, severity: 4, hintCode: "tankbuster");
        }
    }

    private sealed class GymnasiouStyphnolobionModule : EcsEncounterModule
    {
        public override string DutyKey => Key;
        public override uint TerritoryId => MapTerritoryId;

        public GymnasiouStyphnolobionModule()
            : base(ArenaBoundsSpec.Unbounded())
        {
            RegisterComponents();
        }

        protected override void BuildBlueprint(DutyEcsBuilder b)
        {
            // Source: Endwalker/TreasureHunt/TheShiftingGymnasionAgonon/GymnasiouStyphnolobion.cs
            b.BaseArena(ArenaBoundsSpec.Unbounded());
            b.Oid(0x3D37u, 10, isBoss: true);
            b.SimpleAoe(32317u, HazardShape.Circle, 6f, 0f, 0f, AoeOriginSource.CastLocation, isCharge: false);
            b.SimpleAoe(32302u, HazardShape.Circle, 7f, 0f, 0f, AoeOriginSource.CastLocation, isCharge: false);
            b.SimpleAoe(32301u, HazardShape.Circle, 7f, 0f, 0f, AoeOriginSource.CastLocation, isCharge: false);
            b.SimpleAoe(32304u, HazardShape.Circle, 7f, 0f, 0f, AoeOriginSource.CastLocation, isCharge: false);
            b.SimpleAoe(32303u, HazardShape.Circle, 7f, 0f, 0f, AoeOriginSource.CastLocation, isCharge: false);
            b.SimpleAoe(32305u, HazardShape.Circle, 7f, 0f, 0f, AoeOriginSource.CastLocation, isCharge: false);
            b.SimpleAoe(32253u, HazardShape.Circle, 6f, 0f, 0f, AoeOriginSource.CastLocation, isCharge: false);
            b.CombatHint(CombatHintKind.Raidwide, actionId: 32246u, statusId: 0u, severity: 3, hintCode: "raidwide");
            b.CombatHint(CombatHintKind.TankBuster, actionId: 32245u, statusId: 0u, severity: 4, hintCode: "tankbuster");
        }

        protected override void OnInitializeComponents()
        {
            base.OnInitializeComponents();
            RegisterComponents();
        }

        private void RegisterComponents()
        {
            ActivatePersistentComponent(new BaitAwayComponent(this, HazardShape.Cone, 60f, 0.262f, actionId: 32251u, iconId: 0u, tetherId: 0u, isTankBuster: false));
        }
    }

    private sealed class GymnasiouMeganereisModule : EcsEncounterModule
    {
        public override string DutyKey => Key;
        public override uint TerritoryId => MapTerritoryId;

        public GymnasiouMeganereisModule()
            : base(ArenaBoundsSpec.Unbounded())
        {
            RegisterComponents();
        }

        protected override void BuildBlueprint(DutyEcsBuilder b)
        {
            // Source: Endwalker/TreasureHunt/TheShiftingGymnasionAgonon/GymnasiouMeganereis.cs
            b.BaseArena(ArenaBoundsSpec.Unbounded());
            b.Oid(0x3D39u, 10, isBoss: true);
            b.SimpleAoe(32317u, HazardShape.Circle, 6f, 0f, 0f, AoeOriginSource.CastLocation, isCharge: false);
            b.SimpleAoe(32302u, HazardShape.Circle, 7f, 0f, 0f, AoeOriginSource.CastLocation, isCharge: false);
            b.SimpleAoe(32301u, HazardShape.Circle, 7f, 0f, 0f, AoeOriginSource.CastLocation, isCharge: false);
            b.SimpleAoe(32304u, HazardShape.Circle, 7f, 0f, 0f, AoeOriginSource.CastLocation, isCharge: false);
            b.SimpleAoe(32303u, HazardShape.Circle, 7f, 0f, 0f, AoeOriginSource.CastLocation, isCharge: false);
            b.SimpleAoe(32305u, HazardShape.Circle, 7f, 0f, 0f, AoeOriginSource.CastLocation, isCharge: false);
            b.SimpleAoe(32256u, HazardShape.Rect, 27f, 3f, 0f, AoeOriginSource.CastLocation, isCharge: false);
            b.SimpleAoe(32264u, HazardShape.Rect, 17f, 1.5f, 0f, AoeOriginSource.CastLocation, isCharge: false);
            b.SimpleAoe(32262u, HazardShape.Circle, 8f, 0f, 0f, AoeOriginSource.CastLocation, isCharge: false);
            b.SimpleAoe(32259u, HazardShape.Circle, 10f, 0f, 0f, AoeOriginSource.CastLocation, isCharge: false);
            b.CombatHint(CombatHintKind.Raidwide, actionId: 32263u, statusId: 0u, severity: 3, hintCode: "raidwide");
            b.CombatHint(CombatHintKind.TankBuster, actionId: 32255u, statusId: 0u, severity: 4, hintCode: "tankbuster");
        }

        protected override void OnInitializeComponents()
        {
            base.OnInitializeComponents();
            RegisterComponents();
        }

        private void RegisterComponents()
        {
            ActivatePersistentComponent(new SpreadFromCastComponent(this, 32260u, 8f));
            ActivatePersistentComponent(new KnockbackComponent(this, 32258u, 20f, isRadial: true, ignoreImmunity: false, isDrawIn: false, stopAtWall: true));
        }
    }

    private sealed class GymnasiouSphinxModule : EcsEncounterModule
    {
        public override string DutyKey => Key;
        public override uint TerritoryId => MapTerritoryId;

        public GymnasiouSphinxModule()
            : base(ArenaBoundsSpec.Unbounded())
        {
            RegisterComponents();
        }

        protected override void BuildBlueprint(DutyEcsBuilder b)
        {
            // Source: Endwalker/TreasureHunt/TheShiftingGymnasionAgonon/GymnasiouSphinx.cs
            b.BaseArena(ArenaBoundsSpec.Unbounded());
            b.Oid(0x3D3Bu, 10, isBoss: true);
            b.SimpleAoe(32317u, HazardShape.Circle, 6f, 0f, 0f, AoeOriginSource.CastLocation, isCharge: false);
            b.SimpleAoe(32302u, HazardShape.Circle, 7f, 0f, 0f, AoeOriginSource.CastLocation, isCharge: false);
            b.SimpleAoe(32301u, HazardShape.Circle, 7f, 0f, 0f, AoeOriginSource.CastLocation, isCharge: false);
            b.SimpleAoe(32304u, HazardShape.Circle, 7f, 0f, 0f, AoeOriginSource.CastLocation, isCharge: false);
            b.SimpleAoe(32303u, HazardShape.Circle, 7f, 0f, 0f, AoeOriginSource.CastLocation, isCharge: false);
            b.SimpleAoe(32305u, HazardShape.Circle, 7f, 0f, 0f, AoeOriginSource.CastLocation, isCharge: false);
            b.SimpleAoe(32269u, HazardShape.Circle, 4f, 0f, 0f, AoeOriginSource.CastLocation, isCharge: false);
            b.SimpleAoe(32274u, HazardShape.Rect, 45f, 2.5f, 0f, AoeOriginSource.CastLocation, isCharge: false);
            b.SimpleAoe(32272u, HazardShape.Cross, 50f, 7f, 0f, AoeOriginSource.CastLocation, isCharge: false);
            b.SimpleAoe(32270u, HazardShape.Donut, 60f, 12f, 0f, AoeOriginSource.CastLocation, isCharge: false);
            b.SimpleAoe(32273u, HazardShape.Donut, 12f, 3f, 0f, AoeOriginSource.CastLocation, isCharge: false);
            b.CombatHint(CombatHintKind.Raidwide, actionId: 32266u, statusId: 0u, severity: 3, hintCode: "raidwide");
            b.CombatHint(CombatHintKind.TankBuster, actionId: 32265u, statusId: 0u, severity: 4, hintCode: "tankbuster");
        }

        protected override void OnInitializeComponents()
        {
            base.OnInitializeComponents();
            RegisterComponents();
        }

        private void RegisterComponents()
        {
            ActivatePersistentComponent(new SpreadFromCastComponent(this, 32271u, 6f));
        }
    }

    private sealed class GymnasiouAcheloiosModule : EcsEncounterModule
    {
        public override string DutyKey => Key;
        public override uint TerritoryId => MapTerritoryId;

        public GymnasiouAcheloiosModule()
            : base(ArenaBoundsSpec.Unbounded())
        {
            RegisterComponents();
        }

        protected override void BuildBlueprint(DutyEcsBuilder b)
        {
            // Source: Endwalker/TreasureHunt/TheShiftingGymnasionAgonon/GymnasiouAcheloios.cs
            b.BaseArena(ArenaBoundsSpec.Unbounded());
            b.Oid(0x3D3Eu, 10, isBoss: true);
            b.SimpleAoe(32317u, HazardShape.Circle, 6f, 0f, 0f, AoeOriginSource.CastLocation, isCharge: false);
            b.SimpleAoe(32302u, HazardShape.Circle, 7f, 0f, 0f, AoeOriginSource.CastLocation, isCharge: false);
            b.SimpleAoe(32301u, HazardShape.Circle, 7f, 0f, 0f, AoeOriginSource.CastLocation, isCharge: false);
            b.SimpleAoe(32304u, HazardShape.Circle, 7f, 0f, 0f, AoeOriginSource.CastLocation, isCharge: false);
            b.SimpleAoe(32303u, HazardShape.Circle, 7f, 0f, 0f, AoeOriginSource.CastLocation, isCharge: false);
            b.SimpleAoe(32305u, HazardShape.Circle, 7f, 0f, 0f, AoeOriginSource.CastLocation, isCharge: false);
            b.SimpleAoe(32278u, HazardShape.Circle, 5f, 0f, 0f, AoeOriginSource.CastLocation, isCharge: false);
            b.SimpleAoe(32286u, HazardShape.Cone, 10f, 1.047f, 0f, AoeOriginSource.CastLocation, isCharge: false);
            b.SimpleAoe(32279u, HazardShape.Circle, 13f, 0f, 0f, AoeOriginSource.CastLocation, isCharge: false);
            b.CombatHint(CombatHintKind.Raidwide, actionId: 32276u, statusId: 0u, severity: 3, hintCode: "raidwide");
            b.CombatHint(CombatHintKind.TankBuster, actionId: 32275u, statusId: 0u, severity: 4, hintCode: "tankbuster");
        }

        protected override void OnInitializeComponents()
        {
            base.OnInitializeComponents();
            RegisterComponents();
        }

        private void RegisterComponents()
        {
            ActivatePersistentComponent(new AcheloiosHammerComponent(this));
        }
    }

    private sealed class AcheloiosHammerComponent : EncounterComponent
    {
        private const uint BossDataId = 0x3D3Eu;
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

        private const float QuadStepIntervalSec = 3.2f;
        private const float DoubleStepIntervalSec = 2.85f;
        private const float SnapshotLeadSec = 0.35f;
        private const float ConeRadius = 30f;
        private const float ConeHalfAngle = MathF.PI * 0.5f;
        private const uint HazardIdBase = 0x3285_8000u;

        private struct WaveSlot
        {
            public Vector2 OriginXZ;
            public float FacingRad;
            public float EndSec;
            public uint ActionId;
            public uint Id;
            public bool RealCastSynced;
        }

        private readonly WaveSlot[] _waves = new WaveSlot[4];
        private int _waveCount;
        private uint _waveSeq;
        private float _pendingTurnStepRad = float.NaN;
        private float _pendingTurnAtSec = float.NegativeInfinity;
        private float _activeTurnStepRad = float.NaN;
        private bool _isQuadActive;
        private float _lastConsumedSec = float.NegativeInfinity;
        private float _lastWave0FacingRad;
        private Vector2 _lastWave0OriginXZ;

        public AcheloiosHammerComponent(EncounterModule module)
            : base(module)
        {
        }

        public override void Reset()
        {
            Array.Clear(_waves, 0, _waves.Length);
            _waveCount = 0;
            _pendingTurnStepRad = float.NaN;
            _pendingTurnAtSec = float.NegativeInfinity;
            _activeTurnStepRad = float.NaN;
            _isQuadActive = false;
            _lastConsumedSec = float.NegativeInfinity;
            _lastWave0FacingRad = 0f;
            _lastWave0OriginXZ = Vector2.Zero;
        }

        public override void RegisterOwnedIds(IMechanicSink sink)
        {
            sink.RegisterOwnedActionId(AidQuadStartRight);
            sink.RegisterOwnedActionId(AidDoubleStartRight);
            sink.RegisterOwnedActionId(AidRightFollowVis);
            sink.RegisterOwnedActionId(AidQuadStartLeft);
            sink.RegisterOwnedActionId(AidDoubleStartLeft);
            sink.RegisterOwnedActionId(AidLeftFollowVis);
            sink.RegisterOwnedActionId(AidQuadFirst);
            sink.RegisterOwnedActionId(AidDoubleFirst);
            sink.RegisterOwnedActionId(AidRightFollow);
            sink.RegisterOwnedActionId(AidLeftFollow);
            sink.RegisterOwnedHeadmarkerId(IconTurnRightCw);
            sink.RegisterOwnedHeadmarkerId(IconTurnLeftCcw);
        }

        public override void OnEventIcon(in EncounterActor actor, uint iconId, ulong targetEntityId, float nowSec)
        {
            float step;
            if (iconId == IconTurnRightCw)
                step = MathF.PI * 0.5f;
            else if (iconId == IconTurnLeftCcw)
                step = -MathF.PI * 0.5f;
            else
                return;

            _pendingTurnStepRad = step;
            _pendingTurnAtSec = nowSec;

            // Handle late icon arriving after first quad cast started.
            if (_isQuadActive && _waveCount == 1 && !float.IsFinite(_activeTurnStepRad))
            {
                _activeTurnStepRad = step;
                _pendingTurnStepRad = float.NaN;
                ExpandPredictedWaves(
                    _waves[0].OriginXZ,
                    _waves[0].FacingRad,
                    _waves[0].EndSec,
                    step,
                    QuadStepIntervalSec,
                    followCount: 3);
            }
        }

        public override void OnCastStarted(in EncounterActor caster, in ActorCastInfo cast, float nowSec)
        {
            if (cast.ActionId is AidQuadFirst or AidDoubleFirst)
            {
                Array.Clear(_waves, 0, _waves.Length);
                _waveCount = 0;
                _activeTurnStepRad = float.NaN;
                _lastConsumedSec = float.NegativeInfinity;

                var origin = cast.HasLocation ? cast.LocationXZ : caster.PosXZ;
                var firstEnd = cast.EndSec > nowSec ? cast.EndSec : nowSec + 4.7f;
                var facing0 = MechanicsMath.WrapAngleRad(cast.RotationRad);

                _waves[_waveCount++] = new WaveSlot
                {
                    OriginXZ = origin,
                    FacingRad = facing0,
                    EndSec = firstEnd,
                    ActionId = cast.ActionId,
                    Id = NextHazardId(),
                    RealCastSynced = true
                };
                _lastWave0OriginXZ = origin;
                _lastWave0FacingRad = facing0;

                if (cast.ActionId == AidDoubleFirst)
                {
                    _isQuadActive = false;
                    _activeTurnStepRad = MathF.PI;
                    ExpandPredictedWaves(origin, facing0, firstEnd, MathF.PI, DoubleStepIntervalSec, followCount: 1);
                }
                else
                {
                    _isQuadActive = true;
                    if (float.IsFinite(_pendingTurnStepRad) && nowSec - _pendingTurnAtSec <= 12f)
                    {
                        var step = _pendingTurnStepRad;
                        _pendingTurnStepRad = float.NaN;
                        _activeTurnStepRad = step;
                        ExpandPredictedWaves(origin, facing0, firstEnd, step, QuadStepIntervalSec, followCount: 3);
                    }
                }
                return;
            }

            if (cast.ActionId is not (AidRightFollow or AidLeftFollow))
                return;

            var followOrigin = cast.HasLocation ? cast.LocationXZ : caster.PosXZ;
            var followEnd = cast.EndSec > nowSec ? cast.EndSec : nowSec + 0.9f;
            var followRot = MechanicsMath.WrapAngleRad(cast.RotationRad);

            if (_waveCount > 0
                && _waves[0].RealCastSynced
                && MathF.Abs(MechanicsMath.WrapAngleRad(followRot - _waves[0].FacingRad)) > 0.75f)
            {
                ConsumeFrontWave(nowSec);
            }

            if (_waveCount == 0 && _isQuadActive && !float.IsFinite(_activeTurnStepRad))
            {
                // Fallback when rotation headmarker was missed: infer step from wave 2 vs wave 1.
                var delta = MechanicsMath.WrapAngleRad(followRot - _lastWave0FacingRad);
                var inferredStep = delta >= 0f ? MathF.PI * 0.5f : -MathF.PI * 0.5f;
                _activeTurnStepRad = inferredStep;
                _waves[_waveCount++] = new WaveSlot
                {
                    OriginXZ = followOrigin,
                    FacingRad = followRot,
                    EndSec = followEnd,
                    ActionId = cast.ActionId,
                    Id = NextHazardId(),
                    RealCastSynced = true
                };
                ExpandPredictedWaves(followOrigin, followRot, followEnd, inferredStep, QuadStepIntervalSec, followCount: 2);
                return;
            }

            if (_waveCount > 0)
            {
                _waves[0].OriginXZ = followOrigin;
                _waves[0].FacingRad = followRot;
                _waves[0].EndSec = followEnd;
                _waves[0].ActionId = cast.ActionId;
                _waves[0].RealCastSynced = true;

                var interval = _isQuadActive ? QuadStepIntervalSec : DoubleStepIntervalSec;
                for (var i = 1; i < _waveCount; i++)
                {
                    _waves[i].OriginXZ = followOrigin;
                    _waves[i].EndSec = followEnd + (interval * i);
                    if (float.IsFinite(_activeTurnStepRad))
                        _waves[i].FacingRad = MechanicsMath.WrapAngleRad(followRot + (_activeTurnStepRad * i));
                }
                return;
            }

            // Mid-sequence join: emit the live follow-up slash directly.
            _waves[_waveCount++] = new WaveSlot
            {
                OriginXZ = followOrigin,
                FacingRad = followRot,
                EndSec = followEnd,
                ActionId = cast.ActionId,
                Id = NextHazardId(),
                RealCastSynced = true
            };
        }

        public override void OnEventCast(in EncounterActor caster, in ActorCastInfo cast, float nowSec)
        {
            if (cast.ActionId is not (AidQuadFirst or AidDoubleFirst or AidRightFollow or AidLeftFollow))
                return;

            if (_waveCount > 0 && nowSec - _lastConsumedSec >= 0.4f)
                ConsumeFrontWave(nowSec);
        }

        public override void OnCastCancelled(in EncounterActor caster, in ActorCastInfo cast, float nowSec)
        {
            if (cast.ActionId is not (AidQuadFirst or AidDoubleFirst))
                return;

            if (_waveCount > 0 && _waves[0].ActionId == cast.ActionId)
                Reset();
        }

        public override void OnActorDeath(in EncounterActor actor, float nowSec)
        {
            if (actor.DataId == BossDataId)
                Reset();
        }

        public override void Update(in EncounterWorldView world)
        {
            if (_waveCount > 0 && world.NowSec > _waves[0].EndSec + 0.45f)
                ConsumeFrontWave(world.NowSec);

            if (float.IsFinite(_pendingTurnStepRad) && world.NowSec - _pendingTurnAtSec > 15f)
                _pendingTurnStepRad = float.NaN;
        }

        public override void Emit(in EncounterWorldView world, IMechanicSink sink)
        {
            if (_waveCount == 0)
                return;

            ref readonly var w0 = ref _waves[0];
            if (w0.EndSec > world.NowSec - 0.10f)
            {
                var startSec = MathF.Max(world.NowSec, w0.EndSec - SnapshotLeadSec);
                var endSec = MathF.Max(world.NowSec + 0.05f, w0.EndSec);
                sink.SubmitHazard(HazardSpec.Cone(
                    w0.OriginXZ,
                    w0.FacingRad,
                    ConeRadius,
                    ConeHalfAngle,
                    startSec,
                    endSec,
                    id: w0.Id,
                    actionId: w0.ActionId));
            }

            var futureLimit = Math.Min(2, _waveCount - 1);
            for (var i = 1; i <= futureLimit; i++)
            {
                ref readonly var wf = ref _waves[i];
                if (wf.EndSec <= world.NowSec)
                    continue;
                var startSec = MathF.Max(world.NowSec, wf.EndSec - SnapshotLeadSec);
                sink.SubmitFutureHazard(HazardSpec.Cone(
                    wf.OriginXZ,
                    wf.FacingRad,
                    ConeRadius,
                    ConeHalfAngle,
                    startSec,
                    wf.EndSec,
                    id: wf.Id,
                    actionId: wf.ActionId));
            }
        }

        private void ExpandPredictedWaves(
            Vector2 origin,
            float baseFacingRad,
            float baseEndSec,
            float stepRad,
            float intervalSec,
            int followCount)
        {
            for (var k = 1; k <= followCount && _waveCount < _waves.Length; k++)
            {
                _waves[_waveCount++] = new WaveSlot
                {
                    OriginXZ = origin,
                    FacingRad = MechanicsMath.WrapAngleRad(baseFacingRad + (stepRad * k)),
                    EndSec = baseEndSec + (intervalSec * k),
                    ActionId = AidRightFollow,
                    Id = NextHazardId(),
                    RealCastSynced = false
                };
            }
        }

        private void ConsumeFrontWave(float nowSec)
        {
            if (_waveCount <= 0)
                return;

            _lastConsumedSec = nowSec;
            var remaining = _waveCount - 1;
            for (var i = 0; i < remaining; i++)
                _waves[i] = _waves[i + 1];
            _waves[remaining] = default;
            _waveCount = remaining;

            if (_waveCount == 0 && float.IsFinite(_activeTurnStepRad))
            {
                _isQuadActive = false;
                _activeTurnStepRad = float.NaN;
            }
        }

        private uint NextHazardId() => HazardIdBase | (_waveSeq++ & 0x0FFFu);
    }

    private sealed class LampasChrysineModule : EcsEncounterModule
    {
        public override string DutyKey => Key;
        public override uint TerritoryId => MapTerritoryId;

        public LampasChrysineModule()
            : base(ArenaBoundsSpec.Unbounded())
        {
            RegisterComponents();
        }

        protected override void BuildBlueprint(DutyEcsBuilder b)
        {
            // Source: Endwalker/TreasureHunt/TheShiftingGymnasionAgonon/LampasChrysine.cs
            b.BaseArena(ArenaBoundsSpec.Unbounded());
            b.Oid(0x3D40u, 10, isBoss: true);
            b.SimpleAoe(32292u, HazardShape.Circle, 5f, 0f, 0f, AoeOriginSource.CastLocation, isCharge: false);
            b.CombatHint(CombatHintKind.Mitigation, actionId: 32288u, statusId: 0u, severity: 3, hintCode: "mitigation");
            b.CombatHint(CombatHintKind.TankBuster, actionId: 32290u, statusId: 0u, severity: 4, hintCode: "tankbuster");
        }

        protected override void OnInitializeComponents()
        {
            base.OnInitializeComponents();
            RegisterComponents();
        }

        private void RegisterComponents()
        {
            ActivatePersistentComponent(new SimpleAoeComponent(this, 32294u, HazardShape.Cone, 40f, 0.524f, 0f, AoeOriginSource.CastLocation, isChargeRect: false, maxCasts: 4));
        }
    }

    private sealed class GymnasiouMandragorasModule : EcsEncounterModule
    {
        public override string DutyKey => Key;
        public override uint TerritoryId => MapTerritoryId;

        public GymnasiouMandragorasModule()
            : base(ArenaBoundsSpec.Unbounded())
        {
        }

        protected override void BuildBlueprint(DutyEcsBuilder b)
        {
            // Source: Endwalker/TreasureHunt/TheShiftingGymnasionAgonon/GymnasiouMandragoras.cs
            b.BaseArena(ArenaBoundsSpec.Unbounded());
            b.Oid(0x3D41u, 10, isBoss: true);
            b.SimpleAoe(32302u, HazardShape.Circle, 7f, 0f, 0f, AoeOriginSource.CastLocation, isCharge: false);
            b.SimpleAoe(32301u, HazardShape.Circle, 7f, 0f, 0f, AoeOriginSource.CastLocation, isCharge: false);
            b.SimpleAoe(32304u, HazardShape.Circle, 7f, 0f, 0f, AoeOriginSource.CastLocation, isCharge: false);
            b.SimpleAoe(32303u, HazardShape.Circle, 7f, 0f, 0f, AoeOriginSource.CastLocation, isCharge: false);
            b.SimpleAoe(32305u, HazardShape.Circle, 7f, 0f, 0f, AoeOriginSource.CastLocation, isCharge: false);
            b.SimpleAoe(32299u, HazardShape.Circle, 3f, 0f, 0f, AoeOriginSource.CastLocation, isCharge: false);
            b.CombatHint(CombatHintKind.Mitigation, actionId: 32300u, statusId: 0u, severity: 3, hintCode: "mitigation");
            b.CombatHint(CombatHintKind.TankBuster, actionId: 32297u, statusId: 0u, severity: 4, hintCode: "tankbuster");
        }
    }

    private sealed class LyssaChrysineModule : EcsEncounterModule
    {
        public override string DutyKey => Key;
        public override uint TerritoryId => MapTerritoryId;

        public LyssaChrysineModule()
            : base(ArenaBoundsSpec.Unbounded())
        {
            RegisterComponents();
        }

        protected override void BuildBlueprint(DutyEcsBuilder b)
        {
            // Source: Endwalker/TreasureHunt/TheShiftingGymnasionAgonon/LyssaChrysine.cs
            b.BaseArena(ArenaBoundsSpec.Unbounded());
            b.Oid(0x3D43u, 10, isBoss: true);
            b.SimpleAoe(32316u, HazardShape.Rect, 80f, 2f, 0f, AoeOriginSource.CastLocation, isCharge: false);
            b.SimpleAoe(32317u, HazardShape.Circle, 6f, 0f, 0f, AoeOriginSource.CastLocation, isCharge: false);
            b.SimpleAoe(32309u, HazardShape.Circle, 5f, 0f, 0f, AoeOriginSource.CastLocation, isCharge: false);
            b.CombatHint(CombatHintKind.Mitigation, actionId: 32296u, statusId: 0u, severity: 3, hintCode: "mitigation");
            b.CombatHint(CombatHintKind.TankBuster, actionId: 32306u, statusId: 0u, severity: 4, hintCode: "tankbuster");
        }

        protected override void OnInitializeComponents()
        {
            base.OnInitializeComponents();
            RegisterComponents();
        }

        private void RegisterComponents()
        {
            ActivatePersistentComponent(new StackWithCastComponent(this, 32314u, 6f, isDonutStack: false, donutInnerRadiusYalms: 0f));
        }
    }

    private sealed class NarkissosModule : EcsEncounterModule
    {
        public override string DutyKey => Key;
        public override uint TerritoryId => MapTerritoryId;

        public NarkissosModule()
            : base(ArenaBoundsSpec.Unbounded())
        {
            RegisterComponents();
        }

        protected override void BuildBlueprint(DutyEcsBuilder b)
        {
            // Source: Endwalker/TreasureHunt/TheShiftingGymnasionAgonon/Narkissos.cs
            b.BaseArena(ArenaBoundsSpec.Unbounded());
            b.Oid(0x3D48u, 10, isBoss: true);
            b.SimpleAoe(32317u, HazardShape.Circle, 6f, 0f, 0f, AoeOriginSource.CastLocation, isCharge: false);
            b.SimpleAoe(32338u, HazardShape.Cone, 25f, 0.785f, 0f, AoeOriginSource.CastLocation, isCharge: false);
            b.SimpleAoe(32339u, HazardShape.Cross, 25f, 3f, 0f, AoeOriginSource.CastLocation, isCharge: false);
            b.SimpleAoe(32333u, HazardShape.Circle, 8f, 0f, 0f, AoeOriginSource.CastLocation, isCharge: false);
            b.SimpleAoe(32336u, HazardShape.Circle, 8f, 0f, 0f, AoeOriginSource.CastLocation, isCharge: false);
            b.CombatHint(CombatHintKind.Raidwide, actionId: 32331u, statusId: 0u, severity: 3, hintCode: "raidwide");
            b.CombatHint(CombatHintKind.TankBuster, actionId: 32330u, statusId: 0u, severity: 4, hintCode: "tankbuster");
        }

        protected override void OnInitializeComponents()
        {
            base.OnInitializeComponents();
            RegisterComponents();
        }

        private void RegisterComponents()
        {
            ActivatePersistentComponent(new MisdirectionComponent(this, 1422u));
            ActivatePersistentComponent(new SpreadFromCastComponent(this, 32340u, 6f));
            ActivatePersistentComponent(new Gaze(this, 32332u, invertLookAt: false));
            ActivatePersistentComponent(new ForcedMarchComponent(this, 1958u, backwardStatusId: 1959u, leftStatusId: 1960u, rightStatusId: 1961u, marchDistanceYalms: 12f));
        }
    }

    private sealed class HippomenesModule : EcsEncounterModule
    {
        public override string DutyKey => Key;
        public override uint TerritoryId => MapTerritoryId;

        public HippomenesModule()
            : base(ArenaBoundsSpec.Unbounded())
        {
            RegisterComponents();
        }

        protected override void BuildBlueprint(DutyEcsBuilder b)
        {
            // Source: Endwalker/TreasureHunt/TheShiftingGymnasionAgonon/Hippomenes.cs
            b.BaseArena(ArenaBoundsSpec.Unbounded());
            b.Oid(0x3D49u, 10, isBoss: true);
            b.SimpleAoe(32317u, HazardShape.Circle, 6f, 0f, 0f, AoeOriginSource.CastLocation, isCharge: false);
            b.SimpleAoe(32302u, HazardShape.Circle, 7f, 0f, 0f, AoeOriginSource.CastLocation, isCharge: false);
            b.SimpleAoe(32301u, HazardShape.Circle, 7f, 0f, 0f, AoeOriginSource.CastLocation, isCharge: false);
            b.SimpleAoe(32304u, HazardShape.Circle, 7f, 0f, 0f, AoeOriginSource.CastLocation, isCharge: false);
            b.SimpleAoe(32303u, HazardShape.Circle, 7f, 0f, 0f, AoeOriginSource.CastLocation, isCharge: false);
            b.SimpleAoe(32305u, HazardShape.Circle, 7f, 0f, 0f, AoeOriginSource.CastLocation, isCharge: false);
            b.SimpleAoe(32353u, HazardShape.Cone, 40f, 0.524f, 0f, AoeOriginSource.CastLocation, isCharge: false);
            b.SimpleAoe(32351u, HazardShape.Circle, 6f, 0f, 0f, AoeOriginSource.CastLocation, isCharge: false);
            b.SimpleAoe(32357u, HazardShape.Circle, 10f, 0f, 0f, AoeOriginSource.CastLocation, isCharge: false);
            b.CombatHint(CombatHintKind.Raidwide, actionId: 32356u, statusId: 0u, severity: 3, hintCode: "raidwide");
            b.CombatHint(CombatHintKind.TankBuster, actionId: 32341u, statusId: 0u, severity: 4, hintCode: "tankbuster");
        }

        protected override void OnInitializeComponents()
        {
            base.OnInitializeComponents();
            RegisterComponents();
        }

        private void RegisterComponents()
        {
            ActivatePersistentComponent(new SpreadFromCastComponent(this, 32354u, 6f));
        }
    }
}
