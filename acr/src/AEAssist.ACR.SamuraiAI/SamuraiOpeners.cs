using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Jobs;
using static AEAssist.ACR.SamuraiAI.SamuraiPolicy;
using static AEAssist4.Jobs.Samurai.SamuraiActions;
using static AEAssist4.Jobs.Samurai.SamuraiJobFacts;

namespace AEAssist.ACR.SamuraiAI;

/// <summary>武士 v4 声明式多档起手方案：支持 14s+ 长倒计时明镜止水、5s 短倒计时与 0s 开怪交还。</summary>
internal static class SamuraiOpeners
{
    private const long PrePullPotionTriggerMs = 2_500;
    private const long PrePullPotionExpireMs = 800;
    private const long PrePullTrueNorthTriggerMs = 2_000;
    private const long PrePullTrueNorthExpireMs = 400;

    /// <summary>武士标准多档起手预设（14s+ 明镜止水 + 可选爆发药/真北 -> 开怪；5s 短明镜 -> 开怪；0s）。</summary>
    public static readonly OpenerProgram Standard = OpenerProgram.Create(
        id: "standard",
        displayNameKey: "ai.sam.opener.standard", // 标准明镜起手
        countdown: new CountdownModule(
        [
            CommonOpenerBuilder.Track(
                "14s",
                minStartCountdownMs: 14_000,
                maxStartCountdownMs: null,
                CommonOpenerBuilder.FixedWindowStep(
                    "meikyo",
                    in MeikyoShisui,
                    triggerAtRemainingMs: PrePullMeikyoMaxLeadMs,
                    expireBelowRemainingMs: 10_000,
                    target: OpenerTargetSpec.Self,
                    condition: OpenerCondition.Hook,
                    hook: EvaluatePrePullMeikyo),
                CommonOpenerBuilder.PotionStep(
                    "pre-potion",
                    triggerAtRemainingMs: PrePullPotionTriggerMs,
                    expireBelowRemainingMs: PrePullPotionExpireMs,
                    condition: OpenerCondition.PotionEnabled,
                    hook: EvaluatePrePullPotion),
                CommonOpenerBuilder.FixedWindowStep(
                    "pre-true-north",
                    in TrueNorth,
                    triggerAtRemainingMs: PrePullTrueNorthTriggerMs,
                    expireBelowRemainingMs: PrePullTrueNorthExpireMs,
                    target: OpenerTargetSpec.Self,
                    condition: OpenerCondition.Hook,
                    hook: EvaluatePrePullTrueNorth),
                CommonOpenerBuilder.AtPullStep(
                    "pull",
                    in Gekko,
                    pullLeadMs: EnpiPullLeadMs,
                    target: OpenerTargetSpec.CurrentTarget,
                    condition: OpenerCondition.Hook,
                    isPullInitiator: true,
                    hook: EvaluatePullAction)),
            CommonOpenerBuilder.Track(
                "5s",
                minStartCountdownMs: 3_000,
                maxStartCountdownMs: 13_999,
                CommonOpenerBuilder.FixedWindowStep(
                    "meikyo-short",
                    in MeikyoShisui,
                    triggerAtRemainingMs: 13_999,
                    expireBelowRemainingMs: PrePullMeikyoMinLeadMs,
                    target: OpenerTargetSpec.Self,
                    condition: OpenerCondition.Hook,
                    hook: EvaluatePrePullMeikyo),
                CommonOpenerBuilder.PotionStep(
                    "pre-potion",
                    triggerAtRemainingMs: PrePullPotionTriggerMs,
                    expireBelowRemainingMs: PrePullPotionExpireMs,
                    condition: OpenerCondition.PotionEnabled,
                    hook: EvaluatePrePullPotion),
                CommonOpenerBuilder.FixedWindowStep(
                    "pre-true-north",
                    in TrueNorth,
                    triggerAtRemainingMs: PrePullTrueNorthTriggerMs,
                    expireBelowRemainingMs: PrePullTrueNorthExpireMs,
                    target: OpenerTargetSpec.Self,
                    condition: OpenerCondition.Hook,
                    hook: EvaluatePrePullTrueNorth),
                CommonOpenerBuilder.AtPullStep(
                    "pull",
                    in Gekko,
                    pullLeadMs: EnpiPullLeadMs,
                    target: OpenerTargetSpec.CurrentTarget,
                    condition: OpenerCondition.Hook,
                    isPullInitiator: true,
                    hook: EvaluatePullAction)),
            CommonOpenerBuilder.ZeroSecondTrack("0s", 2_999),
        ]),
        combatOpening: null,
        descriptionKey: "ai.sam.opener.standard_desc",
        minLevel: MinLevel,
        maxLevel: MaxLevel,
        isDefault: true);

    /// <summary>武士全部内置起手方案列表。</summary>
    public static readonly OpenerProgram[] All = [Standard];

    private static OpenerHookResult EvaluatePrePullMeikyo(in OpenerStepContext context)
    {
        var frame = context.Frame;
        if (!TryLevel(frame, out var level)
            || level < MeikyoShisuiLevel
            || frame.BurstDisabled
            || HasStatus(frame, MeikyoShisuiStatus)
            || HasStatus(frame, TendoStatus)
            || FollowUpGuard.IsAwaitingStatus(frame, in MeikyoShisui, MeikyoGraceMs, MeikyoFinisherIds))
        {
            return OpenerHookResult.Skip;
        }

        if (ChannelGuard.IsChannelingOrStarting(frame, ChannelGuard.SamuraiMeditateStatus, Meditate.Key))
            return OpenerHookResult.Wait;

        if (!TargetQuery.TryAttackTarget(frame, out var preTarget, out _, EnpiRange))
            return OpenerHookResult.Wait;
        if (!TargetQuery.IsBossOrHighEndTarget(frame, in preTarget))
            return OpenerHookResult.Skip;

        if (PendingEffectQuery.IsActionOnDebounce(frame, in MeikyoShisui, MeikyoGraceMs))
            return OpenerHookResult.Skip;

        if (!Ready(frame, MeikyoShisui))
        {
            var state = FrameQuery.Action(frame, MeikyoShisui.Key);
            return state is { CurrentCharges: 0 } ? OpenerHookResult.Skip : OpenerHookResult.Wait;
        }

        return OpenerHookResult.Execute(
            IntentBuild.Ogcd(MeikyoShisui.Key, target: ActionTarget.Self).Intent with
            {
                OgcdWeavePolicy = OgcdWeavePolicy.AllowIdle,
            });
    }

    private static OpenerHookResult EvaluatePrePullPotion(in OpenerStepContext context)
    {
        var frame = context.Frame;
        if (OpenerStateQuery.PullAlreadyStarted(frame)
            || !frame.AutoPotionEnabled
            || frame.BurstDisabled
            || HasStatus(frame, BurstPotionGuard.MedicatedStatusId)
            || FrameQuery.RecentlyUsedAction(frame, Potion.Key, BurstPotionGuard.HoldMs))
        {
            return OpenerHookResult.Skip;
        }

        if (FrameQuery.Action(frame, Potion.Key) is not { Availability: Availability.Available, IsUnlocked: true } potionState
            || (potionState.IsOffCooldown == false
                && (potionState.CooldownRemainingMs is not { } cd
                    || frame.Encounter.CountdownRemainingMs is not { } rem
                    || rem - cd < PrePullPotionExpireMs)))
        {
            return OpenerHookResult.Skip;
        }

        if (!TargetQuery.TryAttackTarget(frame, out var preTarget, out _, EnpiRange))
            return OpenerHookResult.Wait;
        if (!TargetQuery.IsBossOrHighEndTarget(frame, in preTarget))
            return OpenerHookResult.Skip;

        if (!FrameQuery.ActionReady(frame, Potion.Key))
            return OpenerHookResult.Wait;

        return OpenerHookResult.Execute(
            IntentBuild.Potion(Potion.Key).Intent with
            {
                OgcdWeavePolicy = OgcdWeavePolicy.AllowIdle,
            });
    }

    private static OpenerHookResult EvaluatePrePullTrueNorth(in OpenerStepContext context)
    {
        var frame = context.Frame;
        if (OpenerStateQuery.PullAlreadyStarted(frame)
            || !frame.AutoTrueNorthEnabled
            || !TryLevel(frame, out var level)
            || level < TrueNorthLevel
            || HasStatus(frame, TrueNorthStatus)
            || FrameQuery.Action(frame, TrueNorth.Key) is not { Availability: Availability.Available, IsUnlocked: true } tnState
            || tnState.CurrentCharges == 0
            || (tnState.CurrentCharges is null && tnState.IsOffCooldown == false))
        {
            return OpenerHookResult.Skip;
        }

        if (!TargetQuery.TryAttackTarget(frame, out var preTarget, out _, EnpiRange))
            return OpenerHookResult.Wait;

        if (!TargetQuery.IsBossOrHighEndTarget(frame, in preTarget)
            || preTarget.IsOmnidirectional == true
            || MeleePositionalQuery.EvaluatePlayerSector(frame.Player, in preTarget) == JobActionPositional.Rear)
        {
            return OpenerHookResult.Skip;
        }

        if (!HasStatus(frame, MeikyoShisuiStatus))
        {
            return FollowUpGuard.IsAwaitingStatus(frame, in MeikyoShisui, MeikyoGraceMs, MeikyoFinisherIds)
                ? OpenerHookResult.Wait
                : OpenerHookResult.Skip;
        }

        // 预吃爆发药动画锁期间等待真北就绪，由步骤过期阈值（400ms）兜底。
        if (!Ready(frame, TrueNorth))
            return OpenerHookResult.Wait;

        return OpenerHookResult.Execute(
            IntentBuild.Ogcd(TrueNorth.Key, target: ActionTarget.Self).Intent with
            {
                OgcdWeavePolicy = OgcdWeavePolicy.AllowIdle,
            });
    }

    private static OpenerHookResult EvaluatePullAction(in OpenerStepContext context)
    {
        var frame = context.Frame;
        if (!TryLevel(frame, out var level)
            || !TargetQuery.TryAttackTarget(frame, out var preTarget, out _, EnpiRange))
        {
            return OpenerHookResult.Wait;
        }

        if (!TargetQuery.IsBossOrHighEndTarget(frame, in preTarget))
            return OpenerHookResult.Skip;

        var hostile = ActionTarget.ForObjectId(preTarget.ObjectId);
        var distance = FrameQuery.HitboxDistanceYalms(frame.Player, preTarget);
        var withinMelee = distance is <= MeleeRange;
        var hasMeikyo = HasStatus(frame, MeikyoShisuiStatus);
        var isMeikyoPending = !hasMeikyo
            && FollowUpGuard.IsAwaitingStatus(frame, in MeikyoShisui, MeikyoGraceMs, MeikyoFinisherIds);
        var remaining = frame.Encounter.CountdownRemainingMs;

        if (withinMelee)
        {
            if (remaining is > MeleePullLeadMs || isMeikyoPending)
                return OpenerHookResult.Wait;

            if (hasMeikyo)
            {
                if (level >= GekkoLevel && ReadyOnTarget(frame, Gekko, preTarget, withinRange: true))
                    return OpenerHookResult.Execute(IntentBuild.Gcd(Gekko.Key, hostile).Intent);
                if (level >= KashaLevel && ReadyOnTarget(frame, Kasha, preTarget, withinRange: true))
                    return OpenerHookResult.Execute(IntentBuild.Gcd(Kasha.Key, hostile).Intent);
            }

            if (ReadyOnTarget(frame, Hakaze, preTarget, withinRange: true))
                return OpenerHookResult.Execute(IntentBuild.Gcd(Hakaze.Key, hostile).Intent);

            return OpenerHookResult.Wait;
        }

        var allowRangedFiller = !context.Settings.TryGetSetting(SamuraiSettings.AutoRangedFiller, out var fillerSetting)
            || fillerSetting.Kind != SettingValueKind.Bool
            || fillerSetting.Bool;
        if (hasMeikyo || isMeikyoPending || frame.Player.IsMoving == true || remaining is > EnpiPullLeadMs || !allowRangedFiller)
            return OpenerHookResult.Wait;

        if (ReadyOnTarget(frame, preTarget, distance is <= EnpiRange, Enpi))
            return OpenerHookResult.Execute(IntentBuild.Gcd(Enpi.Key, hostile).Intent);

        return OpenerHookResult.Wait;
    }
}
