## MODIFIED Requirements

### Requirement: rotation 的各项能力用流式按需组合

契约 SHALL 提供一个封闭的流式 `Rotation`，它的创建不带参数并返回一个 builder；resolver、界面、起手预设集合（`Openers(...)`）、命令、生命周期、事件与释放 SHALL 都是可选的链式操作；将来加一个可选操作 SHALL NOT 要求已有的 ACR 状态类去实现新的接口成员。**生命周期 SHALL 拆成三个按时机分开的链式操作 `OnEnter` / `OnExit` / `OnUpdate`，各自最多设置一次、互不牵连**：只声明其中一个 SHALL 合法，且每个时机对应一个独立的宿主回调注册单元。Enter/Exit 收不收帧的通知委托，Update 收带帧的委托——同一个委托同时服务多个时机（或要求作者按事件种类分支）的形状 SHALL NOT 出现。resolver SHALL 经 `Rotation.Resolver(ResolverLane lane, ResolverCallback handler)` 注册，不需要手写字符串键；同一 lane 内的声明序就是调用序（没有显式数字优先级）。这套 API SHALL NOT 接受 resolver key 参数、也不接受单独的声明列表、单串 switch 回调或数字优先级字段。handler 是具名方法时，宿主 SHALL 从该委托的 `Method.Name` 自动派生每个 resolver 的诊断名（例如 `"GcdBurst"`）；是 lambda 时 SHALL 退回成带 lane 前缀的序号（例如 `"Gcd:#3"`）。命令 SHALL 经 `Rotation.Command(NamedCommandCallback handler)` 注册，不需要手写名字参数；宿主 SHALL 用同一套办法自动派生诊断名。起手预设 SHALL 经 `Rotation.Openers(...)` 声明为不可变 `OpenerProgram` 列表（取代 v3 的 `Rotation.Plans(...)`）。时间轴行为 SHALL NOT 是 `Rotation` 的链式能力：时间轴由外部时间轴 JSON/脚本声明（见 `combat-routine-trigger-timeline`），不内嵌在 rotation 里。

#### Scenario: 最小 rotation
- **WHEN** 一个包返回 `Rotation.Create().Resolver(ResolverLane.Gcd, filler)`，不链任何可选操作
- **THEN** 宿主只加载那一个 resolver，给它自动派生的诊断名，不注册任何可选回调

#### Scenario: resolver 的诊断名取自方法名
- **WHEN** 某个 resolver 以 `rotation.Resolver(ResolverLane.Gcd, GcdBurst)` 注册
- **THEN** 宿主从 handler 的 `Method.Name` 派生出带 lane 前缀的诊断名（例如 `"Gcd:GcdBurst"`）

#### Scenario: lambda resolver 取序号兜底名
- **WHEN** 某个 resolver 以 `rotation.Resolver(ResolverLane.Gcd, (_, _) => ResolverResult.NoDecision)` 注册
- **THEN** 宿主派生出诊断名 `"Gcd:#0"`，因为 lambda 的编译器生成名不是人可读的

#### Scenario: 三个生命周期时机各自可选且互不牵连
- **WHEN** ACR 只链 `OnUpdate(...)`，完全不声明 `OnEnter` / `OnExit`
- **THEN** 冻结与加载都通过，宿主只为 Update 注册回调单元；反过来只声明 `OnExit` 也合法

#### Scenario: 同一时机声明两次
- **WHEN** ACR 对同一个时机链两次（例如两次 `OnExit(...)`）
- **THEN** 第二次声明当场抛，不等到冻结

### Requirement: 流式声明只冻结一次

宿主 SHALL 在候选准备阶段深拷贝、冻结并校验返回的 `Rotation`。冻结 SHALL 递归把 action catalog、resolver 声明（含自动派生的键、lane 与绑定的 handler，并保持声明序）、`OpenerProgram` 列表（含倒计时轨道、进战步骤与可选 `OpenerStepHook`）、控件选项、有序列表、热键、命名事实声明，以及每一层嵌套集合，都拷成契约侧的不可变值。出现下列任一情形时，冻结 SHALL 拒绝整个候选：任一 resolver 的 handler 为 null；冻结之后再发生改动；同一个单能力被发布两次；同一个 handler 委托在同一 lane 里注册了两次；起手 ID 重复、超过一个默认起手、倒计时轨道区间重叠或单调性非法、`CombatOpening` 步骤数超过 40；跨引用无效（hotkey→binding/command/优先级请求模板，或起手步骤引用未声明的 `ActionCatalogKey`/`Command`/`SettingBoolTrue`）；保留了 package 自己的可变集合；或者回调与声明对不上。命名事实的名字 SHALL 非空白，且在同一个 rotation 内唯一。

时间轴 action 目标与时间轴起手的引用 SHALL NOT 在冻结期校验（冻结只看 rotation 自己声明的名字集合）；那层交叉校验发生在时间轴从磁盘加载时。

#### Scenario: 重复声明同一个能力
- **WHEN** 一个包把同一个单能力链了两次
- **THEN** 候选准备失败，且发生在快照被替换之前

#### Scenario: 同一 lane 里同一个 handler 注册两次
- **WHEN** 一个包用同一个 handler 调了两次 `rotation.Resolver(ResolverLane.Gcd, GcdBurst)`
- **THEN** 冻结抛 `InvalidOperationException`，候选回滚

#### Scenario: 起手引用未声明的动作键或倒计时轨道重叠
- **WHEN** 一个包声明的 `OpenerProgram` 引用了不在 `ActionCatalog` 里的 `ActionCatalogKey`，或两条 `CountdownTrack` 区间重叠
- **THEN** 冻结抛 `InvalidOperationException`，候选整目录回滚

#### Scenario: 作者在返回之后改动源列表
- **WHEN** 包在返回 Rotation 之后改动自己的歌序表或起手步骤列表
- **THEN** 已冻结的候选保持不变，且不暴露任何对包内列表的引用
