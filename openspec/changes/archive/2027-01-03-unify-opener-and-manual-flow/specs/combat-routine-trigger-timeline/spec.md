## MODIFIED Requirements

### Requirement: 职业对策轴采用轻量清单与受控阶段脚本
职业对策轴 SHALL 采用 schema v5 轻量元数据清单（顶层白名单包含 `schemaVersion`、`kind`、`id`、`title`、`titleI18n`、`territoryId`、`acrId`、`encounterId`、`encounterHash`、`opener`、`scripts`、`evidence`、`unresolved`）。文档 SHALL 至少声明非空 `scripts[]` 或顶层 `"opener"` 块之一（存在 `"opener"` 时允许 `scripts: []` 或省略 `scripts`）。副本轴（`.encounter.json`）保持 Boss 事实 schema v4 不变。

当声明 `scripts[]` 时，宿主 SHALL 在可回收隔离上下文中经 `ITimelineJobScript` 装载，并在 `Configure(ITimelineJobPlan)` 中使用以 `plan` 为根的平坦配置语句声明阶段（`Phases`）、运行期标志/整数（`DeclareFlag`/`DeclareInt`）、用户选项（`DeclareOption`）、阶段爆发窗（`AllowBurstWindow`/`HoldBurstWindow`）、起手定制（`Opener(...)`）与终端动作完整的监听链（`OnMechanic`/`OnPhaseEnter`/`AtPhaseTime`/`OnCountdown`/`OnPullInit`/`OnStatusApplied`/`OnStatusRemoved`/`OnBossCast`/`OnCombatEvent`/`OnPhaseFrame`）。

`.Run`、`.Poll` 与起手钩子传入的回调 SHALL 仅引用当前编译程序集内的方法组，禁止内联 Lambda 或匿名方法；所有注册与上下文标识符 SHALL 为编译期非空常量字符串。外部 JSON 包含遗留行为树字段、未知顶层字段、非法 `"opener"` 结构或违反静态形状/安全规则（`shape-v7`）的脚本时 SHALL 在加载期整份拒绝。

#### Scenario: 仅声明顶层 opener 块且无 C# 脚本的职业轴
- **WHEN** 一份 schema v5 `.job.json` 声明了合法的 `"opener"` 块且 `"scripts": []`
- **THEN** 文档校验与加载期通过，宿主将该起手降级为 `CompiledOpenerProgram` 并按起手优先级生效

#### Scenario: 未知顶层字段或遗留节点树
- **WHEN** 外部职业 JSON 包含 `root`、`variables`、`rules`、`mitigationPlan`、`burstPlan`、`schedule` 或未在顶层白名单内的字段
- **THEN** 文档校验在加载期失败，回退到无职业对策轴，职业循环照常运行

#### Scenario: 脚本形状违规拒绝加载
- **WHEN** `Configure(ITimelineJobPlan)` 包含条件分支、循环、未终止的监听链、内联 Lambda 或非常量字符串标识符
- **THEN** 编译期静态分析报错并拒绝加载该脚本，不生成或污染运行时计划

#### Scenario: 热缓存命中保持静态元数据一致
- **WHEN** 同一份合法脚本在冷编译落盘后再次从内容哈希缓存加载
- **THEN** 提取得到的注册源码范围、起手覆盖声明与处理函数副作用元数据与冷编译结果完全一致

### Requirement: run 生命周期由战斗上下文界定
run SHALL 在「战斗相关」（`InCombat` 为真、倒计时进行中或 `PullWindowOpen` 为真）时保持单一连续代次；仅在三者全部为假（离开战斗上下文）、换运行时会话、倒计时取消或重新发布时复位，下一次进入战斗上下文重新启动并复位全部声明标志与整数。倒计时重启（`CountdownGeneration` 变化）SHALL 与统一倒计时时钟同步刷新倒计时相关监听状态。事实全部读不到时 SHALL 按「不相关」处理。

#### Scenario: 倒计时归零至进战期间不重置 OnPullInit 与黑板
- **WHEN** 倒计时自然归零进入 `PullWindowOpen = true`、尚未翻转为 `InCombat = true` 的过渡帧
- **THEN** `TimelineInterpreter` 保持同一 `RunGeneration`，不触发 `out_of_combat` 复位，不清空 `OnPullInit` 写入的标志、整数与黑板状态，且进战首帧不重复触发 `OnPullInit`

#### Scenario: 同一场战斗里不重跑已触发监听
- **WHEN** 当前阶段监听或单次时间点已触发，战斗仍在同一阶段继续
- **THEN** 不在同一阶段内重复触发同一监听

#### Scenario: 下一场重新开始
- **WHEN** 离开战斗且不在倒计时与开怪窗内后再次进入战斗
- **THEN** 计划复位重新推进，标志与整数回到声明默认值

## ADDED Requirements

### Requirement: 时间轴支持完整、部分、预设或禁用起手定制
职业对策轴 SHALL 支持通过 `.job.json` 顶层 `"opener"` 块及/或 `ITimelineJobPlan.Opener(...)` 定制起手，并与 `TimelineOptionDefinition` 联动切换变体。时间轴起手 SHALL 支持整体替换（`replace_all`）、按子模块独立覆写（`override_parts`，独立配置 `countdown` 与 `combatOpening` 为 `custom`/`preset`/`inherit`/`none`）、选择 ACR 命名预设（`select_preset`）或禁用（`none`）。当 `.job.json` 与 C# 脚本对同一子模块存在冲突自定义时，静态提取 SHALL 报告冲突诊断（`TLPL020+`）并拒绝发布。

时间轴派发的早期战斗减伤与职能命令 SHALL 使用非破坏性 `PriorityInterruptionPolicy.Preempt`，与活跃的 `CombatOpeningModule` 共享插槽且不中止起手；`OpenerRuntime` 步骤 SHALL 豁免时间轴在 `0..5s` 声明的 `AllowBurstWindow` 禁爆发门控。

#### Scenario: 时间轴自定义起手与 0:10 早期减伤监听共存
- **WHEN** 职业时间轴声明了 12 步自定义 `combatOpening` 与 `AllowBurstWindow("p1", 5_000, 25_000)`，并在 `0:10` 监听全屏减伤命令
- **THEN** 起手在 `0..5s` 内正常执行爆发步不受禁爆发锁阻断，`0:10` 减伤以 `Preempt` 织入空余插槽并暂停起手步超时计时，不中止起手

#### Scenario: 时间轴与脚本同时定义冲突起手子模块
- **WHEN** 同一职业轴的 `.job.json` `"opener"` 与 `ITimelineJobScript` 的 `Opener(...)` 同时对 `combatOpening` 声明自定义步骤
- **THEN** 计划提取阶段报出冲突诊断并拒绝发布，保留上一份有效计划

### Requirement: 能力清单、L1–L5 校验与 Gantt 投影完整覆盖起手
`AcrCapabilityManifest` SHALL 导出 `OpenerPresets[]`（含预设标识、等级范围、倒计时轨道及是否含进战起手）与动作元数据。L1–L5 校验器 SHALL 覆盖时间轴起手：
- L1 校验 `.job.json` schema v5 `"opener"` 结构、枚举、非负时间与步骤标识唯一性；
- L2 校验倒计时轨道单调非重叠、轨道内触发时刻递减及连续超双插告警；
- L3 校验动作键/预设标识/命令名/原始动作 ID 绑定，并将起手消耗的冷却（如爆发药 `270s`、预置减伤与真北）注入阶段图 CD 可达性联合推演，同时告警 `Opener.Countdown` 与 `OnCountdown` 重复动作及进战起手跨入不可选中段；
- L4 在合成倒计时（`-21s..0s`）、开怪窗与前 `30s` 战斗帧验证脚本起手钩子性能（`< 0.2ms/frame`）、零异常与 ALC 卸载；
- L5 执行多档倒计时（含 `21s`/`15s`/`5s`/`0s`）、提前抢开与取消/重开仿真，验证起手完成、`FailedActions == 0`、零步骤超时与早期战斗监听正常确认。

Gantt 投影与 Studio 视图 SHALL 支持有符号时间轴 `[-maxCountdownMs .. fightLengthMs]`、`0:00 Pull` 基准分界线、倒计时档位切换与独立 Opener Lane。

#### Scenario: L3 联合 CD 推演捕获起手药水与后续爆发药冲突
- **WHEN** 时间轴起手在 `-1.5s` 消耗爆发药（冷却 `270s`），且阶段监听在 `2:00` 再次调度爆发药
- **THEN** L3 校验器将起手药水冷却注入阶段图 CD 求解器，并报告 `2:00` 监听冷却不可达诊断

#### Scenario: Studio Gantt 展示负轴倒计时与进战起手轨道
- **WHEN** 投影一份含 `15s` 倒计时轨道与 `12s` 进战起手的职业轴
- **THEN** 投影输出包含 `opener` 分区且时间轴范围覆盖 `[-15000 .. fightLengthMs]`，倒计时步与进战起手步沿 `0:00 Pull` 分界线与 P1 机制和爆发窗对齐显示
