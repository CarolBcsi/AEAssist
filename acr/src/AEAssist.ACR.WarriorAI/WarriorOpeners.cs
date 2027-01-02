using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using static AEAssist.ACR.WarriorAI.WarriorPolicy;
using static AEAssist4.Jobs.Warrior.WarriorActions;
using static AEAssist4.Jobs.Warrior.WarriorJobFacts;

namespace AEAssist.ACR.WarriorAI;

/// <summary>战士 v4 倒计时起手方案声明（飞斧归零开怪与可选预吃爆发药，零堆分配步骤钩子）。</summary>
internal static class WarriorOpeners
{
    private const long TomahawkPullLeadMs = 500;

    /// <summary>战士内置起手方案列表。</summary>
    public static readonly OpenerProgram[] All =
    [
        BuildStandard(includePotion: false, isDefault: true),
        BuildStandard(includePotion: true, isDefault: false),
    ];

    private static OpenerProgram BuildStandard(bool includePotion, bool isDefault)
    {
        var pullStep = CommonOpenerBuilder.AtPullStep(
            "pull",
            in Tomahawk,
            pullLeadMs: TomahawkPullLeadMs,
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
            includePotion ? "ai.war.opener.pre_pot" : "ai.war.opener.standard",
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
            || FrameQuery.Action(ctx.Frame, Tomahawk.Key) is not { Availability: Availability.Available, IsUnlocked: true })
        {
            return OpenerHookResult.Skip;
        }

        if (AttackTarget(ctx.Frame) is not { } target)
            return OpenerHookResult.Wait;

        if (!TargetQuery.IsBossOrHighEndTarget(ctx.Frame, target))
            return OpenerHookResult.Skip;

        return FrameQuery.HitboxDistanceYalms(ctx.Frame.Player, target) is <= RangedReach
            && ReadyOnTarget(ctx.Frame, Tomahawk, target, withinRange: true)
            ? OpenerHookResult.Execute(IntentBuild.Gcd(Tomahawk.Key, ActionTarget.ForObjectId(target.ObjectId)).Intent)
            : OpenerHookResult.Wait;
    }
}
