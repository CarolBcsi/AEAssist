using AEAssist4.CombatRoutine.Contracts;
using Xunit;
using ContractErrorCode = AEAssist4.CombatRoutine.Contracts.ErrorCode;
using static AEAssist4.CombatRoutine.Tests.SchedulerScaffold;
// 逐类型别名：不引入整个 MemApi 命名空间，否则其 ActionKind 会与契约侧同名枚举打架。
using ResolvedActionTarget = AEAssist4.Framework.MemApi.ResolvedActionTarget;

namespace AEAssist4.CombatRoutine.Tests;

// `CombatSchedulerTests` 的 partial 另一半：结算与终态、起手重试/跳过/药水确认、Update 诊断、同帧再决策与静默取消。
public sealed partial class CombatSchedulerTests
{
    private sealed class SettlementAreaRotation(ActionIntent intent, ActionCatalog catalog) : TestRotation(intent), IRotationCallbackHost
    {
        ActionCatalog IRotationCallbackHost.ActionCatalog => catalog;
    }

    private sealed class SettlementAreaTargets(ulong animationTarget) : AEAssist4.Framework.MemApi.IActionEffectTargetSource
    {
        private readonly ulong[] _targets = [42, 20, 99];

        public ReadOnlySpan<ulong> GetActionEffectTargets(in CombatEvent effect, out ulong animationTargetId)
        {
            animationTargetId = animationTarget;
            return _targets;
        }
    }

    private sealed class SettlementOpenerRotation(OpenerProgram opener, ActionCatalogEntry[] entries, ActionIntent? fallback = null) : IRotationCallbackHost
    {
        public string Name => "settlement-opener";
        public string Author => "test";
        public IReadOnlyList<ResolverRegistration> ResolverRegistrations => fallback is { } f
            ? [new("fallback", f.Lane == ActionLane.Gcd ? ResolverLane.Gcd : ResolverLane.Ogcd)]
            : [];
        public IReadOnlyList<OpenerProgram> Openers => [opener];
        public ActionCatalog ActionCatalog { get; } = new(entries);
        public ResolverResult Resolve(ICombatFrame frame, string resolverKey, long epoch)
            => fallback is { } f ? ResolverResult.Execute(f) : ResolverResult.NoDecision;
        public void Dispose() { }
    }

    [Theory]
    [InlineData(true, 0UL, ActionAttemptState.Confirmed)]
    [InlineData(false, 0UL, ActionAttemptState.Confirmed)]
    [InlineData(true, 20UL, ActionAttemptState.Confirmed)]
    [InlineData(true, 99UL, ActionAttemptState.Submitted)]
    [InlineData(false, 99UL, ActionAttemptState.Confirmed)]
    public void HitListAndAnimationEvidenceConfirmWithoutCatalogDeclaration(
        bool isHostile, ulong animationTarget, ActionAttemptState expected)
    {
        const uint actionId = 24397;
        var intent = Intent(actionId) with { Target = ActionTarget.ForObjectId(20) };
        var scheduler = new CombatScheduler { ActionEffectTargetSource = new SettlementAreaTargets(animationTarget) };
        var host = new Host { Target = ResolvedActionTarget.ForObjectId(20) };
        var rotation = new SettlementAreaRotation(intent, new ActionCatalog([]));
        var enemy = default(EntitySnapshot) with
        {
            ObjectId = 20,
            IsHostile = isHostile,
            IsDead = false,
            IsTargetable = true
        };

        WithFrame(frame => scheduler.ExecuteFrame(
            frame with { Entities = new[] { enemy }, EntityIndex = default, Encounter = frame.Encounter with { InCombat = true } },
            State(100), host, rotation, true, false));
        Assert.Equal(1, host.Requests);
        Assert.Equal(ActionAttemptState.Submitted, Assert.Single(scheduler.Attempts).State);

        var hit = new CombatEvent(CombatEventKind.ActionEffect, 7, actionId, 110, 2, 1, 42);
        WithFrame(frame => scheduler.ExecuteFrame(frame with { Encounter = frame.Encounter with { InCombat = true } },
            State(110), host, rotation, true, false), [hit], 110);

        Assert.Equal(expected, scheduler.Attempts[0].State);
    }

    [Fact]
    public void RejectionTimeoutAndConflictingEvidenceReachOneTerminalState()
    {
        var opener = OpenerProgram.Create(
            "opener",
            "opener.std",
            combatOpening: new CombatOpeningModule([
                new OpeningStep("step", OpenerActionRef.FromAction(new("action-10")), Target: OpenerTargetSpec.Self,
                    FailurePolicy: OpenerStepFailurePolicy.HandBackToRotation, MaxRetries: 0)
            ]), isDefault: true);
        var entries = new ActionCatalogEntry[] { new(new("action-10"), ActionKind.Ogcd, 10, ActionTargetCompatibility.Self, false) };

        var rejectedScheduler = new CombatScheduler();
        var rejectedRot = new SettlementOpenerRotation(opener, entries);
        rejectedScheduler.InstallPublication(rejectedRot);
        var host1 = new Host();
        WithCombatFrame(frame => rejectedScheduler.ExecuteFrame(frame, State(100), host1, rejectedRot, true, false), nowMs: 100);
        WithCombatFrame(frame => rejectedScheduler.ExecuteFrame(frame, State(101), host1, rejectedRot, true, false),
            [new(CombatEventKind.ActionEffect, 7, 10, 101, 1, 1, 7, ErrorCode.RequestNotAccepted)], nowMs: 101);
        Assert.Equal(ActionAttemptState.Rejected, rejectedScheduler.Attempts[0].State);
        Assert.Equal(OpenerPhase.HandedBack, rejectedScheduler.OpenerSnapshot.Phase);

        var timedOutScheduler = new CombatScheduler();
        var timedOutRot = new SettlementOpenerRotation(opener, entries);
        timedOutScheduler.InstallPublication(timedOutRot);
        var host2 = new Host();
        WithCombatFrame(frame => timedOutScheduler.ExecuteFrame(frame, State(100), host2, timedOutRot, true, false), nowMs: 100);
        var success = new CombatEvent(CombatEventKind.ActionEffect, 7, 10, 110, 1, 1);
        WithCombatFrame(frame => timedOutScheduler.ExecuteFrame(frame, State(110), host2, timedOutRot, true, false),
            [success, success with { SourceOrdinal = 2, ErrorCode = ErrorCode.RequestNotAccepted }], nowMs: 110);
        Assert.Equal(ActionAttemptState.Submitted, timedOutScheduler.Attempts[0].State);
        WithCombatFrame(frame => timedOutScheduler.ExecuteFrame(frame, State(3_100), host2, timedOutRot, true, false), nowMs: 3_100);
        Assert.Equal(ActionAttemptState.TimedOut, timedOutScheduler.Attempts[0].State);
        Assert.Equal(OpenerPhase.HandedBack, timedOutScheduler.OpenerSnapshot.Phase);
        Assert.Single(timedOutScheduler.Diagnostics, x => x.StartsWith("TimedOut:", StringComparison.Ordinal));
    }

    [Fact]
    public void OpenerStepFailurePolicyRetrySkipAndHandBackWorkDeterministically()
    {
        var entries = new ActionCatalogEntry[] { new(new("action-10"), ActionKind.Ogcd, 10, ActionTargetCompatibility.Self, false) };

        // Skip 策略：请求拒绝时跳过本步直接完成。
        var skipOpener = OpenerProgram.Create("skip", "opener.skip",
            combatOpening: new CombatOpeningModule([
                new OpeningStep("s1", OpenerActionRef.FromAction(new("action-10")), Target: OpenerTargetSpec.Self,
                    FailurePolicy: OpenerStepFailurePolicy.Skip)
            ]), isDefault: true);
        var skipSched = new CombatScheduler();
        var skipRot = new SettlementOpenerRotation(skipOpener, entries);
        skipSched.InstallPublication(skipRot);
        WithCombatFrame(frame => skipSched.ExecuteFrame(frame, State(100), new Host { Accept = false }, skipRot, true, false), nowMs: 100);
        WithCombatFrame(frame => skipSched.ExecuteFrame(frame, State(110), new Host { Accept = false }, skipRot, true, false), nowMs: 110);
        Assert.Equal(OpenerPhase.Completed, skipSched.OpenerSnapshot.Phase);

        // Retry 策略（MaxRetries=2）：最多重试 2 次，第 3 次拒绝后交还常规循环。
        var retryOpener = OpenerProgram.Create("retry", "opener.retry",
            combatOpening: new CombatOpeningModule([
                new OpeningStep("s1", OpenerActionRef.FromAction(new("action-10")), Target: OpenerTargetSpec.Self,
                    FailurePolicy: OpenerStepFailurePolicy.Retry, MaxRetries: 2)
            ]), isDefault: true);
        var retrySched = new CombatScheduler();
        var retryRot = new SettlementOpenerRotation(retryOpener, entries);
        retrySched.InstallPublication(retryRot);
        var host = new Host();
        WithCombatFrame(frame => retrySched.ExecuteFrame(frame, State(100), host, retryRot, true, false), nowMs: 100);
        WithCombatFrame(frame => retrySched.ExecuteFrame(frame, State(110), host, retryRot, true, false),
            [new(CombatEventKind.ActionEffect, 7, 10, 110, 1, 1, ErrorCode: ContractErrorCode.ActionUnavailable)], nowMs: 110);
        Assert.Equal(OpenerPhase.CombatOpening, retrySched.OpenerSnapshot.Phase);
        WithCombatFrame(frame => retrySched.ExecuteFrame(frame, State(120), host, retryRot, true, false),
            [new(CombatEventKind.ActionEffect, 7, 10, 120, 1, 2, ErrorCode: ContractErrorCode.ActionUnavailable)], nowMs: 120);
        Assert.Equal(OpenerPhase.CombatOpening, retrySched.OpenerSnapshot.Phase);
        WithCombatFrame(frame => retrySched.ExecuteFrame(frame, State(130), host, retryRot, true, false),
            [new(CombatEventKind.ActionEffect, 7, 10, 130, 1, 3, ErrorCode: ContractErrorCode.ActionUnavailable)], nowMs: 130);
        Assert.Equal(OpenerPhase.HandedBack, retrySched.OpenerSnapshot.Phase);
    }

    [Fact]
    public void CountdownOpenerCancellationNeverFiresAndAllowsReactivationOnNextCountdown()
    {
        var opener = OpenerProgram.Create(
            "cd",
            "opener.cd",
            countdown: new CountdownModule([
                new CountdownTrack("5s", 0, null, [
                    new CountdownStep("01.pre", OpenerActionRef.FromAction(new("action-10")), CountdownTriggerKind.FixedWindow, TriggerAtRemainingMs: 1_500, Target: OpenerTargetSpec.Self)
                ])
            ]), isDefault: true);
        var entries = new ActionCatalogEntry[] { new(new("action-10"), ActionKind.Ogcd, 10, ActionTargetCompatibility.Self, false) };
        var scheduler = new CombatScheduler();
        var rotation = new SettlementOpenerRotation(opener, entries);
        scheduler.InstallPublication(rotation);
        var host = new Host();

        WithCountdownFrame(frame => scheduler.ExecuteFrame(frame, State(100), host, rotation, true, false), countdownMs: 6_500, nowMs: 100);
        Assert.Equal(OpenerPhase.Countdown, scheduler.OpenerSnapshot.Phase);
        Assert.Empty(scheduler.Attempts);

        // 取消倒计时：立即中止倒计时起手，绝不触发步骤。
        WithCountdownFrame(frame => scheduler.ExecuteFrame(frame, State(200), host, rotation, true, false), countdownMs: null, nowMs: 200);
        Assert.Equal(OpenerPhase.Aborted, scheduler.OpenerSnapshot.Phase);
        Assert.Empty(scheduler.Attempts);

        // 重新 `/countdown`：必须可重新激活并在进入 1500ms 窗口后出手。
        WithCountdownFrame(frame => scheduler.ExecuteFrame(frame, State(300), host, rotation, true, false), countdownMs: 3_000, nowMs: 300);
        Assert.Equal(OpenerPhase.Countdown, scheduler.OpenerSnapshot.Phase);
        Assert.Empty(scheduler.Attempts);
        WithCountdownFrame(frame => scheduler.ExecuteFrame(frame, State(1_800), host, rotation, true, false), countdownMs: 1_500, nowMs: 1_800);
        Assert.Single(scheduler.Attempts);
    }

    [Fact]
    public void UpdateFailureIsDiagnosedAndDoesNotEscape()
    {
        var scheduler = new CombatScheduler();
        var rotation = new ThrowingUpdateRotation();
        WithFrame(frame => scheduler.ExecuteFrame(frame, State(100), new Host(), rotation, true, false));
        WithFrame(frame => scheduler.ExecuteFrame(frame, State(101), new Host(), rotation, true, false), nowMs: 101);
        Assert.Equal(2, rotation.UpdateCalls);
        Assert.Equal(2, scheduler.Diagnostics.Count(x => x.StartsWith("LifecycleError:Update:", StringComparison.Ordinal)));
    }

    [Fact]
    public void FireAndForgetConfirmsImmediatelyWithoutServerEvidence()
    {
        var scheduler = new CombatScheduler();
        var intent = Intent(10) with { ConfirmPolicy = ConfirmPolicy.FireAndForget };
        WithFrame(frame => scheduler.ExecuteFrame(frame, State(100), new Host(), new TestRotation(intent), true, false));
        Assert.Equal(ActionAttemptState.Confirmed, scheduler.Attempts[0].State);
    }

    [Fact]
    public void FireAndForgetOpenerStepAdvancesSameFrame()
    {
        var opener = OpenerProgram.Create(
            "ff",
            "opener.ff",
            combatOpening: new CombatOpeningModule([
                new OpeningStep("step1", OpenerActionRef.FromAction(new("action-10")), Target: OpenerTargetSpec.Self,
                    Hook: (in OpenerStepContext _) => OpenerHookResult.Execute(Intent(10) with { ConfirmPolicy = ConfirmPolicy.FireAndForget }))
            ]), isDefault: true);
        var scheduler = new CombatScheduler();
        var rotation = new SettlementOpenerRotation(opener, [new(new("action-10"), ActionKind.Ogcd, 10, ActionTargetCompatibility.Self, false)]);
        scheduler.InstallPublication(rotation);
        WithCombatFrame(frame => scheduler.ExecuteFrame(frame, State(100), new Host(), rotation, true, false), nowMs: 100);
        Assert.Equal(OpenerPhase.Completed, scheduler.OpenerSnapshot.Phase);
    }

    [Fact]
    public void PotionOpenerStepUsesRecastConfirmationAndSkipsOnUnavailableOrTimeout()
    {
        var potionIntent = PotionIntent(30);
        var entries = new ActionCatalogEntry[] { new(potionIntent.ActionKey, ActionKind.Potion, 30, ActionTargetCompatibility.Self, false) };
        var opener = OpenerProgram.Create(
            "pot",
            "opener.pot",
            combatOpening: new CombatOpeningModule([
                new OpeningStep("pot", OpenerActionRef.FromAction(potionIntent.ActionKey), Target: OpenerTargetSpec.Self,
                    FailurePolicy: OpenerStepFailurePolicy.HandBackToRotation)
            ]), isDefault: true);

        // 1) 道具提交窗口为 1.5s，复唱起转即确认并完成起手。
        var okSched = new CombatScheduler();
        var okRot = new SettlementOpenerRotation(opener, entries);
        okSched.InstallPublication(okRot);
        WithItemFrame(frame => okSched.ExecuteFrame(frame with { Encounter = frame.Encounter with { InCombat = true } }, State(100), new Host(), okRot, true, false), nowMs: 100, itemCooldownMs: 0);
        Assert.Single(okSched.Attempts);
        Assert.Equal(ActionKind.Potion, okSched.Attempts[0].ActionKind);
        Assert.Equal(1_600, okSched.Attempts[0].DeadlineMs);
        WithItemFrame(frame => okSched.ExecuteFrame(frame with { Encounter = frame.Encounter with { InCombat = true } }, State(110), new Host(), okRot, true, false), nowMs: 110, itemCooldownMs: 30_000);
        Assert.Equal(ActionAttemptState.Confirmed, okSched.Attempts[0].State);
        Assert.Equal(OpenerPhase.Completed, okSched.OpenerSnapshot.Phase);

        // 2) 道具不可用：宿主兜底跳过本步而非中止起手。
        var unavailSched = new CombatScheduler();
        var unavailRot = new SettlementOpenerRotation(opener, entries);
        unavailSched.InstallPublication(unavailRot);
        var unavailHost = new Host { Validation = ContractErrorCode.ItemUnavailable };
        WithItemFrame(frame => unavailSched.ExecuteFrame(frame with { Encounter = frame.Encounter with { InCombat = true } }, State(100), unavailHost, unavailRot, true, false), nowMs: 100, itemCooldownMs: 0);
        WithItemFrame(frame => unavailSched.ExecuteFrame(frame with { Encounter = frame.Encounter with { InCombat = true } }, State(110), unavailHost, unavailRot, true, false), nowMs: 110, itemCooldownMs: 0);
        Assert.Empty(unavailSched.Attempts);
        Assert.Equal(OpenerPhase.Completed, unavailSched.OpenerSnapshot.Phase);

        // 3) 道具复唱未起转超时：跳过而非中止。
        var timeoutSched = new CombatScheduler();
        var timeoutRot = new SettlementOpenerRotation(opener, entries);
        timeoutSched.InstallPublication(timeoutRot);
        WithItemFrame(frame => timeoutSched.ExecuteFrame(frame with { Encounter = frame.Encounter with { InCombat = true } }, State(100), new Host(), timeoutRot, true, false), nowMs: 100, itemCooldownMs: 0);
        WithItemFrame(frame => timeoutSched.ExecuteFrame(frame with { Encounter = frame.Encounter with { InCombat = true } }, State(1_700), new Host(), timeoutRot, true, false), nowMs: 1_700, itemCooldownMs: 0);
        Assert.Equal(ActionAttemptState.TimedOut, timeoutSched.Attempts[0].State);
        Assert.Equal(OpenerPhase.Completed, timeoutSched.OpenerSnapshot.Phase);
    }

    [Fact]
    public void NonOpenerRejectionRedecidesWithinSameFrame()
    {
        var scheduler = new CombatScheduler();
        var rotation = new ScriptedRotation([new("resolver", ResolverLane.Ogcd)], [ResolverResult.Execute(Intent(10)), ResolverResult.Execute(Intent(11))]);
        var host = new Host();
        WithFrame(frame => scheduler.ExecuteFrame(frame, State(100), host, rotation, true, false));
        Assert.Single(scheduler.Attempts);
        Assert.Equal(ActionAttemptState.Submitted, scheduler.Attempts[0].State);
        var rejection = new CombatEvent(CombatEventKind.ActionEffect, 7, 10, 110, 1, 1, ErrorCode: ContractErrorCode.ActionUnavailable);
        WithFrame(frame => scheduler.ExecuteFrame(frame, State(110), host, rotation, true, false), [rejection], 110);
        Assert.Equal(ActionAttemptState.Rejected, scheduler.Attempts[0].State);
        Assert.Equal(2, scheduler.Attempts.Count);
        Assert.Equal(ActionAttemptState.Submitted, scheduler.Attempts[1].State);
        Assert.Equal(11u, scheduler.Attempts[1].ActualId);
    }

    [Fact]
    public void NewGcdSubmissionSilentlyCancelsPreviousInFlightGcdWithoutTimeoutWarning()
    {
        var scheduler = new CombatScheduler();
        var host = new Host();
        var rotation = new ScriptedRotation(
            [new("gcd", ResolverLane.Gcd)],
            [ResolverResult.Execute(Intent(10, ActionLane.Gcd)), ResolverResult.Execute(Intent(11, ActionLane.Gcd))]);

        WithFrame(frame => scheduler.ExecuteFrame(frame, State(100, gcd: 0, duration: 2_500), host, rotation, true, false), nowMs: 100);
        Assert.Single(scheduler.Attempts);
        Assert.Equal(ActionAttemptState.Submitted, scheduler.Attempts[0].State);

        WithFrame(frame => scheduler.ExecuteFrame(frame, State(350, gcd: 0, duration: 2_500), host, rotation, true, false), nowMs: 350);
        Assert.Equal(2, scheduler.Attempts.Count);
        Assert.Equal(ActionAttemptState.Cancelled, scheduler.Attempts[0].State);
        Assert.Equal(ActionAttemptState.Submitted, scheduler.Attempts[1].State);
        Assert.DoesNotContain(scheduler.Diagnostics, entry => entry.StartsWith("TimedOut:", StringComparison.Ordinal));

        var lateEffect = new CombatEvent(CombatEventKind.ActionEffect, 7, 10, 4_000, 1, 1);
        WithFrame(frame => scheduler.ExecuteFrame(frame, State(4_000, gcd: 0, duration: 2_500), host, null, true, false), [lateEffect], 4_000);
        Assert.Equal(ActionAttemptState.Cancelled, scheduler.Attempts[0].State);
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void PlayerDeathAndBetweenAreasSilentlyCancelInFlightAttempts(bool isDead, bool betweenAreas)
    {
        var scheduler = new CombatScheduler();
        var host = new Host();
        var rotation = new ScriptedRotation([new("gcd", ResolverLane.Gcd)], [ResolverResult.Execute(Intent(10, ActionLane.Gcd))]);

        WithFrame(frame => scheduler.ExecuteFrame(frame, State(100, gcd: 0, duration: 2_500), host, rotation, true, false), nowMs: 100);
        Assert.Equal(ActionAttemptState.Submitted, Assert.Single(scheduler.Attempts).State);

        WithFrame(frame => scheduler.ExecuteFrame(
            frame with
            {
                Player = frame.Player with { IsDead = isDead },
                Encounter = frame.Encounter with { IsBetweenAreas = betweenAreas }
            },
            State(120, gcd: 0, duration: 2_500),
            host,
            null,
            true,
            false), nowMs: 120);

        Assert.Equal(ActionAttemptState.Cancelled, scheduler.Attempts[0].State);
        Assert.DoesNotContain(scheduler.Diagnostics, entry => entry.StartsWith("TimedOut:", StringComparison.Ordinal));
    }

    [Fact]
    public void CastCancelledEventInFrameSilentlyCancelsInFlightAttemptAndReleasesGcdReservation()
    {
        var scheduler = new CombatScheduler();
        var host = new Host();
        var rotation = new ScriptedRotation(
            [new("gcd", ResolverLane.Gcd)],
            [ResolverResult.Execute(Intent(10, ActionLane.Gcd)), ResolverResult.Execute(Intent(11, ActionLane.Gcd))]);

        WithFrame(frame => scheduler.ExecuteFrame(frame, State(100, gcd: 0, duration: 2_500), host, rotation, true, false), nowMs: 100);
        Assert.Equal(ActionAttemptState.Submitted, Assert.Single(scheduler.Attempts).State);

        var cancelled = new CombatEvent(CombatEventKind.CastCancelled, 7, 10, 110, 1, 1);
        WithFrame(frame => scheduler.ExecuteFrame(frame, State(110, gcd: 0, duration: 2_500), host, rotation, true, false), [cancelled], 110);

        Assert.Equal(2, scheduler.Attempts.Count);
        Assert.Equal(ActionAttemptState.Cancelled, scheduler.Attempts[0].State);
        Assert.Equal(ActionAttemptState.Submitted, scheduler.Attempts[1].State);
        Assert.DoesNotContain(scheduler.Diagnostics, entry => entry.StartsWith("TimedOut:", StringComparison.Ordinal));
    }

    [Fact]
    public void CombatEndSilentlyCancelsInFlightAttemptsWithoutTimeoutWarning()
    {
        var scheduler = new CombatScheduler();
        var host = new Host();
        var rotation = new ScriptedRotation(
            [new("gcd", ResolverLane.Gcd)],
            [ResolverResult.Execute(Intent(10, ActionLane.Gcd))]);

        WithFrame(frame => scheduler.ExecuteFrame(
            frame with { Encounter = frame.Encounter with { InCombat = true, CombatElapsedMs = 1_000 } },
            State(100, gcd: 0, duration: 2_500),
            host,
            rotation,
            true,
            false), nowMs: 100);
        Assert.Equal(ActionAttemptState.Submitted, Assert.Single(scheduler.Attempts).State);

        WithFrame(frame => scheduler.ExecuteFrame(
            frame with { Encounter = frame.Encounter with { InCombat = false, CombatElapsedMs = null, CountdownRemainingMs = null } },
            State(150, gcd: 0, duration: 2_500),
            host,
            null,
            true,
            false), nowMs: 150);

        Assert.Equal(ActionAttemptState.Cancelled, scheduler.Attempts[0].State);
        Assert.DoesNotContain(scheduler.Diagnostics, entry => entry.StartsWith("TimedOut:", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(true, ActionAttemptState.Confirmed)]
    [InlineData(false, ActionAttemptState.Cancelled)]
    public void CombatEndOnlyDefersTheCastAwaitingItsEffect(bool landed, ActionAttemptState expected)
    {
        var scheduler = new CombatScheduler();
        var host = new Host();
        WithFrame(frame => scheduler.ExecuteFrame(frame with { Encounter = frame.Encounter with { InCombat = true } },
            State(100), host, new TestRotation(Intent(11)), true, false));
        var cast = new ScriptedRotation([new("gcd", ResolverLane.Gcd)], [ResolverResult.Execute(Intent(10, ActionLane.Gcd))]);
        WithFrame(frame => scheduler.ExecuteFrame(frame with { Encounter = frame.Encounter with { InCombat = true } },
            State(1_200, gcd: 0), host, cast, true, false), nowMs: 1_200);
        Assert.Equal(2, scheduler.Attempts.Count);
        Assert.All(scheduler.Attempts, attempt => Assert.Equal(ActionAttemptState.Submitted, attempt.State));

        var pending = scheduler.Attempts[1].Id;
        var exited = State(1_210) with { PendingCastEffect = pending };
        WithFrame(frame => scheduler.ExecuteFrame(frame with { Encounter = frame.Encounter with { InCombat = false } },
            exited, host, null, true, false), nowMs: 1_210);
        Assert.Equal(ActionAttemptState.Cancelled, scheduler.Attempts[0].State);
        Assert.Equal(ActionAttemptState.Submitted, scheduler.Attempts[1].State);

        var effect = new CombatEvent(CombatEventKind.ActionEffect, 7, 10, 1_225, 1, 1);
        WithFrame(frame => scheduler.ExecuteFrame(frame with { Encounter = frame.Encounter with { InCombat = false } },
            State(1_225), host, null, true, false), landed ? [effect] : [], 1_225);
        Assert.Equal(expected, scheduler.Attempts[1].State);
    }

    [Fact]
    public void ActionEffectOnCombatEndFrameStillConfirmsBeforeOrphanCancel()
    {
        var scheduler = new CombatScheduler();
        var host = new Host();
        var rotation = new ScriptedRotation(
            [new("gcd", ResolverLane.Gcd)],
            [ResolverResult.Execute(Intent(10, ActionLane.Gcd))]);

        WithFrame(frame => scheduler.ExecuteFrame(
            frame with { Encounter = frame.Encounter with { InCombat = true, CombatElapsedMs = 1_000 } },
            State(100, gcd: 0, duration: 2_500),
            host,
            rotation,
            true,
            false), nowMs: 100);

        var hit = new CombatEvent(CombatEventKind.ActionEffect, 7, 10, 150, 1, 1);
        WithFrame(frame => scheduler.ExecuteFrame(
            frame with { Encounter = frame.Encounter with { InCombat = false, CombatElapsedMs = null, CountdownRemainingMs = null } },
            State(150, gcd: 0, duration: 2_500),
            host,
            null,
            true,
            false), [hit], nowMs: 150);

        Assert.Equal(ActionAttemptState.Confirmed, scheduler.Attempts[0].State);
    }
}
