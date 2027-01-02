using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using static AEAssist.ACR.ScholarAI.ScholarPolicy;
using static AEAssist4.Jobs.Scholar.ScholarActions;
using static AEAssist4.Jobs.Scholar.ScholarJobFacts;

namespace AEAssist.ACR.ScholarAI;

/// <summary>学者 v4 多档倒计时起手方案声明（15s+ 召唤小仙女→可选秘策鼓舞扩散→动态预读极炎法，5s 动态预读，0s 直接进循环）。</summary>
internal static class ScholarOpeners
{
    /// <summary>学者内置起手方案列表。</summary>
    public static readonly OpenerProgram[] All =
    [
        BuildStandard(),
        BuildDeployShield(),
    ];

    private static OpenerProgram BuildStandard()
    {
        var summonStep = CommonOpenerBuilder.FixedWindowStep(
            "summon-eos",
            in SummonEos,
            triggerAtRemainingMs: 25_000,
            expireBelowRemainingMs: 3_500,
            target: OpenerTargetSpec.Self,
            isPullInitiator: false,
            hook: TrySummonEos);

        var precastStep = CommonOpenerBuilder.DynamicPrecastStep(
            "precast",
            in Filler,
            targetImpactOffsetMs: 0,
            safetyMarginMs: CommonOpenerBuilder.DefaultPrecastSafetyMarginMs,
            target: OpenerTargetSpec.CurrentTarget,
            isPullInitiator: true,
            hook: TryPrecastBroil);

        var countdown = new CountdownModule(
        [
            CommonOpenerBuilder.Track("15s", 15_000, null, summonStep, precastStep),
            CommonOpenerBuilder.Track("5s", CommonOpenerBuilder.DefaultShortTrackMinMs, 14_999, precastStep),
            CommonOpenerBuilder.ZeroSecondTrack("0s", CommonOpenerBuilder.DefaultShortTrackMinMs - 1),
        ]);

        return OpenerProgram.Create(
            "standard",
            "ai.sch.opener.standard",
            countdown,
            combatOpening: null,
            minLevel: 1,
            maxLevel: 100,
            isDefault: true);
    }

    private static OpenerProgram BuildDeployShield()
    {
        var summonStep = CommonOpenerBuilder.FixedWindowStep(
            "summon-eos",
            in SummonEos,
            triggerAtRemainingMs: 25_000,
            expireBelowRemainingMs: 12_000,
            target: OpenerTargetSpec.Self,
            isPullInitiator: false,
            hook: TrySummonEos);

        var recitationStep = CommonOpenerBuilder.FixedWindowStep(
            "pre-recitation",
            in Recitation,
            triggerAtRemainingMs: 14_000,
            expireBelowRemainingMs: 7_000,
            target: OpenerTargetSpec.Self,
            condition: OpenerCondition.MissingStatus(RecitationStatus),
            isPullInitiator: false,
            hook: TryPreRecitation);

        var adloStep = CommonOpenerBuilder.FixedWindowStep(
            "pre-adlo",
            in Adloquium,
            triggerAtRemainingMs: 13_500,
            expireBelowRemainingMs: 5_000,
            target: OpenerTargetSpec.Self,
            isPullInitiator: false,
            hook: TryPreAdloquium);

        var deployStep = CommonOpenerBuilder.FixedWindowStep(
            "pre-deploy",
            in DeploymentTactics,
            triggerAtRemainingMs: 12_000,
            expireBelowRemainingMs: 3_000,
            target: OpenerTargetSpec.Self,
            condition: OpenerCondition.HasStatus(GalvanizeStatus),
            isPullInitiator: false,
            hook: TryPreDeploy);

        var precastStep = CommonOpenerBuilder.DynamicPrecastStep(
            "precast",
            in Filler,
            targetImpactOffsetMs: 0,
            safetyMarginMs: CommonOpenerBuilder.DefaultPrecastSafetyMarginMs,
            target: OpenerTargetSpec.CurrentTarget,
            isPullInitiator: true,
            hook: TryPrecastBroil);

        var countdown = new CountdownModule(
        [
            CommonOpenerBuilder.Track("15s", 15_000, null, summonStep, recitationStep, adloStep, deployStep, precastStep),
            CommonOpenerBuilder.Track("5s", CommonOpenerBuilder.DefaultShortTrackMinMs, 14_999, precastStep),
            CommonOpenerBuilder.ZeroSecondTrack("0s", CommonOpenerBuilder.DefaultShortTrackMinMs - 1),
        ]);

        return OpenerProgram.Create(
            "deploy-shield",
            "ai.sch.opener.deploy_shield",
            countdown,
            combatOpening: null,
            minLevel: 1,
            maxLevel: 100,
            isDefault: false);
    }

    private static OpenerHookResult TrySummonEos(in OpenerStepContext ctx)
    {
        if (OpenerStateQuery.PullAlreadyStarted(ctx.Frame)
            || !TryLevel(ctx.Frame, out var level)
            || !IsFairyMissing(ctx.Frame, level, ctx.Frame.JobGauge?.Scholar)
            || FrameQuery.Action(ctx.Frame, SummonEos.Key) is not { Availability: Availability.Available, IsUnlocked: true })
        {
            return OpenerHookResult.Skip;
        }

        if (ctx.Frame.Player.IsMoving == true
            || ctx.Frame.Player.IsCasting == true
            || FrameQuery.CannotHardcast(ctx.Frame)
            || !CanCast(ctx.Frame, SummonEos))
        {
            return OpenerHookResult.Wait;
        }

        return OpenerHookResult.Execute(IntentBuild.Gcd(SummonEos.Key, ActionTarget.Self).Intent);
    }

    private static OpenerHookResult TryPreRecitation(in OpenerStepContext ctx)
    {
        var frame = ctx.Frame;
        if (OpenerStateQuery.PullAlreadyStarted(frame)
            || !TryLevel(frame, out _)
            || HasStatus(frame, frame.Player.ObjectId, RecitationStatus)
            || IsRecitationPending(frame, frame.Player.ObjectId))
        {
            return OpenerHookResult.Skip;
        }

        if (FrameQuery.Action(frame, Recitation.Key) is not { Availability: Availability.Available, IsUnlocked: true } recState
            || (recState.IsOffCooldown == false
                && (recState.CooldownRemainingMs is not { } recCd
                    || frame.Encounter.CountdownRemainingMs is not { } recRem
                    || recRem - recCd < 7_000)))
        {
            return OpenerHookResult.Skip;
        }

        if (FrameQuery.Action(frame, DeploymentTactics.Key) is not { Availability: Availability.Available, IsUnlocked: true } depState
            || (depState.IsOffCooldown == false
                && (depState.CooldownRemainingMs is not { } depCd
                    || frame.Encounter.CountdownRemainingMs is not { } depRem
                    || depRem - depCd < 3_000)))
        {
            return OpenerHookResult.Skip;
        }

        // 召唤小仙女读条或动画锁期间短暂等待，由步骤过期阈值（7s）兜底。
        if (!Ready(frame, Recitation))
            return OpenerHookResult.Wait;

        return OpenerHookResult.Execute(
            IntentBuild.Ogcd(Recitation.Key, target: ActionTarget.Self).Intent with
            {
                OgcdWeavePolicy = OgcdWeavePolicy.AllowIdle
            });
    }

    private static OpenerHookResult TryPreAdloquium(in OpenerStepContext ctx)
    {
        var frame = ctx.Frame;
        if (OpenerStateQuery.PullAlreadyStarted(frame)
            || !TryLevel(frame, out _)
            || HasStatus(frame, frame.Player.ObjectId, GalvanizeStatus)
            || FrameQuery.Action(frame, Adloquium.Key) is not { Availability: Availability.Available, IsUnlocked: true })
        {
            return OpenerHookResult.Skip;
        }

        // 秘策状态落地前后仍在 600ms 动画锁内时等待就绪，由步骤过期阈值（5s）兜底。
        if (IsRecitationPending(frame, frame.Player.ObjectId)
            || frame.Player.IsMoving == true
            || frame.Player.IsCasting == true
            || FrameQuery.CannotHardcast(frame)
            || !CanCast(frame, Adloquium))
        {
            return OpenerHookResult.Wait;
        }

        return OpenerHookResult.Execute(IntentBuild.Gcd(Adloquium.Key, ActionTarget.Self).Intent);
    }

    private static OpenerHookResult TryPreDeploy(in OpenerStepContext ctx)
    {
        var frame = ctx.Frame;
        if (OpenerStateQuery.PullAlreadyStarted(frame)
            || !TryLevel(frame, out _)
            || !HasStatus(frame, frame.Player.ObjectId, GalvanizeStatus))
        {
            return OpenerHookResult.Skip;
        }

        if (FrameQuery.Action(frame, DeploymentTactics.Key) is not { Availability: Availability.Available, IsUnlocked: true } depState
            || (depState.IsOffCooldown == false
                && (depState.CooldownRemainingMs is not { } depCd
                    || frame.Encounter.CountdownRemainingMs is not { } depRem
                    || depRem - depCd < 3_000)))
        {
            return OpenerHookResult.Skip;
        }

        // 鼓舞激励之策读条收尾动画锁期间等待展开战术就绪，由步骤过期阈值（3s）兜底。
        if (!Ready(frame, DeploymentTactics))
            return OpenerHookResult.Wait;

        return OpenerHookResult.Execute(
            IntentBuild.Ogcd(DeploymentTactics.Key, target: ActionTarget.Self).Intent with
            {
                OgcdWeavePolicy = OgcdWeavePolicy.AllowIdle
            });
    }

    private static OpenerHookResult TryPrecastBroil(in OpenerStepContext ctx)
    {
        if (OpenerStateQuery.PullAlreadyStarted(ctx.Frame) || !TryLevel(ctx.Frame, out _))
            return OpenerHookResult.Skip;

        var fillerState = FrameQuery.Action(ctx.Frame, Filler.Key);
        if (fillerState is not { Availability: Availability.Available, IsUnlocked: true }
            || fillerState is { CastTimeMs: 0 })
        {
            return OpenerHookResult.Skip;
        }

        if (ctx.Frame.Player.IsMoving == true
            || ctx.Frame.Player.IsCasting == true
            || FrameQuery.CannotHardcast(ctx.Frame)
            || !TargetQuery.TryAttackTarget(ctx.Frame, out var target, out var nativeTarget, AttackRange)
            || !ActionReadyQuery.TryReadyResolved(fillerState, Filler, ctx.Frame.AoeDisabled, out _)
            || !ActionReadyQuery.AcceptsNativeTarget(fillerState, nativeTarget))
        {
            return OpenerHookResult.Wait;
        }

        return OpenerHookResult.Execute(IntentBuild.Gcd(Filler.Key, ActionTarget.ForObjectId(target.ObjectId)).Intent);
    }
}
