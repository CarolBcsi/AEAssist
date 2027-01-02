using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Jobs.Bard;

namespace AEAssist.ACR.BardAI;

/// <summary>
/// 诗人 v4 多档起手方案：
/// 2s+ 轨道执行 -1.5s 可选爆发药 → -0.8s 狂风蚀箭/爆发射击/强力射击拉怪；
/// 0s 轨道直接交还常规纯优先级循环（1G/2G/3G/4G 团辅落点继续由战斗爆发节拍设置精确控制）。
/// </summary>
internal static class BardOpener
{
    public const string StandardId = "standard";

    private const long PrePullPotionTriggerMs = 1_500;
    private const long PrePullPotionExpireMs = 900;
    private const long PrePullGcdLeadMs = 800;
    private const float AttackRange = 25f;

    /// <summary>构建诗人内置 v4 起手方案集合。</summary>
    public static OpenerProgram[] Build()
    {
        var countdown = new CountdownModule(
        [
            CommonOpenerBuilder.Track(
                "2s",
                minStartCountdownMs: 2_000,
                maxStartCountdownMs: null,
                CommonOpenerBuilder.PotionStep(
                    stepId: "prepull-potion",
                    triggerAtRemainingMs: PrePullPotionTriggerMs,
                    expireBelowRemainingMs: PrePullPotionExpireMs,
                    condition: OpenerCondition.PotionEnabled,
                    failurePolicy: OpenerStepFailurePolicy.Skip,
                    hook: PrePullPotionHook),
                CommonOpenerBuilder.AtPullStep(
                    stepId: "pull-gcd",
                    actionKey: BardActions.Of(BardAction.Stormbite).Key,
                    pullLeadMs: PrePullGcdLeadMs,
                    target: OpenerTargetSpec.CurrentTarget,
                    isPullInitiator: true,
                    hook: PrePullGcdHook)),
            CommonOpenerBuilder.ZeroSecondTrack("0s", maxStartCountdownMs: 1_999),
        ]);

        return
        [
            OpenerProgram.Create(
                StandardId,
                "ai.bard.opener.standard",
                countdown,
                combatOpening: null,
                isDefault: true),
        ];
    }

    private static OpenerHookResult PrePullPotionHook(in OpenerStepContext context)
    {
        var frame = context.Frame;
        if (!RoutineGuard.TryActiveLevel(frame, JobId.Bard, 1, 100, out _)
            || OpenerStateQuery.PullAlreadyStarted(frame))
            return OpenerHookResult.CompleteOpener;

        if (!frame.AutoPotionEnabled
            || frame.BurstDisabled
            || !TargetQuery.TryAttackTarget(frame, out var primary, out _, AttackRange)
            || !TargetQuery.IsBossOrHighEndTarget(frame, in primary)
            || (FrameQuery.OwnedStatusRemaining(frame, frame.Player.ObjectId, BurstPotionGuard.MedicatedStatusId) ?? 0) > 0
            || FrameQuery.RecentlyUsedAction(frame, BardActions.PotionKey, BurstPotionGuard.HoldMs)
            || !IsPotionReady(frame))
        {
            return OpenerHookResult.Skip;
        }

        return OpenerHookResult.Execute(IntentBuild.Potion(BardActions.PotionKey).Intent);
    }

    private static OpenerHookResult PrePullGcdHook(in OpenerStepContext context)
    {
        var frame = context.Frame;
        if (!RoutineGuard.TryActiveLevel(frame, JobId.Bard, 1, 100, out var level)
            || OpenerStateQuery.PullAlreadyStarted(frame))
            return OpenerHookResult.CompleteOpener;

        if (!TargetQuery.TryAttackTarget(frame, out var primary, out var native, AttackRange))
            return OpenerHookResult.Wait;

        var dotEnabled = !context.Settings.TryGetSetting(BardAiSettings.DotEnabled, out var dotVal)
            || dotVal.Kind != SettingValueKind.Bool
            || dotVal.Bool;

        if (level >= 100 && dotEnabled && IsGcdReady(frame, BardAction.Stormbite, primary.ObjectId, native))
        {
            return OpenerHookResult.Execute(
                IntentBuild.Gcd(BardActions.Of(BardAction.Stormbite).Key, ActionTarget.ForObjectId(primary.ObjectId)).Intent);
        }

        if (IsGcdReady(frame, BardAction.BurstShot, primary.ObjectId, native))
        {
            return OpenerHookResult.Execute(
                IntentBuild.Gcd(BardActions.Of(BardAction.BurstShot).Key, ActionTarget.ForObjectId(primary.ObjectId)).Intent);
        }

        if (IsGcdReady(frame, BardAction.HeavyShot, primary.ObjectId, native))
        {
            return OpenerHookResult.Execute(
                IntentBuild.Gcd(BardActions.Of(BardAction.HeavyShot).Key, ActionTarget.ForObjectId(primary.ObjectId)).Intent);
        }

        // 预吃爆发药动画锁或短暂未就绪期间等待释放，避免静默跳过拉怪 GCD。
        return OpenerHookResult.Wait;
    }

    private static bool IsPotionReady(ICombatFrame frame) =>
        FrameQuery.Action(frame, BardActions.PotionKey) is
        {
            Availability: Availability.Available,
            IsUnlocked: true,
            IsUsable: true,
            ResolvedId: not (null or 0u)
        };

    private static bool IsGcdReady(ICombatFrame frame, BardAction action, ulong targetId, ulong? nativeTarget)
    {
        ref readonly var entry = ref BardActions.EntryOf(action);
        if (!TargetQuery.IsReachableOrUnknown(frame, entry.Key, targetId))
            return false;
        var state = FrameQuery.Action(frame, entry.Key);
        return ActionReadyQuery.TryReadyResolved(
                frame,
                state,
                in entry,
                frame.AoeDisabled,
                out var resolvedId,
                targetObjectId: targetId)
            && resolvedId == entry.CanonicalId
            && ActionReadyQuery.AcceptsNativeTarget(state, nativeTarget);
    }
}
