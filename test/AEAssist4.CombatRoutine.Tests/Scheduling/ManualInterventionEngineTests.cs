using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Config;
using Xunit;
using IMemApiAction = AEAssist4.Framework.MemApi.IMemApiAction;
using IMemApiCombatEventCapture = AEAssist4.Framework.MemApi.IMemApiCombatEventCapture;
using ItemIdResolver = AEAssist4.Framework.MemApi.ItemIdResolver;
using ManualActionPress = AEAssist4.Framework.MemApi.ManualActionPress;
using ResolvedActionTarget = AEAssist4.Framework.MemApi.ResolvedActionTarget;
using static AEAssist4.CombatRoutine.Tests.SchedulerScaffold;

namespace AEAssist4.CombatRoutine.Tests;

/// <summary>
/// 规范动作键解析器（<see cref="CanonicalActionKeyResolver"/>）与四来源手动介入引擎
/// （<see cref="ManualInterventionEngine"/> / <see cref="ManualActionQueue"/> / <see cref="AttemptLedger"/>）行为测试。
/// </summary>
public sealed class ManualInterventionEngineTests
{
    [Fact]
    public void CanonicalActionKeyResolver_Tier1ReplacementsReverseAliasesTier2TieBreakAndBoundedCache()
    {
        var stdFinishKey = new ActionCatalogKey("dnc.standard_finish");
        var techFinishKey = new ActionCatalogKey("dnc.technical_finish");
        var primaryKey = new ActionCatalogKey("job.primary_200");
        var transformKey = new ActionCatalogKey("job.transform_slot");
        var aoeKey = new ActionCatalogKey("job.aoe_combo");
        var potionKey = new ActionCatalogKey("job.potion");

        var catalog = new ActionCatalog([
            new ActionCatalogEntry(stdFinishKey, ActionKind.Gcd, 16003u, ActionTargetCompatibility.Self, false),
            new ActionCatalogEntry(techFinishKey, ActionKind.Gcd, 16004u, ActionTargetCompatibility.Self, false),
            new ActionCatalogEntry(primaryKey, ActionKind.Gcd, 200u, ActionTargetCompatibility.Hostile, false),
            new ActionCatalogEntry(transformKey, ActionKind.Gcd, 201u, ActionTargetCompatibility.Hostile, true),
            new ActionCatalogEntry(aoeKey, ActionKind.Gcd, 300u, ActionTargetCompatibility.Hostile, false)
            {
                AoeReplacementId = 301u,
                AreaDamageReplacementId = 302u,
            },
            new ActionCatalogEntry(potionKey, ActionKind.Potion, 0u, ActionTargetCompatibility.Self, false),
        ]);

        var resolver = new CanonicalActionKeyResolver();
        resolver.Install(catalog);

        // Tier 2 帧快照：transform_slot 的 ResolvedId 与 primary_200 的 CanonicalId 碰撞（200u），以及动态替换 999u。
        var frame = new CombatFrame
        {
            ActionStates = new[]
            {
                ItemState(transformKey, 0) with { CanonicalId = 201u, ResolvedId = 200u },
                ItemState(primaryKey, 0) with { CanonicalId = 200u, ResolvedId = 200u },
                ItemState(transformKey, 0) with { CanonicalId = 201u, ResolvedId = 999u },
            }
        };

        // Tier 1 精确匹配、Aoe/AreaDamage 替换与舞者反向确认别名（16191..16196）。
        Assert.Equal(primaryKey, resolver.Resolve(in frame, 200u));
        Assert.Equal(aoeKey, resolver.Resolve(in frame, 301u));
        Assert.Equal(aoeKey, resolver.Resolve(in frame, 302u));
        Assert.Equal(stdFinishKey, resolver.Resolve(in frame, 16192u));
        Assert.Equal(techFinishKey, resolver.Resolve(in frame, 16196u));

        // Tier 2：RequiresReplacementResolution 命中实时解析的 999u，且精确 CanonicalId 优先于其他条目的 ResolvedId。
        Assert.Equal(transformKey, resolver.Resolve(in frame, 999u));

        // 未入目录动作命中容量 64 的有界稳定缓存键，绝不产生遗留假键 "host.manual.*" / "host.custom-hotkey.*"。
        for (var i = 0u; i < 80u; i++)
        {
            var resolved = resolver.Resolve(in frame, 50_000u + i);
            Assert.False(string.IsNullOrEmpty(resolved.Value));
            Assert.DoesNotContain("host.manual.", resolved.Value, StringComparison.Ordinal);
            Assert.DoesNotContain("host.custom-hotkey.", resolved.Value, StringComparison.Ordinal);
        }

        // 稳态命中缓存（前 64 项）零堆分配。
        _ = resolver.Resolve(in frame, 50_005u);
        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < 100; i++)
            _ = resolver.Resolve(in frame, 50_005u);
        Assert.Equal(0L, GC.GetAllocatedBytesForCurrentThread() - before);
    }

    [Fact]
    public void UninterceptedNativeActionEffectsAndItemRecastEdgeEmitHostManualExternalExcludingAutoAttacksAndOtherActors()
    {
        var gcdKey = new ActionCatalogKey("job.manual_gcd");
        var potionKey = new ActionCatalogKey("job.potion");
        var catalog = new ActionCatalog([
            new ActionCatalogEntry(gcdKey, ActionKind.Gcd, 2001u, ActionTargetCompatibility.Hostile, false),
            new ActionCatalogEntry(potionKey, ActionKind.Potion, 30u, ActionTargetCompatibility.Self, false),
        ]);
        var resolver = new CanonicalActionKeyResolver();
        resolver.Install(catalog);

        var ledger = new AttemptLedger(16, 16, log: static _ => { });
        var recordedExternal = new List<(ActionCatalogKey Key, uint ActualId, ActionLane Lane)>();

        // 1) 未拦截本地玩家原生 ActionEffect（2001）+ 自动攻击（7/8）+ 非本地玩家（actor 99）。
        var batch = new CombatEventBatch(
            0, 200, new EventLoss(EventLossKind.Complete, null),
            new[]
            {
                new CombatEvent(CombatEventKind.ActionEffect, ActorObjectId: 7UL, ActionId: 7u, ObservedAtMs: 100, SourceOrdinal: 1, SourceSequence: 1),
                new CombatEvent(CombatEventKind.ActionEffect, ActorObjectId: 7UL, ActionId: 8u, ObservedAtMs: 110, SourceOrdinal: 1, SourceSequence: 2),
                new CombatEvent(CombatEventKind.ActionEffect, ActorObjectId: 99UL, ActionId: 2001u, ObservedAtMs: 120, SourceOrdinal: 1, SourceSequence: 3),
                new CombatEvent(CombatEventKind.ActionEffect, ActorObjectId: 7UL, ActionId: 2001u, ObservedAtMs: 130, SourceOrdinal: 1, SourceSequence: 4, TargetObjectId: 50UL),
            });

        var frame = new CombatFrame
        {
            Header = new CombatFrameHeader(200, 1u, 1UL),
            Player = new PlayerSnapshot(7UL, JobId.Bard, 100, default, 0f, 100u, 100u, null, null, InCombat: true),
            ActionStates = new[] { ItemState(potionKey, 0) },
        };

        ledger.Correlate(
            in frame,
            batch,
            epoch: 1L,
            onTransitioned: static (_, _, _) => { },
            serverActionEffectAvailable: true,
            onLocallyDispatched: null,
            actionEffectTargetSource: null,
            keyResolver: resolver,
            onExternalConfirmed: (key, actualId, lane, _, _, _) => recordedExternal.Add((key, actualId, lane)));

        // 仅记录本地玩家的 2001u，排除 7/8 与非本地玩家；AttemptId 为负单调序号，Origin = HostManualExternal。
        var ext = Assert.Single(recordedExternal);
        Assert.Equal(gcdKey, ext.Key);
        Assert.Equal(2001u, ext.ActualId);
        Assert.Equal(ActionLane.Gcd, ext.Lane);

        var hist1 = Assert.Single(ledger.Snapshot().Entries.ToArray());
        Assert.Equal(ExecutionOrigin.HostManualExternal, hist1.Origin);
        Assert.True(hist1.IsManualOrHotkey);
        Assert.True(hist1.AttemptId.Sequence < 0);
        Assert.Equal(gcdKey, hist1.ActionKey);

        // 2) 无在途宿主药水尝试时，物品复唱由 0 跳变为 >0 的边沿兜底记为 HostManualExternal，且负序号单调递减。
        ledger.ConfirmItems(frame, static (_, _, _) => { }, epoch: 1L, catalog: catalog, keyResolver: resolver,
            onExternalConfirmed: (key, actualId, lane, _, _, _) => recordedExternal.Add((key, actualId, lane)));
        Assert.Single(recordedExternal); // 第一帧仅初始化基线，不误报。

        var recastFrame = frame with
        {
            Header = new CombatFrameHeader(300, 1u, 1UL),
            ActionStates = new[] { ItemState(potionKey, 270_000) }
        };
        ledger.ConfirmItems(recastFrame, static (_, _, _) => { }, epoch: 1L, catalog: catalog, keyResolver: resolver,
            onExternalConfirmed: (key, actualId, lane, _, _, _) => recordedExternal.Add((key, actualId, lane)));

        Assert.Equal(2, recordedExternal.Count);
        Assert.Equal(potionKey, recordedExternal[1].Key);
        var entries = ledger.Snapshot().Entries.ToArray();
        Assert.Equal(2, entries.Length);
        Assert.Equal(ExecutionOrigin.HostManualExternal, entries[1].Origin);
        Assert.True(entries[1].AttemptId.Sequence < entries[0].AttemptId.Sequence);
    }

    [Fact]
    public void CountdownAndPullWindowAcceptManualHotbarInterceptionWhilePvpRejects()
    {
        var queue = new ManualActionQueue();
        var countdownFrame = new CombatFrame
        {
            Header = new CombatFrameHeader(1_000, TerritoryId: 100u, RuntimeSessionId: 1UL),
            Player = new PlayerSnapshot(1UL, JobId.Bard, 100, default, 0f, 100u, 100u, null, null, InCombat: false),
            Encounter = new EncounterSnapshot { InCombat = false, CountdownRemainingMs = 5_000, IsPvp = false }
        };
        queue.Observe(countdownFrame, enabled: true);
        Assert.True(queue.TryEnqueue(new ManualActionPress(10, 10, true, ResolvedActionTarget.ForObjectId(7), 1UL, 100u, JobId.Bard, 1_000)));
        Assert.True(queue.HasPending);

        var pullWindowFrame = countdownFrame with
        {
            Encounter = countdownFrame.Encounter with { CountdownRemainingMs = null, PullWindowOpen = true }
        };
        queue.Observe(pullWindowFrame, enabled: true);
        Assert.True(queue.HasPending);

        var pvpFrame = pullWindowFrame with
        {
            Encounter = pullWindowFrame.Encounter with { IsPvp = true }
        };
        queue.Observe(pvpFrame, enabled: true);
        Assert.False(queue.HasPending);
    }

    [Fact]
    public void HoldGcdLaneIsBoundedTo500MsNeverLocksOnUnavailableOutOfRangeOrMovingCastGateAndDropsLongCooldown()
    {
        var resolver = new CanonicalActionKeyResolver();
        var catalog = new ActionCatalog([
            new ActionCatalogEntry(new("job.cast"), ActionKind.Gcd, 100u, ActionTargetCompatibility.Hostile, false),
        ]);
        resolver.Install(catalog);
        var attempts = new AttemptLedger(16, 16, log: static _ => { });
        var scheduler = new CombatScheduler();
        var frame = new CombatFrame
        {
            Header = new CombatFrameHeader(1_000, 100u, 1UL),
            Player = new PlayerSnapshot(1UL, JobId.BlackMage, 100, default, 0f, 100u, 100u, null, null, IsMoving: true, InCombat: true),
            Encounter = new EncounterSnapshot { InCombat = true, IsPvp = false },
        };

        // 1) AnimationLock 阻塞：<= 500ms 持有 holdGcdLane，超过 500ms（501ms）立即释放！
        var animQueue = new ManualActionQueue();
        animQueue.Observe(frame, enabled: true);
        Assert.True(animQueue.TryEnqueue(new ManualActionPress(100u, 100u, true, ResolvedActionTarget.ForObjectId(7), 1UL, 100u, JobId.BlackMage, PressedAtMs: 1_000)));
        var stubHost = new StubManualHost();
        var lockedState500 = State(1_500, gcd: 100, animationLock: 200);
        animQueue.Select(in frame, scheduler.CalculateWindow(lockedState500), lockedState500, stubHost, attempts, null, resolver, out var holdAt500);
        Assert.True(holdAt500);

        var lockedState501 = State(1_501, gcd: 100, animationLock: 200);
        animQueue.Select(in frame, scheduler.CalculateWindow(lockedState501), lockedState501, stubHost, attempts, null, resolver, out var holdAt501);
        Assert.False(holdAt501);

        // 2) ActionUnavailable / OutOfRange / LineOfSightBlocked：绝不锁 holdGcdLane！
        foreach (var err in new[] { ErrorCode.ActionUnavailable, ErrorCode.OutOfRange, ErrorCode.LineOfSightBlocked })
        {
            var errQueue = new ManualActionQueue();
            errQueue.Observe(frame, enabled: true);
            Assert.True(errQueue.TryEnqueue(new ManualActionPress(100u, 100u, true, ResolvedActionTarget.ForObjectId(7), 1UL, 100u, JobId.BlackMage, PressedAtMs: 1_000)));
            stubHost.Validation = err;
            var readyState = State(1_100, gcd: 0);
            errQueue.Select(in frame, scheduler.CalculateWindow(readyState), readyState, stubHost, attempts, null, resolver, out var holdOnErr);
            Assert.False(holdOnErr, $"Error {err} must never hold GCD lane.");
        }

        // 3) 移动中 CastGate 阻断读条：绝不锁 holdGcdLane！
        var castActions = DispatchProxyStub.Create<IMemApiAction>((method, _) => method.Name switch
        {
            nameof(IMemApiAction.CheckActionChange) => 100u,
            nameof(IMemApiAction.GetCooldownMs) => 0f,
            nameof(IMemApiAction.GetCastTimeMs) => 2_000L,
            _ => DispatchProxyStub.Default(method.ReturnType),
        });
        var castQueue = new ManualActionQueue();
        castQueue.Observe(frame, enabled: true);
        Assert.True(castQueue.TryEnqueue(new ManualActionPress(100u, 100u, true, ResolvedActionTarget.ForObjectId(7), 1UL, 100u, JobId.BlackMage, PressedAtMs: 1_000)));
        stubHost.Validation = ErrorCode.None;
        var castReady = State(1_100, gcd: 0);
        var movingGate = new CastSubmissionGate(holdCasts: false, maxCastTimeMs: 0L, measuredMoving: true);
        castQueue.Select(in frame, scheduler.CalculateWindow(castReady), castReady, stubHost, attempts, castActions, resolver, out var holdOnMoveCast, castGate: movingGate);
        Assert.False(holdOnMoveCast);

        // 4) 冷却大于剩余 TTL：当帧直接丢弃！
        var longCdActions = DispatchProxyStub.Create<IMemApiAction>((method, _) => method.Name switch
        {
            nameof(IMemApiAction.CheckActionChange) => 100u,
            nameof(IMemApiAction.GetCooldownMs) => 15_000f,
            _ => DispatchProxyStub.Default(method.ReturnType),
        });
        var cdQueue = new ManualActionQueue();
        cdQueue.Observe(frame, enabled: true);
        Assert.True(cdQueue.TryEnqueue(new ManualActionPress(100u, 100u, true, ResolvedActionTarget.ForObjectId(7), 1UL, 100u, JobId.BlackMage, PressedAtMs: 1_000)));
        cdQueue.Select(in frame, scheduler.CalculateWindow(castReady), castReady, stubHost, attempts, longCdActions, resolver, out _);
        Assert.False(cdQueue.HasPending);
    }

    [Fact]
    public void CustomHotkeyForcedGcdOverwritesQueuedRoutineGcdAndPreemptPreservesOpenerBindings()
    {
        var gcd1Key = new ActionCatalogKey("action-10");
        var gcd2Key = new ActionCatalogKey("action-11");
        var mitKey = new ActionCatalogKey("action-20");
        var opener = OpenerProgram.Create(
            "opener",
            "opener.std",
            combatOpening: new CombatOpeningModule([
                new OpeningStep("s1", OpenerActionRef.FromAction(gcd1Key), Target: OpenerTargetSpec.Self),
                new OpeningStep("s2", OpenerActionRef.FromAction(gcd2Key), Target: OpenerTargetSpec.Self),
            ]),
            isDefault: true);
        var rotation = new ManualTestOpenerRotation(opener, [
            new(gcd1Key, ActionKind.Gcd, 10u, ActionTargetCompatibility.Self, false),
            new(gcd2Key, ActionKind.Gcd, 11u, ActionTargetCompatibility.Self, false),
            new(mitKey, ActionKind.Ogcd, 20u, ActionTargetCompatibility.Self, false),
        ]);

        var scheduler = new CombatScheduler();
        scheduler.InstallPublication(rotation);
        var host = new Host();

        // 1) 起手排队第一步 GCD 10。
        CombatFrame lastFrame = default;
        WithCombatFrame(frame =>
        {
            lastFrame = frame;
            scheduler.ExecuteFrame(frame, State(100, gcd: 400), host, rotation, true, false);
        }, nowMs: 100);
        Assert.Equal(10u, Assert.Single(scheduler.Attempts).ActualId);
        Assert.Equal(OpenerPhase.CombatOpening, scheduler.OpenerSnapshot.Phase);

        // 2) 时间轴/支援栏 Preempt oGCD 在 GCD 10 尚未确认期间抢占一帧：不清除起手绑定、不中止起手！
        var preemptReq = new PriorityRequestTemplate(
            "tank.support.mit", mitKey, ActionLane.Ogcd, PriorityClass.Forced, 100,
            ActionTarget.Self, WeaveTiming.Asap, 3_000, null, "tank.support.mit", PriorityInterruptionPolicy.Preempt);
        Assert.Equal(PriorityRequestSubmitOutcome.Accepted,
            scheduler.SubmitPriorityRequest(preemptReq, rotation.SessionKey, scheduler.Epoch,
                new(new(new("pkg"), new("rot")), InvocationKind.Timeline, "tank.support.mit"), lastFrame, host, rotation, allowIdleOgcd: true).Outcome);
        WithCombatFrame(frame => scheduler.ExecuteFrame(frame, State(150, gcd: 1_500), host, rotation, true, false), nowMs: 150);
        Assert.Equal(OpenerPhase.CombatOpening, scheduler.OpenerSnapshot.Phase);
        Assert.Equal(20u, scheduler.Attempts[^1].ActualId);

        // 3) 自定义/用户热键 Forced GCD（11）覆写排队中的起手 GCD（10）并立刻提交。
        var hotkeyGcd = new PriorityRequestTemplate(
            "hotkey.gcd11", gcd2Key, ActionLane.Gcd, PriorityClass.Forced, 100,
            ActionTarget.Self, WeaveTiming.Asap, 3_000, null, "hotkey.gcd11", PriorityInterruptionPolicy.Preempt);
        Assert.Equal(PriorityRequestSubmitOutcome.Accepted,
            scheduler.SubmitPriorityRequest(hotkeyGcd, rotation.SessionKey, scheduler.Epoch,
                new(new(new("pkg"), new("rot")), InvocationKind.Hotkey, "hotkey.gcd11"), lastFrame, host, rotation).Outcome);
        WithCombatFrame(frame => scheduler.ExecuteFrame(frame, State(200, gcd: 200), host, rotation, true, false),
            [new(CombatEventKind.ActionEffect, 7, 20, 190, 1, 1)], nowMs: 200);
        Assert.Equal(ActionAttemptState.Cancelled, scheduler.Attempts[0].State);
        Assert.Equal(11u, scheduler.Attempts[^1].ActualId);
    }

    [Fact]
    public void ForcedHotkeyGcd_OverwriteQueuedGcd_PassesAllowOverwriteToValidateLiveAndCustomHotkey()
    {
        // 1) 真实 CombatRoutineService 路径：当原生 ActionQueue 已占用时，CanQueueGcd 仅在 ignoreActionQueued=true 时返回 true；
        //    ValidateLive / ValidateCustomHotkeyCandidate 在 allowOverwriteQueuedGcd=false 时返回 ActionUnavailable，
        //    在 allowOverwriteQueuedGcd=true 时放行。
        var ignoreQueuedCalls = new List<bool>();
        var actions = DispatchProxyStub.Create<IMemApiAction>((method, args) =>
        {
            switch (method.Name)
            {
                case nameof(IMemApiAction.IsUnlocked):
                case nameof(IMemApiAction.IsLevelEnough):
                    return true;
                case nameof(IMemApiAction.GetCooldownMs):
                    return 300f;
                case nameof(IMemApiAction.CanQueueGcd):
                    var ignoreQueued = args!.Length >= 4 && (bool)args[3]!;
                    ignoreQueuedCalls.Add(ignoreQueued);
                    return ignoreQueued;
                default:
                    return DispatchProxyStub.Default(method.ReturnType);
            }
        });
        var fixture = new CombatRoutineServiceFixture(CombatRoutineServiceFixture.DataIdOfA, action: actions);
        IActionExecutionHost serviceHost = fixture.Service;
        var gcdIntent = CombatRoutineServiceFixture.OgcdAt(CombatRoutineServiceFixture.Slot) with
        {
            Kind = ActionKind.Gcd,
            Lane = ActionLane.Gcd
        };
        var target = ResolvedActionTarget.ForObjectId(CombatRoutineServiceFixture.Slot);
        const uint actionId = CombatRoutineServiceFixture.ActualActionId;

        Assert.Equal(ErrorCode.ActionUnavailable, serviceHost.ValidateLive(gcdIntent, actionId, target));
        Assert.Equal(ErrorCode.None, serviceHost.ValidateLive(gcdIntent, actionId, target, allowOverwriteQueuedGcd: true));

        var customReq = new PendingPriorityRequest(
            new RequestId(1),
            default,
            1,
            1,
            new PriorityRequestTemplate("custom.hotkey", gcdIntent.ActionKey, ActionLane.Gcd, PriorityClass.Forced, 100, ActionTarget.CurrentTarget, WeaveTiming.Asap, 3_000, null, "custom.hotkey", PriorityInterruptionPolicy.Preempt),
            gcdIntent,
            new FrozenSubmission(ErrorCode.None, actionId, target),
            100,
            3_100)
        {
            IsCustomHotkey = true
        };
        Assert.Equal(ErrorCode.ActionUnavailable, serviceHost.ValidateCustomHotkeyCandidate(customReq, allowOverwriteQueuedGcd: false));
        Assert.Equal(ErrorCode.None, serviceHost.ValidateCustomHotkeyCandidate(customReq, allowOverwriteQueuedGcd: true));
        Assert.Contains(false, ignoreQueuedCalls);
        Assert.Contains(true, ignoreQueuedCalls);

        // 2) 调度器端到端路径：自动/起手 GCD 已排队（ActionQueued=true）时，
        //    ACR Forced Hotkey GCD 与 Custom Hotkey GCD 均以 allowOverwriteQueuedGcd=true 通过校验，不再误报 ValidationBlocked 丢弃。
        var gcd1Key = new ActionCatalogKey("action-10");
        var gcd2Key = new ActionCatalogKey("action-11");
        var gcd3Key = new ActionCatalogKey("action-12");
        var opener = OpenerProgram.Create(
            "overwrite-check",
            "opener.ow",
            combatOpening: new CombatOpeningModule([
                new OpeningStep("s1", OpenerActionRef.FromAction(gcd1Key), Target: OpenerTargetSpec.Self),
            ]),
            isDefault: true);
        var rotation = new ManualTestOpenerRotation(opener, [
            new(gcd1Key, ActionKind.Gcd, 10u, ActionTargetCompatibility.Self, false),
            new(gcd2Key, ActionKind.Gcd, 11u, ActionTargetCompatibility.Self, false),
            new(gcd3Key, ActionKind.Gcd, 12u, ActionTargetCompatibility.Self, false),
        ]);

        var clearQueueCount = 0;
        var schedActions = DispatchProxyStub.Create<IMemApiAction>((method, _) =>
        {
            if (method.Name == nameof(IMemApiAction.ClearActionQueue))
                clearQueueCount++;
            return DispatchProxyStub.Default(method.ReturnType);
        });
        var scheduler = new CombatScheduler(diagnosticsEnabled: false, actions: schedActions);
        scheduler.InstallPublication(rotation);
        var overwriteHost = new QueueAwareOverwriteHost();

        CombatFrame lastFrame = default;
        WithCombatFrame(frame =>
        {
            lastFrame = frame;
            scheduler.ExecuteFrame(frame, State(100, gcd: 400), overwriteHost, rotation, true, false);
        }, nowMs: 100);
        Assert.Equal(10u, Assert.Single(scheduler.Attempts).ActualId);
        overwriteHost.ActionQueued = true;

        // 2a) ACR Forced Hotkey GCD（InvocationKind.Hotkey）在 ActionQueued=true 下覆写排队 GCD。
        var acrHotkey = new PriorityRequestTemplate(
            "acr.hotkey.gcd11", gcd2Key, ActionLane.Gcd, PriorityClass.Forced, 100,
            ActionTarget.Self, WeaveTiming.Asap, 3_000, null, "acr.hotkey.gcd11", PriorityInterruptionPolicy.Preempt);
        Assert.Equal(PriorityRequestSubmitOutcome.Accepted,
            scheduler.SubmitPriorityRequest(acrHotkey, rotation.SessionKey, scheduler.Epoch,
                new(new(new("pkg"), new("rot")), InvocationKind.Hotkey, "acr.hotkey.gcd11"), lastFrame, overwriteHost, rotation).Outcome);
        WithCombatFrame(frame => scheduler.ExecuteFrame(frame, State(200, gcd: 300), overwriteHost, rotation, true, false), nowMs: 200);
        Assert.Equal(11u, scheduler.Attempts[^1].ActualId);
        Assert.Equal(1, clearQueueCount);
        Assert.True(overwriteHost.SawOverwriteValidateLive);

        // 2b) PriorityRequestQueue.Select 对 Custom Hotkey Forced GCD 透传 allowOverwriteQueuedGcd=true。
        var queue = new PriorityRequestQueue(16);
        var customEntry = new PendingPriorityRequest(
            new RequestId(2),
            rotation.SessionKey,
            scheduler.Epoch,
            1,
            new PriorityRequestTemplate("custom.gcd12", gcd3Key, ActionLane.Gcd, PriorityClass.Forced, 100, ActionTarget.Self, WeaveTiming.Asap, 3_000, null, "custom.gcd12", PriorityInterruptionPolicy.Preempt),
            new ActionIntent(gcd3Key, ActionKind.Gcd, ActionLane.Gcd, ActionTarget.Self, Source: "custom.gcd12"),
            new FrozenSubmission(ErrorCode.None, 12u, ResolvedActionTarget.ForObjectId(7)),
            200,
            3_200)
        {
            IsCustomHotkey = true
        };
        queue.Enqueue(customEntry);
        var closedGcdWindow = scheduler.CalculateWindow(State(250, gcd: 300)) with { CanSubmitGcd = false };
        var selectedCustom = queue.Select(PriorityClass.Forced, closedGcdWindow, customHotkeyHost: overwriteHost, nowMs: 250, canOverwriteQueuedGcd: true);
        Assert.NotNull(selectedCustom);
        Assert.Equal(12u, selectedCustom!.Frozen.ActualId);
        Assert.True(overwriteHost.SawOverwriteCustomHotkey);
    }

    [Fact]
    public void ItemActionEffectEchoAndConfirmItems_DedupHostPotionAndManualPotionWithoutDuplicates()
    {
        const uint potionBaseId = 44_157u;
        const uint potionHqId = potionBaseId + ItemIdResolver.HqOffset;
        const uint itemActionRowId = 846u;
        var potionKey = new ActionCatalogKey("job.potion");
        var catalog = new ActionCatalog([
            new ActionCatalogEntry(potionKey, ActionKind.Potion, potionBaseId, ActionTargetCompatibility.Self, false),
        ]);
        var resolver = new CanonicalActionKeyResolver();
        resolver.Install(catalog);

        // 1) 宿主提交药水（AwaitServer），Frame T 经 ConfirmItems 确认，Frame T+2 延迟抵达 ActionType.Item 回包（携带 ItemAction 行 ID 或 HQ ID）：
        //    必须被吸收，绝不误记为 HostManualExternal。
        var ledger = new AttemptLedger(16, 16, log: static _ => { });
        var externals = new List<(ActionCatalogKey Key, uint ActualId, ActionLane Lane)>();
        var hostAttempt = new ActionAttempt(
            new AttemptId(1, 1),
            ActorId: 7UL,
            ActionKey: potionKey,
            ActionKind: ActionKind.Potion,
            ActualId: potionHqId,
            Lane: ActionLane.Ogcd,
            TargetObjectId: 7UL,
            SubmittedAfterEventSequence: 0,
            DeadlineMs: 4_000,
            State: ActionAttemptState.Submitted,
            GcdCycle: 1,
            Source: "opener")
        {
            SubmittedAtMs = 1_000,
            ConfirmPolicy = ConfirmPolicy.AwaitServer,
            Origin = ExecutionOrigin.Routine
        };
        ledger.Add(hostAttempt);

        var baseFrame = new CombatFrame
        {
            Header = new CombatFrameHeader(1_050, 1u, 1UL),
            Player = new PlayerSnapshot(7UL, JobId.Bard, 100, default, 0f, 100u, 100u, null, null, InCombat: true),
            ActionStates = new[] { ItemState(potionKey, 0) with { CanonicalId = potionBaseId, ResolvedId = potionHqId } },
        };
        ledger.ConfirmItems(baseFrame, static (_, _, _) => { }, epoch: 1L, catalog: catalog, keyResolver: resolver,
            onExternalConfirmed: (key, id, lane, _, _, _) => externals.Add((key, id, lane)));

        var recastFrame = baseFrame with
        {
            Header = new CombatFrameHeader(1_100, 1u, 1UL),
            ActionStates = new[] { ItemState(potionKey, 270_000) with { CanonicalId = potionBaseId, ResolvedId = potionHqId } },
        };
        ledger.ConfirmItems(recastFrame, static (_, _, _) => { }, epoch: 1L, catalog: catalog, keyResolver: resolver,
            onExternalConfirmed: (key, id, lane, _, _, _) => externals.Add((key, id, lane)));
        Assert.Equal(ActionAttemptState.Confirmed, ledger.Attempts[0].State);
        Assert.Empty(externals);

        // Frame T+2 (t=1160)：服务端 ActionType.Item 回包抵达（ActionId 为 ItemAction 行 ID 846，带 Param2=ActionEffectItemMarker）。
        var echoBatch = new CombatEventBatch(
            1_100, 1_160, new EventLoss(EventLossKind.Complete, null),
            new[]
            {
                new CombatEvent(CombatEventKind.ActionEffect, 7UL, itemActionRowId, 1_150, 2, 10, 7UL)
                {
                    Param2 = IMemApiCombatEventCapture.ActionEffectItemMarker
                }
            });
        ledger.Correlate(in recastFrame, echoBatch, epoch: 1L, static (_, _, _) => { }, true, null, null, resolver,
            (key, id, lane, _, _, _) => externals.Add((key, id, lane)));
        Assert.Empty(externals);

        // 2) 玩家手动喝药：Frame T ConfirmItems 触发一次 HostManualExternal，Frame T+2 延迟抵达 ActionType.Item 回包在 1500ms 去重窗内被抑制（仅记 1 次）。
        var manualLedger = new AttemptLedger(16, 16, log: static _ => { });
        var manualExternals = new List<(ActionCatalogKey Key, uint ActualId, ActionLane Lane)>();
        var readyFrame = baseFrame with { Header = new CombatFrameHeader(2_000, 1u, 1UL) };
        manualLedger.ConfirmItems(readyFrame, static (_, _, _) => { }, epoch: 1L, catalog: catalog, keyResolver: resolver,
            onExternalConfirmed: (key, id, lane, _, _, _) => manualExternals.Add((key, id, lane)));
        var usedFrame = readyFrame with
        {
            Header = new CombatFrameHeader(2_100, 1u, 1UL),
            ActionStates = new[] { ItemState(potionKey, 270_000) with { CanonicalId = potionBaseId, ResolvedId = potionHqId } },
        };
        manualLedger.ConfirmItems(usedFrame, static (_, _, _) => { }, epoch: 1L, catalog: catalog, keyResolver: resolver,
            onExternalConfirmed: (key, id, lane, _, _, _) => manualExternals.Add((key, id, lane)));
        Assert.Single(manualExternals);
        Assert.Equal(potionKey, manualExternals[0].Key);

        var delayedManualEcho = new CombatEventBatch(
            2_100, 2_180, new EventLoss(EventLossKind.Complete, null),
            new[]
            {
                new CombatEvent(CombatEventKind.ActionEffect, 7UL, itemActionRowId, 2_170, 2, 20, 7UL)
                {
                    Param2 = IMemApiCombatEventCapture.ActionEffectItemMarker
                }
            });
        manualLedger.Correlate(in usedFrame, delayedManualEcho, epoch: 1L, static (_, _, _) => { }, true, null, null, resolver,
            (key, id, lane, _, _, _) => manualExternals.Add((key, id, lane)));
        Assert.Single(manualExternals);

        // 3) 反向顺序：玩家手动喝药的 ActionType.Item 回包先于 ConfirmItems 抵达（带 HQ 偏移 ID），
        //    Correlate 以 isItemOrPotion=true 正确归一到 potionKey，随后 ConfirmItems 复唱边沿在 1500ms 窗内不双记。
        var reverseLedger = new AttemptLedger(16, 16, log: static _ => { });
        var reverseExternals = new List<(ActionCatalogKey Key, uint ActualId, ActionLane Lane)>();
        var revReadyFrame = baseFrame with { Header = new CombatFrameHeader(5_000, 1u, 1UL) };
        reverseLedger.ConfirmItems(revReadyFrame, static (_, _, _) => { }, epoch: 1L, catalog: catalog, keyResolver: resolver,
            onExternalConfirmed: (key, id, lane, _, _, _) => reverseExternals.Add((key, id, lane)));
        var firstEffectBatch = new CombatEventBatch(
            5_000, 5_050, new EventLoss(EventLossKind.Complete, null),
            new[]
            {
                new CombatEvent(CombatEventKind.ActionEffect, 7UL, potionHqId, 5_040, 2, 30, 7UL)
                {
                    Param2 = IMemApiCombatEventCapture.ActionEffectItemMarker
                }
            });
        reverseLedger.Correlate(in revReadyFrame, firstEffectBatch, epoch: 1L, static (_, _, _) => { }, true, null, null, resolver,
            (key, id, lane, _, _, _) => reverseExternals.Add((key, id, lane)));
        Assert.Single(reverseExternals);
        Assert.Equal(potionKey, reverseExternals[0].Key);

        var revRecastFrame = revReadyFrame with
        {
            Header = new CombatFrameHeader(5_100, 1u, 1UL),
            ActionStates = new[] { ItemState(potionKey, 270_000) with { CanonicalId = potionBaseId, ResolvedId = potionHqId } },
        };
        reverseLedger.ConfirmItems(revRecastFrame, static (_, _, _) => { }, epoch: 1L, catalog: catalog, keyResolver: resolver,
            onExternalConfirmed: (key, id, lane, _, _, _) => reverseExternals.Add((key, id, lane)));
        Assert.Single(reverseExternals);
    }

    [Fact]
    public void ManualInterventionEngine_ResetsOnCombatEndAndRetainsLateRttConfirmedReceipts()
    {
        var gcdKey = new ActionCatalogKey("action-10");
        var opener = OpenerProgram.Create(
            "late-rtt", "opener.latertt",
            combatOpening: new CombatOpeningModule([
                new OpeningStep("s0", OpenerActionRef.FromAction(gcdKey), Target: OpenerTargetSpec.Self),
            ]),
            isDefault: true);
        var rotation = new ManualTestOpenerRotation(opener, [
            new(gcdKey, ActionKind.Gcd, 10u, ActionTargetCompatibility.Self, false),
        ]);
        var scheduler = new CombatScheduler();
        scheduler.InstallPublication(rotation);
        var host = new Host();

        // 1) Pull 1：记录手动 GCD 与手动断条，脱战（团灭/战斗结束）后自动清空，不残留到 Pull 2。
        CombatFrame pull1Frame = default;
        WithCombatFrame(frame =>
        {
            pull1Frame = frame;
            scheduler.ExecuteFrame(frame, State(100, gcd: 1_500), host, rotation, true, false);
        }, [new(CombatEventKind.ActionEffect, 7, 10u, 90, 1, 1)], nowMs: 100);
        scheduler.NotifyCastCancelled(CastCancelReason.Movement, 10u, 7UL, 150, in pull1Frame, rotation, deliver: true);
        Assert.Equal(10u, scheduler.ManualInterventionSnapshot.LastManualGcdActualId);
        Assert.Equal(150L, scheduler.ManualInterventionSnapshot.LastManualCastCancelledAtMs);

        // 战斗结束（InCombat: true -> false，无倒计时）。
        WithCombatFrame(frame => scheduler.ExecuteFrame(
            frame with { Encounter = new EncounterSnapshot { InCombat = false } },
            State(300, gcd: 0), host, rotation, true, false), nowMs: 300);
        Assert.Equal(0u, scheduler.ManualInterventionSnapshot.LastManualGcdActualId);
        Assert.Null(scheduler.ManualInterventionSnapshot.LastManualGcdAtMs);
        Assert.Null(scheduler.ManualInterventionSnapshot.LastManualCastCancelledAtMs);

        // 2) 晚到 RTT 确认（settledAtMs > attempt.DeadlineMs 但 state == Confirmed）：绝不丢弃已确认手动收据。
        var engine = new ManualInterventionEngine();
        var runtime = new OpenerRuntime();
        var lateAttempt = new ActionAttempt(
            new AttemptId(1, 5),
            ActorId: 7UL,
            ActionKey: gcdKey,
            ActionKind: ActionKind.Gcd,
            ActualId: 10u,
            Lane: ActionLane.Gcd,
            TargetObjectId: 7UL,
            SubmittedAfterEventSequence: 0,
            DeadlineMs: 2_000,
            State: ActionAttemptState.Confirmed,
            GcdCycle: 1,
            Source: ManualActionQueue.Source)
        {
            SubmittedAtMs = 1_000,
            ConfirmPolicy = ConfirmPolicy.AwaitServer,
            Origin = ExecutionOrigin.HostManual
        };
        engine.ObserveSubmitted(lateAttempt.Id, lateAttempt.Lane, runtime);
        engine.ObserveSettled(in lateAttempt, ActionAttemptState.Confirmed, settledAtMs: 2_150, runtime);

        Assert.Equal(10u, engine.Snapshot.LastManualGcdActualId);
        Assert.Equal(2_150L, engine.Snapshot.LastManualGcdAtMs);
    }

    [Fact]
    public void ObserveCastCancelledRecordsOnlyMovementAndManualCancellations()
    {
        var engine = new ManualInterventionEngine();

        engine.ObserveCastCancelled(CastCancelReason.MechanicForceCancelCast, 100u, 1_000L, null);
        Assert.Null(engine.Snapshot.LastManualCastCancelledAtMs);

        engine.ObserveCastCancelled(CastCancelReason.TargetDead, 100u, 1_100L, null);
        Assert.Null(engine.Snapshot.LastManualCastCancelledAtMs);

        engine.ObserveCastCancelled(CastCancelReason.Movement, 100u, 1_200L, null);
        Assert.Equal(1_200L, engine.Snapshot.LastManualCastCancelledAtMs);

        engine.ObserveCastCancelled(CastCancelReason.ManualOrOther, 100u, 1_500L, null);
        Assert.Equal(1_500L, engine.Snapshot.LastManualCastCancelledAtMs);
    }

    private sealed class StubManualHost : IManualActionExecutionHost
    {
        public ErrorCode Validation { get; set; }
        public ErrorCode ValidateManualAction(ActionIntent intent, uint actualId, ResolvedActionTarget target) => Validation;
    }

    private sealed class QueueAwareOverwriteHost : IActionExecutionHost
    {
        private readonly Host _inner = new();
        public bool ActionQueued { get; set; }
        public bool SawOverwriteValidateLive { get; private set; }
        public bool SawOverwriteCustomHotkey { get; private set; }

        public FrozenSubmission Freeze(ActionIntent intent, CombatFrame frame) => _inner.Freeze(intent, frame);

        public ErrorCode ValidateLive(ActionIntent intent, uint actualId, ResolvedActionTarget target)
            => ValidateLive(intent, actualId, target, allowOverwriteQueuedGcd: false);

        public ErrorCode ValidateLive(ActionIntent intent, uint actualId, ResolvedActionTarget target, bool allowOverwriteQueuedGcd)
        {
            if (allowOverwriteQueuedGcd)
                SawOverwriteValidateLive = true;
            return ActionQueued && intent.Kind == ActionKind.Gcd && !allowOverwriteQueuedGcd
                ? ErrorCode.ActionUnavailable
                : ErrorCode.None;
        }

        ErrorCode IActionExecutionHost.ValidateCustomHotkeyCandidate(PendingPriorityRequest candidate, bool allowOverwriteQueuedGcd)
        {
            if (allowOverwriteQueuedGcd)
                SawOverwriteCustomHotkey = true;
            return ActionQueued && candidate.Intent.Kind == ActionKind.Gcd && !allowOverwriteQueuedGcd
                ? ErrorCode.ActionUnavailable
                : ErrorCode.None;
        }

        public bool Request(ActionIntent intent, uint actualId, ResolvedActionTarget target) => _inner.Request(intent, actualId, target);
    }

    private sealed class ManualTestOpenerRotation(OpenerProgram opener, ActionCatalogEntry[] entries) : IRotationCallbackHost
    {
        public PackageSessionKey SessionKey { get; } = PackageSessionKey.Create("manual-opener");
        public string Name => "manual-opener";
        public string Author => "test";
        public IReadOnlyList<OpenerProgram> Openers => [opener];
        public ActionCatalog ActionCatalog { get; } = new(entries);
        public ResolverResult Resolve(ICombatFrame frame, string resolverKey, long epoch) => ResolverResult.NoDecision;
        public void Dispose() { }
    }
}
