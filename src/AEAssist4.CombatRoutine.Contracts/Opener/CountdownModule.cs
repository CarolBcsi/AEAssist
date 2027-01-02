namespace AEAssist4.CombatRoutine.Contracts;

/// <summary>子模块 A：多档倒计时轨道编排。</summary>
public sealed record CountdownModule(
    // 多条倒计时档位轨道（按 MinStartCountdownMs 严格单调且区间非重叠）。
    IReadOnlyList<CountdownTrack> Tracks)
{
    /// <summary>不可变倒计时轨道列表（构造时深拷贝为契约侧只读视图）。</summary>
    public IReadOnlyList<CountdownTrack> Tracks { get; } =
        Tracks is null ? [] : Array.AsReadOnly(Tracks.ToArray());

    internal CountdownModule CloneForFreeze()
    {
        var tracks = new CountdownTrack[Tracks.Count];
        for (var i = 0; i < Tracks.Count; i++)
            tracks[i] = Tracks[i].CloneForFreeze();
        return new CountdownModule(tracks);
    }

    internal void ClearDelegates()
    {
        for (var i = 0; i < Tracks.Count; i++)
            Tracks[i].ClearDelegates();
    }
}

/// <summary>单条倒计时档位轨道（如 21s / 15s / 10s / 5s / 0s）。</summary>
public sealed record CountdownTrack(
    // 轨道标识（模块内唯一，如 "21s"、"15s"、"5s"、"0s"）。
    string TrackId,
    // 自动匹配倒计时总时长下界（毫秒）。
    long MinStartCountdownMs,
    // 自动匹配倒计时总时长上界（毫秒）；null 表示无显式上界。
    long? MaxStartCountdownMs,
    // 轨道内按序声明的倒计时步骤。
    IReadOnlyList<CountdownStep> Steps)
{
    /// <summary>不可变倒计时步骤列表（构造时深拷贝为契约侧只读视图）。</summary>
    public IReadOnlyList<CountdownStep> Steps { get; } =
        Steps is null ? [] : Array.AsReadOnly(Steps.ToArray());

    internal CountdownTrack CloneForFreeze()
    {
        var steps = new CountdownStep[Steps.Count];
        for (var i = 0; i < Steps.Count; i++)
            steps[i] = Steps[i] with { };
        return new CountdownTrack(TrackId, MinStartCountdownMs, MaxStartCountdownMs, steps);
    }

    internal void ClearDelegates()
    {
        for (var i = 0; i < Steps.Count; i++)
            Steps[i].ClearHook();
    }
}

/// <summary>单条倒计时步骤声明。</summary>
public sealed record CountdownStep(
    // 步骤标识（轨道内唯一）。
    string StepId,
    // 统一动作引用。
    OpenerActionRef Action,
    // 触发模式。
    CountdownTriggerKind TriggerKind,
    // FixedWindow: 触发上限；DynamicPrecast: 目标命中偏移；AfterPreviousStep: 前步确认后延迟；AtPull: 拉怪提前量（毫秒）。
    long TriggerAtRemainingMs = 0,
    // 低于此剩余时间则跳过该过期准备步（毫秒）。
    long ExpireBelowRemainingMs = 0,
    // DynamicPrecast 安全余量（毫秒）。
    long SafetyMarginMs = 100,
    // 目标规格（默认 CurrentTarget）。
    OpenerTargetSpec Target = default,
    // 零分配声明式准入条件。
    OpenerCondition Condition = default,
    // 是否为拉怪启动步（标记开怪意图，配合提前抢开收据去重）。
    bool IsPullInitiator = false,
    // 失败策略（倒计时步默认 Skip）。
    OpenerStepFailurePolicy FailurePolicy = OpenerStepFailurePolicy.Skip,
    // 最大重试次数。
    int MaxRetries = 1,
    // 可选零分配动态步骤钩子。
    OpenerStepHook? Hook = null)
{
    private OpenerStepHook? _hook = Hook;

    /// <summary>可选零分配动态步骤钩子。</summary>
    public OpenerStepHook? Hook { get => _hook; init => _hook = value; }

    internal void ClearHook() => _hook = null;
}
