using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using static AEAssist.ACR.AstrologianAI.AstrologianPolicy;
using static AEAssist4.Jobs.Astrologian.AstrologianActions;
using static AEAssist4.Jobs.Astrologian.AstrologianJobFacts;

namespace AEAssist.ACR.AstrologianAI;

/// <summary>占星术士 v4 多档倒计时起手方案声明（10s+ 抽卡→地星→动态预读凶星，5s 动态预读凶星，0s 直接进循环）。</summary>
internal static class AstrologianOpeners
{
    /// <summary>占星术士内置起手方案列表。</summary>
    public static readonly OpenerProgram[] All =
    [
        BuildStandard(),
    ];

    private static OpenerProgram BuildStandard()
    {
        var drawStep = CommonOpenerBuilder.FixedWindowStep(
            "astral-draw",
            in AstralDraw,
            triggerAtRemainingMs: 25_000,
            expireBelowRemainingMs: 2_500,
            target: OpenerTargetSpec.Self,
            isPullInitiator: false,
            hook: TryAstralDraw);

        var starStep = CommonOpenerBuilder.FixedWindowStep(
            "earthly-star",
            in EarthlyStar,
            triggerAtRemainingMs: 10_000,
            expireBelowRemainingMs: 2_500,
            target: OpenerTargetSpec.GroundOnTarget,
            isPullInitiator: false,
            hook: TryPreplaceEarthlyStar);

        var precastStep = CommonOpenerBuilder.DynamicPrecastStep(
            "precast",
            in Filler,
            targetImpactOffsetMs: 0,
            safetyMarginMs: CommonOpenerBuilder.DefaultPrecastSafetyMarginMs,
            target: OpenerTargetSpec.CurrentTarget,
            isPullInitiator: true,
            hook: TryPrecastMalefic);

        var countdown = new CountdownModule(
        [
            CommonOpenerBuilder.Track("10s", 10_000, null, drawStep, starStep, precastStep),
            CommonOpenerBuilder.Track("5s", CommonOpenerBuilder.DefaultShortTrackMinMs, 9_999, precastStep),
            CommonOpenerBuilder.ZeroSecondTrack("0s", CommonOpenerBuilder.DefaultShortTrackMinMs - 1),
        ]);

        return OpenerProgram.Create(
            "standard",
            "ai.ast.opener.standard",
            countdown,
            combatOpening: null,
            minLevel: 1,
            maxLevel: 100,
            isDefault: true);
    }

    private static OpenerHookResult TryAstralDraw(in OpenerStepContext ctx)
    {
        if (OpenerStateQuery.PullAlreadyStarted(ctx.Frame)
            || !TryLevel(ctx.Frame, out _)
            || IsCollectiveUnconsciousPending(ctx.Frame))
        {
            return OpenerHookResult.Skip;
        }

        if (Ready(ctx.Frame, AstralDraw)
            && !Ready(ctx.Frame, PlayI)
            && ctx.Frame.JobGauge?.Astrologian is not { CrownCard: AstrologianCard.Lord })
        {
            return OpenerHookResult.Execute(
                IntentBuild.Ogcd(AstralDraw.Key, target: ActionTarget.Self).Intent with
                {
                    OgcdWeavePolicy = OgcdWeavePolicy.AllowIdle
                });
        }

        return OpenerHookResult.Skip;
    }

    private static OpenerHookResult TryPreplaceEarthlyStar(in OpenerStepContext ctx)
    {
        var frame = ctx.Frame;
        if (OpenerStateQuery.PullAlreadyStarted(frame)
            || !TryLevel(frame, out _)
            || frame.BurstDisabled
            || AstrologianHealing.HasStarStatus(frame)
            || PendingEffectQuery.IsActionOnDebounce(frame, EarthlyStar.Key, 1_500))
        {
            return OpenerHookResult.Skip;
        }

        if (FrameQuery.Action(frame, EarthlyStar.Key) is not
            {
                Availability: Availability.Available,
                IsUnlocked: true,
                ResolvedId: var resolved
            } starState
            || resolved != EarthlyStar.CanonicalId)
        {
            return OpenerHookResult.Skip;
        }

        if (starState.IsOffCooldown == false
            && (starState.CooldownRemainingMs is not { } cd
                || frame.Encounter.CountdownRemainingMs is not { } rem
                || rem - cd < 2_500))
        {
            return OpenerHookResult.Skip;
        }

        // 刚按完星极抽卡仍在 600ms 动画锁内时等待窗口释放，由步骤过期阈值（2.5s）兜底。
        if (IsCollectiveUnconsciousPending(frame) || !AstrologianStar.CanPlace(frame))
            return OpenerHookResult.Wait;

        if (AstrologianStar.TargetPosition(frame, waitOnTrash: false) is not { } position)
            return OpenerHookResult.Skip;

        return OpenerHookResult.Execute(
            IntentBuild.Ogcd(EarthlyStar.Key, target: ActionTarget.ForLocation(position)).Intent with
            {
                OgcdWeavePolicy = OgcdWeavePolicy.AllowIdle
            });
    }

    private static OpenerHookResult TryPrecastMalefic(in OpenerStepContext ctx)
    {
        if (OpenerStateQuery.PullAlreadyStarted(ctx.Frame) || !TryLevel(ctx.Frame, out _))
            return OpenerHookResult.Skip;

        var fillerState = FrameQuery.Action(ctx.Frame, Filler.Key);
        if (fillerState is not { Availability: Availability.Available, IsUnlocked: true }
            || fillerState is { CastTimeMs: 0 })
        {
            return OpenerHookResult.Skip;
        }

        if (IsCollectiveUnconsciousPending(ctx.Frame)
            || ctx.Frame.Player.IsMoving == true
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
