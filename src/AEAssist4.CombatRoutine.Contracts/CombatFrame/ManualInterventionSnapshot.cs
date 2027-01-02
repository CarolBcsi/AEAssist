namespace AEAssist4.CombatRoutine.Contracts;

/// <summary>四来源手动介入的帧内零分配只读状态快照。</summary>
public readonly record struct ManualInterventionSnapshot(
    // 最近一次经规范键归一的手动 GCD 动作目录键。
    ActionCatalogKey LastManualGcdKey,
    // 最近一次手动 GCD 的实际游戏动作 ID。
    uint LastManualGcdActualId,
    // 最近一次手动 GCD 确认时刻（毫秒）；无记录时为 null。
    long? LastManualGcdAtMs,
    // 最近一次经规范键归一的手动 oGCD 动作目录键。
    ActionCatalogKey LastManualOgcdKey,
    // 最近一次手动 oGCD 的实际游戏动作 ID。
    uint LastManualOgcdActualId,
    // 最近一次手动 oGCD 确认时刻（毫秒）；无记录时为 null。
    long? LastManualOgcdAtMs,
    // 拦截热栏待发手动 GCD 当前是否正在有界宽限期内持有自动 GCD 通道。
    bool HoldingGcdLane,
    // 最近一次玩家移动/主动断条时刻（毫秒，区别于机制强制断条）；无记录时为 null。
    long? LastManualCastCancelledAtMs);
