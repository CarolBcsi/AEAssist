using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Jobs.Bard;

[assembly: CombatRoutinePackage("StarterAcr", ContractVersion = CombatRoutineContractVersion.Current)]

namespace StarterAcr;

/// <summary>外部自研 ACR 最小示例包（吟游诗人 1–100 级）：演示 Contracts v4 双子模块起手（CountdownModule + CombatOpeningModule）、分层模态路由（PriorityPhase + PriorityChain.EvaluatePhases）、Context + GcdRules + OgcdRules 范式、Standard UI 构建器与标准命令。</summary>
public sealed class StarterPackage : IRoutinePackage
{
    private const string RotationIdValue = "starter.bard";
    private const string BurstEnabledKey = "starter.burst.enabled";
    private const string BurstToggleMutationKey = "starter.burst.toggle";
    private const string TroubadourHotkeyKey = "starter.troubadour";
    private const float WeaponRangeYalms = 25f;
    private const uint SprintActionId = 3;

    internal static readonly ActionCatalogEntry HeavyShot = new(
        new("heavy-shot"),
        ActionKind.Gcd,
        CanonicalId: BardActionIds.HeavyShot,
        ActionTargetCompatibility.Hostile,
        RequiresReplacementResolution: true);

    internal static readonly ActionCatalogEntry BurstShot = new(
        new("burst-shot"),
        ActionKind.Gcd,
        CanonicalId: BardActionIds.BurstShot,
        ActionTargetCompatibility.Hostile,
        RequiresReplacementResolution: false);

    internal static readonly ActionCatalogEntry Troubadour = new(
        new("troubadour"),
        ActionKind.Ogcd,
        CanonicalId: BardActionIds.Troubadour,
        ActionTargetCompatibility.Self,
        RequiresReplacementResolution: false);

    internal static readonly ActionCatalogEntry SecondWind = new(
        new("second-wind"),
        ActionKind.Ogcd,
        CanonicalId: BardActionIds.SecondWind,
        ActionTargetCompatibility.Self,
        RequiresReplacementResolution: false);

    internal static readonly ActionCatalogEntry Sprint = new(
        new("sprint"),
        ActionKind.Ogcd,
        CanonicalId: SprintActionId,
        ActionTargetCompatibility.Self,
        RequiresReplacementResolution: false);

    internal static readonly ActionCatalogEntry Potion = new(
        new("potion"),
        ActionKind.Potion,
        CanonicalId: 0,
        ActionTargetCompatibility.Self,
        RequiresReplacementResolution: false);

    private static readonly ActionCatalog Catalog = new([HeavyShot, BurstShot, Troubadour, SecondWind, Sprint, Potion]);

    private static readonly OpenerProgram DefaultOpener = OpenerProgram.Create(
        id: "standard",
        displayNameKey: "starter.opener.standard", // 标准起手示例
        countdown: new CountdownModule(
        [
            CommonOpenerBuilder.Track(
                "5s",
                minStartCountdownMs: CommonOpenerBuilder.DefaultShortTrackMinMs,
                maxStartCountdownMs: null,
                CommonOpenerBuilder.PotionStep(
                    "pre-potion",
                    triggerAtRemainingMs: 2_000,
                    expireBelowRemainingMs: 600),
                CommonOpenerBuilder.AtPullStep(
                    "pull-shot",
                    in HeavyShot,
                    pullLeadMs: 300,
                    target: OpenerTargetSpec.CurrentTarget,
                    isPullInitiator: true)),
            CommonOpenerBuilder.ZeroSecondTrack("0s", maxStartCountdownMs: CommonOpenerBuilder.DefaultShortTrackMinMs - 1),
        ]),
        combatOpening: new CombatOpeningModule(
        [
            CommonOpenerBuilder.OpeningActionStep(
                "open-gcd-1",
                in HeavyShot,
                target: OpenerTargetSpec.CurrentTarget,
                condition: OpenerCondition.SettingBoolTrue(BurstEnabledKey)),
            CommonOpenerBuilder.OpeningActionStep(
                "open-gcd-2",
                in HeavyShot,
                target: OpenerTargetSpec.CurrentTarget,
                condition: OpenerCondition.SettingBoolTrue(BurstEnabledKey)),
        ],
        FallbackMode: OpeningFallbackMode.YieldOnMechanicsBlock,
        DefaultManualDeviation: ManualDeviationPolicy.HandBackToRotation,
        MaxDurationMs: 10_000,
        EarlyPullEntryStepIndex: 0),
        descriptionKey: "starter.opener.standard_hint", // 5 秒轨道预吃爆发药并归零开怪，随后执行两步进战起手并在手动偏离时立即交还循环
        minLevel: 1,
        maxLevel: 100,
        isDefault: true);

    private static readonly RotationUi UiSchema = new AcrStandardUiBuilder()
        .AddToggle(
            BurstEnabledKey,
            "starter.burst.enabled", // 启用爆发
            shortLabelKey: null,
            defaultValue: true,
            sectionKey: "starter.title",
            descriptionKey: "starter.burst.enabled_hint")
        .AddHotkey(
            TroubadourHotkeyKey,
            "starter.troubadour", // 行吟 (团队减伤)
            new HotkeyChord(VirtualKeys.VK_T, Control: true),
            new Binding(BindingKind.Command, "mit.party"),
            iconActionId: Troubadour.CanonicalId)
        .AddMutation(
            BurstToggleMutationKey,
            BurstEnabledKey,
            SettingValue.FromBool(false))
        .Build();

    private static readonly CommandSpec MitPartySpec = AcrCommonCommands.MitigationSpec(
        "Request Troubadour party mitigation within the next oGCD weave window.",
        "mit.party");

    private static readonly CommandSpec UtilSprintSpec = AcrCommonCommands.UtilitySpec(
        "Request Sprint within the next oGCD weave window.",
        "util.sprint");

    /// <summary>返回包唯一标识（必须与程序集特性 <see cref="CombatRoutinePackageAttribute"/> 一致）。</summary>
    public PackageId PackageId => new("StarterAcr");

    /// <summary>声明本包提供的循环定义列表。</summary>
    public IReadOnlyList<RotationInfo> GetRotations() =>
    [
        new(new(RotationIdValue), "Starter Bard", "External", [JobId.Bard], MinLevel: 1, MaxLevel: 100),
    ];

    /// <summary>按循环标识装配动作目录、作者 UI、标准控制命令与优先级规则链。</summary>
    public Rotation CreateRotation(RotationId rotationId)
    {
        if (rotationId.Value != RotationIdValue)
            throw new ArgumentOutOfRangeException(nameof(rotationId));

        var monitor = new AcrDebugMonitor<StarterDebugMetrics>();
        return Rotation.Create()
            .ActionCatalog(Catalog)
            .Ui(UiSchema)
            .Openers(DefaultOpener)
            .Command("mit.party", static (frame, _) => AcrCommonCommands.ExecuteSelfOgcd(frame, Troubadour, JobId.Bard), MitPartySpec)
            .Command("util.sprint", static (frame, _) => AcrCommonCommands.ExecuteSelfOgcd(frame, Sprint, JobId.Bard), UtilSprintSpec)
            .OnEnter(_ => monitor.Reset())
            .OnUpdate((frame, _) => monitor.Observe(frame, static f => new StarterDebugMetrics(f.Encounter.InCombat == true, f.Player.Level)))
            .Resolver(ResolverLane.Gcd, "starter-gcd", (frame, context) => ResolveGcd(frame, context, monitor))
            .Resolver(ResolverLane.Ogcd, "starter-ogcd", (frame, context) => ResolveOgcd(frame, context, monitor));
    }

    private static ResolverResult ResolveGcd(
        ICombatFrame frame,
        IResolverContext context,
        AcrDebugMonitor<StarterDebugMetrics> monitor)
    {
        if (!RoutineGuard.TryActiveLevel(frame, JobId.Bard, 1, 100, out _))
            return ResolverResult.NoDecision;

        // 倒计时阶段由 v4 OpenerProgram 接管；脱战且无宿主主动攻击授权或敌方未进战时不主动开怪。
        if (OpenerStateQuery.WaitingForPull(frame) || !frame.ExecutionWindow.CanSubmitGcd)
            return ResolverResult.NoDecision;

        if (!TryCreateCombatContext(frame, context, out var ctx))
            return ResolverResult.NoDecision;

        var result = StarterGcdRules.Evaluate(in ctx, out var ruleId);
        if (ruleId is not null)
            monitor.Record(frame.Header.SampledAtMs, ResolverLane.Gcd, ruleId, in result);
        return result;
    }

    private static ResolverResult ResolveOgcd(
        ICombatFrame frame,
        IResolverContext context,
        AcrDebugMonitor<StarterDebugMetrics> monitor)
    {
        if (!RoutineGuard.TryActiveLevel(frame, JobId.Bard, 1, 100, out _))
            return ResolverResult.NoDecision;

        if (OpenerStateQuery.WaitingForPull(frame) || !frame.ExecutionWindow.CanSubmitOgcd)
            return ResolverResult.NoDecision;

        if (!TryCreateCombatContext(frame, context, out var ctx))
            return ResolverResult.NoDecision;

        var result = StarterOgcdRules.Evaluate(in ctx, out var ruleId);
        if (ruleId is not null)
            monitor.Record(frame.Header.SampledAtMs, ResolverLane.Ogcd, ruleId, in result);
        return result;
    }

    private static bool TryCreateCombatContext(ICombatFrame frame, IResolverContext context, out StarterContext ctx)
    {
        if (frame.Encounter.InCombat != true && !frame.IsProactiveAttack && !FrameQuery.IsCurrentTargetInCombat(frame))
        {
            ctx = default;
            return false;
        }

        // 安全读取布尔设置：即使设置未声明或类型为非布尔，也零异常回退到默认值。
        var burstEnabled = SettingQuery.ReadBoolOrDefault(context, BurstEnabledKey, true);

        if (!TargetQuery.TryAttackTarget(frame, out var target, out var nativeTargetObjectId, WeaponRangeYalms))
        {
            ctx = default;
            return false;
        }

        var actionTarget = ActionTarget.ForObjectId(nativeTargetObjectId ?? target.ObjectId);
        ctx = new StarterContext(frame, context, target, actionTarget, nativeTargetObjectId, burstEnabled);
        return true;
    }

    internal static bool TryReadyOnTarget(ICombatFrame frame, in ActionCatalogEntry entry, ulong? nativeTargetObjectId)
    {
        var state = FrameQuery.Action(frame, entry.Key);
        return ActionReadyQuery.TryReadyResolved(state, entry, frame.AoeDisabled, out var resolvedId)
            && (entry.RequiresReplacementResolution || resolvedId == entry.CanonicalId)
            && ActionReadyQuery.AcceptsNativeTarget(state, nativeTargetObjectId);
    }

    private readonly record struct StarterDebugMetrics(bool InCombat, byte? Level);
}
