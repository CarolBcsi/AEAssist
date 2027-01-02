## MODIFIED Requirements

### Requirement: 控件定义是强类型的封闭定义

每个控件定义 SHALL 以 `(PackageId, RotationId)` 与它自己声明的控件键标识，并使用与设置、作者页共用的一整套封闭宿主 UI 组件 schema。Toggle、Select、Slider 与有序唯列表 SHALL 使用强类型不可变值（v4 移除遗留的 `UiControlKind.StructuredList` 与 `SettingValueKind.CustomOpenerSteps`）；Button SHALL 没有值，并 SHALL 绑定当前发布版本里的一个 `Binding`（`BindingKind.Command` 或 `BindingKind.Mutation`）。定义 MAY 对其他强类型设置键声明稳定的可见性与可用性依赖，也 MAY 声明具名的流程变更（用于整表或整体顺序替换）。定义 SHALL NOT 携带任意 ImGui 调用、predicate、renderer 或变更回调，SHALL NOT 存在第三条派发路径。

#### Scenario: Button 被持续按住
- **WHEN** 用户跨帧一直按住 Button
- **THEN** 宿主只为按下那一次边沿准备一次 Command 或 Mutation 调用，且不保存 button 的值

#### Scenario: 诗人歌序变化
- **WHEN** 一次具名流程提交了一份合法且不重复的有序歌曲列表
- **THEN** 下一份设置快照给出完整不可变的替换顺序，界面上不会出现改了一半的列表

#### Scenario: 被依赖的 QT 被关掉
- **WHEN** 某个父 QT 的取值让子项阈值不适用
- **THEN** 宿主按声明的依赖确定性地求值，同时保留子项已持久化的强类型值

### Requirement: 控件改动在框架主线程上事务性发布

活跃的 rotation 会话 SHALL 只在框架主线程接受完整候选事务。重复键、非法的默认值/排版/依赖、依赖成环、非法的 Select 选项、非有限或倒置的 Slider 上下界、默认值超界、有序列表项重复或指向未声明项、组件身份重复、无法解析的 NamedCommand/Mutation、以及值种类不兼容，SHALL 拒绝整个事务。界面改动与具名流程变更 SHALL 只写出一份待定的不可变候选，SHALL NOT 修改当前帧的设置快照。

#### Scenario: Slider 默认值超出范围
- **WHEN** schema 里 Slider 的默认值小于下界或大于上界
- **THEN** 整套 schema 事务被拒绝，最后一份有效发布保持不变

#### Scenario: 自定义起手超出容量
- **WHEN** 控件事务提交超出宿主声明上界的有序列表变更，或携带已废弃的结构化自定义起手列表
- **THEN** 整个变更被拒绝，之前那份有效发布保持不变

#### Scenario: QT 依赖成环
- **WHEN** 两条控件定义互相依赖
- **THEN** 候选准备阶段拒绝整个控件发布

#### Scenario: Button 引用了未知的命名命令
- **WHEN** schema 提交时无法在同一次 rotation 发布里解析 Button 绑定的 Command 或 Mutation
- **THEN** 事务被拒绝，不创建任何不可执行的控件

### Requirement: 控件值快照是按帧绑定的不可变强类型值

宿主 SHALL 在每个 Update 边界自动发布一份不可变的作者界面快照（`RotationUiSnapshot`，由控件与设定两部分 `SettingSnapshot` 组成），其中只含 `(PackageId, RotationId)`、发布版本号与完整的封闭强类型值，并 SHALL 把它作为当前作者发布的一部分提供给 resolver、`OpenerStepHook`、NamedCommand、生命周期回调与执行事件回调。读取结果 SHALL 只有 `Found`、`UnknownKey`、`WrongKind(expected, actual)` 三种，SHALL NOT 做类型强转、SHALL NOT 回退、SHALL NOT 去读可变的注册表。

#### Scenario: resolver 读到刚发布的作者值
- **WHEN** 第 N+1 帧开始，且第 N 帧的变更已提交
- **THEN** 第 N+1 帧的 resolver 从回调那份发布里读到新的强类型值

#### Scenario: resolver 用错值种类
- **WHEN** resolver 把一个 Select 键当 Bool 读
- **THEN** 返回 `WrongKind`，快照与已持久化的值都不变

## ADDED Requirements

### Requirement: 宿主原生起手选择器替代脆弱字符串设置查找
宿主 SHALL 在状态胶囊与设置面板提供一等原生 `OpenerSelector` 界面，直接绑定当前生效的 `OpenerCoordinator` 状态，展示并允许切换：当前生效来源（时间轴覆盖 / 用户自定义 / ACR 内置预设 / 关闭）、ACR 声明的 `OpenerProgram` 预设列表、倒计时档位模式（`Auto` / `21s` / `15s` / `10s` / `5s` / `0s` / `Off`）以及「忽略时间轴起手」覆盖开关。宿主 SHALL NOT 再按硬编码字符串键 `"opener"` 探测 ACR 的 `Select` 控件作为起手选择器。

#### Scenario: 状态胶囊展示时间轴起手覆盖并支持一键忽略
- **WHEN** 当前副本加载了包含自定义起手的时间轴
- **THEN** 状态胶囊与起手面板明确标出当前起手来源为「时间轴」，用户勾选「忽略时间轴起手」后立即按「用户自定义 > ACR 内置预设 > Off」回退并刷新显示
