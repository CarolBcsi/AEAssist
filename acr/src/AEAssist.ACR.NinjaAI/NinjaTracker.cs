using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using static AEAssist4.Jobs.Ninja.NinjaJobFacts;

namespace AEAssist.ACR.NinjaAI;

/// <summary>忍者结印目标忍术类型。</summary>
internal enum MudraGoal : byte
{
    None = 0,
    Fuma = 1,
    Raiton = 2,
    Katon = 3,
    Hyosho = 4,
    Goka = 5,
    Doton = 6,
    Suiton = 7,
    Huton = 8
}

/// <summary>忍者跨帧追踪器只读快照：携带当前结印意图、进战基准、自身爆发节拍与天地人早断时间戳（零堆分配）。</summary>
internal readonly record struct NinjaTrackerSnapshot(
    MudraGoal MudraGoal,
    long CombatStartSampledAtMs,
    SelfBurstCadenceSnapshot BurstCadence,
    MeleeEngagementSnapshot MeleeEngagement,
    long LastTcjEarlyCancelledAtMs = long.MinValue)
{
    /// <summary>判断天地人是否在指定防抖窗内发生过提前中断。</summary>
    public bool WasTcjCancelledRecently(ICombatFrame frame, long graceMs) =>
        LastTcjEarlyCancelledAtMs != long.MinValue
        && frame.Header.SampledAtMs >= LastTcjEarlyCancelledAtMs
        && frame.Header.SampledAtMs - LastTcjEarlyCancelledAtMs <= graceMs;

    /// <summary>计算当前时间轴参考时刻（毫秒）；无战斗经过时长时回退本地进战采样差。</summary>
    public long TimelineNowMs(ICombatFrame frame)
    {
        if (frame.Encounter.InCombat != true)
            return 0;
        if (frame.Encounter.CombatElapsedMs is > 0 and { } elapsed)
            return elapsed;
        return CombatStartSampledAtMs != long.MinValue
            ? Math.Max(0, frame.Header.SampledAtMs - CombatStartSampledAtMs)
            : 0;
    }
}

/// <summary>
/// 忍者跨帧运行态追踪器：维护结印意图、天地人早断防抖与自身爆发节拍，
/// 倒计时生命周期统一交由宿主 <see cref="CountdownLifecycleState"/> 与起手运行时裁决，
/// 向纯求值阶段提供只读快照 <see cref="NinjaTrackerSnapshot"/>。
/// </summary>
internal sealed class NinjaTracker
{
    internal const long TcjCancelGraceMs = 2_000;

    private bool _hasObservedSession;
    private uint _territoryId;
    private ulong _runtimeSessionId;
    private long _lastSampledAtMs = long.MinValue;
    private bool _inCombat;
    private long _combatStartSampledAtMs = long.MinValue;
    private SelfBurstCadenceTracker _burstCadence;
    private MeleeEngagementTracker _meleeEngagement;
    private MudraGoal _mudraGoal;
    private bool _wasInTenChiJin;
    private long _tcjStartedAtMs = long.MinValue;
    private long _lastTcjEarlyCancelledAtMs = long.MinValue;

    /// <summary>重置所有跨帧追踪状态。</summary>
    public void Reset()
    {
        _hasObservedSession = false;
        _territoryId = 0;
        _runtimeSessionId = 0;
        _lastSampledAtMs = long.MinValue;
        _inCombat = false;
        _combatStartSampledAtMs = long.MinValue;
        _burstCadence.Reset();
        _meleeEngagement.Reset();
        _mudraGoal = MudraGoal.None;
        _wasInTenChiJin = false;
        _tcjStartedAtMs = long.MinValue;
        _lastTcjEarlyCancelledAtMs = long.MinValue;
    }

    /// <summary>按帧观测战斗状态、自身爆发节拍、天地人提前中断与倒计时进度，并清理过期结印意图。</summary>
    public void Observe(ICombatFrame frame, EntitySnapshot? target = null)
    {
        if (_hasObservedSession
            && (frame.Header.TerritoryId != _territoryId
                || frame.Header.RuntimeSessionId != _runtimeSessionId
                || frame.Header.SampledAtMs < _lastSampledAtMs))
        {
            Reset();
        }

        _hasObservedSession = true;
        _territoryId = frame.Header.TerritoryId;
        _runtimeSessionId = frame.Header.RuntimeSessionId;
        _lastSampledAtMs = frame.Header.SampledAtMs;

        var inCombat = frame.Encounter.InCombat == true;
        if (inCombat && !_inCombat)
            _combatStartSampledAtMs = frame.Header.SampledAtMs;
        else if (!inCombat)
            _combatStartSampledAtMs = long.MinValue;
        _inCombat = inCombat;

        if (inCombat)
        {
            if (frame.Player.IsDead == true)
            {
                _wasInTenChiJin = false;
                _tcjStartedAtMs = long.MinValue;
                _lastTcjEarlyCancelledAtMs = long.MinValue;
            }
            else
            {
                var hasTcj = NinjaPolicy.HasStatus(frame, TenChiJinStatus);
                if (hasTcj)
                {
                    if (!_wasInTenChiJin)
                        _tcjStartedAtMs = frame.Header.SampledAtMs;
                    _wasInTenChiJin = true;
                }
                else if (_wasInTenChiJin)
                {
                    _wasInTenChiJin = false;
                    var elapsedMs = _tcjStartedAtMs != long.MinValue
                        ? frame.Header.SampledAtMs - _tcjStartedAtMs
                        : long.MaxValue;
                    if (elapsedMs < 5_500 && !NinjaPolicy.WasTcjCompletedNormally(frame, _tcjStartedAtMs))
                        _lastTcjEarlyCancelledAtMs = frame.Header.SampledAtMs;
                    _tcjStartedAtMs = long.MinValue;
                }
            }

            var resolvedTarget = target ?? (frame.CurrentTarget.ObjectId is { } tid && FrameQuery.TryFindEntity(frame, tid, out var ct)
                ? ct
                : (EntitySnapshot?)null);
            _meleeEngagement.Observe(frame, resolvedTarget, MeleeRange);
            _burstCadence.ObserveOwnBurst(frame, NinjaPolicy.HasOwn120Burst(frame, resolvedTarget), in AEAssist4.Jobs.Ninja.NinjaActions.Mug);
            return;
        }

        _wasInTenChiJin = false;
        _tcjStartedAtMs = long.MinValue;
        _lastTcjEarlyCancelledAtMs = long.MinValue;
        _meleeEngagement.Observe(frame, null, MeleeRange);
        _burstCadence.ObserveOwnBurst(frame, false);

        // 倒计时取消/重启或脱战无活跃结印时直接清理残余结印意图（统一遵循宿主 CountdownClockTracker）。
        if (frame.Encounter.CountdownState is CountdownLifecycleState.Cancelled or CountdownLifecycleState.Restarted
            || (_mudraGoal != MudraGoal.None
                && !OpenerStateQuery.IsInCountdown(frame)
                && !FrameQuery.IsCurrentTargetInCombat(frame)
                && !NinjaPolicy.IsMudraActiveOrPending(frame)))
        {
            _mudraGoal = MudraGoal.None;
        }
    }

    /// <summary>采集当前帧只读追踪器快照（纯函数，不修改内部状态）。</summary>
    public NinjaTrackerSnapshot CaptureSnapshot() =>
        new(_mudraGoal, _combatStartSampledAtMs, _burstCadence.Snapshot, _meleeEngagement.Snapshot, _lastTcjEarlyCancelledAtMs);

    /// <summary>在 GCD 规则求值外部根据最终决策提交或清理结印意图。</summary>
    public void CommitGcdDecision(ICombatFrame frame, in ResolverResult result, MudraGoal startedGoal)
    {
        if (startedGoal != MudraGoal.None && result.Outcome == ResolverOutcome.Execute)
        {
            _mudraGoal = startedGoal;
            return;
        }

        if (!NinjaPolicy.IsMudraActiveOrPending(frame) && !NinjaPolicy.IsTenChiJinActiveOrPending(frame))
            _mudraGoal = MudraGoal.None;
    }
}
