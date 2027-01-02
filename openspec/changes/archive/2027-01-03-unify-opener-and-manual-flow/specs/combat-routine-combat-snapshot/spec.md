## MODIFIED Requirements

### Requirement: CombatFrame 是当前 Update 的只读不可变环境快照
宿主 SHALL 在每次 Update 构建并校验完整只读 `CombatFrame`，并将同一帧值直接传给该 Update 内的 resolver、`OpenerStepHook`、lifecycle、execution-event 与作者决策 callback。frame 及其集合仅在当前 callback 内有效且期间 SHALL NOT 变化；package 需要历史数据时 SHALL 只复制所需标量。公共 API SHALL NOT 暴露宿主对象、能力对象或可变集合，也 SHALL NOT 提供 augmenter、lease、version 或运行时过期检查。

#### Scenario: callback 读取当前 frame
- **WHEN** 宿主调用任一接收 `CombatFrame` 的 package callback
- **THEN** callback 在返回前可读取完整一致的当前帧数据，返回后不得保留 frame 或集合引用

## ADDED Requirements

### Requirement: 战斗快照提供零分配起手、倒计时生命周期与手动介入只读分区
`EncounterSnapshot` SHALL 以零分配具名 `init` 属性公开统一倒计时时钟状态：`CountdownState`（`CountdownLifecycleState`）、`CountdownGeneration`、`CountdownInitialMs` 与 `PullWindowOpen`。

`CombatFrame` 与 `ICombatFrame` SHALL 以内联零分配 `readonly struct` 分区公开 `Opener`（`OpenerRuntimeSnapshot`：含 `Phase`、`Source`、`ActiveOpenerId`、`ActiveTrackId`、`StepIndex`、`StepCount`、`IsYieldingForMechanics`、`CompletedAtMs`）与 `ManualIntervention`（`ManualInterventionSnapshot`：含最近手动 GCD/oGCD 的规范 `ActionCatalogKey`、`ActualId`、确认时间、`HoldingGcdLane` 及 `LastManualCastCancelledAtMs`）。读取这些分区 SHALL 保持稳态 `0 B/update` 托管堆分配。

#### Scenario: ACR 在让渡帧读取起手让渡状态与最近手动技能
- **WHEN** `CombatOpeningModule` 因机制阻断让渡当前帧给常规 Resolver，且玩家此前手动按出了某个连击或能力技
- **THEN** Resolver 从 `frame.Opener.IsYieldingForMechanics` 读到 `true`，从 `frame.ManualIntervention` 读到归一化后的手动动作键与时间，且产生 `0 B` 托管堆分配

#### Scenario: 倒计时时钟状态随帧一致发布
- **WHEN** 倒计时重启或进入自然归零开怪窗
- **THEN** 当前帧 `frame.Encounter` 如实反映新的 `CountdownGeneration`、`CountdownInitialMs`、`CountdownState` 与 `PullWindowOpen`
