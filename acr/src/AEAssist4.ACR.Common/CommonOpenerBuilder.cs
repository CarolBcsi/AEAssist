using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.ACR.Common;

/// <summary>
/// 面向包注册期的 v4 <see cref="OpenerProgram"/> 声明构建辅助：
/// 提供统一的倒计时步骤、进战步骤与标准短倒计时起手模板，消除各职业包重复样板（仅在注册期调用，运行时零分配）。
/// </summary>
public static class CommonOpenerBuilder
{
    /// <summary>默认 5 秒短倒计时轨道自动匹配下界（毫秒）。</summary>
    public const long DefaultShortTrackMinMs = 3_000;

    /// <summary>默认动态预读安全余量（毫秒）。</summary>
    public const long DefaultPrecastSafetyMarginMs = 100;

    /// <summary>构造动态预读倒计时步骤（由宿主按实际咏唱时间 + 延迟 + 安全余量 + 命中偏移自动计算起读时机）。</summary>
    public static CountdownStep DynamicPrecastStep(
        string stepId,
        ActionCatalogKey actionKey,
        long targetImpactOffsetMs = 0,
        long safetyMarginMs = DefaultPrecastSafetyMarginMs,
        OpenerTargetSpec target = default,
        OpenerCondition condition = default,
        bool isPullInitiator = true,
        OpenerStepFailurePolicy failurePolicy = OpenerStepFailurePolicy.Skip,
        int maxRetries = 1,
        OpenerStepHook? hook = null) =>
        new(
            stepId,
            OpenerActionRef.FromAction(actionKey),
            CountdownTriggerKind.DynamicPrecast,
            TriggerAtRemainingMs: targetImpactOffsetMs,
            ExpireBelowRemainingMs: 0,
            SafetyMarginMs: safetyMarginMs,
            Target: target,
            Condition: condition,
            IsPullInitiator: isPullInitiator,
            FailurePolicy: failurePolicy,
            MaxRetries: maxRetries,
            Hook: hook);

    /// <summary>构造动态预读倒计时步骤（按动作目录条目）。</summary>
    public static CountdownStep DynamicPrecastStep(
        string stepId,
        in ActionCatalogEntry action,
        long targetImpactOffsetMs = 0,
        long safetyMarginMs = DefaultPrecastSafetyMarginMs,
        OpenerTargetSpec target = default,
        OpenerCondition condition = default,
        bool isPullInitiator = true,
        OpenerStepFailurePolicy failurePolicy = OpenerStepFailurePolicy.Skip,
        int maxRetries = 1,
        OpenerStepHook? hook = null) =>
        DynamicPrecastStep(
            stepId,
            action.Key,
            targetImpactOffsetMs,
            safetyMarginMs,
            target,
            condition,
            isPullInitiator,
            failurePolicy,
            maxRetries,
            hook);

    /// <summary>构造固定倒计时区间触发步骤（剩余时间落入 <c>[expireBelowRemainingMs, triggerAtRemainingMs]</c> 时执行）。</summary>
    public static CountdownStep FixedWindowStep(
        string stepId,
        ActionCatalogKey actionKey,
        long triggerAtRemainingMs,
        long expireBelowRemainingMs = 0,
        OpenerTargetSpec target = default,
        OpenerCondition condition = default,
        bool isPullInitiator = false,
        OpenerStepFailurePolicy failurePolicy = OpenerStepFailurePolicy.Skip,
        int maxRetries = 1,
        OpenerStepHook? hook = null) =>
        new(
            stepId,
            OpenerActionRef.FromAction(actionKey),
            CountdownTriggerKind.FixedWindow,
            TriggerAtRemainingMs: triggerAtRemainingMs,
            ExpireBelowRemainingMs: expireBelowRemainingMs,
            SafetyMarginMs: 0,
            Target: target,
            Condition: condition,
            IsPullInitiator: isPullInitiator,
            FailurePolicy: failurePolicy,
            MaxRetries: maxRetries,
            Hook: hook);

    /// <summary>构造固定倒计时区间触发步骤（按动作目录条目）。</summary>
    public static CountdownStep FixedWindowStep(
        string stepId,
        in ActionCatalogEntry action,
        long triggerAtRemainingMs,
        long expireBelowRemainingMs = 0,
        OpenerTargetSpec target = default,
        OpenerCondition condition = default,
        bool isPullInitiator = false,
        OpenerStepFailurePolicy failurePolicy = OpenerStepFailurePolicy.Skip,
        int maxRetries = 1,
        OpenerStepHook? hook = null) =>
        FixedWindowStep(
            stepId,
            action.Key,
            triggerAtRemainingMs,
            expireBelowRemainingMs,
            target,
            condition,
            isPullInitiator,
            failurePolicy,
            maxRetries,
            hook);

    /// <summary>构造前一步确认后延迟触发的倒计时步骤（适用于连续画画、舞步、结印等串联准备动作）。</summary>
    public static CountdownStep AfterPreviousStep(
        string stepId,
        ActionCatalogKey actionKey,
        long minDelayMs = 0,
        long expireBelowRemainingMs = 0,
        OpenerTargetSpec target = default,
        OpenerCondition condition = default,
        bool isPullInitiator = false,
        OpenerStepFailurePolicy failurePolicy = OpenerStepFailurePolicy.Skip,
        int maxRetries = 1,
        OpenerStepHook? hook = null) =>
        new(
            stepId,
            OpenerActionRef.FromAction(actionKey),
            CountdownTriggerKind.AfterPreviousStep,
            TriggerAtRemainingMs: minDelayMs,
            ExpireBelowRemainingMs: expireBelowRemainingMs,
            SafetyMarginMs: 0,
            Target: target,
            Condition: condition,
            IsPullInitiator: isPullInitiator,
            FailurePolicy: failurePolicy,
            MaxRetries: maxRetries,
            Hook: hook);

    /// <summary>构造前一步确认后延迟触发的倒计时步骤（按动作目录条目）。</summary>
    public static CountdownStep AfterPreviousStep(
        string stepId,
        in ActionCatalogEntry action,
        long minDelayMs = 0,
        long expireBelowRemainingMs = 0,
        OpenerTargetSpec target = default,
        OpenerCondition condition = default,
        bool isPullInitiator = false,
        OpenerStepFailurePolicy failurePolicy = OpenerStepFailurePolicy.Skip,
        int maxRetries = 1,
        OpenerStepHook? hook = null) =>
        AfterPreviousStep(
            stepId,
            action.Key,
            minDelayMs,
            expireBelowRemainingMs,
            target,
            condition,
            isPullInitiator,
            failurePolicy,
            maxRetries,
            hook);

    /// <summary>构造 0 秒拉怪/提前量触发的倒计时步骤（如标准舞步结束、水遁或坦克远程开怪）。</summary>
    public static CountdownStep AtPullStep(
        string stepId,
        ActionCatalogKey actionKey,
        long pullLeadMs = 0,
        OpenerTargetSpec target = default,
        OpenerCondition condition = default,
        bool isPullInitiator = true,
        OpenerStepFailurePolicy failurePolicy = OpenerStepFailurePolicy.Skip,
        int maxRetries = 1,
        OpenerStepHook? hook = null) =>
        new(
            stepId,
            OpenerActionRef.FromAction(actionKey),
            CountdownTriggerKind.AtPull,
            TriggerAtRemainingMs: pullLeadMs,
            ExpireBelowRemainingMs: 0,
            SafetyMarginMs: 0,
            Target: target,
            Condition: condition,
            IsPullInitiator: isPullInitiator,
            FailurePolicy: failurePolicy,
            MaxRetries: maxRetries,
            Hook: hook);

    /// <summary>构造 0 秒拉怪/提前量触发的倒计时步骤（按动作目录条目）。</summary>
    public static CountdownStep AtPullStep(
        string stepId,
        in ActionCatalogEntry action,
        long pullLeadMs = 0,
        OpenerTargetSpec target = default,
        OpenerCondition condition = default,
        bool isPullInitiator = true,
        OpenerStepFailurePolicy failurePolicy = OpenerStepFailurePolicy.Skip,
        int maxRetries = 1,
        OpenerStepHook? hook = null) =>
        AtPullStep(
            stepId,
            action.Key,
            pullLeadMs,
            target,
            condition,
            isPullInitiator,
            failurePolicy,
            maxRetries,
            hook);

    /// <summary>构造倒计时预吃爆发药步骤（默认挂载 <see cref="OpenerCondition.PotionEnabled"/> 且指向自身）。</summary>
    public static CountdownStep PotionStep(
        string stepId = "pre-potion",
        long triggerAtRemainingMs = 2_500,
        long expireBelowRemainingMs = 800,
        OpenerCondition? condition = null,
        OpenerStepFailurePolicy failurePolicy = OpenerStepFailurePolicy.Skip,
        int maxRetries = 1,
        OpenerStepHook? hook = null) =>
        new(
            stepId,
            OpenerActionRef.Potion(),
            CountdownTriggerKind.FixedWindow,
            TriggerAtRemainingMs: triggerAtRemainingMs,
            ExpireBelowRemainingMs: expireBelowRemainingMs,
            SafetyMarginMs: 0,
            Target: OpenerTargetSpec.Self,
            Condition: condition ?? OpenerCondition.PotionEnabled,
            IsPullInitiator: false,
            FailurePolicy: failurePolicy,
            MaxRetries: maxRetries,
            Hook: hook);

    /// <summary>构造进战起手动作步骤（默认继承模块级 <see cref="ManualDeviationPolicy.HandBackToRotation"/> 与按槽位机制让渡策略）。</summary>
    public static OpeningStep OpeningActionStep(
        string stepId,
        ActionCatalogKey actionKey,
        OpenerActionRef? fallbackAction = null,
        WeaveTiming weave = WeaveTiming.Asap,
        long? delayUntilGcdRemainingMs = null,
        OpenerTargetSpec target = default,
        int? gcdAnchor = null,
        bool holdGcdCycle = false,
        OpenerCondition condition = default,
        MechanicsYieldPolicy? mechanicsYield = null,
        ManualDeviationPolicy? manualDeviation = null,
        OpenerStepFailurePolicy failurePolicy = OpenerStepFailurePolicy.Retry,
        int maxRetries = 2,
        long stepTimeoutMs = 2_500,
        OpenerStepHook? hook = null) =>
        new(
            stepId,
            OpenerActionRef.FromAction(actionKey),
            FallbackAction: fallbackAction,
            Weave: weave,
            DelayUntilGcdRemainingMs: delayUntilGcdRemainingMs,
            Target: target,
            GcdAnchor: gcdAnchor,
            HoldGcdCycle: holdGcdCycle,
            Condition: condition,
            MechanicsYield: mechanicsYield,
            ManualDeviation: manualDeviation,
            FailurePolicy: failurePolicy,
            MaxRetries: maxRetries,
            StepTimeoutMs: stepTimeoutMs,
            Hook: hook);

    /// <summary>构造进战起手动作步骤（按动作目录条目）。</summary>
    public static OpeningStep OpeningActionStep(
        string stepId,
        in ActionCatalogEntry action,
        OpenerActionRef? fallbackAction = null,
        WeaveTiming weave = WeaveTiming.Asap,
        long? delayUntilGcdRemainingMs = null,
        OpenerTargetSpec target = default,
        int? gcdAnchor = null,
        bool holdGcdCycle = false,
        OpenerCondition condition = default,
        MechanicsYieldPolicy? mechanicsYield = null,
        ManualDeviationPolicy? manualDeviation = null,
        OpenerStepFailurePolicy failurePolicy = OpenerStepFailurePolicy.Retry,
        int maxRetries = 2,
        long stepTimeoutMs = 2_500,
        OpenerStepHook? hook = null) =>
        OpeningActionStep(
            stepId,
            action.Key,
            fallbackAction,
            weave,
            delayUntilGcdRemainingMs,
            target,
            gcdAnchor,
            holdGcdCycle,
            condition,
            mechanicsYield,
            manualDeviation,
            failurePolicy,
            maxRetries,
            stepTimeoutMs,
            hook);

    /// <summary>构造进战起手爆发药步骤（默认挂载 <see cref="OpenerCondition.PotionEnabled"/> 且超时跳过不卡轴）。</summary>
    public static OpeningStep OpeningPotionStep(
        string stepId = "opening-potion",
        WeaveTiming weave = WeaveTiming.Asap,
        long? delayUntilGcdRemainingMs = null,
        OpenerCondition? condition = null,
        OpenerStepFailurePolicy failurePolicy = OpenerStepFailurePolicy.Skip,
        int maxRetries = 1,
        long stepTimeoutMs = 2_000,
        OpenerStepHook? hook = null) =>
        new(
            stepId,
            OpenerActionRef.Potion(),
            Weave: weave,
            DelayUntilGcdRemainingMs: delayUntilGcdRemainingMs,
            Target: OpenerTargetSpec.Self,
            Condition: condition ?? OpenerCondition.PotionEnabled,
            FailurePolicy: failurePolicy,
            MaxRetries: maxRetries,
            StepTimeoutMs: stepTimeoutMs,
            Hook: hook);

    /// <summary>构造单条倒计时档位轨道。</summary>
    public static CountdownTrack Track(
        string trackId,
        long minStartCountdownMs,
        long? maxStartCountdownMs,
        params CountdownStep[] steps) =>
        new(trackId, minStartCountdownMs, maxStartCountdownMs, steps);

    /// <summary>构造 0 秒兜底轨道（无倒计时或超短倒计时时默认直接交还常规循环，也可附加 0 秒开怪步）。</summary>
    public static CountdownTrack ZeroSecondTrack(
        string trackId = "0s",
        long? maxStartCountdownMs = DefaultShortTrackMinMs - 1,
        params CountdownStep[] steps) =>
        new(trackId, 0, maxStartCountdownMs, steps);

    /// <summary>
    /// 构建标准短倒计时动态预读起手方案（<c>5s</c> 轨道含可选预吃爆发药 + 动态预读技能，加 <c>0s</c> 兜底轨道），
    /// 适用于治疗、法系与带预读技能的坦克职业。
    /// </summary>
    public static OpenerProgram StandardShortPrecastOpener(
        string id,
        string displayNameKey,
        in ActionCatalogEntry precastAction,
        bool includePotion = false,
        long potionTriggerAtMs = 3_200,
        long potionExpireBelowMs = 2_000,
        long shortTrackMinMs = DefaultShortTrackMinMs,
        long targetImpactOffsetMs = 0,
        long safetyMarginMs = DefaultPrecastSafetyMarginMs,
        OpenerTargetSpec target = default,
        OpenerCondition precastCondition = default,
        ActionCatalogEntry? zeroSecondPullAction = null,
        CombatOpeningModule? combatOpening = null,
        string? descriptionKey = null,
        int minLevel = 1,
        int maxLevel = 100,
        bool isDefault = true)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(shortTrackMinMs, 1L);

        var precastStep = DynamicPrecastStep(
            "precast",
            in precastAction,
            targetImpactOffsetMs,
            safetyMarginMs,
            target,
            precastCondition,
            isPullInitiator: true);

        CountdownStep[] shortSteps = includePotion
            ? [PotionStep("pre-potion", potionTriggerAtMs, potionExpireBelowMs), precastStep]
            : [precastStep];

        CountdownStep[] zeroSteps = zeroSecondPullAction is { } pullAction
            ? [AtPullStep("pull-0s", in pullAction, pullLeadMs: 0, target: target, condition: precastCondition, isPullInitiator: true)]
            : [];

        var countdown = new CountdownModule(
        [
            Track("5s", shortTrackMinMs, null, shortSteps),
            ZeroSecondTrack("0s", shortTrackMinMs - 1, zeroSteps),
        ]);

        return OpenerProgram.Create(
            id,
            displayNameKey,
            countdown,
            combatOpening,
            descriptionKey,
            minLevel,
            maxLevel,
            isDefault);
    }

    /// <summary>
    /// 构建标准 0 秒瞬发拉怪起手方案（<c>5s</c> 轨道含可选预吃爆发药 + 归零拉怪技能，加 <c>0s</c> 兜底轨道），
    /// 适用于无需读条预读的坦克、近战与远敏职业。
    /// </summary>
    public static OpenerProgram StandardAtPullOpener(
        string id,
        string displayNameKey,
        in ActionCatalogEntry pullAction,
        bool includePotion = false,
        long potionTriggerAtMs = 2_000,
        long potionExpireBelowMs = 500,
        long shortTrackMinMs = DefaultShortTrackMinMs,
        long pullLeadMs = 0,
        OpenerTargetSpec target = default,
        OpenerCondition pullCondition = default,
        bool includeZeroSecondPull = false,
        CombatOpeningModule? combatOpening = null,
        string? descriptionKey = null,
        int minLevel = 1,
        int maxLevel = 100,
        bool isDefault = true)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(shortTrackMinMs, 1L);

        var pullStep = AtPullStep(
            "pull",
            in pullAction,
            pullLeadMs,
            target,
            pullCondition,
            isPullInitiator: true);

        CountdownStep[] shortSteps = includePotion
            ? [PotionStep("pre-potion", potionTriggerAtMs, potionExpireBelowMs), pullStep]
            : [pullStep];

        CountdownStep[] zeroSteps = includeZeroSecondPull
            ? [AtPullStep("pull-0s", in pullAction, pullLeadMs: 0, target: target, condition: pullCondition, isPullInitiator: true)]
            : [];

        var countdown = new CountdownModule(
        [
            Track("5s", shortTrackMinMs, null, shortSteps),
            ZeroSecondTrack("0s", shortTrackMinMs - 1, zeroSteps),
        ]);

        return OpenerProgram.Create(
            id,
            displayNameKey,
            countdown,
            combatOpening,
            descriptionKey,
            minLevel,
            maxLevel,
            isDefault);
    }
}
