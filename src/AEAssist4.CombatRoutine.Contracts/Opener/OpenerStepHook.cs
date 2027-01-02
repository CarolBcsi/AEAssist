namespace AEAssist4.CombatRoutine.Contracts;

/// <summary>起手动态步骤钩子的返回决策种类。</summary>
public enum OpenerHookOutcome : byte
{
    /// <summary>提交钩子返回的动作意图。</summary>
    Execute = 0,

    /// <summary>跳过当前起手步骤并推进至下一步。</summary>
    Skip = 1,

    /// <summary>本帧保持等待，不提交动作也不推进。</summary>
    Wait = 2,

    /// <summary>仅本帧让渡给常规纯优先级 Resolver（含候选与前瞻路径），下一帧继续当前步。</summary>
    YieldToResolverThisFrame = 3,

    /// <summary>提前完成起手并在当帧交还常规纯优先级循环。</summary>
    CompleteOpener = 4
}

/// <summary>起手动态步骤钩子的返回值（零分配纯值）。</summary>
public readonly record struct OpenerHookResult(
    // 钩子决策结果。
    OpenerHookOutcome Outcome,
    // Outcome=Execute 时提交的动作意图。
    ActionIntent Intent = default)
{
    /// <summary>提交指定动作意图。</summary>
    public static OpenerHookResult Execute(ActionIntent intent) => new(OpenerHookOutcome.Execute, intent);

    /// <summary>跳过本步。</summary>
    public static OpenerHookResult Skip => new(OpenerHookOutcome.Skip);

    /// <summary>本帧等待。</summary>
    public static OpenerHookResult Wait => new(OpenerHookOutcome.Wait);

    /// <summary>本帧让渡给常规 Resolver。</summary>
    public static OpenerHookResult YieldToResolverThisFrame => new(OpenerHookOutcome.YieldToResolverThisFrame);

    /// <summary>结束起手并交还常规循环。</summary>
    public static OpenerHookResult CompleteOpener => new(OpenerHookOutcome.CompleteOpener);
}

/// <summary>
/// 起手动态步骤钩子的栈上只读上下文（零堆分配，仅在当前回调内有效，不得跨帧保留）。
/// </summary>
public readonly ref struct OpenerStepContext
{
    /// <summary>构造起手步骤钩子上下文。</summary>
    public OpenerStepContext(
        ICombatFrame frame,
        DecisionSettingsRead settings,
        int stepIndex,
        string stepId,
        int gcdElapsedCount,
        OpenerPhase phase,
        long executionEpoch = 0,
        InvocationIdentity invocation = default)
    {
        Frame = frame;
        Settings = settings;
        StepIndex = stepIndex;
        StepId = stepId;
        GcdElapsedCount = gcdElapsedCount;
        Phase = phase;
        ExecutionEpoch = executionEpoch;
        Invocation = invocation;
    }

    /// <summary>当前战斗帧只读快照。</summary>
    public ICombatFrame Frame { get; }

    /// <summary>当前帧强类型只读设置读取面（缺失或类型不符抛 <see cref="SettingAccessException"/>）。</summary>
    public DecisionSettingsRead Settings { get; }

    /// <summary>当前步骤在所属模块/轨道中的 0 基索引。</summary>
    public int StepIndex { get; }

    /// <summary>当前步骤稳定标识。</summary>
    public string StepId { get; }

    /// <summary>进入进战起手以来已经过的 GCD 计数。</summary>
    public int GcdElapsedCount { get; }

    /// <summary>起手运行时当前所处阶段。</summary>
    public OpenerPhase Phase { get; }

    /// <summary>当前帧执行 epoch。</summary>
    public long ExecutionEpoch { get; }

    /// <summary>当前回调调用身份（<see cref="InvocationKind.OpenerHook"/>）。</summary>
    public InvocationIdentity Invocation { get; }
}

/// <summary>可选零分配起手动态步骤钩子委托（用于触发、量谱或站位分支）。</summary>
public delegate OpenerHookResult OpenerStepHook(in OpenerStepContext context);
