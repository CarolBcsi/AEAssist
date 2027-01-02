## MODIFIED Requirements

### Requirement: Submitted attempt 按确定规则关联
事件 SHALL 仅在 epoch、提交边界、actor、实际的 action/item 标识兼容，且双方存在的 target 相同时完成 Submitted attempt。一个事件 SHALL 最多完成一个 attempt；兼容的 attempt SHALL 按提交顺序匹配；重复消费同一 batch 中的事件 SHALL 不产生第二次转换。未匹配的事件 SHALL NOT 完成宿主已提交的 attempt；但对于满足 `ActionEffect`、`ErrorCode == None`、`ActorObjectId == localPlayer` 且排除自动攻击（动作 ID `7`/`8`）的未匹配本地玩家动作（含本地玩家 `ActionType.Item` 效果或无在途尝试时的物品复唱边沿），宿主 SHALL 经 `CanonicalActionKeyResolver` 归一化为真实 `ActionCatalogKey` 后，以单调负序号 `AttemptId` 记入 `ExecutionHistory`（`ExecutionOrigin.HostManualExternal`）并投递至手动收据环。

#### Scenario: 两个 attempt 使用同一 action
- **WHEN** 一个兼容的确认到达
- **THEN** 仅最早提交的兼容 attempt 进入 Confirmed

#### Scenario: 未拦截的本地玩家原生施法或药水写入外部确认历史
- **WHEN** 玩家直接通过游戏原生热栏施放目录技能或爆发药（未匹配任何在途宿主 attempt）
- **THEN** 宿主不改变既有 attempt 状态，同时将该效果以归一化后的真实 `ActionCatalogKey` 与 `ExecutionOrigin.HostManualExternal` 记入 `ExecutionHistory`

### Requirement: `ExecutionWindow` 把 GCD 与 oGCD 的可用性分开
`ExecutionWindow` SHALL 提供 `CanSubmitGcd`、oGCD 队列事实（`OgcdQueueOpen`）与受策略上限约束的 `CanSubmitOgcd`、当前真实的 GCD cycle 身份、GCD 剩余时间/时长/排队开放毫秒、动画锁剩余毫秒、延迟与安全余量、每插锁预算（`WeaveLockBudgetMs`）、按时间推导的物理容量（`WeavesThatFit`）、受策略上限约束的 `AllowedWeaves`、已确认与已提交的插数、精确的剩余插预算（`RemainingWeaveCapacity`）、后半段相位（`SecondHalfOpen`）以及周期关闸（`ClosedForCycle`）；v4 移除遗留的 `PrePullOpenMs` 字段。插槽时机 SHALL 是一个封闭的双值枚举 `WeaveTiming`（`Asap` 有位置就放 / `SecondHalf` 等后半段）；它 SHALL NOT 改动宿主的插计数器，也不把已关闭的窗口强行打开。宿主 SHALL 使用当前动画锁、GCD 排队窗口、读条、Submitted 预留、延迟、安全余量与时间推导容量计算这些值。尚未获得足够确认信息的 Submitted 动作 SHALL 保留预留，并关闭可能冲突的 lane，直到事件、动画锁观测或终态允许重新计算。同窗口多插的顺序 SHALL 由单帧单提交与预留保证，SHALL NOT 由序数式的 first/second 插资格表达。容量、三插资格与跨周期关闸 SHALL NOT 与时机混在同一个值里。

#### Scenario: Submitted 动作尚未确认
- **WHEN** 请求已成功，但尚无足够事件或动画锁观测确定下一窗口
- **THEN** 冲突 lane 保持关闭，基础 Update 与确认关联继续运行

#### Scenario: 诗人只请求后半段的一插
- **WHEN** 后半段窗口尚未开启，但延迟与锁仍为一次插留出安全时间
- **THEN** `SecondHalf` 意图仍然不具备资格，且不提交任何动作

#### Scenario: 常规意图需要第三插而宿主策略只给两插
- **WHEN** 本 cycle 已确认两插，且在 `AllowTripleWeave` 关闭时提交一条常规意图（resolver / 优先级请求 / utility）
- **THEN** 该意图被拒绝且不创建 attempt；把这条策略打开后才放行它

#### Scenario: plan 步骤不受宿主策略开关封顶
- **WHEN** `OpenerRuntime` 起手步骤（替代原 plan）提交一个 oGCD，此时本 cycle 已被占掉两插、窗口物理上容得下第三插，而宿主策略只给两插
- **THEN** 该意图被放行，按物理容量上限 `min(WeavesThatFit, 3)` 判定，不再受常规双插策略开关约束

### Requirement: 插容量由 GCD 时间轴推导
宿主 SHALL 以每插动画锁预算 `WeaveLockBudgetMs` 从 GCD 时间轴推导物理可容纳插数：`WeavesThatFit = max(0, ⌊(GcdRemaining − AnimationLock − Latency − SafetyMargin) / WeaveLockBudget⌋)`（动画锁期间插槽窗口尚未开始；最后一插须为自身锁、延迟与余量留出 GCD 结束前的空间）。`AllowedWeaves = min(WeavesThatFit, 策略上限)`，其中宿主策略上限（`MaxWeaves` 与 `AllowTripleWeave` 开关）SHALL 只作为策略上限；`RemainingWeaveCapacity = max(0, AllowedWeaves − 已确认 − 已提交)`。`OgcdQueueOpen` SHALL 只表达队列事实（未停止、未读条、动画锁已清零、本帧未提交 oGCD）；`CanSubmitOgcd = OgcdQueueOpen && RemainingWeaveCapacity > 0` 并取代独立的 late-safety 布尔。因此 oGCD lane 与 GCD 排队窗口 SHALL NOT 重叠开放。提交门 SHALL 按意图来源判定容量上限：常规决策（resolver/priority request/utility）按 `AllowedWeaves` 封顶，`OpenerRuntime` 步骤按 `min(WeavesThatFit, 3)`。可容纳插数 SHALL 随 GCD 时长变化（约 1.5s 窗口 1 插、2.0s 2 插、3.0s 3 插），SHALL NOT 是固定配置值。

#### Scenario: 不同 GCD 时长的容量
- **WHEN** GCD 总时长分别为 1.5 / 2.0 / 2.5 / 3.0 秒，动画锁清零后评估首个插槽
- **THEN** `WeavesThatFit` 按时间推导给出约 1 / 2 / 2~3 / 3，而非固定配置值

#### Scenario: GCD 排队段内不再开放 oGCD
- **WHEN** `GcdRemaining` 落在 GCD 排队窗口（≤ queue-open ms）与每插锁预算迟边界之间
- **THEN** `CanSubmitOgcd` 为 false，oGCD 不顶迟已排队的下一 GCD

#### Scenario: 策略上限低于物理容量
- **WHEN** 宿主策略上限为 2 而长 GCD 窗口物理可容纳 3 插
- **THEN** `AllowedWeaves` 与 `RemainingWeaveCapacity` 以策略上限封顶，常规意图的第三插不可用

## REMOVED Requirements

### Requirement: plan 的 GCD 步骤关住本 GCD cycle 的其余部分
**Reason**: 遗留 `Plan*` 子系统在 v4 移除，该关闸语义改由 `OpenerRuntime` 的 `OpeningStep.HoldGcdCycle` 承载。
**Migration**: 见下方新增需求「起手步骤的 GCD 周期关闸约束本周期其余动作」。

## ADDED Requirements

### Requirement: 起手步骤的 GCD 周期关闸约束本周期其余动作
`OpenerRuntime` 步骤声明 `HoldGcdCycle = true` SHALL 让宿主把当前 `GcdCycle` 整段关闸：`ClosedForCycle` 为 true 时 `CanSubmitGcd`、`OgcdQueueOpen` 与 `CanSubmitOgcd` 全为 false，resolver、常规优先级请求与宿主 utility 的提交 SHALL 一并被提交门拒绝（显式 `AllowManualClipGcd` 的手动位移技除外）。关闸 SHALL 在 GCD 转好（`GcdRemaining ≤ queue-open ms`）或 `GcdCycle` 翻页时自动释放。每个步骤 SHALL 只关闸一次；关闸 SHALL 只在起手仍然进行时生效，起手完成、交还、取消或换包后 SHALL 立即失效。

#### Scenario: 起手 GCD 步骤先关本周期
- **WHEN** `OpeningStep` 声明 `HoldGcdCycle = true`，宿主当前 GCD 还剩 2.0s
- **THEN** 本帧不提交任何动作、`ClosedForCycle` 为 true，本周期后续帧里 resolver 的意图同样被拒绝

#### Scenario: 同周期内 GCD 转好即放行
- **WHEN** 关闸仍然生效，且 `GcdRemaining` 进入排队窗口
- **THEN** 关闸释放，同一步骤的意图当帧可提交，不必等整周期翻页

#### Scenario: 起手在关闸期间结束或交还
- **WHEN** 关闸已设置，随后起手完成、因手动偏离交还常规循环或被取消
- **THEN** 关闸立即失效，决策管线当帧起可正常提交
