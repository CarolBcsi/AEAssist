namespace AEAssist4.CombatRoutine.Contracts;

/// <summary>命名命令的返回结果。</summary>
public enum NamedCommandOutcome : byte
{
    /// <summary>命令已完成（可以什么都没做，如只打一行日志）。消费本次按键。</summary>
    Completed,
    /// <summary>命令被拒绝。不消费本次按键，宿主继续尝试同键的下一候选。</summary>
    Rejected,
    /// <summary>提交一个动作意图。</summary>
    Execute,
    /// <summary>请求框架临时关闭自动爆发。</summary>
    SuppressBurst
}

/// <summary>命名命令声明。</summary>
public readonly record struct Command(
    // 命令名（如 "burst"）。
    string Name)
{
    /// <summary>可选命令元数据与参数规格；未声明时为 null。</summary>
    public CommandSpec? Spec { get; init; }
}

/// <summary>命名命令回调的返回值。只有 Execute 会提交动作，且由宿主包装成 forced 请求进入调度。</summary>
public readonly record struct NamedCommandResult(
    // 结果。
    NamedCommandOutcome Outcome,
    // Execute 时要提交的动作意图。
    ActionIntent Intent = default)
{
    /// <summary>临时关闭自动爆发的毫秒数。</summary>
    public long BurstSuppressionMs { get; init; }

    /// <summary>命令完成：已处理，但故意不产生动作（打日志、发 IPC、写命名事实）。</summary>
    public static NamedCommandResult Completed => new(NamedCommandOutcome.Completed);
    /// <summary>命令被拒绝。</summary>
    public static NamedCommandResult Rejected => new(NamedCommandOutcome.Rejected);
    /// <summary>提交一个动作意图；目标可以由 handler 在按下这一刻从帧里算出来。</summary>
    public static NamedCommandResult Execute(ActionIntent value) => new(NamedCommandOutcome.Execute, value);
    /// <summary>请求框架在指定时长内关闭自动爆发。</summary>
    public static NamedCommandResult SuppressBurstFor(long durationMs) =>
        new(NamedCommandOutcome.SuppressBurst) { BurstSuppressionMs = durationMs };
}
