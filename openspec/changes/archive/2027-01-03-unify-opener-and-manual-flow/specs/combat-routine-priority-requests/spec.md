## MODIFIED Requirements

### Requirement: 强制工作由有界的优先请求表示
Contracts SHALL 定义纯值的优先请求声明 `PriorityRequestTemplate`。一条声明 SHALL 携带 `ActionCatalogKey`、`ActionLane`、`PriorityClass`、一个数值形式的优先级、一个显式 `ActionTarget`、`WeaveTiming`、有限的 TTL、可选的 replacement key、封闭的起手交互策略 `PriorityInterruptionPolicy`（`PreserveOpener`、`Preempt`、`InterruptOpener`），以及 `ConfirmPolicy`。宿主签发的 `RequestId`、所属会话、创建时间与到期时间由宿主在接受请求时附加，并且只能通过提交结果与有界的 `PriorityRequestHistory` 观察到。请求 SHALL 进入宿主调度器，且 SHALL NOT 暴露或篡改它的队列、weave 计数、attempt、槽位或游戏动作 API。

其中 `PriorityInterruptionPolicy.Preempt` SHALL 表示非破坏性单帧抢占：允许请求在当前帧优先于 `OpenerRuntime` 提交，同时暂停起手当前步超时计时，SHALL NOT 清除起手已绑定状态或中止起手；时间轴命令与 `TankSupportBar` 默认使用 `Preempt`。

#### Scenario: 诗人热键请求一次应急动作
- **WHEN** 一个符合条件的诗人热键派发一条合法的高优先级请求
- **THEN** 调度器返回结构化的 accepted 结果，并让该请求走常规执行窗口与 submission gate 的评估

#### Scenario: Preempt 请求在起手期间单帧抢占而不中断起手
- **WHEN** 一条携带 `PriorityInterruptionPolicy.Preempt` 的时间轴减伤或支援栏请求在起手期间具备提交资格
- **THEN** 该请求优先占用本帧提交配额并暂停起手步计时，不清除起手绑定，也不触发起手偏离中止

#### Scenario: 请求携带未知的动作键
- **WHEN** 一条请求引用了当前已冻结的动作 catalog 里不存在的条目
- **THEN** 它以稳定的 reason 被拒绝，且调度器状态不变
