# combat-routine-opener Specification

## Purpose

定义 AEAssist4 统一双子模块起手契约与执行行为：覆盖倒计时多档编排（`CountdownModule`）、进战前 N 步起手（`CombatOpeningModule`）、与机制避险及候选前瞻的协同、四层起手来源优先级裁决，以及倒计时/进战起手/常规循环三阶段的手动介入恢复语义。

## Requirements

### Requirement: 起手由倒计时与进战前 N 步两个独立子模块构成
公开契约 SHALL 以 `OpenerProgram` 表达起手方案，由 `CountdownModule`（倒计时阶段）与 `CombatOpeningModule`（进战后前 `N` 步，`0 <= N <= 40`）两个独立子模块组成。所有起手来源（ACR 内置预设、用户自定义起手、时间轴定制起手）SHALL 统一降级为单一只读执行模型，并由宿主唯一 `OpenerRuntime` 经唯一 `CombatScheduler` 提交门执行；宿主 SHALL NOT 引入第二套平行提交管线。当 `CombatOpeningModule` 缺失或步骤为空（`N = 0`）时，倒计时完成或进入战斗后 SHALL 在当帧零空档交还常规纯优先级循环。

#### Scenario: 纯倒计时起手在开怪时零空档交还常规循环
- **WHEN** 生效的 `OpenerProgram` 仅配置 `CountdownModule` 而 `CombatOpeningModule` 为空（`N = 0`），且倒计时自然归零或进入战斗
- **THEN** 宿主完成倒计时拉怪步后立即在当帧交还纯优先级 Resolver，不产生额外等待帧

#### Scenario: 声明式与动态步骤钩子共享同一执行引擎
- **WHEN** 起手步骤同时包含声明式动作引用（`OpenerActionRef`）与可选 `OpenerStepHook`
- **THEN** 宿主按声明顺序求值并经唯一提交门提交，且稳态每帧执行不产生托管堆分配

### Requirement: 起手来源按确定性四层优先级解析
宿主 SHALL 按「活跃时间轴起手 > 用户自定义起手 > ACR 内置预设 > 关闭（`Off`）」的固定优先级确定当前生效起手；若用户启用「忽略时间轴起手」，则跳过时间轴层直接解析用户自定义与 ACR 内置层。时间轴与用户自定义起手 SHALL 支持整体替换（`replace_all`）、按子模块独立覆写（`override_parts`，`countdown` 与 `combatOpening` 各自独立选择 `custom`/`preset`/`inherit`/`none`）、指定 ACR 命名预设（`select_preset`）或禁用（`none`）。ACR 内置预设 SHALL 按当前实际或同步等级过滤 `MinLevel..MaxLevel`。

#### Scenario: 时间轴仅覆写进战前 N 步并继承 ACR 倒计时
- **WHEN** 当前活跃时间轴声明 `mode = "override_parts"`、`countdown.mode = "inherit"`、`combatOpening.mode = "custom"`，且用户未开启「忽略时间轴起手」
- **THEN** 宿主组合使用 ACR/用户选定的 `CountdownModule` 与时间轴提供的 `CombatOpeningModule`

#### Scenario: 用户开启忽略时间轴起手
- **WHEN** 当前副本加载了包含自定义起手的时间轴，但用户启用了「忽略时间轴起手」开关
- **THEN** 宿主忽略时间轴起手，按「用户自定义 > ACR 内置预设 > Off」继续解析

#### Scenario: 等级同步过滤不兼容的内置预设
- **WHEN** 玩家同步至 70 级，当前选中的内置起手声明 `MinLevel = 90`
- **THEN** 宿主不激活该超等级预设，回退至兼容当前等级的默认预设或关闭起手

### Requirement: 倒计时子模块支持多档位自动匹配、动态预读与过期步跳过
`CountdownModule` SHALL 支持声明多条 `CountdownTrack`（如 `21s`/`15s`/`10s`/`5s`/`0s`），每条轨道声明 `MinStartCountdownMs` 与可选 `MaxStartCountdownMs`。用户倒计时模式为 `Auto` 时，宿主 SHALL 按初始倒计时长度 `CountdownInitialMs` 选择满足区间的最高档位轨道；模式为显式档位时强制使用对应轨道；模式为 `0s` 或 `Off` 时跳过倒计时子模块。

倒计时步骤 SHALL 支持四种触发模式：`FixedWindow`（剩余时间落入 `[ExpireBelowRemainingMs, TriggerAtRemainingMs]`）、`DynamicPrecast`（宿主以 `ActualCastTimeMs + LatencyMs + SafetyMarginMs + TargetImpactOffsetMs` 动态计算起读时机）、`AfterPreviousStep`（前一步确认后延迟 `MinDelayMs`）与 `AtPull`（归零前 `PullLeadMs`）。剩余时间已低于 `ExpireBelowRemainingMs` 的过期准备步 SHALL 自动跳过，不得在短倒计时里补放长倒计时前置准备。

#### Scenario: 5 秒倒计时自动匹配短轨道并跳过过期长准备
- **WHEN** 倒计时模式为 `Auto`，ACR 声明了 `15s` 与 `5s` 两条轨道，小队发起 5 秒倒计时
- **THEN** 宿主选中 `5s` 轨道且不执行 `-15s` 准备步；若某轨道步骤的剩余时间已低于 `ExpireBelowRemainingMs`，该步被自动跳过

#### Scenario: 读条职业使用动态预读时机
- **WHEN** 倒计时步骤声明 `CountdownTriggerKind.DynamicPrecast`，实际读条时长随咏速变化
- **THEN** 宿主按当前实际读条时长、估算延迟、安全余量与目标命中偏移计算触发点，不依赖硬编码固定毫秒常量

### Requirement: 统一倒计时时钟准确区分自然归零、手动取消、重开与提前抢开
宿主 SHALL 维护单一倒计时状态机并发布 `CountdownLifecycleState`、`CountdownGeneration`、`CountdownInitialMs` 与 `PullWindowOpen`：
1. 倒计时剩余时间单帧上跳超过 `500ms` 时，SHALL 判定为 `Restarted`，递增 `CountdownGeneration`、重置倒计时步骤游标并按新时长重选轨道（已生效的 `MissingStatus` 准备步自动跳过）。
2. 倒计时从有效值跳变为无倒计时时，SHALL 按墙钟投影 `expectedRemaining = prevCountdownMs - (nowMs - prevSampledAtMs)` 判定：仅当 `expectedRemaining <= 150ms` 且 `prevCountdownMs <= 1000ms` 时判定为 `NaturalZero` 并开启 `3000ms` `PullWindowOpen`；否则判定为 `Cancelled`，不开启 `PullWindowOpen`、中止倒计时起手且不进入 `CombatOpeningModule`。
3. 倒计时尚未归零时玩家进入战斗或与敌对目标交战，SHALL 判定为 `EarlyPulled`，立即结束 `CountdownModule` 并携带已有手动收据进入 `CombatOpeningModule` 的 `EarlyPullEntryStepIndex`。

#### Scenario: 倒计时在剩余 800ms 被玩家取消
- **WHEN** 倒计时在 `800ms` 处消失且距上一采样帧经过 `16ms`（墙钟投影 `784ms > 150ms`）
- **THEN** 宿主将状态标记为 `Cancelled`，不开启 `PullWindowOpen`，取消倒计时起手且不进入进战起手

#### Scenario: 倒计时跨 400ms 卡顿帧自然归零
- **WHEN** 倒计时上一帧为 `349ms`，经 `400ms` 掉帧后消失（墙钟投影 `-51ms <= 150ms` 且 `prevCountdownMs <= 1000ms`）
- **THEN** 宿主将状态标记为 `NaturalZero` 并开启 `3000ms` `PullWindowOpen`，允许拉怪步与进战起手连续衔接

#### Scenario: 倒计时中途无空帧重启
- **WHEN** 倒计时在剩余 `8000ms` 时直接跳变至 `15000ms`
- **THEN** 宿主递增 `CountdownGeneration`、重置倒计时游标并按 `15000ms` 重选轨道，已持有的准备状态不会重复施放

#### Scenario: 倒计时剩 3 秒时队友提前抢开
- **WHEN** 倒计时剩余 `3000ms` 时进入战斗
- **THEN** 宿主结束倒计时阶段，保留当前已确认收据，立即从 `EarlyPullEntryStepIndex` 进入 `CombatOpeningModule`（若 `N = 0` 则当帧交还常规循环）

### Requirement: 进战起手与机制避险、候选预检及前瞻协同共存
`CombatOpeningModule` 激活期间，宿主 SHALL 保持机制安全优先并协同 v3 协作能力：
1. 宿主 SHALL 预瞄下一条待执行的读条 GCD 起手步，在其读条落入前瞻视野时合成并发布 `OutlookCastPreview`，供移动与停步冲刷使用。
2. 提交任何起手步前 SHALL 执行与候选路径同源的环境预检（读条时限、凝视禁弧、危险移动路径、射程与视线）。遇环境阻断时，优先尝试该步声明的 `FallbackAction`；否则按 `MechanicsYieldPolicy` 处理：GCD 默认 `YieldToCandidateResolver`，在当帧置 `IsYieldingForMechanics = true` 并开放 `WithCandidates`/`WithOutlook` 让渡单帧给常规 Resolver，同时暂停起手步超时计时（受 `MaxMechanicsYieldMs` 上界约束）；oGCD 默认 `PauseStepWait`。
3. 宿主上层安全动作以及 `PriorityInterruptionPolicy.Preempt` 请求抢占帧时，SHALL 仅暂停当前起手步超时计时，不得清除绑定或中止起手。
4. `CombatOpeningModule` 期间，宿主 SHALL 允许非冲突的近战自动真北（除非当前步声明 `HoldGcdCycle`）与空闲插槽位移，且起手步骤豁免时间轴 `0..5s` `AllowBurstWindow` 禁爆发锁。
5. 达到末步、`MaxDurationMs`、角色死亡、脱战或显式交还时，SHALL 当帧零空档交还常规循环。

#### Scenario: 进战起手读条步遭遇机制走位阻断
- **WHEN** `CombatOpeningModule` 当前步为读条 GCD 且环境预检返回 `CastDoesNotFit`，该步未声明可用 `FallbackAction` 且策略为 `YieldToCandidateResolver`
- **THEN** 宿主在当帧将 `CombatFrame.Opener.IsYieldingForMechanics` 置为 true 并让渡给带 `WithCandidates` 的常规 Resolver 施放瞬发移动替代技，起手步超时计时暂停；走位结束后起手无缝恢复

#### Scenario: 机制让渡超过最大让渡时限
- **WHEN** `CombatOpeningModule` 持续让渡时间超过 `MaxMechanicsYieldMs`（默认 `5000ms`）
- **THEN** 宿主结束进战起手并在当帧零空档交还常规纯优先级循环，不发生步骤超时卡死

#### Scenario: 稀疏交错起手仅接管指定 GCD 锚点
- **WHEN** 时间轴或起手声明 `OpeningFallbackMode.InterleaveResolver`，仅在 `GcdAnchor = 2` 声明药水/爆发步
- **THEN** 第 0、1 个 GCD 周期由常规纯优先级 Resolver 填充，第 2 个 GCD 锚点由 `OpenerRuntime` 接管执行指定步，随后继续交还

### Requirement: 进战起手期间的手动介入采用多槽位前瞻与默认立即交还策略
`OpenerRuntime` SHALL 维护容量不少于 8 槽的零分配手动收据环，接收来自拦截热栏、未拦截原生施法（含本地玩家物品/药水）与热键/命令的已确认手动动作（经规范 `ActionCatalogKey` 归一化），且未消费收据跨越步骤推进保留至有效 TTL（不随换步清空）。失败、被拒或超时的手动尝试 SHALL NOT 写入已确认收据，也不得干扰起手。

手动动作确认后的恢复行为 SHALL 遵守以下规则：
1. **倒计时阶段**：匹配当前或后续步骤 `k` 时置位跳过，不重复施放；无关手动 oGCD 正常织入并暂停步计时；提前手动拉怪时以 `EarlyPulled` 结束倒计时并保留收据进入进战起手。
2. **进战起手阶段**：
   - 无关手动 oGCD SHALL 正常织入并暂停当前步计时，绝不中止起手。
   - 匹配当前步 `N` 时消费收据并推进至 `N+1`；前瞻匹配后续步 `N+1..N+4` 时标记已满足并在游标到达时自动跳过。
   - **不匹配的手动 GCD** SHALL 按步骤或模块配置的 `ManualDeviationPolicy` 处理，**默认策略为 `ManualDeviationPolicy.HandBackToRotation`**——在当帧零空档立即将控制权交还常规纯优先级循环；仅当起手或步骤显式配置 `ResyncToLaterStep` 或 `PauseAndResume` 时，才执行向后重同步或有界暂挂恢复。
3. 手动 GCD 覆盖已排队起手 GCD（`OverwriteQueuedGcd`）时，宿主 SHALL 在释放排队绑定前已锁定本步预期意图，确保玩家手按与当前步完全一致的 GCD 时被正确识别为匹配推进而非误判偏离。

#### Scenario: 进战起手期间手按不匹配的手动 GCD 默认立即交还常规循环
- **WHEN** `CombatOpeningModule` 使用默认 `ManualDeviationPolicy.HandBackToRotation`，当前步期待技能 A，玩家手动确认了与当前步不匹配的 GCD 技能 B
- **THEN** 宿主立即结束进战起手并在当帧零空档将决策权交还常规纯优先级循环

#### Scenario: 进战起手期间显式 opt-in 重同步或暂挂恢复
- **WHEN** 某定制起手显式声明 `ManualDeviationPolicy.ResyncToLaterStep`（或 `PauseAndResume`），玩家在步 N 手动确认了步 N+2 的 GCD（或插入了 1 个非匹配 GCD）
- **THEN** 宿主按显式配置的策略将游标重同步至对应步骤（或在不超过 `MaxPauseInsertedGcds` 范围内恢复步 N），超出上界后仍安全交还常规循环

#### Scenario: 进战起手期间手动双插并提前预插下一步能力技
- **WHEN** 玩家在步 N 的 GCD 窗口内手动连续确认一个无关防御 oGCD 与步 N+1 的进攻 oGCD
- **THEN** 两个收据同时保存在手动收据环中且不互相覆盖；步 N 推进至步 N+1 时收据仍有效，步 N+1 识别已满足并自动跳过，不卡死也不重复施放

#### Scenario: 手动 GCD 覆盖已排队的相同起手 GCD 不误中止起手
- **WHEN** 起手步 N 已将技能 A 排入游戏 GCD 队列，玩家在队列窗口内手动按下同一技能 A 触发 `OverwriteQueuedGcd`
- **THEN** 宿主基于释放绑定前已锁定的预期意图判定技能 A 与步 N 匹配，确认后平滑推进至步 N+1，不误触发偏离交还
