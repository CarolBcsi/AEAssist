using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using static AEAssist4.Jobs.RedMage.RedMageActions;
using static AEAssist4.Jobs.RedMage.RedMageJobFacts;

namespace AEAssist.ACR.RedMageAI;

/// <summary>
/// 赤魔法师 v4 起手方案集（倒计时预读与进战起手解耦）：
/// <list type="bullet">
/// <item><c>standard</c>（默认）：15s+ 轨道（-15s 促进 → 动态预读赤暴雷）、5s 轨道（动态预读赤暴风）与 0s 轨道，
/// 进战后立即交还纯优先级循环与 <see cref="CasterWindow"/> 候选/前瞻调度；</item>
/// <item><c>lv100-full</c>（可选）：复用同源多档倒计时轨道，进战附带 20 步满级固定起手，
/// 采用 <see cref="OpeningFallbackMode.YieldOnMechanicsBlock"/> 与 <see cref="ManualDeviationPolicy.HandBackToRotation"/>，
/// 不再屏蔽走位与机制避险。</item>
/// </list>
/// </summary>
internal static class RedMageOpener
{
    public const string StandardId = "standard";
    public const string Lv100FullId = "lv100-full";

    private const long PullLeadMs = 5_200;
    private const long CustomLeadMs = 4_500;
    private const int SequenceLength = 20;

    private static ActionCatalogEntry SequenceAt(int index) => index switch
    {
        0 => VeraeroIII,
        1 => Fleche,
        2 => GrandImpact,
        3 => ContreSixte,
        4 => Swiftcast,
        5 => VeraeroIII,
        6 => Embolden,
        7 => Manafication,
        8 => EnchantedRiposte,
        9 => CorpsACorps,
        10 => EnchantedZwerchhau,
        11 => Engagement,
        12 => EnchantedRedoublement,
        13 => Verflare,
        14 => Engagement,
        15 => CorpsACorps,
        16 => Scorch,
        17 => Prefulgence,
        18 => ViceOfThorns,
        _ => Resolution,
    };

    /// <summary>构建赤魔法师内置 v4 起手预设集合（默认倒计时解耦预设 + 可选 100 级完整起手预设）。</summary>
    public static OpenerProgram[] Build() =>
    [
        OpenerProgram.Create(
            StandardId,
            "ai.rdm.opener.standard",
            BuildCountdownModule(),
            combatOpening: null,
            descriptionKey: "ai.rdm.opener.standard_hint",
            minLevel: 1,
            maxLevel: 100,
            isDefault: true),
        OpenerProgram.Create(
            Lv100FullId,
            "ai.rdm.opener.lv100_full",
            BuildCountdownModule(),
            BuildLv100CombatOpening(),
            descriptionKey: "ai.rdm.opener.lv100_full_hint",
            minLevel: 100,
            maxLevel: 100,
            isDefault: false),
    ];

    private static CountdownModule BuildCountdownModule() => new(
    [
        CommonOpenerBuilder.Track(
            "15s",
            minStartCountdownMs: 14_000,
            maxStartCountdownMs: null,
            CommonOpenerBuilder.FixedWindowStep(
                "prepare-acceleration",
                in Acceleration,
                triggerAtRemainingMs: 15_000,
                expireBelowRemainingMs: 11_000,
                target: OpenerTargetSpec.Self,
                hook: AccelerationHook),
            CommonOpenerBuilder.DynamicPrecastStep(
                "precast-verthunder-iii",
                in VerthunderIII,
                targetImpactOffsetMs: 0,
                safetyMarginMs: 100,
                target: OpenerTargetSpec.CurrentTarget,
                isPullInitiator: true,
                hook: Precast15sHook)),
        CommonOpenerBuilder.Track(
            "5s",
            minStartCountdownMs: 3_000,
            maxStartCountdownMs: 13_999,
            CommonOpenerBuilder.DynamicPrecastStep(
                "precast-veraero-iii",
                in VeraeroIII,
                targetImpactOffsetMs: 0,
                safetyMarginMs: 100,
                target: OpenerTargetSpec.CurrentTarget,
                isPullInitiator: true,
                hook: Precast5sHook)),
        CommonOpenerBuilder.ZeroSecondTrack("0s", maxStartCountdownMs: 2_999),
    ]);

    private static CombatOpeningModule BuildLv100CombatOpening()
    {
        var steps = new OpeningStep[SequenceLength + 1];
        steps[0] = CreateOpeningStep("burst-0", 0);
        steps[1] = CreateOpeningStep("burst-1", 1);
        steps[2] = CommonOpenerBuilder.OpeningPotionStep(
            stepId: "burst-potion",
            weave: WeaveTiming.Asap,
            condition: OpenerCondition.PotionEnabled,
            failurePolicy: OpenerStepFailurePolicy.Skip,
            maxRetries: 1,
            stepTimeoutMs: 2_000,
            hook: OpeningPotionHook);

        for (var i = 2; i < SequenceLength; i++)
            steps[i + 1] = CreateOpeningStep($"burst-{i}", i);

        return new CombatOpeningModule(
            Steps: steps,
            FallbackMode: OpeningFallbackMode.YieldOnMechanicsBlock,
            DefaultManualDeviation: ManualDeviationPolicy.HandBackToRotation,
            MaxDurationMs: 35_000);
    }

    private static OpeningStep CreateOpeningStep(string stepId, int sequenceIndex)
    {
        var isSelf = sequenceIndex is 4 or 6 or 7;
        var entry = SequenceAt(sequenceIndex);
        return CommonOpenerBuilder.OpeningActionStep(
            stepId,
            in entry,
            target: isSelf ? OpenerTargetSpec.Self : OpenerTargetSpec.CurrentTarget,
            failurePolicy: OpenerStepFailurePolicy.Retry,
            maxRetries: 2,
            stepTimeoutMs: 2_500,
            hook: OpeningSequenceHook);
    }

    private static OpenerHookResult AccelerationHook(in OpenerStepContext context)
    {
        var frame = context.Frame;
        if (!RedMagePolicy.TryState(frame, out var level, out _)
            || OpenerStateQuery.PullAlreadyStarted(frame))
            return OpenerHookResult.CompleteOpener;

        if (level < 100
            || frame.BurstDisabled
            || FrameQuery.OwnedStatusRemaining(frame, frame.Player.ObjectId, AccelerationStatus) > 0
            || FrameQuery.OwnedStatusRemaining(frame, frame.Player.ObjectId, GrandImpactReadyStatus) > 0
            || FrameQuery.Action(frame, Acceleration.Key) is not { Availability: Availability.Available, IsUnlocked: true } accState
            || accState.CurrentCharges == 0
            || (accState.CurrentCharges is null && accState.IsOffCooldown == false))
        {
            return OpenerHookResult.Skip;
        }

        // 促进是瞬发自身能力技，走位期间也应正常开启；仅在未入射程、正在读条或短暂动画锁时等待。
        if (frame.Player.IsCasting == true
            || !TargetQuery.TryAttackTarget(frame, out _, out _, SpellRange)
            || !RedMagePolicy.Ready(frame, Acceleration))
        {
            return OpenerHookResult.Wait;
        }

        return OpenerHookResult.Execute(IntentBuild.Ogcd(Acceleration.Key, target: ActionTarget.Self).Intent);
    }

    private static OpenerHookResult Precast15sHook(in OpenerStepContext context) =>
        EvaluatePrecast(context.Frame, preferVerthunderAtLv100: true);

    private static OpenerHookResult Precast5sHook(in OpenerStepContext context) =>
        EvaluatePrecast(context.Frame, preferVerthunderAtLv100: false);

    private static OpenerHookResult EvaluatePrecast(ICombatFrame frame, bool preferVerthunderAtLv100)
    {
        if (!RedMagePolicy.TryState(frame, out var level, out _)
            || OpenerStateQuery.PullAlreadyStarted(frame))
            return OpenerHookResult.CompleteOpener;

        var opener = SelectOpenerSpell(frame, level, preferVerthunderAtLv100);
        if (opener is not { } spell)
            return OpenerHookResult.Skip;

        if (frame.Player.IsMoving == true
            || frame.Player.IsCasting == true
            || FrameQuery.CannotHardcast(frame)
            || !TargetQuery.TryAttackTarget(frame, out _, out var target, SpellRange)
            || !RedMagePolicy.Ready(frame, spell, target))
        {
            return OpenerHookResult.Wait;
        }

        // 低等级回退短咏唱法术（如摇荡 2.0s）时按该法术实际咏唱时长延迟，避免按满级 5.0s 提前开怪。
        var castMs = FrameQuery.Action(frame, spell.Key)?.CastTimeMs ?? LongSpellCastMs;
        var maxLeadMs = preferVerthunderAtLv100 && level >= 100 && !frame.BurstDisabled ? CustomLeadMs : PullLeadMs;
        if (OpenerStateQuery.ShouldDelayPrecast(frame, castMs, maxLeadMs, CommonOpenerBuilder.DefaultPrecastSafetyMarginMs))
            return OpenerHookResult.Wait;

        return OpenerHookResult.Execute(IntentBuild.Gcd(spell.Key).Intent);
    }

    private static OpenerHookResult OpeningPotionHook(in OpenerStepContext context)
    {
        var frame = context.Frame;
        if (!RedMagePolicy.TryState(frame, out var level, out _) || level < 100 || frame.BurstDisabled)
            return OpenerHookResult.CompleteOpener;

        if (frame.Encounter.InCombat != true)
            return OpenerHookResult.Wait;

        if (!frame.AutoPotionEnabled
            || (FrameQuery.OwnedStatusRemaining(frame, frame.Player.ObjectId, BurstPotionGuard.MedicatedStatusId) ?? 0) > 0
            || FrameQuery.RecentlyUsedAction(frame, Potion.Key, BurstPotionGuard.HoldMs))
        {
            return OpenerHookResult.Skip;
        }

        if (FrameQuery.Action(frame, Potion.Key) is not { Availability: Availability.Available, IsUnlocked: true } potionState
            || potionState.CooldownRemainingMs is > 2_000
            || (potionState.IsOffCooldown == false && potionState.CooldownRemainingMs is null))
        {
            return OpenerHookResult.Skip;
        }

        if (!TargetQuery.TryAttackTarget(frame, out var aimed, out _, SpellRange))
            return OpenerHookResult.Wait;

        if (!TargetQuery.IsBossOrHighEndTarget(frame, in aimed))
            return OpenerHookResult.Skip;

        // 紧接飞刺之后的动画锁或紧促插槽内短暂等待（受 stepTimeoutMs=2000 兜底）。
        if (frame.ExecutionWindow.AnimationLockRemainingMs is > 0
            || !BurstPotionGuard.HasWeaveRoom(frame.ExecutionWindow)
            || !FrameQuery.ActionReady(frame, Potion.Key))
        {
            return OpenerHookResult.Wait;
        }

        return OpenerHookResult.Execute(IntentBuild.Potion(Potion.Key).Intent);
    }

    private static OpenerHookResult OpeningSequenceHook(in OpenerStepContext context)
    {
        var frame = context.Frame;
        if (!RedMagePolicy.TryState(frame, out var level, out var gauge) || level < 100 || frame.BurstDisabled)
            return OpenerHookResult.CompleteOpener;

        if (frame.Encounter.InCombat != true)
            return OpenerHookResult.Wait;

        // 步骤 0..1 对应 Sequence[0..1]，步骤 2 为爆发药，步骤 3..20 对应 Sequence[2..19]。
        var index = context.StepIndex <= 1 ? context.StepIndex : context.StepIndex - 1;
        if ((uint)index >= SequenceLength)
            return OpenerHookResult.CompleteOpener;

        if (index == 0 && FrameQuery.OwnedStatusRemaining(frame, frame.Player.ObjectId, DualcastStatus) is not > 0)
            return OpenerHookResult.Wait;

        if (index == 2 && FrameQuery.OwnedStatusRemaining(frame, frame.Player.ObjectId, GrandImpactReadyStatus) is not > 0)
            return OpenerHookResult.Skip;

        if (index == 5
            && FrameQuery.OwnedStatusRemaining(frame, frame.Player.ObjectId, SwiftcastStatus) is not > 0
            && FrameQuery.OwnedStatusRemaining(frame, frame.Player.ObjectId, DualcastStatus) is not > 0)
        {
            return OpenerHookResult.Wait;
        }

        var action = SequenceAt(index);
        var corpsInRange = !TargetQuery.TryAttackTarget(frame, out var corpsTarget, out _, SpellRange)
            || DamageDashRangeGuard.Allows(frame, FrameQuery.HitboxDistanceYalms(frame.Player, corpsTarget));
        if ((action.Key == CorpsACorps.Key
                && (!ReadBool(context.Settings, RedMageSettings.Corps, true)
                    || frame.WorldHints.IsDashSafe == false
                    || frame.WorldHints.ImminentSpecialMode == WorldSpecialMode.NoMovement
                    || !corpsInRange
                    || (frame.Player.IsMoving == true
                        && ReadBool(context.Settings, RedMageSettings.HoldDisplacementWhileMoving, true))
                    || !RedMagePolicy.CanSpendCharge(frame, action, ReadBool(context.Settings, RedMageSettings.ReserveCorps, false))))
            || (action.Key == Engagement.Key
                && !RedMagePolicy.CanSpendCharge(frame, action, ReadBool(context.Settings, RedMageSettings.ReserveDisplace, false))))
        {
            return OpenerHookResult.Skip;
        }

        if (FrameQuery.OwnedStatusRemaining(frame, frame.Player.ObjectId, ManaficationStatus) > 0)
        {
            action = index switch
            {
                8 => RangedRiposte,
                10 => RangedZwerchhau,
                12 => RangedRedoublement,
                _ => action,
            };
        }

        // 手动或常规循环已经开启魔元化时跳过，不再等第二次冷却。
        if (index == 7 && (FrameQuery.OwnedStatusRemaining(frame, frame.Player.ObjectId, MagickedSwordplayStatus) > 0
            || FrameQuery.OwnedStatusRemaining(frame, frame.Player.ObjectId, ManaficationStatus) > 0
            || FrameQuery.Action(frame, Manafication.Key)?.CooldownRemainingMs > 80_000))
        {
            return OpenerHookResult.Skip;
        }

        if (index == 8
            && FrameQuery.OwnedStatusRemaining(frame, frame.Player.ObjectId, MagickedSwordplayStatus) is not > 0
            && FrameQuery.OwnedStatusRemaining(frame, frame.Player.ObjectId, ManaficationStatus) is not > 0)
        {
            if (FrameQuery.Action(frame, Manafication.Key)?.CooldownRemainingMs > 100_000)
                return OpenerHookResult.Wait;
            if (gauge.BlackMana < 50 || gauge.WhiteMana < 50)
                return OpenerHookResult.CompleteOpener;
        }

        var self = index is 4 or 6 or 7;
        var gcd = index is 0 or 2 or 5 or 8 or 10 or 12 or 13 or 16 or 19;
        if (!TargetQuery.TryAttackTarget(frame, out var aimed, out var enemy, SpellRange))
            return OpenerHookResult.YieldToResolverThisFrame;

        if (action.Key == CorpsACorps.Key && !RedMagePolicy.CanReach(frame, action, aimed, SpellRange))
            return OpenerHookResult.Skip;
        if (action.Key == Engagement.Key && !RedMagePolicy.CanReach(frame, action, aimed, MeleeRange))
            return OpenerHookResult.Skip;

        if (index is 8 or 10 or 12
            && action.Key != RangedRiposte.Key
            && action.Key != RangedZwerchhau.Key
            && action.Key != RangedRedoublement.Key
            && !TargetQuery.CanReach(frame, action.Key, aimed, MeleeRange))
        {
            return OpenerHookResult.YieldToResolverThisFrame;
        }

        if ((!gcd || frame.ExecutionWindow.CanSubmitGcd) && !RedMagePolicy.Ready(frame, action, self ? null : enemy))
            return OpenerHookResult.Wait;

        return OpenerHookResult.Execute(gcd
            ? IntentBuild.Gcd(action.Key).Intent
            : self
                ? IntentBuild.Ogcd(action.Key, target: ActionTarget.Self).Intent
                : IntentBuild.Ogcd(action.Key).Intent);
    }

    private static bool ReadBool(in DecisionSettingsRead settings, string key, bool fallback) =>
        settings.TryGetSetting(key, out var val) && val.Kind == SettingValueKind.Bool ? val.Bool : fallback;

    private static ActionCatalogEntry? SelectOpenerSpell(ICombatFrame frame, byte level, bool preferVerthunderAtLv100)
    {
        if (preferVerthunderAtLv100 && level >= 100 && !frame.BurstDisabled && IsUnlocked(frame, VerthunderIII))
            return VerthunderIII;
        if (level >= VeraeroIIILevel && IsUnlocked(frame, VeraeroIII))
            return VeraeroIII;
        if (level >= VerthunderIIILevel && IsUnlocked(frame, VerthunderIII))
            return VerthunderIII;
        if (level >= VeraeroLevel && IsUnlocked(frame, Veraero))
            return Veraero;
        if (level >= VerthunderLevel && IsUnlocked(frame, Verthunder))
            return Verthunder;
        if (level >= JoltIIILevel && IsUnlocked(frame, JoltIII))
            return JoltIII;
        if (level >= JoltIILevel && IsUnlocked(frame, JoltII))
            return JoltII;
        if (level >= JoltLevel && IsUnlocked(frame, Jolt))
            return Jolt;
        return null;
    }

    private static bool IsUnlocked(ICombatFrame frame, in ActionCatalogEntry entry) =>
        FrameQuery.Action(frame, entry.Key) is { Availability: Availability.Available, IsUnlocked: true };
}
