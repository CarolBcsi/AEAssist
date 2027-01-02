using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.ACR.Common;

/// <summary>
/// 零分配起手与开怪倒计时状态查询：基于 v4 统一倒计时时钟与 <see cref="OpenerRuntimeSnapshot"/>
/// 为纯优先级规则与起手钩子提供只读阶段判定。
/// </summary>
public static class OpenerStateQuery
{
    /// <summary>判断开怪是否已经开始（玩家已入战、发生倒计时提前抢开，或当前敌对目标已进战）。</summary>
    public static bool PullAlreadyStarted(ICombatFrame frame) =>
        frame.Encounter.InCombat == true
        || frame.Encounter.CountdownState == CountdownLifecycleState.EarlyPulled
        || (FrameQuery.TryCurrentEntity(in frame, out var target)
            && target.IsHostile == true
            && target.InCombat == true);

    /// <summary>判断当前是否仍处于倒计时等待开怪阶段（尚未入战或抢开）。</summary>
    public static bool WaitingForPull(ICombatFrame frame) =>
        (TargetSelection.PhaseOf(in frame) == TargetSelectionPhase.Countdown
            || frame.Encounter.CountdownState is CountdownLifecycleState.Active or CountdownLifecycleState.Restarted)
        && !PullAlreadyStarted(frame);

    /// <summary>
    /// 按当前剩余倒计时、实际咏唱时间、网络延迟与安全余量判断是否应继续等待，暂缓发起预读。
    /// 倒计时不存在时返回 <c>false</c>。
    /// </summary>
    public static bool ShouldDelayPrecast(
        ICombatFrame frame,
        long castMs,
        long maxLeadMs,
        long safetyMarginMs = 0)
    {
        if (frame.Encounter.CountdownRemainingMs is not { } remaining)
            return false;

        var latency = Math.Max(0L, frame.ExecutionWindow.EstimatedLatencyMs ?? 0);
        var lead = Math.Min(
            Math.Max(0L, maxLeadMs),
            Math.Max(0L, castMs) + latency + Math.Max(0L, safetyMarginMs));
        return remaining > lead;
    }

    /// <summary>
    /// 判断当前是否到达 0 秒自然归零开怪衔接窗，或在允许抢开提前量 <paramref name="leadMs"/> 内触发开怪动作。
    /// </summary>
    public static bool CanPullAtZero(ICombatFrame frame, bool allowEarlyPull, long leadMs) =>
        ((frame.Encounter.PullWindowOpen || frame.ExecutionWindow.PullWindowOpen)
            && frame.Encounter.CountdownRemainingMs is not > 0)
        || (allowEarlyPull
            && frame.Encounter.CountdownRemainingMs is >= 0 and var remaining
            && remaining <= leadMs);

    /// <summary>宿主起手运行时当前是否正在执行倒计时或进战起手子模块。</summary>
    public static bool IsOpenerActive(ICombatFrame frame) =>
        frame.Opener.Phase is OpenerPhase.Countdown or OpenerPhase.CombatOpening;

    /// <summary>宿主起手运行时当前是否处于倒计时子模块阶段。</summary>
    public static bool IsInCountdown(ICombatFrame frame) =>
        frame.Opener.Phase == OpenerPhase.Countdown;

    /// <summary>宿主起手运行时当前是否处于进战起手子模块阶段。</summary>
    public static bool IsInCombatOpening(ICombatFrame frame) =>
        frame.Opener.Phase == OpenerPhase.CombatOpening;

    /// <summary>宿主进战起手当前帧是否因机制/走位阻断将单帧决策让渡给常规 Resolver。</summary>
    public static bool IsYieldingForMechanics(ICombatFrame frame) =>
        frame.Opener.Phase == OpenerPhase.CombatOpening && frame.Opener.IsYieldingForMechanics;
}
