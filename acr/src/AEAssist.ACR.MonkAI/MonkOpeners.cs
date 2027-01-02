using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Jobs;
using static AEAssist4.Jobs.Monk.MonkActions;
using static AEAssist4.Jobs.Monk.MonkJobFacts;

namespace AEAssist.ACR.MonkAI;

/// <summary>
/// 武僧 v4 声明式多档起手方案：支持 15s+ 蓄斗气 → 演武 → 开怪、5s 短倒计时补齐缺失斗气/演武 → 开怪与 0s 交还；
/// 与 <see cref="MonkSettings.OpenerBlitz"/> 必杀技命轮组合完全正交。
/// </summary>
internal static class MonkOpeners
{
    private const long PullLeadMs = 500;
    private const long MeditationTriggerMaxMs = 25_000;
    private const long MeditationExpireMs = 1_200;
    private const long FormShiftTriggerMaxMs = 15_000;
    private const long FormShiftExpireMs = 1_000;

    /// <summary>武僧标准斗气演武起手预设（15s+ 蓄斗气→演武→开怪；5s 补齐缺失→开怪；0s）。</summary>
    public static readonly OpenerProgram Standard = OpenerProgram.Create(
        id: "standard",
        displayNameKey: "ai.mnk.opener.standard", // 标准斗气演武起手
        countdown: new CountdownModule(
        [
            CommonOpenerBuilder.Track(
                "15s",
                minStartCountdownMs: 15_000,
                maxStartCountdownMs: null,
                CommonOpenerBuilder.FixedWindowStep(
                    "meditation",
                    in SteeledMeditation,
                    triggerAtRemainingMs: MeditationTriggerMaxMs,
                    expireBelowRemainingMs: MeditationExpireMs,
                    target: OpenerTargetSpec.Self,
                    condition: OpenerCondition.Hook,
                    hook: EvaluatePrePullMeditation),
                CommonOpenerBuilder.FixedWindowStep(
                    "form-shift",
                    in FormShift,
                    triggerAtRemainingMs: FormShiftTriggerMaxMs,
                    expireBelowRemainingMs: FormShiftExpireMs,
                    target: OpenerTargetSpec.Self,
                    condition: OpenerCondition.Hook,
                    hook: EvaluatePrePullFormShift),
                CommonOpenerBuilder.AtPullStep(
                    "pull",
                    in DragonKick,
                    pullLeadMs: PullLeadMs,
                    target: OpenerTargetSpec.CurrentTarget,
                    condition: OpenerCondition.Hook,
                    isPullInitiator: true,
                    hook: EvaluatePullAction)),
            CommonOpenerBuilder.Track(
                "5s",
                minStartCountdownMs: 3_000,
                maxStartCountdownMs: 14_999,
                CommonOpenerBuilder.FixedWindowStep(
                    "meditation-short",
                    in SteeledMeditation,
                    triggerAtRemainingMs: 14_999,
                    expireBelowRemainingMs: MeditationExpireMs,
                    target: OpenerTargetSpec.Self,
                    condition: OpenerCondition.Hook,
                    hook: EvaluatePrePullMeditation),
                CommonOpenerBuilder.FixedWindowStep(
                    "form-shift-short",
                    in FormShift,
                    triggerAtRemainingMs: 14_999,
                    expireBelowRemainingMs: FormShiftExpireMs,
                    target: OpenerTargetSpec.Self,
                    condition: OpenerCondition.Hook,
                    hook: EvaluatePrePullFormShift),
                CommonOpenerBuilder.AtPullStep(
                    "pull",
                    in DragonKick,
                    pullLeadMs: PullLeadMs,
                    target: OpenerTargetSpec.CurrentTarget,
                    condition: OpenerCondition.Hook,
                    isPullInitiator: true,
                    hook: EvaluatePullAction)),
            CommonOpenerBuilder.ZeroSecondTrack("0s", 2_999),
        ]),
        combatOpening: null,
        descriptionKey: "ai.mnk.opener.standard_desc",
        minLevel: MinLevel,
        maxLevel: MaxLevel,
        isDefault: true);

    /// <summary>武僧全部内置起手方案列表。</summary>
    public static readonly OpenerProgram[] All = [Standard];

    private static OpenerHookResult EvaluatePrePullMeditation(in OpenerStepContext context)
    {
        var frame = context.Frame;
        if (!TryState(frame, out var level, out var gauge)
            || level < SteelPeakLevel
            || gauge.Chakra >= ChakraCap)
        {
            return OpenerHookResult.Skip;
        }

        return MonkPolicy.Ready(frame, SteeledMeditation)
            ? OpenerHookResult.Execute(IntentBuild.Gcd(SteeledMeditation.Key, ActionTarget.Self).Intent)
            : OpenerHookResult.Wait;
    }

    private static OpenerHookResult EvaluatePrePullFormShift(in OpenerStepContext context)
    {
        var frame = context.Frame;
        if (!TryState(frame, out var level, out var gauge)
            || level < FormShiftLevel
            || MonkPolicy.ReadPerfectBalanceStacks(frame) > 0
            || (level >= MasterfulBlitzLevel
                && (MonkPolicy.CountBeastChakras(in gauge) >= BeastChakraCount || gauge.BlitzRemainingMs > 0))
            || MonkPolicy.HasStatus(frame, FormlessFistStatus))
        {
            return OpenerHookResult.Skip;
        }

        return MonkPolicy.Ready(frame, FormShift)
            ? OpenerHookResult.Execute(IntentBuild.Gcd(FormShift.Key, ActionTarget.Self).Intent)
            : OpenerHookResult.Wait;
    }

    private static OpenerHookResult EvaluatePullAction(in OpenerStepContext context)
    {
        var frame = context.Frame;
        if (!TryState(frame, out var level, out var gauge))
            return OpenerHookResult.Skip;

        var target = MonkPolicy.AttackTarget(frame);
        if (target is not { } pullTarget)
            return OpenerHookResult.Wait;
        if (!TargetQuery.IsBossOrHighEndTarget(frame, in pullTarget))
            return OpenerHookResult.Skip;

        var distance = FrameQuery.HitboxDistanceYalms(frame.Player, pullTarget);
        var hostile = ActionTarget.ForObjectId(pullTarget.ObjectId);
        var opener = level >= DragonKickLevel && gauge.OpoOpoFury == 0 ? DragonKick : Bootshine;
        if (MonkPolicy.ReadyOnTarget(frame, opener, target, distance is <= MeleeRange))
            return OpenerHookResult.Execute(IntentBuild.Gcd(opener.Key, hostile).Intent);

        var holdThunderclapMoving = !context.Settings.TryGetSetting(MonkSettings.HoldThunderclapWhileMoving, out var setting)
            || setting.Kind != SettingValueKind.Bool
            || setting.Bool;
        if (level >= ThunderclapLevel
            && (!holdThunderclapMoving || frame.Player.IsMoving != true)
            && frame.WorldHints.IsDashSafe != false
            && frame.WorldHints.ImminentSpecialMode != WorldSpecialMode.NoMovement
            && !PendingEffectQuery.WasActionRecentlyRejected(frame, Thunderclap.Key, 500)
            && distance is > MeleeRange and <= ThunderclapRange
            && MonkPolicy.ReadyOnTarget(frame, Thunderclap, target, distance is <= ThunderclapRange))
        {
            return OpenerHookResult.Execute(
                IntentBuild.Ogcd(Thunderclap.Key, target: hostile).Intent with
                {
                    OgcdWeavePolicy = OgcdWeavePolicy.AllowIdle,
                });
        }

        return OpenerHookResult.Wait;
    }

    private static bool TryState(ICombatFrame frame, out byte level, out MonkGauge gauge)
    {
        gauge = frame.JobGauge?.Monk ?? default;
        return RoutineGuard.TryActiveLevel(frame, JobId.Monk, MinLevel, MaxLevel, out level)
            && frame.JobGauge?.Monk is not null;
    }
}
