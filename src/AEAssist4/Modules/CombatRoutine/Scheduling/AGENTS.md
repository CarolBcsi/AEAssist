# Scheduling — ACR 每帧调度与动作提交

`CombatScheduler.Submit` 是唯一提交入口。本目录无直属源码子目录。每帧无锁串行采样、结算、窗口、起手（`OpenerRuntime`）、选意图与提交。

## 顶层类型

- 帧入口与服务：`CombatRoutineFrameCoordinator`（`IFrameworkUpdate` 优先级 5，首帧 `ReloadAll()`）、`CombatRoutineService`（动作 `CombatActionServices`、帧 `CombatFrameInputs`、通道 `CombatCollaborationHub`、读条 `CombatCastTracker`、遥测 `CombatRoutineTelemetry`、IPC `CombatIpcFacade`、`NativeActionExecutionHost`、`EncounterTimingProjector`、`IEncounterCombatHook`）、`CombatRoutineIpcProvider`、`UpdateRequestBudget`（`FrameworkUpdateScope` 共享配额与 P5/P10→P11 发布槽）、`TimelineSessionCoordinator`、`DutyEntryPrewarmService`、`CombatJitPrewarmer`。
- 核心调度：`CombatScheduler`、`UpperLayerArbitrator`、`ActionSubmissionPipeline`、`OutlookPreviewCoordinator`、`ViperFollowupTracker`、`FrameView`、`CountdownClockTracker`（统一倒计时时钟与开怪窗）、`OpenerCoordinator` / `CompiledOpenerProgram` / `OpenerRuntime` / `OpenerSelectionModels`（双子模块起手引擎）、`CanonicalActionKeyResolver` / `ManualInterventionEngine`（四来源规范键归一与手动介入）、`TargetOutlineController`、`FrameRangeCheckCache`、`CombatRangeFeedback`、`IPreTargetFrameConsumer`、`PriorityRequestFacade` / `PriorityRequestQueue`、`ResolverDirectory` / `ResolverLaneRunner` / `ResolverCandidateGate` / `ResolverGcdRejectionGuard`。
- 执行与门控：`IActionExecutionHost` / `IManualActionExecutionHost` / `IExactActionExecutionHost` / `ExecutionHostState` / `FrozenSubmission`、`ExecutionWindowGates`（含 `CastSubmissionGate`）、`CombatActionToggleGate`、`FacingGateEvaluator`、`ManualActionQueue` / `HotbarPressSequence`（插队容量 4，GCD 每 `140ms` 续播）。
- 减伤、职能与安全守卫：`DamageMarkerTracker`、`IncomingDamageForecastTracker`、`IncomingDamageMitigation`、`DefensiveMitigationTable`、`PartyCooldownTracker`、`LivingDeadGuard`、`RaiseInvulnGuard`、`DsrSanctityKnockback`、`GlobalTrueNorthPlanner`（2 层/45s EDF）。
- 位移、身位与预告通道：`MovementActionCatalog`、`JobMobilityAbilitySpec` / `JobMobilityProfile` / `JobMobilityRuntimeModels`、`MobilityLeaseChannel`、`MobilityScheduleRequest`、`MechanicActionScheduleRequest`、`SprintScheduleRequest`、`OutlookCastPreviewChannel`、`MeleePositionalAdvisor` / `MeleePositionalGuides` / `MeleePositionalHint` / `MeleePositionalSnapshot` / `MeleePositionalSnapshotChannel`。
- 提交记录、活动与诊断：`AttemptLedger` / `GcdCycleTracker` / `ActionConfirmationRules`、`BoundedHistory`、`CombatActivity` / `CombatActivityFeed`、`DebugVerdicts`、`SchedulerDiagnostics`、`ICombatRoutineService` / `CombatRoutineOverviewState` / `ICombatRoutineHost` / `CombatRoutineSnapshot`。

## 每帧顺序与优先级

- `ProcessFrame`：重入保护 → 热键采样 → 设置快照（跳帧也发布）→ 战斗帧 → `RunFrame`（目标/时间轴）→ `ExecuteFrame`。
- `ExecuteFrame`：`ObserveScope` → `CountdownClockTracker` → `ManualInterventionEngine` → `Settle`（含未匹配本地施法/物品 `HostManualExternal` 入账）→ 请求过期 → `CalculateWindow` → 包侧帧（含 `Opener`/`ManualIntervention`）→ `RunLifecycle` 与 `OpenerCoordinator` → 执行门（`IsEnabled`/`IsDead`/`IsBetweenAreas`/`IsPlayerOccupied`）→ `SelectIntent` → `Commit`。
- 预推进前 `SetPaused(IsPaused || IsStopped || !executionEnabled)`；`SyncPhaseStateBeforeFrameConsumers` 单次观测原子发布；`ApplyEarlyPolicies` 仅在启用且非暂停/停止/PvP/倒计时生效。
- 优先级：`Forced` → 手动热栏 → 宿主 utility → 自动减伤 → 框架共通 → 自动盾姿 → 副本技能 → 激活 `OpenerRuntime` → `High` → Resolver（`Always → Gcd → Ogcd`）。
- Resolver 空闲（及 `CombatOpening` 非 `HoldGcdCycle`）放行自动真北与空闲位移；治疗硬读条复活让位于 ACR 治疗/减伤，已起或持有 `148`/`1140` 取消，遇急救且剩余 `>1200ms` 断条（`HealingEmergency`）。
- 时间轴与 `TankSupportBar` `Forced` 默认用非破坏性 `Preempt`（暂停步计时、不中止起手）；自定义/用户 `Forced` GCD 具 `OverwriteQueuedGcd`；`High` 热键在起手等待/关窗可穿插；`Asap` oGCD 在 `CanSubmitGcd` 为真时顺延一帧。

## 战斗相关性 Gate、倒计时时钟与起手恢复

- `OpenerRuntime`/Resolver 在进战、倒计时或开怪窗开放；脱战无起手先跑 `Pull`，主动攻击（默认关，不爆发/用药/换目标）走 `Always → Gcd → Ogcd`。
- `CountdownClockTracker`：单帧上跳 `>500ms` 判 `Restarted` 并递增 `CountdownGeneration`；倒计时消失按墙钟投影 `expectedRemaining <= 150ms && prevCountdownMs <= 1000ms` 判 `NaturalZero` 并开 `3000ms` `PullWindowOpen`，否则 `Cancelled` 不开窗；倒计时中进战判 `EarlyPulled` 入 `EarlyPullEntryStepIndex`。
- `OpenerCoordinator` 按「时间轴 > 用户自定义 > ACR 内置预设 > Off」（含「忽略时间轴起手」与等级同步过滤）降级为不可变 `CompiledOpenerProgram`；`OpenerRuntime` 内嵌 8 槽 `[InlineArray(8)]` 收据环（跨步保留至 TTL，前瞻 `N+1..N+4`）、锁 `_lastEvaluatedIntent` 防 `OverwriteQueuedGcd` 竞争；进战起手期不匹配手动 GCD 默认 `HandBackToRotation`（当帧交还常规循环），`ResyncToLaterStep`/`PauseAndResume` 显式 opt-in；无关手动 oGCD 不中止起手。
- `ManualActionQueue` 放宽至非 PvP `InCombat || CountdownActive || PullWindowOpen`，`holdGcdLane` 封顶 `<= 500ms` 且不可用/超距/移动读条受阻绝不锁通道。

## 提交门、起手协作与结算

- 提交走 `ExecutionWindowGates.Allows`（框架技 `AllowsFrameworkAction`）：关闸 → lane 队列 → 插槽容量（起手按 `min(WeavesThatFit, 3)`，常规 `AllowedWeaves`）→ 时机。起手经 `ResolverCandidateGate` 同源预检，遇阻按 `MechanicsYieldPolicy` 单帧让渡（GCD 默认 `YieldToCandidateResolver`，置 `IsYieldingForMechanics = true` 开放 `WithCandidates`/`WithOutlook`）并豁免 `0..5s` 禁爆发锁。
- 有效敌方动画目标优先于命中列表，同目标 FIFO；未匹配本地 `ActionEffect`/物品经 `CanonicalActionKeyResolver` 归真实 `ActionCatalogKey` 记 `HostManualExternal`。attempt 只转移一次，`AttemptLedger` 双重拦截重复结算。异常隔离：resolver→`NoDecision`、`OpenerStepHook`→诊断并交还、`OnUpdate`→诊断。
- 运动/候选/方向/Outlook：`CastSubmissionGate`（仅可滑步享信用；实测移动拦硬读条）、`MovementStartLatch`（800ms）、StopFlush（150ms/600ms 冷却）；`WithCandidates` 常规或让渡帧每键调一次 `BuildCandidates`、`ResolverCandidateGate` 预检 1–3 项、`NotifyCandidateAccepted` 记账后恰一次；`FacingConstraintSnapshot` 经 `ExecutionHostState.FacingGate` 共用，位移落点实测确认才重锚；`WithOutlook`（常规）与 `OpenerRuntime`（起手）经 `OutlookCastPreviewChannel` 驱动只读停步预告，仅硬读条 GCD 受理记账后建 pending。

## 调试日志与失败模式

- `ACR no-decision:` 无规则/全拒/主动停；`ACR frame skip:` `500ms`+`LogChangeGate` `3s`；`ACR diag:` `250ms`/键；`_submittedThisFrame` 每帧至多提交一次；失败手动输入不入收据环。

## 验证

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .agents/scripts/verify.ps1 -Scope host -AllTests
```
