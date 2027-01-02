using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Jobs.Machinist;

namespace AEAssist.ACR.MachinistAI;

/// <summary>
/// 机工士 v4 多档起手方案：
/// 5s+ 轨道执行 -4.5s 整备 → -1.5s 可选爆发药 → 0s 首发战技；
/// 2s 轨道执行 -1.5s 可选爆发药 → 0s 首发战技；
/// 0s 轨道直接交还常规循环（倒计时取消与重开完全交由宿主 <c>CountdownClockTracker</c> 统一维护）。
/// </summary>
internal sealed class MachinistOpener(MachinistPolicy policy)
{
    public const string StandardId = "standard";

    // 攻略约提前五秒整备；为五秒状态留出半秒，避免归零边界先过期再命中。
    private const long ReassembleLeadMs = MachinistJobFacts.ReassembleDurationMs - 500;
    private const long PotionLeadMs = 1_500;

    private readonly MachinistNoSplashFrame _noSplash = new();

    /// <summary>构建机工士内置 v4 起手方案集合。</summary>
    public OpenerProgram[] Build()
    {
        var countdown = new CountdownModule(
        [
            CommonOpenerBuilder.Track(
                "5s",
                minStartCountdownMs: 4_000,
                maxStartCountdownMs: null,
                CommonOpenerBuilder.FixedWindowStep(
                    "prepull-reassemble",
                    in MachinistActions.Reassemble,
                    triggerAtRemainingMs: ReassembleLeadMs,
                    expireBelowRemainingMs: 1_000,
                    target: OpenerTargetSpec.Self,
                    failurePolicy: OpenerStepFailurePolicy.Skip,
                    hook: ReassembleHook),
                CommonOpenerBuilder.PotionStep(
                    stepId: "prepull-potion",
                    triggerAtRemainingMs: PotionLeadMs,
                    expireBelowRemainingMs: 600,
                    condition: OpenerCondition.PotionEnabled,
                    failurePolicy: OpenerStepFailurePolicy.Skip,
                    hook: PotionHook),
                CommonOpenerBuilder.AtPullStep(
                    "pull",
                    in MachinistActions.Drill,
                    pullLeadMs: 0,
                    target: OpenerTargetSpec.CurrentTarget,
                    isPullInitiator: true,
                    hook: PullHook)),
            CommonOpenerBuilder.Track(
                "2s",
                minStartCountdownMs: 2_000,
                maxStartCountdownMs: 3_999,
                CommonOpenerBuilder.PotionStep(
                    stepId: "prepull-potion",
                    triggerAtRemainingMs: PotionLeadMs,
                    expireBelowRemainingMs: 600,
                    condition: OpenerCondition.PotionEnabled,
                    failurePolicy: OpenerStepFailurePolicy.Skip,
                    hook: PotionHook),
                CommonOpenerBuilder.AtPullStep(
                    "pull",
                    in MachinistActions.Drill,
                    pullLeadMs: 0,
                    target: OpenerTargetSpec.CurrentTarget,
                    isPullInitiator: true,
                    hook: PullHook)),
            CommonOpenerBuilder.ZeroSecondTrack("0s", maxStartCountdownMs: 1_999),
        ]);

        return
        [
            OpenerProgram.Create(
                StandardId,
                "ai.mch.opener.standard",
                countdown,
                combatOpening: null,
                isDefault: true),
        ];
    }

    private OpenerHookResult ReassembleHook(in OpenerStepContext context)
    {
        var rawFrame = context.Frame;
        using var filtered = _noSplash.Bind(rawFrame, context.Settings);
        var frame = filtered ?? rawFrame;
        if (OpenerStateQuery.PullAlreadyStarted(frame))
            return OpenerHookResult.CompleteOpener;

        if (frame.BurstDisabled
            || !policy.CanPreparePullState(frame)
            || FrameQuery.OwnedStatusRemaining(frame, frame.Player.ObjectId, MachinistJobFacts.Reassembled) > 0)
            return OpenerHookResult.Skip;

        if (FrameQuery.Action(frame, MachinistActions.Reassemble.Key) is not
            {
                Availability: Availability.Available,
                IsUnlocked: true,
                ResolvedId: MachinistJobFacts.Reassemble
            } reassemble)
            return OpenerHookResult.Skip;

        var remainingMs = frame.Encounter.CountdownRemainingMs;
        var lockMs = Math.Max(frame.ExecutionWindow.WeaveLockBudgetMs ?? 600, reassemble.AnimationLockMs ?? 0);
        var minimumLeadMs = lockMs + (frame.ExecutionWindow.EstimatedLatencyMs ?? 0)
            + (frame.ExecutionWindow.SafetyMarginMs ?? 0);
        if (remainingMs is null || remainingMs <= minimumLeadMs)
            return OpenerHookResult.Skip;
        if (reassemble.CooldownRemainingMs is { } cooldownMs && cooldownMs >= remainingMs - minimumLeadMs)
            return OpenerHookResult.Skip;
        if (reassemble.IsUsable != true)
            return OpenerHookResult.Wait;

        // 整备是自身增益，副本倒计时期间即使尚未选中首领或暂未进射程也照常预拉。
        if (frame.Encounter.DutyState != DutyState.InProgress
            && !TargetQuery.TryAttackTarget(frame, out _, out _, MachinistJobFacts.WeaponRangeYalms))
            return OpenerHookResult.Skip;

        return OpenerHookResult.Execute(IntentBuild.Ogcd(MachinistActions.Reassemble.Key, target: ActionTarget.Self).Intent);
    }

    private OpenerHookResult PotionHook(in OpenerStepContext context)
    {
        var rawFrame = context.Frame;
        using var filtered = _noSplash.Bind(rawFrame, context.Settings);
        var frame = filtered ?? rawFrame;
        if (OpenerStateQuery.PullAlreadyStarted(frame))
            return OpenerHookResult.CompleteOpener;

        if (frame.BurstDisabled
            || !frame.AutoPotionEnabled
            || !policy.CanPreparePull(frame)
            || !TargetQuery.TryAttackTarget(frame, out var target, out _, MachinistJobFacts.WeaponRangeYalms)
            || !BurstPotionGuard.CanUse(frame, MachinistActions.Potion.Key, in target, long.MaxValue, long.MaxValue))
        {
            return OpenerHookResult.Skip;
        }

        var remainingMs = frame.Encounter.CountdownRemainingMs;
        var lockMs = Math.Max(BurstPotionGuard.AnimationLockMs, frame.ExecutionWindow.WeaveLockBudgetMs ?? 600);
        var minimumLeadMs = lockMs + (frame.ExecutionWindow.EstimatedLatencyMs ?? 0)
            + (frame.ExecutionWindow.SafetyMarginMs ?? 0);
        if (remainingMs is null || remainingMs <= minimumLeadMs)
            return OpenerHookResult.Skip;

        return OpenerHookResult.Execute(IntentBuild.Potion(MachinistActions.Potion.Key).Intent);
    }

    private OpenerHookResult PullHook(in OpenerStepContext context)
    {
        var rawFrame = context.Frame;
        using var filtered = _noSplash.Bind(rawFrame, context.Settings);
        var frame = filtered ?? rawFrame;
        if (OpenerStateQuery.PullAlreadyStarted(frame))
            return OpenerHookResult.CompleteOpener;

        var decision = policy.PreviewGcd(frame);
        if (decision.Outcome != ResolverOutcome.Execute)
            return OpenerHookResult.Wait;

        policy.BeginCountdownPull(frame);
        return OpenerHookResult.Execute(decision.Intent);
    }
}
