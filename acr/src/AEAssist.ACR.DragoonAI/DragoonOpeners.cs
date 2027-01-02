using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using static AEAssist.ACR.DragoonAI.DragoonPolicy;
using static AEAssist4.Jobs.Dragoon.DragoonActions;
using static AEAssist4.Jobs.Dragoon.DragoonJobFacts;

namespace AEAssist.ACR.DragoonAI;

/// <summary>龙骑士 v4 声明式多档起手方案：支持 1s+ 可选 -1.5s 爆发药与开怪衔接，以及 0s 交还。</summary>
internal static class DragoonOpeners
{
    private const long PrePullPotionTriggerMs = 1_500;
    private const long PrePullPotionExpireMs = 500;
    private const long CountdownPullLeadMs = 500;

    /// <summary>龙骑士标准起手预设（1s+ 可选 -1.5s 爆发药 + 精准刺/贯穿尖开怪；0s）。</summary>
    public static readonly OpenerProgram Standard = OpenerProgram.Create(
        id: "standard",
        displayNameKey: "ai.drg.opener.standard", // 标准龙骑士起手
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
                    in TrueThrust,
                    pullLeadMs: CountdownPullLeadMs,
                    target: OpenerTargetSpec.CurrentTarget,
                    condition: OpenerCondition.Hook,
                    isPullInitiator: true,
                    hook: EvaluatePullAction)),
            CommonOpenerBuilder.ZeroSecondTrack("0s", 999),
        ]),
        combatOpening: null,
        descriptionKey: "ai.drg.opener.standard_desc",
        minLevel: MinLevel,
        maxLevel: MaxLevel,
        isDefault: true);

    /// <summary>龙骑士全部内置起手方案列表。</summary>
    public static readonly OpenerProgram[] All = [Standard];

    private static OpenerHookResult EvaluatePrePullPotion(in OpenerStepContext context)
    {
        var frame = context.Frame;
        if (!frame.AutoPotionEnabled
            || frame.BurstDisabled
            || Remaining(frame, BurstPotionGuard.MedicatedStatusId) > 0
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
        if (!TryState(frame, out _, out _))
            return OpenerHookResult.Skip;

        if (!TargetQuery.TryAttackTarget(frame, out var target, out var native, RangedReach))
            return OpenerHookResult.Wait;
        if (!TargetQuery.IsBossOrHighEndTarget(frame, in target))
            return OpenerHookResult.Skip;

        var distance = FrameQuery.HitboxDistanceYalms(frame.Player, target);
        var hostile = ActionTarget.ForObjectId(target.ObjectId);
        if (ReadyOnTarget(frame, TrueThrust, in target, distance, MeleeRange, native))
            return OpenerHookResult.Execute(IntentBuild.Gcd(TrueThrust.Key, hostile).Intent);

        var allowRangedFiller = !context.Settings.TryGetSetting(DragoonSettings.AutoRangedFiller, out var fillerSetting)
            || fillerSetting.Kind != SettingValueKind.Bool
            || fillerSetting.Bool;
        if (allowRangedFiller
            && frame.Player.IsMoving != true
            && ReadyOnTarget(frame, PiercingTalon, in target, distance, RangedReach, native))
        {
            return OpenerHookResult.Execute(IntentBuild.Gcd(PiercingTalon.Key, hostile).Intent);
        }

        return OpenerHookResult.Wait;
    }
}
