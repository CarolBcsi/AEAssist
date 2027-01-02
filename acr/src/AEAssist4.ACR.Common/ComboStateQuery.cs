using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.ACR.Common;

/// <summary>
/// 零分配连击状态查询：结合当前帧连击快照与近期已确认的手动/外部原生/自定义热键执行记录，
/// 弥补服务端战果落地后 <see cref="PlayerSnapshot.Combo"/> 滞后 1 帧导致的连击段误判。
/// </summary>
public static class ComboStateQuery
{
    /// <summary>默认连击防滞后宽限窗口（毫秒）。</summary>
    public const long DefaultGraceMs = 500;

    /// <summary>
    /// 返回当前有效的连击前一段动作 ID（零堆分配）。
    /// 仅采信属于本职业 <paramref name="links"/> 且处于宽限期内的最新已确认手动/热键/外部原生施法记录；
    /// 失败、未确认或常规循环记录均保持原连击快照不变。
    /// </summary>
    public static uint EffectiveComboAction(
        ICombatFrame frame,
        ReadOnlySpan<uint> links,
        long graceMs = DefaultGraceMs)
    {
        var current = frame.Player.Combo is { RemainingMs: > 0 } combo ? combo.LastActionId : 0u;
        if (links.IsEmpty || graceMs <= 0)
            return current;

        var entries = frame.ExecutionHistory.Entries.Span;
        var now = frame.Header.SampledAtMs;
        var sinceMs = now - graceMs;
        var playerId = frame.Player.ObjectId;

        for (var i = entries.Length - 1; i >= 0; --i)
        {
            ref readonly var entry = ref entries[i];
            if (entry.OccurredAtMs < sinceMs)
                break;
            if (entry.OccurredAtMs > now
                || (playerId != 0 && entry.ActorObjectId != 0 && entry.ActorObjectId != playerId)
                || entry.ActualId == 0
                || !links.Contains(entry.ActualId))
            {
                continue;
            }

            return entry.State == ExecutionHistoryState.Confirmed && entry.IsManualOrHotkey
                ? entry.ActualId
                : current;
        }

        if (frame.ManualIntervention is
            {
                LastManualGcdActualId: > 0 and var manualGcdId,
                LastManualGcdAtMs: { } manualAtMs
            }
            && manualAtMs <= now
            && manualAtMs >= sinceMs
            && links.Contains(manualGcdId))
        {
            return manualGcdId;
        }

        return current;
    }
}
