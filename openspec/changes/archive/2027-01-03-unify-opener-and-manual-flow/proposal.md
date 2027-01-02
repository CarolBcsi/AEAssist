## Why

Issue #401（「重新梳理 acr 的起手和手动插入技能后的流程」）暴露了当前 AEAssist4 在起手编排、时间轴联动与手动插招三条链路上的深层结构性缺陷：

1. **起手能力四分五裂且无法被时间轴定制**：23 个内置 ACR 分裂在 4 套互不兼容的起手实现中（6 个用倒计时 `PlanDefinition`，13 个用散落的 `ActionIntent.PrePull` 规则，4 个混用 `ResolverLane.Pull`/`Always`）；仅 RDM 在 `Plan` 里塞了 20 步战斗序列并开启 `.WithoutResolverFallback()`，直接屏蔽了 v3 `WithCandidates`/`WithOutlook` 机制避险；缺少多倒计时档位（`21s/15s/10s/5s/0s`）匹配、漏步跳过与取消/重开识别；时间轴既无法声明或覆写起手，又在 `0:00` 进战前因 `IsCombatRelevant` 忽略 `PullWindow` 而重置 `OnPullInit`/黑板，还以 `Forced + InterruptPlan` 破坏正在执行的起手。
2. **手动插入技能后全链路失同步**：默认关闭的 `QueueManualActions` 及热栏未拦截技能（目标地面技、药水/物品、`CD > 3s`、倒计时按键）在 `AttemptLedger` 中作为 `External:{id}` 丢弃，既不写入 `ExecutionHistory` 也不通知恢复策略；手动队列与自定义热键写入假的 `"host.manual.{id}"`/`"host.custom-hotkey.{id}"` 键导致 9 处 ACR 历史查表全部失效；`OverwriteQueuedGcd` 与 `PrepareManualAction` 存在竞争导致玩家手按完全匹配的起手 GCD 也会中止起手；单槽位恢复且换步即清空导致双插与提前预插 Step N+1 必然卡死超时；`ManualActionQueue` 的 `holdGcdLane` 在不可用/走位读条受阻时可锁死 GCD 通道长达 `3000ms`；仅 4/14 连击职业和 3/23 状态延迟职业实现了防重放保护。

全仓已确认无生产 ACR 使用 `PlanKind.Sequence` 或 `RequestPlan`。趁本次彻底重构，执行一次干净的 **v4 破坏性大版本切换**，以统一的双子模块起手体系、完整的时间轴定制能力、以及全来源统一的零分配手动介入状态机一举消除历史包袱。

## What Changes

- **统一双子模块起手模型（`OpenerProgram` = `CountdownModule` + `CombatOpeningModule`）**：
  - 将倒计时阶段（`CountdownModule`：多档倒计时轨道 `21s/15s/10s/5s/0s`、`Auto`/显式档位/`Off`、`FixedWindow`/`DynamicPrecast(CastTime+Latency)`/`AfterPreviousStep`/`AtPull`、统一 `CountdownClockTracker` 墙钟投影区分自然归零/手动取消/重开与提前抢开）与进战后前 N 步（`CombatOpeningModule`：平坦 `OpeningStep[0..N-1]`、允许 `N=0` 纯倒计时起手、声明式步骤 + 可选零分配 `OpenerStepHook`、`YieldOnMechanicsBlock`/`InterleaveResolver`/`StrictWait` 三种回退模式）收口到唯一宿主零分配执行引擎 `OpenerRuntime`。
  - **起手与机制避险 / `WithCandidates` / `WithOutlook` 共存**：`CombatOpening` 期间由 `OpenerRuntime` 合成 `OutlookCastPreview` 供移动/停步前瞻；提交前走同源 `ResolverCandidateGate` 预检；遇机制/走位/射程/朝向阻断时按 `MechanicsYieldPolicy` 单帧让渡给带 `WithCandidates`/`WithOutlook` 的常规 Resolver（有界让渡），并解除非冲突的自动真北与空闲插槽位移封锁。
- **时间轴完整定制起手（全替换 / 子模块独立覆写 / 预设选择 / 禁用）**：
  - 确立确定性解析优先级：`Timeline Opener` > `User Custom Opener` > `ACR Built-in Presets` > `Off`（支持用户启用「忽略时间轴起手」覆盖）。
  - **BREAKING**：升级 `.job.json` 至 **schema v5**，新增顶层 `"opener"` 声明块（当 `"opener"` 存在时允许 `scripts: []`），并在 `ITimelineJobPlan` 新增流式 `Opener(...)` 构筑入口；`countdown` 与 `combatOpening` 两子模块各自独立支持 `custom` / `preset` / `inherit` / `none`。
  - 早期时间轴事件（减伤/职能技）与 `TankSupportBar` 改用非破坏性 `PriorityInterruptionPolicy.Preempt`（暂停当前起手步计时，不清除绑定、不中止起手）；`OpenerRuntime` 绕过 `0..5s` `AllowBurstWindow` 禁爆发锁；`TimelineInterpreter.IsCombatRelevant` 纳入 `PullWindowOpen` 使 `Countdown -> PullWindow -> InCombat` 保持单一连续 `RunGeneration` 不重置 `OnPullInit`/黑板。
  - `AcrCapabilityManifest` 导出 `OpenerPresets[]`；L1–L5 校验器全面覆盖起手校验（含 L3 联合 CD 推演注入起手消耗的药水/大技能 CD，及 L5 多档倒计时/抢开/取消模拟）；Studio Gantt 升级为带 `0:00 Pull` 分界线的有符号时间轴 `[-maxCountdownMs .. fightLengthMs]` 与独立 Opener Lane。
- **统一四来源手动介入与三阶段恢复状态机**：
  - 统一接入四类玩家输入：（a）拦截热栏（含倒计时与 `PullWindow` 期间），（b）未拦截原生施法 `ActionEffect`（含本地玩家 `ActionType.Item` 与物品复唱边沿兜底，写入 `ExecutionOrigin.HostManualExternal`），（c）自定义/ACR 热键与用户命令（为 `Forced` 用户 GCD 补齐 `OverwriteQueuedGcd`、移除无条件 `InterruptPlan`、允许 `High` 热键在起手等待/关窗时穿插），（d）玩家移动断条（`ManualCastCancelled`）。
  - 引入零分配 `CanonicalActionKeyResolver` 消除假 `"host.manual.*"` / `"host.custom-hotkey.*"` 键，使 `ExecutionHistory` 与 `RecentActionUse.Find` 对全部 23 职业透明生效。
  - 升级 `OpenerRuntime` 恢复为 8 槽 `[InlineArray(8)] ManualReceiptRing` + Step `N+1..N+4` 前瞻匹配（跨越 `AdvanceStep` 保留至 TTL）+ `_lastEvaluatedIntent` 捕获修复 `OverwriteQueuedGcd` 竞争 + `holdGcdLane` 严格封顶 `<= 500ms`。
  - **显式用户确认默认策略**：在 `CombatOpening` 期间插入**不匹配的手动 GCD** 时，默认 `ManualDeviationPolicy` 为 **`HandBackToRotation`**（当帧零空档立即交还纯优先级循环）；`ResyncToLaterStep` 与 `PauseAndResume` 保留为按起手/按步骤显式 opt-in 的可选策略。
  - 帧快照新增零分配只读值结构 `CombatFrame.Opener` 与 `CombatFrame.ManualIntervention`；`AEAssist4.ACR.Common` 集中提供 `ComboStateQuery`、`PendingResourceQuery`、`FollowUpGuard` 覆盖全部 23 个 ACR。
- **BREAKING（v4 契约大版本切换与历史清理）**：
  - 将 `CombatRoutineContractVersion` 升级为 `Current = 4`、`MinSupported = 4`（拒绝旧版 `< 4` 包）。
  - 删除整套遗留 `Plan*` 子系统（`PlanDefinition`/`PlanCoordinator`/`PlanStateMachine`/`WithoutResolverFallback`/`Rotation.Plans`/`ResolverResult.RequestPlan`/`NamedCommandResult.RequestPlan`/`ExecutionEventKind.PlanTerminal` 及旧 `combat-routine-plans` 规格）。
  - 删除不透明 `CustomOpenerStep` / `SettingValueKind.CustomOpenerSteps` / `UiControlKind.StructuredList` 以及脆弱的 `"opener"` 字符串设置查找约定，替换为宿主一等 `OpenerSelector` UI。
  - 删除散落的 `ActionIntent.PrePull` / `ExecutionWindow.PrePullOpenMs` / `prePullOnly` 解析路径、朴素 `PullWindowTracker`、单槽 `OpenerAndManualRecoveryPolicy` 与假手动键。
  - 保持热路径零分配底线（起手基准 `<= 32 B/frame`，全 23 职业基准 `<= 64 B/frame`，`Gen0/1/2 == 0`）。

## Non-goals

- 不引入或保留第二套仅服务时间轴的平行动作执行引擎或独立提交管线（时间轴起手与 ACR/用户起手统一降级到唯一 `CompiledOpenerProgram` 并由 `OpenerRuntime` 经唯一 `CombatScheduler` 提交门执行）。
- 不将全 23 职业的稳态战斗循环改造成硬编码步骤序列；常规战斗循环仍保持 `PriorityPhase<TContext>` / `PriorityChain.EvaluatePhases` 纯优先级范式（允许 `N = 0` 的纯倒计时起手）。
- 不为 v1–v3 外部 ACR 维护双运行时兼容层或自动降级桥接（本次为显式 v4 破坏性切换，仓内全部 23 个 ACR、`BaseClassAI` 与 `templates/ExternalAcr/StarterAcr` 同步迁移）。
- 不改动 `.encounter.json` 的 Boss 轴数据模型（Boss 机制事实保持 `offsetMs >= 0`，不包含职业倒计时或起手定义）。
- 不在本次变更中实现可视化拖拽式起手编辑器（本次提供结构化 JSON 配置、宿主 `OpenerSelector` 面板与 Studio Gantt 只读/联动展示）。

## Capabilities

### New Capabilities
- `combat-routine-opener`: 统一双子模块起手契约与执行引擎（`CountdownModule` 多档倒计时与 `CountdownClockTracker`、`CombatOpeningModule` 前 N 步序列与机制避险共存、四层解析优先级与宿主 `OpenerSelector`、以及含默认 `HandBackToRotation` 的三阶段手动介入恢复语义）。

### Modified Capabilities
- `combat-routine-plans`: **BREAKING** — 移除全部遗留 `Plan` 契约与执行规格，由 `combat-routine-opener` 完整替代。
- `combat-routine-scheduling`: 以 `OpenerRuntime` 替代旧 `Plan` 调度阶段，新增时间轴/坦克支援条非破坏性 `Preempt`，统一四来源手动介入与规范键归一、修复 `OverwriteQueuedGcd` 竞争与 `holdGcdLane <= 500ms` 封顶，并替换旧起手手动恢复规则。
- `combat-routine-trigger-timeline`: **BREAKING** — 升级 `.job.json` 至 schema v5 支持顶层 `"opener"` 与空 `scripts[]`，新增 `ITimelineJobPlan.Opener(...)` 构筑、完整/部分/预设/禁用起手定制、`PullWindowOpen` 纳入 `IsCombatRelevant`、起手豁免 `0..5s` 禁爆发锁、`AcrCapabilityManifest.OpenerPresets` 导出、L1–L5 联合校验与 Studio Gantt 负轴渲染。
- `combat-routine-hotkeys`: **BREAKING** — 移除 `NamedCommandResult.RequestPlan`；为自定义/用户 `Forced` GCD 热键补齐 `OverwriteQueuedGcd`，取消无条件 `InterruptPlan`，允许 `High` 优先级热键在起手等待或关窗时穿插。
- `combat-routine-priority-requests`: 新增非破坏性 `PriorityInterruptionPolicy.Preempt` 语义，替代面向时间轴与辅助栏的破坏性 `InterruptPlan`。
- `combat-routine-execution-windows`: **BREAKING** — 移除 `ExecutionWindow.PrePullOpenMs` 与旧 `Plan` 术语；将 `HoldGcdCycle` 与物理三插容限对齐到 `OpenerRuntime`，并在 `AttemptLedger` 中将未拦截本地玩家 `ActionEffect`（含 `ActionType.Item`）以规范键记为 `ExecutionOrigin.HostManualExternal`。
- `combat-routine-combat-snapshot`: 新增零分配只读 `CombatFrame.Opener`（`OpenerRuntimeSnapshot`）、`CombatFrame.ManualIntervention`（`ManualInterventionSnapshot`）及 `EncounterSnapshot` 的 `CountdownLifecycleState`/`CountdownGeneration`/`CountdownInitialMs`/`PullWindowOpen`。
- `combat-routine-fluent-rotation`: **BREAKING** — 将 `Rotation.Plans(...)` 替换为 `Rotation.Openers(...)`，移除 `CustomOpenerStep` 与旧 plan 冻结规则，新增起手声明与动作目录交叉校验。
- `combat-routine-resolver-pipeline`: **BREAKING** — 移除 `ResolverResult.PlanRequest`（结果集收口为 4 值）；允许 `CombatOpening` 在让渡帧启用 `WithCandidates`/`WithOutlook` 并在非让渡帧合成 `OutlookCastPreview`。
- `combat-routine-authoring-ui`: **BREAKING** — 移除 `UiControlKind.StructuredList`、`SettingValueKind.CustomOpenerSteps` 及 `"opener"` 字符串设置约定，改由宿主原生 `OpenerSelector` 面板与状态胶囊承载起手选择。
- `combat-routine-rotation-loading`: **BREAKING** — 将 `CombatRoutineContractVersion` 提升为 `Current = 4` / `MinSupported = 4`（显式 v4 破坏性大版本切换），并将冻结、故障隔离与会话清理边界从 `Plan` 切换为 `Opener`（`OpenerStepHook`）。

## Impact

- **Contracts (`src/AEAssist4.CombatRoutine.Contracts/`)**：新增 `Opener/` 命名空间类型与快照 DTO、扩展 `Timeline/`（schema v5 `.job.json` + `ITimelineJobPlan.Opener` + `AcrCapabilityManifest.OpenerPresets`）、删除 `Plan/` 与 `CustomOpenerStep`/`ActionIntent.PrePull`，`CombatRoutineContractVersion` 升至 `4`，同步更新 ABI 表面基线快照测试。
- **Host (`src/AEAssist4/`)**：替换 `PlanCoordinator`/`PlanStateMachine`/`PullWindowTracker`/`OpenerAndManualRecoveryPolicy`，新增 `CountdownClockTracker`、`CanonicalActionKeyResolver`、`ManualInterventionEngine`、`OpenerCoordinator`、`OpenerRuntime`、`OpenerSelector` UI，更新 `CombatScheduler`、`UpperLayerArbitrator`、`ManualActionQueue`、`AttemptLedger`、`MemApiManualActions`、`MemApiCombatEventCapture`、`TimelineInterpreter`、`TimelineSessionCoordinator` 与 `StatusCapsule`。
- **Scripting (`src/AEAssist4.Scripting/`)**：升级 `ShapeRuleVersion`（`shape-v6` → `shape-v7`），支持 `ITimelineJobPlan.Opener(...)` 静态提取与合并校验（`TLPL020+`）。
- **ACR (`acr/src/AEAssist4.ACR.Common/` + 23 个职业 ACR + `BaseClassAI` + `templates/ExternalAcr/StarterAcr/`)**：新增共享 `ComboStateQuery`/`PendingResourceQuery`/`FollowUpGuard`，全部迁移至 v4 `OpenerProgram` 并修复既有倒计时/药水/预读/抢开/手插缺陷。
- **Validator / Studio / Simulation / Tests (`acr/tools/AEAssist4.Timeline.Validator/`, `tools/AEAssist4.Studio/`, `test/`, `acr/test/`)**：升级 L1–L5 校验与 Studio Gantt 负轴渲染，补齐多档倒计时/取消重开/机制让渡/三阶段四来源手插模拟矩阵测试，守住全 40 个零分配基准与 `eval-acr`/`audit-acr` 门禁。
