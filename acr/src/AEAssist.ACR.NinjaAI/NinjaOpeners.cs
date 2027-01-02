using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using static AEAssist.ACR.NinjaAI.NinjaPolicy;
using static AEAssist4.Jobs.Ninja.NinjaActions;
using static AEAssist4.Jobs.Ninja.NinjaJobFacts;

namespace AEAssist.ACR.NinjaAI;

/// <summary>
/// 忍者 v4 声明式多档起手方案：支持 16s+ 长倒计时（标准隐遁刷新或土遁+隐遁）→ -3.5s 结印水遁 → -1.3s 释放水遁、
/// 5s 纯水遁轨道与 0s 兜底交还。
/// </summary>
internal static class NinjaOpeners
{
    private const long DotonStartMaxMs = 16_500;
    private const long DotonStartExpireMs = 14_000;
    private const long DotonHideExpireMs = 11_500;
    private const long PreHideStartMaxMs = 16_000;
    private const long PreHideExpireMs = 12_000;
    private const long SuitonMudraStartMs = 3_500;
    private const long SuitonMudraExpireMs = 1_200;
    private const long SuitonReleaseLeadMs = 1_300;

    /// <summary>标准水遁起手预设（16s+ 缺印时自动隐遁刷新 → -3.5s 水遁；5s 水遁；0s）。</summary>
    public static readonly OpenerProgram Standard = OpenerProgram.Create(
        id: "standard",
        displayNameKey: "ai.nin.opener.standard", // 标准水遁起手
        countdown: new CountdownModule(
        [
            CommonOpenerBuilder.Track(
                "16s",
                minStartCountdownMs: 16_000,
                maxStartCountdownMs: null,
                CommonOpenerBuilder.FixedWindowStep(
                    "pre-hide",
                    in Hide,
                    triggerAtRemainingMs: PreHideStartMaxMs,
                    expireBelowRemainingMs: PreHideExpireMs,
                    target: OpenerTargetSpec.Self,
                    condition: OpenerCondition.SettingBoolTrue(NinjaSettings.AutoHide),
                    hook: EvaluatePrePullHideRefresh),
                CommonOpenerBuilder.FixedWindowStep(
                    "suiton-ten",
                    in Ten,
                    triggerAtRemainingMs: SuitonMudraStartMs,
                    expireBelowRemainingMs: SuitonMudraExpireMs,
                    target: OpenerTargetSpec.Self,
                    condition: OpenerCondition.Hook,
                    hook: EvaluateSuitonTen),
                CommonOpenerBuilder.AfterPreviousStep(
                    "suiton-chi",
                    in Chi,
                    minDelayMs: 0,
                    expireBelowRemainingMs: 1_000,
                    target: OpenerTargetSpec.Self,
                    condition: OpenerCondition.Hook,
                    hook: EvaluateSuitonChi),
                CommonOpenerBuilder.AfterPreviousStep(
                    "suiton-jin",
                    in Jin,
                    minDelayMs: 0,
                    expireBelowRemainingMs: 800,
                    target: OpenerTargetSpec.Self,
                    condition: OpenerCondition.Hook,
                    hook: EvaluateSuitonJin),
                CommonOpenerBuilder.AtPullStep(
                    "suiton-release",
                    in Ninjutsu,
                    pullLeadMs: SuitonReleaseLeadMs,
                    target: OpenerTargetSpec.CurrentTarget,
                    condition: OpenerCondition.Hook,
                    isPullInitiator: true,
                    hook: EvaluateSuitonRelease)),
            CommonOpenerBuilder.Track(
                "5s",
                minStartCountdownMs: 3_000,
                maxStartCountdownMs: 15_999,
                CommonOpenerBuilder.FixedWindowStep(
                    "suiton-ten",
                    in Ten,
                    triggerAtRemainingMs: SuitonMudraStartMs,
                    expireBelowRemainingMs: SuitonMudraExpireMs,
                    target: OpenerTargetSpec.Self,
                    condition: OpenerCondition.Hook,
                    hook: EvaluateSuitonTen),
                CommonOpenerBuilder.AfterPreviousStep(
                    "suiton-chi",
                    in Chi,
                    minDelayMs: 0,
                    expireBelowRemainingMs: 1_000,
                    target: OpenerTargetSpec.Self,
                    condition: OpenerCondition.Hook,
                    hook: EvaluateSuitonChi),
                CommonOpenerBuilder.AfterPreviousStep(
                    "suiton-jin",
                    in Jin,
                    minDelayMs: 0,
                    expireBelowRemainingMs: 800,
                    target: OpenerTargetSpec.Self,
                    condition: OpenerCondition.Hook,
                    hook: EvaluateSuitonJin),
                CommonOpenerBuilder.AtPullStep(
                    "suiton-release",
                    in Ninjutsu,
                    pullLeadMs: SuitonReleaseLeadMs,
                    target: OpenerTargetSpec.CurrentTarget,
                    condition: OpenerCondition.Hook,
                    isPullInitiator: true,
                    hook: EvaluateSuitonRelease)),
            CommonOpenerBuilder.ZeroSecondTrack("0s", 2_999),
        ]),
        combatOpening: null,
        descriptionKey: "ai.nin.opener.standard_desc",
        minLevel: MinLevel,
        maxLevel: MaxLevel,
        isDefault: true);

    /// <summary>16s 预铺土遁+隐遁起手预设（16s+ 土遁+隐遁刷印 → -3.5s 水遁；5s 纯水遁；0s）。</summary>
    public static readonly OpenerProgram Doton16s = OpenerProgram.Create(
        id: "doton-16s",
        displayNameKey: "ai.nin.opener.doton_16s", // 土遁+隐遁起手（16s）
        countdown: new CountdownModule(
        [
            CommonOpenerBuilder.Track(
                "16s",
                minStartCountdownMs: 16_000,
                maxStartCountdownMs: null,
                CommonOpenerBuilder.FixedWindowStep(
                    "doton-ten",
                    in Ten,
                    triggerAtRemainingMs: DotonStartMaxMs,
                    expireBelowRemainingMs: DotonStartExpireMs,
                    target: OpenerTargetSpec.Self,
                    condition: OpenerCondition.Hook,
                    hook: EvaluateDotonTen),
                CommonOpenerBuilder.AfterPreviousStep(
                    "doton-jin",
                    in Jin,
                    minDelayMs: 0,
                    expireBelowRemainingMs: 13_500,
                    target: OpenerTargetSpec.Self,
                    condition: OpenerCondition.Hook,
                    hook: EvaluateDotonJin),
                CommonOpenerBuilder.AfterPreviousStep(
                    "doton-chi",
                    in Chi,
                    minDelayMs: 0,
                    expireBelowRemainingMs: 13_000,
                    target: OpenerTargetSpec.Self,
                    condition: OpenerCondition.Hook,
                    hook: EvaluateDotonChi),
                CommonOpenerBuilder.AfterPreviousStep(
                    "doton-release",
                    in Ninjutsu,
                    minDelayMs: 0,
                    expireBelowRemainingMs: 12_500,
                    target: OpenerTargetSpec.Self,
                    condition: OpenerCondition.Hook,
                    hook: EvaluateDotonRelease),
                CommonOpenerBuilder.AfterPreviousStep(
                    "doton-hide",
                    in Hide,
                    minDelayMs: 0,
                    expireBelowRemainingMs: DotonHideExpireMs,
                    target: OpenerTargetSpec.Self,
                    condition: OpenerCondition.Hook,
                    hook: EvaluateDotonHide),
                CommonOpenerBuilder.FixedWindowStep(
                    "suiton-ten",
                    in Ten,
                    triggerAtRemainingMs: SuitonMudraStartMs,
                    expireBelowRemainingMs: SuitonMudraExpireMs,
                    target: OpenerTargetSpec.Self,
                    condition: OpenerCondition.Hook,
                    hook: EvaluateSuitonTen),
                CommonOpenerBuilder.AfterPreviousStep(
                    "suiton-chi",
                    in Chi,
                    minDelayMs: 0,
                    expireBelowRemainingMs: 1_000,
                    target: OpenerTargetSpec.Self,
                    condition: OpenerCondition.Hook,
                    hook: EvaluateSuitonChi),
                CommonOpenerBuilder.AfterPreviousStep(
                    "suiton-jin",
                    in Jin,
                    minDelayMs: 0,
                    expireBelowRemainingMs: 800,
                    target: OpenerTargetSpec.Self,
                    condition: OpenerCondition.Hook,
                    hook: EvaluateSuitonJin),
                CommonOpenerBuilder.AtPullStep(
                    "suiton-release",
                    in Ninjutsu,
                    pullLeadMs: SuitonReleaseLeadMs,
                    target: OpenerTargetSpec.CurrentTarget,
                    condition: OpenerCondition.Hook,
                    isPullInitiator: true,
                    hook: EvaluateSuitonRelease)),
            CommonOpenerBuilder.Track(
                "5s",
                minStartCountdownMs: 3_000,
                maxStartCountdownMs: 15_999,
                CommonOpenerBuilder.FixedWindowStep(
                    "suiton-ten",
                    in Ten,
                    triggerAtRemainingMs: SuitonMudraStartMs,
                    expireBelowRemainingMs: SuitonMudraExpireMs,
                    target: OpenerTargetSpec.Self,
                    condition: OpenerCondition.Hook,
                    hook: EvaluateSuitonTen),
                CommonOpenerBuilder.AfterPreviousStep(
                    "suiton-chi",
                    in Chi,
                    minDelayMs: 0,
                    expireBelowRemainingMs: 1_000,
                    target: OpenerTargetSpec.Self,
                    condition: OpenerCondition.Hook,
                    hook: EvaluateSuitonChi),
                CommonOpenerBuilder.AfterPreviousStep(
                    "suiton-jin",
                    in Jin,
                    minDelayMs: 0,
                    expireBelowRemainingMs: 800,
                    target: OpenerTargetSpec.Self,
                    condition: OpenerCondition.Hook,
                    hook: EvaluateSuitonJin),
                CommonOpenerBuilder.AtPullStep(
                    "suiton-release",
                    in Ninjutsu,
                    pullLeadMs: SuitonReleaseLeadMs,
                    target: OpenerTargetSpec.CurrentTarget,
                    condition: OpenerCondition.Hook,
                    isPullInitiator: true,
                    hook: EvaluateSuitonRelease)),
            CommonOpenerBuilder.ZeroSecondTrack("0s", 2_999),
        ]),
        combatOpening: null,
        descriptionKey: "ai.nin.opener.doton_16s_desc",
        minLevel: JinLevel,
        maxLevel: MaxLevel,
        isDefault: false);

    /// <summary>忍者全部内置起手方案列表。</summary>
    public static readonly OpenerProgram[] All = [Standard, Doton16s];

    private static OpenerHookResult EvaluatePrePullHideRefresh(in OpenerStepContext context)
    {
        var frame = context.Frame;
        if (!TryLevel(frame, out var level)
            || level < HideLevel
            || level < TenLevel
            || HasStatus(frame, HideStatus)
            || IsMudraOrTcjLocked(frame))
        {
            return OpenerHookResult.Skip;
        }

        var tenState = FrameQuery.Action(frame, Ten.Key);
        if (tenState is not { CurrentCharges: < 2 })
            return OpenerHookResult.Skip;

        if (!Ready(frame, Hide))
            return OpenerHookResult.Wait;

        return OpenerHookResult.Execute(
            IntentBuild.Ogcd(Hide.Key, target: ActionTarget.Self).Intent with
            {
                OgcdWeavePolicy = OgcdWeavePolicy.AllowIdle,
            });
    }

    private static OpenerHookResult EvaluateDotonTen(in OpenerStepContext context)
    {
        var frame = context.Frame;
        if (!TryLevel(frame, out var level)
            || level < JinLevel
            || frame.AoeDisabled
            || HasStatus(frame, DotonStatus)
            || HasStatus(frame, TenChiJinStatus)
            || IsTenChiJinPending(frame)
            || !NinjaGcdRules.HasSuitonUnlocked(frame, level)
            || !TargetQuery.TryAttackTarget(frame, out var target, out _, RangedReach)
            || !TargetQuery.IsBossOrHighEndTarget(frame, in target))
        {
            return OpenerHookResult.Skip;
        }

        if (IsMudraActiveOrPending(frame))
            return OpenerHookResult.Skip;

        // -16.5s 跑位落点期间暂缓结印，由步骤过期阈值（14s）兜底。
        if (frame.Player.IsMoving == true
            || frame.ExecutionWindow.AnimationLockRemainingMs is > 0
            || !Ready(frame, Ten))
        {
            return OpenerHookResult.Wait;
        }

        return LocalMudraIntent(in Ten);
    }

    private static OpenerHookResult EvaluateDotonJin(in OpenerStepContext context) =>
        EvaluateMudraStep(context.Frame, expectedSeals: 1, in Jin);

    private static OpenerHookResult EvaluateDotonChi(in OpenerStepContext context) =>
        EvaluateMudraStep(context.Frame, expectedSeals: 13, in Chi);

    private static OpenerHookResult EvaluateDotonRelease(in OpenerStepContext context)
    {
        var frame = context.Frame;
        if (HasStatus(frame, DotonStatus))
            return OpenerHookResult.Skip;

        var seals = PredictMudraSeals(frame, out var realSeals, out _, out var hasPendingNinjutsu);
        if (hasPendingNinjutsu)
            return OpenerHookResult.Wait;

        if (!IsMudraActiveOrPending(frame))
            return OpenerHookResult.Skip;

        var resolved = FrameQuery.Action(frame, Ninjutsu.Key)?.ResolvedId;
        if (!HasStatus(frame, MudraStatus) || realSeals != seals || (resolved != Ninjutsu.CanonicalId && resolved != DotonId))
            return OpenerHookResult.Wait;

        if (seals is not (45 or 39))
            return OpenerHookResult.Skip;

        return Ready(frame, Ninjutsu)
            ? OpenerHookResult.Execute(IntentBuild.Gcd(Ninjutsu.Key, ActionTarget.Self).Intent)
            : OpenerHookResult.Wait;
    }

    private static OpenerHookResult EvaluateDotonHide(in OpenerStepContext context)
    {
        var frame = context.Frame;
        if (!TryLevel(frame, out var level)
            || level < HideLevel
            || HasStatus(frame, HideStatus))
        {
            return OpenerHookResult.Skip;
        }

        if (IsMudraOrTcjLocked(frame))
            return OpenerHookResult.Wait;

        var tenState = FrameQuery.Action(frame, Ten.Key);
        if (tenState is { CurrentCharges: >= 2 })
            return OpenerHookResult.Skip;

        if (!Ready(frame, Hide))
            return OpenerHookResult.Wait;

        return OpenerHookResult.Execute(
            IntentBuild.Ogcd(Hide.Key, target: ActionTarget.Self).Intent with
            {
                OgcdWeavePolicy = OgcdWeavePolicy.AllowIdle,
            });
    }

    private static OpenerHookResult EvaluateSuitonTen(in OpenerStepContext context)
    {
        var frame = context.Frame;
        if (!TryLevel(frame, out var level)
            || HasStatus(frame, ShadowWalkerStatus)
            || HasStatus(frame, TenChiJinStatus)
            || IsTenChiJinPending(frame)
            || !NinjaGcdRules.HasSuitonUnlocked(frame, level))
        {
            return OpenerHookResult.Skip;
        }

        if (!TargetQuery.TryAttackTarget(frame, out var target, out _, RangedReach))
            return OpenerHookResult.Wait;
        if (!TargetQuery.IsBossOrHighEndTarget(frame, in target))
            return OpenerHookResult.Skip;

        var distance = FrameQuery.HitboxDistanceYalms(frame.Player, target);
        if (!TargetQuery.CanReach(frame, Ninjutsu.Key, target.ObjectId, distance is <= RangedReach))
            return OpenerHookResult.Wait;

        if (IsMudraActiveOrPending(frame))
            return OpenerHookResult.Skip;

        if (frame.ExecutionWindow.AnimationLockRemainingMs is > 0 || !Ready(frame, Ten))
            return OpenerHookResult.Wait;

        return LocalMudraIntent(in Ten);
    }

    private static OpenerHookResult EvaluateSuitonChi(in OpenerStepContext context) =>
        EvaluateMudraStep(context.Frame, expectedSeals: 1, in Chi);

    private static OpenerHookResult EvaluateSuitonJin(in OpenerStepContext context) =>
        EvaluateMudraStep(context.Frame, expectedSeals: 9, in Jin);

    private static OpenerHookResult EvaluateSuitonRelease(in OpenerStepContext context)
    {
        var frame = context.Frame;
        if (HasStatus(frame, ShadowWalkerStatus))
            return OpenerHookResult.Skip;

        var seals = PredictMudraSeals(frame, out var realSeals, out _, out var hasPendingNinjutsu);
        if (hasPendingNinjutsu)
            return OpenerHookResult.Wait;

        if (!IsMudraActiveOrPending(frame))
            return OpenerHookResult.Skip;

        if (!TargetQuery.TryAttackTarget(frame, out var target, out _, RangedReach))
            return OpenerHookResult.Wait;
        if (!TargetQuery.IsBossOrHighEndTarget(frame, in target))
            return OpenerHookResult.Skip;

        var resolved = FrameQuery.Action(frame, Ninjutsu.Key)?.ResolvedId;
        if (!HasStatus(frame, MudraStatus) || realSeals != seals || (resolved != Ninjutsu.CanonicalId && resolved != SuitonId))
            return OpenerHookResult.Wait;

        if (seals is not (57 or 54))
            return OpenerHookResult.Skip;

        var distance = FrameQuery.HitboxDistanceYalms(frame.Player, target);
        if (!ReadyOnTarget(frame, Ninjutsu, target, distance is <= RangedReach))
            return OpenerHookResult.Wait;

        return OpenerHookResult.Execute(IntentBuild.Gcd(Ninjutsu.Key, ActionTarget.ForObjectId(target.ObjectId)).Intent);
    }

    private static OpenerHookResult EvaluateMudraStep(ICombatFrame frame, byte expectedSeals, in ActionCatalogEntry seal)
    {
        var seals = PredictMudraSeals(frame, out _, out _, out var hasPendingNinjutsu);
        if (hasPendingNinjutsu)
            return OpenerHookResult.Wait;

        if (!IsMudraActiveOrPending(frame))
            return OpenerHookResult.Skip;

        if (seals != expectedSeals)
        {
            // 若已推进至后续印段，直接跳过本步以免重复按印变兔子。
            return seals > expectedSeals ? OpenerHookResult.Skip : OpenerHookResult.Wait;
        }

        if (frame.ExecutionWindow.AnimationLockRemainingMs is > 0 || !Ready(frame, seal))
            return OpenerHookResult.Wait;

        return LocalMudraIntent(in seal);
    }

    private static OpenerHookResult LocalMudraIntent(in ActionCatalogEntry seal) =>
        OpenerHookResult.Execute(
            IntentBuild.Gcd(seal.Key, ActionTarget.Self).Intent with
            {
                ConfirmPolicy = ConfirmPolicy.LocalDispatch,
            });
}
