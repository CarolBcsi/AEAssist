using AEAssist4.CombatRoutine.Contracts;
using ContractExecutionResult = AEAssist4.CombatRoutine.Contracts.ActionExecutionResult;

namespace AEAssist4.CombatRoutine;

// 调度服务对外的不可变状态快照。
// 当前 8，与 `CombatRoutineService.SnapshotSchemaVersion` 一致（v4 契约切版：PlanState/Plan → Opener）。
public sealed record CombatRoutineSnapshot(int Version, bool IsEnabled, bool IsPaused, bool IsStopped, long Epoch,
    string? CurrentRotationKey, ExecutionWindow Window, IReadOnlyList<ActionAttempt> Attempts, OpenerPhase OpenerPhase,
    ContractExecutionResult LastResult, IReadOnlyList<string> Diagnostics,
    // 帧发布计数（跳帧原因分项）。面板用它回答"这一帧到底发出去没有"。
    FramePublishDiagnostics PublishDiagnostics,
    // 起手运行时状态快照（零分配纯值）。
    OpenerRuntimeSnapshot Opener,
    // 最近一帧的包侧视图。
    CombatFrame LastFrame,
    // 最近一帧的宿主状态（GCD 剩余与总时长、动画锁、周期号、weave 上限）。
    ExecutionHostState HostState,
    // 「最近一次裁决」寄存器组的快照。
    DebugVerdictSnapshot Verdicts,
    // 目标准入的只读计数（按结论分桶的拒绝数 + 列表不可用帧数）。只增不减。
    TargetSelectionDiagnostics TargetSelection = default)
{
    // 导致当前帧临时停手的玩家状态。
    public uint? NoCastingStatusId { get; init; }
    // 本帧通过 AEAssist4 IPC 对外广播的期望近战身位（0=无, 1=背, 2=侧, 3=正）。
    public byte DesiredPositional { get; init; }
}
