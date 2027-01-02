## MODIFIED Requirements

### Requirement: 热键绑定已声明的命名流程
定义 SHALL 以 `(PackageId, RotationId, hotkeyKey)` 标识，并引用当前发布版本的 `Binding`。`BindingKind` SHALL 封闭为三种：`Command`（代码决定，名称命中已声明的 `Command`）、`Mutation`（声明式偏好，名称命中已声明的 `NamedSettingMutation.Key`，派发即应用该 mutation）、`PriorityRequest`（声明式动作，名称命中已声明的模板 source key）。热键声明本身 SHALL 是纯值：SHALL NOT 携带回调、predicate、直接动作、目标或意图。每个热键的 `Binding.Name` SHALL 在 rotation 冻结时命中对应宣告集合；未命中 SHALL 在加载期以 `InvalidDefinition` 拒绝整候选，而不是在运行期静默不分派。

#### Scenario: 注册回调上下文
- **WHEN** 定义携带 predicate 或上下文回调
- **THEN** 完整事务被拒绝

#### Scenario: 热键绑定的名称命中不到任何已声明的目标
- **WHEN** 一个热键声明的 `Binding`，其 `Name` 为 `"start.unknown"`，且不存在同名的 `Command`、`Mutation` 或 PriorityRequestTemplate
- **THEN** rotation 冻结在发布之前拒掉整个候选，而不是让该热键静默地永不触发

#### Scenario: 热键试图绑定 plan
- **WHEN** 一个热键声明指向旧版 plan key 或任意未声明名称的绑定
- **THEN** v4 不存在指向 plan 的绑定种类，该绑定不落到任何已宣告集合，冻结拒绝整个候选

#### Scenario: 热键绑定到 mutation
- **WHEN** 一个热键绑定到已声明的 mutation key，用户按下该键位
- **THEN** 宿主应用该 mutation，设置值在下一次设置快照生效，热键不提交任何动作

### Requirement: Command 让热键行为可编程
绑到 `Command` 的热键使作者能用代码决定行为。command 回调 SHALL 接收当前 `ICombatFrame` 与回调上下文，并 SHALL 只返回 `Completed`、`Rejected` 或 `Execute(ActionIntent)`（v4 移除 `RequestPlan`）：

- `Execute` 允许作者读帧自算目标（如按角色顺序挑出带指定状态的队友），提交一个由 catalog 支撑的意图；
- `Completed` 表示"已处理但故意不产生动作"（打日志、发 IPC、写命名事实），该次按键 SHALL 被消费；
- `Rejected` 表示当前不该处理，该次按键 SHALL NOT 被消费，宿主 SHALL 继续尝试同键的下一候选。

宿主 SHALL 在**热键求值所在的同一次调用**内、对当前已发布的帧调用该回调，SHALL NOT 为其引入新的每帧回调或第二条提交路径。回调 SHALL 复用 resolver/opener/command 同一套调用租约与错误口径（抛异常 SHALL 以稳定原因拒绝该次派发，SHALL NOT 打断宿主）。`Execute` 携带的意图按 priority-requests 的"代码路径 intent 包装"要求进入调度。

#### Scenario: 读帧选目标的热键
- **WHEN** 一个绑到 `Command` 的热键在按下时返回 `Execute`，其意图的目标由回调从帧里算出的对象 id 给出
- **THEN** 宿主用该意图提交一次请求，目标解析、窗口检查与实时校验与声明式模板完全相同

#### Scenario: 只打日志的热键
- **WHEN** 回调输出一条日志并返回 `Completed`
- **THEN** 该次按键被消费、不产生任何请求，且不因"没有动作"被视为失败

#### Scenario: 回调抛异常
- **WHEN** command 回调抛出异常
- **THEN** 该次派发被拒绝并记录稳定原因，宿主与当前帧不受影响

#### Scenario: 自定义热键拦下按键但选择不处理
- **WHEN** 回调返回 `Rejected`
- **THEN** 该按键不被消费，同键的下一候选仍有机会被派发

## ADDED Requirements

### Requirement: 用户热键与起手协同提交且支持覆盖排队 GCD
来自自定义热键或用户热键（`IsCustomHotkey || InvocationKind.Hotkey`）的 `Forced` GCD 请求 SHALL 具备与拦截热栏一致的 `OverwriteQueuedGcd` 能力，可在排队窗口内覆盖 ACR 或起手已排队的 GCD。所有用户热键、自定义热键与 `TankSupportBar` 发起的 oGCD 请求 SHALL 使用非破坏性抢占（`PriorityInterruptionPolicy.Preempt`），织入窗口并暂停当前起手步计时，SHALL NOT 无条件中断或清除起手绑定。`High` 优先级热键在 `OpenerRuntime` 处于等待或关窗状态时 SHALL 允许穿插执行，不被起手饿死至过期。

所有自定义热键与热键请求写入 `ExecutionHistory` 与恢复环时 SHALL 经规范键解析得到真实 `ActionCatalogKey`，SHALL NOT 使用 `"host.custom-hotkey.*"` 假键。

#### Scenario: 自定义热键 GCD 覆盖已排队的自动 GCD
- **WHEN** 自动循环或起手已在 500ms 排队窗口内排队一个 GCD，此时用户触发一个自定义 GCD 热键
- **THEN** 该自定义热键通过 `OverwriteQueuedGcd` 替换原排队 GCD 并以真实 `ActionCatalogKey` 记入历史

#### Scenario: 起手期间按下防御自定义 oGCD 热键不中断起手
- **WHEN** `CombatOpeningModule` 正在执行时，用户按下减伤类自定义 oGCD 热键或点击 `TankSupportBar` 槽位
- **THEN** 该 oGCD 以 `Preempt` 织入当前可用插槽并暂停起手步计时，不清除起手绑定且不中止起手

#### Scenario: 起手等待窗口期间放行 High 优先级热键
- **WHEN** `OpenerRuntime` 当前步正在等待后续窗口或 `GcdAnchor`，玩家按下 `PriorityClass.High` 动作热键
- **THEN** 调度器放行该 `High` 优先级热键，不使其因起手活跃而饿死超时
