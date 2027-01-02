using System.Numerics;
using System.Runtime.CompilerServices;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Framework.MemApi;
using ContractErrorCode = AEAssist4.CombatRoutine.Contracts.ErrorCode;

namespace AEAssist4.CombatRoutine;

/// <summary>单帧起手评估结果种类。</summary>
internal enum OpenerStepDecisionKind : byte
{
    /// <summary>无起手动作（未激活或已完成）。</summary>
    Inactive = 0,

    /// <summary>产出本帧待提交的起手动作意图。</summary>
    SubmitIntent = 1,

    /// <summary>产出本帧待调用的命名命令或宿主共通命令（如爆发药/疾跑）。</summary>
    InvokeCommand = 2,

    /// <summary>本帧起手处于等待状态（可放行 High 优先级热键，不直接下沉常规 Resolver）。</summary>
    Wait = 3,

    /// <summary>因机制/走位/射程/朝向阻断，本帧有界单帧让渡给带 WithCandidates/WithOutlook 的常规 Resolver。</summary>
    YieldToCandidateResolver = 4,

    /// <summary>稀疏交错模式（InterleaveResolver）当前未到锚点，本帧由常规 Resolver 填充。</summary>
    InterleaveToResolver = 5,

    /// <summary>起手已完成或交还常规循环，当帧零空档继续由常规 Resolver 决策。</summary>
    HandedBackToResolver = 6,

    /// <summary>当前步骤请求关闭本 GCD 周期的其余窗口，本帧不再提交新动作。</summary>
    HoldGcdCycle = 7
}

/// <summary>单帧起手评估产出（纯值，零堆分配）。</summary>
internal readonly record struct OpenerStepDecision(
    OpenerStepDecisionKind Kind,
    ActionIntent Intent = default,
    string? CommandName = null,
    string? StepId = null,
    bool IsCountdownStep = false);

/// <summary>
/// 宿主唯一零分配起手执行引擎：统一执行 <see cref="CompiledOpenerProgram"/> 的倒计时与进战前 N 步两阶段，
/// 内嵌 8 槽 <c>[InlineArray(8)]</c> 手动收据环与 64 位已满足步骤掩码，支持机制避险前瞻/单帧让渡、
/// 多来源手动前瞻跳过以及默认 <see cref="ManualDeviationPolicy.HandBackToRotation"/> 偏离交还。
/// </summary>
internal sealed class OpenerRuntime
{
    private const int ReceiptCapacity = 8;
    private const int LookaheadSteps = 4;
    private const long MinReceiptTtlMs = 2_500L;
    private const long MaxReceiptTtlMs = 4_000L;

    [InlineArray(ReceiptCapacity)]
    private struct ManualReceiptRing
    {
        private ManualReceiptSlot _element0;
    }

    private struct ManualReceiptSlot
    {
        public ulong Sequence;
        public AttemptId PendingAttemptId;
        public ActionCatalogKey CanonicalKey;
        public uint ActualId;
        public ulong? TargetId;
        public Vector3? Location;
        public ActionLane Lane;
        public long ConfirmedAtMs;
        public bool HasPending;
        public bool HasConfirmation;
        public bool Consumed;
    }

    private CompiledOpenerProgram? _program;
    private CompiledCountdownTrack? _activeTrack;
    private OpenerPhase _phase = OpenerPhase.Inactive;
    private int _stepIndex;
    private ulong _satisfiedMask;
    private int _retryCount;
    private long _stepStartedAtMs;
    private long _stepTimeoutElapsedMs;
    private long _lastStepTickAtMs;
    private long _lastStepConfirmedAtMs = long.MinValue;
    private long _combatOpeningStartedAtMs;
    private long _mechanicsYieldAccumulatedMs;
    private long _lastYieldFrameAtMs;
    private bool _isYieldingForMechanics;
    private long? _completedAtMs;
    private int _gcdElapsedCount;
    private long _lastObservedGcdCycle = -1;
    private int _pauseInsertedGcdCount;

    private AttemptId? _boundAttemptId;
    private ActionIntent? _lastEvaluatedIntent;
    private bool _awaitingStepConfirmation;

    private long _cycleHoldGcdCycle = -1;
    private int _cycleHoldConsumedStepIndex = -1;

    private long _activeCountdownGeneration;
    private bool _completedForCurrentFight;
    private bool _observedCombatSinceReset;
    private bool _pendingPhaseChangedEvent;
    private OpenerPhase _lastNotifiedPhase = OpenerPhase.Inactive;

    private ManualReceiptRing _receipts;
    private int _receiptWriteCursor;
    private ulong _receiptSequence;

    /// <summary>当前起手运行时阶段。</summary>
    public OpenerPhase Phase => _phase;

    /// <summary>当前是否处于活跃执行状态（Countdown 或 CombatOpening）。</summary>
    public bool IsActive => _phase is OpenerPhase.Countdown or OpenerPhase.CombatOpening;

    /// <summary>当前是否处于倒计时子模块执行中。</summary>
    public bool IsCountdownActive => _phase == OpenerPhase.Countdown;

    /// <summary>当前是否处于进战起手子模块执行中。</summary>
    public bool IsCombatOpeningActive => _phase == OpenerPhase.CombatOpening;

    /// <summary>当前步骤标识（未激活时为空串）。</summary>
    public string ActiveStepId
    {
        get
        {
            if (_phase == OpenerPhase.Countdown && _activeTrack is not null && (uint)_stepIndex < (uint)_activeTrack.Steps.Length)
                return _activeTrack.Steps[_stepIndex].StepId;
            if (_phase == OpenerPhase.CombatOpening && _program is not null && (uint)_stepIndex < (uint)_program.OpeningSteps.Length)
                return _program.OpeningSteps[_stepIndex].StepId;
            return string.Empty;
        }
    }

    /// <summary>当前生效起手标识（未激活或无方案时为 null）。</summary>
    public string? ActiveOpenerId => _program?.OpenerId;

    /// <summary>构建当前帧内零分配只读状态快照。</summary>
    public OpenerRuntimeSnapshot Snapshot
    {
        get
        {
            var stepCount = _phase == OpenerPhase.Countdown
                ? (_activeTrack?.Steps.Length ?? 0)
                : _program?.OpeningSteps.Length ?? 0;
            return new OpenerRuntimeSnapshot(
                _phase,
                _program?.Source ?? OpenerSourceKind.None,
                _program?.OpenerId,
                _phase == OpenerPhase.Countdown ? _activeTrack?.TrackId : null,
                IsActive ? _stepIndex : 0,
                stepCount,
                _isYieldingForMechanics,
                _completedAtMs);
        }
    }

    /// <summary>判断指定 GCD 周期是否被当前起手步骤关闸。</summary>
    public bool IsCycleClosed(long gcdCycle)
        => _phase == OpenerPhase.CombatOpening && _cycleHoldGcdCycle == gcdCycle;

    /// <summary>释放当前周期关闸（在起手结束/交还/取消时调用）。</summary>
    public void ClearCycleHold()
    {
        _cycleHoldGcdCycle = -1;
    }

    /// <summary>消费挂起的阶段变更事件（用于向 ACR 投递 <see cref="ExecutionEventKind.OpenerStateChanged"/>）。</summary>
    public bool TryConsumePhaseChangedEvent(out OpenerPhase phase, out string openerId)
    {
        if (!_pendingPhaseChangedEvent)
        {
            phase = _phase;
            openerId = string.Empty;
            return false;
        }
        _pendingPhaseChangedEvent = false;
        phase = _phase;
        openerId = _program?.OpenerId ?? string.Empty;
        return true;
    }

    /// <summary>更新生效的编译起手方案（不打断同标识正在进行的起手，除非方案变为空或来源/标识变更）。</summary>
    public void SetProgram(CompiledOpenerProgram? program, long nowMs)
    {
        if (ReferenceEquals(_program, program))
            return;
        var prevId = _program?.OpenerId;
        var prevSource = _program?.Source;
        _program = program;
        if (program is null)
        {
            if (IsActive)
                TransitionPhase(OpenerPhase.Aborted, nowMs);
            else
                _phase = OpenerPhase.Inactive;
            ClearActiveExecutionState();
            return;
        }
        if (IsActive && (prevSource != program.Source || !string.Equals(prevId, program.OpenerId, StringComparison.Ordinal)))
        {
            TransitionPhase(OpenerPhase.Aborted, nowMs);
            ClearActiveExecutionState();
        }
    }

    /// <summary>记录一次通过拦截热栏或自定义热键提交的在途手动尝试。</summary>
    public void RecordSubmittedManualAttempt(AttemptId attemptId, ActionLane lane)
    {
        ref var slot = ref AllocateReceiptSlot();
        slot = new ManualReceiptSlot
        {
            PendingAttemptId = attemptId,
            Lane = lane,
            HasPending = true
        };
    }

    /// <summary>结算通过热栏或热键提交的在途手动尝试；失败或取消仅清理挂起槽，绝不写入确认收据。</summary>
    public void ObserveManualAttemptSettled(in ActionAttempt attempt, ActionAttemptState state, long settledAtMs)
    {
        for (var i = 0; i < ReceiptCapacity; i++)
        {
            ref var slot = ref _receipts[i];
            if (!slot.HasPending || slot.PendingAttemptId != attempt.Id)
                continue;

            slot.HasPending = false;
            if (state != ActionAttemptState.Confirmed)
            {
                slot = default;
                return;
            }

            slot.Sequence = ++_receiptSequence;
            slot.CanonicalKey = attempt.ActionKey;
            slot.ActualId = attempt.ActualId;
            slot.TargetId = attempt.TargetObjectId;
            slot.Location = attempt.TargetLocationYalms;
            slot.Lane = attempt.Lane;
            slot.ConfirmedAtMs = settledAtMs;
            slot.HasConfirmation = true;
            slot.Consumed = false;
            return;
        }

        // 未预先登记挂起槽但属于手动/热键来源的已确认动作：直接补录确认收据。
        if (state == ActionAttemptState.Confirmed)
        {
            RecordConfirmedManualReceipt(
                attempt.ActionKey,
                attempt.ActualId,
                attempt.TargetObjectId,
                attempt.TargetLocationYalms,
                attempt.Lane,
                settledAtMs);
        }
    }

    /// <summary>记录一条已确认的手动收据（来自拦截热栏、未拦截原生施法/物品或自定义热键）。</summary>
    public void RecordConfirmedManualReceipt(
        ActionCatalogKey canonicalKey,
        uint actualId,
        ulong? targetId,
        Vector3? location,
        ActionLane lane,
        long confirmedAtMs)
    {
        if (actualId == 0u)
            return;

        ref var slot = ref AllocateReceiptSlot();
        slot = new ManualReceiptSlot
        {
            Sequence = ++_receiptSequence,
            CanonicalKey = canonicalKey,
            ActualId = actualId,
            TargetId = targetId,
            Location = location,
            Lane = lane,
            ConfirmedAtMs = confirmedAtMs,
            HasConfirmation = true,
            Consumed = false
        };
    }

    /// <summary>玩家移动或主动断条时的倒计时预读恢复通知。</summary>
    public void ObserveManualCastCancelled(uint actionId, long nowMs)
    {
        if (_phase == OpenerPhase.Countdown && _boundAttemptId.HasValue)
        {
            _boundAttemptId = null;
            _awaitingStepConfirmation = false;
            // 倒计时预读被移动打断：若允许 Retry 且尚未超限，留在当前步等待剩余时间决定重读或开怪过渡。
            if (_activeTrack is not null && (uint)_stepIndex < (uint)_activeTrack.Steps.Length)
            {
                var step = _activeTrack.Steps[_stepIndex];
                if (step.FailurePolicy == OpenerStepFailurePolicy.Retry && _retryCount < step.MaxRetries)
                {
                    _retryCount++;
                }
                else if (step.FailurePolicy == OpenerStepFailurePolicy.Skip)
                {
                    AdvanceStep(nowMs);
                }
                else
                {
                    TransitionPhase(OpenerPhase.HandedBack, nowMs);
                }
            }
        }
    }

    /// <summary>
    /// 在手动 GCD 覆盖排队起手 GCD（<c>OverwriteQueuedGcd</c>）前释放绑定，
    /// 保留 <see cref="_lastEvaluatedIntent"/> 以消除确认收据匹配竞争。
    /// </summary>
    public void ReleaseQueuedOpenerGcd(long nowMs)
    {
        _boundAttemptId = null;
        _awaitingStepConfirmation = false;
        _lastStepTickAtMs = nowMs;
    }

    /// <summary>显式中断起手（仅在 <see cref="PriorityInterruptionPolicy.InterruptOpener"/> 或 Stop/Cancel 时调用）。</summary>
    public void Interrupt(long nowMs)
    {
        if (!IsActive)
            return;
        TransitionPhase(OpenerPhase.Aborted, nowMs);
        ClearActiveExecutionState();
    }

    /// <summary>暂停恢复时补齐时间基准，避免暂停期间累加超时。</summary>
    public void ResumeFromPause(long nowMs)
    {
        _lastStepTickAtMs = nowMs;
        _lastYieldFrameAtMs = nowMs;
    }

    /// <summary>清空全部状态（换图、换职业、卸载发布、重启时调用）。</summary>
    public void Reset()
    {
        _program = null;
        _phase = OpenerPhase.Inactive;
        _lastNotifiedPhase = OpenerPhase.Inactive;
        _pendingPhaseChangedEvent = false;
        _completedForCurrentFight = false;
        _observedCombatSinceReset = false;
        _completedAtMs = null;
        _activeCountdownGeneration = 0;
        ClearActiveExecutionState();
        ClearReceipts();
    }

    /// <summary>观察起手自身绑定的 attempt 结算结果。</summary>
    public void ObserveAttempts(IReadOnlyList<ActionAttempt> attempts, long nowMs)
    {
        if (!_boundAttemptId.HasValue)
            return;

        var boundId = _boundAttemptId.Value;
        for (var i = attempts.Count - 1; i >= 0; i--)
        {
            var attempt = attempts[i];
            if (attempt.Id != boundId)
                continue;
            if (attempt.State == ActionAttemptState.Submitted)
                return;

            _boundAttemptId = null;
            _awaitingStepConfirmation = false;

            if (attempt.State == ActionAttemptState.Confirmed)
            {
                _lastStepConfirmedAtMs = nowMs;
                AdvanceStep(nowMs);
                return;
            }

            if (attempt.State == ActionAttemptState.Cancelled)
                return;

            // Rejected / TimedOut：按当前步骤 FailurePolicy 处理（道具/药水失败按 Skip 处理）。
            HandleStepFailure(nowMs, attempt.ActionKind is ActionKind.Item or ActionKind.Potion);
            return;
        }
    }

    /// <summary>绑定本帧已提交成功的起手 attempt。</summary>
    public void BindSubmittedAttempt(AttemptId attemptId, long nowMs)
    {
        _boundAttemptId = attemptId;
        _awaitingStepConfirmation = true;
        _lastStepTickAtMs = nowMs;
    }

    /// <summary>处理起手提交门/实时校验失败（未创建 attempt）。</summary>
    public void HandleSubmissionFailure(ContractErrorCode error, ActionKind kind, long nowMs)
    {
        if (error is ContractErrorCode.WindowUnavailable)
            return;
        HandleStepFailure(nowMs, kind is ActionKind.Item or ActionKind.Potion);
    }

    /// <summary>通知命令步已成功派发并推进至下一步。</summary>
    public void CompleteCommandStep(long nowMs)
    {
        _lastStepConfirmedAtMs = nowMs;
        AdvanceStep(nowMs);
    }

    /// <summary>上层高优先级请求（如时间轴减伤/支援栏/手动 oGCD）抢占本帧时暂停步骤超时计时，绝不清除绑定。</summary>
    public void NotePreempted(long nowMs)
    {
        _lastStepTickAtMs = nowMs;
        _isYieldingForMechanics = false;
    }

    /// <summary>
    /// 生命周期同步（每帧在 Settle 之后、SelectIntent 之前运行）：处理倒计时启动/重启/取消/抢开、
    /// 自然归零衔接、进战进入、脱战复位与持续时长上限。
    /// </summary>
    public void ObserveFrameLifecycle(in CombatFrame frame, in ExecutionHostState hostState, OpenerCoordinator coordinator)
    {
        var nowMs = frame.Header.SampledAtMs;
        _isYieldingForMechanics = false;

        if (_lastObservedGcdCycle != hostState.GcdCycle)
        {
            if (_phase == OpenerPhase.CombatOpening && _lastObservedGcdCycle >= 0 && hostState.GcdCycle > _lastObservedGcdCycle)
                _gcdElapsedCount++;
            _lastObservedGcdCycle = hostState.GcdCycle;
            if (_cycleHoldGcdCycle >= 0 && _cycleHoldGcdCycle != hostState.GcdCycle)
                _cycleHoldGcdCycle = -1;
        }
        else if (_cycleHoldGcdCycle == hostState.GcdCycle && hostState.GcdRemainingMs <= CombatScheduler.ActionQueueWindowMs)
        {
            _cycleHoldGcdCycle = -1;
        }

        var inCombat = frame.Encounter.InCombat == true;
        var targetInCombat = FrameQuery.IsCurrentTargetInCombat(in frame);
        var engaged = inCombat || targetInCombat;
        var countdownState = frame.Encounter.CountdownState;
        var countdownRemaining = frame.Encounter.CountdownRemainingMs;
        var pullWindowOpen = frame.Encounter.PullWindowOpen;

        if (frame.Player.IsDead == true || frame.Encounter.IsBetweenAreas == true)
        {
            if (IsActive)
                TransitionPhase(OpenerPhase.Aborted, nowMs);
            ClearActiveExecutionState();
            _completedForCurrentFight = false;
            _observedCombatSinceReset = false;
            ClearReceipts();
            return;
        }

        // 脱战复位：不在战斗、无倒计时、无开怪窗。
        if (!engaged && countdownRemaining is null && !pullWindowOpen)
        {
            if (countdownState == CountdownLifecycleState.Cancelled && _phase == OpenerPhase.Countdown)
            {
                TransitionPhase(OpenerPhase.Aborted, nowMs);
                ClearActiveExecutionState();
                ClearReceipts();
                _completedForCurrentFight = false;
                return;
            }

            if (_observedCombatSinceReset || _phase is OpenerPhase.CombatOpening or OpenerPhase.Completed or OpenerPhase.HandedBack or OpenerPhase.Aborted)
            {
                if (_phase == OpenerPhase.CombatOpening)
                    TransitionPhase(OpenerPhase.Aborted, nowMs);
                else
                    _phase = OpenerPhase.Inactive;
                ClearActiveExecutionState();
                ClearReceipts();
                _completedForCurrentFight = false;
                _observedCombatSinceReset = false;
            }
            return;
        }

        if (engaged)
            _observedCombatSinceReset = true;

        var program = coordinator.ResolveForLevel(frame.Player.Level ?? 100);
        SetProgram(program, nowMs);
        if (program is null)
            return;

        // 倒计时取消：立即中止倒计时起手，绝不进入 CombatOpening。
        if (countdownState == CountdownLifecycleState.Cancelled)
        {
            if (_phase == OpenerPhase.Countdown)
                TransitionPhase(OpenerPhase.Aborted, nowMs);
            ClearActiveExecutionState();
            ClearReceipts();
            return;
        }

        // 倒计时重启或新一轮倒计时开始。
        if (countdownRemaining is >= 0 && !engaged)
        {
            var isNewCountdown = _activeCountdownGeneration != frame.Encounter.CountdownGeneration
                || countdownState == CountdownLifecycleState.Restarted
                || (_phase is OpenerPhase.Inactive or OpenerPhase.Aborted && !_completedForCurrentFight);
            if (isNewCountdown && program.HasCountdown && coordinator.CountdownMode != OpenerCountdownMode.Off)
            {
                var track = program.SelectCountdownTrack(
                    coordinator.CountdownMode,
                    coordinator.ExplicitCountdownMs,
                    frame.Encounter.CountdownInitialMs ?? countdownRemaining);
                _activeCountdownGeneration = frame.Encounter.CountdownGeneration;
                if (track is not null && track.Steps.Length > 0)
                {
                    StartCountdown(track, nowMs);
                    return;
                }
            }
        }

        // 提前抢开（倒计时未归零即进战）或倒计时期间已进入战斗。
        if (_phase == OpenerPhase.Countdown && (countdownState == CountdownLifecycleState.EarlyPulled || engaged))
        {
            EnterCombatOpening(program, program.EarlyPullEntryStepIndex, nowMs, preserveReceipts: true);
            return;
        }

        // 倒计时自然归零/开怪窗且当前倒计时步已全部走完：衔接进战起手。
        if (_phase == OpenerPhase.Countdown && _activeTrack is not null && _stepIndex >= _activeTrack.Steps.Length)
        {
            if (engaged || pullWindowOpen || countdownState == CountdownLifecycleState.NaturalZero)
                EnterCombatOpening(program, 0, nowMs, preserveReceipts: true);
            return;
        }

        // 无倒计时（或跳过倒计时）直接开怪/进入开怪窗。
        if (_phase == OpenerPhase.Inactive && !_completedForCurrentFight && (engaged || pullWindowOpen))
        {
            EnterCombatOpening(program, 0, nowMs, preserveReceipts: true);
            return;
        }

        // 进战起手最大持续时间上限检查。
        if (_phase == OpenerPhase.CombatOpening && nowMs - _combatOpeningStartedAtMs >= program.MaxDurationMs)
        {
            TransitionPhase(OpenerPhase.HandedBack, nowMs);
            ClearActiveExecutionState();
        }
    }

    /// <summary>
    /// 合成进战起手期间的只读 <see cref="OutlookCastPreview"/>，使 P5/P11 停步冲刷与运动仲裁在起手阶段拥有完整读条前瞻。
    /// </summary>
    public bool TryBuildOutlookPreview(
        in CombatFrame frame,
        in ExecutionHostState hostState,
        out OutlookCastPreview preview)
    {
        preview = default;
        if (_phase != OpenerPhase.CombatOpening || _program is null)
            return false;

        var steps = _program.OpeningSteps;
        var targetId = frame.CurrentTarget.ObjectId ?? 0UL;
        if (targetId == 0UL)
            return false;

        for (var i = _stepIndex; i < steps.Length && i <= _stepIndex + 2; i++)
        {
            if (IsStepSatisfied(i))
                continue;
            var step = steps[i];
            if (step.Action.ResolvedLane != ActionLane.Gcd || step.Action.Kind != OpenerActionRefKind.ActionCatalogKey)
                continue;

            if (FrameQuery.Action(in frame, step.Action.ActionKey) is not { } state
                || state.Availability != Availability.Available
                || state.IsUnlocked == false)
                return false;
            if (state.CastTimeMs is not { } castMs || castMs <= 0)
                return false;

            var startOffsetMs = Math.Max(0L, (long)MathF.Ceiling(Math.Max(0f, hostState.GcdRemainingMs)));
            if (startOffsetMs > OutlookPlan.MaxHorizonMs)
                return false;

            var nowMs = frame.Header.SampledAtMs;
            preview = new OutlookCastPreview
            {
                SampledAtMs = nowMs,
                ExpiresAtMs = nowMs + OutlookPlan.MaxHorizonMs,
                TargetObjectId = targetId,
                ActionKey = step.Action.ActionKey,
                CastTimeMs = (int)castMs,
                StartOffsetMs = (int)startOffsetMs,
                PositionLockMs = 0,
                HorizonMs = OutlookPlan.MaxHorizonMs,
                StopFlushMarginMs = Movement.MovementArbiter.DefaultStopFlushMarginMs,
            };
            return true;
        }

        return false;
    }

    /// <summary>在决策选择前预先消费已确认的手动收据，确保上层抢占（如手动 oGCD）时起手步骤仍在确认当帧推进。</summary>
    public void ObserveManualReceipts(in CombatFrame frame, long? gcdDurationMs, IRotationCallbackHost? rotation)
    {
        if (!IsActive || _program is null)
            return;

        var nowMs = frame.Header.SampledAtMs;
        PruneExpiredReceipts(nowMs, gcdDurationMs ?? frame.ExecutionWindow.GcdDurationMs);
        ProcessManualReceipts(in frame, rotation, nowMs);
    }

    /// <summary>
    /// 在调度器每帧选择阶段求值当前起手步骤，集成多槽位手动收据恢复、声明式条件/钩子与同源机制环境预检。
    /// </summary>
    public OpenerStepDecision Evaluate(
        in CombatFrame frame,
        ICombatFrame callbackFrame,
        in ExecutionHostState hostState,
        in ExecutionWindow window,
        in CastSubmissionGate castGate,
        IActionExecutionHost host,
        IRotationCallbackHost? rotation,
        IMemApiAction? actions,
        long epoch)
    {
        if (!IsActive || _program is null)
            return new OpenerStepDecision(OpenerStepDecisionKind.Inactive);

        var nowMs = frame.Header.SampledAtMs;
        PruneExpiredReceipts(nowMs, frame.ExecutionWindow.GcdDurationMs);

        // 先消费挂起的手动确认收据（覆盖倒计时与进战起手两阶段，且在换步后保留未消费收据）。
        if (ProcessManualReceipts(in frame, rotation, nowMs))
        {
            if (_phase is OpenerPhase.HandedBack or OpenerPhase.Completed)
                return new OpenerStepDecision(OpenerStepDecisionKind.HandedBackToResolver);
            if (!IsActive)
                return new OpenerStepDecision(OpenerStepDecisionKind.Inactive);
        }

        // 若本步已有在途提交等待服务器回包，则本帧等待。
        if (_awaitingStepConfirmation && _boundAttemptId.HasValue)
            return new OpenerStepDecision(OpenerStepDecisionKind.Wait, StepId: ActiveStepId, IsCountdownStep: _phase == OpenerPhase.Countdown);

        return _phase == OpenerPhase.Countdown
            ? EvaluateCountdown(in frame, callbackFrame, in hostState, in window, rotation, actions, epoch, nowMs)
            : EvaluateCombatOpening(in frame, callbackFrame, in hostState, in window, in castGate, host, rotation, epoch, nowMs);
    }

    private OpenerStepDecision EvaluateCountdown(
        in CombatFrame frame,
        ICombatFrame callbackFrame,
        in ExecutionHostState hostState,
        in ExecutionWindow window,
        IRotationCallbackHost? rotation,
        IMemApiAction? actions,
        long epoch,
        long nowMs)
    {
        if (_activeTrack is null || _program is null)
            return new OpenerStepDecision(OpenerStepDecisionKind.Inactive);

        var steps = _activeTrack.Steps;
        var remainingMs = frame.Encounter.CountdownRemainingMs;
        var pullWindowOpen = frame.Encounter.PullWindowOpen;

        for (var guard = 0; guard < 16; guard++)
        {
            SkipSatisfiedSteps(steps.Length);
            if (_stepIndex >= steps.Length)
            {
                if (pullWindowOpen || frame.Encounter.InCombat == true)
                {
                    EnterCombatOpening(_program, 0, nowMs, preserveReceipts: true);
                    if (_phase == OpenerPhase.CombatOpening)
                        return new OpenerStepDecision(OpenerStepDecisionKind.Wait);
                    return new OpenerStepDecision(OpenerStepDecisionKind.HandedBackToResolver);
                }
                return new OpenerStepDecision(OpenerStepDecisionKind.Wait, IsCountdownStep: true);
            }

            var step = steps[_stepIndex];

            // 过期步跳过（仅在存在有效剩余时间且低于 ExpireBelowRemainingMs 时跳过，防短倒计时补放长准备）。
            if (remainingMs is { } rem
                && step.ExpireBelowRemainingMs > 0
                && rem < step.ExpireBelowRemainingMs
                && step.TriggerKind is CountdownTriggerKind.FixedWindow or CountdownTriggerKind.DynamicPrecast or CountdownTriggerKind.AfterPreviousStep)
            {
                AdvanceStep(nowMs);
                continue;
            }

            if (!IsCountdownTriggerReached(step, in frame, in hostState, actions, remainingMs, pullWindowOpen, nowMs))
                return new OpenerStepDecision(OpenerStepDecisionKind.Wait, StepId: step.StepId, IsCountdownStep: true);

            if (!EvaluateCondition(step.Condition, in frame, rotation))
            {
                // 条件未满足（例如 MissingStatus 在倒计时重启后已持有 buff）：自动跳过。
                if (step.Condition.Kind is OpenerConditionKind.MissingStatus or OpenerConditionKind.BurstEnabled or OpenerConditionKind.PotionEnabled or OpenerConditionKind.SettingBoolTrue or OpenerConditionKind.AoeCountAtLeast)
                {
                    AdvanceStep(nowMs);
                    continue;
                }
                return new OpenerStepDecision(OpenerStepDecisionKind.Wait, StepId: step.StepId, IsCountdownStep: true);
            }

            if (step.Hook is { } hook)
            {
                var hookResult = InvokeStepHook(hook, step.SourceKind, step.SourceOpenerId, step.TrackId, callbackFrame, rotation, step.StepId, epoch);
                switch (hookResult.Outcome)
                {
                    case OpenerHookOutcome.Skip:
                        AdvanceStep(nowMs);
                        continue;
                    case OpenerHookOutcome.Wait:
                        return new OpenerStepDecision(OpenerStepDecisionKind.Wait, StepId: step.StepId, IsCountdownStep: true);
                    case OpenerHookOutcome.YieldToResolverThisFrame:
                        return new OpenerStepDecision(OpenerStepDecisionKind.InterleaveToResolver, StepId: step.StepId, IsCountdownStep: true);
                    case OpenerHookOutcome.CompleteOpener:
                        TransitionPhase(OpenerPhase.Completed, nowMs);
                        ClearActiveExecutionState();
                        return new OpenerStepDecision(OpenerStepDecisionKind.HandedBackToResolver);
                    case OpenerHookOutcome.Execute:
                        _lastEvaluatedIntent = hookResult.Intent;
                        return new OpenerStepDecision(OpenerStepDecisionKind.SubmitIntent, hookResult.Intent, StepId: step.StepId, IsCountdownStep: true);
                }
            }

            if ((step.Action.Kind == OpenerActionRefKind.Command && !string.IsNullOrWhiteSpace(step.Action.CommandName))
                || (step.Action.Kind == OpenerActionRefKind.Potion && step.Action.CatalogIndex < 0))
            {
                var cmdName = step.Action.Kind == OpenerActionRefKind.Potion
                    ? FrameworkHostCommands.Potion
                    : step.Action.CommandName;
                return new OpenerStepDecision(OpenerStepDecisionKind.InvokeCommand, CommandName: cmdName, StepId: step.StepId, IsCountdownStep: true);
            }

            var intent = BuildStepIntent(step.Action, step.Target, WeaveTiming.Asap, in frame, "opener.countdown");
            if (string.IsNullOrEmpty(intent.ActionKey.Value))
            {
                AdvanceStep(nowMs);
                continue;
            }

            _lastEvaluatedIntent = intent;
            return new OpenerStepDecision(OpenerStepDecisionKind.SubmitIntent, intent, StepId: step.StepId, IsCountdownStep: true);
        }

        return new OpenerStepDecision(OpenerStepDecisionKind.Wait, StepId: ActiveStepId, IsCountdownStep: true);
    }

    private OpenerStepDecision EvaluateCombatOpening(
        in CombatFrame frame,
        ICombatFrame callbackFrame,
        in ExecutionHostState hostState,
        in ExecutionWindow window,
        in CastSubmissionGate castGate,
        IActionExecutionHost host,
        IRotationCallbackHost? rotation,
        long epoch,
        long nowMs)
    {
        if (_program is null)
            return new OpenerStepDecision(OpenerStepDecisionKind.Inactive);

        var steps = _program.OpeningSteps;
        for (var guard = 0; guard < 16; guard++)
        {
            if (_phase != OpenerPhase.CombatOpening)
                return new OpenerStepDecision(OpenerStepDecisionKind.HandedBackToResolver);
            SkipSatisfiedSteps(steps.Length);
            if (_stepIndex >= steps.Length)
            {
                TransitionPhase(OpenerPhase.Completed, nowMs);
                ClearActiveExecutionState();
                return new OpenerStepDecision(OpenerStepDecisionKind.HandedBackToResolver);
            }

            var step = steps[_stepIndex];

            // InterleaveResolver 稀疏模式：未到达步骤指定的 GcdAnchor 前让常规 Resolver 填充。
            if (_program.FallbackMode == OpeningFallbackMode.InterleaveResolver
                && step.GcdAnchor is { } anchor
                && _gcdElapsedCount < anchor)
            {
                _lastStepTickAtMs = nowMs;
                return new OpenerStepDecision(OpenerStepDecisionKind.InterleaveToResolver, StepId: step.StepId);
            }

            // HoldGcdCycle：每步至多关闸一次当前 GCD 周期，直到进入排队窗或周期翻页。
            if (step.HoldGcdCycle
                && _cycleHoldConsumedStepIndex != _stepIndex
                && hostState.GcdRemainingMs > CombatScheduler.ActionQueueWindowMs)
            {
                _cycleHoldConsumedStepIndex = _stepIndex;
                _cycleHoldGcdCycle = hostState.GcdCycle;
                _lastStepTickAtMs = nowMs;
                return new OpenerStepDecision(OpenerStepDecisionKind.HoldGcdCycle, StepId: step.StepId);
            }

            // DelayUntilGcdRemainingMs：等待 GCD 剩余时间降至目标阈值以下。
            if (step.DelayUntilGcdRemainingMs is { } delayMs && hostState.GcdRemainingMs > delayMs)
            {
                _lastStepTickAtMs = nowMs;
                return new OpenerStepDecision(OpenerStepDecisionKind.Wait, StepId: step.StepId);
            }

            // 声明式准入条件。
            if (!EvaluateCondition(step.Condition, in frame, rotation))
            {
                if (step.Condition.Kind is OpenerConditionKind.MissingStatus or OpenerConditionKind.BurstEnabled or OpenerConditionKind.PotionEnabled or OpenerConditionKind.SettingBoolTrue or OpenerConditionKind.AoeCountAtLeast)
                {
                    AdvanceStep(nowMs);
                    continue;
                }
                if (TickStepTimeout(step, hostState, window, nowMs))
                    continue;
                if (!IsActive)
                    return new OpenerStepDecision(OpenerStepDecisionKind.HandedBackToResolver);
                return new OpenerStepDecision(OpenerStepDecisionKind.Wait, StepId: step.StepId);
            }

            // 动态步骤钩子。
            ActionIntent intent;
            if (step.Hook is { } hook)
            {
                var hookResult = InvokeStepHook(hook, step.SourceKind, step.SourceOpenerId, string.Empty, callbackFrame, rotation, step.StepId, epoch);
                switch (hookResult.Outcome)
                {
                    case OpenerHookOutcome.Skip:
                        AdvanceStep(nowMs);
                        continue;
                    case OpenerHookOutcome.Wait:
                        if (TickStepTimeout(step, hostState, window, nowMs))
                            continue;
                        if (!IsActive)
                            return new OpenerStepDecision(OpenerStepDecisionKind.HandedBackToResolver);
                        return new OpenerStepDecision(OpenerStepDecisionKind.Wait, StepId: step.StepId);
                    case OpenerHookOutcome.YieldToResolverThisFrame:
                        _isYieldingForMechanics = true;
                        _lastStepTickAtMs = nowMs;
                        return new OpenerStepDecision(OpenerStepDecisionKind.YieldToCandidateResolver, StepId: step.StepId);
                    case OpenerHookOutcome.CompleteOpener:
                        TransitionPhase(OpenerPhase.Completed, nowMs);
                        ClearActiveExecutionState();
                        return new OpenerStepDecision(OpenerStepDecisionKind.HandedBackToResolver);
                    case OpenerHookOutcome.Execute:
                        intent = hookResult.Intent;
                        break;
                    default:
                        return new OpenerStepDecision(OpenerStepDecisionKind.Wait, StepId: step.StepId);
                }
            }
            else if ((step.Action.Kind == OpenerActionRefKind.Command && !string.IsNullOrWhiteSpace(step.Action.CommandName))
                || (step.Action.Kind == OpenerActionRefKind.Potion && step.Action.CatalogIndex < 0))
            {
                var cmdName = step.Action.Kind == OpenerActionRefKind.Potion
                    ? FrameworkHostCommands.Potion
                    : step.Action.CommandName;
                return new OpenerStepDecision(OpenerStepDecisionKind.InvokeCommand, CommandName: cmdName, StepId: step.StepId);
            }
            else
            {
                intent = BuildStepIntent(step.Action, step.Target, step.Weave, in frame, "opener.combat");
                if (string.IsNullOrEmpty(intent.ActionKey.Value))
                {
                    AdvanceStep(nowMs);
                    continue;
                }
            }

            // 在提交前锁住本步预期意图（即使随后被手动 GCD OverwriteQueuedGcd 释放绑定也保留匹配依据）。
            _lastEvaluatedIntent = intent;

            // 与 v3 候选路径同源的只读环境预检（读条时限、凝视禁弧、危险位移、射程与视线）。
            var candidate = new Candidate(0, intent);
            var skipReason = ResolverCandidateGate.Evaluate(in frame, in hostState, in castGate, host, in candidate, out _);
            var castBlocked = skipReason == CandidateSkipReason.None && castGate.Blocks(callbackFrame, intent);
            if (skipReason != CandidateSkipReason.None || castBlocked)
            {
                // 优先尝试该步声明的 FallbackAction。
                if (step.FallbackAction is { IsValid: true } fallbackAction)
                {
                    var fbIntent = BuildStepIntent(fallbackAction, step.Target, step.Weave, in frame, "opener.fallback");
                    if (!string.IsNullOrEmpty(fbIntent.ActionKey.Value))
                    {
                        var fbCandidate = new Candidate(1, fbIntent);
                        if (ResolverCandidateGate.Evaluate(in frame, in hostState, in castGate, host, in fbCandidate, out _) == CandidateSkipReason.None
                            && !castGate.Blocks(callbackFrame, fbIntent))
                        {
                            _lastEvaluatedIntent = fbIntent;
                            return new OpenerStepDecision(OpenerStepDecisionKind.SubmitIntent, fbIntent, StepId: step.StepId);
                        }
                    }
                }

                // 严格等待模式仍遵守 ForceCancelCast/死亡/超时，不发生死锁；其他模式按 MechanicsYieldPolicy 协同。
                if (_program.FallbackMode == OpeningFallbackMode.StrictWait && !hostState.ForceCancelCast)
                {
                    if (TickStepTimeout(step, hostState, window, nowMs))
                        continue;
                    if (!IsActive)
                        return new OpenerStepDecision(OpenerStepDecisionKind.HandedBackToResolver);
                    return new OpenerStepDecision(OpenerStepDecisionKind.Wait, StepId: step.StepId);
                }

                switch (step.MechanicsYield)
                {
                    case MechanicsYieldPolicy.YieldToCandidateResolver:
                        var deltaMs = _lastYieldFrameAtMs > 0 && nowMs >= _lastYieldFrameAtMs
                            ? Math.Min(nowMs - _lastYieldFrameAtMs, 250L)
                            : 16L;
                        _lastYieldFrameAtMs = nowMs;
                        _mechanicsYieldAccumulatedMs += deltaMs;
                        _lastStepTickAtMs = nowMs; // 让渡期间暂停步骤超时计时。
                        if (_mechanicsYieldAccumulatedMs > _program.MaxMechanicsYieldMs)
                        {
                            TransitionPhase(OpenerPhase.HandedBack, nowMs);
                            ClearActiveExecutionState();
                            return new OpenerStepDecision(OpenerStepDecisionKind.HandedBackToResolver);
                        }
                        _isYieldingForMechanics = true;
                        return new OpenerStepDecision(OpenerStepDecisionKind.YieldToCandidateResolver, StepId: step.StepId);

                    case MechanicsYieldPolicy.PauseStepWait:
                    {
                        var pauseDeltaMs = _lastYieldFrameAtMs > 0 && nowMs >= _lastYieldFrameAtMs
                            ? Math.Min(nowMs - _lastYieldFrameAtMs, 250L)
                            : 16L;
                        _lastYieldFrameAtMs = nowMs;
                        _mechanicsYieldAccumulatedMs += pauseDeltaMs;
                        _lastStepTickAtMs = nowMs;
                        if (_mechanicsYieldAccumulatedMs > _program.MaxMechanicsYieldMs)
                        {
                            TransitionPhase(OpenerPhase.HandedBack, nowMs);
                            ClearActiveExecutionState();
                            return new OpenerStepDecision(OpenerStepDecisionKind.HandedBackToResolver);
                        }
                        // GCD 窗口开放时单帧让渡给常规候选 Resolver，防止受阻 oGCD 饿死 GCD 运转。
                        if (window.CanSubmitGcd)
                        {
                            _isYieldingForMechanics = true;
                            return new OpenerStepDecision(OpenerStepDecisionKind.YieldToCandidateResolver, StepId: step.StepId);
                        }
                        return new OpenerStepDecision(OpenerStepDecisionKind.Wait, StepId: step.StepId);
                    }

                    case MechanicsYieldPolicy.SkipStep:
                        AdvanceStep(nowMs);
                        continue;

                    case MechanicsYieldPolicy.HandBackToRotation:
                    default:
                        TransitionPhase(OpenerPhase.HandedBack, nowMs);
                        ClearActiveExecutionState();
                        return new OpenerStepDecision(OpenerStepDecisionKind.HandedBackToResolver);
                }
            }

            // 未受机制阻断：重置连续让渡帧时间基。
            _lastYieldFrameAtMs = 0L;

            // 步骤超时检查（仅当动作对应窗口可用且未受阻时累加预算）。
            if (TickStepTimeout(step, hostState, window, nowMs))
                continue;
            if (!IsActive)
                return new OpenerStepDecision(OpenerStepDecisionKind.HandedBackToResolver);

            return new OpenerStepDecision(OpenerStepDecisionKind.SubmitIntent, intent, StepId: step.StepId);
        }

        return new OpenerStepDecision(OpenerStepDecisionKind.Wait, StepId: ActiveStepId);
    }

    private bool ProcessManualReceipts(in CombatFrame frame, IRotationCallbackHost? rotation, long nowMs)
    {
        if (_program is null)
            return false;

        var ttlMs = Math.Clamp(frame.ExecutionWindow.GcdDurationMs ?? 2_500L, MinReceiptTtlMs, MaxReceiptTtlMs);
        var stateChanged = false;
        var catalog = rotation?.ActionCatalog ?? ActionCatalog.Empty;

        for (var iteration = 0; iteration < ReceiptCapacity; iteration++)
        {
            var nextIndex = -1;
            var minSequence = ulong.MaxValue;
            for (var i = 0; i < ReceiptCapacity; i++)
            {
                ref var candidate = ref _receipts[i];
                if (!candidate.HasConfirmation || candidate.Consumed)
                    continue;

                var age = nowMs - candidate.ConfirmedAtMs;
                if (age < 0 || age > ttlMs)
                {
                    candidate = default;
                    continue;
                }

                if (candidate.Sequence < minSequence)
                {
                    minSequence = candidate.Sequence;
                    nextIndex = i;
                }
            }

            if (nextIndex < 0)
                break;

            ref var slot = ref _receipts[nextIndex];

            if (_phase == OpenerPhase.Countdown && _activeTrack is not null)
            {
                var matchedIdx = FindMatchingCountdownStep(_activeTrack.Steps, _stepIndex, in slot, in frame, catalog);
                if (matchedIdx >= 0)
                {
                    slot.Consumed = true;
                    MarkStepSatisfied(matchedIdx);
                    if (matchedIdx == _stepIndex)
                        AdvanceStep(nowMs);
                    stateChanged = true;
                }
                else if (slot.Lane == ActionLane.Ogcd)
                {
                    // 无关手动 oGCD：暂停步计时，不中止倒计时起手。
                    _lastStepTickAtMs = nowMs;
                    slot.Consumed = true;
                }
                else
                {
                    // 倒计时期间手动打出非匹配敌对 GCD（提前拉怪）：保留收据并进入进战起手。
                    if (slot.TargetId is > 0 and var tid && tid != frame.Player.ObjectId)
                    {
                        EnterCombatOpening(_program, _program.EarlyPullEntryStepIndex, nowMs, preserveReceipts: true);
                        stateChanged = true;
                        break;
                    }
                    slot.Consumed = true;
                }
            }
            else if (_phase == OpenerPhase.CombatOpening)
            {
                var steps = _program.OpeningSteps;
                if (_stepIndex >= steps.Length)
                    break;

                // 1) 优先匹配当前步（包括 _lastEvaluatedIntent，修复 OverwriteQueuedGcd 竞争）。
                if (MatchesCurrentOpeningStep(steps[_stepIndex], in slot, in frame, catalog))
                {
                    slot.Consumed = true;
                    _boundAttemptId = null;
                    _awaitingStepConfirmation = false;
                    _lastStepConfirmedAtMs = nowMs;
                    AdvanceStep(nowMs);
                    stateChanged = true;
                    continue;
                }

                // 2) 前瞻匹配 N+1 .. min(N+4, end) 的已预设步骤（如玩家提前双插下一步能力技）。
                var lookaheadMax = Math.Min(steps.Length - 1, _stepIndex + LookaheadSteps);
                var lookaheadIdx = -1;
                for (var k = _stepIndex + 1; k <= lookaheadMax; k++)
                {
                    if (!IsStepSatisfied(k) && MatchesOpeningStepAction(steps[k], in slot, in frame, catalog))
                    {
                        lookaheadIdx = k;
                        break;
                    }
                }

                if (lookaheadIdx >= 0)
                {
                    if (slot.Lane == ActionLane.Ogcd)
                    {
                        slot.Consumed = true;
                        MarkStepSatisfied(lookaheadIdx);
                        _lastStepTickAtMs = nowMs;
                        stateChanged = true;
                        continue;
                    }

                    // 手动 GCD 命中后续步骤：按当前步 ManualDeviationPolicy 决定是否重同步。
                    var devPolicy = steps[_stepIndex].ManualDeviation;
                    slot.Consumed = true;
                    if (devPolicy == ManualDeviationPolicy.ResyncToLaterStep)
                    {
                        for (var s = _stepIndex; s <= lookaheadIdx; s++)
                            MarkStepSatisfied(s);
                        _stepIndex = lookaheadIdx + 1;
                        _boundAttemptId = null;
                        _awaitingStepConfirmation = false;
                        _lastEvaluatedIntent = null;
                        _retryCount = 0;
                        _stepTimeoutElapsedMs = 0L;
                        _stepStartedAtMs = nowMs;
                        _lastStepTickAtMs = nowMs;
                        _cycleHoldConsumedStepIndex = -1;
                        stateChanged = true;
                        continue;
                    }
                    if (devPolicy == ManualDeviationPolicy.PauseAndResume)
                    {
                        _pauseInsertedGcdCount++;
                        if (_pauseInsertedGcdCount <= _program.MaxPauseInsertedGcds)
                        {
                            _lastStepTickAtMs = nowMs;
                            stateChanged = true;
                            continue;
                        }
                    }
                    // 默认 HandBackToRotation（或超限退化）：当帧零空档交还常规循环。
                    TransitionPhase(OpenerPhase.HandedBack, nowMs);
                    ClearActiveExecutionState();
                    return true;
                }

                // 3) 未命中任何步骤：无关手动 oGCD 暂停步计时绝不中止；不匹配手动 GCD 按 ManualDeviationPolicy 处理。
                slot.Consumed = true;
                if (slot.Lane == ActionLane.Ogcd)
                {
                    _lastStepTickAtMs = nowMs;
                    continue;
                }

                var policy = steps[_stepIndex].ManualDeviation;
                if (policy == ManualDeviationPolicy.PauseAndResume)
                {
                    _pauseInsertedGcdCount++;
                    if (_pauseInsertedGcdCount <= _program.MaxPauseInsertedGcds)
                    {
                        _lastStepTickAtMs = nowMs;
                        stateChanged = true;
                        continue;
                    }
                }

                // 默认 HandBackToRotation（以及 ResyncToLaterStep 未命中或 PauseAndResume 超上限）：立即交还常规循环。
                TransitionPhase(OpenerPhase.HandedBack, nowMs);
                ClearActiveExecutionState();
                return true;
            }
        }

        return stateChanged;
    }

    private bool MatchesCurrentOpeningStep(CompiledOpeningStep step, in ManualReceiptSlot slot, in CombatFrame frame, ActionCatalog catalog)
    {
        if (_lastEvaluatedIntent is { } expected && MatchesIntent(in expected, in slot, in frame, catalog))
            return true;
        return MatchesOpeningStepAction(step, in slot, in frame, catalog);
    }

    private static bool MatchesOpeningStepAction(CompiledOpeningStep step, in ManualReceiptSlot slot, in CombatFrame frame, ActionCatalog catalog)
    {
        if (MatchesCompiledAction(step.Action, in slot, in frame, catalog))
            return true;
        if (step.FallbackAction is { IsValid: true } fallback && MatchesCompiledAction(fallback, in slot, in frame, catalog))
            return true;
        return false;
    }

    private int FindMatchingCountdownStep(CompiledCountdownStep[] steps, int startIndex, in ManualReceiptSlot slot, in CombatFrame frame, ActionCatalog catalog)
    {
        if (startIndex < steps.Length && _lastEvaluatedIntent is { } expected && MatchesIntent(in expected, in slot, in frame, catalog))
            return startIndex;
        var end = Math.Min(steps.Length - 1, startIndex + LookaheadSteps);
        for (var i = startIndex; i <= end; i++)
        {
            if (!IsStepSatisfied(i) && MatchesCompiledAction(steps[i].Action, in slot, in frame, catalog))
                return i;
        }
        return -1;
    }

    private static bool MatchesCompiledAction(in CompiledOpenerAction action, in ManualReceiptSlot slot, in CombatFrame frame, ActionCatalog catalog)
    {
        switch (action.Kind)
        {
            case OpenerActionRefKind.ActionCatalogKey:
            case OpenerActionRefKind.Potion:
                if (!string.IsNullOrEmpty(action.ActionKey.Value) && slot.CanonicalKey == action.ActionKey)
                    return true;
                if (action.RawActionId != 0u && slot.ActualId == action.RawActionId)
                    return true;
                if (FrameQuery.Action(in frame, action.ActionKey) is { } state
                    && (state.CanonicalId == slot.ActualId || state.ResolvedId == slot.ActualId))
                    return true;
                if (catalog.TryGetEntry(action.ActionKey, out var entry)
                    && (entry.CanonicalId == slot.ActualId || entry.AoeReplacementId == slot.ActualId || entry.AreaDamageReplacementId == slot.ActualId))
                    return true;
                return false;

            case OpenerActionRefKind.RawActionId:
                return action.RawActionId != 0u && slot.ActualId == action.RawActionId;

            default:
                return false;
        }
    }

    private static bool MatchesIntent(in ActionIntent expected, in ManualReceiptSlot slot, in CombatFrame frame, ActionCatalog catalog)
    {
        if (!string.IsNullOrEmpty(expected.ActionKey.Value) && slot.CanonicalKey == expected.ActionKey)
            return true;
        if (FrameQuery.Action(in frame, expected.ActionKey) is { } state
            && (state.CanonicalId == slot.ActualId || state.ResolvedId == slot.ActualId))
            return true;
        return catalog.TryGetEntry(expected.ActionKey, out var entry)
            && (entry.CanonicalId == slot.ActualId || entry.AoeReplacementId == slot.ActualId || entry.AreaDamageReplacementId == slot.ActualId);
    }

    private bool IsCountdownTriggerReached(
        CompiledCountdownStep step,
        in CombatFrame frame,
        in ExecutionHostState hostState,
        IMemApiAction? actions,
        long? remainingMs,
        bool pullWindowOpen,
        long nowMs)
    {
        switch (step.TriggerKind)
        {
            case CountdownTriggerKind.FixedWindow:
                return remainingMs is { } remFixed && remFixed <= step.TriggerAtRemainingMs;

            case CountdownTriggerKind.DynamicPrecast:
                if (remainingMs is not { } remPrecast)
                    return pullWindowOpen;
                var castTimeMs = ResolveStepCastTimeMs(step.Action, in frame, actions);
                var triggerAtMs = castTimeMs + (long)MathF.Ceiling(Math.Max(0f, hostState.LatencyMs)) + step.SafetyMarginMs + step.TriggerAtRemainingMs;
                return remPrecast <= triggerAtMs;

            case CountdownTriggerKind.AfterPreviousStep:
                if (_stepIndex == 0)
                    return remainingMs is >= 0;
                return _lastStepConfirmedAtMs != long.MinValue && nowMs - _lastStepConfirmedAtMs >= step.TriggerAtRemainingMs;

            case CountdownTriggerKind.AtPull:
                return pullWindowOpen
                    || frame.Encounter.InCombat == true
                    || (remainingMs is { } remPull && remPull <= Math.Max(100L, step.TriggerAtRemainingMs));

            default:
                return false;
        }
    }

    private static long ResolveStepCastTimeMs(in CompiledOpenerAction action, in CombatFrame frame, IMemApiAction? actions)
    {
        if (action.Kind == OpenerActionRefKind.ActionCatalogKey)
        {
            var state = FrameQuery.Action(in frame, action.ActionKey);
            if (state?.CastTimeMs is > 0 and var stateCastMs)
                return stateCastMs;
            if (state?.ResolvedId is > 0 and var resolvedId && actions is not null)
                return Math.Max(0L, actions.GetCastTimeMs(resolvedId));
        }
        if (action.RawActionId != 0u && actions is not null)
            return Math.Max(0L, actions.GetCastTimeMs(action.RawActionId));
        return 0L;
    }

    private static bool EvaluateCondition(in OpenerCondition condition, in CombatFrame frame, IRotationCallbackHost? rotation) =>
        condition.Kind switch
        {
            OpenerConditionKind.None => true,
            OpenerConditionKind.HasStatus => FrameQuery.HasPlayerStatus(in frame, condition.StatusId),
            OpenerConditionKind.MissingStatus => !FrameQuery.HasPlayerStatus(in frame, condition.StatusId),
            OpenerConditionKind.ActionReady => FrameQuery.ActionReady(in frame, condition.ActionKey),
            // 起手豁免时间轴 0..5s AllowBurstWindow 禁爆发锁；仅在用户显式关闭全局爆发时跳过。
            OpenerConditionKind.BurstEnabled => !frame.BurstDisabled,
            OpenerConditionKind.PotionEnabled => frame.AutoPotionEnabled && !frame.BurstDisabled,
            OpenerConditionKind.AoeCountAtLeast => CountHostileEntities(in frame) >= condition.Threshold,
            OpenerConditionKind.SettingBoolTrue => !string.IsNullOrEmpty(condition.SettingKey)
                && rotation?.SettingsValues is { } settings
                && settings.TryGetValue(condition.SettingKey, out var val)
                && val.Kind == SettingValueKind.Bool
                && val.Bool,
            OpenerConditionKind.Hook => true,
            _ => true
        };

    private static int CountHostileEntities(in CombatFrame frame)
    {
        var count = 0;
        var entities = frame.Entities.Span;
        for (var i = 0; i < entities.Length; i++)
        {
            if (entities[i].IsHostile == true && entities[i].IsDead != true && entities[i].IsTargetable != false && !entities[i].IsInvincible)
                count++;
        }
        return count;
    }

    private OpenerHookResult InvokeStepHook(
        OpenerStepHook hook,
        OpenerSourceKind sourceKind,
        string sourceOpenerId,
        string trackId,
        ICombatFrame callbackFrame,
        IRotationCallbackHost? rotation,
        string stepId,
        long epoch)
    {
        if (rotation is not null)
        {
            return rotation.InvokeOpenerHook(
                sourceOpenerId,
                sourceKind,
                trackId,
                stepId,
                callbackFrame,
                _stepIndex,
                _gcdElapsedCount,
                _phase,
                epoch,
                directHook: hook);
        }

        var context = new OpenerStepContext(
            callbackFrame,
            new DecisionSettingsRead(null),
            _stepIndex,
            stepId,
            _gcdElapsedCount,
            _phase,
            epoch,
            new InvocationIdentity(default, InvocationKind.OpenerHook, stepId));
        try
        {
            return hook(in context);
        }
        catch
        {
            return OpenerHookResult.CompleteOpener;
        }
    }

    private static ActionIntent BuildStepIntent(
        in CompiledOpenerAction action,
        in OpenerTargetSpec targetSpec,
        WeaveTiming weave,
        in CombatFrame frame,
        string source)
    {
        var target = ResolveTarget(in targetSpec, in frame);
        return new ActionIntent(
            action.ActionKey,
            action.ResolvedKind,
            action.ResolvedLane,
            target,
            weave,
            Source: source)
        {
            OgcdWeavePolicy = action.ResolvedLane == ActionLane.Ogcd ? OgcdWeavePolicy.AllowIdle : OgcdWeavePolicy.Standard,
            Origin = ExecutionOrigin.Routine
        };
    }

    private static ActionTarget ResolveTarget(in OpenerTargetSpec spec, in CombatFrame frame) =>
        spec.Kind switch
        {
            OpenerTargetKind.Self => ActionTarget.Self,
            OpenerTargetKind.CurrentTarget => ActionTarget.CurrentTarget,
            OpenerTargetKind.Boss => FindBossObjectId(in frame) is > 0 and var bossId
                ? ActionTarget.ForObjectId(bossId)
                : ActionTarget.CurrentTarget,
            OpenerTargetKind.PartyPosition => FindPartyPositionObjectId(in frame, spec.PartySlot) is > 0 and var partyId
                ? ActionTarget.ForObjectId(partyId)
                : ActionTarget.Self,
            OpenerTargetKind.GroundOnSelf => frame.Player.PositionYalms is { } playerPos
                ? ActionTarget.ForLocation(playerPos)
                : ActionTarget.Self,
            OpenerTargetKind.GroundOnTarget => FrameQuery.TryCurrentEntity(in frame, out var target) && target.PositionYalms is { } targetPos
                ? ActionTarget.ForLocation(targetPos)
                : ActionTarget.CurrentTarget,
            _ => ActionTarget.CurrentTarget
        };

    private static ulong FindBossObjectId(in CombatFrame frame)
    {
        var entities = frame.Entities.Span;
        for (var i = 0; i < entities.Length; i++)
        {
            if (entities[i].IsBoss == true && entities[i].IsDead != true && entities[i].IsTargetable != false)
                return entities[i].ObjectId;
        }
        return frame.CurrentTarget.ObjectId ?? 0UL;
    }

    private static ulong FindPartyPositionObjectId(in CombatFrame frame, PartyPosition slot)
    {
        if (slot == PartyPosition.None)
            return frame.Player.ObjectId;
        var party = frame.Party.Span;
        var targetIndex = (int)slot - 1;
        if ((uint)targetIndex < (uint)party.Length && party[targetIndex].ObjectId != 0UL)
            return party[targetIndex].ObjectId;
        return frame.Player.ObjectId;
    }

    private bool TickStepTimeout(CompiledOpeningStep step, in ExecutionHostState hostState, in ExecutionWindow window, long nowMs)
    {
        var canAct = step.Action.ResolvedLane == ActionLane.Gcd ? window.CanSubmitGcd : window.OgcdQueueOpen;
        if (canAct && _lastStepTickAtMs > 0 && nowMs > _lastStepTickAtMs)
            _stepTimeoutElapsedMs += Math.Min(nowMs - _lastStepTickAtMs, 250L);
        _lastStepTickAtMs = nowMs;

        if (_stepTimeoutElapsedMs < step.StepTimeoutMs)
            return false;

        HandleStepFailure(nowMs, isItemOrPotion: step.Action.ResolvedKind is ActionKind.Item or ActionKind.Potion);
        return true;
    }

    private void HandleStepFailure(long nowMs, bool isItemOrPotion)
    {
        if (isItemOrPotion)
        {
            AdvanceStep(nowMs);
            return;
        }

        OpenerStepFailurePolicy policy;
        int maxRetries;
        if (_phase == OpenerPhase.Countdown && _activeTrack is not null && (uint)_stepIndex < (uint)_activeTrack.Steps.Length)
        {
            policy = _activeTrack.Steps[_stepIndex].FailurePolicy;
            maxRetries = _activeTrack.Steps[_stepIndex].MaxRetries;
        }
        else if (_phase == OpenerPhase.CombatOpening && _program is not null && (uint)_stepIndex < (uint)_program.OpeningSteps.Length)
        {
            policy = _program.OpeningSteps[_stepIndex].FailurePolicy;
            maxRetries = _program.OpeningSteps[_stepIndex].MaxRetries;
        }
        else
        {
            TransitionPhase(OpenerPhase.HandedBack, nowMs);
            ClearActiveExecutionState();
            return;
        }

        switch (policy)
        {
            case OpenerStepFailurePolicy.Retry when _retryCount < maxRetries:
                _retryCount++;
                _stepTimeoutElapsedMs = 0L;
                _lastStepTickAtMs = nowMs;
                return;

            case OpenerStepFailurePolicy.Skip:
                AdvanceStep(nowMs);
                return;

            default:
                TransitionPhase(OpenerPhase.HandedBack, nowMs);
                ClearActiveExecutionState();
                return;
        }
    }

    private void StartCountdown(CompiledCountdownTrack track, long nowMs)
    {
        ClearActiveExecutionState();
        ClearReceipts();
        _activeTrack = track;
        _stepIndex = 0;
        _stepStartedAtMs = nowMs;
        _lastStepTickAtMs = nowMs;
        _lastStepConfirmedAtMs = nowMs;
        _completedAtMs = null;
        TransitionPhase(OpenerPhase.Countdown, nowMs);
    }

    private void EnterCombatOpening(CompiledOpenerProgram program, int startIndex, long nowMs, bool preserveReceipts)
    {
        if (!preserveReceipts)
            ClearReceipts();
        ClearActiveExecutionState();
        _completedForCurrentFight = true;

        var clampedStart = Math.Clamp(startIndex, 0, program.OpeningSteps.Length);
        if (!program.HasCombatOpening || clampedStart >= program.OpeningSteps.Length)
        {
            TransitionPhase(OpenerPhase.Completed, nowMs);
            return;
        }

        _stepIndex = clampedStart;
        _combatOpeningStartedAtMs = nowMs;
        _stepStartedAtMs = nowMs;
        _lastStepTickAtMs = nowMs;
        _lastStepConfirmedAtMs = nowMs;
        _gcdElapsedCount = 0;
        _pauseInsertedGcdCount = 0;
        _mechanicsYieldAccumulatedMs = 0L;
        _lastYieldFrameAtMs = 0L;
        _completedAtMs = null;
        TransitionPhase(OpenerPhase.CombatOpening, nowMs);
    }

    private void AdvanceStep(long nowMs)
    {
        _stepIndex++;
        _retryCount = 0;
        _stepTimeoutElapsedMs = 0L;
        _stepStartedAtMs = nowMs;
        _lastStepTickAtMs = nowMs;
        _boundAttemptId = null;
        _awaitingStepConfirmation = false;
        _lastEvaluatedIntent = null;
        _cycleHoldConsumedStepIndex = -1;
        _cycleHoldGcdCycle = -1;
        _pauseInsertedGcdCount = 0;

        if (_phase == OpenerPhase.CombatOpening && _program is not null)
        {
            SkipSatisfiedSteps(_program.OpeningSteps.Length);
            if (_stepIndex >= _program.OpeningSteps.Length)
            {
                TransitionPhase(OpenerPhase.Completed, nowMs);
                ClearActiveExecutionState();
            }
        }
    }

    private void SkipSatisfiedSteps(int length)
    {
        while (_stepIndex < length && IsStepSatisfied(_stepIndex))
            _stepIndex++;
    }

    private bool IsStepSatisfied(int index)
        => (uint)index < 64u && (_satisfiedMask & (1UL << index)) != 0UL;

    private void MarkStepSatisfied(int index)
    {
        if ((uint)index < 64u)
            _satisfiedMask |= 1UL << index;
    }

    private void TransitionPhase(OpenerPhase next, long nowMs)
    {
        if (_phase == next)
            return;
        _phase = next;
        if (next is OpenerPhase.Completed or OpenerPhase.HandedBack)
            _completedAtMs = nowMs;
        if (_phase != _lastNotifiedPhase)
        {
            _lastNotifiedPhase = _phase;
            _pendingPhaseChangedEvent = true;
        }
    }

    private void ClearActiveExecutionState()
    {
        _activeTrack = null;
        _stepIndex = 0;
        _satisfiedMask = 0UL;
        _retryCount = 0;
        _stepTimeoutElapsedMs = 0L;
        _lastStepTickAtMs = 0L;
        _lastStepConfirmedAtMs = long.MinValue;
        _boundAttemptId = null;
        _awaitingStepConfirmation = false;
        _lastEvaluatedIntent = null;
        _cycleHoldGcdCycle = -1;
        _cycleHoldConsumedStepIndex = -1;
        _mechanicsYieldAccumulatedMs = 0L;
        _lastYieldFrameAtMs = 0L;
        _isYieldingForMechanics = false;
        _pauseInsertedGcdCount = 0;
    }

    private ref ManualReceiptSlot AllocateReceiptSlot()
    {
        // 优先复用空闲或已消费槽位，再按环形指针覆写最旧槽位。
        for (var i = 0; i < ReceiptCapacity; i++)
        {
            ref var candidate = ref _receipts[i];
            if (!candidate.HasPending && (!candidate.HasConfirmation || candidate.Consumed))
                return ref candidate;
        }
        var idx = _receiptWriteCursor % ReceiptCapacity;
        _receiptWriteCursor = (idx + 1) % ReceiptCapacity;
        return ref _receipts[idx];
    }

    private void PruneExpiredReceipts(long nowMs, long? gcdDurationMs)
    {
        var ttlMs = Math.Clamp(gcdDurationMs ?? 2_500L, MinReceiptTtlMs, MaxReceiptTtlMs);
        for (var i = 0; i < ReceiptCapacity; i++)
        {
            ref var slot = ref _receipts[i];
            if (slot.HasConfirmation && (slot.Consumed || nowMs - slot.ConfirmedAtMs > ttlMs))
                slot = default;
        }
    }

    private void ClearReceipts()
    {
        for (var i = 0; i < ReceiptCapacity; i++)
            _receipts[i] = default;
        _receiptWriteCursor = 0;
    }
}
