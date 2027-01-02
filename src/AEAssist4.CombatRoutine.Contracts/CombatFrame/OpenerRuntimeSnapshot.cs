namespace AEAssist4.CombatRoutine.Contracts;

/// <summary>当前生效起手的来源分类。</summary>
public enum OpenerSourceKind : byte
{
    /// <summary>未启用起手（直接运行纯优先级循环）。</summary>
    None = 0,

    /// <summary>ACR 内置起手预设。</summary>
    AcrPreset = 1,

    /// <summary>用户在宿主配置的自定义起手。</summary>
    UserCustom = 2,

    /// <summary>当前活跃职业时间轴覆盖的起手。</summary>
    Timeline = 3
}

/// <summary>宿主起手运行时当前所处阶段。</summary>
public enum OpenerPhase : byte
{
    /// <summary>未激活。</summary>
    Inactive = 0,

    /// <summary>倒计时子模块执行中。</summary>
    Countdown = 1,

    /// <summary>进战前 N 步起手执行中。</summary>
    CombatOpening = 2,

    /// <summary>已正常完成全部步骤。</summary>
    Completed = 3,

    /// <summary>已交还常规纯优先级循环（如手动偏离、让渡超限或步骤策略交还）。</summary>
    HandedBack = 4,

    /// <summary>因取消、死亡、脱战或异常中止。</summary>
    Aborted = 5
}

/// <summary>用户配置的倒计时起手档位选择模式。</summary>
public enum OpenerCountdownMode : byte
{
    /// <summary>自动按初始倒计时长度匹配最高兼容轨道（默认）。</summary>
    Auto = 0,

    /// <summary>固定使用 21 秒倒计时轨道。</summary>
    Fixed21s = 1,

    /// <summary>固定使用 15 秒倒计时轨道。</summary>
    Fixed15s = 2,

    /// <summary>固定使用 10 秒倒计时轨道。</summary>
    Fixed10s = 3,

    /// <summary>固定使用 5 秒倒计时轨道。</summary>
    Fixed5s = 4,

    /// <summary>固定使用 0 秒倒计时轨道（跳过倒计时准备）。</summary>
    Fixed0s = 5,

    /// <summary>关闭倒计时子模块。</summary>
    Off = 6
}

/// <summary>起手运行时的帧内零分配只读状态快照。</summary>
public readonly record struct OpenerRuntimeSnapshot(
    // 当前阶段。
    OpenerPhase Phase,
    // 当前生效来源。
    OpenerSourceKind Source,
    // 当前生效起手方案标识；未启用时为 null。
    string? ActiveOpenerId,
    // 当前命中的倒计时轨道标识；非倒计时阶段或未命中时为 null。
    string? ActiveTrackId,
    // 当前步骤 0 基索引。
    int StepIndex,
    // 当前模块总步骤数。
    int StepCount,
    // 当前帧是否因机制阻断将决策让渡给带候选与前瞻的常规 Resolver。
    bool IsYieldingForMechanics,
    // 起手最近一次完成或交还的战斗时刻（毫秒）；未完成时为 null。
    long? CompletedAtMs);
