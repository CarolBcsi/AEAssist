using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using static AEAssist.ACR.GunbreakerAI.GunbreakerPolicy;
using static AEAssist4.Jobs.Gunbreaker.GunbreakerActions;
using static AEAssist4.Jobs.Gunbreaker.GunbreakerJobFacts;

namespace AEAssist.ACR.GunbreakerAI;

/// <summary>绝枪战士 v4 倒计时起手方案声明（闪雷弹归零开怪与可选预吃爆发药，零堆分配步骤钩子）。</summary>
internal static class GunbreakerOpeners
{
    private const long LightningShotPullLeadMs = 500;

    /// <summary>绝枪战士内置起手方案列表。</summary>
    public static readonly OpenerProgram[] All =
    [
        BuildStandard(includePotion: false, isDefault: true),
        BuildStandard(includePotion: true, isDefault: false),
    ];

    private static OpenerProgram BuildStandard(bool includePotion, bool isDefault)
    {
        var pullStep = CommonOpenerBuilder.AtPullStep(
            "pull",
            in LightningShot,
            pullLeadMs: LightningShotPullLeadMs,
            target: OpenerTargetSpec.CurrentTarget,
            isPullInitiator: true,
            hook: TryBossPull);

        CountdownStep[] shortSteps = includePotion
            ? [CommonOpenerBuilder.PotionStep("pre-potion", triggerAtRemainingMs: 2_000, expireBelowRemainingMs: 600), pullStep]
            : [pullStep];

        var countdown = new CountdownModule(
        [
            CommonOpenerBuilder.Track("5s", CommonOpenerBuilder.DefaultShortTrackMinMs, null, shortSteps),
            CommonOpenerBuilder.ZeroSecondTrack("0s", CommonOpenerBuilder.DefaultShortTrackMinMs - 1),
        ]);

        return OpenerProgram.Create(
            includePotion ? "pre-pot" : "standard",
            includePotion ? "ai.gnb.opener.pre_pot" : "ai.gnb.opener.standard",
            countdown,
            combatOpening: null,
            minLevel: 1,
            maxLevel: 100,
            isDefault: isDefault);
    }

    private static OpenerHookResult TryBossPull(in OpenerStepContext ctx)
    {
        if (OpenerStateQuery.PullAlreadyStarted(ctx.Frame)
            || !TryLevel(ctx.Frame, out _)
            || FrameQuery.Action(ctx.Frame, LightningShot.Key) is not { Availability: Availability.Available, IsUnlocked: true })
        {
            return OpenerHookResult.Skip;
        }

        if (!TargetQuery.TryAttackTarget(ctx.Frame, out var target, out _))
            return OpenerHookResult.Wait;

        if (!TargetQuery.IsBossOrHighEndTarget(ctx.Frame, target))
            return OpenerHookResult.Skip;

        return FrameQuery.HitboxDistanceYalms(ctx.Frame.Player, target) is <= RangedReach
            && ReadyOnTarget(ctx.Frame, LightningShot, target, withinRange: true)
            ? OpenerHookResult.Execute(IntentBuild.Gcd(LightningShot.Key, ActionTarget.ForObjectId(target.ObjectId)).Intent)
            : OpenerHookResult.Wait;
    }
}
