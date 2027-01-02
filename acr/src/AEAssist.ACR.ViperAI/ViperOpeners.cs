using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using static AEAssist.ACR.ViperAI.ViperPolicy;
using static AEAssist4.Jobs.Viper.ViperActions;
using static AEAssist4.Jobs.Viper.ViperJobFacts;

namespace AEAssist.ACR.ViperAI;

/// <summary>蝰蛇剑士 v4 声明式多档起手方案：支持 1s+ 可选 -1.5s 爆发药与开怪衔接，以及 0s 交还。</summary>
internal static class ViperOpeners
{
    private const long PrePullPotionTriggerMs = 1_500;
    private const long PrePullPotionExpireMs = 500;
    private const long MeleePullLeadMs = 300;

    /// <summary>蝰蛇剑士标准起手预设（1s+ 可选 -1.5s 爆发药 + 咬噬/飞蛇之牙开怪；0s）。</summary>
    public static readonly OpenerProgram Standard = OpenerProgram.Create(
        id: "standard",
        displayNameKey: "ai.vpr.opener.standard", // 标准蝰蛇起手
        countdown: new CountdownModule(
        [
            CommonOpenerBuilder.Track(
                "1s",
                minStartCountdownMs: 1_000,
                maxStartCountdownMs: null,
                CommonOpenerBuilder.PotionStep(
                    "pre-potion",
                    triggerAtRemainingMs: PrePullPotionTriggerMs,
                    expireBelowRemainingMs: PrePullPotionExpireMs,
                    condition: OpenerCondition.PotionEnabled,
                    hook: EvaluatePrePullPotion),
                CommonOpenerBuilder.AtPullStep(
                    "pull",
                    in WrithingSnap,
                    pullLeadMs: CountdownLeadMs,
                    target: OpenerTargetSpec.CurrentTarget,
                    condition: OpenerCondition.Hook,
                    isPullInitiator: true,
                    hook: EvaluatePullAction)),
            CommonOpenerBuilder.ZeroSecondTrack("0s", 999),
        ]),
        combatOpening: null,
        descriptionKey: "ai.vpr.opener.standard_desc",
        minLevel: MinLevel,
        maxLevel: MaxLevel,
        isDefault: true);

    /// <summary>蝰蛇剑士全部内置起手方案列表。</summary>
    public static readonly OpenerProgram[] All = [Standard];

    private static OpenerHookResult EvaluatePrePullPotion(in OpenerStepContext context)
    {
        var frame = context.Frame;
        if (!frame.AutoPotionEnabled
            || frame.BurstDisabled
            || HasStatus(frame, BurstPotionGuard.MedicatedStatusId)
            || !TargetQuery.TryAttackTarget(frame, out var target, out _, RangedReach)
            || !TargetQuery.IsBossOrHighEndTarget(frame, in target)
            || !FrameQuery.ActionReady(frame, Potion.Key))
        {
            return OpenerHookResult.Skip;
        }

        return OpenerHookResult.Execute(
            IntentBuild.Potion(Potion.Key).Intent with
            {
                OgcdWeavePolicy = OgcdWeavePolicy.AllowIdle,
            });
    }

    private static OpenerHookResult EvaluatePullAction(in OpenerStepContext context)
    {
        var frame = context.Frame;
        if (!TryState(frame, out var level, out _))
            return OpenerHookResult.Skip;

        if (!TargetQuery.TryAttackTarget(frame, out var target, out var native, RangedReach))
            return OpenerHookResult.Wait;
        if (!TargetQuery.IsBossOrHighEndTarget(frame, in target))
            return OpenerHookResult.Skip;

        var distance = FrameQuery.HitboxDistanceYalms(frame.Player, target);
        var withinMelee = distance is <= MeleeRange;
        var hostile = ActionTarget.ForObjectId(target.ObjectId);
        var remaining = frame.Encounter.CountdownRemainingMs;

        if (withinMelee)
        {
            if (remaining is > MeleePullLeadMs)
                return OpenerHookResult.Wait;

            if (level >= ReavingFangsLevel
                && HasStatus(frame, HonedReaversStatus)
                && ReadyOnTarget(frame, ReavingFangs, in target, withinGeometryRange: true, native))
            {
                return OpenerHookResult.Execute(IntentBuild.Gcd(ReavingFangs.Key, hostile).Intent);
            }

            if (ReadyOnTarget(frame, SteelFangs, in target, withinGeometryRange: true, native))
                return OpenerHookResult.Execute(IntentBuild.Gcd(SteelFangs.Key, hostile).Intent);

            return OpenerHookResult.Wait;
        }

        var allowRangedFiller = !context.Settings.TryGetSetting(ViperSettings.AutoRangedFiller, out var fillerSetting)
            || fillerSetting.Kind != SettingValueKind.Bool
            || fillerSetting.Bool;
        if (allowRangedFiller
            && frame.Player.IsMoving != true
            && level >= WrithingSnapLevel
            && ReadyOnTarget(frame, WrithingSnap, in target, distance is <= RangedReach, native))
        {
            return OpenerHookResult.Execute(IntentBuild.Gcd(WrithingSnap.Key, hostile).Intent);
        }

        return OpenerHookResult.Wait;
    }
}
