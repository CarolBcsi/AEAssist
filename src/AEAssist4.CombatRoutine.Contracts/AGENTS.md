# CombatRoutine Contracts — ACR 与宿主的 ABI

独立 ABI（`net10.0`）：纯值、接口、枚举与时间轴解析/校验/查询类型，仅 `ProjectReference` 引用 `AEAssist4.Analyzers`。加载期经 `CombatRoutineContractVersion`（`Current = 4`、`MinSupported = 4`）与 `CombatRoutinePackageAttribute.ContractVersion` 握手；未显式写 `ContractVersion` 命名参数按 v1 并在 v4 宿主上以 `IncompatibleContractVersion` 拒绝。

## 本目录顶层类型与直属子目录

直属 `.cs`：
- `AuthoringContracts.cs` — `RotationUi`/`UiControl*`/`UiOption`/`UiDependency*`/`Binding*`/`NamedSettingMutation`/`NamedSettingPreset`/`RotationChangelogEntry`/`RotationHotkey`/`HotkeyChord`/`HotkeyConsumePolicy`/`OverlayPane*`/`SettingValue*`/`SettingsOwner`/`HostPreference*`。
- `FrameworkAoe.cs` / `FrameworkBurst.cs` / `FrameworkInterrupt.cs` / `FrameworkHostCommands.cs` — `FrameworkAoe`/`FrameworkBurst`/`FrameworkInterrupt`/`FrameworkHostCommands`（`aoe.on`/`burst.on`/`interrupt.on`/`host.{sprint,potion,face.away}`）。
- `SettingsExt.cs` — `CallbackContextSettingsExtensions`、`SettingAccessException`；`VirtualKeys.cs` — `VirtualKeys`。

直属子目录：
- `Identity/` — `PackageIdentity`、`CombatRoutineContractVersion`、`CombatRoutinePackageAttribute`、`JobId`、`JobRole`、`PartyPosition`（含 Mask/Extensions）。
- `Callback/` — `ICallbackContext`（`TrySetFact`/`SetFact`/`PublishMobilityLease`/`ClearMobilityLease`）/`IResolverContext`/`INamedCommandContext`/`ICustomUiTabContext`/`IAcrPanelContext`、`HostCombatControls`/`HostHotkeyBindings`/`HostMechanicsControls`、`ICustomUiTab`、`IAcrStandalonePanel`、`INamedValueSink`、`ResolverCallback`。
- `CombatFrame/` — `CombatFrame`/`ICombatFrame`（`HoldCasts`/`HasAnyDispellableStatus`/`TimingProjection`/`Opener`/`ManualIntervention`）、`OpenerRuntimeSnapshot`（`OpenerSourceKind`/`OpenerPhase`/`OpenerCountdownMode`）、`ManualInterventionSnapshot`、`EncounterTimingProjection`、`FrameQuery`、`FrameIndex`、`Availability`、`ActionState`、`BlockedTargets`、`CasterMobilityHints`/`CasterMoveCommitment`、`MeleePositionalPlan`/`MeleePositionalFeedback`、`MovementPlanIntent`、`WorldHints`、`EnemyList`、`ExecutionHistory`（含 `HostManualExternal`）、`PriorityRequest`（`PriorityInterruptionPolicy.{PreserveOpener, Preempt, InterruptOpener}`）、`Events`、`Encounter`（含 `CountdownLifecycleState` 统一时钟属性）、`HeaderAndSnapshots`、`TargetMemory`、`TargetSelection`；子目录 `JobGauge/` 含 `JobGaugeKind`（23 职）、`JobGaugePayload` 与 22 个非托管 `XxxGauge`。
- `Opener/` — v4 双子模块起手：`OpenerProgram`（`MaxOpeningSteps = 40`）、`CountdownModule`/`CountdownTrack`/`CountdownStep`/`CountdownTriggerKind`、`CombatOpeningModule`/`OpeningStep`/`OpeningFallbackMode`/`MechanicsYieldPolicy`/`ManualDeviationPolicy`（默认 `HandBackToRotation`）、`OpenerActionRef`/`OpenerTargetSpec`/`OpenerCondition`/`OpenerStepFailurePolicy`、`OpenerStepHook`/`OpenerStepContext`/`OpenerHookResult`/`OpenerHookOutcome`。
- `Rotation/` — `Rotation`（`Openers(...)` 与冻结交叉校验）、`RotationContentKind`/`RotationFacts`/`RotationMetadata`/`RotationValues`、`ExecutionEvents`（`OpenerStateChanged`/`UtilityKind`/`UtilityRequest`）、`NamedCommandValues`、`IntentBuild`、`CommandSpec`/`CommandParameterSpec`、`AcrCapabilityManifest`（含 `OpenerPresets[]`/`ActionMetadata[]`）、`AcrTimelineApiDocument`、`MitigationRequest`/`DamageMarkerKind`/`MitigationAction`/`MitigationCallback`、`AoeTargeting`。
- `Collaboration/` — 协作契约：`DecisionView`（`Forecast`/`Constraints`/`InvocationKey`/`ExecutionEpoch`/`SettingsRead`）、`ActionConstraintView`、`EncounterForecastView`（`ForecastLimits`/`ForecastWindow*`/`ForecastEventKey`/`ForecastQuery`/`ForecastEvidence`）、`Candidate*`（≤3 项、同 lane、局部 ID 唯一、键在目录内）、`AcceptedCandidate`/`FrozenTarget`、`PlannedGcdPlan`/`PlannedGcdStep`、`StationPreference`、`OutlookPlan`/`OutlookCallback`。`WithCandidates` 附加同键普通 `Gcd`/`Ogcd` resolver（每键一次，非法 `Freeze` 整批拒）；`WithOutlook` 声明只读前瞻（不建冻结）。
- `Timing/` — `ICombatRoutineClock`（帧内微秒单调时钟）。
- `Geometry/` — `Geometry`、`AoeShapes`（`AoeCircle`/`AoeCone`/`AoeRect`）、`AoeShapeExtensions`、`AoeTargetingQuery`；朝向角 `f` 遵循 `(sin f, 0, cos f)`。
- `Hosting/` — `ICombatRoutineHostAbilities`（`Services`/`Commands`/`Ipc`/`Chat`/`Log`）、`IFaceAwayControl`、`IOwnStatusControl`、`ChatCommandHandler`/`IpcMessageHandler`；`Services.Get<T>()` 不匹配返 null。
- `Mobility/` — `IMobilityLeaseChannel`/`IMobilityLeaseSink`、`OutlookCastPreview`/`IOutlookCastPreviewChannel`（只读停步预告，非承诺）。
- `Properties/` — `AssemblyInfo.cs`（向 `AEAssist4` 与 `AEAssist4.CombatRoutine.Tests` 暴露 internal）。
- `Timeline/` — `ForecastCastProfile`；副本轴 schema v4 与职业轴 schema v5（顶层新增 `"opener"`，有 `"opener"` 时允许 `scripts: []` 或省略）：`TimelineSchedule`/`TimelineSegment`/`TimelineTarget*`/`TimelineBurst*`/`TimelineDotBlacklistEntry`/`TimelineDowntimeForecast`/`TimelineEncounterEvent`/`TimelinePositionalLock`/`TimelineLocale`/`TimelinePhaseGraph`/`TimelinePhaseState`/`TimelineValue*`/`TimelineScheduleHash`/`TimelineResponseWindows`/`TimelineResponsePayload`/`TimelineRepositoryLayout`/`ICombatTimeline`/`TimelineScheduleReader`/`TimelineDocumentValidator`/`TimelineOpenerSpec`/`TimelineOpenerSpecReader`/`CombatTimeline`/`TimelineEarlyPolicy*`/`ForecastAnnotation`（`EarlyPolicies` 与伴随 `forecast.json` v1 不入哈希）。子目录 `Scripting/` 含 `ITimelineJobScript`/`ITimelineJobPlan`（含 `Opener(...)`）/`ITimelineOpenerBuilder`/`ITimelineWatchBuilder`/`ITimelineCommandConfirmBuilder`/`ITimelineJobContext`/`ITimelineBlackboard*`/`ITimelineTurretGuidanceChannel`/`ITimelinePositionalGuidanceChannel`/`TimelineOptionDefinition`/`TimelineAnchor`/`TimelineStatusScope`/`TimelineActionCallback`/`TimelinePollingCallback`/`TimelineFrameQuery`/`TimelineScriptMetadata`/`ITimelineEncounter*`。

## 作者面契约

- `EntitySnapshot.IsInvincible` 只限输出；`TargetSelection.Collect` 排除无敌，`Admit` 保留准入；减伤/机制需含无敌时向 `HasAttackableTarget`/`CountHostileHits` 传 `includeInvincible: true`。
- 每入口 DLL 暴露唯一 `IRoutinePackage` 并标 `[assembly: CombatRoutinePackage("...", ContractVersion = CombatRoutineContractVersion.Current)]`；`RotationUi` 扩展走具名 `init`。
- `BindingKind`：`Command`/`Mutation`/`PriorityRequest`/`Preset`；标签走 i18n key，自绘页签走 `ICustomUiTab`；包内嵌 `loc/{en,zh-CN}.json`（缺 `zh-CN` 回退 `en`，禁跨帧缓存 `Resolve`）。
- 强类型设置读（`ReadBool`/`ReadInt`/`ReadFloat`/`ReadString`/`ReadOption`/`ReadStringList`）缺键或类型错抛 `SettingAccessException`；单调时间用 `*Ms` `long`；未知用 nullable + `Availability`；`CanonicalId == 0` 仅宿主药水。
- `WorldHints.MaxStationaryMs` 为纯驻留上限（无滑步信用，未知 null），`MaxCastTimeMs` 保守；`ActionConstraintView` 与预报合并只收紧不放宽。
- `TrySetFact`/`SetFact` 写入 `INamedValueSink`；`CombatFrame`/借用集合/context 仅当次回调有效，禁跨帧缓存；宿主服务在 `Start(host)` 取、`Stop()` 退订。

## 量谱载荷（`CombatFrame/JobGauge/`）

- `JobGaugeKind` 覆盖 23 战斗职业；青魔无槽位（`HasSlotForKind` 恒 false）。
- `JobGaugePayload`（`SchemaVersion = 1`）：`[StructLayout(LayoutKind.Explicit)]` `JobGaugeUnion` + `_filledMask`（`SizeOf <= 64B`），单帧至多一槽位且与 `Kind` 一致；`Bard` 在三参构造与 `Deconstruct`，其余 21 职业走具名 `init`。

## 验证

```powershell
dotnet build test/AEAssist4.CombatRoutine.Tests -c Release -p:Platform=x64
dotnet test/AEAssist4.CombatRoutine.Tests/bin/x64/Release/AEAssist4.CombatRoutine.Tests.dll -automated -noColor -class "*Contracts*" -class "*HotPathAndRegistryTests"
```
