using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using static AEAssist.ACR.PaladinAI.PaladinPolicy;
using static AEAssist4.Jobs.Paladin.PaladinActions;
using static AEAssist4.Jobs.Paladin.PaladinJobFacts;

namespace AEAssist.ACR.PaladinAI;

/// <summary>骑士 v4 倒计时起手方案声明（动态预读圣灵 + 投盾回退，零堆分配步骤钩子）。</summary>
internal static class PaladinOpeners
{
    private const long ShieldLobPullLeadMs = 500;

    /// <summary>骑士内置起手方案列表。</summary>
    public static readonly OpenerProgram[] All =
    [
        BuildStandard(includePotion: false, isDefault: true),
        BuildStandard(includePotion: true, isDefault: false),
    ];

    private static OpenerProgram BuildStandard(bool includePotion, bool isDefault)
    {
        var precast = CommonOpenerBuilder.DynamicPrecastStep(
            "precast",
            in HolySpirit,
            targetImpactOffsetMs: 0,
            safetyMarginMs: CommonOpenerBuilder.DefaultPrecastSafetyMarginMs,
            target: OpenerTargetSpec.CurrentTarget,
            isPullInitiator: true,
            hook: TryPrecastHolySpirit);

        var fallback = CommonOpenerBuilder.AtPullStep(
            "pull-fallback",
            in ShieldLob,
            pullLeadMs: ShieldLobPullLeadMs,
            target: OpenerTargetSpec.CurrentTarget,
            isPullInitiator: true,
            hook: TryShieldLobFallback);

        CountdownStep[] shortSteps = includePotion
            ? [CommonOpenerBuilder.PotionStep("pre-potion", triggerAtRemainingMs: 3_200, expireBelowRemainingMs: 2_000), precast, fallback]
            : [precast, fallback];

        var countdown = new CountdownModule(
        [
            CommonOpenerBuilder.Track("5s", CommonOpenerBuilder.DefaultShortTrackMinMs, null, shortSteps),
            CommonOpenerBuilder.ZeroSecondTrack("0s", CommonOpenerBuilder.DefaultShortTrackMinMs - 1),
        ]);

        return OpenerProgram.Create(
            includePotion ? "pre-pot" : "standard",
            includePotion ? "ai.pld.opener.pre_pot" : "ai.pld.opener.standard",
            countdown,
            combatOpening: null,
            minLevel: 1,
            maxLevel: 100,
            isDefault: isDefault);
    }

    private static OpenerHookResult TryPrecastHolySpirit(in OpenerStepContext ctx)
    {
        if (OpenerStateQuery.PullAlreadyStarted(ctx.Frame)
            || !TryLevel(ctx.Frame, out var level)
            || level < HolySpiritLevel
            || FrameQuery.Action(ctx.Frame, HolySpirit.Key) is not { Availability: Availability.Available, IsUnlocked: true })
        {
            return OpenerHookResult.Skip;
        }

        if (AttackTarget(ctx.Frame) is not { } target)
            return ctx.Frame.Encounter.CountdownRemainingMs is <= ShieldLobPullLeadMs
                ? OpenerHookResult.Skip
                : OpenerHookResult.Wait;

        if (!TargetQuery.IsBossOrHighEndTarget(ctx.Frame, target))
            return OpenerHookResult.Skip;

        if (ctx.Frame.Player.IsMoving != true
            && ctx.Frame.Player.IsCasting != true
            && !FrameQuery.CannotHardcast(ctx.Frame)
            && FrameQuery.HitboxDistanceYalms(ctx.Frame.Player, target) is <= SpellRange
            && ReadyOnTarget(ctx.Frame, HolySpirit, target, withinRange: true))
        {
            return OpenerHookResult.Execute(IntentBuild.Gcd(HolySpirit.Key, ActionTarget.ForObjectId(target.ObjectId)).Intent);
        }

        // 若持续跑位/受阻直到 -0.5s 投盾开怪线，跳过圣灵预读交由投盾兜底；之前在爆发药动画锁或短暂停顿期等待。
        return ctx.Frame.Encounter.CountdownRemainingMs is <= ShieldLobPullLeadMs
            ? OpenerHookResult.Skip
            : OpenerHookResult.Wait;
    }

    private static OpenerHookResult TryShieldLobFallback(in OpenerStepContext ctx)
    {
        if (OpenerStateQuery.PullAlreadyStarted(ctx.Frame)
            || !TryLevel(ctx.Frame, out _)
            || PendingResourceQuery.HasRecentActiveAction(ctx.Frame, in HolySpirit, 4_000)
            || FrameQuery.Action(ctx.Frame, ShieldLob.Key) is not { Availability: Availability.Available, IsUnlocked: true })
        {
            return OpenerHookResult.Skip;
        }

        if (AttackTarget(ctx.Frame) is not { } target)
            return OpenerHookResult.Wait;

        if (!TargetQuery.IsBossOrHighEndTarget(ctx.Frame, target))
            return OpenerHookResult.Skip;

        return FrameQuery.HitboxDistanceYalms(ctx.Frame.Player, target) is <= RangedReach
            && ReadyOnTarget(ctx.Frame, ShieldLob, target, withinRange: true)
            ? OpenerHookResult.Execute(IntentBuild.Gcd(ShieldLob.Key, ActionTarget.ForObjectId(target.ObjectId)).Intent)
            : OpenerHookResult.Wait;
    }
}
