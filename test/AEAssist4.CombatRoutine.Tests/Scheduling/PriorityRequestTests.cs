using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Config;
using Xunit;
// 逐类型别名：不引入整个 MemApi 命名空间，否则其 ActionKind 会与契约侧同名枚举打架。
using ResolvedActionTarget = AEAssist4.Framework.MemApi.ResolvedActionTarget;
using IMemApiAction = AEAssist4.Framework.MemApi.IMemApiAction;
using ContractErrorCode = AEAssist4.CombatRoutine.Contracts.ErrorCode;

namespace AEAssist4.CombatRoutine.Tests;

// 优先请求：校验与拒绝、同优先级按创建序、强制打断 plan、窗口关闭与取消的终态。
public sealed class PriorityRequestTests
{
    [Theory]
    [InlineData(InvocationKind.Resolver, 0)]
    [InlineData(InvocationKind.Hotkey, 1)]
    [InlineData(InvocationKind.PriorityRequestSource, 1)]
    public void QueuedRotationAttacksRecheckTheFrozenTargetAfterItBecomesInvincible(InvocationKind kind, int expected)
    {
        var setup = Setup(idle: true);
        var harness = new HeadlessCombatHarness();
        harness.Entities[0] = harness.Entities[0] with { IsHostile = true };
        var host = new HarnessExecutionHost();
        var request = Template("attack") with { Target = ActionTarget.CurrentTarget };
        Assert.True(harness.Publish(frame =>
        {
            var result = setup.Scheduler.SubmitPriorityRequest(request, setup.Rotation.SessionKey, setup.Scheduler.Epoch,
                Invocation(setup.Rotation) with { Kind = kind }, frame, host, setup.Rotation);
            Assert.Equal(PriorityRequestSubmitOutcome.Accepted, result.Outcome);
        }));

        harness.NowMs += 50;
        harness.Entities.Add(harness.Entities[0] with { ObjectId = 8 });
        harness.Entities[0] = harness.Entities[0] with { IsInvincible = true };
        harness.CurrentTarget = new(8);
        harness.Execute(setup.Scheduler, host, setup.Rotation, harness.OpenState() with { ActorId = 1 });
        Assert.Equal(expected, host.Requests);
        Assert.Equal(expected, setup.Scheduler.Attempts.Count);
        if (expected > 0)
            Assert.Equal(7UL, host.Target.ObjectId);
    }

    [Fact]
    public void RejectsUnknownActionInvalidTargetAndStaleOwnerWithoutMutation()
    {
        var setup = Setup();
        setup.Host.FreezeError = ContractErrorCode.InvalidTarget;
        Assert.Equal(PriorityRequestReason.InvalidTarget, Submit(setup, Template("one")).Reason);
        setup.Host.FreezeError = ContractErrorCode.None;
        Assert.Equal(PriorityRequestReason.UnknownAction, Submit(setup, Template("missing")).Reason);
        Assert.Equal(PriorityRequestReason.StaleSession, setup.Scheduler.SubmitPriorityRequest(Template("one"), PackageSessionKey.Create("stale"), setup.Scheduler.Epoch, Invocation(setup.Rotation), setup.Frame, setup.Host, setup.Rotation).Reason);
        Assert.Empty(setup.Scheduler.PriorityRequestHistory.Entries.ToArray());
    }

    [Fact]
    public void CodePathIntentIsPackagedWithHostOwnedPolicy()
    {
        // 热键绑定的命令返回 Execute 时，宿主把动作意图包装成一条 forced 请求。策略由宿主封闭——
        // TTL、优先级、打断策略都不从回调返回值取，否则"策略"就同时有了声明式和代码两个来源。
        var intent = new ActionIntent(new("wardens-paean"), ActionKind.Ogcd, ActionLane.Ogcd, ActionTarget.ForObjectId(11), WeaveTiming.SecondHalf, DeadlineMs: 1_234);
        var template = CombatRoutineService.CodePathRequest("hotkey.wardens-paean", intent);

        Assert.Equal("hotkey.wardens-paean", template.SourceKey);
        Assert.Equal(PriorityClass.Forced, template.PriorityClass);
        Assert.Equal(PriorityInterruptionPolicy.Preempt, template.InterruptionPolicy);
        Assert.True(template.TtlMs > 0);
        // 同来源互相替换：连按同一个热键不该在队列里堆一串。
        Assert.Equal(template.SourceKey, template.ReplacementKey);
        // 动作意图自己的分量原样带过去。
        Assert.Equal(intent.ActionKey, template.ActionKey);
        Assert.Equal(intent.Lane, template.Lane);
        Assert.Equal(intent.Target, template.Target);
        Assert.Equal(intent.Weave, template.Weave);
        Assert.Equal(intent.DeadlineMs, template.DeadlineMs);
    }

    [Theory]
    [InlineData(false, 0, 0, 0)]
    [InlineData(true, 0, 0, 1)]
    [InlineData(true, 0, 100, 0)]
    // 强制级请求允许在 GCD 尾段（无织入容量、但 oGCD 队列开放且无动画锁/回包栅栏）提交，避免时间轴强制减伤被丢弃。
    [InlineData(true, 400, 0, 1)]
    public void OnlyOptedInCommandsMayUseAnIdleOgcdWindow(bool allowIdle, int remaining, int animationLock, int expected)
    {
        var setup = Setup(idle: true);
        var request = setup.Scheduler.SubmitPriorityRequest(Template("one"), setup.Rotation.SessionKey, setup.Scheduler.Epoch,
            Invocation(setup.Rotation), setup.Frame, setup.Host, setup.Rotation, allowIdle);
        Assert.Equal(PriorityRequestSubmitOutcome.Accepted, request.Outcome);
        new CombatFramePublisher(new Source(100), new TargetMemory()).TryPublish(frame =>
            setup.Scheduler.ExecuteFrame(frame, new(100, 7, remaining, 2500, animationLock, false), setup.Host, setup.Rotation, true, false));
        Assert.Equal(expected, setup.Host.Requests);
    }

    [Fact]
    public void EqualPriorityUsesCreationOrderAndReplacementIsAtomic()
    {
        var setup = Setup();
        var first = Submit(setup, Template("one"));
        var second = Submit(setup, Template("two"));
        Execute(setup, 100);
        Assert.Equal(1u, setup.Host.LastActualId);
        Assert.Contains(setup.Scheduler.PriorityRequestHistory.Entries.ToArray(), x => x.RequestId == first.RequestId && x.State == PriorityRequestHistoryState.Submitted);
        Assert.DoesNotContain(setup.Scheduler.PriorityRequestHistory.Entries.ToArray(), x => x.RequestId == second.RequestId && x.State == PriorityRequestHistoryState.Submitted);

        var replacement = Setup();
        var old = Submit(replacement, Template("one") with { ReplacementKey = "song" });
        var current = Submit(replacement, Template("two") with { ReplacementKey = "song" });
        Execute(replacement, 100);
        Assert.Equal(2u, replacement.Host.LastActualId);
        Assert.Single(replacement.Scheduler.PriorityRequestHistory.Entries.ToArray(), x => x.RequestId == old.RequestId && x.State == PriorityRequestHistoryState.Replaced);
        Assert.Single(replacement.Scheduler.PriorityRequestHistory.Entries.ToArray(), x => x.RequestId == current.RequestId && x.State == PriorityRequestHistoryState.Submitted);
    }

    [Fact]
    public void ForcedInterruptsOpenerWhenRequestedWhilePreemptPreservesOpenerAndHighRunsBeforeResolver()
    {
        // InterruptOpener 显式中止活跃起手。
        var interruptSetup = Setup(withOpener: true);
        Execute(interruptSetup, 100);
        Assert.Equal(OpenerPhase.CombatOpening, interruptSetup.Scheduler.OpenerSnapshot.Phase);
        Submit(interruptSetup, Template("one") with { InterruptionPolicy = PriorityInterruptionPolicy.InterruptOpener });
        Execute(interruptSetup, 110);
        Assert.Equal(OpenerPhase.Aborted, interruptSetup.Scheduler.OpenerSnapshot.Phase);

        // Preempt（默认策略）抢占当前帧但不中止活跃起手。
        var preemptSetup = Setup(withOpener: true);
        Execute(preemptSetup, 100);
        Assert.Equal(OpenerPhase.CombatOpening, preemptSetup.Scheduler.OpenerSnapshot.Phase);
        Submit(preemptSetup, Template("one") with { InterruptionPolicy = PriorityInterruptionPolicy.Preempt });
        Execute(preemptSetup, 110);
        Assert.Equal(OpenerPhase.CombatOpening, preemptSetup.Scheduler.OpenerSnapshot.Phase);
        Assert.Equal(1u, preemptSetup.Host.LastActualId);

        // High 优先于常规 Resolver。
        var high = Setup();
        Submit(high, Template("two") with { PriorityClass = PriorityClass.High });
        Execute(high, 100);
        Assert.Equal(2u, high.Host.LastActualId);
        Assert.Equal(0, high.Rotation.ResolverCalls);
    }

    [Theory]
    [InlineData(true, PriorityRequestReason.BurstDisabled, ContractErrorCode.BurstDisabled)]
    [InlineData(false, PriorityRequestReason.AoeDisabled, ContractErrorCode.AoeDisabled)]
    public void DisablingAnActionCategoryCancelsQueuedRequestsAndSkipsMatchingResolver(
        bool disableBurst, PriorityRequestReason requestReason, ContractErrorCode error)
    {
        var settings = new CombatRoutineSettings();
        var setup = Setup(settings: settings, burstResolver: true);
        var forced = Submit(setup, Template("two") with { InterruptionPolicy = PriorityInterruptionPolicy.InterruptOpener });
        Assert.Equal(PriorityRequestSubmitOutcome.Accepted, forced.Outcome);

        settings.BurstEnabled = !disableBurst;
        settings.AoeEnabled = disableBurst;
        Assert.Equal(requestReason, Submit(setup, Template("two")).Reason);
        Execute(setup, 100);

        Assert.Equal(1, setup.Host.Requests);
        Assert.Equal(1u, setup.Host.LastActualId);
        Assert.Single(setup.Scheduler.PriorityRequestHistory.Entries.ToArray(),
            x => x.RequestId == forced.RequestId && x.State == PriorityRequestHistoryState.Cancelled
                && x.ErrorCode == error);
    }

    [Fact]
    public void ClosedWindowExpiresAndValidationFailureNeverReachesHost()
    {
        var setup = Setup();
        var request = Submit(setup, Template("one") with { TtlMs = 5 });
        Execute(setup, 100, casting: true);
        Execute(setup, 105, casting: true);
        Assert.Equal(0, setup.Host.Requests);
        Assert.Single(setup.Scheduler.PriorityRequestHistory.Entries.ToArray(), x => x.RequestId == request.RequestId && x.State == PriorityRequestHistoryState.Expired);

        var reserved = Setup();
        reserved.Scheduler.RequestUtility(Intent("one"));
        Execute(reserved, 100);
        // utility 在 100 帧被消费并经服务器 ActionEffect 确认；101 帧的 forced 按固定顺序（Forced 先于 utility）正常提交。
        Submit(reserved, Template("two"));
        Execute(reserved, 101, [new(CombatEventKind.ActionEffect, 7, 1, 101, 1, 1)]);
        Assert.Equal(2, reserved.Host.Requests);
        reserved.Host.ValidationError = ContractErrorCode.OutOfRange;
        reserved.Scheduler.UnloadPublication();
        reserved.Scheduler.InstallPublication(reserved.Rotation);
        var blocked = Submit(reserved, Template("two"));
        Execute(reserved, 102);
        Assert.Equal(2, reserved.Host.Requests);
        Assert.Single(reserved.Scheduler.PriorityRequestHistory.Entries.ToArray(), x => x.RequestId == blocked.RequestId && x.State == PriorityRequestHistoryState.ValidationBlocked && x.ErrorCode == ContractErrorCode.OutOfRange);
    }

    [Fact]
    public void CancellationRequiresExactOwnerAndTerminalIsExactOnce()
    {
        var setup = Setup();
        var accepted = Submit(setup, Template("one"));
        Assert.Equal(PriorityRequestReason.NotOwner, setup.Scheduler.CancelPriorityRequest(accepted.RequestId!.Value, PackageSessionKey.Create("other"), 100).Reason);
        Assert.Equal(PriorityRequestSubmitOutcome.Accepted, setup.Scheduler.CancelPriorityRequest(accepted.RequestId.Value, setup.Rotation.SessionKey, 100).Outcome);
        Assert.Equal(PriorityRequestReason.AlreadyTerminal, setup.Scheduler.CancelPriorityRequest(accepted.RequestId.Value, setup.Rotation.SessionKey, 101).Reason);
        Assert.Single(setup.Scheduler.PriorityRequestHistory.Entries.ToArray(), x => x.RequestId == accepted.RequestId && x.State == PriorityRequestHistoryState.Cancelled);
    }

    [Fact]
    public void StopReloadAndResumeDoNotMigrateOrReplayRequests()
    {
        var stopped = Setup(idle: true);
        Submit(stopped, Template("one"));
        stopped.Scheduler.Stop();
        stopped.Scheduler.Resume();
        Execute(stopped, 101);
        Assert.Equal(0, stopped.Host.Requests);

        var reload = Setup(idle: true);
        var old = Submit(reload, Template("one"));
        reload.Scheduler.UnloadPublication();
        var replacement = new RequestRotation(idle: true);
        reload.Scheduler.InstallPublication(replacement);
        Execute(reload with { Rotation = replacement }, 101);
        Assert.Equal(0, reload.Host.Requests);
        Assert.Single(reload.Scheduler.PriorityRequestHistory.Entries.ToArray(), x => x.RequestId == old.RequestId && x.State == PriorityRequestHistoryState.Cancelled);
    }

    [Fact]
    public void SubmittedAttemptPublishesOneTerminalOutcome()
    {
        var setup = Setup();
        var request = Submit(setup, Template("one"));
        Execute(setup, 100);
        setup.Scheduler.Stop();
        setup.Scheduler.Stop();
        Assert.Single(setup.Scheduler.PriorityRequestHistory.Entries.ToArray(), x => x.RequestId == request.RequestId && x.State == PriorityRequestHistoryState.AttemptTerminal && x.AttemptState == ActionAttemptState.Cancelled);
    }

    [Theory]
    [InlineData(PriorityClass.Forced, false)]
    [InlineData(PriorityClass.High, false)]
    [InlineData(PriorityClass.High, true)]
    public void PriorityRequestWaitsForTheCastBeforeTimingOut(PriorityClass priority, bool instantBuffExpired)
    {
        var actions = instantBuffExpired ? DispatchProxyStub.Create<IMemApiAction>((method, _) =>
            method.Name == nameof(IMemApiAction.GetCastTimeMs) ? 5_000L : DispatchProxyStub.Default(method.ReturnType)) : null;
        var setup = Setup(idle: true, actions: actions);
        setup.Host.CastTimeMs = instantBuffExpired ? 0 : 5_000;
        var request = Submit(setup, Template("one") with { PriorityClass = priority });
        Execute(setup, 150);
        Execute(setup, 3_200, casting: true);
        Execute(setup, 5_150, [new(CombatEventKind.ActionEffect, 7, 1, 5_150, 1, 1)]);

        var terminal = Assert.Single(setup.Scheduler.PriorityRequestHistory.Entries.ToArray(),
            entry => entry.RequestId == request.RequestId && entry.State == PriorityRequestHistoryState.AttemptTerminal);
        Assert.Equal(ActionAttemptState.Confirmed, terminal.AttemptState);
    }

    [Fact]
    public void ForeignConfirmedSubmissionDoesNotAdvanceOrFailTheActiveOpener()
    {
        // 起手等待帧中 High 优先请求提交并 Confirmed：外来 attempt 不得推进或失败激活中的起手。
        var setup = Setup(withOpener: true, idle: true);
        Execute(setup, 100);
        Assert.Equal(OpenerPhase.CombatOpening, setup.Scheduler.OpenerSnapshot.Phase);
        Submit(setup, Template("one") with { PriorityClass = PriorityClass.High });
        Execute(setup, 110);
        Assert.Equal(1, setup.Host.Requests);
        Assert.Equal(OpenerPhase.CombatOpening, setup.Scheduler.OpenerSnapshot.Phase);
        // 外来 attempt 确认事件到达：起手保持 CombatOpening 且仍停留在步骤 0。
        Execute(setup, 120, [new(CombatEventKind.ActionEffect, 7, 1, 120, 1, 1)]);
        Assert.Equal(OpenerPhase.CombatOpening, setup.Scheduler.OpenerSnapshot.Phase);
        Assert.Equal(0, setup.Scheduler.OpenerSnapshot.StepIndex);
    }

    private static SetupState Setup(bool withOpener = false, bool idle = false, CombatRoutineSettings? settings = null, bool burstResolver = false,
        IMemApiAction? actions = null)
    {
        var scheduler = settings is null && actions is null ? new CombatScheduler() : new CombatScheduler(settings ?? new(), aoeActions: null, actions: actions);
        var rotation = new RequestRotation(withOpener, idle, burstResolver);
        scheduler.InstallPublication(rotation);
        CombatFrame frame = default;
        new CombatFramePublisher(new Source(100, inCombat: withOpener), new TargetMemory()).TryPublish(value => frame = value);
        return new(scheduler, rotation, new Host(), frame, withOpener);
    }
    private static PriorityRequestResult Submit(SetupState setup, PriorityRequestTemplate template) => setup.Scheduler.SubmitPriorityRequest(template, setup.Rotation.SessionKey, setup.Scheduler.Epoch, Invocation(setup.Rotation), setup.Frame, setup.Host, setup.Rotation);
    private static void Execute(SetupState setup, long nowMs, bool casting = false) => new CombatFramePublisher(new Source(nowMs, inCombat: setup.InCombat), new TargetMemory()).TryPublish(frame => setup.Scheduler.ExecuteFrame(frame, new(nowMs, 7, 1000, 2500, 0, casting), setup.Host, setup.Rotation, true, false));
    private static void Execute(SetupState setup, long nowMs, CombatEvent[] events) => new CombatFramePublisher(new Source(nowMs, events, inCombat: setup.InCombat), new TargetMemory()).TryPublish(frame => setup.Scheduler.ExecuteFrame(frame, new(nowMs, 7, 1000, 2500, 0, false), setup.Host, setup.Rotation, true, false));
    private static InvocationIdentity Invocation(RequestRotation rotation) => new(new(new("test.package"), new("test.rotation")), InvocationKind.NamedCommand, "request");
    private static PriorityRequestTemplate Template(string key) => new("test", new(key), ActionLane.Ogcd, PriorityClass.Forced, 10, AEAssist4.CombatRoutine.Contracts.ActionTarget.Self, WeaveTiming.Asap, 1000, null, null, PriorityInterruptionPolicy.PreserveOpener);
    private static ActionIntent Intent(string key) => new(new(key), ActionKind.Ogcd, ActionLane.Ogcd, AEAssist4.CombatRoutine.Contracts.ActionTarget.Self, Source: "test");

    private sealed record SetupState(CombatScheduler Scheduler, RequestRotation Rotation, Host Host, CombatFrame Frame, bool InCombat = false);
    private sealed class RequestRotation(bool withOpener = false, bool idle = false, bool burstResolver = false) : IRotationCallbackHost
    {
        public PackageSessionKey SessionKey { get; } = PackageSessionKey.Create("request");
        public string Name => "request";
        public string Author => "test";
        public ActionCatalog ActionCatalog { get; } = new([
            new(new("attack"), ActionKind.Ogcd, 10, ActionTargetCompatibility.Hostile, false),
            new(new("one"), ActionKind.Ogcd, 1, ActionTargetCompatibility.Self, false),
            new(new("two"), ActionKind.Ogcd, 2, ActionTargetCompatibility.Self, false) { StartsBurst = true, IsOffensiveAoe = true }]);
        public IReadOnlyList<ResolverRegistration> ResolverRegistrations => burstResolver
            ? [new("burst", ResolverLane.Ogcd), new("resolver", ResolverLane.Ogcd)]
            : [new("resolver", ResolverLane.Ogcd)];
        public IReadOnlyList<OpenerProgram> Openers => withOpener
            ? [OpenerProgram.Create(
                "opener",
                "opener.std",
                combatOpening: new CombatOpeningModule([
                    new OpeningStep("step", OpenerActionRef.FromAction(new("two")), Target: OpenerTargetSpec.Self, DelayUntilGcdRemainingMs: 500)
                ]), isDefault: true)]
            : [];
        public int ResolverCalls { get; private set; }
        public ResolverResult Resolve(ICombatFrame frame, string resolverKey, long epoch)
        {
            ResolverCalls++;
            return idle ? ResolverResult.NoDecision : ResolverResult.Execute(Intent(resolverKey == "burst" ? "two" : "one"));
        }
        public void Dispose() { }
    }
    private sealed class Host : IActionExecutionHost
    {
        public ContractErrorCode FreezeError { get; set; }
        public ContractErrorCode ValidationError { get; set; }
        public int Requests { get; private set; }
        public uint LastActualId { get; private set; }
        public long CastTimeMs { get; set; }
        public FrozenSubmission Freeze(ActionIntent intent, CombatFrame frame) => FreezeError == ContractErrorCode.None
            ? new(ContractErrorCode.None, intent.ActionKey.Value == "one" ? 1u : 2u, ResolvedActionTarget.ForObjectId(7)) { ExpectedCastTimeMs = CastTimeMs }
            : new(FreezeError, 0, null);
        public ContractErrorCode ValidateLive(ActionIntent intent, uint actualId, ResolvedActionTarget target) => ValidationError;
        public bool Request(ActionIntent intent, uint actualId, ResolvedActionTarget target) { Requests++; LastActualId = actualId; return true; }
    }
    private sealed class Source(long nowMs, CombatEvent[]? events = null, bool inCombat = false) : ICombatFrameSnapshotSource
    {
        public long MonotonicTimeMs => nowMs;
        public CombatFrameHeader ReadHeader(long sampledAtMs) => new(sampledAtMs, 1, 1);
        public PlayerSnapshot? ReadPlayer() => new(7, null, null, default, 0, 100, 100, null, null, InCombat: inCombat);
        public bool TryCopyEntities(Span<EntitySnapshot> destination, out int count) { count = 0; return true; }
        public bool TryCopyParty(Span<PartyMemberSnapshot> destination, out int count) { count = 0; return true; }
        public bool TryCopyStatuses(Span<StatusSnapshot> destination, out int count) { count = 0; return true; }
        public int CopyEvents(long start, long end, Span<CombatEvent> destination, out EventLoss loss)
        {
            loss = new(EventLossKind.Complete, null);
            if (events is null)
                return 0;
            events.CopyTo(destination);
            return events.Length;
        }
        public bool TryReadGauge(out JobGaugePayload gauge) { gauge = default; return false; }
        public bool TryReadEncounter(out EncounterSnapshot encounter)
        {
            if (!inCombat) { encounter = default; return false; }
            encounter = new EncounterSnapshot(true, 100, null, 1, null, DutyState.InProgress, 0, false, false, false, null);
            return true;
        }
    }
}
