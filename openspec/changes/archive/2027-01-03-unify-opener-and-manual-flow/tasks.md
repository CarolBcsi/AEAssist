## 1. Wave 1 — Contracts v4 契约切版与 ABI 基线

- [x] 1.1 在 `src/AEAssist4.CombatRoutine.Contracts/Opener/` 新增锁定契约类型：`OpenerProgram`、`CountdownModule`、`CountdownTrack`、`CountdownStep`、`CountdownTriggerKind`、`CombatOpeningModule`、`OpeningStep`、`OpeningFallbackMode`、`MechanicsYieldPolicy`、`ManualDeviationPolicy`（默认 `HandBackToRotation`）、`OpenerActionRef` / `OpenerActionRefKind`、`OpenerTargetSpec` / `OpenerTargetKind`、`OpenerCondition` / `OpenerConditionKind`、`OpenerStepFailurePolicy`、`OpenerStepHook` / `OpenerStepContext` / `OpenerHookResult` / `OpenerHookOutcome`。
  - 验收命令：`dotnet build src/AEAssist4.CombatRoutine.Contracts -c Release -p:Platform=x64`
- [x] 1.2 在 `src/AEAssist4.CombatRoutine.Contracts/CombatFrame/` 与 `Identity/` 新增零分配快照与枚举：`CountdownLifecycleState`、`EncounterSnapshot.{CountdownState, CountdownGeneration, CountdownInitialMs, PullWindowOpen}`、`OpenerRuntimeSnapshot` / `OpenerSourceKind` / `OpenerPhase` / `OpenerCountdownMode`、`ManualInterventionSnapshot`、`CombatFrame.{Opener, ManualIntervention}`、`ExecutionOrigin.HostManualExternal`、`ExecutionEventKind.OpenerStateChanged`、`InvocationKind.OpenerHook`、`PriorityInterruptionPolicy.{PreserveOpener, Preempt, InterruptOpener}`。
  - 验收命令：`dotnet build src/AEAssist4.CombatRoutine.Contracts -c Release -p:Platform=x64`
- [x] 1.3 扩展时间轴与能力清单契约：`TimelineDocumentValidator` 升级 `.job.json` 至 schema v5（顶层白名单新增 `"opener"`，存在 `"opener"` 时允许 `scripts: []` 或省略 `scripts`；`.encounter.json` 保持 schema v4）、在 `ITimelineJobPlan` 新增 `Opener(...)` / `ITimelineOpenerBuilder` 契约，在 `AcrCapabilityManifest` 导出 `OpenerPresets[]` 与 `ActionMetadata[]`。
  - 验收命令：`dotnet build src/AEAssist4.CombatRoutine.Contracts -c Release -p:Platform=x64`
- [x] 1.4 执行 v4 破坏性清理与升版：将 `CombatRoutineContractVersion` 升级为 `Current = 4, MinSupported = 4`；删除 `PlanDefinition` / `WithoutResolverFallback`、`RotationPlanValues.cs`、`Rotation.Plans(...)`（替换为 `Rotation.Openers(...)` 与冻结交叉校验）、`ResolverOutcome.PlanRequest` / `ResolverResult.RequestPlan`、`NamedCommandResult.RequestPlan`、`ActionIntent.PrePull`、`ExecutionWindow.PrePullOpenMs`、`CustomOpenerStep` / `SettingValueKind.CustomOpenerSteps` / `UiControlKind.StructuredList`；同步更新 Contracts 单元测试与 ABI 表面基线快照。
  - 验收命令：`powershell -NoProfile -ExecutionPolicy Bypass -File .agents/scripts/verify.ps1 -Scope host -Class ContractsAbiPhaseOneTests`

## 2. Wave 2 — Host Runtime、Scripting 与宿主 UI

- [x] 2.1 实现统一 `CountdownClockTracker`（替换 `PullWindowTracker` 与各处独立倒计时状态）：实现 `> 500ms` 上跳 `Restarted` 与 `CountdownGeneration` 递增、墙钟投影区分 `NaturalZero`（`expectedRemaining <= 150ms && prevCountdownMs <= 1000ms` 开启 `3000ms` `PullWindowOpen`）与 `Cancelled`、以及 `EarlyPulled` 判定，并将全部状态写入 `EncounterSnapshot`。
  - 验收命令：`powershell -NoProfile -ExecutionPolicy Bypass -File .agents/scripts/verify.ps1 -Scope host -Class CountdownClockTrackerTests`
- [x] 2.2 实现零分配 `CanonicalActionKeyResolver` 与四来源 `ManualInterventionEngine`：
  - 在 `InstallPublication` 构建 Tier 1 预建字典（含 `AoeReplacementId`、`AreaDamageReplacementId` 与 `ActionConfirmationRules` 反向映射）+ Tier 2 `ActionStates.Span` 扫描（优先精确 `CanonicalId`）+ 64 槽未录目录缓存，消除 `"host.manual.*"` / `"host.custom-hotkey.*"` 假键。
  - `MemApiManualActions` 与 `ManualActionQueue` 放宽至非 PvP `InCombat || CountdownActive || PullWindowOpen` 拦截，修复 `holdGcdLane` 严格封顶 `<= 500ms`（不可用/超距/移动读条受阻绝不锁通道，超 TTL 长冷却即刻丢弃）。
  - `MemApiCombatEventCapture` 转发本地玩家 `ActionType.Item` 效果，`AttemptLedger.Correlate` + `ConfirmItems` 为未匹配本地玩家 `ActionEffect`（排除自动攻击 `7`/`8`）以单调负序号 `AttemptId` 记入 `ExecutionHistory`（`ExecutionOrigin.HostManualExternal`）。
  - 为自定义/用户 `Forced` GCD 热键补齐 `OverwriteQueuedGcd`，将 `UpperLayerArbitrator` 的时间轴/`TankSupportBar`/热键 oGCD 从无条件 `InterruptPlan` 改为非破坏性 `Preempt`，放行起手等待/关窗时的 `High` 优先级热键，并接入 `ManualCastCancelled` 移动断条识别。
  - 验收命令：`powershell -NoProfile -ExecutionPolicy Bypass -File .agents/scripts/verify.ps1 -Scope host -Class ManualInterventionEngineTests`
- [x] 2.3 实现 `OpenerCoordinator`、`CompiledOpenerProgram` 降级器与零分配 `OpenerRuntime`（删除 `PlanCoordinator`、`PlanStateMachine`、`OpenerAndManualRecoveryPolicy` 与 `prePullOnly` 解析路径）：
  - 按「Timeline > User Custom > ACR Built-in > Off」（含「忽略时间轴起手」开关与等级同步过滤）及多档倒计时 `Auto`/显式/`Off` 生成 `CompiledOpenerProgram`。
  - 实现 `CountdownModule` 四种触发模式（含 `DynamicPrecast` 动态读条+延迟计算与 `ExpireBelowRemainingMs` 跳过）与 `CombatOpeningModule` 三种 `OpeningFallbackMode`（`YieldOnMechanicsBlock`/`InterleaveResolver`/`StrictWait`）。
  - 实现机制避险共存：起手合成 `OutlookCastPreview`、提交前走同源 `ResolverCandidateGate` 预检、单帧有界 `YieldToCandidateResolver`（释放 `WithCandidates`/`WithOutlook` 并置 `IsYieldingForMechanics = true`）、解除非冲突自动真北与空闲位移封锁、豁免 `0..5s` `AllowBurstWindow` 禁爆发锁。
  - 实现 8 槽 `[InlineArray(8)] ManualReceiptRing`（跨 `AdvanceStep` 保留至 TTL、支持 Step `N+1..N+4` 前瞻）、`_lastEvaluatedIntent` 捕获修复 `OverwriteQueuedGcd` 竞争、以及默认 `ManualDeviationPolicy.HandBackToRotation`（与可选 opt-in `ResyncToLaterStep` / `PauseAndResume`）。
  - 验收命令：`powershell -NoProfile -ExecutionPolicy Bypass -File .agents/scripts/verify.ps1 -Scope host -Class OpenerRuntimeTests`
- [x] 2.4 升级时间轴运行时与脚本编译器：更新 `TimelineInterpreter.IsCombatRelevant` 纳入 `PullWindowOpen` 并同步 `CountdownGeneration`（消除 `0s -> InCombat` 误重置 `OnPullInit`/黑板）；在 `TimelineSessionCoordinator` 将时间轴起手推送至 `CombatScheduler.InstallTimelineOpener`；在 `src/AEAssist4.Scripting/` 将 `ShapeRuleVersion` 升级至 `shape-v7`，支持 `ITimelineJobPlan.Opener(...)` 静态提取、`TLSC003` 具名方法组校验与 `.job.json` 冲突诊断（`TLPL020+`）。
  - 验收命令：`powershell -NoProfile -ExecutionPolicy Bypass -File .agents/scripts/verify.ps1 -Scope host -Class TimelineInterpreterTests`
- [x] 2.5 落地宿主原生 `OpenerSelector` UI 与配置清理：删除 `SettingRows.OpenerKey`/`FindOpener`、`StatusCapsule` 字符串 `"opener"` 探测与 `StructuredList` 渲染；在状态胶囊与设置面板提供原生起手来源展示（时间轴/用户自定义/ACR 预设/关闭）、预设切换、倒计时档位模式、用户自定义 JSON 配置文件加载与「忽略时间轴起手」开关，所有新增文案走 i18n（过 `check-ui-copy.mjs`）。
  - 验收命令：`powershell -NoProfile -ExecutionPolicy Bypass -File .agents/scripts/verify.ps1 -Scope host -Fast; node tools/check-ui-copy.mjs`

## 3. Wave 3 — `AEAssist4.ACR.Common`、全 23 职业 ACR 与 `StarterAcr`

- [x] 3.1 在 `acr/src/AEAssist4.ACR.Common/` 落地零分配共享手动介入与起手助手：`ComboStateQuery.EffectiveComboAction`（覆盖全部 14 个连击职业）、`PendingResourceQuery.CountInFlight`（按 `ActualId` + 规范键双匹配覆盖 9 处资源在途点）、`FollowUpGuard.IsAwaitingStatus`（状态过渡防重放）与更新后的 `SelfBurstCadenceTracker`；删除旧 `OpenerAndManualRecoveryPolicy` 遗留助手。
  - 验收命令：`dotnet build acr/src/AEAssist4.ACR.Common -c Release -p:Platform=x64`
- [x] 3.2 迁移 Tier 1 多阶段长倒计时 8 职业（**DNC、PCT、RDM、SAM、NIN、AST、SCH、MNK**）至 v4 `OpenerProgram` 并接入 `ACR.Common` 恢复助手，同步修复既有缺陷：
  - DNC 修复 `-15.5s` 爆发药时机与 `countdown-pull` 配置缺口；
  - NIN 修复 `AutoHide` 倒计时封锁并支持 `-16s` 土遁+隐遁 vs `-5s` 水遁轨道；
  - RDM 将倒计时预读与战斗起手解耦并解除 `.WithoutResolverFallback()` 对 `CasterWindow` 的屏蔽；
  - AST/SCH 将硬编码 `1500ms` 替换为 `DynamicPrecast`；
  - PCT/SAM/MNK 声明 `15s+`/`5s`/`0s` 轨道并补齐手插连击/在途资源/状态防重放守卫。
  - 验收命令：`powershell -NoProfile -ExecutionPolicy Bypass -File .agents/scripts/verify.ps1 -Scope acr -Fast`
- [x] 3.3 迁移 Tier 2/3 其余 15 职业（**MCH、BLM、SMN、BRD、RPR、PLD、WAR、DRK、GNB、WHM、SGE、DRG、VPR、BST、BLU**）、`AEAssist.ACR.BaseClassAI` 及 `templates/ExternalAcr/StarterAcr` 至 v4 契约（`ContractVersion = 4`）：
  - 全部 4 坦克补齐 `CountdownModule` 轨道并修复 `PullAlreadyStarted`；PLD 与 WHM/SGE 改用 `DynamicPrecast`；
  - 全 14 连击职业接入 `ComboStateQuery`，全 9 处资源在途扫描改用 `PendingResourceQuery`，全关键爆发/变形状态接入 `FollowUpGuard`；
  - 移除全部旧 `"opener"` 字符串设置约定与 `ActionIntent.PrePull` 用法。
  - 验收命令：`powershell -NoProfile -ExecutionPolicy Bypass -File .agents/scripts/verify.ps1 -Scope acr -Fast`

## 4. Wave 4 — L1–L5 校验器、Studio Gantt、模拟矩阵与全量门禁

- [x] 4.1 升级 `acr/tools/AEAssist4.Timeline.Validator/`（L1–L5）与能力导出命令：
  - `CapabilitiesCommand` 导出 `OpenerPresets[]` 与动作元数据；
  - L1 校验 schema v5 `"opener"`，L2 校验轨道单调/步骤唯一/超双插告警，L3 绑定校验 + **联合 CD 推演**注入起手 CD（含 270s 爆发药/预置减伤/真北）+ 重复/不可选中告警，L4 验证脚本起手钩子 `< 0.2ms/frame` 与 ALC 卸载，L5 扩展多档起手仿真（`21s/15s/5s/0s`/抢开/取消重开 + 早期战斗减伤共存）；
  - 将仓库官方内容包 `data/packs/_official/` 内现存 `.job.json` 迁移至 schema v5 并重建 Pack v2 索引。
  - 验收命令：`dotnet build acr/tools/AEAssist4.Timeline.Validator -c Release -p:Platform=x64`
- [x] 4.2 升级 `JobPlanProjection` 与 `tools/AEAssist4.Studio/` Gantt 视图：在投影输出新增 `opener` 分区，将 `studio-gantt.js` 升级为有符号时间轴 `[-maxCountdownMs .. fightLengthMs]`，渲染 `0:00 Pull` 分界线、倒计时档位切换与独立 Opener Lane。
  - 验收命令：`dotnet build tools/AEAssist4.Studio -c Release -p:Platform=x64`
- [x] 4.3 补齐确定性模拟回归矩阵测试（`test/AEAssist4.CombatRoutine.Tests/` 与 `acr/test/AEAssist4.CombatRoutine.AcrTests/`）：
  - 多档倒计时矩阵（`21s/15s/10s/5s/0s`、`Auto`/显式/`Off`）、提前抢开（`-3s`）、取消（`-8s` / `-0.8s` 不误开拉怪窗）、无空帧重启（`-8s -> -15s`）与跨 `400ms` 掉帧自然归零；
  - `CombatOpening` 机制避险共存测试（`OutlookCastPreview` 合成、走位/凝视/超距单帧 `YieldToCandidateResolver`、超时上限回退、早期时间轴/支援栏 `Preempt`、`0..5s` 禁爆发豁免）；
  - 三阶段四来源手动介入矩阵（拦截热栏含倒计时、未拦截原生施法与药水、自定义/ACR 热键 `OverwriteQueuedGcd`、移动断条；不匹配手动 GCD 默认 `HandBackToRotation` vs 显式 opt-in `ResyncToLaterStep`/`PauseAndResume`；8 槽双插与 Step N+1 预插；14 连击职业 1 帧滞后与 9 处资源在途点）；
  - `CrossAcrPitfallInvariantsTests` 校验全 23 职业起手轨道单调性与 `0s`/`Off` 安全。
  - 验收命令：`powershell -NoProfile -ExecutionPolicy Bypass -File .agents/scripts/verify.ps1 -Scope all -Class OpenerAndManualRecoveryTests`
- [x] 4.4 执行完整发布级验证与性能/策略门禁：
  - 增量全量构建与单测（host + acr + headless smoke）；
  - 运行全部 40 个 `AEAssist4.CombatRoutine.Benchmarks` 零分配基准（起手 `<= 32 B/frame`、全 23 职业 `<= 64 B/frame`、`Gen0/1/2 == 0`）；
  - 运行 `eval-acr` 与 `audit-acr --grid`（含 `free-lv100-countdown5s` 与新增 `15s`/抢开场景）确认零 rPPS 回退与 `FailedActions == 0`；
  - 同步更新 `docs/` 与各子目录 `AGENTS.md`（契约版本 v4、起手模型、schema v5、手动介入规范）。
  - 验收命令：`powershell -NoProfile -ExecutionPolicy Bypass -File .agents/scripts/verify.ps1 -Scope all; dotnet Output/Release/Simulator/AEAssist4.Simulator.dll --headless-smoke; dotnet acr/test/AEAssist4.CombatRoutine.Benchmarks/bin/Release/net10.0-windows/AEAssist4.CombatRoutine.Benchmarks.dll`
