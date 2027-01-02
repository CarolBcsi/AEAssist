using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using static AEAssist.ACR.ReaperAI.ReaperPolicy;
using static AEAssist4.Jobs.Reaper.ReaperActions;
using static AEAssist4.Jobs.Reaper.ReaperJobFacts;

namespace AEAssist.ACR.ReaperAI;

/// <summary>
/// 钐镰客 v4 声明式多档起手方案：支持 5s+ 缺失时补播魂种 → 动态预读勾刃开怪，以及 0s 兜底交还；
/// 与 <see cref="ReaperSettings.OpenerArcaneGcd"/>（1G/2G/3G 神秘环对齐）保持正交。
/// </summary>
internal static class ReaperOpeners
{
    private const long SoulsowTriggerMaxMs = 30_000;
    private const long SoulsowExpireMs = 2_200;

    /// <summary>钐镰客标准播魂种与动态预读勾刃起手预设（5s+ 播魂种→勾刃；0s）。</summary>
    public static readonly OpenerProgram Standard = OpenerProgram.Create(
        id: "standard",
        displayNameKey: "ai.rpr.opener.standard", // 标准勾刃预读起手
        countdown: new CountdownModule(
        [
            CommonOpenerBuilder.Track(
                "5s",
                minStartCountdownMs: CommonOpenerBuilder.DefaultShortTrackMinMs,
                maxStartCountdownMs: null,
                CommonOpenerBuilder.FixedWindowStep(
                    "soulsow",
                    in Soulsow,
                    triggerAtRemainingMs: SoulsowTriggerMaxMs,
                    expireBelowRemainingMs: SoulsowExpireMs,
                    target: OpenerTargetSpec.Self,
                    condition: OpenerCondition.Hook,
                    hook: EvaluatePrePullSoulsow),
                CommonOpenerBuilder.DynamicPrecastStep(
                    "precast-harpe",
                    in Harpe,
                    targetImpactOffsetMs: 0,
                    safetyMarginMs: CommonOpenerBuilder.DefaultPrecastSafetyMarginMs,
                    target: OpenerTargetSpec.CurrentTarget,
                    condition: OpenerCondition.Hook,
                    isPullInitiator: true,
                    hook: EvaluatePrecastHarpe)),
            CommonOpenerBuilder.ZeroSecondTrack("0s", CommonOpenerBuilder.DefaultShortTrackMinMs - 1),
        ]),
        combatOpening: null,
        descriptionKey: "ai.rpr.opener.standard_desc",
        minLevel: MinLevel,
        maxLevel: MaxLevel,
        isDefault: true);

    /// <summary>钐镰客全部内置起手方案列表。</summary>
    public static readonly OpenerProgram[] All = [Standard];

    private static OpenerHookResult EvaluatePrePullSoulsow(in OpenerStepContext context)
    {
        var frame = context.Frame;
        if (!TryState(frame, out var level, out _)
            || level < SoulsowLevel
            || HasStatus(frame, SoulsowStatus)
            || PendingResourceQuery.HasRecentActiveAction(frame, in Soulsow, 1_500))
        {
            return OpenerHookResult.Skip;
        }

        if (ActionReadyQuery.TryReadyResolved(FrameQuery.Action(frame, Soulsow.Key), Soulsow, frame.AoeDisabled, out var resolved)
            && resolved == SoulsowId)
        {
            return OpenerHookResult.Execute(IntentBuild.Gcd(Soulsow.Key, ActionTarget.Self).Intent);
        }

        return OpenerHookResult.Wait;
    }

    private static OpenerHookResult EvaluatePrecastHarpe(in OpenerStepContext context)
    {
        var frame = context.Frame;
        if (!TryState(frame, out _, out _))
            return OpenerHookResult.Skip;

        if (!TargetQuery.TryAttackTarget(frame, out var target, out var native, RangedRange))
            return OpenerHookResult.Wait;
        if (!TargetQuery.IsBossOrHighEndTarget(frame, in target))
            return OpenerHookResult.Skip;

        var hasEnhancedHarpe = HasStatus(frame, EnhancedHarpeStatus);
        if (!hasEnhancedHarpe)
        {
            var allowRangedFiller = !context.Settings.TryGetSetting(ReaperSettings.AutoRangedFiller, out var fillerSetting)
                || fillerSetting.Kind != SettingValueKind.Bool
                || fillerSetting.Bool;
            if (!allowRangedFiller || HardcastGuard.CannotHardcast(frame, 1_300L))
                return OpenerHookResult.Wait;
        }

        var distance = FrameQuery.HitboxDistanceYalms(frame.Player, target);
        if (!ReadyOnTarget(frame, Harpe, target, distance is <= RangedRange, native))
            return OpenerHookResult.Wait;

        return OpenerHookResult.Execute(IntentBuild.Gcd(Harpe.Key, ActionTarget.ForObjectId(target.ObjectId)).Intent);
    }
}
