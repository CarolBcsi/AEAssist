## MODIFIED Requirements

### Requirement: 包发布是事务性且原子的
一个候选事务 SHALL 私下持有全部定义、元数据、回调注册、冻结的 action catalog、采样配置、作者声明、`OpenerProgram` 列表、热键与 timeline 绑定。它 SHALL 校验必需的类型身份、必需声明与重复声明、catalog 有效性与配置的容量。任何类型、catalog、容量、回调形状或声明的校验失败 SHALL 回滚整个包目录候选；提交成功 SHALL 原子发布一份完整不可变快照与 sampler generation，同时保持其他包不变。ACR SHALL 被视为受信任的内部 DLL；它单独的程序集与 Contracts 依赖 SHALL 是可维护性与可测试性的边界，而不是沙箱或对抗性的包安全边界。

#### Scenario: 一个定义准备失败
- **WHEN** 多定义的包里有一个定义不合法
- **THEN** 候选的全部条目被回滚，其它包的发布不受影响

#### Scenario: 必需的声明重复
- **WHEN** 一个候选对同一个必需 capability 发布了不止一份声明
- **THEN** 整个目录候选被拒绝，回调与 sampler 配置都还没有变得可见

### Requirement: 生产包会话只有一个所有者
宿主 SHALL 用同一个生产所有者处理候选准备、回调注册、catalog 采样器发布、原子替换、选择、关闭与可回收卸载。旧发布被替换或删除时，所有者 SHALL 先阻止它产生新工作，再清理 resolver 缓存、具名注册、活跃的 `OpenerRuntime` 状态、待处理的 priority/utility 请求、attempt、strategy/timeline 绑定、作者发布、热键按住/重复状态和 renderer 单元，最后释放 package root。关闭 SHALL 幂等，且旧会话的请求、身份或锁定目标 SHALL NOT 迁移到替换后的会话。

#### Scenario: 已选包被替换
- **WHEN** 新候选成功替换当前 selected rotation
- **THEN** 旧会话不再持有 scheduler、opener、timeline、authoring、sampler 或 UI 回调根，且关闭后可回收

### Requirement: ACR 回调错误不会打断宿主
宿主 SHALL 在 resolver、`OpenerStepHook`、NamedCommand、Enter、Exit、Update 与 execution-event 边界捕获异常并映射为有限诊断。每次调用 SHALL 收到当前回调上下文，其中含当前稳定 rotation 身份、宿主内部的包会话 key（`PackageSessionKey`）、回调种类/key，以及 execution epoch。resolver 故障 SHALL 按其声明策略继续或禁用且不得产生部分 intent；`OpenerStepHook` 故障 SHALL 记录故障诊断并立即将起手交还常规循环；NamedCommand 故障 SHALL 返回 Rejected；Enter 故障 SHALL 使 selection 失败并尝试一次 Exit；Exit 故障 SHALL 继续 stop/close；**Update 故障 SHALL 跳过本帧并只记诊断，每帧继续尝试——SHALL NOT 因它禁用该回调或停用该 rotation**（唯一会停用 rotation 的例外是设置读取出错，见"设置读取出错停用该 rotation"）；execution-event 故障 SHALL 丢弃该次通知并继续 attempt 状态机。异常 SHALL NOT 离开 Update，且故障 SHALL NOT 发布部分回调结果。

#### Scenario: Exit 抛出异常
- **WHEN** 重载关闭旧 selected rotation 且其 Exit 回调抛出
- **THEN** 宿主记录封闭原因、继续关闭顺序，下一帧主循环仍运行

#### Scenario: resolver 回调在构造出决策之后抛出异常
- **WHEN** 一个 resolver 在返回自己的决策之前抛出异常
- **THEN** 宿主按声明的故障策略处理，不发布部分 intent

#### Scenario: OpenerStepHook 抛出异常
- **WHEN** 起手步骤的可选动态钩子抛出非设置类异常
- **THEN** 宿主隔离异常、记录故障诊断并立即将起手交还常规循环，当前帧主循环不受影响

#### Scenario: Update 连续抛出两次
- **WHEN** Update 回调在两帧里各抛一次
- **THEN** 宿主记两条诊断，且第三帧仍然调用该回调（不因异常停用），rotation 保持选中

### Requirement: Loader 消费冻结过的 fluent rotation
loader SHALL 只接受由 Contracts 拥有、经无参 `Rotation.Create()` delegate-first builder 构造出来的 fluent `Rotation`，用候选 ALC 校验非静态回调目标，并且只注册在它那份冻结视图里存在的回调。每个已声明的 resolver key 与命令名 SHALL 在 freeze 时就有绑定的 handler；声明缺 handler 的任何候选，loader SHALL 拒绝。包会话关闭 SHALL 撤销并排空回调、投递可选的 Exit、移除回调单元、清空全部委托根（含 `OpenerStepHook`）、跑清理，并卸载候选 ALC。

#### Scenario: 只注册 resolver
- **WHEN** 一个候选只发布它必需的那个 resolver
- **THEN** 注册表里没有该 rotation 的起手钩子、命令、生命周期或事件回调

#### Scenario: fluent 包卸载
- **WHEN** 一个组合出来的 rotation 被替换或删除
- **THEN** 全部 fluent 与冻结过的委托根都被清空，它的可回收 ALC 能被回收

### Requirement: 包声明只校验稳定身份
包通过程序集级 `[CombatRoutinePackage]` 声明 package id。宿主 SHALL 校验其与入口 `IRoutinePackage.PackageId` 一致。版本不参与稳定身份；加载资格独立校验声明的契约版本，v4 宿主支持 `CombatRoutineContractVersion.MinSupported = 4` 至 `CombatRoutineContractVersion.Current = 4`（含端点）。低于 4 或高于 4 的包 SHALL 以 `IncompatibleContractVersion` 拒绝。

#### Scenario: 声明的 package id 与入口不一致
- **WHEN** attribute 声明的 package id 与 `IRoutinePackage.PackageId` 不同
- **THEN** 整个目录候选以 `InvalidDefinition` 拒绝

#### Scenario: 加载旧版 v1 至 v3 或更高版本包
- **WHEN** 候选声明 `ContractVersion` 为 1、2、3 或 5
- **THEN** 宿主以 `IncompatibleContractVersion` 拒绝该候选，不尝试降级兼容

#### Scenario: 不存在版本协商
- **WHEN** 加载声明版本为 4 或超出 `[MinSupported = 4, Current = 4]` 范围的候选
- **THEN** 只按声明与支持区间判定，不把高版本或旧版本包降级/升格调用；版本不改变已有身份偏好

#### Scenario: 旧特性未显式指定版本
- **WHEN** 包声明了稳定身份但未显式指定 `ContractVersion` 命名参数
- **THEN** 按版本 1 校验，在 v4 宿主上以 `IncompatibleContractVersion` 拒绝，不会因宿主版本提高自动获得新能力

### Requirement: rotation freeze 校验交叉引用
`Rotation.Freeze()` SHALL 在任一已声明的引用解析不到已声明的集合时拒绝整个候选：每个 `RotationHotkey.Binding.Name` SHALL 引用一个已声明的、与它的 `Binding.Kind` 匹配的 Command、Mutation 或 PriorityRequestTemplate；每个 `UiControl.Binding`（Button）SHALL 同样如此；每个 mutation SHALL 引用一个已声明且值类型兼容的 setting key；每个 `OpenerProgram` 步骤引用的 `ActionCatalogKey`、`Command` 与 `SettingBoolTrue` 键 SHALL 分别命中对应声明集合。交叉引用失败 SHALL 抛 `InvalidOperationException`，由 loader 映射成 `PackageResultReason.InvalidDefinition` 并整目录回滚。

外部 timeline 的 action 与 opener 目标引用 SHALL NOT 在 freeze 期校验——它们在 timeline 从磁盘加载时对照当前 rotation 声明的声明名单校验，任一未命中使该次加载被拒绝且不发布该 timeline。

#### Scenario: 热键引用了未声明的绑定
- **WHEN** 一个 rotation 声明的热键其 `Binding.Name` 是 `"hotkey.unknown"`，但没有任何同名 Command、Mutation 或 PriorityRequestTemplate
- **THEN** freeze 抛异常且候选回滚，而不是那个热键在运行期静默地永不派发

#### Scenario: Hotkey 的绑定种类与目标集合不匹配
- **WHEN** 一个 hotkey 声明 `BindingKind.Mutation`，但同名键只在 PriorityRequestTemplate 集合里存在
- **THEN** freeze 拒绝整候选，不把它当作命中

#### Scenario: 非战斗热键绑定动作类目标
- **WHEN** 一个 hotkey 声明 `CombatOnly=false` 且绑定 `PriorityRequest`
- **THEN** freeze 拒绝整候选

#### Scenario: Timeline 引用了未声明的 mutation
- **WHEN** 外部 timeline JSON 的 `SettingMutationAction` 用了未声明的 mutation key
- **THEN** 该 timeline 在加载期被拒绝且不发布，rotation 本身照常运行

#### Scenario: Timeline 起手引用了未声明的动作键
- **WHEN** 外部 timeline JSON 的 `"opener"` 步骤引用了当前 rotation 动作目录里不存在的 `ActionCatalogKey`
- **THEN** 该 timeline 在加载期被拒绝且不发布，rotation 本身照常运行

### Requirement: 契约演化只做加法
`AEAssist4.CombatRoutine.Contracts` 由宿主 ALC 按 simple name 共享唯一类型身份，已编译包绑定宿主当前契约。在同一主契约版本（v4）支持区间内 SHALL 只允许加法演化：新增类型、枚举值、静态方法与重载；给作者只消费的接口提供有兼容默认值的成员；给作者只读的形状添加具名 `init` 属性。本次 v4 切版登记为显式主版本破坏性变更（移除 v3 遗留 `Plan*`/`CustomOpenerStep`/`ActionIntent.PrePull` 并升级 `MinSupported = 4`），切版后须同步更新可执行表面快照基线。

仓库 SHALL 用可执行表面快照测试反射公开成员，包括 record 生成的 `Deconstruct`、`Equals`、`PrintMembers` 和相等运算符，逐行对比基线。在 v4 主版本冻结后，任何未登记主版本升级的删除或改签名 SHALL 使快照测试失败。

#### Scenario: 加法改动后旧包照常加载
- **WHEN** v4 支持区间内执行纯加法演化后，新宿主加载未重编的 v4 包
- **THEN** 原回调和已有通道照常可用，切包、卸载、重载后没有旧会话起手状态或回调泄漏

#### Scenario: 破坏性改动被表面快照阻断
- **WHEN** 在 v4 基线建立后删除公开成员、改变签名或把具名属性挪为主构造参数
- **THEN** 快照测试指出包括 `Deconstruct` 在内的变化，不能仅凭提高次要说明放行

#### Scenario: 给作者实现的接口加成员被判定为破坏
- **WHEN** 给 `IRoutinePackage` 等由 ACR 实现的接口增加抽象成员
- **THEN** 判为不允许的破坏性演化，需另行主版本变更并在变更说明登记
