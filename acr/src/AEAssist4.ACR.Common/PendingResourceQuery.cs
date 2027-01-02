using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.ACR.Common;

/// <summary>资源消耗动作条目与对应消耗量的纯值映射（供零分配在途资源扣减查询使用）。</summary>
public readonly record struct ResourceActionCost(ActionCatalogEntry Action, int Cost);

/// <summary>
/// 零分配在途资源与执行历史动作匹配查询：统一按规范 <see cref="ActionCatalogKey"/>、
/// <see cref="ActionCatalogEntry.CanonicalId"/>、替换形态 ID 及当前帧 <see cref="ActionStateSnapshot.ResolvedId"/>
/// 匹配常规循环、时间轴及四来源手动施法，并用栈上 <see cref="AttemptId"/> 去重计算在途次数与资源消耗。
/// </summary>
public static class PendingResourceQuery
{
    /// <summary>默认在途动作统计时间窗（毫秒）。</summary>
    public const long DefaultWindowMs = 600;

    private const int AttemptDedupCapacity = 16;

    /// <summary>
    /// 判断执行历史条目是否匹配指定动作目录条目：
    /// 同时兼容规范键、规范动作 ID、AoE/溅射替换形态 ID 及当前帧解析后的实际动作 ID（零堆分配）。
    /// </summary>
    public static bool MatchesAction(
        ICombatFrame frame,
        in ExecutionHistoryEntry entry,
        in ActionCatalogEntry action)
    {
        if (entry.ActionKey == action.Key)
            return true;

        var actualId = entry.ActualId;
        if (actualId == 0)
            return false;

        if (action.CanonicalId != 0 && actualId == action.CanonicalId)
            return true;

        if (action.AoeReplacementId != 0 && actualId == action.AoeReplacementId)
            return true;

        if (action.AreaDamageReplacementId != 0 && actualId == action.AreaDamageReplacementId)
            return true;

        return FrameQuery.Action(in frame, action.Key) is { ResolvedId: > 0 and var resolvedId }
            && actualId == resolvedId;
    }

    /// <summary>
    /// 判断执行历史条目是否匹配指定动作目录键：
    /// 同时兼容精确键匹配与当前帧动作状态的规范/解析动作 ID 匹配（零堆分配）。
    /// </summary>
    public static bool MatchesAction(
        ICombatFrame frame,
        in ExecutionHistoryEntry entry,
        ActionCatalogKey key)
    {
        if (entry.ActionKey == key)
            return true;

        var actualId = entry.ActualId;
        if (actualId == 0)
            return false;

        if (FrameQuery.Action(in frame, key) is not { } state)
            return false;

        return (state.CanonicalId != 0 && actualId == state.CanonicalId)
            || (state.ResolvedId is > 0 and var resolvedId && actualId == resolvedId);
    }

    /// <summary>
    /// 检查指定动作（可选限定目标）在最近 <paramref name="windowMs"/> 毫秒内是否存在活跃的提交/确认记录，
    /// 覆盖常规提交与四来源手动介入（零堆分配）。
    /// </summary>
    public static bool HasRecentActiveAction(
        ICombatFrame frame,
        in ActionCatalogEntry action,
        long windowMs,
        ulong? targetObjectId = null)
    {
        if (windowMs < 0)
            return false;

        var now = frame.Header.SampledAtMs;
        var sinceMs = now - windowMs;
        var playerId = frame.Player.ObjectId;
        var entries = frame.ExecutionHistory.Entries.Span;
        var matchedAnyHistory = false;

        for (var i = entries.Length - 1; i >= 0; --i)
        {
            ref readonly var entry = ref entries[i];
            if (entry.OccurredAtMs < sinceMs || entry.OccurredAtMs > now)
                continue;
            if (playerId != 0 && entry.ActorObjectId != 0 && entry.ActorObjectId != playerId)
                continue;
            if (!MatchesAction(frame, in entry, in action))
                continue;
            if (targetObjectId is { } expectedTarget && entry.TargetObjectId != expectedTarget)
                continue;

            matchedAnyHistory = true;
            return entry.State is ExecutionHistoryState.Submitted or ExecutionHistoryState.Confirmed;
        }

        if (matchedAnyHistory || targetObjectId.HasValue)
            return false;

        return MatchesManualIntervention(frame, in action, now, sinceMs, out _);
    }

    /// <summary>
    /// 统计窗口内指定动作集合中仍处于在途状态的去重尝试次数（零堆分配，栈上 16 槽 <see cref="AttemptId"/> 去重）。
    /// 默认仅计未终态的 <see cref="ExecutionHistoryState.Submitted"/>；
    /// 若 <paramref name="includeNonEffectConfirmed"/> 为 <c>true</c>，同时计入尚未收到 <see cref="ExecutionEvidenceKind.ActionEffect"/> 战果的确认记录。
    /// </summary>
    public static int CountInFlight(
        ICombatFrame frame,
        ReadOnlySpan<ActionCatalogEntry> actions,
        long windowMs = DefaultWindowMs,
        bool includeNonEffectConfirmed = false)
    {
        if (actions.IsEmpty || windowMs < 0)
            return 0;

        var entries = frame.ExecutionHistory.Entries.Span;
        if (entries.IsEmpty)
            return 0;

        var now = frame.Header.SampledAtMs;
        var sinceMs = now - windowMs;
        var playerId = frame.Player.ObjectId;
        Span<AttemptId> seenAttempts = stackalloc AttemptId[AttemptDedupCapacity];
        var seenCount = 0;
        var count = 0;

        for (var i = entries.Length - 1; i >= 0; --i)
        {
            ref readonly var entry = ref entries[i];
            if (entry.OccurredAtMs < sinceMs || entry.OccurredAtMs > now)
                continue;
            if (playerId != 0 && entry.ActorObjectId != 0 && entry.ActorObjectId != playerId)
                continue;
            if (!MatchesAny(frame, in entry, actions))
                continue;

            if (entry.AttemptId != default)
            {
                if (ContainsAttempt(seenAttempts[..seenCount], entry.AttemptId))
                    continue;
                if (seenCount < seenAttempts.Length)
                    seenAttempts[seenCount++] = entry.AttemptId;
            }
            else if (entry.State == ExecutionHistoryState.Submitted
                     && HasLaterDefaultAttemptResolution(entries, i, in entry))
            {
                continue;
            }

            if (IsInFlightState(in entry, includeNonEffectConfirmed))
                count++;
        }

        return count;
    }

    /// <summary>
    /// 按 <see cref="ActionCatalogKey"/> 集合统计窗口内仍处于在途状态的去重尝试次数（零堆分配）。
    /// </summary>
    public static int CountInFlight(
        ICombatFrame frame,
        ReadOnlySpan<ActionCatalogKey> actionKeys,
        long windowMs = DefaultWindowMs,
        bool includeNonEffectConfirmed = false)
    {
        if (actionKeys.IsEmpty || windowMs < 0)
            return 0;

        var entries = frame.ExecutionHistory.Entries.Span;
        if (entries.IsEmpty)
            return 0;

        var now = frame.Header.SampledAtMs;
        var sinceMs = now - windowMs;
        var playerId = frame.Player.ObjectId;
        Span<AttemptId> seenAttempts = stackalloc AttemptId[AttemptDedupCapacity];
        var seenCount = 0;
        var count = 0;

        for (var i = entries.Length - 1; i >= 0; --i)
        {
            ref readonly var entry = ref entries[i];
            if (entry.OccurredAtMs < sinceMs || entry.OccurredAtMs > now)
                continue;
            if (playerId != 0 && entry.ActorObjectId != 0 && entry.ActorObjectId != playerId)
                continue;
            if (!MatchesAny(frame, in entry, actionKeys))
                continue;

            if (entry.AttemptId != default)
            {
                if (ContainsAttempt(seenAttempts[..seenCount], entry.AttemptId))
                    continue;
                if (seenCount < seenAttempts.Length)
                    seenAttempts[seenCount++] = entry.AttemptId;
            }
            else if (entry.State == ExecutionHistoryState.Submitted
                     && HasLaterDefaultAttemptResolution(entries, i, in entry))
            {
                continue;
            }

            if (IsInFlightState(in entry, includeNonEffectConfirmed))
                count++;
        }

        return count;
    }

    /// <summary>
    /// 计算窗口内指定带权消耗动作的在途资源总消耗（零堆分配，适用于剑气等不同动作消耗不同的职业量谱）。
    /// 默认同时计入未终态提交与尚未收到战果回包的确认记录。
    /// </summary>
    public static int PendingResourceCost(
        ICombatFrame frame,
        ReadOnlySpan<ResourceActionCost> costs,
        long windowMs = DefaultWindowMs,
        bool includeNonEffectConfirmed = true)
    {
        if (costs.IsEmpty || windowMs < 0)
            return 0;

        var entries = frame.ExecutionHistory.Entries.Span;
        if (entries.IsEmpty)
            return 0;

        var now = frame.Header.SampledAtMs;
        var sinceMs = now - windowMs;
        var playerId = frame.Player.ObjectId;
        Span<AttemptId> seenAttempts = stackalloc AttemptId[AttemptDedupCapacity];
        var seenCount = 0;
        var totalCost = 0;

        for (var i = entries.Length - 1; i >= 0; --i)
        {
            ref readonly var entry = ref entries[i];
            if (entry.OccurredAtMs < sinceMs || entry.OccurredAtMs > now)
                continue;
            if (playerId != 0 && entry.ActorObjectId != 0 && entry.ActorObjectId != playerId)
                continue;

            var matchedCost = FindCost(frame, in entry, costs);
            if (matchedCost <= 0)
                continue;

            if (entry.AttemptId != default)
            {
                if (ContainsAttempt(seenAttempts[..seenCount], entry.AttemptId))
                    continue;
                if (seenCount < seenAttempts.Length)
                    seenAttempts[seenCount++] = entry.AttemptId;
            }
            else if (entry.State == ExecutionHistoryState.Submitted
                     && HasLaterDefaultAttemptResolution(entries, i, in entry))
            {
                continue;
            }

            if (IsInFlightState(in entry, includeNonEffectConfirmed))
                totalCost += matchedCost;
        }

        return totalCost;
    }

    /// <summary>
    /// 计算窗口内等额消耗动作集合的在途资源总消耗（零堆分配，如忍气 50/发、幻扇 1/发、以太超流 1/发）。
    /// </summary>
    public static int PendingResourceCost(
        ICombatFrame frame,
        ReadOnlySpan<ActionCatalogEntry> actions,
        int costPerAction,
        long windowMs = DefaultWindowMs,
        bool includeNonEffectConfirmed = false) =>
        costPerAction <= 0
            ? 0
            : CountInFlight(frame, actions, windowMs, includeNonEffectConfirmed) * costPerAction;

    internal static bool MatchesManualIntervention(
        ICombatFrame frame,
        in ActionCatalogEntry action,
        long nowMs,
        long sinceMs,
        out long matchedAtMs)
    {
        var manual = frame.ManualIntervention;
        if (manual.LastManualOgcdAtMs is { } ogcdAtMs
            && ogcdAtMs <= nowMs
            && ogcdAtMs >= sinceMs
            && MatchesManualSlot(frame, in action, manual.LastManualOgcdKey, manual.LastManualOgcdActualId))
        {
            matchedAtMs = ogcdAtMs;
            return true;
        }

        if (manual.LastManualGcdAtMs is { } gcdAtMs
            && gcdAtMs <= nowMs
            && gcdAtMs >= sinceMs
            && MatchesManualSlot(frame, in action, manual.LastManualGcdKey, manual.LastManualGcdActualId))
        {
            matchedAtMs = gcdAtMs;
            return true;
        }

        matchedAtMs = 0;
        return false;
    }

    private static bool MatchesManualSlot(
        ICombatFrame frame,
        in ActionCatalogEntry action,
        ActionCatalogKey slotKey,
        uint slotActualId)
    {
        if (slotKey == action.Key)
            return true;

        if (slotActualId == 0)
            return false;

        if (action.CanonicalId != 0 && slotActualId == action.CanonicalId)
            return true;

        if (action.AoeReplacementId != 0 && slotActualId == action.AoeReplacementId)
            return true;

        if (action.AreaDamageReplacementId != 0 && slotActualId == action.AreaDamageReplacementId)
            return true;

        return FrameQuery.Action(in frame, action.Key) is { ResolvedId: > 0 and var resolvedId }
            && slotActualId == resolvedId;
    }

    private static bool IsInFlightState(in ExecutionHistoryEntry entry, bool includeNonEffectConfirmed) =>
        entry.State == ExecutionHistoryState.Submitted
        || (includeNonEffectConfirmed
            && entry.State == ExecutionHistoryState.Confirmed
            && entry.Evidence != ExecutionEvidenceKind.ActionEffect);

    private static bool MatchesAny(
        ICombatFrame frame,
        in ExecutionHistoryEntry entry,
        ReadOnlySpan<ActionCatalogEntry> actions)
    {
        for (var i = 0; i < actions.Length; i++)
        {
            if (MatchesAction(frame, in entry, in actions[i]))
                return true;
        }

        return false;
    }

    private static bool MatchesAny(
        ICombatFrame frame,
        in ExecutionHistoryEntry entry,
        ReadOnlySpan<ActionCatalogKey> actionKeys)
    {
        for (var i = 0; i < actionKeys.Length; i++)
        {
            if (MatchesAction(frame, in entry, actionKeys[i]))
                return true;
        }

        return false;
    }

    private static int FindCost(
        ICombatFrame frame,
        in ExecutionHistoryEntry entry,
        ReadOnlySpan<ResourceActionCost> costs)
    {
        for (var i = 0; i < costs.Length; i++)
        {
            ref readonly var item = ref costs[i];
            if (item.Cost > 0 && MatchesAction(frame, in entry, item.Action))
                return item.Cost;
        }

        return 0;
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

    private static bool HasLaterDefaultAttemptResolution(
        ReadOnlySpan<ExecutionHistoryEntry> entries,
        int index,
        in ExecutionHistoryEntry submitted)
    {
        for (var j = index + 1; j < entries.Length; j++)
        {
            ref readonly var later = ref entries[j];
            if (later.AttemptId != default || later.State == ExecutionHistoryState.Submitted)
                continue;
            if (later.Sequence <= submitted.Sequence)
                continue;
            if (later.ActionKey == submitted.ActionKey
                || (submitted.ActualId != 0 && later.ActualId == submitted.ActualId))
            {
                return true;
            }
        }

        return false;
    }
}
