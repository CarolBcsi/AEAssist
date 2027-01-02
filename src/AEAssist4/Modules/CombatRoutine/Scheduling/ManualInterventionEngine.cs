using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.CombatRoutine;

/// <summary>
/// 四来源统一手动介入状态机：聚合拦截热栏、未拦截原生施法/物品（<see cref="ExecutionOrigin.HostManualExternal"/>）、
/// 自定义热键/ACR 热键以及玩家移动/主动断条，并以零分配只读值类型发布 <see cref="ManualInterventionSnapshot"/>。
/// </summary>
internal sealed class ManualInterventionEngine
{
    private ActionCatalogKey _lastManualGcdKey;
    private uint _lastManualGcdActualId;
    private long? _lastManualGcdAtMs;
    private ActionCatalogKey _lastManualOgcdKey;
    private uint _lastManualOgcdActualId;
    private long? _lastManualOgcdAtMs;
    private bool _holdingGcdLane;
    private long? _lastManualCastCancelledAtMs;

    /// <summary>当前帧发布的零分配手动介入只读快照。</summary>
    public ManualInterventionSnapshot Snapshot => new(
        _lastManualGcdKey,
        _lastManualGcdActualId,
        _lastManualGcdAtMs,
        _lastManualOgcdKey,
        _lastManualOgcdActualId,
        _lastManualOgcdAtMs,
        _holdingGcdLane,
        _lastManualCastCancelledAtMs);

    /// <summary>更新本帧拦截热栏是否处于有界宽限期持有 GCD 通道的状态。</summary>
    public void SetHoldingGcdLane(bool holding) => _holdingGcdLane = holding;

    /// <summary>记录一次已确认的手动或用户热键动作（已由规范键解析器归一化）。</summary>
    public void ObserveConfirmed(
        ActionCatalogKey canonicalKey,
        uint actualId,
        ActionLane lane,
        ulong? targetObjectId,
        Vector3? location,
        long confirmedAtMs,
        OpenerRuntime? openerRuntime)
    {
        if (actualId == 0u)
            return;

        if (lane == ActionLane.Gcd)
        {
            _lastManualGcdKey = canonicalKey;
            _lastManualGcdActualId = actualId;
            _lastManualGcdAtMs = confirmedAtMs;
        }
        else
        {
            _lastManualOgcdKey = canonicalKey;
            _lastManualOgcdActualId = actualId;
            _lastManualOgcdAtMs = confirmedAtMs;
        }

        openerRuntime?.RecordConfirmedManualReceipt(canonicalKey, actualId, targetObjectId, location, lane, confirmedAtMs);
    }

    /// <summary>记录一次通过热栏或用户热键提交的在途手动尝试（用于关联确认与失败清理）。</summary>
    public void ObserveSubmitted(AttemptId attemptId, ActionLane lane, OpenerRuntime? openerRuntime)
        => openerRuntime?.RecordSubmittedManualAttempt(attemptId, lane);

    /// <summary>结算一次通过热栏或用户热键提交的手动尝试；失败/取消不写入确认收据。</summary>
    public void ObserveSettled(
        in ActionAttempt attempt,
        ActionAttemptState state,
        long settledAtMs,
        OpenerRuntime? openerRuntime)
    {
        if (attempt.Origin is not (ExecutionOrigin.HostManual or ExecutionOrigin.HostCustomHotkey))
            return;

        if (state == ActionAttemptState.Confirmed)
        {
            if (attempt.Lane == ActionLane.Gcd)
            {
                _lastManualGcdKey = attempt.ActionKey;
                _lastManualGcdActualId = attempt.ActualId;
                _lastManualGcdAtMs = settledAtMs;
            }
            else
            {
                _lastManualOgcdKey = attempt.ActionKey;
                _lastManualOgcdActualId = attempt.ActualId;
                _lastManualOgcdAtMs = settledAtMs;
            }
        }

        openerRuntime?.ObserveManualAttemptSettled(in attempt, state, settledAtMs);
    }

    /// <summary>记录一次读条取消事件；仅玩家移动或主动断条记为手动断条（排除机制强断与死亡/复活取消）。</summary>
    public void ObserveCastCancelled(CastCancelReason reason, uint actionId, long nowMs, OpenerRuntime? openerRuntime)
    {
        if (reason is not (CastCancelReason.Movement or CastCancelReason.ManualOrOther))
            return;

        _lastManualCastCancelledAtMs = nowMs;
        openerRuntime?.ObserveManualCastCancelled(actionId, nowMs);
    }

    /// <summary>清空全部会话态手动介入记录（换图、换职业、卸载发布时调用）。</summary>
    public void Reset()
    {
        _lastManualGcdKey = default;
        _lastManualGcdActualId = 0u;
        _lastManualGcdAtMs = null;
        _lastManualOgcdKey = default;
        _lastManualOgcdActualId = 0u;
        _lastManualOgcdAtMs = null;
        _holdingGcdLane = false;
        _lastManualCastCancelledAtMs = null;
    }
}
