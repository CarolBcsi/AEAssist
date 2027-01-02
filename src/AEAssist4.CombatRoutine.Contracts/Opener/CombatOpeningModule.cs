namespace AEAssist4.CombatRoutine.Contracts;

/// <summary>子模块 B：进战后前 N 步起手编排（N &lt;= 40；N = 0 合法，表示开怪当帧立即交还常规循环）。</summary>
public sealed record CombatOpeningModule(
    // 进战起手步骤序列（最多 40 步）。
    IReadOnlyList<OpeningStep> Steps,
    // 常规循环协同/回退模式（默认遇机制阻断单帧让渡）。
    OpeningFallbackMode FallbackMode = OpeningFallbackMode.YieldOnMechanicsBlock,
    // 进战起手期间不匹配手动 GCD 的默认处理策略（锁定默认 HandBackToRotation）。
    ManualDeviationPolicy DefaultManualDeviation = ManualDeviationPolicy.HandBackToRotation,
    // 进战起手最大持续时间上限（毫秒）。
    long MaxDurationMs = 35_000,
    // 倒计时提前抢开时进入进战起手的起始步骤索引。
    int EarlyPullEntryStepIndex = 0,
    // 机制单帧让渡累计上限（毫秒）；超出后安全交还常规循环。
    long MaxMechanicsYieldMs = 5_000,
    // PauseAndResume 模式下允许暂挂的最大手动插入 GCD 数。
    int MaxPauseInsertedGcds = 2)
{
    /// <summary>不可变进战起手步骤列表（构造时深拷贝为契约侧只读视图）。</summary>
    public IReadOnlyList<OpeningStep> Steps { get; } =
        Steps is null ? [] : Array.AsReadOnly(Steps.ToArray());

    internal CombatOpeningModule CloneForFreeze()
    {
        var steps = new OpeningStep[Steps.Count];
        for (var i = 0; i < Steps.Count; i++)
            steps[i] = Steps[i] with { };
        return new CombatOpeningModule(
            steps,
            FallbackMode,
            DefaultManualDeviation,
            MaxDurationMs,
            EarlyPullEntryStepIndex,
            MaxMechanicsYieldMs,
            MaxPauseInsertedGcds);
    }

    internal void ClearDelegates()
    {
        for (var i = 0; i < Steps.Count; i++)
            Steps[i].ClearHook();
    }
}

/// <summary>单条进战起手步骤声明。</summary>
public sealed record OpeningStep(
    // 步骤标识（模块内唯一）。
    string StepId,
    // 主动作引用。
    OpenerActionRef Action,
    // 遭遇机制或走位阻断时的可选替代动作引用。
    OpenerActionRef? FallbackAction = null,
    // 能力技插槽时机。
    WeaveTiming Weave = WeaveTiming.Asap,
    // 可选延迟至 GCD 剩余不高于指定毫秒数再提交。
    long? DelayUntilGcdRemainingMs = null,
    // 目标规格（默认 CurrentTarget）。
    OpenerTargetSpec Target = default,
    // InterleaveResolver 稀疏交错模式下的相对 GCD 锚点（0 基）。
    int? GcdAnchor = null,
    // 是否在提交前关闭当前 GCD 周期的其余动作窗口。
    bool HoldGcdCycle = false,
    // 零分配声明式准入条件。
    OpenerCondition Condition = default,
    // 机制阻断让渡策略；null 时按槽位取默认（GCD -> YieldToCandidateResolver，oGCD -> PauseStepWait）。
    MechanicsYieldPolicy? MechanicsYield = null,
    // 不匹配手动 GCD 偏离策略；null 时继承 CombatOpeningModule.DefaultManualDeviation（默认 HandBackToRotation）。
    ManualDeviationPolicy? ManualDeviation = null,
    // 步骤失败或超时后的处理策略。
    OpenerStepFailurePolicy FailurePolicy = OpenerStepFailurePolicy.Retry,
    // 最大重试次数。
    int MaxRetries = 2,
    // 单步超时时长（毫秒）。
    long StepTimeoutMs = 2_500,
    // 可选零分配动态步骤钩子。
    OpenerStepHook? Hook = null)
{
    private OpenerStepHook? _hook = Hook;

    /// <summary>可选零分配动态步骤钩子。</summary>
    public OpenerStepHook? Hook { get => _hook; init => _hook = value; }

    internal void ClearHook() => _hook = null;
}
