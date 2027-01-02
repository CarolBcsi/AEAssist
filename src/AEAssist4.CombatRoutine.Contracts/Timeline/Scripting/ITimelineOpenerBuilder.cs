namespace AEAssist4.CombatRoutine.Contracts;

/// <summary>职业时间轴脚本中声明起手定制（完整、分模块、预设或禁用）的构建器。</summary>
public interface ITimelineOpenerBuilder
{
    /// <summary>将本条起手定制绑定到已声明的受控策略选项及其取值。</summary>
    ITimelineOpenerBuilder ForOption(string optionKey, string optionValue);

    /// <summary>指定使用 ACR 内置的具名起手预设。</summary>
    ITimelineOpenerBuilder UsePreset(string presetId);

    /// <summary>显式继承下层起手解析结果。</summary>
    ITimelineOpenerBuilder Inherit();

    /// <summary>显式禁用起手（直接进入纯优先级循环）。</summary>
    ITimelineOpenerBuilder Disable();

    /// <summary>将倒计时子模块覆写为指定的 ACR 预设倒计时轨道。</summary>
    ITimelineOpenerBuilder CountdownPreset(string presetId);

    /// <summary>倒计时子模块继承下层解析结果。</summary>
    ITimelineOpenerBuilder CountdownInherit();

    /// <summary>禁用倒计时子模块。</summary>
    ITimelineOpenerBuilder CountdownDisable();

    /// <summary>通过具名静态方法组配置自定义倒计时子模块。</summary>
    ITimelineOpenerBuilder Countdown(Action<ITimelineCountdownBuilder> configure);

    /// <summary>进入链式自定义倒计时子模块构建器（无需传委托）。</summary>
    ITimelineCountdownBuilder Countdown();

    /// <summary>将进战起手子模块覆写为指定的 ACR 预设进战起手。</summary>
    ITimelineOpenerBuilder CombatOpeningPreset(string presetId);

    /// <summary>进战起手子模块继承下层解析结果。</summary>
    ITimelineOpenerBuilder CombatOpeningInherit();

    /// <summary>禁用进战起手子模块（开怪即交还常规循环）。</summary>
    ITimelineOpenerBuilder CombatOpeningDisable();

    /// <summary>通过具名静态方法组配置自定义进战起手子模块。</summary>
    ITimelineOpenerBuilder CombatOpening(Action<ITimelineCombatOpeningBuilder> configure);

    /// <summary>进入链式自定义进战起手子模块构建器（无需传委托）。</summary>
    ITimelineCombatOpeningBuilder CombatOpening();
}

/// <summary>时间轴自定义倒计时子模块构建器。</summary>
public interface ITimelineCountdownBuilder
{
    /// <summary>声明一条倒计时档位轨道并返回轨道步骤构建器。</summary>
    ITimelineCountdownTrackBuilder Track(string trackId, long minStartCountdownMs, long? maxStartCountdownMs = null);

    /// <summary>声明一条倒计时档位轨道并通过具名静态方法组配置步骤。</summary>
    ITimelineCountdownBuilder Track(
        string trackId,
        long minStartCountdownMs,
        long? maxStartCountdownMs,
        Action<ITimelineCountdownTrackBuilder> configure);

    /// <summary>结束倒计时子模块配置并返回上层起手构建器。</summary>
    ITimelineOpenerBuilder Done();
}

/// <summary>时间轴单条倒计时轨道的步骤构建器。</summary>
public interface ITimelineCountdownTrackBuilder
{
    /// <summary>追加一条完整声明的倒计时步骤。</summary>
    ITimelineCountdownTrackBuilder Step(CountdownStep step);

    /// <summary>追加一条统一动作引用的倒计时步骤。</summary>
    ITimelineCountdownTrackBuilder Step(
        string stepId,
        OpenerActionRef action,
        CountdownTriggerKind triggerKind,
        long triggerAtRemainingMs = 0,
        long expireBelowRemainingMs = 0,
        long safetyMarginMs = 100,
        OpenerTargetSpec target = default,
        OpenerCondition condition = default,
        bool isPullInitiator = false,
        OpenerStepFailurePolicy failurePolicy = OpenerStepFailurePolicy.Skip,
        int maxRetries = 1,
        OpenerStepHook? hook = null);

    /// <summary>追加一条引用动作目录键的倒计时步骤。</summary>
    ITimelineCountdownTrackBuilder ActionStep(
        string stepId,
        string actionKey,
        CountdownTriggerKind triggerKind,
        long triggerAtRemainingMs = 0,
        long expireBelowRemainingMs = 0,
        long safetyMarginMs = 100,
        OpenerTargetSpec target = default,
        OpenerCondition condition = default,
        bool isPullInitiator = false,
        OpenerStepFailurePolicy failurePolicy = OpenerStepFailurePolicy.Skip,
        int maxRetries = 1,
        OpenerStepHook? hook = null);

    /// <summary>追加一条引用命名命令的倒计时步骤。</summary>
    ITimelineCountdownTrackBuilder CommandStep(
        string stepId,
        string commandName,
        CountdownTriggerKind triggerKind,
        long triggerAtRemainingMs = 0,
        long expireBelowRemainingMs = 0,
        OpenerCondition condition = default,
        OpenerStepFailurePolicy failurePolicy = OpenerStepFailurePolicy.Skip,
        int maxRetries = 1);

    /// <summary>追加一条倒计时爆发药步骤。</summary>
    ITimelineCountdownTrackBuilder PotionStep(
        string stepId,
        CountdownTriggerKind triggerKind,
        long triggerAtRemainingMs = 0,
        long expireBelowRemainingMs = 0,
        OpenerCondition condition = default,
        OpenerStepFailurePolicy failurePolicy = OpenerStepFailurePolicy.Skip,
        int maxRetries = 1);

    /// <summary>结束当前倒计时轨道配置并返回倒计时构建器。</summary>
    ITimelineCountdownBuilder EndTrack();
}

/// <summary>时间轴自定义进战起手子模块构建器。</summary>
public interface ITimelineCombatOpeningBuilder
{
    /// <summary>设置常规循环协同/回退模式。</summary>
    ITimelineCombatOpeningBuilder FallbackMode(OpeningFallbackMode mode);

    /// <summary>设置不匹配手动 GCD 的默认偏离处理策略（默认 <see cref="ManualDeviationPolicy.HandBackToRotation"/>）。</summary>
    ITimelineCombatOpeningBuilder DefaultManualDeviation(ManualDeviationPolicy policy);

    /// <summary>设置进战起手最大持续时间上限（毫秒）。</summary>
    ITimelineCombatOpeningBuilder MaxDurationMs(long maxDurationMs);

    /// <summary>设置提前抢开时的起始步骤索引。</summary>
    ITimelineCombatOpeningBuilder EarlyPullEntryStepIndex(int stepIndex);

    /// <summary>设置机制单帧让渡累计上限（毫秒）。</summary>
    ITimelineCombatOpeningBuilder MaxMechanicsYieldMs(long maxYieldMs);

    /// <summary>设置 PauseAndResume 模式下允许暂挂的最大手动插入 GCD 数。</summary>
    ITimelineCombatOpeningBuilder MaxPauseInsertedGcds(int maxInsertedGcds);

    /// <summary>追加一条完整声明的进战起手步骤。</summary>
    ITimelineCombatOpeningBuilder Step(OpeningStep step);

    /// <summary>追加一条引用动作目录键的进战起手步骤。</summary>
    ITimelineCombatOpeningBuilder ActionStep(
        string stepId,
        string actionKey,
        WeaveTiming weave = WeaveTiming.Asap,
        OpenerTargetSpec target = default,
        int? gcdAnchor = null,
        bool holdGcdCycle = false,
        OpenerCondition condition = default,
        MechanicsYieldPolicy? mechanicsYield = null,
        ManualDeviationPolicy? manualDeviation = null,
        OpenerStepFailurePolicy failurePolicy = OpenerStepFailurePolicy.Retry,
        int maxRetries = 2,
        long stepTimeoutMs = 2_500,
        OpenerStepHook? hook = null);

    /// <summary>追加一条引用命名命令的进战起手步骤。</summary>
    ITimelineCombatOpeningBuilder CommandStep(
        string stepId,
        string commandName,
        WeaveTiming weave = WeaveTiming.Asap,
        int? gcdAnchor = null,
        OpenerCondition condition = default,
        MechanicsYieldPolicy? mechanicsYield = null,
        OpenerStepFailurePolicy failurePolicy = OpenerStepFailurePolicy.Retry,
        int maxRetries = 2,
        long stepTimeoutMs = 2_500);

    /// <summary>追加一条爆发药进战起手步骤。</summary>
    ITimelineCombatOpeningBuilder PotionStep(
        string stepId,
        WeaveTiming weave = WeaveTiming.Asap,
        int? gcdAnchor = null,
        OpenerCondition condition = default,
        OpenerStepFailurePolicy failurePolicy = OpenerStepFailurePolicy.Skip,
        int maxRetries = 1,
        long stepTimeoutMs = 2_500);

    /// <summary>结束进战起手子模块配置并返回上层起手构建器。</summary>
    ITimelineOpenerBuilder Done();
}
