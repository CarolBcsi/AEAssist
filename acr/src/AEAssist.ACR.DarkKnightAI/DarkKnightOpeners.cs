using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using static AEAssist.ACR.DarkKnightAI.DarkKnightPolicy;
using static AEAssist4.Jobs.DarkKnight.DarkKnightActions;
using static AEAssist4.Jobs.DarkKnight.DarkKnightJobFacts;

namespace AEAssist.ACR.DarkKnightAI;

/// <summary>暗黑骑士 v4 倒计时起手方案声明（伤残归零开怪、可选预套至黑之夜与预吃爆发药，零堆分配步骤钩子）。</summary>
internal static class DarkKnightOpeners
{
    private const long UnmendPullLeadMs = 500;

    /// <summary>暗黑骑士内置起手方案列表。</summary>
    public static readonly OpenerProgram[] All =
    [
        BuildStandard(),
        BuildMtTbn(),
    ];

    private static OpenerProgram BuildStandard()
    {
        var pullStep = CommonOpenerBuilder.AtPullStep(
            "pull",
            in Unmend,
            pullLeadMs: UnmendPullLeadMs,
            target: OpenerTargetSpec.CurrentTarget,
            isPullInitiator: true,
            hook: TryBossPull);

        var countdown = new CountdownModule(
        [
            CommonOpenerBuilder.Track("5s", CommonOpenerBuilder.DefaultShortTrackMinMs, null, pullStep),
            CommonOpenerBuilder.ZeroSecondTrack("0s", CommonOpenerBuilder.DefaultShortTrackMinMs - 1),
        ]);

        return OpenerProgram.Create(
            "standard",
            "ai.drk.opener.standard",
            countdown,
            combatOpening: null,
            minLevel: 1,
            maxLevel: 100,
            isDefault: true);
    }

    private static OpenerProgram BuildMtTbn()
    {
        var tbnStep = CommonOpenerBuilder.FixedWindowStep(
            "pre-tbn",
            in TheBlackestNight,
            triggerAtRemainingMs: 2_500,
            expireBelowRemainingMs: 800,
            target: OpenerTargetSpec.Self,
            condition: OpenerCondition.MissingStatus(TheBlackestNightStatus),
            isPullInitiator: false,
            hook: TryPrePullTbn);

        var potionStep = CommonOpenerBuilder.PotionStep(
            "pre-potion",
            triggerAtRemainingMs: 2_000,
            expireBelowRemainingMs: 600);

        var pullStep = CommonOpenerBuilder.AtPullStep(
            "pull",
            in Unmend,
            pullLeadMs: UnmendPullLeadMs,
            target: OpenerTargetSpec.CurrentTarget,
            isPullInitiator: true,
            hook: TryBossPull);

        var countdown = new CountdownModule(
        [
            CommonOpenerBuilder.Track("5s", CommonOpenerBuilder.DefaultShortTrackMinMs, null, tbnStep, potionStep, pullStep),
            CommonOpenerBuilder.ZeroSecondTrack("0s", CommonOpenerBuilder.DefaultShortTrackMinMs - 1),
        ]);

        return OpenerProgram.Create(
            "mt-tbn",
            "ai.drk.opener.mt_tbn",
            countdown,
            combatOpening: null,
            minLevel: 1,
            maxLevel: 100,
            isDefault: false);
    }

    private static OpenerHookResult TryPrePullTbn(in OpenerStepContext ctx)
    {
        var frame = ctx.Frame;
        if (OpenerStateQuery.PullAlreadyStarted(frame)
            || !TryLevel(frame, out var level)
            || level < TheBlackestNightLevel
            || HasStatus(frame, TheBlackestNightStatus)
            || (frame.Player.CurrentMp ?? 0) < DarkArtsMpCost)
        {
            return OpenerHookResult.Skip;
        }

        if (FrameQuery.Action(frame, TheBlackestNight.Key) is not { Availability: Availability.Available, IsUnlocked: true } tbnState
            || (tbnState.IsOffCooldown == false
                && (tbnState.CooldownRemainingMs is not { } cd
                    || frame.Encounter.CountdownRemainingMs is not { } rem
                    || rem - cd < 800)))
        {
            return OpenerHookResult.Skip;
        }

        if (!TargetQuery.TryAttackTarget(frame, out var target, out _))
            return OpenerHookResult.Wait;

        if (!TargetQuery.IsBossOrHighEndTarget(frame, target))
            return OpenerHookResult.Skip;

        if (!Ready(frame, TheBlackestNight))
            return OpenerHookResult.Wait;

        return OpenerHookResult.Execute(
            IntentBuild.Ogcd(TheBlackestNight.Key, target: ActionTarget.Self).Intent with
            {
                OgcdWeavePolicy = OgcdWeavePolicy.AllowIdle
            });
    }

    private static OpenerHookResult TryBossPull(in OpenerStepContext ctx)
    {
        if (OpenerStateQuery.PullAlreadyStarted(ctx.Frame)
            || !TryLevel(ctx.Frame, out _)
            || FrameQuery.Action(ctx.Frame, Unmend.Key) is not { Availability: Availability.Available, IsUnlocked: true })
        {
            return OpenerHookResult.Skip;
        }

        if (!TargetQuery.TryAttackTarget(ctx.Frame, out var target, out _))
            return OpenerHookResult.Wait;

        if (!TargetQuery.IsBossOrHighEndTarget(ctx.Frame, target))
            return OpenerHookResult.Skip;

        return FrameQuery.HitboxDistanceYalms(ctx.Frame.Player, target) is <= RangedReach
            && ReadyOnTarget(ctx.Frame, Unmend, target, withinRange: true)
            ? OpenerHookResult.Execute(IntentBuild.Gcd(Unmend.Key, ActionTarget.ForObjectId(target.ObjectId)).Intent)
            : OpenerHookResult.Wait;
    }
}
