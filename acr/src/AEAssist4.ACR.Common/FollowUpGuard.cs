using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.ACR.Common;

/// <summary>
/// 零分配状态过渡防重放守卫：在核心爆发/变形触发技已提交或刚由手动/外部原生热栏按出、
/// 但服务端对应 Buff 状态尚未落地前的宽限期内阻止重复施放或切回旧分支；
/// 一旦后续消费技已打出或触发尝试终态失败，立即解除等待。
/// </summary>
public static class FollowUpGuard
{
    /// <summary>
    /// 判断触发动作是否正处于“已激活、等待目标状态落地”的宽限期内（无后续消费技列表，零堆分配）。
    /// </summary>
    public static bool IsAwaitingStatus(
        ICombatFrame frame,
        in ActionCatalogEntry trigger,
        long graceMs,
        bool allowCooldown = false) =>
        IsAwaitingStatusCore(frame, in trigger, graceMs, default, default, allowCooldown);

    /// <summary>
    /// 判断触发动作是否正处于“已激活、等待目标状态落地”的宽限期内（按动作目录条目集合排除已打出的后续消费技，零堆分配）。
    /// 同时识别规范 <see cref="ActionCatalogKey"/>、实际/替换动作 ID 与 <see cref="ExecutionOrigin.HostManualExternal"/> 外部原生触发。
    /// </summary>
    public static bool IsAwaitingStatus(
        ICombatFrame frame,
        in ActionCatalogEntry trigger,
        long graceMs,
        ReadOnlySpan<ActionCatalogEntry> spenders,
        bool allowCooldown = false) =>
        IsAwaitingStatusCore(frame, in trigger, graceMs, spenders, default, allowCooldown);

    /// <summary>
    /// 判断触发动作是否正处于“已激活、等待目标状态落地”的宽限期内（按实际动作 ID 集合排除已打出的后续消费技，零堆分配）。
    /// </summary>
    public static bool IsAwaitingStatus(
        ICombatFrame frame,
        in ActionCatalogEntry trigger,
        long graceMs,
        ReadOnlySpan<uint> spenderActionIds,
        bool allowCooldown = false) =>
        IsAwaitingStatusCore(frame, in trigger, graceMs, default, spenderActionIds, allowCooldown);

    private static bool IsAwaitingStatusCore(
        ICombatFrame frame,
        in ActionCatalogEntry trigger,
        long graceMs,
        ReadOnlySpan<ActionCatalogEntry> spenders,
        ReadOnlySpan<uint> spenderActionIds,
        bool allowCooldown)
    {
        if (graceMs < 0)
            return false;

        var now = frame.Header.SampledAtMs;
        var sinceMs = now - graceMs;
        var playerId = frame.Player.ObjectId;
        var entries = frame.ExecutionHistory.Entries.Span;

        for (var i = entries.Length - 1; i >= 0; --i)
        {
            ref readonly var entry = ref entries[i];
            if (entry.OccurredAtMs < sinceMs || entry.OccurredAtMs > now)
                continue;
            if (playerId != 0 && entry.ActorObjectId != 0 && entry.ActorObjectId != playerId)
                continue;
            if (!PendingResourceQuery.MatchesAction(frame, in entry, in trigger))
                continue;

            if (entry.State is not (ExecutionHistoryState.Submitted or ExecutionHistoryState.Confirmed))
                return false;

            if (!spenders.IsEmpty && HasActiveSpenderAfterSequence(frame, entries, playerId, entry.Sequence, spenders))
                return false;

            if (!spenderActionIds.IsEmpty && FrameQuery.HasActiveActionSince(in frame, entry.Sequence, spenderActionIds))
                return false;

            return true;
        }

        if (PendingResourceQuery.MatchesManualIntervention(frame, in trigger, now, sinceMs, out var manualAtMs))
        {
            if (HasActiveSpenderAtOrAfterTime(frame, entries, playerId, manualAtMs, now, spenders, spenderActionIds))
                return false;
            return true;
        }

        if (!allowCooldown)
            return false;

        if (!TryGetSingleChargeCooldownElapsedMs(frame, in trigger, graceMs, out var elapsedMs))
            return false;

        var cooldownStartedAtMs = now - elapsedMs;
        return !HasActiveSpenderAtOrAfterTime(frame, entries, playerId, cooldownStartedAtMs, now, spenders, spenderActionIds);
    }

    private static bool TryGetSingleChargeCooldownElapsedMs(
        ICombatFrame frame,
        in ActionCatalogEntry trigger,
        long graceMs,
        out long elapsedMs)
    {
        elapsedMs = 0;
        if (FrameQuery.Action(in frame, trigger.Key) is not
            {
                CooldownDurationMs: > 0 and var durationMs,
                CooldownRemainingMs: > 0 and var remainingMs,
                MaximumCharges: null or <= 1,
                ResolvedId: > 0 and var resolvedId
            })
        {
            return false;
        }

        if (!trigger.RequiresReplacementResolution
            && trigger.CanonicalId != 0
            && resolvedId != trigger.CanonicalId)
        {
            return false;
        }

        var elapsed = durationMs - remainingMs;
        if (elapsed <= 0 || elapsed > graceMs)
            return false;

        elapsedMs = elapsed;
        return true;
    }

    private static bool HasActiveSpenderAfterSequence(
        ICombatFrame frame,
        ReadOnlySpan<ExecutionHistoryEntry> entries,
        ulong playerId,
        long afterSequence,
        ReadOnlySpan<ActionCatalogEntry> spenders)
    {
        Span<AttemptId> failedAttempts = stackalloc AttemptId[8];

        for (var s = 0; s < spenders.Length; s++)
        {
            ref readonly var spender = ref spenders[s];
            var failedCount = 0;

            for (var i = entries.Length - 1; i >= 0; --i)
            {
                ref readonly var candidate = ref entries[i];
                if (candidate.Sequence <= afterSequence)
                    break;
                if (playerId != 0 && candidate.ActorObjectId != 0 && candidate.ActorObjectId != playerId)
                    continue;
                if (!PendingResourceQuery.MatchesAction(frame, in candidate, in spender))
                    continue;

                if (candidate.State is ExecutionHistoryState.Rejected or ExecutionHistoryState.TimedOut or ExecutionHistoryState.Cancelled)
                {
                    if (candidate.AttemptId != default && failedCount < failedAttempts.Length)
                        failedAttempts[failedCount++] = candidate.AttemptId;
                    continue;
                }

                if (candidate.State is ExecutionHistoryState.Submitted or ExecutionHistoryState.Confirmed)
                {
                    if (candidate.AttemptId != default && ContainsAttempt(failedAttempts[..failedCount], candidate.AttemptId))
                        continue;
                    return true;
                }
            }
        }

        return false;
    }

    private static bool HasActiveSpenderAtOrAfterTime(
        ICombatFrame frame,
        ReadOnlySpan<ExecutionHistoryEntry> entries,
        ulong playerId,
        long sinceMs,
        long nowMs,
        ReadOnlySpan<ActionCatalogEntry> spenders,
        ReadOnlySpan<uint> spenderActionIds)
    {
        if (spenders.IsEmpty && spenderActionIds.IsEmpty)
            return false;

        Span<AttemptId> failedAttempts = stackalloc AttemptId[8];

        for (var s = 0; s < spenders.Length; s++)
        {
            ref readonly var spender = ref spenders[s];
            var failedCount = 0;

            for (var i = entries.Length - 1; i >= 0; --i)
            {
                ref readonly var candidate = ref entries[i];
                if (candidate.OccurredAtMs < sinceMs || candidate.OccurredAtMs > nowMs)
                    continue;
                if (playerId != 0 && candidate.ActorObjectId != 0 && candidate.ActorObjectId != playerId)
                    continue;
                if (!PendingResourceQuery.MatchesAction(frame, in candidate, in spender))
                    continue;

                if (candidate.State is ExecutionHistoryState.Rejected or ExecutionHistoryState.TimedOut or ExecutionHistoryState.Cancelled)
                {
                    if (candidate.AttemptId != default && failedCount < failedAttempts.Length)
                        failedAttempts[failedCount++] = candidate.AttemptId;
                    continue;
                }

                if (candidate.State is ExecutionHistoryState.Submitted or ExecutionHistoryState.Confirmed)
                {
                    if (candidate.AttemptId != default && ContainsAttempt(failedAttempts[..failedCount], candidate.AttemptId))
                        continue;
                    return true;
                }
            }
        }

        for (var s = 0; s < spenderActionIds.Length; s++)
        {
            var actionId = spenderActionIds[s];
            if (actionId == 0)
                continue;

            var failedCount = 0;
            for (var i = entries.Length - 1; i >= 0; --i)
            {
                ref readonly var candidate = ref entries[i];
                if (candidate.OccurredAtMs < sinceMs || candidate.OccurredAtMs > nowMs)
                    continue;
                if (playerId != 0 && candidate.ActorObjectId != 0 && candidate.ActorObjectId != playerId)
                    continue;
                if (candidate.ActualId != actionId)
                    continue;

                if (candidate.State is ExecutionHistoryState.Rejected or ExecutionHistoryState.TimedOut or ExecutionHistoryState.Cancelled)
                {
                    if (candidate.AttemptId != default && failedCount < failedAttempts.Length)
                        failedAttempts[failedCount++] = candidate.AttemptId;
                    continue;
                }

                if (candidate.State is ExecutionHistoryState.Submitted or ExecutionHistoryState.Confirmed)
                {
                    if (candidate.AttemptId != default && ContainsAttempt(failedAttempts[..failedCount], candidate.AttemptId))
                        continue;
                    return true;
                }
            }
        }

        return false;
    }

    private static bool ContainsAttempt(ReadOnlySpan<AttemptId> seen, AttemptId id)
    {
        for (var i = 0; i < seen.Length; i++)
        {
            if (seen[i] == id)
                return true;
        }

        return false;
    }
}
