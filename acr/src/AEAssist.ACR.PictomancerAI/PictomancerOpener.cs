using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using static AEAssist4.Jobs.Pictomancer.PictomancerActions;
using static AEAssist4.Jobs.Pictomancer.PictomancerJobFacts;

namespace AEAssist.ACR.PictomancerAI;

/// <summary>
/// 绘灵法师 v4 多档起手方案：
/// 15s+ 轨道经 <see cref="CountdownTriggerKind.AfterPreviousStep"/> 串联补齐空缺的动物/武器/风景画布
/// （超时低于阈值自动跳过，绝不延误预读），随后按动态咏唱时间预读彩虹点滴；
/// 5s 轨道直接动态预读彩虹点滴；0s 轨道直接交还常规循环。
/// </summary>
internal static class PictomancerOpener
{
    public const string StandardId = "standard";
    private const long PullLeadMs = 4_100;
    private const long PaintLeadStepMs = PrecombatMotifRecastMs + 250;
    private const long MotifExpireBelowMs = PullLeadMs + PaintLeadStepMs - 200;

    /// <summary>构建绘灵法师内置 v4 起手方案集合。</summary>
    public static OpenerProgram[] Build()
    {
        var countdown = new CountdownModule(
        [
            CommonOpenerBuilder.Track(
                "15s",
                minStartCountdownMs: 10_000,
                maxStartCountdownMs: null,
                CommonOpenerBuilder.FixedWindowStep(
                    "paint-creature",
                    in PomMotif,
                    triggerAtRemainingMs: 30_000,
                    expireBelowRemainingMs: MotifExpireBelowMs,
                    target: OpenerTargetSpec.Self,
                    hook: PaintCreatureHook),
                CommonOpenerBuilder.AfterPreviousStep(
                    "paint-weapon",
                    in HammerMotif,
                    minDelayMs: 0,
                    expireBelowRemainingMs: MotifExpireBelowMs,
                    target: OpenerTargetSpec.Self,
                    hook: PaintWeaponHook),
                CommonOpenerBuilder.AfterPreviousStep(
                    "paint-landscape",
                    in StarrySkyMotif,
                    minDelayMs: 0,
                    expireBelowRemainingMs: MotifExpireBelowMs,
                    target: OpenerTargetSpec.Self,
                    hook: PaintLandscapeHook),
                CommonOpenerBuilder.DynamicPrecastStep(
                    "rainbow-pull",
                    in Rainbow,
                    targetImpactOffsetMs: 0,
                    safetyMarginMs: 100,
                    target: OpenerTargetSpec.CurrentTarget,
                    isPullInitiator: true,
                    hook: RainbowPrecastHook)),
            CommonOpenerBuilder.Track(
                "5s",
                minStartCountdownMs: 3_000,
                maxStartCountdownMs: 9_999,
                CommonOpenerBuilder.DynamicPrecastStep(
                    "rainbow-pull",
                    in Rainbow,
                    targetImpactOffsetMs: 0,
                    safetyMarginMs: 100,
                    target: OpenerTargetSpec.CurrentTarget,
                    isPullInitiator: true,
                    hook: RainbowPrecastHook)),
            CommonOpenerBuilder.ZeroSecondTrack("0s", maxStartCountdownMs: 2_999),
        ]);

        return
        [
            OpenerProgram.Create(
                StandardId,
                "ai.pct.opener.standard",
                countdown,
                combatOpening: null,
                isDefault: true),
        ];
    }

    private static OpenerHookResult PaintCreatureHook(in OpenerStepContext context)
    {
        var frame = context.Frame;
        if (!PictomancerPolicy.TryState(frame, out var level, out var gauge)
            || OpenerStateQuery.PullAlreadyStarted(frame))
            return OpenerHookResult.CompleteOpener;

        if (frame.Encounter.DutyState == DutyState.Complete
            || frame.Encounter.IsBetweenAreas == true
            || PictomancerPolicy.CreatureMotif(gauge, level) is not { } paint)
        {
            return OpenerHookResult.Skip;
        }

        return EvaluateMotifStep(frame, in paint);
    }

    private static OpenerHookResult PaintWeaponHook(in OpenerStepContext context)
    {
        var frame = context.Frame;
        if (!PictomancerPolicy.TryState(frame, out _, out var gauge)
            || OpenerStateQuery.PullAlreadyStarted(frame))
            return OpenerHookResult.CompleteOpener;

        if (frame.Encounter.DutyState == DutyState.Complete
            || frame.Encounter.IsBetweenAreas == true
            || (gauge.CanvasFlags & PictomancerCanvasFlags.Weapon) != 0)
        {
            return OpenerHookResult.Skip;
        }

        return EvaluateMotifStep(frame, in HammerMotif);
    }

    private static OpenerHookResult PaintLandscapeHook(in OpenerStepContext context)
    {
        var frame = context.Frame;
        if (!PictomancerPolicy.TryState(frame, out _, out var gauge)
            || OpenerStateQuery.PullAlreadyStarted(frame))
            return OpenerHookResult.CompleteOpener;

        if (frame.Encounter.DutyState == DutyState.Complete
            || frame.Encounter.IsBetweenAreas == true
            || frame.BurstDisabled
            || (gauge.CanvasFlags & PictomancerCanvasFlags.Landscape) != 0)
        {
            return OpenerHookResult.Skip;
        }

        return EvaluateMotifStep(frame, in StarrySkyMotif);
    }

    private static OpenerHookResult EvaluateMotifStep(ICombatFrame frame, in ActionCatalogEntry motif)
    {
        var state = FrameQuery.Action(frame, motif.Key);
        if (state is not { Availability: Availability.Available, IsUnlocked: true, ResolvedId: var resolved }
            || resolved != motif.CanonicalId)
        {
            return OpenerHookResult.Skip;
        }

        // 上一张画作的 1.5s 脱战 GCD 或动画锁尚未结束时等待，剩余倒计时低于 MotifExpireBelowMs 时由运行时自动跳过。
        if (!PictomancerPolicy.Ready(frame, motif))
            return OpenerHookResult.Wait;

        return OpenerHookResult.Execute(IntentBuild.Gcd(motif.Key, ActionTarget.Self).Intent);
    }

    private static OpenerHookResult RainbowPrecastHook(in OpenerStepContext context)
    {
        var frame = context.Frame;
        if (!PictomancerPolicy.TryState(frame, out _, out _)
            || OpenerStateQuery.PullAlreadyStarted(frame))
            return OpenerHookResult.CompleteOpener;

        if (FrameQuery.Action(frame, Rainbow.Key) is not { Availability: Availability.Available, IsUnlocked: true }
            || FrameQuery.OwnedStatusRemaining(frame, frame.Player.ObjectId, RainbowReady) > 0
            || FrameQuery.OwnedStatusRemaining(frame, frame.Player.ObjectId, Swift) > 0)
        {
            return OpenerHookResult.Skip;
        }

        if (frame.Player.IsMoving == true
            || frame.Player.IsCasting == true
            || FrameQuery.CannotHardcast(frame)
            || !TargetQuery.TryAttackTarget(frame, out _, out var target, AttackRange)
            || !PictomancerPolicy.Ready(frame, Rainbow, target))
        {
            return OpenerHookResult.Wait;
        }

        return OpenerHookResult.Execute(IntentBuild.Gcd(Rainbow.Key).Intent);
    }
}
