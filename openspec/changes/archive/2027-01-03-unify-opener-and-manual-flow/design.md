## Context

本次设计的背景与动机见 [proposal.md](proposal.md)。代码核验确认了以下关键耦合点与约束：

1. **宿主与契约现状**：
   - `CombatRoutineContractVersion` 当前为 `Current = 3, MinSupported = 1`（`src/AEAssist4.CombatRoutine.Contracts/Identity/PackageIdentity.cs:71-78`）。
   - 全仓 0 个生产 ACR 使用 `PlanKind.Sequence` 或 `RequestPlan`；仅 6 个职业（BLM/DNC/MCH/PCT/RDM/SMN）用 `PlanDefinition.Create(..., PlanKind.Opener, PlanActivationPolicy.Countdown)`（`src/AEAssist4.CombatRoutine.Contracts/Plan/Plans.cs:46-54`），且只有 RDM 在倒计时计划内塞入 20 步战斗序列并调用 `.WithoutResolverFallback()`（`Plans.cs:34-38`）。
   - 其余 17 个职业分散使用 `ActionIntent.PrePull`（`src/AEAssist4.CombatRoutine.Contracts/Rotation/RotationValues.cs:296`）、`ExecutionWindow.PrePullOpenMs` 与 `ResolverLane.Pull`/`Always`；`StatusCapsule` 与 `SettingRows` 依赖硬编码字符串键 `"opener"` 探测 UI 下拉框（`src/AEAssist4/Modules/CombatRoutine/Ui/SettingRows.cs:10-11,88-107`、`StatusCapsule.cs:569-578`），调度器对此毫无感知。
   - `CombatScheduler.SelectIntent`（`src/AEAssist4/Modules/CombatRoutine/Scheduling/CombatScheduler.cs:920-1155`）在存在 `ActivePlan` 时直接阻断 `ObserveOutlook`、`WithCandidates`、真北预插与空闲位移；`UpperLayerArbitrator`（`UpperLayerArbitrator.cs:723-730`）对所有 `PriorityClass.Forced`（含时间轴与 `TankSupportBar`）无条件调用 `InterruptPlan`；`PrepareManualAction` 在 `Submit` 释放排队起手 GCD 之前执行导致 `_bound != null` 跳过预期意图捕获（`CombatScheduler.cs:943-944,1611`）。
   - `MemApiCountdown`（`src/AEAssist4/Framework/MemApi/MemApiCountdown.cs:10-63`）与 `PullWindowTracker`（`PullWindowTracker.cs:6-49`）无法区分倒计时自然归零与 `<= 1000ms` 取消，也无法在无空帧下识别重启；`TimelineInterpreter.IsCombatRelevant`（`TimelineInterpreter.cs:641-656,981-982`）未包含 `PullWindowOpen` 导致倒计时归零瞬间重置 `OnPullInit`/黑板。
   - `AttemptLedger.Correlate`（`AttemptLedger.cs:240-251`）丢弃未拦截本地玩家 `ActionEffect`（`External:{id}`），`MemApiCombatEventCapture`（`MemApiCombatEventCapture.cs:707,1145`）丢弃 `ActionType.Item`；`ManualActionQueue` 与 `BindingDispatcher` 合成假键 `"host.manual.{id}"`/`"host.custom-hotkey.{id}"` 导致 ACR `RecentActionUse.Find` 失效，且 `ManualActionQueue`（`ManualActionQueue.cs:256-273`）在不可用/走位阻塞时持锁 `holdGcdLane` 最长 `3000ms`。
   - `.job.json` 当前固定 `SupportedSchemaVersion = 4`（`src/AEAssist4.CombatRoutine.Contracts/Timeline/TimelineDocumentValidator.cs:17-35,156-168`），`scripts[]` 必填非空，且无声明式起手字段。
2. **硬性约束**：
   - 稳态热路径零分配：起手基准 `<= 32 B/frame`、全 23 职业决策基准 `<= 64 B/frame`、`Gen0/1/2 == 0`。
   - 生产单线程（`AEAS0010`/`AEAS0011`），唯一每帧单提交配额（`CombatScheduler`），纯优先级 `Resolver` 范式保留用于稳态战斗循环。
   - 外部 ACR 仅引用 `AEAssist4.CombatRoutine.Contracts` 与 `AEAssist4.Jobs`（`Private=false`），不得接触 Core 实现。

## Goals / Non-Goals

**Goals:**
- 以破坏性 **v4 契约切换**（`CombatRoutineContractVersion = 4, MinSupported = 4`）彻底删除遗留 `Plan*` / `CustomOpenerStep` / `ActionIntent.PrePull` 表面，建立唯一的双子模块起手契约 `OpenerProgram`（`CountdownModule` + `CombatOpeningModule`）。
- 让 ACR 内置起手、用户自定义起手与时间轴定制起手（`.job.json` schema v5 `"opener"` + `ITimelineJobPlan.Opener(...)`）在加载/切换期统一降级为单一零分配 `CompiledOpenerProgram`，由宿主唯一 `OpenerRuntime` 执行。
- 使 `CombatOpening` 与机制避险、`WithCandidates`、`WithOutlook`、早期时间轴减伤事件及 `TankSupportBar` 和谐共存，杜绝卡死与误中止。
- 建立覆盖四类输入的零分配 `ManualInterventionEngine` + `CanonicalActionKeyResolver` + 8 槽 `ManualReceiptRing` 三阶段恢复状态机，并锁定 **`ManualDeviationPolicy.HandBackToRotation`** 为 `CombatOpening` 期间不匹配手动 GCD 的默认行为。
- 升级 `AEAssist4.ACR.Common`、全 23 个职业 ACR、L1–L5 校验器、Studio Gantt 与模拟测试矩阵，全线保持零分配底线。

**Non-Goals:**
- 不为 v1–v3 外部包保留向后兼容垫片或双轨计划引擎。
- 不将稳态战斗循环迁移至步骤表（仅倒计时与进战前 N 步归属起手，`N = 0` 为纯倒计时起手）。
- 不修改 `.encounter.json` 的 Boss 机制结构（`offsetMs >= 0` 不变）。
- 不在本次范围实现拖拽式图形化起手编辑器。

## Decisions

### Decision 1: 破坏性 v4 契约大版本切换与历史清理

**决策**：将 `CombatRoutineContractVersion` 升级为 `Current = 4, MinSupported = 4`（`src/AEAssist4.CombatRoutine.Contracts/Identity/PackageIdentity.cs:71-78`），同步删除全部遗留计划、自定义起手设置与 `PrePull` 表面：

- **删除 Contracts 类型与成员**：
  - `Contracts/Plan/Plans.cs` 中的 `PlanDefinition`（含 `WithoutResolverFallback()`）、`ExecutionEventKind.PlanTerminal`（保留 `UtilityKind`、`UtilityRequest` 与其余 `ExecutionEventKind` 值，并新增 `ExecutionEventKind.OpenerStateChanged`）。
  - `Contracts/Rotation/RotationPlanValues.cs` 整文件（`PlanKind`、`PlanActivationPolicy`、`PlanStepDeclaration`、`PlanStepOutcome`、`PlanStepResult`、`PlanInvocation`、`PlanRequest`、`PlanRequestResult`、`PlanState`、`PlanAbortReason`、`PlanPreviousOutcome`、`PlanCancellationReason`）。
  - `Contracts/Rotation/Rotation.cs:111` 的 `Rotation.Plans(...)`；`Contracts/Rotation/RotationValues.cs:31,296,315,327` 的 `ResolverOutcome.PlanRequest`、`ActionIntent.PrePull`、`ResolverResult.PlanRequest`、`ResolverResult.RequestPlan`；`ExecutionWindow.PrePullOpenMs`；`NamedCommandResult.RequestPlan`；`InvocationKind.Plan` / `InvocationKind.PlanStep`（替换为 `InvocationKind.OpenerHook`）。
  - `Contracts/AuthoringContracts.cs` 中的 `CustomOpenerStep`、`SettingValueKind.CustomOpenerSteps`、`UiControlKind.StructuredList` 与对应 `CollaborationViews` 投影。
- **删除 Host 遗留类与路径**：
  - `PlanCoordinator.cs`、`PlanStateMachine.cs`、`OpenerAndManualRecoveryPolicy.cs`、`PullWindowTracker.cs`。
  - `CombatScheduler.RequestPlan`、`CombatScheduler.TryActivateOpener`、`CombatScheduler.PrePullOpenMsOf`、`CombatScheduler.IsPrePullAllowed`、`prePullOnly` 解析路径。
  - `SettingRows.OpenerKey = "opener"` / `SettingRows.FindOpener`（`Ui/SettingRows.cs:10-11,88-107`）与 `StatusCapsule` 脆弱下拉框查找（`Ui/StatusCapsule.cs:569-578,757-783`）。
  - `ManualActionQueue` 与 `BindingDispatcher` 中的假键 `"host.manual.{id}"` / `"host.custom-hotkey.{id}"`。

**备选方案与理由**：曾评估在 v3 基础上做纯加法并存两套运行时，但全仓 0 个生产 ACR 使用 `PlanKind.Sequence`/`RequestPlan`，保留双轨会让 `CombatScheduler`、`UpperLayerArbitrator`、冻结校验与 ABI 表面永久背负两套起手状态机，违背单管线原则。全仓 23 个 ACR 与 `StarterAcr` 均在同仓，一次性升级 v4 最干净。

---

### Decision 2: 锁定的 Wave 1 契约类型（`Contracts/Opener/` + `CombatFrame` + `Timeline` + `Rotation`）

为确保 Wave 1–4 并行实施零歧义，以下公开契约类型与签名作为权威设计锁定：

#### 2.1 `Contracts/Opener/` 核心声明模型（作者与时间轴共用 IR）

```csharp
namespace AEAssist4.CombatRoutine.Contracts;

/// <summary>单个起手方案（包含倒计时与进战起手两个独立子模块）。</summary>
public sealed class OpenerProgram
{
    public string Id { get; }                          // 稳定唯一标识（如 "standard-15s", "2g-burst", "doton-16s"）
    public string DisplayNameKey { get; }              // 本地化显示名键（或纯展示标签）
    public string? DescriptionKey { get; init; }       // 可选悬停说明键
    public int MinLevel { get; init; } = 1;            // 等级同步过滤下界
    public int MaxLevel { get; init; } = 100;          // 等级同步过滤上界
    public bool IsDefault { get; init; }               // 是否为 ACR 默认预设（每 Rotation 至多一个）
    public CountdownModule? Countdown { get; }         // 子模块 A：倒计时编排（null = 无倒计时动作）
    public CombatOpeningModule? CombatOpening { get; } // 子模块 B：进战前 N 步（null 或 Steps 为空 = N=0，开怪即交还纯优先级循环）

    public static OpenerProgram Create(string id, string displayNameKey, CountdownModule? countdown = null, CombatOpeningModule? combatOpening = null);
}

/// <summary>子模块 A：多档倒计时轨道编排。</summary>
public sealed record CountdownModule(
    IReadOnlyList<CountdownTrack> Tracks);

/// <summary>单条倒计时档位轨道（如 21s / 15s / 10s / 5s / 0s）。</summary>
public sealed record CountdownTrack(
    string TrackId,                    // 如 "21s", "15s", "10s", "5s", "0s"
    long MinStartCountdownMs,          // 自动匹配下界（如 14_000）
    long? MaxStartCountdownMs,         // 自动匹配上界（null = 无上限）
    IReadOnlyList<CountdownStep> Steps);

/// <summary>倒计时触发模式。</summary>
public enum CountdownTriggerKind : byte
{
    FixedWindow,        // 剩余时间进入 [ExpireBelowRemainingMs, TriggerAtRemainingMs] 触发
    DynamicPrecast,     // 宿主动态计算 triggerAt = ActualCastTimeMs + LatencyMs + SafetyMarginMs + TargetImpactOffsetMs
    AfterPreviousStep,  // 前一步确认后经过 MinDelayMs 触发（如 PCT 画画、DNC 舞步、NIN 结印）
    AtPull              // 归零/拉怪前 PullLeadMs 触发（标准舞步结束、坦克远程拉怪、水遁释放）
}

/// <summary>统一动作引用（编译期/发布期一次解析为 ActionCatalogIndex，热路径零分配）。</summary>
public enum OpenerActionRefKind : byte { ActionCatalogKey, Command, Potion, RawActionId }

public readonly record struct OpenerActionRef(
    OpenerActionRefKind Kind,
    ActionCatalogKey ActionKey = default,
    string? CommandName = null,
    uint RawActionId = 0)
{
    public static OpenerActionRef FromAction(ActionCatalogKey key) => new(OpenerActionRefKind.ActionCatalogKey, ActionKey: key);
    public static OpenerActionRef FromCommand(string commandName) => new(OpenerActionRefKind.Command, CommandName: commandName);
    public static OpenerActionRef Potion() => new(OpenerActionRefKind.Potion);
    public static OpenerActionRef FromRawActionId(uint actionId) => new(OpenerActionRefKind.RawActionId, RawActionId: actionId);
}

/// <summary>起手目标声明（声明式值类型）。</summary>
public enum OpenerTargetKind : byte
{
    CurrentTarget, Self, Boss, PartyPosition, Focus, GroundOnTarget, GroundOnSelf
}

public readonly record struct OpenerTargetSpec(
    OpenerTargetKind Kind,
    PartyPosition PartySlot = PartyPosition.None)
{
    public static OpenerTargetSpec CurrentTarget => new(OpenerTargetKind.CurrentTarget);
    public static OpenerTargetSpec Self => new(OpenerTargetKind.Self);
    public static OpenerTargetSpec Boss => new(OpenerTargetKind.Boss);
    public static OpenerTargetSpec GroundOnTarget => new(OpenerTargetKind.GroundOnTarget);
    public static OpenerTargetSpec GroundOnSelf => new(OpenerTargetKind.GroundOnSelf);
    public static OpenerTargetSpec Party(PartyPosition slot) => new(OpenerTargetKind.PartyPosition, slot);
}

/// <summary>零分配声明式步骤准入条件。</summary>
public enum OpenerConditionKind : byte
{
    None, HasStatus, MissingStatus, ActionReady, BurstEnabled, PotionEnabled, AoeCountAtLeast, SettingBoolTrue, Hook
}

public readonly record struct OpenerCondition(
    OpenerConditionKind Kind,
    uint StatusId = 0,
    ActionCatalogKey ActionKey = default,
    int Threshold = 0,
    string? SettingKey = null)
{
    public static OpenerCondition None => default;
    public static OpenerCondition MissingStatus(uint statusId) => new(OpenerConditionKind.MissingStatus, StatusId: statusId);
    public static OpenerCondition HasStatus(uint statusId) => new(OpenerConditionKind.HasStatus, StatusId: statusId);
    public static OpenerCondition ActionReady(ActionCatalogKey key) => new(OpenerConditionKind.ActionReady, ActionKey: key);
    public static OpenerCondition BurstEnabled => new(OpenerConditionKind.BurstEnabled);
    public static OpenerCondition PotionEnabled => new(OpenerConditionKind.PotionEnabled);
    public static OpenerCondition AoeCountAtLeast(int count) => new(OpenerConditionKind.AoeCountAtLeast, Threshold: count);
    public static OpenerCondition SettingBoolTrue(string settingKey) => new(OpenerConditionKind.SettingBoolTrue, SettingKey: settingKey);
    public static OpenerCondition Hook => new(OpenerConditionKind.Hook);
}

/// <summary>步骤失败策略。</summary>
public enum OpenerStepFailurePolicy : byte { Retry, Skip, HandBackToRotation }

/// <summary>单条倒计时步骤。</summary>
public sealed record CountdownStep(
    string StepId,
    OpenerActionRef Action,
    CountdownTriggerKind TriggerKind,
    long TriggerAtRemainingMs = 0,        // FixedWindow: 触发上限；DynamicPrecast: TargetImpactOffsetMs；AfterPreviousStep: MinDelayMs；AtPull: PullLeadMs
    long ExpireBelowRemainingMs = 0,      // 低于此剩余时间则跳过过期准备步（防 -5s 补放 -15s 准备）
    long SafetyMarginMs = 100,            // DynamicPrecast 安全余量
    OpenerTargetSpec Target = default,
    OpenerCondition Condition = default,
    bool IsPullInitiator = false,         // 是否为拉怪启动步（标记开怪意图，提前抢开时配合收据去重）
    OpenerStepFailurePolicy FailurePolicy = OpenerStepFailurePolicy.Skip,
    int MaxRetries = 1,
    OpenerStepHook? Hook = null);

/// <summary>子模块 B 的常规循环回退模式（替代 WithoutResolverFallback）。</summary>
public enum OpeningFallbackMode : byte
{
    YieldOnMechanicsBlock = 0,  // 默认：常规帧由起手推进；遇机制/走位/射程/朝向阻断时单帧让渡给带 WithCandidates/WithOutlook 的 Resolver
    InterleaveResolver = 1,     // 稀疏交错：仅在 GcdAnchor 命中的锚点执行起手步，其余帧由纯优先级 Resolver 填充
    StrictWait = 2              // 严格等待（仍尊重 HoldCasts/ForceCancelCast/死亡/超时，不死锁）
}

/// <summary>机制/走位阻断时的让渡策略。</summary>
public enum MechanicsYieldPolicy : byte
{
    YieldToCandidateResolver = 0, // GCD 默认：单帧让渡给 WithCandidates/Resolver（暂停步计时，有界 MaxYieldMs）
    PauseStepWait = 1,            // 爆发/团辅 oGCD 默认：暂停步计时原地等待安全帧
    SkipStep = 2,                 // 跳过当前步进入下一步
    HandBackToRotation = 3        // 立即交还常规循环
}

/// <summary>
/// 进战起手期间玩家插入不匹配手动 GCD 时的偏离处理策略。
/// 【用户明确确认】默认值必须为 HandBackToRotation（当帧零空档交还纯优先级循环）；
/// ResyncToLaterStep 与 PauseAndResume 仅作为按起手/按步骤显式 opt-in 的可选策略。
/// </summary>
public enum ManualDeviationPolicy : byte
{
    HandBackToRotation = 0,   // 默认：当帧零空档立即交还纯优先级循环
    ResyncToLaterStep = 1,    // 可选 opt-in：扫描 N+1..min(N+4, end) 匹配重同步，否则退化为有界等待或交还
    PauseAndResume = 2        // 可选 opt-in：最多暂挂 MaxInsertedGcds（默认 2）个手动 GCD 后若前置有效则恢复
}

/// <summary>子模块 B：进战后前 N 步起手编排（N <= 40，N = 0 合法）。</summary>
public sealed record CombatOpeningModule(
    IReadOnlyList<OpeningStep> Steps,
    OpeningFallbackMode FallbackMode = OpeningFallbackMode.YieldOnMechanicsBlock,
    ManualDeviationPolicy DefaultManualDeviation = ManualDeviationPolicy.HandBackToRotation,
    long MaxDurationMs = 35_000,
    int EarlyPullEntryStepIndex = 0,
    long MaxMechanicsYieldMs = 5_000,
    int MaxPauseInsertedGcds = 2);

/// <summary>单条进战起手步骤。</summary>
public sealed record OpeningStep(
    string StepId,
    OpenerActionRef Action,
    OpenerActionRef? FallbackAction = null,
    WeaveTiming Weave = WeaveTiming.Asap,
    long? DelayUntilGcdRemainingMs = null,
    OpenerTargetSpec Target = default,
    int? GcdAnchor = null,                       // InterleaveResolver 稀疏模式下的相对 GCD 锚点（0-based）
    bool HoldGcdCycle = false,
    OpenerCondition Condition = default,
    MechanicsYieldPolicy? MechanicsYield = null, // null 时按 lane 取默认：GCD -> YieldToCandidateResolver，oGCD -> PauseStepWait
    ManualDeviationPolicy? ManualDeviation = null, // null 时继承 CombatOpeningModule.DefaultManualDeviation（默认 HandBackToRotation）
    OpenerStepFailurePolicy FailurePolicy = OpenerStepFailurePolicy.Retry,
    int MaxRetries = 2,
    long StepTimeoutMs = 2_500,
    OpenerStepHook? Hook = null);

/// <summary>可选零分配动态步骤钩子（用于触发/量谱/位置分支）。</summary>
public delegate OpenerHookResult OpenerStepHook(in OpenerStepContext context);

public enum OpenerHookOutcome : byte { Execute, Skip, Wait, YieldToResolverThisFrame, CompleteOpener }

public readonly record struct OpenerHookResult(OpenerHookOutcome Outcome, ActionIntent Intent = default)
{
    public static OpenerHookResult Execute(ActionIntent intent) => new(OpenerHookOutcome.Execute, intent);
    public static OpenerHookResult Skip => new(OpenerHookOutcome.Skip);
    public static OpenerHookResult Wait => new(OpenerHookOutcome.Wait);
    public static OpenerHookResult YieldToResolverThisFrame => new(OpenerHookOutcome.YieldToResolverThisFrame);
    public static OpenerHookResult CompleteOpener => new(OpenerHookOutcome.CompleteOpener);
}

public readonly ref struct OpenerStepContext
{
    public ICombatFrame Frame { get; }
    public RotationUiSnapshot Ui { get; }
    public int StepIndex { get; }
    public string StepId { get; }
    public int GcdElapsedCount { get; }
    public OpenerPhase Phase { get; }
}
```

- **`Rotation.Openers(...)`**（替换 `src/AEAssist4.CombatRoutine.Contracts/Rotation/Rotation.cs:111` 的 `Rotation.Plans(...)`）：
  ```csharp
  public Rotation Openers(params OpenerProgram[] openers);
  public Rotation Openers(IReadOnlyList<OpenerProgram> openers);
  ```
  `Rotation.Freeze()` 校验：每个 `OpenerProgram.Id` 非空白且唯一；至多一个 `IsDefault == true`；`CountdownTrack.TrackId` 与步骤 `StepId` 唯一；`CountdownTrack` 按 `MinStartCountdownMs` 单调非重叠；`CombatOpening.Steps.Count <= 40`；所有 `OpenerActionRefKind.ActionCatalogKey` 命中冻结 `ActionCatalog`，`Command` 命中已声明 `Command` 或 `FrameworkHostCommands`；`OpenerConditionKind.SettingBoolTrue` 命中已声明的布尔设置键；`Hook` 委托遵循 ALC 边界校验，卸载时清零委托根。

#### 2.2 帧快照新增零分配只读状态（`Contracts/CombatFrame/`）

1. **`EncounterSnapshot` 新增 `init` 属性**（`src/AEAssist4.CombatRoutine.Contracts/CombatFrame/Encounter.cs:54-71`）：
   ```csharp
   public enum CountdownLifecycleState : byte { Inactive, Active, NaturalZero, Cancelled, Restarted, EarlyPulled }
   // 新增 init 属性（零分配）：
   public CountdownLifecycleState CountdownState { get; init; }
   public long CountdownGeneration { get; init; }
   public long? CountdownInitialMs { get; init; }
   public bool PullWindowOpen { get; init; }
   ```
2. **`CombatFrame` / `ICombatFrame` 新增两个内联 `readonly struct` 分区**：
   ```csharp
   public enum OpenerSourceKind : byte { None, AcrPreset, UserCustom, Timeline }
   public enum OpenerPhase : byte { Inactive, Countdown, CombatOpening, Completed, HandedBack, Aborted }
   public enum OpenerCountdownMode : byte { Auto, Fixed21s, Fixed15s, Fixed10s, Fixed5s, Fixed0s, Off }

   public readonly record struct OpenerRuntimeSnapshot(
       OpenerPhase Phase,
       OpenerSourceKind Source,
       string? ActiveOpenerId,
       string? ActiveTrackId,
       int StepIndex,
       int StepCount,
       bool IsYieldingForMechanics,
       long? CompletedAtMs);

   public readonly record struct ManualInterventionSnapshot(
       ActionCatalogKey LastManualGcdKey,
       uint LastManualGcdActualId,
       long? LastManualGcdAtMs,
       ActionCatalogKey LastManualOgcdKey,
       uint LastManualOgcdActualId,
       long? LastManualOgcdAtMs,
       bool HoldingGcdLane,
       long? LastManualCastCancelledAtMs);
   ```
3. **`ExecutionOrigin` 新增 `HostManualExternal`**（用于未拦截本地玩家原生 `ActionEffect` 与 `ActionType.Item`），`PriorityInterruptionPolicy`（`src/AEAssist4.CombatRoutine.Contracts/CombatFrame/PriorityRequest.cs:16-22`）调整为 `{ PreserveOpener, Preempt, InterruptOpener }`（移除旧 `PreservePlan`/`InterruptPlan`；时间轴与 `TankSupportBar` 默认使用 `Preempt`）。

#### 2.3 时间轴契约扩展（`Contracts/Timeline/` & `AcrCapabilityManifest`）

1. **`.job.json` schema v5**（`src/AEAssist4.CombatRoutine.Contracts/Timeline/TimelineDocumentValidator.cs:17-35,156-168`）：
   - `TimelineDocumentValidator` 对职业文档升级为 `SupportedJobSchemaVersion = 5`（`.encounter.json` 保持 `SupportedEncounterSchemaVersion = 4` 不变），在 `HostTopLevelProperties` 白名单新增 `"opener"`；当顶层存在 `"opener"` 时允许 `"scripts": []` 或省略 `"scripts"`（二者至少存在其一）。
   - `"opener"` JSON 结构与 `TimelineOpenerOverrideSpec` 一一对应：
     - 顶层 `mode`: `"replace_all"`（等价 `"custom"`）| `"override_parts"` | `"select_preset"`（等价 `"preset"`）| `"inherit"` | `"none"`；可选 `presetId`、`optionKey`（绑定 `TimelineOptionDefinition` 实现多起手路线切换）。
     - `countdown` 与 `combatOpening` 两子模块各自独立支持 `mode`: `"custom"` | `"preset"` | `"inherit"` | `"none"`，允许独立覆写倒计时或独立覆写进战前 N 步。
     - `combatOpening.defaultManualDeviation` 默认为 `"hand_back_to_rotation"`（可选 `"resync_to_later_step"` / `"pause_and_resume"`）。
2. **`ITimelineJobPlan.Opener(...)`**（`src/AEAssist4.CombatRoutine.Contracts/Timeline/Scripting/ITimelineJobPlan.cs`）：
   - 新增 `ITimelineJobPlan Opener(Action<ITimelineOpenerBuilder> configure)`（及链式入口 `ITimelineOpenerBuilder Opener()`），支持 `.UsePreset(id)` / `.Disable()` / `.ForOption(optionKey, optionValue)` / `.Countdown(...)` / `.CombatOpening(...)`；动态条件/步骤钩子仅接受同程序集 `private static` 具名方法组（`TLSC003` 检查，零 Lambda），并静态提取至 `TimelineCompiledJobPlan.OpenerOverride`（`ShapeRuleVersion` 从 `shape-v6` 升至 `shape-v7`，冲突诊断 `TLPL020+`）。
3. **`AcrCapabilityManifest`**（`src/AEAssist4.CombatRoutine.Contracts/Rotation/AcrCapabilityManifest.cs:9-89`）：
   - 新增 `IReadOnlyList<OpenerPresetManifestEntry> OpenerPresets`（含 `Id`、`DisplayNameKey`、`MinLevel`、`MaxLevel`、`IsDefault`、`CountdownTracks[]`、`HasCombatOpening`、`OpeningStepCount`）与 `IReadOnlyList<ActionCatalogManifestEntry> ActionMetadata`（`Key`、`Kind`、`CanonicalId`、`StartsBurst`、`IsOffensiveAoe`），供 L3 校验与 Studio Gantt 使用。

---

### Decision 3: 单一降级目标 `CompiledOpenerProgram` 与解析优先级

**决策**：ACR 内置 `OpenerProgram`、宿主用户 JSON 自定义起手与时间轴 `.job.json`/C# 脚本起手全部在加载/选轴/切换选项时一次性降级（lower）为不可变平坦数组 `CompiledOpenerProgram`（所有 `ActionCatalogKey` 预解析为 `ActionCatalogIndex`，热路径 0 次字典查找、0 字节堆分配）。

**确定性解析优先级**（由 `OpenerCoordinator` 统一裁决并在 `StatusCapsule` + `OpenerSelector` 面板透明展示）：
1. **Active Timeline Opener**（除非用户勾选「忽略时间轴起手」；支持 `replace_all`、`override_parts` 子模块组合合并、`select_preset`、`none`）。
2. **User Custom Opener**（按职业/副本保存在宿主配置，复用 `.job.json` 同源 JSON Schema）。
3. **ACR Built-in Presets**（按用户选择的 `OpenerId` 或 `IsDefault` 预设，并按当前等级同步 `MinLevel..MaxLevel` 过滤）。
4. **Off**（跳过两个子模块，直接进入纯优先级 `Resolver`）。

在 `CountdownModule` 内部，宿主提供独立的倒计时档位模式 `OpenerCountdownMode`（`Auto` 默认按 `CountdownInitialMs` 选中最高满足 `MinStartCountdownMs <= initial <= MaxStartCountdownMs` 的轨道；或显式固定 `21s`/`15s`/`10s`/`5s`/`0s`/`Off`）。

---

### Decision 4: 统一 `CountdownClockTracker` 与时间轴 `RunGeneration` 同步

**决策**：删除 `PullWindowTracker`、旧 `ActivePlan.ObserveCountdown` 及 `TimelineInterpreter` 里的独立重启探测（`TimelineInterpreter.cs:86,688-693`），由宿主单一 `CountdownClockTracker` 统一驱动并写入 `EncounterSnapshot`：
- **重启检测**：当前倒计时值 `countdownMs > prevCountdownMs + 500` → 状态置 `Restarted`，递增 `CountdownGeneration`，刷新 `CountdownInitialMs = countdownMs`，重置 `CountdownModule` 游标并按新时长重选轨道（已生效 buff 由 `MissingStatus` 条件自动跳过，不重复施放）。
- **自然归零 vs 取消（墙钟投影，国服/国际服/离线模拟器全同构）**：当倒计时从有效值跳变为 `null` 时，计算 `expectedRemaining = prevCountdownMs - (nowMs - prevSampledAtMs)`：
  - 若 `expectedRemaining <= 150 && prevCountdownMs <= 1000` → `NaturalZero`，打开 `3000ms` `PullWindowOpen`，允许 `AtPull`/`IsPullInitiator` 与子模块 B 衔接；
  - 否则（如 `-800ms` 被手动取消，60fps 下 `expectedRemaining ≈ 784ms > 150ms`）→ `Cancelled`，**不打开** `PullWindowOpen`，取消倒计时起手并清零去重记录，绝不误触发进战起手。
- **提前抢开**：`InCombat == true` 或敌对目标交战且倒计时 `> 0` → `EarlyPulled`，立即结束子模块 A 并跳入子模块 B 的 `EarlyPullEntryStepIndex`（通过 `ManualReceiptRing` 跳过玩家已手按的拉怪步）。
- **时间轴连续生命周期**：`TimelineInterpreter.IsCombatRelevant`（`TimelineInterpreter.cs:641-656,981-982`）改为 `inCombat || countdownRemainingMs >= 0 || pullWindowOpen`，消除 `0s -> InCombat` 之间误触发 `ResetRun("out_of_combat")` 清空 `OnPullInit` 与黑板的缺陷；并订阅同一 `CountdownGeneration` 同步倒计时取消/重开。

---

### Decision 5: `CombatOpening` 与机制避险 / `WithCandidates` / `WithOutlook` / 时间轴事件共存

**决策**：彻底移除 `.WithoutResolverFallback()` 式的全管线阻断，改为三层协同机制：
1. **起手合成 `OutlookCastPreview`**：`OpenerRuntime.TryBuildOutlookPreview(in CombatFrame, out OutlookCastPreview)` 预瞄下一条待执行的 GCD `OpeningStep`；若其解析读条 `CastTimeMs > 0` 且在 `OutlookPlan.MaxHorizonMs (500ms)` 内起读，`OutlookPreviewCoordinator` 将其直接发布到 `IOutlookCastPreviewChannel`，使 P5/P11 停步冲刷与运动仲裁在起手阶段拥有完整读条前瞻。
2. **同源环境预检 + 单帧有界让渡**：
   - 宿主上层安全链路（`StopCast`/`ForceCancelCast`、紧急防击退、硬疾跑、机关技、硬位移、减伤/死刑减伤、打断/康复）以及使用 `PriorityInterruptionPolicy.Preempt` 的早期时间轴事件与 `TankSupportBar` 排在 `OpenerRuntime` 之前；触发时向 `OpenerRuntime` 传递 `preempted: true` 暂停当前步超时计时，**不清除绑定、不中止起手**。
   - `OpenerRuntime` 提交候选前走与 v3 候选完全同源的 `ResolverCandidateGate.Evaluate`（`CastSubmissionGate`、`FacingGateEvaluator`、`UnsafeMovementPath`、`PreviewCandidateRange`）。
   - 遇到环境阻断时，优先尝试该步声明的 `FallbackAction`；否则按 `MechanicsYieldPolicy` 处理：GCD 默认 `YieldToCandidateResolver`（本帧开放 `allowCandidatePath = true`，置 `CombatFrame.Opener.IsYieldingForMechanics = true`，把单帧让渡给带 `WithCandidates`/`WithOutlook` 的常规 Resolver 执行瞬发走位/远程填充，并暂停起手步超时计时，有界上限 `MaxMechanicsYieldMs = 5000ms`；未受阻的起手 oGCD 仍可织入该瞬发 GCD）；危险解除后起手无缝恢复并自动跳过让渡期间已被消耗的步骤。
3. **解除非冲突宿主辅助封锁 & 豁免 `0..5s` 禁爆发锁**：
   - `CombatOpening` 期间当近战身位反馈给出 `WeaveNow`/`EarlyWeaveNow`（且非 `HoldGcdCycle`）时放行自动真北；当前插槽无待发起手 oGCD 时放行空闲位移 `PendingMobility`。
   - `OpenerRuntime` 提交的步骤显式豁免时间轴 `AllowBurstWindow` 在 `0..5s` 施加的 `TimelineBurstPolicy.Forbidden`（`allowExplicitBurst = true`），交还常规循环后立即受 `AllowBurstWindow` 约束。

---

### Decision 6: 四来源统一手动介入、规范键归一与默认 `HandBackToRotation` 状态机

**决策**：
1. **零分配 `CanonicalActionKeyResolver`**（归属 `CombatScheduler`，在 `InstallPublication` 时构建）：
   - **Tier 1**：预建 `Dictionary<uint, ActionCatalogKey>`，涵盖 `CanonicalId`、`AoeReplacementId`、`AreaDamageReplacementId` 与 `ActionConfirmationRules` 反向映射（如舞者舞步变体 `16191..16196`）。
   - **Tier 2**：未命中时零分配扫描 `frame.ActionStates.Span`（优先精确 `CanonicalId` 匹配，其次 `RequiresReplacementResolution` 的 `ResolvedId` 匹配，消除双键别名歧义；覆盖实时解析的药水条目）。
   - **未入目录兜底**：容量 64 的有界缓存字典存放如 `Sprint`/未录职能技的稳定键，稳态 `0 B/frame`。
2. **四来源统一接入（`ManualInterventionEngine`）**：
   - **(a) 拦截热栏**：`MemApiManualActions` 与 `ManualActionQueue.Observe` 放宽拦截条件至 `InCombat || CountdownActive || PullWindowOpen`（非 PvP，当 `QueueManualActions == true`）。保留 `AllowManualClipGcd` 与 `OverwriteQueuedGcd`。修复 `holdGcdLane` 3000ms 锁死：仅在 `(AnimationLockMs > 0 || ServerAckPending || ErrorCode.WindowUnavailable) && (nowMs - pressedAtMs <= 500ms)` 时置 `holdGcdLane = true`；在 `ActionUnavailable`/`OutOfRange`/`LineOfSightBlocked` 或移动中 `CastGate` 阻断时**绝不**锁通道；当 `CooldownMs > remainingTTL` 时立即丢弃。
   - **(b) 未拦截原生施法**：`MemApiCombatEventCapture` 额外转发本地玩家 `ActionType.Item` 效果（并在 `AttemptLedger.ConfirmItems` 增加无在途尝试时的物品复唱边沿兜底）；`AttemptLedger.Correlate` 对满足 `Kind == ActionEffect && ErrorCode == None && ActorObjectId == localPlayer && ActionId not in {7, 8}` 且未匹配宿主 attempt 的事件，经 `CanonicalActionKeyResolver` 归一化后以单调负序号 `AttemptId(epoch, -++externalSeq)` 写入 `ExecutionHistory`（`ExecutionOrigin.HostManualExternal`）并注入恢复环。
   - **(c) 自定义热键 / ACR 热键 / 用户命令**：`IsCustomHotkey || SourceKind == InvocationKind.Hotkey` 的 `Forced` GCD 补齐 `OverwriteQueuedGcd`；`UpperLayerArbitrator` 移除无条件 `InterruptPlan`，改为 `Preempt`；允许 `High` 优先级热键在 `OpenerRuntime` 等待或关窗时穿插。
   - **(d) 移动/手动断条**：`NotifyCastCancelled` 区分玩家移动断条（`ManualCastCancelled`）与机制 `ForceCancelCast`，更新 `CombatFrame.ManualIntervention.LastManualCastCancelledAtMs`。
3. **8 槽零分配 `ManualReceiptRing` 与竞争修复**：
   - `OpenerRuntime` 内嵌 `[InlineArray(8)] struct ManualReceiptRing`（零堆分配），记录 `(PendingAttemptId, CanonicalKey, ActualId, TargetId, Location, Lane, ConfirmedAtMs, Consumed)`。
   - **修复 `OverwriteQueuedGcd` 竞争**：`OpenerRuntime.Select()` 缓存 `_lastEvaluatedIntent`（仅在 `AdvanceStep` 清除，跨 `ReleaseQueuedOpenerGcd` 保留），在手动 GCD 消耗冷却/连击前即锁住当前预期意图。
   - **跨步前瞻**：未消费的已确认收据**不在 `AdvanceStep` 清空**，保留至 `Math.Clamp(GcdDurationMs, 2500, 4000)` TTL，支持双插及提前按出 Step `N+1..N+4` 自动置位 `ulong _satisfiedMask` 跳过，消除卡顿与双发。
   - **失败/拒绝手动输入**：仅清理对应 `PendingAttemptId`，不写入已确认收据，对起手零干扰。
4. **三阶段恢复语义（锁定用户确认默认策略）**：
   - **阶段 1（`Countdown`）**：匹配当前或后续步 `k` → 置位 `_satisfiedMask`（当前立即推进，后续到达自动跳过）；无关手动 oGCD/职能技 → 正常织入并暂停步计时；提前手动拉怪（敌对行为/`IsPullInitiator`）→ 以 `EarlyPulled` 结束倒计时并保留收据直接进入子模块 B；移动取消预读 → 若剩余时间够且允许 `Retry` 则重读，否则开怪时无缝切入子模块 B。
   - **阶段 2（`CombatOpening`）**：
     - 无关手动 oGCD → 正常织入并暂停步超时计时，**绝不中止起手**。
     - 精确匹配当前步 `N`（规范键或 `ActualId`）→ 消费收据推进至 `N+1`。
     - 前瞻匹配 `N+1..N+4` 的 oGCD/已预设步 → 置位 `_satisfiedMask`，到达时自动跳过。
     - **不匹配的手动 GCD**：按 `ManualDeviationPolicy` 处理，**默认策略锁定为 `HandBackToRotation`**——当帧零空档立即将控制权交还纯优先级 `Resolver`（确保玩家意图绝对优先、零犹豫不抢方向盘）。仅当起手或步骤显式 opt-in `ResyncToLaterStep`（扫描 `N+1..min(N+4, end)` 同 GCD 重同步，否则退化为有界等待/交还）或 `PauseAndResume`（最多暂挂 `MaxPauseInsertedGcds` 个手动 GCD 后若前置有效则恢复）时，才启用对应恢复分支。
   - **阶段 3（Post-Opener 常规循环）**：全四来源均以规范 `ActionCatalogKey` + `ActualId` 写入 `ExecutionHistory` 并投影到 `CombatFrame.ManualIntervention`；`AEAssist4.ACR.Common` 集中提供零分配 `ComboStateQuery.EffectiveComboAction`（覆盖全部 14 个连击职业）、`PendingResourceQuery.CountInFlight`（修复全部 9 处仅按 `ActionKey` 查历史的在途资源消耗点）与 `FollowUpGuard.IsAwaitingStatus`（将状态防重放从 3 职业扩展至全关键爆发/变形状态）。

**备选方案与理由**：曾讨论将 `CombatOpening` 不匹配手动 GCD 默认设为 `ResyncToLaterStep`。但用户明确拍板选择 **`HandBackToRotation` 作为默认策略**——在高难实战中玩家主动打出偏离起手表的 GCD（如因站位、机制或救场改打其他技能）时，最可控、最无意外的行为是立刻无空档交还纯优先级智能循环，而不是强行试图把玩家拉回旧起手表；对于少数需要容忍临时插入 1 个 GCD 后续接的定制时间轴起手，可通过显式配置 `ResyncToLaterStep` / `PauseAndResume` opt-in。

---

### Decision 7: 校验器（L1–L5）、能力清单与 Studio Gantt 负轴演进

- **Scripting**：`ShapeRuleVersion` 升至 `shape-v7`，解析 `ITimelineJobPlan.Opener(...)` 并与 `.job.json` `"opener"` 合并（同时定义冲突子模块时报 `TLPL020+`）。
- **L1–L5 Validator**（`acr/tools/AEAssist4.Timeline.Validator/`）：
  - **L1**：校验 `.job.json` schema v5 `"opener"` 结构、模式枚举、非负时间与步骤 ID 唯一性。
  - **L2**：校验倒计时轨道单调非重叠、轨道内 `TriggerAtRemainingMs` 递减、步骤唯一性及连续 `>2` 个 oGCD 挤占告警。
  - **L3**：对照 `AcrCapabilityManifest.ActionKeys` / `OpenerPresets` / `CommandNames` 与 `AEAssist4.Jobs` 做引用校验；**联合 CD 推演**将起手消耗的 CD（如预吃爆发药 `270s`、`-10s` 地星、早期减伤、真北）注入阶段图 CD 可达性求解器，验证 `0:15..4:30` 战斗监听不会因起手占 CD 而无解；并对 `Opener.Countdown` 与 `OnCountdown` 重复动作及 `CombatOpening` 延伸进 `untargetable` 段发出告警。
  - **L4**：在合成倒计时（`-21s..0s`）+ `PullWindow` + 前 `30s` 战斗帧上压测脚本起手钩子，要求 `< 0.2ms/frame`、零异常且可回收 ALC 卸载。
  - **L5**：用多档起手模拟替换现有限于 `15_000ms` 且仅看 `OnCountdown` 的 `ComputePrePullCountdownMs`，覆盖 `21s/15s/5s/0s`、提前抢开与取消/重开轨迹，断言 `FailedActions == 0`、零 `StepTimedOut`、平滑交还循环，且 `0:10`/`0:15` 早期时间轴减伤正常确认且不中止起手。
- **Projection & Studio Gantt**（`JobPlanProjection.cs`、`studio-gantt.js`）：输出 `projection.opener`，将时间轴横坐标从 `Math.max(0, ...)` 升级为有符号区间 `[-maxCountdownMs .. fightLengthMs]`，绘制 `0:00 Pull` 基准线、倒计时档位切换器与独立 **Opener Lane**（负轴 `Countdown` + `0..+Ns` `CombatOpening` 条带），与 P1 机制、爆发窗及减伤 CD 条直接对齐。

## Risks / Trade-offs

- **[Risk] v4 破坏性切版会一次性导致全仓 23 个 ACR、测试、校验器与模板无法编译，直到 Wave 1–3 完成** → **Mitigation**：严格按 4-Wave DAG 顺序落地（Wave 1 先锁定 Contracts v4 与表面快照，Wave 2 落地 Host + Scripting + UI，Wave 3 同步迁移 `ACR.Common` + 23 ACRs + `StarterAcr`，Wave 4 补齐 Validator + Studio + 矩阵测试 + 基准门禁），每波均有独立编译/单测验收命令。
- **[Risk] `MemApiCombatEventCapture` 放开本地玩家 `ActionType.Item` 转发可能引入额外事件噪音或与 `AttemptLedger.ConfirmItems` 重复记账** → **Mitigation**：仅对 `ActorObjectId == localPlayer` 转发 `ActionType.Item`，并在 `AttemptLedger` 中先匹配在途宿主药水/物品 attempt；仅当无在途宿主 attempt 匹配时才经复唱边沿去重后记为 `HostManualExternal`，确保不双记。
- **[Risk] `CombatOpening` 单帧让渡给 `WithCandidates` 后，如果让渡动作恰好消耗了后续步骤依赖的充能/量谱，恢复后可能导致步骤卡住** → **Mitigation**：让渡期间产生的确认收据同样进入 `ManualReceiptRing`，恢复时自动跳过已被消耗的步骤；超过 `MaxMechanicsYieldMs (5000ms)` 或前置失效立即零空档回退纯优先级循环，保证永不卡死。
- **[Risk] 倒计时墙钟投影在极端帧卡顿（>500ms 掉帧）时可能误判取消 vs 归零** → **Mitigation**：`NaturalZero` 采用 `expectedRemaining <= 150ms && prevCountdownMs <= 1000ms` 双条件判定，容忍高达 `400ms+` 的单帧卡顿；同时在取消判定后清空去重标记，若实际已进战则由 `EarlyPulled` 路径无损衔接。
- **[Risk] 零分配热路径在新增 `OpenerRuntime`、`CanonicalActionKeyResolver`、`ManualReceiptRing` 与 `CombatFrame` 新字段后发生意外装箱或委托分配** → **Mitigation**：全部帧内数据结构使用 `readonly struct` / `ref struct` / `[InlineArray(8)]` / 预建字典 + `ReadOnlySpan<ActionState>`；Wave 4 强制运行全部 40 个 `AEAssist4.CombatRoutine.Benchmarks` profile，校验起手 `<= 32 B/frame`、23 职业 `<= 64 B/frame` 且 `Gen0/1/2 == 0`。

## Migration Plan

1. **Wave 1 — Contracts v4 契约切版**：在 `AEAssist4.CombatRoutine.Contracts` 落地 `Opener/`、`CombatFrame` 快照字段、`Timeline` schema v5 / `ITimelineJobPlan.Opener` / `AcrCapabilityManifest.OpenerPresets`，删除遗留 `Plan*` / `CustomOpenerStep` / `PrePull`，提升 `CombatRoutineContractVersion = 4`（`MinSupported = 4`），更新 ABI 表面基线测试。
2. **Wave 2 — Host Runtime + Scripting + UI**：落地 `CountdownClockTracker`、`CanonicalActionKeyResolver`、`ManualInterventionEngine`、`OpenerCoordinator` + `OpenerRuntime`（含 `OutlookCastPreview`、同源预检与让渡、`ManualReceiptRing`）、`TimelineInterpreter`/`TimelineSessionCoordinator` 联动、`AEAssist4.Scripting` `shape-v7` 与宿主 `OpenerSelector` UI（替换 `StatusCapsule` 字符串查找）。
3. **Wave 3 — `AEAssist4.ACR.Common` + 全 23 ACR + `BaseClassAI` + `StarterAcr`**：落地共享 `ComboStateQuery`、`PendingResourceQuery`、`FollowUpGuard`；按 Tier 1（DNC/PCT/RDM/SAM/NIN/AST/SCH/MNK，修复 DNC `-15.5s` 药水、NIN `-16s` 土遁隐遁、RDM 解除 `CasterWindow` 阻断、AST/SCH 动态预读）→ Tier 2/3（MCH/BLM/SMN/BRD/RPR/4 坦克/WHM/SGE/DRG/VPR/BST/BLU + `BaseClassAI` + `StarterAcr`，修复坦克 `PullAlreadyStarted` 与 4 奶/PLD 动态预读）完成全量迁移。
4. **Wave 4 — L1–L5 Validator + Studio Gantt + 模拟矩阵与基准门禁**：升级 `AEAssist4.Timeline.Validator`（L1–L5）与 Studio Gantt 负轴渲染，迁移官方内容包中的 `.job.json` 至 schema v5，补齐多档倒计时/抢开/取消重开/机制让渡/四来源三阶段手插模拟矩阵测试，执行全仓构建、`verify.ps1`、40 profile 零分配基准与 `eval-acr` / `audit-acr --grid` 回归门禁。
5. **回滚策略**：本次变更全部在独立分支开发，Wave 4 全门禁通过前不合并主干；若发布后出现阻塞性回归，可通过 git 回退整个 v4 切版提交并重新发布上一稳定 tag。
