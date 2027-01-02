## MODIFIED Requirements

### Requirement: 每帧按固定全序运行一次完整决策管线
战斗循环 SHALL 只有一个逐帧决策入口。每次 Update 先处理作者交互输入与倒计时时钟观测，发布帧与事件，推进阶段和预报，执行选前策略、选敌和机制约束，再派发本帧到期的原时间轴绑定。普通决策 SHALL 按手动介入观测、结算既有 attempt、推导执行窗口、生命周期与起手协调、选择意图和提交的顺序至多运行一次。跳帧仍消费输入。

NamedCommand、OpenerRuntime、resolver 与宿主 utility 仍须通过对应窗口闸。时间轴 SHALL NOT 自行提交或启动平行管线。重入逐帧入口 SHALL 直接返回，不开启新配额。

#### Scenario: 帧开始时已暂停
- **WHEN** 帧头观察到暂停
- **THEN** 本帧不运行普通职业决策或包回调，仍处理作者输入、帧发布、宿主观察和既有 attempt 关联；只保留满足独立授权条件的机制动作

#### Scenario: 同帧控制可见
- **WHEN** 时间轴激活项在第 N 帧的 swap 中发布 Damage Hold
- **THEN** 第 N 帧后续的 Opener/resolver 阶段读取同一快照版本，且不存在平行的时间轴路径

#### Scenario: 替换改变授权义务
- **WHEN** 替换把候选换成更敏感的实际动作
- **THEN** 最终闸口按替换后的当前控制与当前执行窗口重新判定，拒绝时不回退到先前候选，也不创建 `ActionAttempt`

#### Scenario: 新提交不消费当前事件
- **WHEN** 激活项或命令在第 N 帧产生新的执行候选
- **THEN** 它不能消费第 N 帧已冻结批次中用于既有 attempt 关联的事件

### Requirement: 执行工作有界且只有单一归属
触发器、激活项、控制项、待处理的命令/起手步骤、每个激活项的 action、条件 AST、时间轴变量与诊断 SHALL 具有宿主配置的有限容量。容量在 prepare 时检查，按稳定顺序拒绝最新的项，并返回封闭的 `CapacityExceeded(partition)`。

#### Scenario: 激活项容量耗尽
- **WHEN** 稳定排序后的合格激活项超过每帧或会话容量
- **THEN** 较晚的项被确定性地拒绝，且其他执行工作不变

### Requirement: 执行窗口关闭时跳过新的动作决策
宿主 SHALL 根据动画锁、GCD 排队窗口、读条、已提交动作的预留、延迟、安全余量与插槽容量计算 `CanSubmitGcd` 和 `CanSubmitOgcd`。两者均为 false 时 SHALL 跳过普通 OpenerRuntime 提交、Always/GCD/oGCD resolver、动作目标解析与新提交。独立选敌感知、只读运动前瞻（含起手合成的 `OutlookCastPreview`）、帧事件、已提交关联、倒计时与时间轴观察、控制与诊断仍可推进；前瞻不得产生动作。关窗是等待而非错误，不产生警告，不因动画锁暂停整个循环。

#### Scenario: 动画锁期间没有开放执行窗口
- **WHEN** 当前 `CanSubmitGcd` 和 `CanSubmitOgcd` 均为 false
- **THEN** 该次 Update 不调用动作决策回调，但仍发布帧/事件并处理 `Submitted` 确认

#### Scenario: GCD 排队窗口在动画锁结束前开放
- **WHEN** `CanSubmitGcd` 为 true 且 `CanSubmitOgcd` 为 false
- **THEN** 系统只运行可产生 GCD 的决策路径，不运行 oGCD 路径

#### Scenario: 时间推导容量耗尽
- **WHEN** 短 GCD 窗口的物理可容纳插数已被确认插满（或窗口剩余时间容不下新插的锁预算）
- **THEN** `CanSubmitOgcd` 为 false，oGCD 决策路径跳过，且 GCD 排队段与 oGCD lane 不存在重叠的开放区间

### Requirement: 每帧最多提交一个动作
OpenerRuntime、优先请求、手动热栏队列、resolver、宿主 utility、Sprint/Potion/Item 及允许的暂停或无 ACR 机制直发 SHALL 共享每次 Update 最多一次游戏动作请求的配额。正式提交前 SHALL 实时校验锁定目标、射程、视线、动作状态、授权和对应窗口。在正式解析、校验或请求失败后 SHALL 给出固定失败原因，终止本帧新动作，不回退、重试或创建 attempt。请求调用前即占用配额，即使返回 false 或抛错也不返还。

#### Scenario: 最终实时校验失败
- **WHEN** resolver 的候选在回调后目标已不可用
- **THEN** 本帧以固定错误码终止且不提交、不重选目标、不创建 attempt

#### Scenario: Plan 已提交动作
- **WHEN** 活动中的起手（`OpenerRuntime`，替代旧 Plan）在本帧成功调用游戏动作请求
- **THEN** 本帧 resolver 和 utility 不得再提交第二个请求

#### Scenario: 暂停时两项机制请求同时到期
- **WHEN** 暂停时必要疾跑和机关技都已授权且可用，硬截止相同
- **THEN** 只请求机关技；硬截止不同时优先更早者，任何返回结果均不允许本次再发另一项

#### Scenario: 同毫秒连续更新
- **WHEN** 两次独立 Update 的采样时刻相同，第一轮请求被游戏拒绝
- **THEN** 第一轮不补发；第二轮根据新帧与新窗口重新决定，不继承上轮尝试或重试工作

### Requirement: 生命周期事件与执行事件恰好投递一次
普通调度请求返回 true 后，宿主 SHALL 创建唯一 attempt，投递 `Submitted`，随后仅可恰好一次进入 `Confirmed`、`Rejected`、`TimedOut` 或 `Cancelled`。接受不等于确认。活动会话按执行顺序接收适用的 attempt 转换、起手状态迁移（`ExecutionEventKind.OpenerStateChanged`）、具名请求终态及生命周期事件。暂停或无包时的独立机制直发 SHALL 单独记结果，不虚构包侧 attempt 或补发包回调。停止、会话替换或持有者关闭取消尚未终结的 attempt；同类 GCD 接管、玩家或机制断条、死亡或跨区导致无法成立时提前静默取消，不产生超时告警。晚到事件 SHALL NOT 改写终态。

#### Scenario: 动作在下一帧被确认
- **WHEN** 第 N 帧提交且第 N+1 帧收到确认
- **THEN** 同一 attempt 先产生 `Submitted`，再产生 `Confirmed`

#### Scenario: 已提交的 attempt 超时
- **WHEN** 截止时刻到达且没有兼容的终态事件
- **THEN** attempt 恰好一次进入 `TimedOut` 并向当前会话投递该事件

#### Scenario: 在途排队 GCD 被新动作接管或因断条作废
- **WHEN** 一条尚未确认的 `Submitted` GCD attempt 因读条被打断、被新的 GCD 提交接管，或玩家在未确认前发生死亡/跨区读图
- **THEN** 宿主提前将该 attempt 恰好一次转移为 `Cancelled` 终态并释放预留状态，不产生 `TimedOut` 告警日志，且后续晚到事件不得改写其终态

### Requirement: 提交失败会终止当前帧
任一候选在进入目标解析或最终提交阶段后失败，调度器 SHALL 停止本帧剩余的 OpenerRuntime、resolver 与 utility 新动作路径，同时继续诊断与既有 `Submitted` 关联。下一次 Update 可由包基于新帧重新决策，但宿主 SHALL NOT 保存失败候选作为阻塞项或重试工作。

#### Scenario: MemApi 拒绝请求
- **WHEN** 游戏动作请求返回 false
- **THEN** 本帧剩余动作决策停止且下一帧不存在宿主自动重试

### Requirement: 自动起手在抢开和手动插入后恢复
调度器 SHALL 通过统一 `OpenerRuntime` 与 `ManualInterventionEngine` 协调倒计时抢开、取消重开与四来源手动介入恢复（详细状态机见 `combat-routine-opener`）：不重复提交已确认步骤、不将未确认输入当作成功，时间轴与坦克支援条以非破坏性 `PriorityInterruptionPolicy.Preempt` 抢占单帧而不中断起手。

#### Scenario: 提前进战
- **WHEN** 倒计时尚未归零即进入战斗
- **THEN** 宿主以 `EarlyPulled` 结束倒计时并保留已确认收据，立即进入 `CombatOpeningModule` 的 `EarlyPullEntryStepIndex`（若 `N = 0` 则当帧交还常规循环），已经提交的预读保留原有结算

#### Scenario: 玩家手动确认技能
- **WHEN** 玩家经任意来源手动确认技能，且处于活跃起手阶段
- **THEN** 匹配当前步时推进至下一步，前瞻匹配 `N+1..N+4` 时标记跳过，无关手动能力技占用实际窗口不中止起手，冲突的不匹配手动公共冷却动作默认（`HandBackToRotation`）当帧交还常规循环

#### Scenario: 早期时间轴减伤与起手共存
- **WHEN** `CombatOpeningModule` 正在执行时，时间轴或 `TankSupportBar` 派发一条 `PriorityInterruptionPolicy.Preempt` 减伤 oGCD
- **THEN** 该减伤在当前帧优先提交并暂停起手步超时计时，不清除起手绑定、不中止起手，起手在下一可用窗口继续推进

## ADDED Requirements

### Requirement: 四来源手动介入经零分配规范键归一并统一入账
宿主 SHALL 统一接入四类玩家手动输入：（1）拦截热栏（在非 PvP 战斗中、倒计时中及 `PullWindowOpen` 期间生效）；（2）未拦截的原生游戏施法 `ActionEffect`（含本地玩家 `ActionType.Item` 效果与无在途尝试时的物品复唱边沿检测，排除自动攻击与非本地玩家事件，记为 `ExecutionOrigin.HostManualExternal`）；（3）自定义热键、ACR 热键与用户命令；（4）玩家移动/主动断条（区别于机制强制断条）。

所有手动与热键来源在进入 `ExecutionHistory`、恢复环与帧快照前，SHALL 经零分配 `CanonicalActionKeyResolver` 归一化为当前 `ActionCatalog` 的真实 `ActionCatalogKey`（优先精确 `CanonicalId` 匹配，其次替换 ID 与实时 `ActionStates` 解析，未入目录动作使用有界缓存稳定键），SHALL NOT 生成覆盖已录目录技能的 `"host.manual.*"` 或 `"host.custom-hotkey.*"` 假键。

#### Scenario: 未开启拦截模式时玩家手动按出连击或爆发药
- **WHEN** `QueueManualActions` 关闭，玩家手动在原生热栏施放目录内连击技或爆发药
- **THEN** 宿主观测到本地玩家 `ActionEffect`（或物品效果/复唱边沿），将其归一化为真实的 `ActionCatalogKey` 并以 `ExecutionOrigin.HostManualExternal` 写入 `ExecutionHistory` 与 `CombatFrame.ManualIntervention`，ACR 的 `RecentActionUse.Find` 与起手恢复环均能命中

#### Scenario: 倒计时期间开启热栏拦截
- **WHEN** `QueueManualActions` 开启且当前处于非 PvP 倒计时或 `PullWindowOpen` 期间，玩家按下热栏技能
- **THEN** 宿主正常拦截排队并归一化动作键，与进战后热栏拦截路径一致

### Requirement: 手动 GCD 通道持有时间严格有界且不因不可用状态死锁
当拦截热栏队列中存在待提交的手动 GCD 时，宿主 SHALL 仅在瞬时窗口等待条件成立（`AnimationLockRemainingMs > 0`、`ServerAckPending` 或 `ErrorCode.WindowUnavailable`）且距按键时刻不超过 `500ms` 时设置 `HoldingGcdLane = true`。当手动 GCD 因 `ActionUnavailable`、`OutOfRange`、`LineOfSightBlocked` 或移动中 `CastGate` 受阻时，SHALL NOT 锁住自动 GCD 通道；当技能剩余冷却大于该排队请求的剩余 TTL 时 SHALL 立即丢弃该请求。

#### Scenario: 手动按键技能处于长冷却或超距时不冻结自动循环
- **WHEN** 玩家在热栏误按一个仍在 10 秒冷却中或目标超出射程的 GCD 技能
- **THEN** 宿主不锁住自动 GCD 通道（超出剩余 TTL 的长冷却立即丢弃），常规自动 GCD 正常释放

#### Scenario: 手动 GCD 在动画锁尾声短时等待不超过 500ms
- **WHEN** 玩家在动画锁剩余 200ms 时按下可用手动 GCD
- **THEN** 宿主在最多 `500ms` 宽限期内持有 GCD 通道并在窗口开启时优先提交该手动 GCD，超时后立即释放通道
