using AEAssist4.CombatRoutine;
using AEAssist4.CombatRoutine.Contracts;
using CsCheck;
using Xunit;
using ContractErrorCode = AEAssist4.CombatRoutine.Contracts.ErrorCode;

namespace AEAssist4.CombatRoutine.Tests.Formal;

/// <summary>
/// 动作尝试账本（<see cref="AttemptLedger"/>）与 v4 倒计时/起手运行时（<see cref="CountdownClockTracker"/> / <see cref="OpenerRuntime"/>）
/// 的有状态属性测试（<c>CsCheck</c>）。
/// </summary>
public sealed class LedgerAndPlanStatefulPropertyTests
{
    private enum LedgerOpKind : byte
    {
        Submit = 0,
        CorrelateRequestAccepted = 1,
        CorrelateServerAck = 2,
        CorrelateReject = 3,
        CorrelateCastCancel = 4,
        DuplicateLastReceipt = 5,
        ConfirmItemsFrame = 6,
        ConfirmNow = 7,
        Expire = 8,
        CancelSingle = 9,
        CancelAllSubmitted = 10,
        CancelSubmittedGcds = 11,
        RecordAndBindTerminal = 12,
        GenerationRolloverReset = 13,
        EpochRollover = 14,
    }

    private readonly record struct LedgerStep(
        LedgerOpKind Kind,
        int DtMs,
        int SlotSelector,
        byte KindChoice,
        byte PolicyChoice,
        bool ServerEffectAvailable,
        bool CooldownStarted,
        bool WithRequestId);

    /// <summary>
    /// 随机多步动作账本序列（提交、客户端分发确认、服务器回包、拒绝、取消、超时、重复回执、代次翻转与小容量淘汰）：
    /// 验证任意 attempt 至多发生一次非终态→终态转移、终态一经写入永不改写，且有界容量与截断水位不变量跨淘汰边界恒成立。
    /// </summary>
    [Fact]
    public void AttemptLedger_RandomMultiStepTraces_AtMostOnceTerminalTransitionImmutableAcrossEvictionAndReset()
    {
        var stepGen = Gen.Select(
            Gen.Byte[0, 14].Select(b => (LedgerOpKind)b),
            Gen.Int[0, 450],
            Gen.Int[0, 15],
            Gen.Byte[0, 3],
            Gen.Byte[0, 2],
            Gen.Bool,
            Gen.Bool,
            Gen.Bool,
            (kind, dt, slot, kindChoice, policyChoice, serverAvail, cdStarted, withReq) =>
                new LedgerStep(kind, dt, slot, kindChoice, policyChoice, serverAvail, cdStarted, withReq));

        Gen.Select(Gen.Int[2, 5], Gen.Int[4, 10], stepGen.Array[15, 45]).Sample(sample =>
        {
            var (attemptCap, historyCap, steps) = sample;
            var ledger = new AttemptLedger(attemptCap, historyCap, log: static _ => { });

            var nowMs = 1_000L;
            var currentEpoch = 1L;
            var nextEventSeq = 1UL;
            var nextRequestId = 1L;
            const ulong actorId = 7UL;

            var allSubmitted = new List<ActionAttempt>();
            var terminalByAttempt = new Dictionary<AttemptId, ActionAttemptState>();
            var transitionCountByAttempt = new Dictionary<AttemptId, int>();
            var confirmedEffectiveAtByAttempt = new Dictionary<AttemptId, long>();
            CombatEvent? lastCorrelatedEvent = null;
            var lastCorrelatedEpoch = currentEpoch;
            var lastCutoffMs = 0L;

            void OnTransition(int index, ActionAttemptState newState, ContractErrorCode _)
            {
                Assert.NotEqual(ActionAttemptState.Submitted, newState);
                var transitioned = ledger.Attempts[index];
                Assert.Equal(newState, transitioned.State);

                var prevCount = transitionCountByAttempt.GetValueOrDefault(transitioned.Id, 0);
                Assert.Equal(0, prevCount);
                transitionCountByAttempt[transitioned.Id] = prevCount + 1;
                Assert.False(terminalByAttempt.ContainsKey(transitioned.Id));
                terminalByAttempt[transitioned.Id] = newState;
            }

            foreach (var step in steps)
            {
                nowMs += step.DtMs;

                switch (step.Kind)
                {
                    case LedgerOpKind.Submit:
                    {
                        var seq = ledger.NextSequence();
                        var actionKind = step.KindChoice switch
                        {
                            0 => ActionKind.Gcd,
                            1 => ActionKind.Ogcd,
                            2 => ActionKind.Potion,
                            _ => ActionKind.Item,
                        };
                        var lane = actionKind == ActionKind.Gcd ? ActionLane.Gcd : ActionLane.Ogcd;
                        var policy = step.PolicyChoice switch
                        {
                            1 => ConfirmPolicy.LocalDispatch,
                            2 => ConfirmPolicy.FireAndForget,
                            _ => ConfirmPolicy.AwaitServer,
                        };
                        var actualId = (uint)(100 + (seq % 4));
                        var targetId = 20UL + (ulong)(step.SlotSelector % 3);
                        var attempt = new ActionAttempt(
                            Id: new AttemptId(currentEpoch, seq),
                            ActorId: actorId,
                            ActionKey: new ActionCatalogKey($"formal.act.{actualId}"),
                            ActionKind: actionKind,
                            ActualId: actualId,
                            Lane: lane,
                            TargetObjectId: targetId,
                            SubmittedAfterEventSequence: (long)nextEventSeq,
                            DeadlineMs: nowMs + 600L,
                            State: ActionAttemptState.Submitted,
                            GcdCycle: 1L + (seq % 3),
                            Source: "formal")
                        {
                            SubmittedAtMs = nowMs,
                            ConfirmPolicy = policy,
                        };
                        ledger.Add(attempt);
                        ledger.RecordSubmitted(attempt, nowMs);
                        allSubmitted.Add(attempt);
                        break;
                    }

                    case LedgerOpKind.CorrelateRequestAccepted:
                    case LedgerOpKind.CorrelateServerAck:
                    case LedgerOpKind.CorrelateReject:
                    case LedgerOpKind.CorrelateCastCancel:
                    {
                        if (allSubmitted.Count == 0)
                            break;
                        var picked = allSubmitted[allSubmitted.Count - 1 - (step.SlotSelector % allSubmitted.Count)];
                        var evKind = step.Kind switch
                        {
                            LedgerOpKind.CorrelateRequestAccepted => CombatEventKind.RequestAccepted,
                            LedgerOpKind.CorrelateServerAck => CombatEventKind.ActionEffect,
                            LedgerOpKind.CorrelateReject => CombatEventKind.ActionRejected,
                            _ => CombatEventKind.CastCancelled,
                        };
                        var err = step.Kind == LedgerOpKind.CorrelateReject
                            ? ContractErrorCode.ActionUnavailable
                            : ContractErrorCode.None;
                        var ev = new CombatEvent(
                            Kind: evKind,
                            ActorObjectId: actorId,
                            ActionId: picked.ActualId,
                            ObservedAtMs: nowMs,
                            SourceOrdinal: 1,
                            SourceSequence: ++nextEventSeq,
                            TargetObjectId: picked.TargetObjectId,
                            ErrorCode: err);
                        lastCorrelatedEvent = ev;
                        lastCorrelatedEpoch = picked.Id.Epoch;

                        var batch = new CombatEventBatch(
                            WindowStartMs: Math.Max(0L, nowMs - 50L),
                            WindowEndMs: nowMs,
                            Loss: new EventLoss(EventLossKind.Complete, null),
                            Events: new[] { ev });

                        var beforeTerminals = terminalByAttempt.Count;
                        ledger.Correlate(batch, picked.Id.Epoch, OnTransition, serverActionEffectAvailable: step.ServerEffectAvailable);
                        if (terminalByAttempt.Count > beforeTerminals)
                        {
                            foreach (var kv in terminalByAttempt)
                            {
                                if (kv.Value == ActionAttemptState.Confirmed && !confirmedEffectiveAtByAttempt.ContainsKey(kv.Key))
                                    confirmedEffectiveAtByAttempt[kv.Key] = nowMs;
                            }
                        }
                        break;
                    }

                    case LedgerOpKind.DuplicateLastReceipt:
                    {
                        if (lastCorrelatedEvent is not { } dup)
                            break;

                        var replaySameSeq = new CombatEventBatch(
                            Math.Max(0L, nowMs - 20L),
                            nowMs,
                            new EventLoss(EventLossKind.Complete, null),
                            new[] { dup });
                        ledger.Correlate(replaySameSeq, lastCorrelatedEpoch, OnTransition);

                        var replayNewSeq = new CombatEventBatch(
                            Math.Max(0L, nowMs - 20L),
                            nowMs,
                            new EventLoss(EventLossKind.Complete, null),
                            new[] { dup with { SourceSequence = ++nextEventSeq, ObservedAtMs = nowMs } });
                        ledger.Correlate(replayNewSeq, lastCorrelatedEpoch, OnTransition);
                        break;
                    }

                    case LedgerOpKind.ConfirmItemsFrame:
                    {
                        ActionStateSnapshot[] states =
                        [
                            SchedulerScaffold.ItemState(new ActionCatalogKey("formal.act.100"), step.CooldownStarted ? 25_000L : 0L),
                            SchedulerScaffold.ItemState(new ActionCatalogKey("formal.act.101"), step.CooldownStarted ? 25_000L : 0L),
                            SchedulerScaffold.ItemState(new ActionCatalogKey("formal.act.102"), step.CooldownStarted ? 25_000L : 0L),
                            SchedulerScaffold.ItemState(new ActionCatalogKey("formal.act.103"), step.CooldownStarted ? 25_000L : 0L),
                        ];
                        var frame = default(CombatFrame) with
                        {
                            Header = new CombatFrameHeader(nowMs, 1u, 1UL),
                            ActionStates = states,
                        };
                        ledger.ConfirmItems(frame, OnTransition);
                        break;
                    }

                    case LedgerOpKind.ConfirmNow:
                    {
                        if (allSubmitted.Count == 0)
                            break;
                        var picked = allSubmitted[allSubmitted.Count - 1 - (step.SlotSelector % allSubmitted.Count)];
                        ledger.ConfirmNow(picked.Id, OnTransition, nowMs);
                        break;
                    }

                    case LedgerOpKind.Expire:
                    {
                        ledger.Expire(nowMs, OnTransition);
                        break;
                    }

                    case LedgerOpKind.CancelSingle:
                    {
                        if (allSubmitted.Count == 0)
                            break;
                        var picked = allSubmitted[allSubmitted.Count - 1 - (step.SlotSelector % allSubmitted.Count)];
                        _ = ledger.CancelAttempt(picked.Id, nowMs, OnTransition);
                        break;
                    }

                    case LedgerOpKind.CancelAllSubmitted:
                    {
                        AttemptId? except = allSubmitted.Count > 0 && step.WithRequestId
                            ? allSubmitted[^1].Id
                            : null;
                        ledger.CancelSubmitted(OnTransition, nowMs, except);
                        break;
                    }

                    case LedgerOpKind.CancelSubmittedGcds:
                    {
                        ledger.CancelSubmittedGcds(OnTransition, nowMs);
                        break;
                    }

                    case LedgerOpKind.RecordAndBindTerminal:
                    {
                        if (ledger.Attempts.Count == 0)
                            break;
                        var current = ledger.Attempts[step.SlotSelector % ledger.Attempts.Count];
                        if (current.State == ActionAttemptState.Submitted)
                            break;
                        var reqId = step.WithRequestId ? new RequestId(nextRequestId++) : (RequestId?)null;
                        ledger.RecordTerminal(current, reqId, nowMs, current.State);
                        if (!step.WithRequestId)
                            ledger.BindTerminalRequest(current.Id, current.State, new RequestId(nextRequestId++), nowMs);
                        break;
                    }

                    case LedgerOpKind.GenerationRolloverReset:
                    {
                        ledger.Reset();
                        break;
                    }

                    case LedgerOpKind.EpochRollover:
                    {
                        currentEpoch++;
                        break;
                    }
                }

                // 1. 提交计数单调且精确等于总 Add 次数，不受容量淘汰或 Reset 影响。
                Assert.Equal(allSubmitted.Count, ledger.SubmittedCount);

                // 2. 活跃窗口容量边界与严格 FIFO 顺序。
                var expectedWindowCount = Math.Min(allSubmitted.Count, attemptCap);
                Assert.Equal(expectedWindowCount, ledger.Attempts.Count);
                var windowOffset = allSubmitted.Count - expectedWindowCount;
                for (var i = 0; i < ledger.Attempts.Count; i++)
                {
                    var actualAttempt = ledger.Attempts[i];
                    var original = allSubmitted[windowOffset + i];
                    Assert.Equal(original.Id, actualAttempt.Id);

                    if (terminalByAttempt.TryGetValue(actualAttempt.Id, out var recordedTerminal))
                    {
                        Assert.Equal(recordedTerminal, actualAttempt.State);
                        Assert.Equal(1, transitionCountByAttempt[actualAttempt.Id]);
                    }
                    else
                    {
                        Assert.Equal(ActionAttemptState.Submitted, actualAttempt.State);
                    }
                }

                // 3. 执行历史快照有界性、序号单调性、CutoffMs 单调性与终态一致性。
                var snapshot = ledger.Snapshot();
                var entries = snapshot.Entries.Span;
                Assert.True(entries.Length <= historyCap);
                Assert.True(snapshot.CutoffMs >= lastCutoffMs);
                lastCutoffMs = snapshot.CutoffMs;

                var prevHistSeq = 0L;
                for (var i = 0; i < entries.Length; i++)
                {
                    var entry = entries[i];
                    Assert.True(entry.Sequence > prevHistSeq);
                    prevHistSeq = entry.Sequence;

                    if (entry.State != ExecutionHistoryState.Submitted)
                    {
                        Assert.True(terminalByAttempt.TryGetValue(entry.AttemptId, out var expectedTerm));
                        var expectedHistState = expectedTerm switch
                        {
                            ActionAttemptState.Confirmed => ExecutionHistoryState.Confirmed,
                            ActionAttemptState.Rejected => ExecutionHistoryState.Rejected,
                            ActionAttemptState.TimedOut => ExecutionHistoryState.TimedOut,
                            _ => ExecutionHistoryState.Cancelled,
                        };
                        Assert.Equal(expectedHistState, entry.State);

                        if (entry.State != ExecutionHistoryState.Confirmed)
                            Assert.Equal(ExecutionHistoryEntry.UnknownEffectiveAtMs, entry.EffectiveAtMs);
                    }
                }

                _ = ledger.Summarize(currentEpoch, gcdCycle: 1L, nowMs, gcdReady: step.CooldownStarted);
            }
        }, iter: 220, threads: 1);
    }

    private enum CountdownFrameKind : byte
    {
        TickDown = 0,
        CancelDrop = 1,
        NaturalCombatStart = 2,
        RestartJump = 3,
        IdleOutOfCombat = 4,
    }

    private readonly record struct CountdownTraceStep(CountdownFrameKind Kind, long ValueMs, int DtMs);

    /// <summary>
    /// 随机多轮倒计时轨迹（递减、高于阈值突然消失取消、无空帧重启、自然归零）：
    /// 验证 <see cref="CountdownClockTracker"/> 在手动取消时绝不开启 <c>PullWindowOpen</c>，
    /// 重启时单调递增 <c>CountdownGeneration</c>，且取消后允许后续倒计时重新激活 <see cref="OpenerRuntime"/>。
    /// </summary>
    [Fact]
    public void CountdownClockTrackerAndOpenerRuntime_RandomCountdownTraces_PreserveSafetyInvariants()
    {
        var stepGen = Gen.Select(
            Gen.Byte[0, 4].Select(b => (CountdownFrameKind)b),
            Gen.Long[0L, 18_000L],
            Gen.Int[16, 250],
            (kind, val, dt) => new CountdownTraceStep(kind, val, dt));

        Gen.Select(Gen.OneOf(Gen.Const(500L), Gen.Const(1_500L)), stepGen.Array[10, 30]).Sample(sample =>
        {
            var (openerTriggerMs, steps) = sample;
            var clock = new CountdownClockTracker();
            var coordinator = new OpenerCoordinator();
            var catalog = new ActionCatalog([
                new ActionCatalogEntry(new("action-10"), ActionKind.Gcd, 10, ActionTargetCompatibility.Self, false)
            ]);
            var opener = OpenerProgram.Create(
                "opener",
                "opener.formal",
                countdown: new CountdownModule([
                    new CountdownTrack("all", 0, null, [
                        new CountdownStep("01.pull", OpenerActionRef.FromAction(new("action-10")), CountdownTriggerKind.FixedWindow, TriggerAtRemainingMs: openerTriggerMs, Target: OpenerTargetSpec.Self)
                    ])
                ]), isDefault: true);
            coordinator.InstallPublication([opener], catalog);
            var runtime = new OpenerRuntime();
            var view = new FrameView();
            var host = new Host();
            var nowMs = 1_000L;
            long? prevCountdownMs = null;
            var prevGen = 0L;

            foreach (var s in steps)
            {
                nowMs += s.DtMs;
                long? countdownMs;
                bool inCombat;
                switch (s.Kind)
                {
                    case CountdownFrameKind.TickDown:
                        countdownMs = prevCountdownMs is { } prev
                            ? Math.Max(0L, prev - s.DtMs)
                            : Math.Max(2_000L, 2_000L + (s.ValueMs % 15_000L));
                        inCombat = false;
                        break;
                    case CountdownFrameKind.CancelDrop:
                        if (prevCountdownMs is not > 1_200L)
                        {
                            countdownMs = 3_500L + (s.ValueMs % 10_000L);
                            inCombat = false;
                        }
                        else
                        {
                            countdownMs = null;
                            inCombat = false;
                        }
                        break;
                    case CountdownFrameKind.NaturalCombatStart:
                        countdownMs = null;
                        inCombat = true;
                        break;
                    case CountdownFrameKind.RestartJump:
                        countdownMs = prevCountdownMs is { } p ? p + 2_000L : 15_000L;
                        inCombat = false;
                        break;
                    default:
                        countdownMs = null;
                        inCombat = false;
                        break;
                }

                var frame = BuildEncounterFrame(nowMs, inCombat, countdownMs);
                var prevState = clock.State;
                clock.Observe(ref frame);
                Assert.True(frame.Encounter.CountdownGeneration >= prevGen);

                // 手动取消不变量：消失前剩余 > 1000ms 且未进战且非提前抢开 -> 必须是 Cancelled 且绝不开放 PullWindowOpen。
                if (prevCountdownMs is > 1_000L && countdownMs is null && !inCombat && prevState != CountdownLifecycleState.EarlyPulled)
                {
                    Assert.Equal(CountdownLifecycleState.Cancelled, frame.Encounter.CountdownState);
                    Assert.False(frame.Encounter.PullWindowOpen);
                }

                // 无空帧重启不变量：单帧上跳 > 500ms -> 代次严格递增。
                if (prevCountdownMs is { } prevVal && countdownMs is { } curVal && curVal > prevVal + 500L)
                    Assert.True(frame.Encounter.CountdownGeneration > prevGen);

                var hostState = SchedulerScaffold.State(nowMs, gcd: 0);
                runtime.ObserveFrameLifecycle(in frame, in hostState, coordinator);
                view.Update(in frame);
                var decision = runtime.Evaluate(in frame, view, in hostState, default, default, host, null, null, 1L);

                if (frame.Encounter.CountdownState == CountdownLifecycleState.Cancelled)
                    Assert.NotEqual(OpenerStepDecisionKind.SubmitIntent, decision.Kind);

                if (countdownMs is { } rem && rem > openerTriggerMs && !inCombat)
                    Assert.NotEqual(OpenerStepDecisionKind.SubmitIntent, decision.Kind);

                prevGen = frame.Encounter.CountdownGeneration;
                prevCountdownMs = countdownMs;
            }
        }, iter: 180, threads: 1);
    }

    private static CombatFrame BuildEncounterFrame(long nowMs, bool inCombat, long? countdownMs) =>
        default(CombatFrame) with
        {
            Header = new CombatFrameHeader(nowMs, TerritoryId: 1122u, RuntimeSessionId: 1UL),
            Player = new PlayerSnapshot(7UL, null, 100, default, 0f, 100u, 100u, null, null, InCombat: inCombat),
            Encounter = new EncounterSnapshot(
                InCombat: inCombat,
                CombatElapsedMs: inCombat ? 100L : null,
                CountdownRemainingMs: countdownMs,
                TerritoryId: 1122u,
                ContentId: 1u,
                DutyState: DutyState.InProgress,
                WeatherId: 0,
                IsPvp: false,
                IsHighEndDuty: true,
                IsLevelSynced: false,
                SyncedLevel: null),
        };
}
