using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using static AEAssist4.Jobs.BlackMage.BlackMageActions;
using static AEAssist4.Jobs.BlackMage.BlackMageJobFacts;

namespace AEAssist.ACR.BlackMageAI;

/// <summary>
/// 黑魔法师 v4 多档起手方案：
/// 5s 轨道提供可选预吃爆发药（过期自动跳过，不延误预读）并按动态咏唱时间预读爆炎（低等级回退火炎/冰结）；
/// 0s 轨道直接交还常规循环。
/// </summary>
internal static class BlackMageOpener
{
    public const string StandardId = "standard";
    private const long PullLeadMs = 3_600;

    /// <summary>构建黑魔法师内置 v4 起手方案集合。</summary>
    public static OpenerProgram[] Build()
    {
        var countdown = new CountdownModule(
        [
            CommonOpenerBuilder.Track(
                "5s",
                minStartCountdownMs: 3_000,
                maxStartCountdownMs: null,
                CommonOpenerBuilder.PotionStep(
                    stepId: "pre-potion",
                    triggerAtRemainingMs: 4_800,
                    expireBelowRemainingMs: 3_700,
                    condition: OpenerCondition.PotionEnabled,
                    failurePolicy: OpenerStepFailurePolicy.Skip,
                    hook: PrePotionHook),
                CommonOpenerBuilder.DynamicPrecastStep(
                    "fire-iii-precast",
                    in FireIII,
                    targetImpactOffsetMs: 0,
                    safetyMarginMs: 100,
                    target: OpenerTargetSpec.CurrentTarget,
                    isPullInitiator: true,
                    hook: PrecastHook)),
            CommonOpenerBuilder.ZeroSecondTrack("0s", maxStartCountdownMs: 2_999),
        ]);

        return
        [
            OpenerProgram.Create(
                StandardId,
                "ai.blm.opener.standard",
                countdown,
                combatOpening: null,
                isDefault: true),
        ];
    }

    private static OpenerHookResult PrePotionHook(in OpenerStepContext context)
    {
        var frame = context.Frame;
        if (!BlackMagePolicy.TryState(frame, out _, out _)
            || OpenerStateQuery.PullAlreadyStarted(frame))
            return OpenerHookResult.CompleteOpener;

        if (!frame.AutoPotionEnabled
            || frame.BurstDisabled
            || !TargetQuery.TryAttackTarget(frame, out var target, out _, AttackRange)
            || !BurstPotionGuard.CanUse(frame, Potion.Key, in target, long.MaxValue, long.MaxValue))
        {
            return OpenerHookResult.Skip;
        }

        return OpenerHookResult.Execute(IntentBuild.Potion(Potion.Key).Intent);
    }

    private static OpenerHookResult PrecastHook(in OpenerStepContext context)
    {
        var frame = context.Frame;
        if (!BlackMagePolicy.TryState(frame, out var level, out _)
            || OpenerStateQuery.PullAlreadyStarted(frame))
            return OpenerHookResult.CompleteOpener;

        var pullSpell = level >= FireIIILevel ? FireIII : level >= FireLevel ? Fire : Blizzard;
        var spellState = FrameQuery.Action(frame, pullSpell.Key);
        if (spellState is not { Availability: Availability.Available, IsUnlocked: true })
            return OpenerHookResult.Skip;

        var mob = frame.WorldHints.CasterMobility;
        var cannotHardcast = mob.IsAvailable
            ? (frame.HoldCasts || mob.Regime is CasterMovementRegime.PlannedInstant or CasterMovementRegime.EmergencyBreak)
            : FrameQuery.CannotHardcast(frame);
        if (frame.Player.IsMoving == true
            || frame.Player.IsCasting == true
            || cannotHardcast
            || !TargetQuery.TryAttackTarget(frame, out _, out var target, AttackRange)
            || !BlackMagePolicy.Ready(frame, pullSpell, target))
        {
            return OpenerHookResult.Wait;
        }

        // 低等级回退火炎/冰结等短读条时按实际咏唱时间校准预读点。
        var castMs = spellState?.CastTimeMs ?? (level >= FireIIILevel ? 3_500L : 2_000L);
        if (OpenerStateQuery.ShouldDelayPrecast(frame, castMs, PullLeadMs, CommonOpenerBuilder.DefaultPrecastSafetyMarginMs))
            return OpenerHookResult.Wait;

        return OpenerHookResult.Execute(IntentBuild.Gcd(pullSpell.Key).Intent);
    }
}
