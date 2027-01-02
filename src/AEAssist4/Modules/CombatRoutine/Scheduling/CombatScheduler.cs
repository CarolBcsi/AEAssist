using AEAssist4.Actions;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Config;
using AEAssist4.Framework.Automation;
using AEAssist4.Framework.Diagnostics;
using AEAssist4.Framework.Log;
using AEAssist4.Jobs;
using ContractErrorCode = AEAssist4.CombatRoutine.Contracts.ErrorCode;
using ContractExecutionResult = AEAssist4.CombatRoutine.Contracts.ActionExecutionResult;
// 逐类型别名而非整个命名空间 using：后者会把 MemApi 的 ActionKind 引进来，与契约侧同名枚举冲突。
using ResolvedActionTarget = AEAssist4.Framework.MemApi.ResolvedActionTarget;
using ResolvedActionTargetKind = AEAssist4.Framework.MemApi.ResolvedActionTargetKind;
using IMemApiAction = AEAssist4.Framework.MemApi.IMemApiAction;
using ManualActionPress = AEAssist4.Framework.MemApi.ManualActionPress;

namespace AEAssist4.CombatRoutine;

// 战斗调度核心：resolver/计划/优先级请求/实用动作汇入同一调度器，帧内至多一次成功动作提交。
// 只做编排；Plan 协调、优先级请求、resolver 目录、lane 执行、attempt 记账与诊断各自独立成件。
public sealed class CombatScheduler
{
    public const float ActionQueueWindowMs = 500;
    // 在途服务器回包栅栏最大时长（防止丢包时永久阻塞双 lane）。
    internal const long ServerAckBarrierMaxMs = 1_000;
    // 动作确认等服务器回包 3s；道具/药水无动作事件，等复唱起转（1.5s）。
    private const long ActionAttemptWindowMs = 3_000;
    private const long ItemAttemptWindowMs = 1_500;
    private const int AttemptCapacity = 64;
    private const int ExecutionHistoryCapacity = 64;
    private readonly AttemptLedger _attempts;
    private readonly ResolverLaneRunner _resolvers;
    private readonly FrameRangeCheckCache _rangeChecks = new();
    // 包侧回调共用的可变帧视图，避免每帧对 CombatFrame 进行装箱。见 FrameView。
    private readonly FrameView _callbackFrame;
    // 缓存状态变化委托字段，保证稳态帧零分配。
    private readonly AttemptTransitioned _onAttemptTransition;
    private readonly Action<ActionAttempt, long> _onAttemptLocallyDispatched;
    private readonly ExternalManualConfirmed _onExternalManualConfirmed;
    private readonly Action<long> _interruptOpener;
    private readonly SchedulerDiagnostics _diagnostics;
    private readonly OpenerCoordinator _openerCoordinator = new();
    private readonly OpenerRuntime _openerRuntime = new();
    private readonly CanonicalActionKeyResolver _keyResolver = new();
    private readonly ManualInterventionEngine _manualEngine = new();
    private readonly PriorityRequestFacade _priority = new();
    private readonly ManualActionQueue _manualActions = new();
    private readonly CountdownClockTracker _countdownClock = new();
    private readonly ViperFollowupTracker _viperFollowups = new();
    private readonly Func<string, bool>? _invokeOpenerCommand;
    private readonly Func<IReadOnlyList<TimelineEncounterEvent>?>? _timelineEvents;
    private readonly Func<(TimelineSchedule? Schedule, TimelinePhaseState PhaseState)>? _timelineContext;
    private readonly IMemApiAction? _actions;
    private readonly IncomingDamageMitigation? _mitigation;
    private readonly IncomingDamageForecastTracker? _damageForecast;
    private readonly CombatRoutineSettings? _settings;
    private readonly FrameworkActionDecision? _frameworkActionDecision;
    private readonly DutyActionAutomation? _dutyActions;
    private readonly Func<uint, bool> _hasSubmittedAction;
    private readonly Func<bool>? _isServerActionEffectAvailable;
    private readonly Action<CommittedActionNotice>? _onActionCommitted;
    private readonly Action<uint, long>? _onMechanicActionSubmitted;
    private readonly IMobilityScheduleSource? _mobilitySource;
    private AEAssist4.Framework.MemApi.IMemApiMovement? _movementApi;
    private long _epoch = 1;
    // 本次执行所属的 Update 序号（由唯一框架派发入口分配）：同毫秒的两次 Update 也互不共享提交配额。
    private long _executingUpdateSeq = long.MinValue;
    // 最后一次已知的帧时间戳（供帧外暂停/停止/卸载/换 scope 使用）；首帧前为 0。
    private long _lastFrameMs;
    private uint _lastGcdActionId;
    private long _lastGcdCycle = -1;
    private bool _submittedThisFrame;
    private bool _stopped;
    private bool _observedInCombat;
    private AttemptId? _deferredCombatEndCast;
    /// <summary>开怪窗口还剩多少毫秒（0 = 没开）。诊断心跳与离线用例读这一个读数。</summary>
    internal long PullWindowRemainingMs => _countdownClock.RemainingPullWindowMs(_lastFrameMs);
    internal bool IsPullWindowOpen(long nowMs) => _countdownClock.IsPullWindowOpen(nowMs);
    /// <summary>统一倒计时时钟观测（供 CombatRoutineService 在预检阶段预先填充 EncounterSnapshot，同帧幂等）。</summary>
    internal void ObserveCountdownClock(ref CombatFrame frame) => _countdownClock.Observe(ref frame);
    /// <summary>将实际动作 ID 归一化为当前动作目录的真实键（零分配，供自定义热键与手动路径共用）。</summary>
    internal ActionCatalogKey ResolveCanonicalActionKey(in CombatFrame frame, uint actualId, uint baseActionId = 0u, bool isItemOrPotion = false)
        => _keyResolver.Resolve(in frame, actualId, baseActionId, isItemOrPotion);
    private bool _entered;
    private long? _pausedAt;
    private uint? _observedTerritory;
    private ulong? _observedRuntimeSession;
    private JobId? _observedJob;
    // 刚提交的瞬发长锁动作（>600ms，如 800ms 位移技 / 1150ms 蛮荒崩裂 / 1500ms 爆发药）预计动画锁区间：
    // 在原生 AnimationLock 尚未回包或仅报告默认短锁时补齐调度窗口与容量估算，不改写原生读数。
    private AttemptId _pendingLockAttemptId;
    private long _pendingLockStartMs;
    private long _pendingLockUntilMs = long.MinValue;
    // 记录 FFXIV 450ms 原生排队窗内已提交但尚未体现在 frame.Player.IsCasting 的硬读条 GCD，以及近期位移技提交时刻（含 ACR 主动位移）。
    private AttemptId _pendingQueuedCastAttemptId;
    private long _pendingQueuedCastTotalMs;
    private long _pendingQueuedCastStartsAtMs;
    private long _pendingQueuedCastExpiresAtMs = long.MinValue;
    // v3 纯前瞻只读“下一发读条”预告协调器与上层宿主预约动作仲裁器。
    private readonly IOutlookCastPreviewChannel? _outlookPreview;
    private OutlookPreviewCoordinator _outlook;
    private UpperLayerArbitrator _upperLayer;
    private long _lastAnyMobilitySubmittedAtMs = long.MinValue;
    private long _lastChannelActionSubmittedAtMs = long.MinValue;
    // 结算上下文：逐帧更新后由 OnAttemptTransition 读取；detach 场景下 _settleFrame 为 null。
    private long _settleAtMs;
    private IRotationCallbackHost? _settleRotation;
    private CombatFrame? _settleFrame;
    private bool _settleDeliver;
    private bool _settleHoldCasts;
    private bool _acrDeclaresSwiftcast;
    private bool _stopFlushNeedStopBeforeNextCast;
    private int _stopFlushMarginMs = Movement.MovementArbiter.DefaultStopFlushMarginMs;
    private int _stopFlushPlannedNextCastMs;
    private const long UnpredictedBossSpinWindowMs = 400L;
    private const float UnpredictedBossSpinThresholdRad = 0.5235988f; // 30°
    private ulong _lastTnTargetId;
    private float _lastTnTargetFacingRad;
    private long _lastTnTargetSpinMs = long.MinValue;
    private bool _stopFlushAwaitingArbiterStop;


    public CombatScheduler(bool diagnosticsEnabled = true, IOutlookCastPreviewChannel? outlookPreview = null)
        : this(diagnosticsEnabled, null, outlookPreview: outlookPreview) { }

    internal CombatScheduler(
        bool diagnosticsEnabled,
        IMemApiAction? actions,
        Action<ulong, long>? onLineOfSightBlocked = null,
        bool serverActionEffectAvailable = true,
        Func<bool>? isServerActionEffectAvailable = null,
        IOutlookCastPreviewChannel? outlookPreview = null)
    {
        _actions = actions;
        _outlookPreview = outlookPreview;
        _callbackFrame = new(actions, onLineOfSightBlocked, _rangeChecks);
        _diagnostics = new(diagnosticsEnabled);
        _resolvers = new(_diagnostics);
        _onAttemptTransition = OnAttemptTransition;
        _onAttemptLocallyDispatched = OnAttemptLocallyDispatched;
        _onExternalManualConfirmed = OnExternalManualConfirmed;
        _interruptOpener = InterruptOpener;
        _attempts = new(AttemptCapacity, ExecutionHistoryCapacity, _diagnostics.Enabled ? _diagnostics.RecordExternalAction : null);
        _hasSubmittedAction = _attempts.HasSubmittedAction;
        _isServerActionEffectAvailable = isServerActionEffectAvailable ?? (serverActionEffectAvailable ? null : static () => false);
        _outlook = new(_outlookPreview, _diagnostics, null);
        _upperLayer = new(_priority, _attempts, _actions, null, null, null, null, _viperFollowups, IsLiveManualMovementActive, () => _epoch);
    }

    internal CombatScheduler(CombatRoutineSettings settings, Func<IReadOnlySet<uint>?>? aoeActions,
        bool diagnosticsEnabled = true, FrameworkActionDecision? frameworkActionDecision = null,
        Func<IReadOnlySet<uint>?>? tankBusterActions = null, DamageMarkerTracker? damageMarkers = null,
        IMemApiAction? actions = null, DutyActionAutomation? dutyActions = null,
        Func<IReadOnlyList<TimelineEncounterEvent>?>? timelineEvents = null,
        Action<ulong, long>? onLineOfSightBlocked = null,
        Func<(TimelineSchedule? Schedule, TimelinePhaseState PhaseState)>? timelineContext = null,
        Func<bool>? isServerActionEffectAvailable = null,
        Action<CommittedActionNotice>? onActionCommitted = null,
        IncomingDamageForecastTracker? damageForecast = null,
        Func<string?, string, bool>? timelineMitigationCoverage = null,
        Action<uint, long>? onMechanicActionSubmitted = null,
        IOutlookCastPreviewChannel? outlookPreview = null,
        IMobilityScheduleSource? mobilitySource = null,
        Func<string, bool>? invokeOpenerCommand = null)
        : this(diagnosticsEnabled, actions, onLineOfSightBlocked, isServerActionEffectAvailable: isServerActionEffectAvailable, outlookPreview: outlookPreview)
    {
        _settings = settings;
        _timelineEvents = timelineEvents;
        _timelineContext = timelineContext;
        _mitigation = new(aoeActions, tankBusterActions, damageMarkers, timelineEvents, timelineContext, timelineMitigationCoverage);
        _frameworkActionDecision = frameworkActionDecision;
        _dutyActions = dutyActions;
        _onActionCommitted = onActionCommitted;
        _onMechanicActionSubmitted = onMechanicActionSubmitted;
        _mobilitySource = mobilitySource;
        _damageForecast = damageForecast;
        _invokeOpenerCommand = invokeOpenerCommand;
        _outlook = new(_outlookPreview, _diagnostics, _timelineContext);
        _upperLayer = new(_priority, _attempts, _actions, _mobilitySource, _timelineEvents, _timelineContext, _onMechanicActionSubmitted, _viperFollowups, IsLiveManualMovementActive, () => _epoch);
    }

    internal AEAssist4.Framework.MemApi.IActionEffectTargetSource? ActionEffectTargetSource { get; init; }

    /// <summary>供宿主或测试注入原生移动控制服务，避免热路径反复查询静态容器。</summary>
    internal AEAssist4.Framework.MemApi.IMemApiMovement? MovementApi
    {
        get => _movementApi;
        set => _movementApi = value;
    }

    /// <summary>供测试注入实时手动移动检测委托；为空时从宿主服务解析 <see cref="AEAssist4.Framework.MemApi.IMemApiMovement"/>。</summary>
    internal Func<bool>? IsManualMovementActiveOverride { get; set; }

    private bool IsLiveManualMovementActive()
    {
        if (IsManualMovementActiveOverride is { } probe)
            return probe();
        var movement = _movementApi ??= App.GetService<AEAssist4.Framework.MemApi.IMemApiMovement>();
        return movement is not null && movement.IsManualMovementActive();
    }

    private bool IsLiveManualCastInterruptInputActive(bool isCasting)
    {
        if (IsManualMovementActiveOverride is { } probe)
            return probe();
        var movement = _movementApi ??= App.GetService<AEAssist4.Framework.MemApi.IMemApiMovement>();
        var castLockSuppressingMove = movement is { IsCastMovementLockActive: true } && isCasting;
        return movement is not null && !castLockSuppressingMove && movement.IsManualCastInterruptInputActive();
    }

    private bool IsServerActionEffectAvailable => _isServerActionEffectAvailable?.Invoke() ?? true;

    public long Epoch => _epoch;
    public IReadOnlyList<ActionAttempt> Attempts => _attempts.Attempts;
    // 单调累计提交数（Attempts 容量上限为 64）。
    public long SubmittedCount => _attempts.SubmittedCount;
    public IReadOnlyList<string> Diagnostics => _diagnostics.Diagnostics;

    // 最近一次裁决寄存器组的快照。门控关闭时为空，`DiagnosticsEnabled` 用于区分"门控关着"与"没有裁决"。
    public DebugVerdictSnapshot Verdicts => _diagnostics.Verdicts;
    internal FrameRangeCheckCache RangeChecks => _rangeChecks;
    internal FaultVerdict? LastFault => _diagnostics.LastFault;
    internal SubmitFailureVerdict? LastSubmitFailure => _diagnostics.LastSubmitFailure;
    public OpenerPhase OpenerPhase => _openerRuntime.Phase;
    public OpenerRuntimeSnapshot OpenerSnapshot => _openerRuntime.Snapshot;
    public ManualInterventionSnapshot ManualInterventionSnapshot => _manualEngine.Snapshot;
    internal bool IsOpenerActive => _openerRuntime.IsActive;
    internal bool IsCountdownOpenerActive => _openerRuntime.IsCountdownActive;
    internal bool IsCombatOpeningActive => _openerRuntime.IsCombatOpeningActive;
    public ExecutionWindow LastWindow { get; private set; }
    public PriorityRequestHistory PriorityRequestHistory => _priority.History;
    // 时间轴在本帧结算前读取 ledger，不能借用上帧回调已过期的切片。
    internal ExecutionHistory TimelineHistory => _attempts.Snapshot();
    public ContractExecutionResult LastResult { get; private set; }

    // 最近一次包侧视图对应的帧（含窗口与两份历史），供帧间命名流程（UI/热键/timeline 触发）复用。
    public CombatFrame LastFrame { get; private set; }

    // 最近一帧的宿主状态（GCD/动画锁/周期号/weave 上限），供调试投影查询。
    // 调试 RPC 读到的是上一帧结束时的状态：排空优先级 0、帧协调器 5，`PackageView` 只在协调器内改写。
    public ExecutionHostState LastHostState { get; private set; }
    // 当前 GCD 周期内已提交的 GCD 实际动作 ID（供近战身位广播第一层使用）。
    internal uint LastGcdActionId => _lastGcdActionId;

    /// <summary>查询是否处于已提交原生排队硬读条尚未起条的短暂过渡窗内（零堆分配，防止机制模块在起条前抢步拉断读条）。</summary>
    internal bool TryGetPendingQueuedHardcast(long nowMs, out long castTotalMs, out long remainingCastMs)
    {
        if (_pendingQueuedCastTotalMs <= 0L || nowMs > _pendingQueuedCastExpiresAtMs)
        {
            castTotalMs = 0L;
            remainingCastMs = 0L;
            return false;
        }

        castTotalMs = _pendingQueuedCastTotalMs;
        remainingCastMs = Math.Max(0L, _pendingQueuedCastStartsAtMs - nowMs) + _pendingQueuedCastTotalMs;
        return remainingCastMs > 0L;
    }

    /// <summary>当前是否存在已受理且记账、等待起条的排队硬读条（冻结只在请求受理后建立）。</summary>
    public bool IsPendingQueuedCastActive => TryGetPendingQueuedHardcast(_lastFrameMs, out _, out _);

    /// <summary>查询调度器近期是否提交过任意主动位移技（含 ACR 发起的以太步/魔纹步，用于滑行期间抑制非生存疾跑）。</summary>
    internal bool HasRecentMobilitySubmission(long nowMs, long windowMs = 900L) =>
        _lastAnyMobilitySubmittedAtMs != long.MinValue
        && nowMs >= _lastAnyMobilitySubmittedAtMs
        && (nowMs - _lastAnyMobilitySubmittedAtMs) <= windowMs;

    /// <summary>查询调度器近期是否提交过移动即打断的引导/定身技（如忍者天地人、武士默想），供机制/运动在状态落地前冻结非紧急走位。</summary>
    internal bool HasRecentChannelSubmission(long nowMs, long windowMs = SprintJobGuardrails.MovementCancellingChannelSubmitGraceMs) =>
        _lastChannelActionSubmittedAtMs != long.MinValue
        && nowMs >= _lastChannelActionSubmittedAtMs
        && (nowMs - _lastChannelActionSubmittedAtMs) <= windowMs;

    /// <summary>Updates pre-cast stop-flush handshake state from movement arbitration (zero allocation).</summary>
    public void SetStopFlushState(
        bool needStopBeforeNextCast,
        int stopFlushMarginMs = Movement.MovementArbiter.DefaultStopFlushMarginMs,
        int plannedNextCastMs = 0,
        bool awaitingArbiterStop = false)
    {
        _stopFlushNeedStopBeforeNextCast = needStopBeforeNextCast;
        _stopFlushMarginMs = Movement.MovementArbiter.ClampStopFlushMarginMs(stopFlushMarginMs);
        _stopFlushPlannedNextCastMs = plannedNextCastMs;
        _stopFlushAwaitingArbiterStop = needStopBeforeNextCast && awaitingArbiterStop;
    }

    internal bool IsStopFlushDeferringCast(in ExecutionHostState state) =>
        _stopFlushNeedStopBeforeNextCast
        && _stopFlushPlannedNextCastMs > 0
        && (state.GcdRemainingMs > _stopFlushMarginMs || _stopFlushAwaitingArbiterStop);

    internal bool IsStopFlushDeferringCast(in CombatFrame frame, in ExecutionHostState state) =>
        _stopFlushNeedStopBeforeNextCast
        && _stopFlushPlannedNextCastMs > 0
        && (state.GcdRemainingMs > _stopFlushMarginMs
            || frame.Player.IsMoving == true
            || _stopFlushAwaitingArbiterStop);

    /// <summary>安装或更新当前活跃时间轴的起手覆写规格。</summary>
    public void InstallTimelineOpener(
        TimelineOpenerOverrideSpec? spec,
        IReadOnlyDictionary<string, string>? optionValues = null,
        string? summary = null)
    {
        _openerCoordinator.InstallTimelineOpener(spec, optionValues, summary);
        // 及时释放旧时间轴起手程序引用，避免卸载/热重载时间轴后可回收脚本 ALC 仍被 _openerRuntime._program 钉住；
        // 若正在执行非时间轴起手（如 ACR 内置预设且勾选忽略时间轴），保持当前活跃起手不受打扰。
        if (!_openerRuntime.IsActive)
        {
            _openerRuntime.SetProgram(null, _lastFrameMs);
        }
        else if (_openerRuntime.Snapshot.Source == OpenerSourceKind.Timeline)
        {
            var resolved = _openerCoordinator.ResolveForLevel(LastFrame.Player.Level ?? 100);
            _openerRuntime.SetProgram(resolved, _lastFrameMs);
        }
    }

    internal OpenerSelectorSnapshot GetOpenerSelectorSnapshot(int playerLevel)
        => _openerCoordinator.GetSelectorSnapshot(_openerRuntime.Snapshot, playerLevel);

    internal void ApplyUserOpenerPreferences(
        string? selectedPresetId,
        OpenerCountdownMode countdownMode,
        long? explicitCountdownMs,
        bool ignoreTimelineOpener,
        string? userCustomName,
        TimelineOpenerOverrideSpec? userCustomSpec)
        => _openerCoordinator.ApplyUserPreferences(selectedPresetId, countdownMode, explicitCountdownMs, ignoreTimelineOpener, userCustomName, userCustomSpec);

    internal void SetSelectedOpenerPreset(string? openerId) => _openerCoordinator.SetSelectedPreset(openerId);
    internal void SetOpenerCountdownMode(OpenerCountdownMode mode, long? explicitCountdownMs = null) => _openerCoordinator.SetCountdownMode(mode, explicitCountdownMs);
    internal void SetIgnoreTimelineOpener(bool ignore) => _openerCoordinator.SetIgnoreTimelineOpener(ignore);
    internal void SetUserCustomOpener(string? name, TimelineOpenerOverrideSpec? spec) => _openerCoordinator.SetUserCustomOpener(name, spec);

    public void InstallPublication(IRotationCallbackHost rotation)
    {
        var openers = rotation.Openers;
        var namedCommands = rotation.NamedCommands.ToArray();
        ValidateUnique(openers.Select(item => item.Id), "opener id");
        ValidateUnique(namedCommands.Select(item => item.Name), "named command name");

        // 新 publication 不能继承旧包的 resolver、起手或已提交动作，避免旧 ALC 被 scheduler 持有。
        UnloadPublication();
        _priority.Session = rotation.SessionKey;
        _keyResolver.Install(rotation.ActionCatalog);
        _openerCoordinator.InstallPublication(openers, rotation.ActionCatalog);
        _priority.InstallCommands(namedCommands.Select(item => item.Name));
        _acrDeclaresSwiftcast = AcrDeclaresSwiftcast(rotation);
    }

    public void UnloadPublication()
    {
        _manualActions.Reset();
        _manualEngine.Reset();
        _keyResolver.Clear();
        RevokeOutlookPreview("Unload");
        // 先使所有未确认 attempt 终止，再删除全部旧包 callback 可达的调度状态。
        BeginDetachedSettlement();
        _attempts.CancelSubmitted(_onAttemptTransition, _settleAtMs);
        // 与 request 的 CreatedAtMs/ExpiresAtMs 同取帧时间戳，保证时基一致。
        _priority.UnloadPublication(PriorityRequestHistoryState.Cancelled, ContractErrorCode.StaleSession, LastFrame.Header.SampledAtMs);
        _upperLayer.ClearAll(includeUtility: false);
        _viperFollowups.Reset();
        _resolvers.Reset();
        _attempts.Reset();
        _openerRuntime.Reset();
        _openerCoordinator.UnloadPublication();
        _mitigation?.Reset();
        _frameworkActionDecision?.Reset();
        _dutyActions?.Reset();
        _observedTerritory = null;
        _observedRuntimeSession = null;
        _observedJob = null;
        _observedInCombat = false;
        _lastGcdActionId = 0;
        _lastGcdCycle = -1;
        ClearPendingAnimationLock();
        _countdownClock.Reset();
        _rangeChecks.Clear();
        _diagnostics.SetCastSettleHoldOnly(false);
        _diagnostics.ResetGates();
        _acrDeclaresSwiftcast = false;
        _stopFlushNeedStopBeforeNextCast = false;
        _stopFlushMarginMs = Movement.MovementArbiter.DefaultStopFlushMarginMs;
        _stopFlushPlannedNextCastMs = 0;
        _stopFlushAwaitingArbiterStop = false;
        _epoch++;
    }

    public PriorityRequestResult SubmitPriorityRequest(PriorityRequestTemplate template, PackageSessionKey ownerSession, long epoch, InvocationIdentity source, CombatFrame frame, IActionExecutionHost host, IRotationCallbackHost rotation)
        => SubmitPriorityRequest(template, ownerSession, epoch, source, frame, host, rotation, allowIdleOgcd: false);

    internal PriorityRequestResult SubmitPriorityRequest(PriorityRequestTemplate template, PackageSessionKey ownerSession, long epoch, InvocationIdentity source, CombatFrame frame, IActionExecutionHost host, IRotationCallbackHost rotation, bool allowIdleOgcd, bool allowExplicitBurst = false)
    {
        var result = SubmitPriorityRequestCore(template, ownerSession, epoch, source, frame, host, rotation, allowIdleOgcd, allowExplicitBurst);
        // 统一在此处记录被拒日志，覆盖全部请求入口（见 SchedulerDiagnostics.LogRequestRejected）。
        _diagnostics.LogRequestRejected(template.SourceKey, template.ActionKey.Value, result.Outcome, result.Reason, frame.Header.SampledAtMs);

        return result;
    }

    // 仅校验帧管线停机与 epoch 一致性；身份/模板/目录/容量校验在门面完成。
    private PriorityRequestResult SubmitPriorityRequestCore(PriorityRequestTemplate template, PackageSessionKey ownerSession, long epoch, InvocationIdentity source, CombatFrame frame, IActionExecutionHost host, IRotationCallbackHost rotation, bool allowIdleOgcd, bool allowExplicitBurst)
    {
        if (_stopped) return new(PriorityRequestSubmitOutcome.Unavailable, null, PriorityRequestReason.Closing);
        if (!ReferenceEquals(rotation, _resolvers.Owner) && _priority.Session != rotation.SessionKey)
            _priority.Session = rotation.SessionKey;
        if (epoch != _epoch)
            return new(PriorityRequestSubmitOutcome.Rejected, null, PriorityRequestReason.StaleSession);
        var effectiveAllowExplicitBurst = allowExplicitBurst && _settings?.BurstEnabled != false;
        return _priority.SubmitCore(template, ownerSession, epoch, source, ApplyActionToggles(frame), host, rotation, allowIdleOgcd, effectiveAllowExplicitBurst);
    }

    internal PriorityRequestResult SubmitCustomHotkeyAction(
        PriorityRequestTemplate template,
        PackageSessionKey ownerSession,
        long epoch,
        InvocationIdentity source,
        CombatFrame frame,
        IRotationCallbackHost rotation,
        ActionIntent intent,
        FrozenSubmission frozen,
        bool requiresDeadTarget,
        bool isFriendlyTarget = false)
    {
        var result = SubmitCustomHotkeyActionCore(template, ownerSession, epoch, source, frame, rotation, intent, frozen, requiresDeadTarget, isFriendlyTarget);
        _diagnostics.LogRequestRejected(template.SourceKey, template.ActionKey.Value, result.Outcome, result.Reason, frame.Header.SampledAtMs);
        return result;
    }

    private PriorityRequestResult SubmitCustomHotkeyActionCore(
        PriorityRequestTemplate template,
        PackageSessionKey ownerSession,
        long epoch,
        InvocationIdentity source,
        CombatFrame frame,
        IRotationCallbackHost rotation,
        ActionIntent intent,
        FrozenSubmission frozen,
        bool requiresDeadTarget,
        bool isFriendlyTarget)
    {
        if (_stopped) return new(PriorityRequestSubmitOutcome.Unavailable, null, PriorityRequestReason.Closing);
        if (!ReferenceEquals(rotation, _resolvers.Owner) && _priority.Session != rotation.SessionKey)
            _priority.Session = rotation.SessionKey;
        if (epoch != _epoch)
            return new(PriorityRequestSubmitOutcome.Rejected, null, PriorityRequestReason.StaleSession);
        return _priority.SubmitCustomAction(template, ownerSession, epoch, source, frame, rotation, intent, frozen, requiresDeadTarget, isFriendlyTarget);
    }

    internal PriorityRequestResult SubmitHostAction(
        PriorityRequestTemplate template,
        PackageSessionKey ownerSession,
        long epoch,
        InvocationIdentity source,
        CombatFrame frame,
        IRotationCallbackHost rotation,
        ActionIntent intent,
        FrozenSubmission frozen,
        bool allowExplicitBurst = false)
    {
        var result = SubmitHostActionCore(template, ownerSession, epoch, source, frame, rotation, intent, frozen, allowExplicitBurst);
        _diagnostics.LogRequestRejected(template.SourceKey, template.ActionKey.Value, result.Outcome, result.Reason, frame.Header.SampledAtMs);
        return result;
    }

    private PriorityRequestResult SubmitHostActionCore(
        PriorityRequestTemplate template,
        PackageSessionKey ownerSession,
        long epoch,
        InvocationIdentity source,
        CombatFrame frame,
        IRotationCallbackHost rotation,
        ActionIntent intent,
        FrozenSubmission frozen,
        bool allowExplicitBurst)
    {
        if (_stopped) return new(PriorityRequestSubmitOutcome.Unavailable, null, PriorityRequestReason.Closing);
        if (!ReferenceEquals(rotation, _resolvers.Owner) && _priority.Session != rotation.SessionKey)
            _priority.Session = rotation.SessionKey;
        if (epoch != _epoch)
            return new(PriorityRequestSubmitOutcome.Rejected, null, PriorityRequestReason.StaleSession);
        var effectiveAllowExplicitBurst = allowExplicitBurst && _settings?.BurstEnabled != false;
        return _priority.SubmitHostAction(template, ownerSession, epoch, source, ApplyActionToggles(frame), rotation, intent, frozen, effectiveAllowExplicitBurst);
    }

    internal PriorityRequestResult CancelPriorityRequest(RequestId requestId, PackageSessionKey ownerSession, long nowMs)
        => _priority.Cancel(requestId, ownerSession, nowMs);

    internal int CancelPriorityRequestsBySource(InvocationKind sourceKind, long nowMs, long createdBeforeMs = long.MaxValue)
        => _priority.CancelBySourceKind(sourceKind, nowMs, createdBeforeMs);

    public NamedCommandResult InvokeNamedCommand(string name, CombatFrame frame, IRotationCallbackHost rotation)
        => InvokeNamedCommand(name, frame, rotation, null);

    public NamedCommandResult InvokeNamedCommand(string name, CombatFrame frame, IRotationCallbackHost rotation, IReadOnlyDictionary<string, TimelineValue>? arguments)
    {
        if (_stopped || !_priority.HasCommand(name)) return NamedCommandResult.Rejected;
        // 帧外调用复用 LastFrame；Execute 结果由调用方包装为 Forced 请求。
        PackageView(frame);
        return rotation.InvokeNamedCommand(_callbackFrame, name, _epoch, arguments);
    }

    public ContractExecutionResult RequestUtility(ActionIntent intent)
    {
        if (_stopped || _priority.PendingUtility != null) return ContractExecutionResult.Error(ContractErrorCode.CapabilityDenied);
        _priority.PendingUtility = intent;
        return new(true, ContractErrorCode.None, null);
    }

    internal const long TimelineSprintReservationWindowMs = UpperLayerArbitrator.TimelineSprintReservationWindowMs;
    internal const long TimelineSprintActiveOverlapMs = UpperLayerArbitrator.TimelineSprintActiveOverlapMs;

    public ContractExecutionResult RequestSprintScheduled(in SprintScheduleRequest request)
        => _upperLayer.RequestSprint(in request, _stopped);

    public bool CancelScheduledSprint(string? source = null)
        => _upperLayer.CancelSprint(source);

    public SprintScheduleRequest? PendingScheduledSprint => _upperLayer.PendingSprint;

    public ContractExecutionResult RequestMechanicActionScheduled(in MechanicActionScheduleRequest request)
        => _upperLayer.RequestMechanicAction(in request, _stopped);

    public bool CancelScheduledMechanicAction(string? source = null)
        => _upperLayer.CancelMechanicAction(source);

    public MechanicActionScheduleRequest? PendingScheduledMechanicAction => _upperLayer.PendingMechanicAction;

    /// <summary>提交机制避险规划器的主动离散位移非阻塞预约请求（零堆分配，含保守策略门控与在途防重锁）。</summary>
    public ContractExecutionResult RequestMobilityActionScheduled(in MobilityScheduleRequest request)
        => _upperLayer.RequestMobility(in request, _stopped);

    /// <summary>撤销当前挂起的主动离散位移预约（<paramref name="source"/> 为 null 时无条件撤销）。</summary>
    public bool CancelScheduledMobilityAction(string? source = null)
        => _upperLayer.CancelMobility(source);

    /// <summary>当前挂起的主动离散位移预约请求（无挂起时为 null）。</summary>
    public MobilityScheduleRequest? PendingScheduledMobility => _upperLayer.PendingMobility;

    internal bool RequiresHardPonrCastCancel(in CombatFrame frame, float gcdRemainingMs = 0f)
        => _upperLayer.RequiresHardPonrCastCancel(in frame, _stopped, gcdRemainingMs);

    public void SetPaused(bool paused, long nowMs)
    {
        if (paused)
        {
            _manualActions.Reset();
            _manualEngine.SetHoldingGcdLane(false);
            _pausedAt ??= nowMs;
            RevokeOutlookPreview("Paused");
            ClearPendingQueuedCast();
        }
        else if (_pausedAt is not null)
        {
            _openerRuntime.ResumeFromPause(nowMs);
            _pausedAt = null;
        }
    }

    // 仅供测试/离线使用：使用 LastFrame 结算。
    public void Stop()
    {
        if (_stopped) return;
        _stopped = true;
        RevokeOutlookPreview("Stopped");
        _observedInCombat = false;
        _lastGcdActionId = 0;
        _lastGcdCycle = -1;
        ClearPendingAnimationLock();
        _diagnostics.SetCastSettleHoldOnly(false);
        _manualActions.Reset();
        _manualEngine.SetHoldingGcdLane(false);
        BeginDetachedSettlement();
        _attempts.CancelSubmitted(_onAttemptTransition, _settleAtMs);
        var nowMs = LastFrame.Header.SampledAtMs;
        _priority.ClearQueue(PriorityRequestHistoryState.Cancelled, ContractErrorCode.CapabilityDenied, nowMs);
        _openerRuntime.ObserveAttempts(_attempts.Attempts, nowMs);
        _openerRuntime.Interrupt(nowMs);
        _upperLayer.ClearAll(includeUtility: false);
    }

    public void Resume()
    {
        if (!_stopped) return;
        _stopped = false;
        _pausedAt = null;
        _observedInCombat = false;
        _openerRuntime.Reset();
        _diagnostics.ResetGates();
        _stopFlushNeedStopBeforeNextCast = false;
        _stopFlushMarginMs = Movement.MovementArbiter.DefaultStopFlushMarginMs;
        _stopFlushPlannedNextCastMs = 0;
        _stopFlushAwaitingArbiterStop = false;
        _epoch++;
    }

    public void Enter(IRotationCallbackHost? rotation)
    {
        if (rotation == null || _entered || _stopped) return;
        // Enter 的 fault 由 registry 边界记 Warning，这里丢弃返回值：进入结果不影响本状态机。
        _ = rotation.OnEnter();
        _entered = true;
    }

    public void MarkEntered(bool entered) => _entered = entered;

    public void Stop(IRotationCallbackHost? rotation, CombatFrame frame)
    {
        if (_stopped) return;
        _stopped = true;
        RevokeOutlookPreview("Stopped");
        _observedInCombat = false;
        _lastGcdActionId = 0;
        _lastGcdCycle = -1;
        ClearPendingAnimationLock();
        _diagnostics.SetCastSettleHoldOnly(false);
        _manualActions.Reset();
        _manualEngine.SetHoldingGcdLane(false);
        _settleAtMs = frame.Header.SampledAtMs;
        _settleRotation = rotation;
        _settleFrame = frame;
        _settleDeliver = true;
        _settleHoldCasts = false;
        _attempts.CancelSubmitted(_onAttemptTransition, _settleAtMs);
        _priority.ClearQueue(PriorityRequestHistoryState.Cancelled, ContractErrorCode.CapabilityDenied, frame.Header.SampledAtMs);
        _openerRuntime.ObserveAttempts(_attempts.Attempts, frame.Header.SampledAtMs);
        _openerRuntime.Interrupt(frame.Header.SampledAtMs);
        _upperLayer.ClearAll();
        if (!_entered || rotation == null) return;
        // Stop 只投 Exit，不投 OnReset。Exit 的 fault 不阻塞 stop（registry 已记 Warning）。
        _ = rotation.OnExit();
        _entered = false;
    }

    public void Restart(IRotationCallbackHost? rotation)
    {
        if (!_stopped) return;
        _stopped = false;
        RevokeOutlookPreview("Restart");
        _pausedAt = null;
        _observedInCombat = false;
        ClearPendingAnimationLock();
        _openerRuntime.Reset();
        _manualEngine.Reset();
        _attempts.Reset();
        _diagnostics.ResetGates();
        _stopFlushNeedStopBeforeNextCast = false;
        _stopFlushMarginMs = Movement.MovementArbiter.DefaultStopFlushMarginMs;
        _stopFlushPlannedNextCastMs = 0;
        _stopFlushAwaitingArbiterStop = false;
        _epoch++;
        Enter(rotation);
    }

    /// <summary>显式中断当前起手（仅用于 PriorityInterruptionPolicy.InterruptOpener 或停止/换区）。</summary>
    public void InterruptOpener(long nowMs) => _openerRuntime.Interrupt(nowMs);

    internal void SetCastSettleHold(bool castSettleHold, bool worldHoldCasts)
        => _diagnostics.SetCastSettleHoldOnly(castSettleHold && !worldHoldCasts);

    internal void NotifyCastCancelled(CastCancelReason reason, uint actionId, ulong targetObjectId, long nowMs,
        in CombatFrame frame, IRotationCallbackHost? rotation, bool deliver)
    {
        _diagnostics.NoteCastCancel(reason, actionId, targetObjectId, nowMs);
        _manualEngine.ObserveCastCancelled(reason, actionId, nowMs, _openerRuntime);
        _settleAtMs = frame.Header.SampledAtMs;
        _settleRotation = rotation;
        _settleFrame = frame;
        _settleDeliver = deliver;
        _settleHoldCasts = false;
        _attempts.CancelSubmittedForCast(actionId, targetObjectId, _onAttemptTransition, _settleAtMs);
        _openerRuntime.ObserveAttempts(_attempts.Attempts, nowMs);
    }

    internal bool CancelSubmittedAttempt(AttemptId id, in CombatFrame frame, IRotationCallbackHost? rotation, bool deliver, long nowMs)
    {
        _settleAtMs = nowMs;
        _settleRotation = rotation;
        _settleFrame = frame;
        _settleDeliver = deliver;
        _settleHoldCasts = false;
        var cancelled = _attempts.CancelAttempt(id, nowMs, _onAttemptTransition);
        if (cancelled)
            _openerRuntime.ObserveAttempts(_attempts.Attempts, nowMs);
        return cancelled;
    }

    internal (AttemptId Id, bool IsHostileTarget)? FindSubmittedCast(uint actionId, ulong targetId)
        => _attempts.FindSubmittedCast(_epoch, actionId, targetId);

    internal ulong FindSubmittedCastTarget(uint actionId)
        => _attempts.FindSubmittedCastTarget(_epoch, actionId);

    internal bool IsActiveHostRaiseCast(uint actionId, ulong targetId)
        => _attempts.HasSubmittedHostRaiseCast(_epoch, actionId, targetId);

    internal bool IsAttemptSubmitted(AttemptId id)
    {
        var attempts = _attempts.Attempts;
        for (var i = 0; i < attempts.Count; i++)
            if (attempts[i].Id == id)
                return attempts[i].State == ActionAttemptState.Submitted;
        return false;
    }

    private void RetireMissedOgcd(in ActionAttempt replacement, in CombatFrame frame, IRotationCallbackHost? rotation)
    {
        // 单充能长冷却技能跨周期仍就绪时，旧请求可能没有发出。
        // 有本地发送记录或技能支持多充能时，仍按提交顺序确认。
        if (replacement.ActionKind != ActionKind.Ogcd || replacement.Lane != ActionLane.Ogcd
            || replacement.ConfirmPolicy != ConfirmPolicy.AwaitServer || replacement.ExpectedCastTimeMs > 0
            || replacement.TargetObjectId is null
            || FrameQuery.Action(frame, replacement.ActionKey) is not
                { MaximumCharges: 1, CooldownDurationMs: > ActionAttemptWindowMs and < long.MaxValue,
                    CooldownRemainingMs: 0, IsOffCooldown: true } ready
            || ready.ResolvedId != replacement.ActualId)
            return;

        var attempts = _attempts.Attempts;
        for (var i = attempts.Count - 1; i >= 0; i--)
        {
            var prior = attempts[i];
            if (prior.State != ActionAttemptState.Submitted || !_attempts.IsResolverAttempt(i)
                || prior.Id.Epoch != replacement.Id.Epoch
                || prior.ActorId != replacement.ActorId || prior.ActualId != replacement.ActualId
                || prior.TargetObjectId != replacement.TargetObjectId || prior.ActionKind != ActionKind.Ogcd
                || prior.Lane != ActionLane.Ogcd || prior.ConfirmPolicy != ConfirmPolicy.AwaitServer
                || prior.ExpectedCastTimeMs > 0 || prior.IsLocallyDispatched || prior.GcdCycle >= replacement.GcdCycle
                || replacement.SubmittedAtMs - prior.SubmittedAtMs < ServerAckBarrierMaxMs)
                continue;

            CancelSubmittedAttempt(prior.Id, in frame, rotation, true, replacement.SubmittedAtMs);
        }
    }

    internal bool IsEffectivelyAnimationLocked(in ExecutionHostState state)
        => EffectiveAnimationLockMs(in state) > 0f;

    internal bool TryQueueManualAction(ManualActionPress press) => _manualActions.TryEnqueue(press);

    internal void ResetManualActions() => _manualActions.Reset();

    public ExecutionWindow CalculateWindow(ExecutionHostState state, bool pullWindowOpen = false, long? observedAnimationLockMs = null, bool countdownActive = false)
    {
        var effectiveAnimationLockMs = EffectiveAnimationLockMs(in state);
        // 复唱、动画锁与咏唱全部归零后，排队 GCD 才真正具备立刻触发条件；仍在动画锁或咏唱中不能提前判定排队丢失。
        var gcdExecutable = state.GcdRemainingMs <= 0 && effectiveAnimationLockMs <= 0 && !state.IsCasting;
        var (confirmedWeaves, submittedGcd, submittedOgcd) = _attempts.Summarize(_epoch, state.GcdCycle, state.NowMs, gcdExecutable);
        // 无 GCD 周期或倒计时期间按策略上限放开；读不到 GCD 时 remaining 为 600 哨兵值，不放行。
        var policyMaximum = Math.Min(state.MaxWeaves, state.AllowTripleWeave ? 3 : 2);
        var noGcdCycle = state.GcdRemainingMs <= 0 && (state.GcdDurationMs <= 0 || countdownActive);
        // GCD 已就绪但周期仍在跑（remaining == 0）时 weavesThatFit 为 0，关闭 oGCD lane 防止推迟下个 GCD；
        // 最后一插需预留自身锁 + 延迟 + 安全余量。
        var weavesThatFit = state.ActionsSuppressed ? 0 : noGcdCycle ? policyMaximum
            : state.WeaveLockBudgetMs <= 0 ? 0
            : Math.Max(0, (int)((state.GcdRemainingMs - effectiveAnimationLockMs - state.LatencyMs - state.SafetyMarginMs) / state.WeaveLockBudgetMs));
        var usedWeaves = confirmedWeaves + submittedOgcd;
        // RemainingWeaveCapacity 供提交门使用，AllowedWeaves 为本周期总容量；已预约 GCD 时先按 0 计算。
        var remainingWeaves = submittedGcd
            ? 0
            : Math.Min(Math.Max(0, policyMaximum - usedWeaves), weavesThatFit);
        var allowedWeaves = usedWeaves + remainingWeaves;
        // 关闸绑定活跃起手的 HoldGcdCycle 步骤，在 GCD 进入排队窗口或周期翻页或起手结束时自动释放。
        var closed = state.GcdRemainingMs > ActionQueueWindowMs && _openerRuntime.IsCycleClosed(state.GcdCycle);
        var serverAckPending = IsServerActionEffectAvailable
            && _attempts.HasPendingServerAck(_epoch, state.NowMs, ServerAckBarrierMaxMs);
        var canGcd = !_stopped && !state.ActionsSuppressed && !closed && !state.IsCasting && !submittedGcd && !serverAckPending && state.GcdRemainingMs <= ActionQueueWindowMs;
        // 在途 oGCD 通过 usedWeaves 扣减容量，不因单发未确认动作阻塞整个 oGCD 通道（服务器回包栅栏启用时除外）。
        var ogcdQueueOpen = !_stopped && !state.ActionsSuppressed && !closed && !state.IsCasting && effectiveAnimationLockMs <= 0;
        var canOgcd = ogcdQueueOpen && !serverAckPending && remainingWeaves > 0;
        // 后半段相位：GCD 后半段开始（如 2.5s GCD 在剩 (2.5-0.5)/2 = 1.0s 时开启）。
        var secondHalfOpen = state.GcdDurationMs > 0
            && state.GcdRemainingMs >= 0
            && state.GcdRemainingMs <= (state.GcdDurationMs - state.GcdAnimLockEstimateMs) / 2f;
        return LastWindow = new(
            state.GcdCycle,
            (long)state.GcdDurationMs,
            (long)state.GcdRemainingMs,
            (long)ActionQueueWindowMs,
            (long)effectiveAnimationLockMs,
            (long)state.LatencyMs,
            (long)state.SafetyMarginMs,
            (long)state.WeaveLockBudgetMs,
            weavesThatFit,
            allowedWeaves,
            confirmedWeaves,
            submittedOgcd,
            submittedOgcd + (submittedGcd ? 1 : 0),
            Math.Max(0, remainingWeaves),
            canGcd,
            ogcdQueueOpen,
            canOgcd,
            secondHalfOpen,
            closed)
        {
            PullWindowOpen = pullWindowOpen,
            ServerAckPending = serverAckPending,
            ObservedAnimationLockMs = observedAnimationLockMs ?? (long)state.AnimationLockMs
        };
    }

    // ─────────────────────────── 帧管线 ───────────────────────────
    //
    // ExecuteFrame 每帧一次：结算 → 窗口 → 生命周期 → 意图选择 → 提交。
    //
    //   1. 结算（Settle）：上一帧提交的 attempt 在帧头得出结果——服务器确认/拒绝/超时。
    //      结算先于决策：被拒动作释放的队列当帧就能被决策管线重新使用（本帧内再决策一次）。
    //   2. 窗口（CalculateWindow）：GCD/插槽可用性从真实 GCD 时间轴推导。
    //   3. 生命周期（RunLifecycle）：plan 初始化/边界 + OnUpdate。
    //   4. 意图选择（SelectIntent），优先级从高到低：
    //        Forced 请求（可打断 Plan，外部强制下一个指定技能）
    //        → 手动热栏技能
    //        → 宿主 Utility（冲刺）
    //        → 自动死刑和AoE减伤（GCD 转动时使用常规能力技插槽）
    //        → 框架共通技能（例如内丹）
    //        → 副本技能自动化
    //        → 激活中的 Plan（序列步骤）
    //        → High 请求（比常规 resolver 更优先的插队动作）
    //        → Resolver 链（Always → Gcd → Ogcd 队列，声明序即优先级）
    //   5. 提交（Commit → Submit）：窗口校验 → 锁定目标 → live 验证 → 游戏 request → attempt 记账。
    //      窗口未开放是正常等待（静默跳过）；提交失败按错误码终止本帧，不 fallback。
    public ContractExecutionResult ExecuteFrame(in CombatFrame inputFrame, ExecutionHostState hostState, IActionExecutionHost host, IRotationCallbackHost? rotation, bool enabled, bool paused)
    {
        // 直接调用（无外层派发作用域）时自成一次 Update；处于 P5/P10/P11 管线时复用同一次派发的作用域。
        using var updateLease = FrameworkUpdateScope.Enter();
        var updateScope = updateLease.Scope!;
        var burstDisabled = inputFrame.BurstDisabled || _settings?.BurstEnabled == false;
        var aoeDisabled = inputFrame.AoeDisabled || _settings?.AoeEnabled == false;
        var dungeonSaveBurstDisabled = inputFrame.DungeonSaveBurstDisabled || _settings?.DungeonSaveBurst == false;
        var autoPotionEnabled = _settings?.AutoPotion ?? inputFrame.AutoPotionEnabled;
        var encounter = _settings is { EffectiveDutyMode: var dutyMode }
            ? CombatRoutineService.ApplyDutyModeOverride(inputFrame.Encounter, dutyMode)
            : inputFrame.Encounter;
        var toggled = burstDisabled != inputFrame.BurstDisabled
            || aoeDisabled != inputFrame.AoeDisabled
            || dungeonSaveBurstDisabled != inputFrame.DungeonSaveBurstDisabled
            || autoPotionEnabled != inputFrame.AutoPotionEnabled
            || encounter != inputFrame.Encounter;
        var frame = toggled
            ? inputFrame with
            {
                BurstDisabled = burstDisabled,
                AoeDisabled = aoeDisabled,
                DungeonSaveBurstDisabled = dungeonSaveBurstDisabled,
                AutoPotionEnabled = autoPotionEnabled,
                Encounter = encounter,
            }
            : inputFrame;
        paused |= hostState.ActionsSuppressed;
        if (!enabled || paused || _stopped || hostState.GcdCycle != _lastGcdCycle)
        {
            _resolvers.GcdRejections.Reset();
            _lastGcdActionId = 0;
            _lastGcdCycle = hostState.GcdCycle;
        }
        LastResult = default;
        _executingUpdateSeq = updateScope.Sequence;
        _submittedThisFrame = false;
        _outlook.ResetFrameFlag();
        _diagnostics.NoteFrameStart();
        ObserveScope(in frame);
        _resolvers.GcdRejections.ObserveFrame(in frame, hostState.GcdRemainingMs > 0);
        ObservePositionalTargetSpin(in frame);
        if (_mobilitySource is not null)
        {
            if (_mobilitySource.PendingMobilityRequest is { } bridgedMobility)
                RequestMobilityActionScheduled(in bridgedMobility);
            else if (_mobilitySource.ShouldCancelPendingMobility)
                CancelScheduledMobilityAction(MobilityScheduleRequest.DefaultMechanicsSource);
        }
        _manualActions.Observe(frame, hostState.ManualActionsEnabled && enabled && !paused && !_stopped && rotation is not null);
        _countdownClock.Observe(ref frame);
        var pullWindowOpen = frame.Encounter.PullWindowOpen;
        var holdCasts = hostState.HoldCasts || hostState.ForceCancelCast;
        Settle(in frame, in hostState, rotation, enabled && !paused && !_stopped, holdCasts);
        _priority.Queue.Expire(hostState.NowMs);
        _upperLayer.ExpireAll(hostState.NowMs);
        if (enabled && !paused && !_stopped)
            _openerRuntime.ObserveFrameLifecycle(in frame, in hostState, _openerCoordinator);
        var effectiveHostState = WithEffectiveAnimationLock(in hostState);
        var countdownActive = frame.Encounter.CountdownRemainingMs is >= 0 && frame.Encounter.InCombat != true;
        LastWindow = CalculateWindow(effectiveHostState, pullWindowOpen, (long)hostState.AnimationLockMs, countdownActive);
        if (enabled && !paused && !_stopped)
            _openerRuntime.ObserveManualReceipts(in frame, LastWindow.GcdDurationMs, rotation);
        // 包侧回调统一看到补齐后的帧：发布帧 + 本帧执行窗口 + 两份历史 + 起手/手动只读快照。每帧只构造一次并只装箱一次。
        if (frame.BurstDisabled || frame.AoeDisabled)
            _priority.Queue.CancelDisabledActions(
                hostState.NowMs,
                frame.BurstDisabled,
                frame.AoeDisabled,
                cancelForcedBurst: !hostState.BurstHeldByTimeline || _settings?.BurstEnabled == false);
        var packageFrame = PackageView(in frame, holdCasts);
        LastFrame = packageFrame;
        LastHostState = hostState;
        _lastFrameMs = packageFrame.Header.SampledAtMs;
        _diagnostics.NoteFrame(packageFrame.Header.SampledAtMs);
        RunLifecycle(in packageFrame, effectiveHostState, rotation, enabled, paused);
        DeliverOpenerStateChangedIfPending(rotation, in packageFrame, enabled && !paused && !_stopped, holdCasts);
        if (_diagnostics.Enabled)
            _diagnostics.EmitOpenerTransition(_openerRuntime.Snapshot, _openerRuntime.ActiveStepId, packageFrame.Header.SampledAtMs);
        if (!enabled || paused || _stopped)
        {
            RevokeOutlookPreview(!enabled ? "Disabled" : paused ? "Paused" : "Stopped");
            ClearPendingQueuedCast();
            return LastResult;
        }

        var stopFlushHoldCasts = IsStopFlushDeferringCast(in frame, in effectiveHostState);
        float? slackToDeadlineSec = hostState.MaxCastTimeMs is { } maxMs && maxMs >= 0L ? maxMs / 1000f : null;
        var measuredMoving = IsPlayerMeasuredMoving(in frame);
        var castGate = new CastSubmissionGate(
            hostState.HoldCasts || stopFlushHoldCasts,
            hostState.MaxCastTimeMs,
            _diagnostics,
            hostState.NowMs,
            hostState.ForceCancelCast,
            slackToDeadlineSec,
            hostState.MaxStationaryMs,
            hostState.StartDelayMs,
            hostState.ExternalMaxCastTimeMs,
            measuredMoving);
        var decision = SelectIntent(in frame, in packageFrame, effectiveHostState, host, rotation, castGate);
        DeliverOpenerStateChangedIfPending(rotation, in packageFrame, true, holdCasts);
        if (!_outlook.InvokedThisFrame)
            RevokeOutlookPreview("NotDecisionPoint");
        if (decision.StopFrame || decision.Intent is not { } intent)
        {
            if (_diagnostics.Enabled)
            {
                _diagnostics.EmitOpenerTransition(_openerRuntime.Snapshot, _openerRuntime.ActiveStepId, packageFrame.Header.SampledAtMs);
                if (decision.Intent is null)
                    _diagnostics.EmitNoDecision(frame, effectiveHostState, decision.StopFrame, LastWindow, _openerRuntime.Snapshot, _priority.Session);
            }
            return LastResult;
        }
        var result = Commit(decision, intent, in packageFrame, effectiveHostState, host, rotation, castGate);
        DeliverOpenerStateChangedIfPending(rotation, in packageFrame, true, holdCasts);
        if (_diagnostics.Enabled)
            _diagnostics.EmitOpenerTransition(_openerRuntime.Snapshot, _openerRuntime.ActiveStepId, packageFrame.Header.SampledAtMs);
        return result;
    }

    private FrameDecision SelectIntent(in CombatFrame frame, in CombatFrame packageFrame, ExecutionHostState hostState,
        IActionExecutionHost host, IRotationCallbackHost? rotation, CastSubmissionGate castGate)
    {
        var pullWindowOpen = frame.Encounter.PullWindowOpen;
        var combatRelevant = CombatRelevant(frame, pullWindowOpen);
        ActionIntent? deferredOpenerIntent = null;

        if (TrySelectUpperLayerIntent(in frame, in packageFrame, hostState, host, rotation, castGate, out var upperDecision, out var holdManualGcdLane))
        {
            _manualEngine.SetHoldingGcdLane(holdManualGcdLane);
            _openerRuntime.NotePreempted(hostState.NowMs);
            return upperDecision;
        }

        _manualEngine.SetHoldingGcdLane(holdManualGcdLane);
        var downstreamWindow = holdManualGcdLane ? LastWindow with { CanSubmitGcd = false } : LastWindow;

        // 进战起手合成只读 OutlookCastPreview，使 P5/P11 停步冲刷在起手期获得完整读条前瞻。
        if (_openerRuntime.IsCombatOpeningActive
            && !_manualActions.HasPending
            && _openerRuntime.TryBuildOutlookPreview(in packageFrame, in hostState, out var openerPreview))
        {
            _outlook.PublishSynthesized(in frame, in openerPreview, _epoch);
        }

        var openerYieldingForMechanics = false;
        var openerBlocksResolver = false;
        var openerAllowsInterleave = false;
        if (_openerRuntime.IsActive && (combatRelevant || _openerRuntime.IsCountdownActive))
        {
            var openerDecision = _openerRuntime.Evaluate(
                in packageFrame,
                _callbackFrame,
                in hostState,
                in downstreamWindow,
                in castGate,
                host,
                rotation,
                _actions,
                _epoch);

            switch (openerDecision.Kind)
            {
                case OpenerStepDecisionKind.HoldGcdCycle:
                    LastWindow = CalculateWindow(hostState, pullWindowOpen, (long)LastHostState.AnimationLockMs,
                        frame.Encounter.CountdownRemainingMs is >= 0 && frame.Encounter.InCombat != true);
                    return default;

                case OpenerStepDecisionKind.InvokeCommand:
                    if (!string.IsNullOrWhiteSpace(openerDecision.CommandName)
                        && _invokeOpenerCommand is { } invokeCommand
                        && invokeCommand(openerDecision.CommandName))
                    {
                        _openerRuntime.CompleteCommandStep(hostState.NowMs);
                        return new(null, DecisionSource.Opener, null, true);
                    }
                    var isPotionCommand = string.Equals(openerDecision.CommandName, FrameworkHostCommands.Potion, StringComparison.OrdinalIgnoreCase);
                    _openerRuntime.HandleSubmissionFailure(
                        ContractErrorCode.ActionUnavailable,
                        isPotionCommand ? ActionKind.Potion : ActionKind.Ogcd,
                        hostState.NowMs);
                    if (!_openerRuntime.IsActive)
                    {
                        LastFrame = PackageView(in frame, hostState.HoldCasts || hostState.ForceCancelCast);
                    }
                    else
                    {
                        openerBlocksResolver = true;
                    }
                    break;

                case OpenerStepDecisionKind.SubmitIntent:
                    var openerIntent = openerDecision.Intent;
                    if (!ExecutionWindowGates.Allows(openerIntent, downstreamWindow, openerStep: true))
                    {
                        _diagnostics.NoteOpenerWindowBlock(_openerRuntime.ActiveOpenerId ?? string.Empty, openerDecision.StepId ?? string.Empty,
                            openerIntent.ActionKey.Value, packageFrame.Header.SampledAtMs);
                        if (_diagnostics.ShouldLogPlanWindowBlock(packageFrame.Header.SampledAtMs))
                        {
                            CoreLogger.Warning($"ACR opener window-blocked: action={openerIntent.ActionKey.Value} lane={openerIntent.Lane} weave={openerIntent.Weave} "
                                + $"closed={LastWindow.ClosedForCycle} ogcdOpen={LastWindow.OgcdQueueOpen} canGcd={LastWindow.CanSubmitGcd} "
                                + $"weaves={LastWindow.ConfirmedWeaveCount}+{LastWindow.SubmittedWeaveReservations}/{LastWindow.AllowedWeaves} secondHalf={LastWindow.SecondHalfOpen}");
                        }
                        // 起手窗口受阻时仍放行 High 优先级热键，不直接 return default 饿死 High 热键。
                        openerBlocksResolver = openerIntent.Lane == ActionLane.Gcd || !downstreamWindow.CanSubmitGcd;
                    }
                    else if (!openerDecision.IsCountdownStep && ShouldLetGcdGoFirst(openerIntent))
                    {
                        deferredOpenerIntent = openerIntent;
                    }
                    else
                    {
                        return new(openerIntent, DecisionSource.Opener, null, false);
                    }
                    break;

                case OpenerStepDecisionKind.Wait:
                    _diagnostics.NoteOpenerWait(_openerRuntime.ActiveOpenerId ?? string.Empty, openerDecision.StepId ?? string.Empty,
                        packageFrame.Header.SampledAtMs);
                    openerBlocksResolver = true;
                    break;

                case OpenerStepDecisionKind.YieldToCandidateResolver:
                    openerYieldingForMechanics = true;
                    // 刷新包侧帧视图与 LastFrame，使常规 Resolver 与调用方本帧立即观测到 CombatFrame.Opener.IsYieldingForMechanics == true。
                    LastFrame = PackageView(in frame, hostState.HoldCasts || hostState.ForceCancelCast);
                    break;

                case OpenerStepDecisionKind.InterleaveToResolver:
                    openerAllowsInterleave = true;
                    break;

                case OpenerStepDecisionKind.HandedBackToResolver:
                    // 当帧零空档交还常规循环：同步刷新帧快照与 LastFrame 供本帧 Resolver 与调用方读取。
                    LastFrame = PackageView(in frame, hostState.HoldCasts || hostState.ForceCancelCast);
                    break;
            }
        }

        // High：在起手等待/窗口受阻时同样放行，不被起手饿死超时。
        var high = _priority.Queue.Select(PriorityClass.High, downstreamWindow, _callbackFrame, castGate, host, hostState.NowMs, _actions);
        if (high is not null)
        {
            _openerRuntime.NotePreempted(hostState.NowMs);
            return new(high.Intent, DecisionSource.HighRequest, high, false);
        }

        if (openerBlocksResolver)
        {
            if (deferredOpenerIntent is { } pendingOpener)
                return new(pendingOpener, DecisionSource.Opener, null, false);
            // 进战起手等待期间仍放行非冲突自动真北与空闲位移（除非本周期已 HoldGcdCycle 关闸）。
            if (_openerRuntime.IsCombatOpeningActive && !LastWindow.ClosedForCycle)
            {
                if (TryAfterRotationTrueNorth(in packageFrame, in hostState, rotation, out var openerTrueNorth))
                    return openerTrueNorth;
                if (_upperLayer.PendingMobility is { RequiresFreeWeave: true, IsSurvivalMandatory: false } openerMobility
                    && frame.Encounter.InCombat == true
                    && _upperLayer.CanFitMobilityWeave(in packageFrame, in hostState, LastWindow, in openerMobility, (long)ActionQueueWindowMs)
                    && _upperLayer.TrySelectScheduledMobilityAction(in frame, in hostState, LastWindow, out var openerFreeWeave))
                    return openerFreeWeave;
            }
            return default;
        }

        if (_openerRuntime.IsCombatOpeningActive
            && deferredOpenerIntent is null
            && !LastWindow.ClosedForCycle
            && _frameworkActionDecision is { } deferredFramework)
        {
            var allowOgcd = ExecutionWindowGates.AllowsFrameworkOgcd(LastWindow, hostState);
            if (deferredFramework.SelectDeferredUtility(packageFrame, allowOgcd) is { } deferredAction
                && !castGate.Blocks(deferredAction.Intent.Kind, deferredAction.CastTimeMs, deferredAction.Intent.ActionKey, deferredAction.ActionId)
                && PrepareFrameworkAction(frame, deferredAction) is { Intent: not null } preparedDeferred)
                return preparedDeferred;
        }

        var playable = frame.Encounter.InCombat != false || FrameQuery.IsCurrentTargetInCombat(frame) || pullWindowOpen;
        var countdownRunning = frame.Encounter.CountdownRemainingMs is >= 0 && !playable;
        var outOfCombat = !playable && !countdownRunning;
        if (rotation is null)
        {
            if (!countdownRunning && !_openerRuntime.IsActive
                && TrySelectDeferredHardcastRaise(in frame, in packageFrame, in hostState, castGate, out var deferredWithoutAcr))
                return deferredWithoutAcr;
            return TryAfterRotationDuty(in packageFrame, in hostState, castGate, out var afterRotationWithoutAcr)
                ? afterRotationWithoutAcr : default;
        }
        // 倒计时阶段由 OpenerRuntime.CountdownModule 统一驱动；不走旧 prePullOnly Resolver 路径。
        if (countdownRunning)
            return deferredOpenerIntent is { } pendingCountdown
                ? new(pendingCountdown, DecisionSource.Opener, null, false)
                : default;
        if (outOfCombat && _openerRuntime.IsActive)
            return default;

        var candidatePathAllowed = !outOfCombat
            && (!_openerRuntime.IsActive || openerYieldingForMechanics || openerAllowsInterleave);
        if (candidatePathAllowed)
            ObserveOutlook(in frame, in packageFrame, rotation);
        var allowProactiveAttack = _settings?.ProactiveAttackEnabled == true
            && !_countdownClock.SuppressProactiveAttackAfterCancel
            && frame.Encounter.CountdownState != CountdownLifecycleState.Cancelled;
        var resolution = _resolvers.Resolve(
            rotation,
            _callbackFrame,
            _epoch,
            downstreamWindow,
            in packageFrame,
            in hostState,
            host,
            allowCandidatePath: candidatePathAllowed,
            outOfCombat: outOfCombat,
            allowProactiveAttack: allowProactiveAttack,
            castGate: castGate);
        if (resolution.StopFrame)
        {
            if (resolution.EngageEvidence is { IsValid: true } engageEvidence)
                PublishCandidateEngageNeed(in packageFrame, host, engageEvidence);
            return new(null, DecisionSource.None, null, true);
        }
        if (resolution.Intent is { } resolvedIntent)
        {
            if (deferredOpenerIntent is { } deferredOpener && resolvedIntent.Lane != ActionLane.Gcd)
                return new(deferredOpener, DecisionSource.Opener, null, false);
            if (!countdownRunning
                && !_openerRuntime.IsActive
                && FrameworkRaiseDecision.IsHealerPlayer(packageFrame.Player)
                && IsHealerOffensiveIntent(rotation, in packageFrame, in resolvedIntent, in hostState)
                && TrySelectDeferredHardcastRaise(in frame, in packageFrame, in hostState, castGate, out var deferredRaise,
                    suppressRaise: rotation.HasDeclaredSetting("auto-raise")))
                return deferredRaise;
            if (!outOfCombat
                && !countdownRunning
                && resolvedIntent.Lane == ActionLane.Ogcd
                && TryPlannerDirectedTrueNorthBeforeOgcd(in packageFrame, in hostState, rotation, in resolvedIntent, out var plannerTrueNorth))
                return plannerTrueNorth;
            return new(resolvedIntent, outOfCombat ? DecisionSource.Pull : DecisionSource.Resolver, null, false,
                Candidate: resolution.Candidate);
        }
        if (deferredOpenerIntent is { } deferred)
            return new(deferred, DecisionSource.Opener, null, false);

        if (!countdownRunning && !_openerRuntime.IsActive
            && TrySelectDeferredHardcastRaise(in frame, in packageFrame, in hostState, castGate, out var idleDeferredRaise,
                suppressRaise: rotation.HasDeclaredSetting("auto-raise")))
            return idleDeferredRaise;

        if (TryAfterRotationTrueNorth(in packageFrame, in hostState, rotation, out var afterRotationTrueNorth))
            return afterRotationTrueNorth;

        if (!countdownRunning
            && !_openerRuntime.IsActive
            && !LastWindow.ClosedForCycle
            && _frameworkActionDecision is { } afterRotationFramework
            && HostActionDisruptionGuard.ShouldDeferNonUrgentUtility(in packageFrame, LastWindow))
        {
            var allowOgcd = ExecutionWindowGates.AllowsFrameworkOgcd(LastWindow, hostState);
            if (afterRotationFramework.SelectDeferredUtility(packageFrame, allowOgcd) is { } deferredUtility
                && !castGate.Blocks(deferredUtility.Intent.Kind, deferredUtility.CastTimeMs, deferredUtility.Intent.ActionKey, deferredUtility.ActionId)
                && PrepareFrameworkAction(frame, deferredUtility) is { Intent: not null } preparedUtility)
                return preparedUtility;
        }

        if (TryAfterRotationDuty(in packageFrame, in hostState, castGate, out var afterRotation))
            return afterRotation;

        if (_upperLayer.PendingMobility is { RequiresFreeWeave: true, IsSurvivalMandatory: false } mobility
            && !_openerRuntime.IsCountdownActive
            && !LastWindow.ClosedForCycle
            && frame.Encounter.InCombat == true
            && _upperLayer.CanFitMobilityWeave(in packageFrame, in hostState, LastWindow, in mobility, (long)ActionQueueWindowMs)
            && _upperLayer.TrySelectScheduledMobilityAction(in frame, in hostState, LastWindow, out var freeWeave))
            return freeWeave;

        return default;
    }

    private void ObserveOutlook(in CombatFrame frame, in CombatFrame packageFrame, IRotationCallbackHost rotation)
        => _outlook.Observe(in frame, in packageFrame, rotation, _callbackFrame, _epoch, _manualActions.HasPending);

    private void RevokeOutlookPreview(string reason)
        => _outlook.Revoke(reason);

    private void PublishCandidateEngageNeed(in CombatFrame frame, IActionExecutionHost host, CandidateEngageEvidence evidence)
        => ActionSubmissionPipeline.PublishCandidateEngageNeed(in frame, host, _diagnostics, evidence);

    private bool TryPlannerDirectedTrueNorthBeforeOgcd(in CombatFrame packageFrame, in ExecutionHostState hostState,
        IRotationCallbackHost? rotation, in ActionIntent resolvedOgcd, out FrameDecision decision)
    {
        decision = default;
        if (rotation is null || rotation.ManagesAutoTrueNorth || _openerRuntime.IsCountdownActive || LastWindow.ClosedForCycle || _frameworkActionDecision is null)
            return false;

        if (!LastWindow.CanSubmitOgcd || !ExecutionWindowGates.AllowsFrameworkOgcd(LastWindow, hostState))
            return false;

        var posFeedback = packageFrame.WorldHints.MeleePositional;
        if (!posFeedback.IsAvailable
            || posFeedback.TrueNorthDirective is not (TrueNorthDirectiveMode.EarlyWeaveNow or TrueNorthDirectiveMode.WeaveNow))
        {
            return false;
        }

        if (FrameQuery.Action(packageFrame, resolvedOgcd.ActionKey)?.CanonicalId == JobActionPositional.TrueNorthActionId)
            return false;

        var gcdRemMs = Math.Max(0L, packageFrame.ExecutionWindow.GcdRemainingMs ?? 0L);
        if (!ShouldAllowAfterRotationTrueNorth(
                in posFeedback,
                normalAllowed: true,
                emergencyAllowed: false,
                gcdRemMs,
                out var allowEarlyWeave,
                out var trustPlannerDirective,
                out var feedbackSideOverride))
        {
            return false;
        }

        var effectiveAcrSide = feedbackSideOverride ?? rotation.TryReadDesiredPositional();
        var desiredPositional = MeleePositionalAdvisor.Evaluate(
            in packageFrame,
            resolvedGcdActionId: 0,
            acrForecastPositional: effectiveAcrSide);
        if (_frameworkActionDecision.SelectTrueNorth(
                in packageFrame,
                desiredPositional,
                _hasSubmittedAction,
                emergencyWindow: false,
                allowEarlyWeave: allowEarlyWeave,
                trustPlannerDirective: trustPlannerDirective) is not { } choice)
            return false;

        decision = PrepareFrameworkAction(in packageFrame, choice);
        return decision.Intent is not null;
    }

    private bool TryAfterRotationTrueNorth(in CombatFrame packageFrame, in ExecutionHostState hostState,
        IRotationCallbackHost? rotation, out FrameDecision decision)
    {
        decision = default;
        if (rotation is null || _openerRuntime.IsCountdownActive || LastWindow.ClosedForCycle || _frameworkActionDecision is null)
            return false;

        var normalAllowed = !rotation.ManagesAutoTrueNorth
            && LastWindow.CanSubmitOgcd
            && ExecutionWindowGates.AllowsFrameworkOgcd(LastWindow, hostState);
        var emergencyAllowed = !LastWindow.CanSubmitOgcd
            && ExecutionWindowGates.AllowsEmergencyTrueNorth(LastWindow, hostState)
            && JobActionPositional.AllowsEmergencyTrueNorthClip(packageFrame.Player.JobId);
        if (!normalAllowed && !emergencyAllowed)
            return false;

        var posFeedback = packageFrame.WorldHints.MeleePositional;
        var gcdRemMs = Math.Max(0L, packageFrame.ExecutionWindow.GcdRemainingMs ?? 0L);
        var hadRecentUnpredictedBossSpin = _lastTnTargetId != 0UL
            && packageFrame.CurrentTarget.ObjectId == _lastTnTargetId
            && _lastTnTargetSpinMs != long.MinValue
            && hostState.NowMs >= _lastTnTargetSpinMs
            && (hostState.NowMs - _lastTnTargetSpinMs) <= UnpredictedBossSpinWindowMs;
        if (!ShouldAllowAfterRotationTrueNorth(
                in posFeedback,
                normalAllowed,
                emergencyAllowed,
                gcdRemMs,
                out var allowEarlyWeave,
                out var trustPlannerDirective,
                out var feedbackSideOverride,
                rotationManagesAutoTrueNorth: rotation.ManagesAutoTrueNorth,
                hadRecentUnpredictedBossSpin: hadRecentUnpredictedBossSpin))
        {
            return false;
        }

        // 必须传 resolvedGcdActionId: 0，避免拿上一发已打出的 GCD 误判下一发身位；
        // Step[0] 为非身位但规划器已对 Step[1] 下发 EarlyWeaveNow 时，通过 trustPlannerDirective 信任规划器指令执行穿插。
        var effectiveAcrSide = feedbackSideOverride ?? rotation.TryReadDesiredPositional();
        var desiredPositional = MeleePositionalAdvisor.Evaluate(
            in packageFrame,
            resolvedGcdActionId: 0,
            acrForecastPositional: effectiveAcrSide);
        if (_frameworkActionDecision.SelectTrueNorth(
                in packageFrame,
                desiredPositional,
                _hasSubmittedAction,
                emergencyWindow: emergencyAllowed,
                allowEarlyWeave: allowEarlyWeave,
                trustPlannerDirective: trustPlannerDirective) is not { } choice)
            return false;

        decision = PrepareFrameworkAction(in packageFrame, choice);
        return decision.Intent is not null;
    }

    /// <summary>
    /// 校验宿主后置自动真北门控：
    /// 1) 无论常规还是紧急窗，绝不绕过 <see cref="MeleePositionalFeedback.CanReorderSafely"/>；
    /// 2) 仅当步行到达确实失败时允许紧急窗覆写 <see cref="TrueNorthDirectiveMode.HoldMechanicsWillArrive"/>；
    /// 3) 当规划器下发 <see cref="TrueNorthDirectiveMode.EarlyWeaveNow"/>（仅常规窗）或 <see cref="TrueNorthDirectiveMode.WeaveNow"/> 时置位 <paramref name="trustPlannerDirective"/>，
    ///    确保 <c>Step[0]=None → Step[1]=Positional</c> 且前瞻无安全备选时宿主侧仍能完整闭环开出真北，同时禁止非身位 <c>Step[0]</c> 触发紧急卡 GCD。
    /// </summary>
    internal static bool ShouldAllowAfterRotationTrueNorth(
        in MeleePositionalFeedback posFeedback,
        bool normalAllowed,
        bool emergencyAllowed,
        long gcdRemainingMs,
        out bool allowEarlyWeave,
        out bool trustPlannerDirective,
        out byte? feedbackSideOverride,
        bool rotationManagesAutoTrueNorth = false,
        bool hadRecentUnpredictedBossSpin = false)
    {
        allowEarlyWeave = false;
        trustPlannerDirective = false;
        feedbackSideOverride = null;
        if (!posFeedback.IsAvailable)
            return true;

        var directive = posFeedback.TrueNorthDirective;
        if (directive is TrueNorthDirectiveMode.SuppressDowntimeOrOmni or TrueNorthDirectiveMode.HoldReservedForUpcomingLock)
            return false;
        if (posFeedback.CanReorderSafely)
            return false;

        var walkWillClearlyArrive = posFeedback.TimeToReachRequiredMs >= 0
            && posFeedback.TimeToReachRequiredMs + 150L < gcdRemainingMs;
        if (directive == TrueNorthDirectiveMode.HoldMechanicsWillArrive)
        {
            var walkTrulyFailed = emergencyAllowed && !walkWillClearlyArrive;
            if (!walkTrulyFailed)
                return false;
        }

        // 托管自动真北的 ACR（如武士）在机制身位反馈可用时，禁止宿主紧急卡 GCD 劫持规划器决策（例如步行 18ms 即到位却被提前卡 GCD 抢交真北）；
        // 仅允许在未预见的 Boss 突然甩头（>=30°, 400ms 内）或规划器已明确判定无法步行到位（WeaveNow / 步行失败）时兜底抢救。
        if (emergencyAllowed)
        {
            if (rotationManagesAutoTrueNorth)
            {
                var allowManagedEmergency = directive switch
                {
                    TrueNorthDirectiveMode.WeaveNow => !walkWillClearlyArrive || hadRecentUnpredictedBossSpin,
                    TrueNorthDirectiveMode.HoldMechanicsWillArrive => !walkWillClearlyArrive,
                    _ => hadRecentUnpredictedBossSpin && !walkWillClearlyArrive
                };
                if (!allowManagedEmergency)
                    return false;
            }
            else if (walkWillClearlyArrive && !hadRecentUnpredictedBossSpin && directive != TrueNorthDirectiveMode.WeaveNow)
            {
                return false;
            }
        }

        var hasPrimarySide = JobActionPositional.IsPositionalSide(posFeedback.EffectiveDesiredSide);
        if (directive == TrueNorthDirectiveMode.EarlyWeaveNow && !hasPrimarySide && !normalAllowed)
            return false;

        if (directive == TrueNorthDirectiveMode.EarlyWeaveNow && normalAllowed)
        {
            allowEarlyWeave = true;
            trustPlannerDirective = true;
        }
        else if (directive == TrueNorthDirectiveMode.WeaveNow)
        {
            trustPlannerDirective = true;
        }

        if (hasPrimarySide)
            feedbackSideOverride = posFeedback.EffectiveDesiredSide;
        else if (allowEarlyWeave && JobActionPositional.IsPositionalSide(posFeedback.HorizonRecommendedSide))
            feedbackSideOverride = posFeedback.HorizonRecommendedSide;

        return true;
    }

    private void ObservePositionalTargetSpin(in CombatFrame frame)
    {
        if (frame.CurrentTarget.ObjectId is not (> 0UL and var targetId)
            || !FrameQuery.TryFindEntity(in frame, targetId, out var target)
            || target.FacingRadians is not { } facing
            || !float.IsFinite(facing))
        {
            _lastTnTargetId = 0UL;
            _lastTnTargetSpinMs = long.MinValue;
            return;
        }

        if (_lastTnTargetId != targetId)
        {
            _lastTnTargetId = targetId;
            _lastTnTargetFacingRad = facing;
            _lastTnTargetSpinMs = long.MinValue;
            return;
        }

        var delta = facing - _lastTnTargetFacingRad;
        while (delta > MathF.PI) delta -= 2f * MathF.PI;
        while (delta < -MathF.PI) delta += 2f * MathF.PI;
        if (MathF.Abs(delta) >= UnpredictedBossSpinThresholdRad)
            _lastTnTargetSpinMs = frame.Header.SampledAtMs;
        _lastTnTargetFacingRad = facing;
    }

    private bool TryAfterRotationDuty(in CombatFrame packageFrame, in ExecutionHostState hostState,
        CastSubmissionGate castGate, out FrameDecision decision)
    {
        decision = default;
        if (_openerRuntime.IsActive || _dutyActions is not { } dutyAfterRotation
            || LastWindow.ClosedForCycle
            || (packageFrame.Encounter.CountdownRemainingMs is > 0 && packageFrame.Encounter.InCombat != true)
            || dutyAfterRotation.SelectAfterRotation(packageFrame,
                ExecutionWindowGates.AllowsFrameworkOgcd(LastWindow, hostState),
                _hasSubmittedAction, castGate) is not { } afterRotation)
            return false;
        decision = DutyDecision(afterRotation);
        return true;
    }

    private static bool AcrDeclaresSwiftcast(IRotationCallbackHost? rotation)
    {
        var entries = rotation?.ActionCatalog.Entries;
        if (entries is null)
            return false;
        for (var index = 0; index < entries.Count; index++)
            if (entries[index].CanonicalId == 7561)
                return true;
        return false;
    }

    private bool TrySelectUpperLayerIntent(in CombatFrame frame, in CombatFrame packageFrame, ExecutionHostState hostState,
        IActionExecutionHost host, IRotationCallbackHost? rotation, CastSubmissionGate castGate, out FrameDecision decision,
        out bool holdManualGcdLane)
        => _upperLayer.TrySelectUpperLayerIntent(
            in frame, in packageFrame, in hostState, LastWindow, host, rotation, _callbackFrame, castGate,
            _manualActions, _keyResolver, _frameworkActionDecision, _dutyActions, _mitigation, _damageForecast, _settings,
            _hasSubmittedAction, _stopped, _epoch, _openerRuntime.IsActive, _acrDeclaresSwiftcast,
            (long)ActionQueueWindowMs, _interruptOpener, out decision, out holdManualGcdLane);

    private bool TrySelectDeferredHardcastRaise(in CombatFrame frame, in CombatFrame packageFrame,
        in ExecutionHostState hostState, CastSubmissionGate castGate, out FrameDecision decision,
        bool suppressRaise = false)
        => _upperLayer.TrySelectDeferredHardcastRaise(
            in frame, in packageFrame, in hostState, LastWindow, _frameworkActionDecision,
            _acrDeclaresSwiftcast, castGate, _outlook, out decision, suppressRaise);

    internal static bool IsHealerOffensiveIntent(IRotationCallbackHost? rotation, in CombatFrame frame,
        in ActionIntent intent, in ExecutionHostState hostState)
        => UpperLayerArbitrator.IsHealerOffensiveIntent(rotation, in frame, in intent, in hostState);

    private static FrameDecision DutyDecision(DutyActionChoice action, IncomingMitigation? damage = null)
        => UpperLayerArbitrator.DutyDecision(action, damage);

    private FrameDecision PrepareFrameworkAction(in CombatFrame frame, in FrameworkActionChoice action)
        => _upperLayer.PrepareFrameworkAction(in frame, in action);

    // 这一步该不该给 GCD 让位：它是 oGCD、"有位置就插"，而本帧 GCD 已经能交出去（进排队窗口且本周期还没提交过）。
    // 条件是 `CanSubmitGcd`——它已经把"本周期已提交过 GCD"和"还没进排队窗口"两件事都算进去了。
    private bool ShouldLetGcdGoFirst(ActionIntent intent)
        => intent.Lane != ActionLane.Gcd
            && intent.Weave == WeaveTiming.Asap
            && LastWindow.CanSubmitGcd;

    // 提交与提交后反馈：优先级请求记账 → plan 推进/失败 → fire-and-forget 当帧确认。
    private ContractExecutionResult Commit(FrameDecision decision, ActionIntent intent, in CombatFrame packageFrame, ExecutionHostState hostState,
        IActionExecutionHost host, IRotationCallbackHost? rotation, CastSubmissionGate castGate)
    {
        // 有人做出了决策：no-decision 的那个"已经持续多久"从这里重新起算。
        _diagnostics.NoteCommitSuccess();
        if (decision.PrioritySource is { } priority)
            _priority.Queue.RecordSelected(priority, hostState.NowMs);
        LastResult = Submit(intent, in packageFrame, hostState, host, rotation, decision, castGate, out var castDeferred, out var submittedActionId);
        if (!castDeferred)
            // 请求受理（排队冻结建立）或提交失败（拒绝/不可用）后，旧纯预告不再代表下一发读条；下一有效决策重新前瞻。
            RevokeOutlookPreview(LastResult.Succeeded ? "Accepted" : "Rejected");
        if (castDeferred)
            return LastResult;
        if (LastResult.Succeeded)
        {
            ActionSubmissionPipeline.NotifyCommittedAction(_onActionCommitted, decision, intent, submittedActionId, hostState.NowMs);
            if (LastResult.AttemptId is { } manualAttempt
                && (decision.Source == DecisionSource.ManualAction || decision.PrioritySource?.IsCustomHotkey == true))
                _manualEngine.ObserveSubmitted(manualAttempt, intent.Lane, _openerRuntime);
            if (decision.Source == DecisionSource.ManualAction)
                _manualActions.NoteSubmitted(decision.ManualBaseActionId, submittedActionId, hostState.NowMs);
        }
        if (decision.Mitigation is { } mitigation)
            _mitigation?.Record(mitigation.Request, LastResult.AttemptId, hostState.NowMs, decision.MitigationPreparation);
        if (decision.Source == DecisionSource.FrameworkAction && !LastResult.Succeeded)
            _frameworkActionDecision?.NoteFailure(intent.ActionKey, hostState.NowMs);
        if (decision.Source == DecisionSource.DutyAction && !LastResult.Succeeded && decision.FrozenAction is { } dutyAction)
            _dutyActions?.NoteFailure(dutyAction.ActualId, hostState.NowMs);
        if (decision.PrioritySource is { } source)
        {
            if (LastResult.Succeeded)
            {
                _priority.Queue.BindAttempt(LastResult.AttemptId!.Value, source.Id);
                _priority.Queue.RecordSubmitted(source, hostState.NowMs);
                _priority.Queue.Remove(source.Id);
            }
            else
                _priority.Queue.Terminal(source.Id, PriorityRequestHistoryState.ValidationBlocked, LastResult.ErrorCode, hostState.NowMs);
        }
        _upperLayer.OnSubmitted(decision.Source, LastResult, submittedActionId, hostState.NowMs);
        if (decision.Source == DecisionSource.Opener)
        {
            if (!LastResult.Succeeded)
                _openerRuntime.HandleSubmissionFailure(LastResult.ErrorCode, intent.Kind, hostState.NowMs);
            else
                _openerRuntime.BindSubmittedAttempt(LastResult.AttemptId!.Value, hostState.NowMs);
        }
        if (!LastResult.Succeeded && rotation is not null)
            rotation.OnSubmissionFailed(intent.ActionKey, LastResult.ErrorCode, packageFrame);
        if (LastResult.Succeeded && intent.ConfirmPolicy == ConfirmPolicy.FireAndForget)
        {
            _settleAtMs = hostState.NowMs;
            _attempts.ConfirmNow(LastResult.AttemptId!.Value, _onAttemptTransition, hostState.NowMs);
            _openerRuntime.ObserveAttempts(_attempts.Attempts, hostState.NowMs);
        }
        return LastResult;
    }

    private ContractExecutionResult Submit(ActionIntent intent, in CombatFrame frame, ExecutionHostState state, IActionExecutionHost host,
        IRotationCallbackHost? rotation, FrameDecision decision, CastSubmissionGate castGate, out bool castDeferred, out uint submittedActionId)
    {
        castDeferred = false;
        submittedActionId = 0;
        if (_executingUpdateSeq != (FrameworkUpdateScope.Current?.Sequence ?? 0) || _submittedThisFrame)
            return Fail(ContractErrorCode.WindowUnavailable, intent);
        var manual = decision.Source == DecisionSource.ManualAction || decision.PrioritySource?.IsCustomHotkey == true;
        // 起手步骤显式豁免时间轴 0..5s AllowBurstWindow 禁爆发锁（仍遵守用户 BurstEnabled）。
        var allowExplicitBurst = (decision.Source == DecisionSource.ForcedRequest && state.BurstHeldByTimeline && _settings?.BurstEnabled != false)
            || (decision.Source == DecisionSource.Opener && _settings?.BurstEnabled != false);
        var toggleRejection = manual
            ? ContractErrorCode.None
            : CombatActionToggleGate.RejectionReason(frame, intent, rotation?.ActionCatalog, allowExplicitBurst: allowExplicitBurst);
        if (toggleRejection != ContractErrorCode.None)
            return Fail(toggleRejection, intent);

        var pullWindowOpen = frame.Encounter.PullWindowOpen;
        var currentWindow = CalculateWindow(state, pullWindowOpen, (long)LastHostState.AnimationLockMs,
            frame.Encounter.CountdownRemainingMs is >= 0 && frame.Encounter.InCombat != true);
        if (intent.DeadlineMs is { } deadline && state.NowMs > deadline)
            return Fail(ContractErrorCode.DeadlineExpired, intent);
        var allowed = ActionSubmissionPipeline.AllowsByDecisionSource(decision, in intent, in currentWindow, in state, _actions);
        if (!allowed)
            return Fail(ContractErrorCode.WindowUnavailable, intent);
        var frozen = decision.FrozenAction ?? decision.PrioritySource?.Frozen ?? host.Freeze(intent, frame);
        if (frozen.ErrorCode != ContractErrorCode.None || frozen.Target is null)
            return Fail(frozen.ErrorCode, intent);
        var targetCheck = ActionSubmissionPipeline.ValidateTargetAndReservedDash(
            in frame, in state, in intent, decision, in frozen, rotation, _upperLayer.PendingMobility, _upperLayer, _actions,
            out var targetObjectId, out var isHostileTarget);
        if (targetCheck != ContractErrorCode.None)
            return Fail(targetCheck, intent);
        if (decision.Source == DecisionSource.ManualAction)
            castGate = castGate.ForManualHotbar(in frame, in state);
        // 优先请求排队期间瞬发状态可能改变，提交门和确认超时共用当前读条时长。
        var castTimeMs = decision.FrozenAction?.ExpectedCastTimeMs;
        if (decision.PrioritySource is not null || castGate.IsRestricted)
            castTimeMs ??= _actions?.GetCastTimeMs(frozen.ActualId);
        if (decision.PrioritySource?.IsCustomHotkey == true)
            castTimeMs ??= decision.PrioritySource.Frozen.ExpectedCastTimeMs;
        if (decision.Source is not (DecisionSource.MechanicDutyAction or DecisionSource.HardMobility)
            && castGate.IsRestricted
            && castGate.Blocks(intent.Kind,
                castTimeMs ?? FrameQuery.Action(_callbackFrame, intent.ActionKey)?.CastTimeMs, intent.ActionKey, frozen.ActualId))
        {
            castDeferred = true;
            return default;
        }
        // 冻结后再按实际技能复核：自身准备技可能已变为造成范围伤害的替换技。
        var preparationOnly = decision.Source == DecisionSource.Pull && _settings?.ProactiveAttackEnabled != true;
        if (!manual && (frame.AoeDisabled || preparationOnly))
        {
            var rejection = CombatActionToggleGate.RejectionReason(frame, intent, rotation?.ActionCatalog, frozen.ActualId, preparationOnly, allowExplicitBurst);
            if (rejection != ContractErrorCode.None)
                return Fail(rejection, intent);
        }
        var exactId = 0u;
        var exactHost = host as IExactActionExecutionHost;
        if (decision.Source is DecisionSource.Resolver or DecisionSource.Pull
            && ((intent.Lane == ActionLane.Gcd && intent.Kind == ActionKind.Gcd)
                || (intent.Lane == ActionLane.Ogcd && intent.Kind == ActionKind.Ogcd))
            && rotation?.ActionCatalog.TryGetEntry(intent.ActionKey, out var exactEntry) == true
            && exactEntry.RequiresExactActionId)
        {
            if (exactHost is null)
                return Fail(ContractErrorCode.SourceUnavailable, intent);
            if (exactEntry.CanonicalId == 0 || FrameQuery.Action(frame, intent.ActionKey)?.CanonicalId != exactEntry.CanonicalId)
                return Fail(ContractErrorCode.ActionUnavailable, intent);
            exactId = exactEntry.CanonicalId;
        }
        uint? observedId = exactId != 0 && frozen.ActualId != exactId ? frozen.ActualId : null;
        // 手动候选在同一调用栈内已实时验证，暂时不可用时选择器会继续看其他动作；
        // 自定义热键仍在提交阶段经 ValidateLive 复核（正常通过时不产生冗余诊断副作用）。
        var liveError = decision.Source == DecisionSource.ManualAction || observedId.HasValue
            ? ContractErrorCode.None
            : decision.OverwriteQueuedGcd
                ? host.ValidateLive(intent, frozen.ActualId, frozen.Target.Value, allowOverwriteQueuedGcd: true)
                : host.ValidateLive(intent, frozen.ActualId, frozen.Target.Value);
        if (liveError == ContractErrorCode.ActionUnavailable && exactId != 0
            && _actions?.CheckActionChange(exactId) is { } liveId && liveId != exactId)
            observedId = liveId;
        if (liveError != ContractErrorCode.None && !observedId.HasValue)
            return Fail(liveError, intent);
        // 共享请求配额在真正调用游戏请求前占用：返回 false 或抛错都不返还；同一 Update 的其他来源（暂停直发、P10 流程）不得再发。
        if (!FrameworkUpdateScope.TryConsumeActionRequest(ActionRequestSource.Combat))
            return Fail(ContractErrorCode.WindowUnavailable, intent);
        _submittedThisFrame = true;
        if (decision.OverwriteQueuedGcd)
        {
            _actions?.ClearActionQueue();
            _openerRuntime.ReleaseQueuedOpenerGcd(state.NowMs);
        }
        bool accepted;
        if (observedId is { } changedId)
        {
            exactHost!.ReportExactActionIdChanged(intent, exactId, changedId, frozen.Target.Value);
            accepted = false;
        }
        else
        {
            accepted = exactId != 0
                ? exactHost!.RequestExactAction(intent, frozen.ActualId, frozen.Target.Value)
                : host.Request(intent, frozen.ActualId, frozen.Target.Value);
        }
        if (!accepted)
        {
            if (decision.OverwriteQueuedGcd)
            {
                _settleAtMs = frame.Header.SampledAtMs;
                _settleRotation = rotation;
                _settleFrame = frame;
                _settleDeliver = true;
                _settleHoldCasts = false;
                _attempts.CancelSubmittedGcds(_onAttemptTransition, _settleAtMs);
                _openerRuntime.ObserveAttempts(_attempts.Attempts, state.NowMs);
                ClearPendingQueuedCast();
            }
            if (decision.Source == DecisionSource.Resolver && intent.Lane == ActionLane.Gcd
                && targetObjectId is { } refusedTarget)
                _resolvers.GcdRejections.Refused(in frame, intent.ActionKey, frozen.ActualId, refusedTarget);
            return Fail(ContractErrorCode.RequestNotAccepted, intent);
        }

        if (intent.Lane == ActionLane.Gcd)
        {
            _resolvers.GcdRejections.Reset();
            _settleAtMs = frame.Header.SampledAtMs;
            _settleRotation = rotation;
            _settleFrame = frame;
            _settleDeliver = true;
            _settleHoldCasts = false;
            _attempts.CancelSubmittedGcds(_onAttemptTransition, _settleAtMs);
            _openerRuntime.ObserveAttempts(_attempts.Attempts, state.NowMs);
            _lastGcdActionId = frozen.ActualId;
            _lastGcdCycle = state.GcdCycle;
        }

        var id = new AttemptId(_epoch, _attempts.NextSequence());
        RecordPendingAnimationLock(id, intent.Lane, frozen.ActualId, frozen.ExpectedCastTimeMs, in state);
        var boundaries = ActionSubmissionPipeline.CaptureEventBoundaries(in frame, out var maxBoundary);
        var confirmPolicy = intent.ConfirmPolicy == ConfirmPolicy.AwaitServer
            && ActionConfirmationRules.ShouldConfirmOnLocalDispatch(frozen.ActualId)
            ? ConfirmPolicy.LocalDispatch
            : intent.ConfirmPolicy;
        // 地面目标把锁定下来的坐标一并记账：ObjectId 目标没有位置，报 null。
        var resolvedCastTimeMs = castTimeMs ?? frozen.ExpectedCastTimeMs;
        var queuedHardcastMs = resolvedCastTimeMs;
        if (queuedHardcastMs <= 0L && intent.Lane == ActionLane.Gcd)
        {
            queuedHardcastMs = _actions?.GetCastTimeMs(frozen.ActualId)
                ?? FrameQuery.Action(_callbackFrame, intent.ActionKey)?.CastTimeMs
                ?? 0L;
        }
        if (JobMobilityProfile.TryGetAbility(frozen.ActualId, out _))
            _lastAnyMobilitySubmittedAtMs = state.NowMs;
        if (SprintJobGuardrails.IsMovementCancellingChannelActionId(frozen.ActualId))
            _lastChannelActionSubmittedAtMs = state.NowMs;
        var expiresAt = state.NowMs + AttemptWindowMs(intent.Kind) + resolvedCastTimeMs;
        var attempt = new ActionAttempt(id, state.ActorId, intent.ActionKey, intent.Kind, frozen.ActualId, intent.Lane, targetObjectId, (long)maxBoundary, expiresAt, ActionAttemptState.Submitted, state.GcdCycle, intent.Source)
        {
            TargetLocationYalms = frozen.Target.Value.Kind == ResolvedActionTargetKind.Location ? frozen.Target.Value.Location : null,
            // 提交时刻：GCD 预留的第二个释放判据要按"提交之后"算，见 `AttemptLedger.Summarize`。
            SubmittedAtMs = state.NowMs,
            ConfirmPolicy = confirmPolicy,
            ExpectedCastTimeMs = resolvedCastTimeMs,
            Origin = ActionSubmissionPipeline.ResolveOrigin(decision, in intent)
        };
        var fromResolver = decision.Source == DecisionSource.Resolver;
        if (fromResolver)
            RetireMissedOgcd(in attempt, in frame, rotation);
        _attempts.Add(attempt, boundaries with { IsHostileTarget = isHostileTarget, IsResolverAttempt = fromResolver });
        // 执行历史记录 Submitted 起点状态。
        _attempts.RecordSubmitted(attempt, state.NowMs);
        if (_mobilitySource is not null
            && decision.Source is not (DecisionSource.ScheduledMobility or DecisionSource.HardMobility)
            && intent.Kind is ActionKind.Gcd or ActionKind.Ogcd
            && MovementActionCatalog.TryGet(frozen.ActualId, out _)
            && host.TrackSubmittedMovement(in frame, in attempt, frozen.Target.Value, _mobilitySource))
        {
            _upperLayer.SetJobMovementAttempt(id);
        }
        // 受理后冻结：仅在 host.Request 成功且 attempt 已写入账本之后，才建立排队硬读条待发/冻结；
        // 未获选、仅 Outlook 预告、请求拒绝都不经过这里。瞬发 GCD 受理则清掉旧待发，避免残留。
        if (intent.Lane == ActionLane.Gcd && queuedHardcastMs > 0L)
        {
            _pendingQueuedCastAttemptId = id;
            _pendingQueuedCastTotalMs = queuedHardcastMs;
            _pendingQueuedCastStartsAtMs = state.NowMs + Math.Max(0L, (long)MathF.Ceiling(state.GcdRemainingMs));
            _pendingQueuedCastExpiresAtMs = _pendingQueuedCastStartsAtMs + 250L;
        }
        else if (intent.Lane == ActionLane.Gcd)
        {
            ClearPendingQueuedCast();
        }
        // 受理事务：仅在请求成功且 attempt 已记账后，对获选候选通知恰好一次；随后才投递原 Submitted。
        if (decision.Candidate is { } acceptedCandidate && rotation is not null)
            ActionSubmissionPipeline.NotifyCandidateAccepted(rotation, _diagnostics, acceptedCandidate, in frozen, id, state.NowMs);
        // 完整的动作序列是复盘旋转的唯一依据，因此这一行不限流：它的出现频率等于动作频率（GCD 2.5 秒上下）。
        if (_diagnostics.Enabled)
        {
            _diagnostics.RecordSubmitted(id.Epoch, id.Sequence);
            _diagnostics.NoteSubmitOk(intent, frozen.ActualId, state, state.NowMs);
            if (decision.Mitigation is { } mitigation)
                _diagnostics.NoteMitigation(intent.ActionKey, frozen.ActualId, mitigation, decision.MitigationPreparation, state.NowMs);
            CoreLogger.Info($"ACR submit ok: action={intent.ActionKey.Value} id={frozen.ActualId} kind={intent.Kind} lane={intent.Lane} weave={intent.Weave} target={ActionSubmissionPipeline.DescribeTarget(frozen.Target.Value)} source={intent.Source} cycle={state.GcdCycle} gcdRemain={state.GcdRemainingMs:F0} attempt={id.Epoch}:{id.Sequence} confirm={confirmPolicy}");
        }
        if (CombatLog.IsActive)
        {
            ActionSubmissionPipeline.EmitSubmitOkCombatLog(intent, frozen.ActualId, frozen.Target.Value, in state, id, decision.Source, confirmPolicy);
            if (decision.Mitigation is { } mit)
                ActionSubmissionPipeline.EmitMitigationTriggerLog(in frame, in intent, frozen.ActualId, mit, decision.MitigationPreparation);
        }
        Deliver(rotation, in frame, attempt, true);
        submittedActionId = frozen.ActualId;
        return ContractExecutionResult.Submitted(id);
    }

    // 步骤在帧里的动作状态，供"plan 停在某一步"的诊断用。
    // 步骤键约定为 `"{序号}.{动作键}"`（如 `01.windbite`），按首个 `.` 拆出动作键查表。
    // 这只是诊断便利，不是语义契约；找不到就如实报，不猜、不拿首条顶替。
    private static string DescribeStepAction(in CombatFrame frame, string stepKey)
    {
        var separator = stepKey.IndexOf('.');
        var actionKey = separator >= 0 ? stepKey[(separator + 1)..] : stepKey;
        var states = frame.ActionStates.Span;
        for (var i = 0; i < states.Length; i++)
        {
            if (!string.Equals(states[i].ActionKey.Value, actionKey, StringComparison.OrdinalIgnoreCase))
                continue;
            var state = states[i];
            return $"action={state.ActionKey.Value} avail={state.Availability} usable={state.IsUsable} unlocked={state.IsUnlocked} "
                + $"offCd={state.IsOffCooldown} resource={state.IsResourceSufficient} cdRemain={state.CooldownRemainingMs} resolvedId={state.ResolvedId}";
        }
        return $"action=<none matching '{actionKey}' among {states.Length}>";
    }

    // 结算：事件关联（含未拦截原生施法/物品 HostManualExternal）+ 超时，起手观察随后。
    private void Settle(in CombatFrame frame, in ExecutionHostState hostState, IRotationCallbackHost? rotation, bool deliver, bool holdCasts = false)
    {
        var nowMs = hostState.NowMs;
        _settleAtMs = frame.Header.SampledAtMs;
        _settleRotation = rotation;
        _settleFrame = frame;
        _settleDeliver = deliver;
        _settleHoldCasts = holdCasts;
        if (frame.Player.IsCasting == true)
            ClearPendingQueuedCast();
        _viperFollowups.ObserveActionEffects(in frame, in hostState, _epoch);
        _attempts.Correlate(
            in frame,
            frame.Events,
            _epoch,
            _onAttemptTransition,
            IsServerActionEffectAvailable,
            _onAttemptLocallyDispatched,
            ActionEffectTargetSource,
            _keyResolver,
            _onExternalManualConfirmed);
        _attempts.ConfirmItems(
            frame,
            _onAttemptTransition,
            _epoch,
            rotation?.ActionCatalog,
            _keyResolver,
            _onExternalManualConfirmed);
        if (_deferredCombatEndCast is { } deferred && deferred != hostState.PendingCastEffect)
        {
            _attempts.CancelAttempt(deferred, nowMs, _onAttemptTransition);
            _deferredCombatEndCast = null;
        }
        _openerRuntime.ObserveAttempts(_attempts.Attempts, nowMs);
        var combatEnded = _observedInCombat
            && frame.Encounter.InCombat == false
            && frame.Encounter.CountdownRemainingMs is not >= 0;
        if (frame.Encounter.InCombat == true)
            _observedInCombat = true;
        else if (combatEnded)
            _observedInCombat = false;
        var interrupted = frame.Player.IsDead == true || frame.Encounter.IsBetweenAreas == true;
        if (interrupted || combatEnded)
        {
            _deferredCombatEndCast = interrupted ? null : hostState.PendingCastEffect;
            _attempts.CancelSubmitted(_onAttemptTransition, _settleAtMs, _deferredCombatEndCast);
            _openerRuntime.ObserveAttempts(_attempts.Attempts, nowMs);
            _manualEngine.Reset();
            _dutyActions?.Reset();
        }
        _attempts.Expire(nowMs, _onAttemptTransition);
        _openerRuntime.ObserveAttempts(_attempts.Attempts, nowMs);
    }

    private void OnExternalManualConfirmed(
        ActionCatalogKey canonicalKey,
        uint actualId,
        ActionLane lane,
        ulong? targetObjectId,
        System.Numerics.Vector3? location,
        long occurredAtMs)
        => _manualEngine.ObserveConfirmed(canonicalKey, actualId, lane, targetObjectId, location, occurredAtMs, _openerRuntime);

    // detach 场景取 _lastFrameMs 而非 default(CombatFrame)，保证执行历史 CutoffMs 时基有效。
    private void BeginDetachedSettlement()
    {
        _settleAtMs = _lastFrameMs;
        _settleRotation = null;
        _settleFrame = null;
        _settleDeliver = false;
        _settleHoldCasts = false;
    }

    private void OnAttemptLocallyDispatched(ActionAttempt attempt, long dispatchedAtMs)
    {
        if (attempt.Id == _pendingLockAttemptId && dispatchedAtMs < _pendingLockStartMs)
        {
            var duration = _pendingLockUntilMs - _pendingLockStartMs;
            _pendingLockStartMs = dispatchedAtMs;
            _pendingLockUntilMs = dispatchedAtMs + duration;
        }
    }

    // attempt 结束后的副作用（顺序即状态变化语义）：请求绑定结算 → 失败警告 → 执行历史 → 诊断 → 包侧事件投递。
    private void OnAttemptTransition(int index, ActionAttemptState state, ContractErrorCode evidence)
    {
        var attempt = _attempts.Attempts[index];
        _manualEngine.ObserveSettled(in attempt, state, _settleAtMs, _openerRuntime);
        if (attempt.Id == _pendingQueuedCastAttemptId)
        {
            ClearPendingQueuedCast();
            if (state is ActionAttemptState.Rejected or ActionAttemptState.TimedOut or ActionAttemptState.Cancelled)
                // 已受理的排队硬读条被拒/超时/取消：待发与纯预告一并撤销，不残留到下一帧 P11。
                RevokeOutlookPreview("Attempt" + state);
        }
        if (attempt.Id == _pendingLockAttemptId)
        {
            if (state is ActionAttemptState.Rejected or ActionAttemptState.TimedOut or ActionAttemptState.Cancelled)
                ClearPendingAnimationLock();
            else if (state == ActionAttemptState.Confirmed && _settleAtMs < _pendingLockStartMs)
            {
                var duration = _pendingLockUntilMs - _pendingLockStartMs;
                _pendingLockStartMs = _settleAtMs;
                _pendingLockUntilMs = _settleAtMs + duration;
            }
        }
        _upperLayer.OnAttemptTerminal(attempt.Id, state, _settleAtMs);
        var requestId = _priority.Queue.TakeBound(attempt.Id);
        if (requestId is { } bound)
        {
            _priority.Queue.RecordAttemptTerminal(bound, state, _settleAtMs);
            _attempts.BindTerminalRequest(attempt.Id, state, bound, _settleAtMs);
        }
        if (state == ActionAttemptState.Confirmed)
        {
            _mitigation?.Confirm(attempt.Id, _settleAtMs);
            if (string.Equals(attempt.Source, ManualActionQueue.Source, StringComparison.Ordinal))
                _manualActions.NoteConfirmed(attempt.ActualId, _settleAtMs);
        }
        // 服务器拒绝/超时 = 该次动作失败：记警告日志（含来源），队列已释放，本帧/后续帧的决策管线可再决策。
        if (state is ActionAttemptState.Rejected or ActionAttemptState.TimedOut)
        {
            _mitigation?.Reject(attempt.Id, _settleAtMs);
            if (FrameworkActionDecision.OwnsKey(attempt.ActionKey))
                _frameworkActionDecision?.NoteFailure(attempt.ActionKey, _settleAtMs);
            if (DutyActionAutomation.OwnsKey(attempt.ActionKey))
                _dutyActions?.NoteFailure(attempt.ActualId, _settleAtMs);
            CoreLogger.Warning($"Combat action attempt {state}: action={attempt.ActualId} key={attempt.ActionKey.Value} source={attempt.Source} evidence={evidence}{DescribeAttemptRecast(attempt)}");
        }
        if (_diagnostics.Enabled)
            _diagnostics.RecordAttemptState(state, attempt.Id.Sequence);
        if (CombatLog.IsActive)
        {
            var level = state is ActionAttemptState.Rejected or ActionAttemptState.TimedOut
                ? CombatLogLevel.Warning
                : state == ActionAttemptState.Cancelled
                    ? CombatLogLevel.Info
                    : CombatLogLevel.Debug;
            CombatLog.Write(
                level,
                CombatLogCategory.Sched,
                "sched.attempt",
                nameof(CombatScheduler),
                null,
                CombatLog.Field("state", ActionSubmissionPipeline.AttemptStateName(state)),
                CombatLog.Field("action", attempt.ActionKey.Value),
                CombatLog.Field("actionId", attempt.ActualId),
                CombatLog.Field("source", attempt.Source),
                CombatLog.Field("evidence", evidence.ToString()),
                CombatLog.Field("attemptEpoch", attempt.Id.Epoch),
                CombatLog.Field("attemptSeq", attempt.Id.Sequence),
                attempt.TargetObjectId.HasValue
                    ? CombatLog.Field("targetId", attempt.TargetObjectId.Value)
                    : CombatLog.FieldNull("targetId"));
        }
        if (_settleFrame is { } settleFrame)
            Deliver(_settleRotation, settleFrame, attempt, _settleDeliver, _settleHoldCasts);
    }

    // 超时/被拒诊断输出复唱状态：在复唱里（剩余 > 0）说明动作确实执行过但未关联到事件；不在复唱中说明动作未被服务端执行。
    private string DescribeAttemptRecast(ActionAttempt attempt)
    {
        if (_settleFrame is not { } frame)
            return string.Empty;
        var states = frame.ActionStates.Span;
        for (var i = 0; i < states.Length; i++)
        {
            if (!string.Equals(states[i].ActionKey.Value, attempt.ActionKey.Value, StringComparison.Ordinal))
                continue;
            var state = states[i];
            return $" recastRemaining={state.CooldownRemainingMs} offCooldown={state.IsOffCooldown} usable={state.IsUsable}";
        }
        return " recast=<unsampled>";
    }

    private void ObserveScope(in CombatFrame frame)
    {
        var runtimeChanged = _observedRuntimeSession is { } runtime && runtime != frame.Header.RuntimeSessionId;
        var territoryChanged = _observedTerritory is { } territory && territory != frame.Header.TerritoryId;
        var currentJob = frame.Player.JobId;
        var jobChanged = _observedJob is { } job && currentJob is { } nextJob && job != nextJob;
        if (runtimeChanged || territoryChanged || jobChanged)
        {
            _resolvers.GcdRejections.Reset();
            _openerRuntime.Interrupt(frame.Header.SampledAtMs);
            _openerRuntime.Reset();
            _manualEngine.Reset();
            BeginDetachedSettlement();
            _attempts.CancelSubmitted(_onAttemptTransition, _settleAtMs);
            _priority.ClearQueue(PriorityRequestHistoryState.Cancelled, ContractErrorCode.StaleSession, frame.Header.SampledAtMs);
            _upperLayer.ClearAll();
            _viperFollowups.Reset();
            _mitigation?.Reset();
            _frameworkActionDecision?.Reset();
            _dutyActions?.Reset();
            _countdownClock.Reset();
            _observedInCombat = false;
            ClearPendingAnimationLock();
            RevokeOutlookPreview("ScopeChanged");
            _diagnostics.ResetGates();
            // 换 scope 会取消 plan、清空优先级请求、终止在途 attempt，记一条 Info 留痕。
            if (_diagnostics.Enabled)
                CoreLogger.Info($"ACR scope: runtime={frame.Header.RuntimeSessionId} territory={frame.Header.TerritoryId} job={currentJob} changed[runtime:{runtimeChanged} territory:{territoryChanged} job:{jobChanged}]");
            if (CombatLog.IsActive)
            {
                CombatLog.Info(
                    CombatLogCategory.Combat,
                    "combat.scope",
                    nameof(CombatScheduler),
                    null,
                    CombatLog.Field("runtimeSessionId", frame.Header.RuntimeSessionId),
                    CombatLog.Field("territoryId", frame.Header.TerritoryId),
                    currentJob.HasValue ? CombatLog.Field("job", currentJob.Value.ToString()) : CombatLog.FieldNull("job"),
                    CombatLog.Field("runtimeChanged", runtimeChanged),
                    CombatLog.Field("territoryChanged", territoryChanged),
                    CombatLog.Field("jobChanged", jobChanged));
            }
        }
        _observedRuntimeSession = frame.Header.RuntimeSessionId;
        _observedTerritory = frame.Header.TerritoryId;
        _observedJob = currentJob;
    }

    // 战斗相关性：玩家或当前目标进战、倒计时内、或开怪窗口里。未知的玩家战斗状态沿用原有放行语义。
    private static bool CombatRelevant(in CombatFrame frame, bool pullWindowOpen) =>
        frame.Encounter.InCombat != false
        || FrameQuery.IsCurrentTargetInCombat(frame)
        || frame.Encounter.CountdownRemainingMs is >= 0
        || pullWindowOpen;

    // 包侧帧视图 = 发布帧 + 当前窗口 + scheduler 持有的两份历史 + 起手/手动快照；每帧共用一次构造。
    private CombatFrame PackageView(in CombatFrame frame, bool holdCasts = false)
    {
        var view = frame with
        {
            BurstDisabled = frame.BurstDisabled || _settings?.BurstEnabled == false,
            AoeDisabled = frame.AoeDisabled || _settings?.AoeEnabled == false,
            DungeonSaveBurstDisabled = frame.DungeonSaveBurstDisabled || _settings?.DungeonSaveBurst == false,
            ExecutionWindow = LastWindow,
            AutoMitigationEnabled = _settings?.AutoMitigation ?? frame.AutoMitigationEnabled,
            AutoPotionEnabled = _settings?.AutoPotion ?? frame.AutoPotionEnabled,
            AutoTrueNorthEnabled = _settings is not null
                ? _settings.IsAutoTrueNorthActive(frame.Encounter)
                : frame.AutoTrueNorthEnabled,
            ExecutionHistory = _attempts.Snapshot(),
            PriorityRequestHistory = _priority.Queue.Snapshot(),
            Opener = _openerRuntime.Snapshot,
            ManualIntervention = _manualEngine.Snapshot,
            HoldCasts = holdCasts || frame.HoldCasts
        };
        _callbackFrame.Update(in view, holdCasts);
        return view;
    }

    private CombatFrame ApplyActionToggles(in CombatFrame frame)
    {
        var burstDisabled = frame.BurstDisabled || _settings?.BurstEnabled == false;
        var aoeDisabled = frame.AoeDisabled || _settings?.AoeEnabled == false;
        var dungeonSaveBurstDisabled = frame.DungeonSaveBurstDisabled || _settings?.DungeonSaveBurst == false;
        var autoPotionEnabled = _settings?.AutoPotion ?? frame.AutoPotionEnabled;
        return burstDisabled == frame.BurstDisabled
            && aoeDisabled == frame.AoeDisabled
            && dungeonSaveBurstDisabled == frame.DungeonSaveBurstDisabled
            && autoPotionEnabled == frame.AutoPotionEnabled
            ? frame
            : frame with
            {
                BurstDisabled = burstDisabled,
                AoeDisabled = aoeDisabled,
                DungeonSaveBurstDisabled = dungeonSaveBurstDisabled,
                AutoPotionEnabled = autoPotionEnabled,
            };
    }

    // OnUpdate：enabled 且未暂停/停止时每帧调用（与是否在战斗中无关）。
    private void RunLifecycle(in CombatFrame packageFrame, ExecutionHostState hostState, IRotationCallbackHost? rotation, bool enabled, bool paused)
    {
        if (!enabled || paused || _stopped)
            return;
        if (rotation == null)
            return;
        try { rotation.OnUpdate(_callbackFrame, _epoch); }
        catch (Exception exception)
        {
            _diagnostics.RecordLifecycleError(exception.GetType().Name);
            _diagnostics.EmitLifecycleFault("OnUpdate", exception, hostState.NowMs);
        }
    }

    private void DeliverOpenerStateChangedIfPending(IRotationCallbackHost? rotation, in CombatFrame frame, bool deliver, bool holdCasts)
    {
        if (!_openerRuntime.TryConsumePhaseChangedEvent(out _, out var openerId))
            return;
        if (!deliver || rotation is null)
            return;
        PackageView(in frame, holdCasts);
        try { rotation.OnExecutionEvent(new(ExecutionEventKind.OpenerStateChanged, null, null, openerId, ContractErrorCode.None), _callbackFrame); }
        catch (Exception exception)
        {
            _diagnostics.RecordExecutionEventError(exception.GetType().Name);
            _diagnostics.EmitExecutionEventFault(openerId, exception, frame.Header.SampledAtMs);
        }
    }

    private void Deliver(IRotationCallbackHost? rotation, in CombatFrame frame, ActionAttempt attempt, bool deliver, bool holdCasts = false)
    {
        if (!deliver || rotation == null) return;
        // 投递可能发生在本帧 PackageView 之前（Settle 阶段），所以要先把视图刷成这一帧的样子。
        PackageView(in frame, holdCasts);
        try { rotation.OnExecutionEvent(new(ExecutionEventKind.AttemptTransition, attempt.Id, attempt.State, string.Empty, ContractErrorCode.None), _callbackFrame); }
        catch (Exception exception)
        {
            _diagnostics.RecordExecutionEventError(exception.GetType().Name);
            _diagnostics.EmitExecutionEventFault(attempt.ActionKey.Value, exception, frame.Header.SampledAtMs);
        }
    }

    private static long AttemptWindowMs(ActionKind kind) => kind is ActionKind.Item or ActionKind.Potion ? ItemAttemptWindowMs : ActionAttemptWindowMs;

    private ContractExecutionResult Fail(ContractErrorCode code, ActionIntent intent)
    {
        if (_diagnostics.Enabled)
        {
            _diagnostics.RecordSubmitError(code, intent.ActionKey.Value, intent.Source);
            _diagnostics.EmitSubmitFailure(code, intent, LastFrame, LastWindow);
        }
        return ContractExecutionResult.Error(code);
    }

    private static void ValidateUnique(IEnumerable<string> names, string kind)
    {
        var values = names.ToArray();
        if (values.Any(string.IsNullOrWhiteSpace) || values.Distinct(StringComparer.Ordinal).Count() != values.Length)
            throw new ArgumentException($"Duplicate or empty {kind}.");
    }

    private void ClearPendingQueuedCast()
    {
        _pendingQueuedCastAttemptId = default;
        _pendingQueuedCastTotalMs = 0L;
        _pendingQueuedCastStartsAtMs = 0L;
        _pendingQueuedCastExpiresAtMs = long.MinValue;
    }

    private void ClearPendingAnimationLock()
    {
        _pendingLockAttemptId = default;
        _pendingLockStartMs = 0;
        _pendingLockUntilMs = long.MinValue;
        ClearPendingQueuedCast();
    }

    private float PendingAnimationLockRemainingMs(long nowMs)
    {
        if (_pendingLockUntilMs == long.MinValue)
            return 0f;
        if (nowMs >= _pendingLockUntilMs)
        {
            ClearPendingAnimationLock();
            return 0f;
        }
        return nowMs < _pendingLockStartMs ? 0f : _pendingLockUntilMs - nowMs;
    }

    private float EffectiveAnimationLockMs(in ExecutionHostState state)
    {
        var pending = PendingAnimationLockRemainingMs(state.NowMs);
        return pending > state.AnimationLockMs ? pending : state.AnimationLockMs;
    }

    // 实测移动判定：融合来源移动标志、速度向量（>= 0.5y/s）以及实时键鼠/手柄打断读条输入，
    // 消除 AgentMap 滞后导致的 1-3 帧盲区；读条禁止移动锁激活时不因被屏蔽的误触误判。
    private bool IsPlayerMeasuredMoving(in CombatFrame frame)
    {
        if (frame.Player.IsMoving == true)
            return true;
        if (frame.Player.VelocityYalmsPerSecond is { } velocity)
        {
            var speedSq = (velocity.X * velocity.X) + (velocity.Z * velocity.Z);
            if (speedSq >= 0.25f)
                return true;
        }
        return IsLiveManualCastInterruptInputActive(frame.Player.IsCasting == true);
    }

    private ExecutionHostState WithEffectiveAnimationLock(in ExecutionHostState state)
    {
        var effective = EffectiveAnimationLockMs(in state);
        return effective > state.AnimationLockMs
            ? state with { AnimationLockMs = effective }
            : state;
    }

    private void RecordPendingAnimationLock(AttemptId attemptId, ActionLane lane, uint actualId, long expectedCastTimeMs, in ExecutionHostState state)
    {
        if (expectedCastTimeMs > 0
            || !JobCatalog.TryGetAnimationLockMs(actualId, out var intrinsicLockMs)
            || intrinsicLockMs <= Math.Max(state.WeaveLockBudgetMs, SimulatedActionTiming.DefaultAnimationLockMs))
            return;

        var lockStartMs = lane == ActionLane.Gcd
            ? state.NowMs + (long)MathF.Ceiling(Math.Max(0f, state.GcdRemainingMs))
            : state.NowMs;
        var lockUntilMs = lockStartMs + (long)MathF.Ceiling(intrinsicLockMs);
        if (lockUntilMs <= _pendingLockUntilMs)
            return;

        _pendingLockAttemptId = attemptId;
        _pendingLockStartMs = lockStartMs;
        _pendingLockUntilMs = lockUntilMs;
    }
}
