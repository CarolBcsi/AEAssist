using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using static AEAssist.ACR.SageAI.SagePolicy;
using static AEAssist4.Jobs.Sage.SageActions;
using static AEAssist4.Jobs.Sage.SageJobFacts;

namespace AEAssist.ACR.SageAI;

/// <summary>贤者 v4 倒计时起手方案声明（标准动态预读注药 + 可选开怪前均衡诊断预盾，0s 直接进循环）。</summary>
internal static class SageOpeners
{
    /// <summary>贤者内置起手方案列表。</summary>
    public static readonly OpenerProgram[] All =
    [
        CommonOpenerBuilder.StandardShortPrecastOpener(
            "standard",
            "ai.sge.opener.standard",
            in Dosis,
            target: OpenerTargetSpec.CurrentTarget,
            precastCondition: OpenerCondition.MissingStatus(EukrasiaStatus),
            isDefault: true),
        BuildPreShield(),
    ];

    private static OpenerProgram BuildPreShield()
    {
        var eukrasia10s = CommonOpenerBuilder.FixedWindowStep(
            "pre-eukrasia",
            in Eukrasia,
            triggerAtRemainingMs: 7_500,
            expireBelowRemainingMs: 3_500,
            target: OpenerTargetSpec.Self,
            condition: OpenerCondition.MissingStatus(EukrasiaStatus),
            isPullInitiator: false,
            hook: TryPreEukrasia);

        var shield10s = CommonOpenerBuilder.FixedWindowStep(
            "pre-eukrasian-diagnosis",
            in EukrasianDiagnosis,
            triggerAtRemainingMs: 7_000,
            expireBelowRemainingMs: 2_500,
            target: OpenerTargetSpec.Self,
            isPullInitiator: false,
            hook: TryPreEukrasianDiagnosis);

        var eukrasia5s = CommonOpenerBuilder.FixedWindowStep(
            "pre-eukrasia",
            in Eukrasia,
            triggerAtRemainingMs: 5_000,
            expireBelowRemainingMs: 3_000,
            target: OpenerTargetSpec.Self,
            condition: OpenerCondition.MissingStatus(EukrasiaStatus),
            isPullInitiator: false,
            hook: TryPreEukrasia);

        var shield5s = CommonOpenerBuilder.FixedWindowStep(
            "pre-eukrasian-diagnosis",
            in EukrasianDiagnosis,
            triggerAtRemainingMs: 4_800,
            expireBelowRemainingMs: 2_200,
            target: OpenerTargetSpec.Self,
            isPullInitiator: false,
            hook: TryPreEukrasianDiagnosis);

        var precastStep = CommonOpenerBuilder.DynamicPrecastStep(
            "precast",
            in Dosis,
            targetImpactOffsetMs: 0,
            safetyMarginMs: CommonOpenerBuilder.DefaultPrecastSafetyMarginMs,
            target: OpenerTargetSpec.CurrentTarget,
            condition: OpenerCondition.MissingStatus(EukrasiaStatus),
            isPullInitiator: true,
            hook: TryPrecastDosis);

        var countdown = new CountdownModule(
        [
            CommonOpenerBuilder.Track("10s", 10_000, null, eukrasia10s, shield10s, precastStep),
            CommonOpenerBuilder.Track("5s", CommonOpenerBuilder.DefaultShortTrackMinMs, 9_999, eukrasia5s, shield5s, precastStep),
            CommonOpenerBuilder.ZeroSecondTrack("0s", CommonOpenerBuilder.DefaultShortTrackMinMs - 1),
        ]);

        return OpenerProgram.Create(
            "pre-shield",
            "ai.sge.opener.pre_shield",
            countdown,
            combatOpening: null,
            minLevel: 1,
            maxLevel: 100,
            isDefault: false);
    }

    private static OpenerHookResult TryPreEukrasia(in OpenerStepContext ctx)
    {
        if (OpenerStateQuery.PullAlreadyStarted(ctx.Frame)
            || !TryLevel(ctx.Frame, out var level)
            || level < EukrasiaLevel
            || HasStatus(ctx.Frame, ctx.Frame.Player.ObjectId, EukrasianDiagnosisStatus)
            || IsEukrasiaPending(ctx.Frame, ctx.Frame.JobGauge?.Sage)
            || (ctx.Frame.Player.CurrentMp ?? 10_000u) < 900u
            || FrameQuery.Action(ctx.Frame, Eukrasia.Key) is not { Availability: Availability.Available, IsUnlocked: true })
        {
            return OpenerHookResult.Skip;
        }

        return CanStartEukrasia(ctx.Frame, eukrasia: false)
            ? OpenerHookResult.Execute(IntentBuild.Gcd(Eukrasia.Key, ActionTarget.Self).Intent)
            : OpenerHookResult.Wait;
    }

    private static OpenerHookResult TryPreEukrasianDiagnosis(in OpenerStepContext ctx)
    {
        if (OpenerStateQuery.PullAlreadyStarted(ctx.Frame)
            || !TryLevel(ctx.Frame, out var level)
            || level < EukrasiaLevel
            || HasStatus(ctx.Frame, ctx.Frame.Player.ObjectId, EukrasianDiagnosisStatus)
            || (ctx.Frame.Player.CurrentMp ?? 10_000u) < 900u)
        {
            return OpenerHookResult.Skip;
        }

        if (!IsEukrasiaActive(ctx.Frame, ctx.Frame.JobGauge?.Sage))
        {
            return IsEukrasiaPending(ctx.Frame, ctx.Frame.JobGauge?.Sage)
                ? OpenerHookResult.Wait
                : OpenerHookResult.Skip;
        }

        // 均衡开启后仍在 1.0s 短 GCD / 600ms 动画锁内时等待就绪，由步骤过期阈值（2.5s/2.2s）兜底。
        return CastEukrasianDiagnosis(ctx.Frame, ActionTarget.Self) is { Outcome: ResolverOutcome.Execute } shield
            ? OpenerHookResult.Execute(shield.Intent)
            : OpenerHookResult.Wait;
    }

    private static OpenerHookResult TryPrecastDosis(in OpenerStepContext ctx)
    {
        if (OpenerStateQuery.PullAlreadyStarted(ctx.Frame) || !TryLevel(ctx.Frame, out _))
            return OpenerHookResult.Skip;

        var fillerState = FrameQuery.Action(ctx.Frame, Dosis.Key);
        if (fillerState is not { Availability: Availability.Available, IsUnlocked: true })
            return OpenerHookResult.Skip;

        if (ctx.Frame.Player.IsMoving == true
            || ctx.Frame.Player.IsCasting == true
            || FrameQuery.CannotHardcast(ctx.Frame)
            || IsEukrasiaPending(ctx.Frame, ctx.Frame.JobGauge?.Sage))
        {
            return OpenerHookResult.Wait;
        }

        if (fillerState is { CastTimeMs: 0 })
            return OpenerHookResult.Skip;

        if (!TargetQuery.TryAttackTarget(ctx.Frame, out var target, out var nativeTarget, AttackRange)
            || !ActionReadyQuery.TryReadyResolved(fillerState, Dosis, ctx.Frame.AoeDisabled, out _)
            || !ActionReadyQuery.AcceptsNativeTarget(fillerState, nativeTarget))
        {
            return OpenerHookResult.Wait;
        }

        return OpenerHookResult.Execute(IntentBuild.Gcd(Dosis.Key, ActionTarget.ForObjectId(target.ObjectId)).Intent);
    }
}
