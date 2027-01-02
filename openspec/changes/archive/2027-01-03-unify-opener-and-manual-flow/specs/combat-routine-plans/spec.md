## REMOVED Requirements

### Requirement: Plan 是不可变的有序序列
**Reason**: v4 破坏性切版删除遗留 `Plan*` 子系统（全仓 0 个生产 ACR 使用 `PlanKind.Sequence` 或 `RequestPlan`），避免与统一双子模块起手体系并存两套状态机。
**Migration**: 迁移至 `combat-routine-opener` 规格定义的 `OpenerProgram`（`CountdownModule` + `CombatOpeningModule`）与 `Rotation.Openers(...)`；稳态战斗循环留在纯优先级 `Resolver` 链中。

### Requirement: 同一时刻只有一个 Plan 处于激活状态
**Reason**: 随遗留 `Plan*` 子系统一并移除。
**Migration**: 单一起手激活与会话/epoch 隔离归属 `combat-routine-opener` 规格中的 `OpenerRuntime`。

### Requirement: `Execute` 步骤绑定 `ActionAttempt`
**Reason**: 随遗留 `Plan*` 子系统一并移除。
**Migration**: 起手步骤的 `ActionAttempt` 绑定、重试/跳过/交还策略及异常隔离归属 `combat-routine-opener` 与 `combat-routine-scheduling`。

### Requirement: Plan 与 utility lane 共享执行时机
**Reason**: 随遗留 `Plan*` 子系统一并移除。
**Migration**: 起手步骤（含药水/物品/命令）的执行窗口约束归属 `combat-routine-opener` 与 `combat-routine-execution-windows`。

### Requirement: Plan 只由 ACR 内部代码请求
**Reason**: 遗留规格禁止外部时间轴与宿主 UI 控制起手，与「时间轴完整定制起手」目标冲突，随 `PlanRequest` 一并废除。
**Migration**: 外部时间轴与用户通过 `combat-routine-opener` 规定的四层解析优先级（`Timeline > User Custom > ACR Built-in > Off`）定制与选择起手；`NamedCommandResult` 移除 `RequestPlan`。

### Requirement: 回调复用 G2 的 `InvocationLease`
**Reason**: 随遗留 `Plan` 回调接口移除。
**Migration**: 可选动态起手钩子 `OpenerStepHook` 复用同一 `InvocationLease` 边界，见 `combat-routine-rotation-loading` 规格。
