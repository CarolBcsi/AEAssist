using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using static AEAssist4.Jobs.Summoner.SummonerActions;
using static AEAssist4.Jobs.Summoner.SummonerJobFacts;

namespace AEAssist.ACR.SummonerAI;

/// <summary>
/// 召唤师 v4 多档起手方案：
/// 5s 轨道在宝石兽缺失时先补召唤宝石兽，再按动态咏唱时间预读毁灭系起手；
/// 0s 轨道直接交还常规循环。
/// </summary>
internal static class SummonerOpener
{
    public const string StandardId = "standard";

    /// <summary>构建召唤师内置 v4 起手方案集合。</summary>
    public static OpenerProgram[] Build()
    {
        var countdown = new CountdownModule(
        [
            CommonOpenerBuilder.Track(
                "5s",
                minStartCountdownMs: 3_000,
                maxStartCountdownMs: null,
                CommonOpenerBuilder.FixedWindowStep(
                    "summon-carbuncle",
                    in SummonCarbuncle,
                    triggerAtRemainingMs: 15_000,
                    expireBelowRemainingMs: 2_500,
                    target: OpenerTargetSpec.Self,
                    hook: CarbuncleHook),
                CommonOpenerBuilder.DynamicPrecastStep(
                    "ruin-precast",
                    in Ruin,
                    targetImpactOffsetMs: 0,
                    safetyMarginMs: 100,
                    target: OpenerTargetSpec.CurrentTarget,
                    isPullInitiator: true,
                    hook: RuinPrecastHook)),
            CommonOpenerBuilder.ZeroSecondTrack("0s", maxStartCountdownMs: 2_999),
        ]);

        return
        [
            OpenerProgram.Create(
                StandardId,
                "ai.smn.opener.standard",
                countdown,
                combatOpening: null,
                isDefault: true),
        ];
    }

    private static OpenerHookResult CarbuncleHook(in OpenerStepContext context)
    {
        var frame = context.Frame;
        if (!SummonerPolicy.TryState(frame, out _, out var gauge)
            || OpenerStateQuery.PullAlreadyStarted(frame))
            return OpenerHookResult.CompleteOpener;

        if (gauge.HasCarbuncle
            || gauge.SummonRemainingMs > 0
            || FrameQuery.Action(frame, SummonCarbuncle.Key) is not { Availability: Availability.Available, IsUnlocked: true })
        {
            return OpenerHookResult.Skip;
        }

        if (frame.Player.IsMoving == true
            || frame.Player.IsCasting == true
            || FrameQuery.CannotHardcast(frame)
            || !SummonerPolicy.Ready(frame, SummonCarbuncle))
        {
            return OpenerHookResult.Wait;
        }

        return OpenerHookResult.Execute(IntentBuild.Gcd(SummonCarbuncle.Key, ActionTarget.Self).Intent);
    }

    private static OpenerHookResult RuinPrecastHook(in OpenerStepContext context)
    {
        var frame = context.Frame;
        if (!SummonerPolicy.TryState(frame, out _, out _)
            || OpenerStateQuery.PullAlreadyStarted(frame))
            return OpenerHookResult.CompleteOpener;

        var ruinState = FrameQuery.Action(frame, Ruin.Key);
        if (ruinState is not { Availability: Availability.Available, IsUnlocked: true })
            return OpenerHookResult.Skip;

        if (frame.Player.IsMoving == true
            || frame.Player.IsCasting == true
            || FrameQuery.CannotHardcast(frame)
            || !TargetQuery.TryAttackTarget(frame, out _, out var target, AttackRange)
            || !ActionReadyQuery.TryReadyResolved(ruinState, Ruin, frame.AoeDisabled, out _)
            || !ActionReadyQuery.AcceptsNativeTarget(ruinState, target))
        {
            return OpenerHookResult.Wait;
        }

        return OpenerHookResult.Execute(IntentBuild.Gcd(Ruin.Key).Intent);
    }
}
