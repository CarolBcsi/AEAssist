using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using static AEAssist4.Jobs.Dancer.DancerActions;
using static AEAssist4.Jobs.Dancer.DancerJobFacts;

namespace AEAssist.ACR.DancerAI;

/// <summary>
/// 舞者 v4 多档起手方案：
/// 15s+ 轨道自动闭式舞伴并预跳标准舞步，归零前 0.5s 双色收尾开怪；
/// 5s 轨道自动闭式舞伴并直接开怪；0s 轨道直接交还常规循环；
/// 进战首窗在标准舞步结束后安全穿插可选爆发药（修复旧版 -15.5s 过早喝药缺陷）。
/// </summary>
internal static class DancerOpener
{
    public const string StandardId = "standard";
    private const long PullLeadMs = 500;

    /// <summary>构建舞者内置 v4 起手方案集合。</summary>
    public static OpenerProgram[] Build()
    {
        var countdown = new CountdownModule(
        [
            CommonOpenerBuilder.Track(
                "15s",
                minStartCountdownMs: 14_000,
                maxStartCountdownMs: null,
                CommonOpenerBuilder.FixedWindowStep(
                    "closed-position",
                    in ClosedPosition,
                    triggerAtRemainingMs: 30_000,
                    expireBelowRemainingMs: 1_000,
                    target: OpenerTargetSpec.Self,
                    hook: ClosedPositionHook),
                CommonOpenerBuilder.FixedWindowStep(
                    "standard-step",
                    in StandardStep,
                    triggerAtRemainingMs: 15_000,
                    expireBelowRemainingMs: 4_500,
                    target: OpenerTargetSpec.Self,
                    hook: StandardStepHook),
                CommonOpenerBuilder.AfterPreviousStep(
                    "step-1",
                    in Emboite,
                    minDelayMs: 0,
                    expireBelowRemainingMs: 1_500,
                    target: OpenerTargetSpec.Self,
                    hook: DanceStepOneHook),
                CommonOpenerBuilder.AfterPreviousStep(
                    "step-2",
                    in Entrechat,
                    minDelayMs: 0,
                    expireBelowRemainingMs: 800,
                    target: OpenerTargetSpec.Self,
                    hook: DanceStepTwoHook),
                CommonOpenerBuilder.AtPullStep(
                    "double-standard-finish",
                    in DoubleStandardFinish,
                    pullLeadMs: PullLeadMs,
                    target: OpenerTargetSpec.Self,
                    isPullInitiator: true,
                    hook: PullFinishHook)),
            CommonOpenerBuilder.Track(
                "5s",
                minStartCountdownMs: 3_000,
                maxStartCountdownMs: 13_999,
                CommonOpenerBuilder.FixedWindowStep(
                    "closed-position",
                    in ClosedPosition,
                    triggerAtRemainingMs: 13_999,
                    expireBelowRemainingMs: 1_000,
                    target: OpenerTargetSpec.Self,
                    hook: ClosedPositionHook),
                CommonOpenerBuilder.AtPullStep(
                    "quick-pull",
                    in Cascade,
                    pullLeadMs: PullLeadMs,
                    target: OpenerTargetSpec.CurrentTarget,
                    isPullInitiator: true,
                    hook: PullFinishHook)),
            CommonOpenerBuilder.ZeroSecondTrack("0s", maxStartCountdownMs: 2_999),
        ]);

        var combatOpening = new CombatOpeningModule(
            Steps:
            [
                CommonOpenerBuilder.OpeningPotionStep(
                    stepId: "opening-potion",
                    weave: WeaveTiming.Asap,
                    condition: OpenerCondition.PotionEnabled,
                    failurePolicy: OpenerStepFailurePolicy.Skip,
                    maxRetries: 1,
                    stepTimeoutMs: 2_000,
                    hook: OpeningPotionHook),
            ],
            FallbackMode: OpeningFallbackMode.YieldOnMechanicsBlock,
            DefaultManualDeviation: ManualDeviationPolicy.HandBackToRotation,
            MaxDurationMs: 5_000);

        return
        [
            OpenerProgram.Create(
                StandardId,
                "ai.dnc.opener.standard",
                countdown,
                combatOpening,
                isDefault: true),
        ];
    }

    private static OpenerHookResult ClosedPositionHook(in OpenerStepContext context)
    {
        var frame = context.Frame;
        if (!DancerPolicy.TryState(frame, out var level, out var gauge)
            || OpenerStateQuery.PullAlreadyStarted(frame))
            return OpenerHookResult.CompleteOpener;

        var autoPartner = !context.Settings.TryGetSetting(DancerSettings.AutoPartner, out var val)
            || val.Kind != SettingValueKind.Bool
            || val.Bool;
        if (!autoPartner
            || level < ClosedPositionLevel
            || gauge.IsDancing
            || DancerPolicy.HasStatus(frame, ClosedPositionStatus)
            || DancerPolicy.BestPartner(frame) is not { } partner)
        {
            return OpenerHookResult.Skip;
        }

        return OpenerHookResult.Execute(
            IntentBuild.Ogcd(ClosedPosition.Key, target: ActionTarget.ForObjectId(partner)).Intent);
    }

    private static OpenerHookResult StandardStepHook(in OpenerStepContext context)
    {
        var frame = context.Frame;
        if (!DancerPolicy.TryState(frame, out var level, out var gauge)
            || OpenerStateQuery.PullAlreadyStarted(frame))
            return OpenerHookResult.CompleteOpener;

        if (gauge.IsDancing
            || level < StandardStepLevel
            || FrameQuery.OwnedStatusRemaining(frame, frame.Player.ObjectId, StandardFinishStatus) > 15_000)
        {
            return OpenerHookResult.Skip;
        }

        if (FrameQuery.Action(frame, StandardStep.Key) is not
            {
                Availability: Availability.Available,
                IsUnlocked: true,
                ResolvedId: StandardStepId
            } state)
        {
            return OpenerHookResult.Skip;
        }

        if (state.IsOffCooldown == false
            && (state.CooldownRemainingMs is not { } cd
                || frame.Encounter.CountdownRemainingMs is not { } rem
                || rem - cd < 4_500))
        {
            return OpenerHookResult.Skip;
        }

        // 刚按完闭式舞姿仍在 600ms 动画锁内时等待窗口释放，由步骤过期阈值（4.5s）兜底。
        if (!DancerPolicy.CanStartStandardStep(frame))
            return OpenerHookResult.Wait;

        return OpenerHookResult.Execute(IntentBuild.Gcd(StandardStep.Key, ActionTarget.Self).Intent);
    }

    private static OpenerHookResult DanceStepOneHook(in OpenerStepContext context) =>
        EvaluateDanceStep(context.Frame, expectedCompleted: 0);

    private static OpenerHookResult DanceStepTwoHook(in OpenerStepContext context) =>
        EvaluateDanceStep(context.Frame, expectedCompleted: 1);

    private static OpenerHookResult EvaluateDanceStep(ICombatFrame frame, byte expectedCompleted)
    {
        if (!DancerPolicy.TryState(frame, out _, out var gauge)
            || OpenerStateQuery.PullAlreadyStarted(frame))
            return OpenerHookResult.CompleteOpener;

        if (!gauge.IsDancing)
        {
            return FollowUpGuard.IsAwaitingStatus(frame, in StandardStep, DancerPolicy.TransitionGraceMs, DancerPolicy.DanceStepFollowUpIds)
                ? OpenerHookResult.Wait
                : OpenerHookResult.Skip;
        }

        if (gauge.CompletedSteps > expectedCompleted)
            return OpenerHookResult.Skip;
        if (gauge.CompletedSteps < expectedCompleted)
            return OpenerHookResult.Wait;

        if (DancerPolicy.StepAction(gauge.NextStepActionId) is not { } step)
            return OpenerHookResult.Skip;

        return DancerPolicy.Ready(frame, step)
            ? OpenerHookResult.Execute(IntentBuild.Gcd(step.Key, ActionTarget.Self).Intent)
            : OpenerHookResult.Wait;
    }

    private static OpenerHookResult PullFinishHook(in OpenerStepContext context)
    {
        var frame = context.Frame;
        if (!DancerPolicy.TryState(frame, out _, out var gauge)
            || OpenerStateQuery.PullAlreadyStarted(frame))
            return OpenerHookResult.CompleteOpener;

        if (gauge.IsDancing && gauge.CompletedSteps >= StandardStepsRequired)
        {
            if (!TargetQuery.TryAttackTarget(frame, out _, out _, FinishRadius))
                return OpenerHookResult.Wait;

            return DancerPolicy.PickStandardFinish(frame) is { } finish
                ? OpenerHookResult.Execute(IntentBuild.Gcd(finish.Key, ActionTarget.Self).Intent)
                : OpenerHookResult.Wait;
        }

        if (!gauge.IsDancing
            && !frame.BurstDisabled
            && TargetQuery.TryAttackTarget(frame, out _, out _, FinishRadius)
            && DancerPolicy.CanStartTechnicalStep(frame))
        {
            return OpenerHookResult.Execute(IntentBuild.Gcd(TechnicalStep.Key, ActionTarget.Self).Intent);
        }

        if (FrameQuery.Action(frame, Cascade.Key) is not { Availability: Availability.Available, IsUnlocked: true })
            return OpenerHookResult.Skip;

        if (!TargetQuery.TryAttackTarget(frame, out _, out var native, AttackRange))
            return OpenerHookResult.Wait;

        return DancerPolicy.Ready(frame, Cascade, native)
            ? OpenerHookResult.Execute(IntentBuild.Gcd(Cascade.Key).Intent)
            : OpenerHookResult.Wait;
    }

    private static OpenerHookResult OpeningPotionHook(in OpenerStepContext context)
    {
        var frame = context.Frame;
        if (!DancerPolicy.TryState(frame, out _, out var gauge))
            return OpenerHookResult.CompleteOpener;

        if (!frame.AutoPotionEnabled
            || frame.BurstDisabled
            || (FrameQuery.OwnedStatusRemaining(frame, frame.Player.ObjectId, BurstPotionGuard.MedicatedStatusId) ?? 0) > 0
            || FrameQuery.RecentlyUsedAction(frame, Potion.Key, BurstPotionGuard.HoldMs))
        {
            return OpenerHookResult.Skip;
        }

        if (FrameQuery.Action(frame, Potion.Key) is not
            {
                Availability: Availability.Available,
                IsUnlocked: true
            } potionState
            || potionState.CooldownRemainingMs is > 2_000
            || (potionState.IsOffCooldown == false && potionState.CooldownRemainingMs is null))
        {
            return OpenerHookResult.Skip;
        }

        // 进战首帧仍在舞步收尾或双色标准舞步结束的 600ms 动画锁内时短暂等待（受 stepTimeoutMs=2000 兜底）；
        // 双色标准舞步结束为 1.5s 短 GCD（600ms 动画锁后仅余 ~900ms），须在单插槽直接喝药而不受 2.5s 常规 GCD HasWeaveRoom 约束。
        if (gauge.IsDancing || frame.ExecutionWindow.AnimationLockRemainingMs is > 0)
            return OpenerHookResult.Wait;

        if (!TargetQuery.TryAttackTarget(frame, out var target, out _, AttackRange))
            return OpenerHookResult.Wait;

        if (!TargetQuery.IsBossOrHighEndTarget(frame, in target))
            return OpenerHookResult.Skip;

        if (!FrameQuery.ActionReady(frame, Potion.Key))
            return OpenerHookResult.Wait;

        return OpenerHookResult.Execute(IntentBuild.Potion(Potion.Key).Intent);
    }
}
