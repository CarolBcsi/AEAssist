using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.CombatRoutine;

// resolver lane 的扫描：Always → Gcd → Ogcd 队列（队列开放才参与）；声明序即优先级，首个 Execute 短路。
//
// 帧视图由调用方（CombatScheduler）持有并每帧刷新一次，这里只借它传给回调——每帧构造一次、
// 每次按值传一个八百多字节的帧是调度器早先特意消掉的成本，别在这里退回去。
//
// v3 候选键只在普通战斗循环内走候选路径：每个键只调用一次 BuildCandidates，绝不并行调用旧 Resolve；
// 0 项按 NoDecision 继续，非法批次整批拒绝且不执行部分结果；全部候选被环境预检跳过则结束本帧新动作。
internal sealed class ResolverLaneRunner(SchedulerDiagnostics diagnostics)
{
    private readonly ResolverDirectory _resolvers = new();

    // 当前 resolver 目录归属哪个 rotation（供会话同步判断）。
    public IRotationCallbackHost? Owner => _resolvers.Owner;

    internal ResolverGcdRejectionGuard GcdRejections { get; } = new();

    public void Reset()
    {
        _resolvers.Reset();
        GcdRejections.Reset();
    }

    // 脱战优先运行 Pull 准备队列，授权后按原顺序追加常规队列。
    public ResolverResolution Resolve(
        IRotationCallbackHost rotation,
        FrameView callbackFrame,
        long epoch,
        in ExecutionWindow window,
        in CombatFrame candidateFrame,
        in ExecutionHostState hostState,
        IActionExecutionHost? host,
        bool allowCandidatePath,
        bool outOfCombat = false,
        bool allowProactiveAttack = false,
        CastSubmissionGate castGate = default)
    {
        if (outOfCombat && !window.CanSubmitGcd && !window.CanSubmitOgcd && !window.CanSubmitIdleOgcd)
            return ResolverResolution.None;

        _resolvers.Ensure(rotation);
        Span<ResolverLane> lanes = stackalloc ResolverLane[4];
        var laneCount = 0;
        if (outOfCombat)
            lanes[laneCount++] = ResolverLane.Pull;
        if (!outOfCombat || allowProactiveAttack && CanEngage(callbackFrame))
        {
            lanes[laneCount++] = ResolverLane.Always;
            if (window.CanSubmitGcd) lanes[laneCount++] = ResolverLane.Gcd;
            if (window.CanSubmitOgcd) lanes[laneCount++] = ResolverLane.Ogcd;
        }
        for (var laneIndex = 0; laneIndex < laneCount; laneIndex++)
        {
            var proactive = outOfCombat && lanes[laneIndex] != ResolverLane.Pull;
            var laneRegistrations = _resolvers.ForLane(lanes[laneIndex]);
            var filterGcd = lanes[laneIndex] == ResolverLane.Gcd && !outOfCombat && GcdRejections.HasRefusals;
            for (var index = 0; index < laneRegistrations.Length; index++)
            {
                var registration = laneRegistrations[index];

                diagnostics.NoteRuleEvaluated();

                // 候选键在普通战斗循环及起手机制让渡帧（allowCandidatePath=true）时生效。
                if (allowCandidatePath && !outOfCombat
                    && registration.Lane is ResolverLane.Gcd or ResolverLane.Ogcd)
                {
                    var supportsCandidates = false;
                    try
                    {
                        supportsCandidates = rotation.SupportsCandidates(registration.Key);
                    }
                    catch (Exception exception)
                    {
                        diagnostics.RecordResolverError(registration.Key, exception.GetType().Name);
                        diagnostics.EmitResolverFault(registration.Key, exception, callbackFrame.Header.SampledAtMs);
                    }

                    if (supportsCandidates)
                    {
                        var candidateResolution = ResolveCandidates(
                            rotation, registration, callbackFrame, epoch, in candidateFrame, in hostState, host, in castGate, filterGcd);
                        if (candidateResolution.StopFrame || candidateResolution.Intent.HasValue)
                            return candidateResolution;
                        // v3 候选已启用：NoDecision / 整批拒绝都只继续扫描下一条规则，不回退调用该键旧 handler。
                        continue;
                    }
                }

                ResolverResult result;
                try
                {
                    if (proactive) callbackFrame.IsProactiveAttack = true;
                    if (filterGcd) callbackFrame.GcdRejections = GcdRejections;
                    result = rotation.Resolve(callbackFrame, registration.Key, epoch);
                }
                catch (Exception exception)
                {
                    // 异常隔离：失败视为 NoDecision，仅记录诊断，不影响后续候选。
                    diagnostics.RecordResolverError(registration.Key, exception.GetType().Name);
                    // 只写进 Record 那个没人读的环形缓冲的话，一个每帧抛异常的 ACR，
                    // 日志文件里一个字都没有，排查的人只能看到"什么都没发生"。
                    diagnostics.EmitResolverFault(registration.Key, exception, callbackFrame.Header.SampledAtMs);
                    result = ResolverResult.NoDecision;
                }
                finally
                {
                    if (filterGcd) callbackFrame.GcdRejections = null;
                    if (proactive) callbackFrame.IsProactiveAttack = false;
                }
                if (filterGcd && result.Outcome == ResolverOutcome.Execute && GcdRejections.ShouldSkip(callbackFrame, result.Intent))
                    continue;
                if (proactive && result.Outcome == ResolverOutcome.Execute
                    && !AllowsProactiveIntent(callbackFrame, result.Intent, rotation.ActionCatalog))
                    continue;
                if (outOfCombat && result.Outcome == ResolverOutcome.Execute
                    && (result.Intent.Lane == ActionLane.Utility || !ExecutionWindowGates.Allows(result.Intent, window)))
                    continue;
                if (result.Outcome == ResolverOutcome.Execute &&
                    (CombatActionToggleGate.RejectionReason(callbackFrame, result.Intent, rotation.ActionCatalog,
                        preparationOnly: outOfCombat && !allowProactiveAttack) != ErrorCode.None
                     || castGate.Blocks(callbackFrame, result.Intent)))
                    continue;
                if (result.Outcome != ResolverOutcome.NoDecision)
                {
                    diagnostics.RecordResolver(registration.Key, result.Outcome);
                    diagnostics.NoteRuleDecided();
                }

                if (result.Outcome == ResolverOutcome.StopForFrame)
                    return new ResolverResolution(null, true);
                if (result.Outcome == ResolverOutcome.StopLane)
                    break;
                if (result.Outcome == ResolverOutcome.Execute)
                {
                    return new ResolverResolution(result.Intent, false);
                }
            }
        }

        return ResolverResolution.None;
    }

    // An empty result continues the scan without falling back to the legacy resolver.
    private ResolverResolution ResolveCandidates(
        IRotationCallbackHost rotation,
        ResolverRegistration registration,
        FrameView callbackFrame,
        long epoch,
        in CombatFrame candidateFrame,
        in ExecutionHostState hostState,
        IActionExecutionHost? host,
        in CastSubmissionGate castGate,
        bool filterGcd)
    {
        CandidateBuildResult build;
        try
        {
            if (filterGcd) callbackFrame.GcdRejections = GcdRejections;
            build = rotation.BuildCandidates(callbackFrame, registration.Key, epoch);
        }
        catch (Exception exception)
        {
            diagnostics.RecordResolverError(registration.Key, exception.GetType().Name);
            diagnostics.EmitResolverFault(registration.Key, exception, callbackFrame.Header.SampledAtMs);
            return ResolverResolution.None;
        }
        finally
        {
            if (filterGcd) callbackFrame.GcdRejections = null;
        }

        switch (build.Outcome)
        {
            case CandidateBuildOutcome.Unsupported:
                diagnostics.RecordResolverError(registration.Key, "CandidateBuildUnsupported");
                return ResolverResolution.None;
            case CandidateBuildOutcome.NoCandidates:
                return ResolverResolution.None;
            case CandidateBuildOutcome.Invalid:
                diagnostics.RecordCandidateBatchRejected(registration.Key, "InvalidBatch");
                return ResolverResolution.None;
            case CandidateBuildOutcome.Rejected:
                diagnostics.RecordResolverError(registration.Key, "CandidateBuildRejected");
                return ResolverResolution.None;
            case CandidateBuildOutcome.Faulted:
                diagnostics.RecordResolverError(registration.Key, "CandidateBuildFaulted");
                diagnostics.RecordCandidateBatchRejected(registration.Key, "Faulted");
                return ResolverResolution.None;
            case CandidateBuildOutcome.Candidates:
                break;
            default:
                diagnostics.RecordResolverError(registration.Key, "CandidateBuildUnknown");
                return ResolverResolution.None;
        }

        ref readonly var batch = ref CandidateBuildResult.GetBatch(in build);
        if (batch.Count == 0)
            return ResolverResolution.None;
        var batchError = ResolverCandidateGate.ValidateBatch(in batch, registration.Lane, rotation.ActionCatalog);
        if (batchError != CandidateWriteError.None)
        {
            diagnostics.RecordResolverError(registration.Key, "CandidateBatchInvalid");
            diagnostics.RecordCandidateBatchRejected(registration.Key, batchError);
            return ResolverResolution.None;
        }

        var firstReason = CandidateSkipReason.None;
        var firstTargetObjectId = 0UL;
        var outOfRangeEvidenceCount = 0;
        var envSkippedCount = 0;
        for (var candidateIndex = 0; candidateIndex < batch.Count; candidateIndex++)
        {
            ref readonly var candidate = ref CandidateBatch.GetReference(in batch, candidateIndex);
            if (filterGcd && GcdRejections.ShouldSkip(callbackFrame, candidate.Intent))
                continue;
            var skipReason = ResolverCandidateGate.Evaluate(
                in candidateFrame, in hostState, in castGate, host, in candidate, out var targetObjectId);
            if (skipReason == CandidateSkipReason.None)
            {
                diagnostics.NoteRuleDecided();
                diagnostics.RecordCandidateSelected(registration.Key, candidate.LocalId);
                return ResolverResolution.Selected(registration.Key, in candidate);
            }

            diagnostics.RecordCandidateSkipped(registration.Key, candidate.LocalId, skipReason);
            if (envSkippedCount == 0)
            {
                firstReason = skipReason;
                firstTargetObjectId = targetObjectId;
            }
            envSkippedCount++;
            if (skipReason == CandidateSkipReason.TargetOutOfRange)
                outOfRangeEvidenceCount++;
        }

        // 所有候选均被 GCD 拒绝退避跳过（无环境预检拒绝）：继续扫描备选规则，防止候选路径死循环。
        if (envSkippedCount == 0)
            return ResolverResolution.None;

        // 合法非空批次全部被环境预检排除：本帧结束新动作选择，不回退旧 handler 或低优先规则。
        diagnostics.NoteRuleDecided();
        var evidence = firstReason == CandidateSkipReason.TargetOutOfRange && outOfRangeEvidenceCount == 1
            ? new CandidateEngageEvidence(CandidateEngageNeedKind.OutOfRange, firstTargetObjectId)
            : default;
        return new ResolverResolution { StopFrame = true, EngageEvidence = evidence };
    }

    private static bool CanEngage(FrameView frame) =>
        frame.Encounter.IsPvp != true && frame.Player.IsDead != true
        && FrameQuery.TryCurrentEntity(frame, out var target)
        && target is { IsHostile: true, IsInvincible: false, HasIgnoreMarker: false }
        && TargetSelection.Admit(frame, target.ObjectId) == TargetAdmission.Admitted
        && (frame.Player.Role != JobRole.Tank || !TargetSelection.IsDungeonTrashPhase(frame.Encounter)
            || target.IsBoss == true || target.IsDummy == true);

    // 脱战不借自动选敌换目标，也不启动爆发或使用药品。保留自身连段、舞步和印等准备动作。
    private static bool AllowsProactiveIntent(FrameView frame, in ActionIntent intent, ActionCatalog? catalog)
    {
        if (catalog is null || intent.Kind is not (ActionKind.Gcd or ActionKind.Ogcd))
            return false;
        if (intent.Target.Kind != ActionTargetKind.Self && intent.Target.Kind != ActionTargetKind.CurrentTarget
            && !(intent.Target.Kind == ActionTargetKind.ObjectId && (intent.Target.Value == frame.CurrentTarget.ObjectId
                || intent.Target.Value == frame.Player.ObjectId)))
            return false;
        return catalog.TryGetEntry(intent.ActionKey, out var entry)
            && !CombatActionToggleGate.RequiresBurst(entry);
    }
}
