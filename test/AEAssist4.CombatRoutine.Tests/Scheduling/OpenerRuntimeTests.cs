using System.Runtime.CompilerServices;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Config;
using Xunit;
using IMemApiAction = AEAssist4.Framework.MemApi.IMemApiAction;
using ManualActionPress = AEAssist4.Framework.MemApi.ManualActionPress;
using ResolvedActionTarget = AEAssist4.Framework.MemApi.ResolvedActionTarget;
using static AEAssist4.CombatRoutine.Tests.SchedulerScaffold;

namespace AEAssist4.CombatRoutine.Tests;

/// <summary>
/// 统一零分配起手引擎（<see cref="OpenerCoordinator"/> / <see cref="CompiledOpenerProgram"/> / <see cref="OpenerRuntime"/>）行为测试：
/// 覆盖来源优先级与子模块组合、多档倒计时 4 种触发器、进战起手与机制/候选举手/前瞻/真北/空闲位移/禁爆发豁免共存，
/// 以及 8 槽手动收据环前瞻、OverwriteQueuedGcd 竞争修复与默认 <see cref="ManualDeviationPolicy.HandBackToRotation"/> 偏离策略。
/// </summary>
public sealed class OpenerRuntimeTests
{
    private static readonly ActionCatalogKey Gcd1 = new("action-10");
    private static readonly ActionCatalogKey Gcd2 = new("action-11");
    private static readonly ActionCatalogKey Gcd3 = new("action-12");
    private static readonly ActionCatalogKey GcdAlt = new("action-13");
    private static readonly ActionCatalogKey Ogcd1 = new("action-20");
    private static readonly ActionCatalogKey Ogcd2 = new("action-21");
    private static readonly ActionCatalogKey Ogcd3 = new("action-22");
    private static readonly ActionCatalogKey PrepLong = new("action-30");
    private static readonly ActionCatalogKey PrepShort = new("action-31");
    private static readonly ActionCatalogKey Precast = new("action-32");
    private static readonly ActionCatalogKey AtPull = new("action-33");

    private static ActionCatalog FullCatalog() => new([
        new ActionCatalogEntry(Gcd1, ActionKind.Gcd, 10u, ActionTargetCompatibility.Self, false),
        new ActionCatalogEntry(Gcd2, ActionKind.Gcd, 11u, ActionTargetCompatibility.Self, false),
        new ActionCatalogEntry(Gcd3, ActionKind.Gcd, 12u, ActionTargetCompatibility.Self, false),
        new ActionCatalogEntry(GcdAlt, ActionKind.Gcd, 13u, ActionTargetCompatibility.Self, false),
        new ActionCatalogEntry(Ogcd1, ActionKind.Ogcd, 20u, ActionTargetCompatibility.Self, false) { StartsBurst = true },
        new ActionCatalogEntry(Ogcd2, ActionKind.Ogcd, 21u, ActionTargetCompatibility.Self, false),
        new ActionCatalogEntry(Ogcd3, ActionKind.Ogcd, 22u, ActionTargetCompatibility.Self, false),
        new ActionCatalogEntry(PrepLong, ActionKind.Ogcd, 30u, ActionTargetCompatibility.Self, false),
        new ActionCatalogEntry(PrepShort, ActionKind.Ogcd, 31u, ActionTargetCompatibility.Self, false),
        new ActionCatalogEntry(Precast, ActionKind.Gcd, 32u, ActionTargetCompatibility.Self, false),
        new ActionCatalogEntry(AtPull, ActionKind.Ogcd, 33u, ActionTargetCompatibility.Self, false),
    ]);

    [Fact]
    public void CoordinatorPrecedence_LevelSyncFiltering_IgnoreTimeline_AndSubmoduleComposition()
    {
        var catalog = FullCatalog();
        var lv100Preset = OpenerProgram.Create(
            "std-100", "opener.std100",
            countdown: new CountdownModule([
                new CountdownTrack("15s", 14_000, null, [
                    new CountdownStep("cd.prep", OpenerActionRef.FromAction(PrepLong), CountdownTriggerKind.FixedWindow, 15_000)
                ])
            ]),
            combatOpening: new CombatOpeningModule([
                new OpeningStep("op.1", OpenerActionRef.FromAction(Gcd1))
            ]),
            minLevel: 90, maxLevel: 100, isDefault: true);

        var lv70Preset = OpenerProgram.Create(
            "ult-70", "opener.ult70",
            combatOpening: new CombatOpeningModule([
                new OpeningStep("op.70", OpenerActionRef.FromAction(Gcd2))
            ]),
            minLevel: 70, maxLevel: 80);

        var coordinator = new OpenerCoordinator();
        coordinator.InstallPublication([lv100Preset, lv70Preset], catalog);

        // 1) 等级同步过滤：lv100 选 std-100，同步到 lv70 自动过滤掉 std-100 并落到 ult-70。
        var compiled100 = coordinator.ResolveForLevel(100);
        Assert.NotNull(compiled100);
        Assert.Equal(OpenerSourceKind.AcrPreset, compiled100!.Source);
        Assert.Equal("std-100", compiled100.OpenerId);

        var compiled70 = coordinator.ResolveForLevel(70);
        Assert.NotNull(compiled70);
        Assert.Equal("ult-70", compiled70!.OpenerId);

        // 2) Off 关闭起手。
        coordinator.SetSelectedPreset(OpenerSelectorSnapshot.OffPresetId);
        Assert.Null(coordinator.ResolveForLevel(100));
        coordinator.SetSelectedPreset(null);

        // 3) UserCustom 覆盖 AcrPreset。
        var userSpec = new TimelineOpenerOverrideSpec(
            TimelineOpenerOverrideMode.ReplaceAll,
            DisplayName: "MyCustom",
            CombatOpening: new TimelineCombatOpeningPartOverride(
                TimelineOpenerPartMode.Custom,
                CustomModule: new CombatOpeningModule([new OpeningStep("user.1", OpenerActionRef.FromAction(Gcd3))])));
        coordinator.SetUserCustomOpener("MyCustom", userSpec);
        var compiledUser = coordinator.ResolveForLevel(100);
        Assert.NotNull(compiledUser);
        Assert.Equal(OpenerSourceKind.UserCustom, compiledUser!.Source);
        Assert.Equal("user.1", compiledUser.OpeningSteps[0].StepId);

        // 4) Timeline override_parts 覆盖 UserCustom：只覆写 combatOpening，继承 countdown（先清空 userCustom 使底座带 countdown）。
        coordinator.SetUserCustomOpener(null, null);
        var timelineOverride = new TimelineOpenerOverrideSpec(
            TimelineOpenerOverrideMode.OverrideParts,
            DisplayName: "TL-Parts",
            Countdown: new TimelineCountdownPartOverride(TimelineOpenerPartMode.Inherit),
            CombatOpening: new TimelineCombatOpeningPartOverride(
                TimelineOpenerPartMode.Custom,
                CustomModule: new CombatOpeningModule([new OpeningStep("tl.1", OpenerActionRef.FromAction(GcdAlt))])));
        coordinator.InstallTimelineOpener(timelineOverride);
        var compiledTl = coordinator.ResolveForLevel(100);
        Assert.NotNull(compiledTl);
        Assert.Equal(OpenerSourceKind.Timeline, compiledTl!.Source);
        Assert.True(compiledTl.HasCountdown);
        Assert.Equal("cd.prep", compiledTl.CountdownTracks[0].Steps[0].StepId);
        Assert.Equal("tl.1", compiledTl.OpeningSteps[0].StepId);

        // 5) IgnoreTimelineOpener 跳过时间轴，回退到 ACR 预设。
        coordinator.SetIgnoreTimelineOpener(true);
        var ignoredTl = coordinator.ResolveForLevel(100);
        Assert.NotNull(ignoredTl);
        Assert.Equal(OpenerSourceKind.AcrPreset, ignoredTl!.Source);
        Assert.Equal("op.1", ignoredTl.OpeningSteps[0].StepId);

        // 6) Timeline SelectPreset / None 模式。
        coordinator.SetIgnoreTimelineOpener(false);
        coordinator.InstallTimelineOpener(new TimelineOpenerOverrideSpec(
            TimelineOpenerOverrideMode.SelectPreset,
            PresetId: "ult-70"));
        Assert.Equal("ult-70", coordinator.ResolveForLevel(70)!.OpenerId);

        coordinator.InstallTimelineOpener(new TimelineOpenerOverrideSpec(
            TimelineOpenerOverrideMode.None));
        Assert.Null(coordinator.ResolveForLevel(100));
    }

    [Fact]
    public void CountdownMultiTrackSelectionAndAllFourTriggerKindsWithExpireBelowRemainingMs()
    {
        var opener = OpenerProgram.Create(
            "multi-cd", "opener.multicd",
            countdown: new CountdownModule([
                new CountdownTrack("5s", 0, 9_999, [
                    new CountdownStep("skip.old", OpenerActionRef.FromAction(PrepLong), CountdownTriggerKind.FixedWindow,
                        TriggerAtRemainingMs: 15_000, ExpireBelowRemainingMs: 8_000, Target: OpenerTargetSpec.Self),
                    new CountdownStep("short.prep", OpenerActionRef.FromAction(PrepShort), CountdownTriggerKind.FixedWindow,
                        TriggerAtRemainingMs: 5_000, ExpireBelowRemainingMs: 1_000, Target: OpenerTargetSpec.Self),
                    new CountdownStep("after.prev", OpenerActionRef.FromAction(Ogcd2), CountdownTriggerKind.AfterPreviousStep,
                        TriggerAtRemainingMs: 300, Target: OpenerTargetSpec.Self),
                    new CountdownStep("dyn.precast", OpenerActionRef.FromAction(Precast), CountdownTriggerKind.DynamicPrecast,
                        TriggerAtRemainingMs: 100, SafetyMarginMs: 100, Target: OpenerTargetSpec.Self),
                    new CountdownStep("at.pull", OpenerActionRef.FromAction(AtPull), CountdownTriggerKind.AtPull,
                        TriggerAtRemainingMs: 100, Target: OpenerTargetSpec.Self),
                ]),
                new CountdownTrack("15s", 10_000, null, [
                    new CountdownStep("long.prep", OpenerActionRef.FromAction(PrepLong), CountdownTriggerKind.FixedWindow,
                        TriggerAtRemainingMs: 15_000, Target: OpenerTargetSpec.Self),
                ]),
            ]),
            isDefault: true);

        var actions = DispatchProxyStub.Create<IMemApiAction>((method, args) => method.Name switch
        {
            nameof(IMemApiAction.GetCastTimeMs) => (uint)args![0]! == 32u ? 2_000L : 0L,
            _ => DispatchProxyStub.Default(method.ReturnType),
        });
        var scheduler = new CombatScheduler(diagnosticsEnabled: false, actions: actions);
        var rotation = new OpenerTestRotation(opener, FullCatalog());
        scheduler.InstallPublication(rotation);
        var host = new Host();

        // /cd 5（5000ms）：Auto 选中 "5s" 轨道；skip.old（ExpireBelow=8000）直接跳过，命中 short.prep（31）。
        WithCountdownFrame(frame => scheduler.ExecuteFrame(frame, State(1_000, gcd: 0), host, rotation, true, false), countdownMs: 5_000, nowMs: 1_000);
        Assert.Equal("5s", scheduler.OpenerSnapshot.ActiveTrackId);
        Assert.Equal(31u, Assert.Single(scheduler.Attempts).ActualId);

        // 确认 short.prep 于 t=1100 -> AfterPreviousStep（MinDelayMs=300）：t=1300 未到等待，t=1400 到点提交 Ogcd2（21）。
        WithCountdownFrame(frame => scheduler.ExecuteFrame(frame, State(1_100, gcd: 0), host, rotation, true, false), countdownMs: 4_900, nowMs: 1_100);
        WithCountdownFrame(frame => scheduler.ExecuteFrame(frame, State(1_300, gcd: 0), host, rotation, true, false), countdownMs: 4_700, nowMs: 1_300);
        // 确认 31 后再走 200ms 不满足 300ms 延迟；确认 31 于 t=1100。
        var scheduler2 = new CombatScheduler(diagnosticsEnabled: false, actions: actions);
        scheduler2.InstallPublication(rotation);
        var host2 = new Host();
        WithCountdownFrame(frame => scheduler2.ExecuteFrame(frame, State(1_000, gcd: 0), host2, rotation, true, false), countdownMs: 5_000, nowMs: 1_000);
        Assert.Equal(31u, Assert.Single(scheduler2.Attempts).ActualId);
        // t=1100 确认 31，此时 _lastStepConfirmedAtMs = 1100。
        WithCountdownFrame(frame => scheduler2.ExecuteFrame(
            frame with { Events = new CombatEventBatch(1_000, 1_100, new(EventLossKind.Complete, null), new[] { new CombatEvent(CombatEventKind.ActionEffect, 7, 31, 1_100, 1, 1) }) },
            State(1_100, gcd: 0), host2, rotation, true, false), countdownMs: 4_900, nowMs: 1_100);
        // t=1300（距确认 200ms < 300ms）：不发。
        WithCountdownFrame(frame => scheduler2.ExecuteFrame(frame, State(1_300, gcd: 0), host2, rotation, true, false), countdownMs: 4_700, nowMs: 1_300);
        Assert.Single(scheduler2.Attempts);
        // t=1400（距确认 300ms >= 300ms）：发 Ogcd2（21）。
        WithCountdownFrame(frame => scheduler2.ExecuteFrame(frame, State(1_400, gcd: 0), host2, rotation, true, false), countdownMs: 4_600, nowMs: 1_400);
        Assert.Equal(21u, scheduler2.Attempts[^1].ActualId);

        // 确认 21 于 t=1500 -> 进入 DynamicPrecast（CastTime 2000 + Latency 80 + Safety 100 + ImpactOffset 100 = 2280ms）。
        WithCountdownFrame(frame => scheduler2.ExecuteFrame(
            frame with
            {
                Events = new CombatEventBatch(1_400, 1_500, new(EventLossKind.Complete, null), new[] { new CombatEvent(CombatEventKind.ActionEffect, 7, 21, 1_500, 1, 2) }),
                ActionStates = new[] { ItemState(Precast, 0) with { CanonicalId = 32, ResolvedId = 32, CastTimeMs = 2_000 } }
            },
            State(1_500, gcd: 0) with { LatencyMs = 80 }, host2, rotation, true, false), countdownMs: 2_500, nowMs: 1_500);
        Assert.Equal(2, scheduler2.Attempts.Count); // 2500 > 2280 尚未起读

        // 剩余 2250 <= 2280：精准触发 DynamicPrecast（32）！
        WithCountdownFrame(frame => scheduler2.ExecuteFrame(
            frame with { ActionStates = new[] { ItemState(Precast, 0) with { CanonicalId = 32, ResolvedId = 32, CastTimeMs = 2_000 } } },
            State(1_750, gcd: 0) with { LatencyMs = 80 }, host2, rotation, true, false), countdownMs: 2_250, nowMs: 1_750);
        Assert.Equal(32u, scheduler2.Attempts[^1].ActualId);

        // 确认 32，然后倒计时到 0（AtPull 触发 33）。
        WithCountdownFrame(frame => scheduler2.ExecuteFrame(
            frame with { Events = new CombatEventBatch(3_800, 3_950, new(EventLossKind.Complete, null), new[] { new CombatEvent(CombatEventKind.ActionEffect, 7, 32, 3_950, 1, 3) }) },
            State(3_950, gcd: 0), host2, rotation, true, false), countdownMs: 50, nowMs: 3_950);
        Assert.Equal(33u, scheduler2.Attempts[^1].ActualId);

        // 显式指定 Fixed15s 轨道：即使 /cd 5 也选中 15s 轨道；Off 模式跳过倒计时。
        var coord = new OpenerCoordinator();
        coord.InstallPublication([opener], FullCatalog());
        var compiled = coord.ResolveForLevel(100)!;
        Assert.Equal("15s", compiled.SelectCountdownTrack(OpenerCountdownMode.Fixed15s, null, 5_000)?.TrackId);
        Assert.Null(compiled.SelectCountdownTrack(OpenerCountdownMode.Off, null, 15_000));
    }

    [Fact]
    public void CombatOpening_SynthesizesOutlookCastPreview_YieldsOnMechanicsWithCap_AndBypassesTimelineBurstHold()
    {
        var opener = OpenerProgram.Create(
            "opening-mech", "opener.mech",
            combatOpening: new CombatOpeningModule([
                new OpeningStep("burst.ogcd", OpenerActionRef.FromAction(Ogcd1), Target: OpenerTargetSpec.Self,
                    Condition: OpenerCondition.BurstEnabled),
                new OpeningStep("cast.gcd", OpenerActionRef.FromAction(Precast), Target: OpenerTargetSpec.CurrentTarget,
                    MechanicsYield: MechanicsYieldPolicy.YieldToCandidateResolver),
            ], MaxMechanicsYieldMs: 300),
            isDefault: true);

        var rotation = new OpenerTestRotation(opener, FullCatalog(), fallbackGcd: Intent(13, ActionLane.Gcd));
        var scheduler = new CombatScheduler();
        scheduler.InstallPublication(rotation);
        var host = new Host();

        // 1) 0..5s 时间轴施加 BurstHeldByTimeline=true（frame.BurstDisabled=true 但用户开关仍开）：
        //    起手步骤仍必须豁免禁爆发锁并打出 Ogcd1（20）！
        //    注：OpenerCondition.BurstEnabled 检查 !frame.BurstDisabled，而调度器对 CombatOpening 步骤显式放行 BurstHeldByTimeline。
        var burstStepOpener = OpenerProgram.Create(
            "opening-burst-bypass", "opener.bypass",
            combatOpening: new CombatOpeningModule([
                new OpeningStep("burst.ogcd", OpenerActionRef.FromAction(Ogcd1), Target: OpenerTargetSpec.Self),
                new OpeningStep("cast.gcd", OpenerActionRef.FromAction(Precast), Target: OpenerTargetSpec.Self,
                    MechanicsYield: MechanicsYieldPolicy.YieldToCandidateResolver),
            ], MaxMechanicsYieldMs: 300),
            isDefault: true);
        var bypassRot = new OpenerTestRotation(burstStepOpener, FullCatalog(), fallbackGcd: Intent(13, ActionLane.Gcd));
        var sched = new CombatScheduler();
        sched.InstallPublication(bypassRot);

        WithCombatFrame(frame => sched.ExecuteFrame(
            frame with { BurstDisabled = true },
            State(100, gcd: 1_500) with { BurstHeldByTimeline = true },
            host, bypassRot, true, false), nowMs: 100);
        Assert.Equal(20u, Assert.Single(sched.Attempts).ActualId);

        // 确认 20，进入步骤 1（cast.gcd，2000ms 读条）。
        var castStates = new[]
        {
            ItemState(Precast, 0) with { CanonicalId = 32, ResolvedId = 32, CastTimeMs = 2_000 },
            ItemState(GcdAlt, 0) with { CanonicalId = 13, ResolvedId = 13, CastTimeMs = 0 },
        };

        // 2) 验证 TryBuildOutlookPreview 在读条起手步且 GCD 剩余 <= 500ms 时合成读条前瞻。
        var previewRuntime = new OpenerRuntime();
        var previewCoord = new OpenerCoordinator();
        previewCoord.InstallPublication([burstStepOpener], FullCatalog());
        var previewFrame = default(CombatFrame) with
        {
            Header = new(200, 100u, 1UL),
            Player = new(7UL, JobId.BlackMage, 100, default, 0f, 100u, 100u, 10_000u, 10_000u, InCombat: true),
            CurrentTarget = new(99UL),
            Encounter = new EncounterSnapshot { InCombat = true },
            ActionStates = castStates,
        };
        var openState = State(200, gcd: 200);
        previewRuntime.ObserveFrameLifecycle(in previewFrame, in openState, previewCoord);
        // 第 0 步是 Ogcd1，扫描窗口 i..i+2 找到第 1 步 Precast（GCD 2000ms）并合成前瞻！
        Assert.True(previewRuntime.TryBuildOutlookPreview(in previewFrame, in openState, out var preview));
        Assert.Equal(Precast, preview.ActionKey);
        Assert.Equal(2_000, preview.CastTimeMs);
        Assert.Equal(200, preview.StartOffsetMs);

        // 3) 机制 HoldCasts=true 阻断 cast.gcd -> 单帧让渡给常规 Resolver 打瞬发 GcdAlt（13），并置 IsYieldingForMechanics = true；
        //    超过 MaxMechanicsYieldMs (300ms) 上限后安全交还常规循环（HandedBack）。
        WithCombatFrame(frame => sched.ExecuteFrame(
            frame with { ActionStates = castStates },
            State(300, gcd: 0) with { HoldCasts = true },
            host, bypassRot, true, false),
            [new(CombatEventKind.ActionEffect, 7, 20, 290, 1, 1)], nowMs: 300);
        Assert.Equal(OpenerPhase.CombatOpening, sched.OpenerSnapshot.Phase);
        Assert.True(sched.OpenerSnapshot.IsYieldingForMechanics);
        Assert.True(bypassRot.ObservedYieldingForMechanics);
        Assert.Equal(13u, sched.Attempts[^1].ActualId);

        // 连续让渡累计 > 300ms（300 -> 500 -> 700，累计 16 + 200 + 200 = 416 > 300）-> 触发上限交还 HandedBack。
        WithCombatFrame(frame => sched.ExecuteFrame(
            frame with { ActionStates = castStates },
            State(500, gcd: 1_500) with { HoldCasts = true },
            host, bypassRot, true, false), nowMs: 500);
        WithCombatFrame(frame => sched.ExecuteFrame(
            frame with { ActionStates = castStates },
            State(700, gcd: 1_300) with { HoldCasts = true },
            host, bypassRot, true, false), nowMs: 700);
        Assert.Equal(OpenerPhase.HandedBack, sched.OpenerSnapshot.Phase);
    }

    [Fact]
    public void InterleaveResolver_RunsResolverUntilGcdAnchorIsReached()
    {
        var opener = OpenerProgram.Create(
            "sparse", "opener.sparse",
            combatOpening: new CombatOpeningModule([
                new OpeningStep("anchor1", OpenerActionRef.FromAction(Ogcd1), Target: OpenerTargetSpec.Self, GcdAnchor: 1)
            ], FallbackMode: OpeningFallbackMode.InterleaveResolver),
            isDefault: true);
        var rotation = new OpenerTestRotation(opener, FullCatalog(), fallbackGcd: Intent(10, ActionLane.Gcd));
        var scheduler = new CombatScheduler();
        scheduler.InstallPublication(rotation);
        var host = new Host();

        // GCD 0（GcdElapsedCount=0 < anchor 1）：稀疏交错让常规 Resolver 先打 GCD 10。
        WithCombatFrame(frame => scheduler.ExecuteFrame(frame, State(100, gcd: 0, cycle: 1), host, rotation, true, false), nowMs: 100);
        Assert.Equal(10u, Assert.Single(scheduler.Attempts).ActualId);
        Assert.Equal(OpenerPhase.CombatOpening, scheduler.OpenerSnapshot.Phase);

        // GCD 周期翻到 cycle=2（GcdElapsedCount=1 == anchor 1）：起手步骤立即切入打出 Ogcd1（20）！
        WithCombatFrame(frame => scheduler.ExecuteFrame(frame, State(200, gcd: 1_500, cycle: 2), host, rotation, true, false),
            [new(CombatEventKind.ActionEffect, 7, 10, 190, 1, 1)], nowMs: 200);
        Assert.Equal(20u, scheduler.Attempts[^1].ActualId);
    }

    [Fact]
    public void ManualInsertRecovery_ExactMatch_LookaheadPreWeave_UnrelatedOgcd_AndDeviationPolicies()
    {
        // A) 8 槽收据环跨步前瞻（Step N+1 提前双插 oGCD -> 置位 _satisfiedMask 到达自动跳过）+ 无关 oGCD 不中止 + 不匹配 GCD 默认 HandBackToRotation。
        var opener = OpenerProgram.Create(
            "manual-rec", "opener.rec",
            combatOpening: new CombatOpeningModule([
                new OpeningStep("s0.gcd1", OpenerActionRef.FromAction(Gcd1), Target: OpenerTargetSpec.Self),
                new OpeningStep("s1.ogcd1", OpenerActionRef.FromAction(Ogcd1), Target: OpenerTargetSpec.Self),
                new OpeningStep("s2.gcd2", OpenerActionRef.FromAction(Gcd2), Target: OpenerTargetSpec.Self),
                new OpeningStep("s3.gcd3", OpenerActionRef.FromAction(Gcd3), Target: OpenerTargetSpec.Self),
            ]),
            isDefault: true);

        var rotation = new OpenerTestRotation(opener, FullCatalog(), fallbackGcd: Intent(13, ActionLane.Gcd));
        var scheduler = new CombatScheduler();
        scheduler.InstallPublication(rotation);
        var host = new Host();

        // 帧 1：进战激活起手，GCD 未就绪等待 Step 0。
        WithCombatFrame(frame => scheduler.ExecuteFrame(frame, State(100, gcd: 1_500), host, rotation, true, false), nowMs: 100);
        Assert.Equal(OpenerPhase.CombatOpening, scheduler.OpenerSnapshot.Phase);
        Assert.Equal(0, scheduler.OpenerSnapshot.StepIndex);

        // 玩家在 Step 0 尚未打出时提前手动织入 Step 1 的 Ogcd1（20）+ 无关手动 oGCD（22）：
        // 两条未拦截原生 ActionEffect -> Step 1 记入 _satisfiedMask，无关 oGCD（22）不中止起手！
        WithCombatFrame(frame => scheduler.ExecuteFrame(frame, State(200, gcd: 1_400), host, rotation, true, false),
            [
                new(CombatEventKind.ActionEffect, 7, 20u, 180, 1, 1),
                new(CombatEventKind.ActionEffect, 7, 22u, 190, 1, 2),
            ], nowMs: 200);
        Assert.Equal(OpenerPhase.CombatOpening, scheduler.OpenerSnapshot.Phase);
        Assert.Equal(0, scheduler.OpenerSnapshot.StepIndex);

        // 玩家手动打出精确匹配 Step 0 的 Gcd1（10）：推进到 Step 1 -> 因 Step 1 已满足自动跳过 -> 直接落到 Step 2（Gcd2 = 11）！
        WithCombatFrame(frame => scheduler.ExecuteFrame(frame, State(400, gcd: 0, cycle: 2), host, rotation, true, false),
            [new(CombatEventKind.ActionEffect, 7, 10u, 390, 1, 3)], nowMs: 400);
        Assert.Equal(OpenerPhase.CombatOpening, scheduler.OpenerSnapshot.Phase);
        Assert.Equal(2, scheduler.OpenerSnapshot.StepIndex);
        Assert.Equal(11u, Assert.Single(scheduler.Attempts).ActualId);

        // 玩家随后手动打出不匹配 GCD（GcdAlt = 13）：默认策略 HandBackToRotation -> 当帧立刻交还常规循环！
        WithCombatFrame(frame => scheduler.ExecuteFrame(frame, State(600, gcd: 1_500, cycle: 3), host, rotation, true, false),
            [new(CombatEventKind.ActionEffect, 7, 13u, 590, 1, 4)], nowMs: 600);
        Assert.Equal(OpenerPhase.HandedBack, scheduler.OpenerSnapshot.Phase);

        // B) Opt-in ResyncToLaterStep：在 Step 0 手动打出 Step 2 的 Gcd2（11）-> 重同步跳到 Step 3！
        var resyncOpener = OpenerProgram.Create(
            "resync", "opener.resync",
            combatOpening: new CombatOpeningModule([
                new OpeningStep("s0", OpenerActionRef.FromAction(Gcd1), Target: OpenerTargetSpec.Self),
                new OpeningStep("s1", OpenerActionRef.FromAction(Ogcd1), Target: OpenerTargetSpec.Self),
                new OpeningStep("s2", OpenerActionRef.FromAction(Gcd2), Target: OpenerTargetSpec.Self),
                new OpeningStep("s3", OpenerActionRef.FromAction(Gcd3), Target: OpenerTargetSpec.Self),
            ], DefaultManualDeviation: ManualDeviationPolicy.ResyncToLaterStep),
            isDefault: true);
        var resyncRot = new OpenerTestRotation(resyncOpener, FullCatalog());
        var resyncSched = new CombatScheduler();
        resyncSched.InstallPublication(resyncRot);
        var resyncHost = new Host();
        WithCombatFrame(frame => resyncSched.ExecuteFrame(frame, State(100, gcd: 1_500), resyncHost, resyncRot, true, false), nowMs: 100);
        WithCombatFrame(frame => resyncSched.ExecuteFrame(frame, State(200, gcd: 1_400), resyncHost, resyncRot, true, false),
            [new(CombatEventKind.ActionEffect, 7, 11u, 190, 1, 1)], nowMs: 200);
        Assert.Equal(OpenerPhase.CombatOpening, resyncSched.OpenerSnapshot.Phase);
        Assert.Equal(3, resyncSched.OpenerSnapshot.StepIndex);

        // C) Opt-in PauseAndResume（MaxPauseInsertedGcds = 2）：容忍 2 个不匹配 GCD，第 3 个交还循环。
        var pauseOpener = OpenerProgram.Create(
            "pause-resume", "opener.pause",
            combatOpening: new CombatOpeningModule([
                new OpeningStep("s0", OpenerActionRef.FromAction(Gcd1), Target: OpenerTargetSpec.Self),
            ], DefaultManualDeviation: ManualDeviationPolicy.PauseAndResume, MaxPauseInsertedGcds: 2),
            isDefault: true);
        var pauseRot = new OpenerTestRotation(pauseOpener, FullCatalog());
        var pauseSched = new CombatScheduler();
        pauseSched.InstallPublication(pauseRot);
        var pauseHost = new Host();
        WithCombatFrame(frame => pauseSched.ExecuteFrame(frame, State(100, gcd: 1_500), pauseHost, pauseRot, true, false), nowMs: 100);
        WithCombatFrame(frame => pauseSched.ExecuteFrame(frame, State(200, gcd: 1_400), pauseHost, pauseRot, true, false),
            [new(CombatEventKind.ActionEffect, 7, 13u, 190, 1, 1)], nowMs: 200);
        Assert.Equal(OpenerPhase.CombatOpening, pauseSched.OpenerSnapshot.Phase);
        WithCombatFrame(frame => pauseSched.ExecuteFrame(frame, State(300, gcd: 1_300), pauseHost, pauseRot, true, false),
            [new(CombatEventKind.ActionEffect, 7, 13u, 290, 1, 2)], nowMs: 300);
        Assert.Equal(OpenerPhase.CombatOpening, pauseSched.OpenerSnapshot.Phase);
        WithCombatFrame(frame => pauseSched.ExecuteFrame(frame, State(400, gcd: 1_200), pauseHost, pauseRot, true, false),
            [new(CombatEventKind.ActionEffect, 7, 13u, 390, 1, 3)], nowMs: 400);
        Assert.Equal(OpenerPhase.HandedBack, pauseSched.OpenerSnapshot.Phase);
    }

    [Fact]
    public void OverwriteQueuedGcdRace_PreservesLastEvaluatedIntentSoExactOpenerGcdAdvances()
    {
        var opener = OpenerProgram.Create(
            "race", "opener.race",
            combatOpening: new CombatOpeningModule([
                new OpeningStep("s0", OpenerActionRef.FromAction(Gcd1), Target: OpenerTargetSpec.Self,
                    Hook: (in OpenerStepContext ctx) => ctx.Frame.Header.SampledAtMs <= 300
                        ? OpenerHookResult.Execute(Intent(10, ActionLane.Gcd))
                        : OpenerHookResult.Wait),
                new OpeningStep("s1", OpenerActionRef.FromAction(Gcd2), Target: OpenerTargetSpec.Self),
            ]),
            isDefault: true);

        var scheduler = new CombatScheduler();
        var harness = new HeadlessCombatHarness();
        harness.ConfigureActions([
            new ActionSamplerEntry(Gcd1, 10, (byte)ActionKind.Gcd, (byte)ActionTargetCompatibility.Self, false),
            new ActionSamplerEntry(Gcd2, 11, (byte)ActionKind.Gcd, (byte)ActionTargetCompatibility.Self, false),
        ]);
        var rotation = new OpenerTestRotation(opener, FullCatalog());
        scheduler.InstallPublication(rotation);
        var host = new ManualRaceHost();

        // t=200：起手排队 Step 0（Gcd1 = 10），缓存 _lastEvaluatedIntent。
        harness.NowMs = 200;
        harness.Publish(frame => scheduler.ExecuteFrame(frame, State(200, gcd: 400) with { ActorId = 1, ManualActionsEnabled = true }, host, rotation, true, false));
        Assert.Equal(10u, Assert.Single(scheduler.Attempts).ActualId);

        // t=400：手动热栏按下不同目标/同技能并确认 -> 即使 Hook 在 t=400 后返回 Wait，保留的 _lastEvaluatedIntent 仍匹配 10u 并推进至 Step 1！
        harness.NowMs = 400;
        harness.Events.Add(new CombatEvent(CombatEventKind.ActionEffect, 1, 10u, 390, 1, 1, 1));
        harness.Publish(frame => scheduler.ExecuteFrame(frame, State(400, gcd: 1_500, cycle: 2) with { ActorId = 1, ManualActionsEnabled = true }, host, rotation, true, false));
        Assert.Equal(OpenerPhase.CombatOpening, scheduler.OpenerSnapshot.Phase);
        Assert.Equal(1, scheduler.OpenerSnapshot.StepIndex);
    }

    [Fact]
    public void UnloadPublicationAndInstallTimelineOpenerNull_ReleasePinnedDelegateReferences()
    {
        var scheduler = new CombatScheduler();
        var host = new Host();

        // 1) ACR 卸载：UnloadPublication 清空 OpenerRuntime._program 与 OpenerCoordinator._compiled，释放捕获委托的引用。
        var acrWeakRef = RunAcrOpenerAndUnload(scheduler, host);
        ForceFullGc();
        Assert.Null(scheduler.OpenerSnapshot.ActiveOpenerId);
        Assert.Equal(OpenerSourceKind.None, scheduler.OpenerSnapshot.Source);
        Assert.False(acrWeakRef.IsAlive);

        // 2) 时间轴卸载：InstallTimelineOpener(null) 立即释放时间轴脚本委托，即使处于脱战也不钉住可回收 ALC。
        var timelineWeakRef = RunTimelineOpenerAndClear(scheduler, host);
        ForceFullGc();
        Assert.False(timelineWeakRef.IsAlive);

        // 3) 若正在执行 ACR 内置起手且勾选 IgnoreTimelineOpener，调用 InstallTimelineOpener(null) 不得打断活跃内置起手。
        var builtIn = OpenerProgram.Create(
            "keep-builtin", "opener.keep",
            combatOpening: new CombatOpeningModule([
                new OpeningStep("s0", OpenerActionRef.FromAction(Gcd1), Target: OpenerTargetSpec.Self),
                new OpeningStep("s1", OpenerActionRef.FromAction(Gcd2), Target: OpenerTargetSpec.Self),
            ]),
            isDefault: true);
        var rotation = new OpenerTestRotation(builtIn, FullCatalog());
        scheduler.InstallPublication(rotation);
        scheduler.SetIgnoreTimelineOpener(true);
        WithCombatFrame(frame => scheduler.ExecuteFrame(frame, State(100, gcd: 1_500), host, rotation, true, false), nowMs: 100);
        Assert.Equal(OpenerPhase.CombatOpening, scheduler.OpenerSnapshot.Phase);
        Assert.Equal(OpenerSourceKind.AcrPreset, scheduler.OpenerSnapshot.Source);

        scheduler.InstallTimelineOpener(null);
        Assert.Equal(OpenerPhase.CombatOpening, scheduler.OpenerSnapshot.Phase);
        Assert.Equal("keep-builtin", scheduler.OpenerSnapshot.ActiveOpenerId);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference RunAcrOpenerAndUnload(CombatScheduler scheduler, Host host)
    {
        var anchor = new object();
        var opener = OpenerProgram.Create(
            "alc-acr", "opener.alc",
            combatOpening: new CombatOpeningModule([
                new OpeningStep("s0", OpenerActionRef.FromAction(Gcd1), Target: OpenerTargetSpec.Self,
                    Hook: (in OpenerStepContext _) => anchor is not null ? OpenerHookResult.Wait : OpenerHookResult.Skip),
            ]),
            isDefault: true);
        var rotation = new OpenerTestRotation(opener, FullCatalog());
        scheduler.InstallPublication(rotation);
        WithCombatFrame(frame => scheduler.ExecuteFrame(frame, State(100, gcd: 1_500), host, rotation, true, false), nowMs: 100);
        Assert.Equal("alc-acr", scheduler.OpenerSnapshot.ActiveOpenerId);
        scheduler.UnloadPublication();
        return new WeakReference(anchor);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference RunTimelineOpenerAndClear(CombatScheduler scheduler, Host host)
    {
        var anchor = new object();
        var rotation = new OpenerTestRotation(
            OpenerProgram.Create("base-alc", "opener.base",
                combatOpening: new CombatOpeningModule([new OpeningStep("b0", OpenerActionRef.FromAction(Gcd1), Target: OpenerTargetSpec.Self)]),
                isDefault: true),
            FullCatalog());
        scheduler.InstallPublication(rotation);
        scheduler.InstallTimelineOpener(new TimelineOpenerOverrideSpec(
            TimelineOpenerOverrideMode.ReplaceAll,
            DisplayName: "tl-alc",
            CombatOpening: new TimelineCombatOpeningPartOverride(
                TimelineOpenerPartMode.Custom,
                CustomModule: new CombatOpeningModule([
                    new OpeningStep("tl0", OpenerActionRef.FromAction(Gcd2), Target: OpenerTargetSpec.Self,
                        Hook: (in OpenerStepContext _) => anchor is not null ? OpenerHookResult.Wait : OpenerHookResult.Skip),
                ]))));
        // 进入战斗再脱战：脱战后 _openerRuntime.IsActive == false，但卸载前 _program 仍指向旧时间轴程序。
        WithCombatFrame(frame => scheduler.ExecuteFrame(frame, State(100, gcd: 1_500), host, rotation, true, false), nowMs: 100);
        Assert.Equal(OpenerSourceKind.Timeline, scheduler.OpenerSnapshot.Source);
        WithCombatFrame(frame => scheduler.ExecuteFrame(
            frame with { Encounter = new EncounterSnapshot { InCombat = false } },
            State(200, gcd: 0), host, rotation, true, false), nowMs: 200);
        // 卸载时间轴：立即释放 _compiled 与 _openerRuntime._program。
        scheduler.InstallTimelineOpener(null);
        return new WeakReference(anchor);
    }

    private static void ForceFullGc()
    {
        for (var i = 0; i < 3; i++)
        {
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true, compacting: true);
            GC.WaitForPendingFinalizers();
        }
    }

    [Fact]
    public void InvokeCommandFailure_DoesNotStallOpener_SkipsPotionAndHandsBackOnRejectedCommand()
    {
        // A) 进战起手 host.potion 命令失败（缺药/冷却/关闭）：按 Potion 跳过推进到下一步，不卡死 35 秒。
        var potionThenGcd = OpenerProgram.Create(
            "cmd-potion-fail", "opener.potfail",
            combatOpening: new CombatOpeningModule([
                new OpeningStep("pot", OpenerActionRef.FromCommand(FrameworkHostCommands.Potion), Target: OpenerTargetSpec.Self),
                new OpeningStep("gcd1", OpenerActionRef.FromAction(Gcd1), Target: OpenerTargetSpec.Self),
            ]),
            isDefault: true);
        var rotA = new OpenerTestRotation(potionThenGcd, FullCatalog());
        var invokedA = new List<string>();
        var schedA = new CombatScheduler(new CombatRoutineSettings(), null, diagnosticsEnabled: false, invokeOpenerCommand: name =>
        {
            invokedA.Add(name);
            return false;
        });
        schedA.InstallPublication(rotA);
        var hostA = new Host();

        WithCombatFrame(frame => schedA.ExecuteFrame(frame, State(100, gcd: 0), hostA, rotA, true, false), nowMs: 100);
        Assert.Equal([FrameworkHostCommands.Potion], invokedA);
        Assert.Equal(OpenerPhase.CombatOpening, schedA.OpenerSnapshot.Phase);
        Assert.Equal(1, schedA.OpenerSnapshot.StepIndex);

        WithCombatFrame(frame => schedA.ExecuteFrame(frame, State(116, gcd: 0), hostA, rotA, true, false), nowMs: 116);
        Assert.Equal(10u, Assert.Single(schedA.Attempts).ActualId);

        // B) 非药水命名命令返回 false 且 FailurePolicy=HandBackToRotation：当帧立刻交还常规循环并由 Resolver 出手。
        var rejectedCmd = OpenerProgram.Create(
            "cmd-reject", "opener.cmdreject",
            combatOpening: new CombatOpeningModule([
                new OpeningStep("cmd", OpenerActionRef.FromCommand("custom.reject"), Target: OpenerTargetSpec.Self,
                    FailurePolicy: OpenerStepFailurePolicy.HandBackToRotation),
            ]),
            isDefault: true);
        var rotB = new OpenerTestRotation(rejectedCmd, FullCatalog(), fallbackGcd: Intent(13, ActionLane.Gcd));
        var schedB = new CombatScheduler(new CombatRoutineSettings(), null, diagnosticsEnabled: false, invokeOpenerCommand: static _ => false);
        schedB.InstallPublication(rotB);
        var hostB = new Host();

        WithCombatFrame(frame => schedB.ExecuteFrame(frame, State(100, gcd: 0), hostB, rotB, true, false), nowMs: 100);
        Assert.Equal(OpenerPhase.HandedBack, schedB.OpenerSnapshot.Phase);
        Assert.Equal(13u, Assert.Single(schedB.Attempts).ActualId);

        // C) 倒计时阶段 host.potion 失败：跳过药水不阻塞后续预读。
        var cdPotion = OpenerProgram.Create(
            "cd-pot-fail", "opener.cdpotfail",
            countdown: new CountdownModule([
                new CountdownTrack("5s", 0, null, [
                    new CountdownStep("pot", OpenerActionRef.FromCommand(FrameworkHostCommands.Potion), CountdownTriggerKind.FixedWindow, 5_000, Target: OpenerTargetSpec.Self),
                    new CountdownStep("prep", OpenerActionRef.FromAction(PrepShort), CountdownTriggerKind.FixedWindow, 5_000, Target: OpenerTargetSpec.Self),
                ])
            ]),
            isDefault: true);
        var rotC = new OpenerTestRotation(cdPotion, FullCatalog());
        var schedC = new CombatScheduler(new CombatRoutineSettings(), null, diagnosticsEnabled: false, invokeOpenerCommand: static _ => false);
        schedC.InstallPublication(rotC);
        var hostC = new Host();

        WithCountdownFrame(frame => schedC.ExecuteFrame(frame, State(100, gcd: 0), hostC, rotC, true, false), countdownMs: 3_000, nowMs: 100);
        Assert.Equal(1, schedC.OpenerSnapshot.StepIndex);
        WithCountdownFrame(frame => schedC.ExecuteFrame(frame, State(116, gcd: 0), hostC, rotC, true, false), countdownMs: 2_984, nowMs: 116);
        Assert.Equal(31u, Assert.Single(schedC.Attempts).ActualId);
    }

    [Fact]
    public void PauseStepWait_ChargesYieldBudgetAndYieldsToResolverWhenGcdOpen()
    {
        // oGCD 步骤默认 MechanicsYieldPolicy.PauseStepWait：被射程阻断时，
        // 1) GCD 未开放时等待；2) GCD 开放时单帧让渡给常规 Resolver 防卡 GCD；3) 累计超过 MaxMechanicsYieldMs 后交还常规循环。
        var opener = OpenerProgram.Create(
            "pause-wait-bound", "opener.pausewait",
            combatOpening: new CombatOpeningModule([
                new OpeningStep("blocked.ogcd", OpenerActionRef.FromAction(Ogcd1), Target: OpenerTargetSpec.CurrentTarget),
            ], MaxMechanicsYieldMs: 300),
            isDefault: true);
        var rotation = new OpenerTestRotation(opener, FullCatalog(), fallbackGcd: Intent(13, ActionLane.Gcd));
        var scheduler = new CombatScheduler();
        scheduler.InstallPublication(rotation);
        var host = new RangePreviewHost(blockedActionId: 20u);
        var actionStates = new[]
        {
            ItemState(Ogcd1, 0) with { CanonicalId = 20u, ResolvedId = 20u, TargetCompatibility = ActionTargetCompatibility.Hostile },
            ItemState(GcdAlt, 0) with { CanonicalId = 13u, ResolvedId = 13u, TargetCompatibility = ActionTargetCompatibility.Hostile },
        };
        var enemy = default(EntitySnapshot) with
        {
            ObjectId = 99UL,
            DataId = 2000u,
            Category = CombatEntityCategory.Hostile,
            IsMoving = false,
            IsTargetable = true,
            IsDead = false,
            IsHostile = true,
        };
        CombatFrame WithEnemy(CombatFrame f) => f with
        {
            CurrentTarget = new(99UL),
            Entities = new[] { enemy },
            EntityIndex = default,
            ActionStates = actionStates,
            ActionIndex = default,
        };

        // 帧 1（t=100，GCD 剩余 1500ms -> CanSubmitGcd=false）：保持 Wait，不提前抢打。
        WithCombatFrame(frame => scheduler.ExecuteFrame(WithEnemy(frame), State(100, gcd: 1_500), host, rotation, true, false), nowMs: 100);
        Assert.Equal(OpenerPhase.CombatOpening, scheduler.OpenerSnapshot.Phase);
        Assert.False(scheduler.OpenerSnapshot.IsYieldingForMechanics);
        Assert.Empty(scheduler.Attempts);

        // 帧 2（t=200，GCD 就绪 -> CanSubmitGcd=true）：立即让渡给常规 Resolver 打填充 GCD 13，不卡 GCD 运转！
        WithCombatFrame(frame => scheduler.ExecuteFrame(WithEnemy(frame), State(200, gcd: 0), host, rotation, true, false), nowMs: 200);
        Assert.Equal(OpenerPhase.CombatOpening, scheduler.OpenerSnapshot.Phase);
        Assert.True(scheduler.OpenerSnapshot.IsYieldingForMechanics);
        Assert.Equal(13u, Assert.Single(scheduler.Attempts).ActualId);

        // 帧 3（t=400）：累计让渡耗时 16 + 100 + 200 = 316 > MaxMechanicsYieldMs(300) -> 交还常规循环。
        WithCombatFrame(frame => scheduler.ExecuteFrame(WithEnemy(frame), State(400, gcd: 1_500), host, rotation, true, false), nowMs: 400);
        Assert.Equal(OpenerPhase.HandedBack, scheduler.OpenerSnapshot.Phase);
    }

    [Fact]
    public void OpenerActionRefPotion_WithoutCatalogPotionEntry_RoutesViaHostPotionCommand()
    {
        // 目录中不包含任何 ActionKind.Potion 条目：OpenerActionRef.Potion 必须路由到 InvokeCommand("host.potion")。
        var noPotionCatalog = new ActionCatalog([
            new ActionCatalogEntry(Gcd1, ActionKind.Gcd, 10u, ActionTargetCompatibility.Self, false),
            new ActionCatalogEntry(Precast, ActionKind.Gcd, 32u, ActionTargetCompatibility.Self, false),
        ]);
        var opener = OpenerProgram.Create(
            "pot-no-cat", "opener.potnocat",
            countdown: new CountdownModule([
                new CountdownTrack("5s", 0, null, [
                    new CountdownStep("cd.pot", OpenerActionRef.Potion(), CountdownTriggerKind.FixedWindow, 5_000, Target: OpenerTargetSpec.Self),
                ])
            ]),
            combatOpening: new CombatOpeningModule([
                new OpeningStep("op.pot", OpenerActionRef.Potion(), Target: OpenerTargetSpec.Self),
                new OpeningStep("op.gcd", OpenerActionRef.FromAction(Gcd1), Target: OpenerTargetSpec.Self),
            ]),
            isDefault: true);

        var invokedCommands = new List<string>();
        var rotation = new OpenerTestRotation(opener, noPotionCatalog);
        var scheduler = new CombatScheduler(new CombatRoutineSettings(), null, diagnosticsEnabled: false, invokeOpenerCommand: name =>
        {
            invokedCommands.Add(name);
            return true;
        });
        scheduler.InstallPublication(rotation);
        var host = new Host();

        // 倒计时阶段命中 host.potion。
        WithCountdownFrame(frame => scheduler.ExecuteFrame(frame, State(100, gcd: 0), host, rotation, true, false), countdownMs: 3_000, nowMs: 100);
        Assert.Equal([FrameworkHostCommands.Potion], invokedCommands);

        // 进战阶段命中 host.potion 并推进到下一步 Gcd1（10）。
        WithCombatFrame(frame => scheduler.ExecuteFrame(frame, State(200, gcd: 1_500), host, rotation, true, false), nowMs: 200);
        Assert.Equal([FrameworkHostCommands.Potion, FrameworkHostCommands.Potion], invokedCommands);
        Assert.Equal(1, scheduler.OpenerSnapshot.StepIndex);

        WithCombatFrame(frame => scheduler.ExecuteFrame(frame, State(300, gcd: 0), host, rotation, true, false), nowMs: 300);
        Assert.Equal(10u, Assert.Single(scheduler.Attempts).ActualId);
    }

    [Fact]
    public void OpenerHooks_NoCollisionAcrossTracksAndPhases_AndTimelineOverridePartsRoutesCorrectly()
    {
        var registry = new PackageInvocationRegistry();
        var session = PackageSessionKey.Create("hook-routing");
        registry.RegisterSession(session, static () => { });

        var hookLog = new List<string>();
        OpenerStepHook hook15s = (in OpenerStepContext _) => { hookLog.Add("acr:15s"); return OpenerHookResult.Execute(Intent(30, ActionLane.Ogcd)); };
        OpenerStepHook hook5s = (in OpenerStepContext _) => { hookLog.Add("acr:5s"); return OpenerHookResult.Execute(Intent(31, ActionLane.Ogcd)); };
        OpenerStepHook hookOpening = (in OpenerStepContext _) => { hookLog.Add("acr:opening"); return OpenerHookResult.Execute(Intent(10, ActionLane.Gcd)); };

        var acrOpener = OpenerProgram.Create(
            "std",
            "opener.std",
            countdown: new CountdownModule([
                new CountdownTrack("15s", 10_000, null, [
                    new CountdownStep("shared", OpenerActionRef.FromAction(PrepLong), CountdownTriggerKind.FixedWindow, 15_000, Target: OpenerTargetSpec.Self, Hook: hook15s),
                ]),
                new CountdownTrack("5s", 0, 9_999, [
                    new CountdownStep("shared", OpenerActionRef.FromAction(PrepShort), CountdownTriggerKind.FixedWindow, 5_000, Target: OpenerTargetSpec.Self, Hook: hook5s),
                ]),
            ]),
            combatOpening: new CombatOpeningModule([
                new OpeningStep("shared", OpenerActionRef.FromAction(Gcd1), Target: OpenerTargetSpec.Self, Hook: hookOpening),
            ]),
            isDefault: true);

        var metadata = new RotationMetadata(
            new RotationIdentity(new PackageId("test.hooks"), new RotationId("main")),
            "HookTest",
            "Tests",
            [JobId.Bard],
            1,
            100,
            "Combat",
            Openers: [acrOpener],
            ActionCatalog: FullCatalog())
        {
            ContractVersion = CombatRoutineContractVersion.Current
        };

        var callbacks = new PackageCallbackMap
        {
            Resolvers = new(StringComparer.Ordinal),
            Commands = new(StringComparer.Ordinal),
            OpenerHooks = new()
            {
                [("std", true, "15s", "shared")] = registry.Register(session, PackageCallbackKind.OpenerHook, hook15s),
                [("std", true, "5s", "shared")] = registry.Register(session, PackageCallbackKind.OpenerHook, hook5s),
                [("std", false, string.Empty, "shared")] = registry.Register(session, PackageCallbackKind.OpenerHook, hookOpening),
            }
        };
        var proxy = new PackageRotationProxy(registry, session, metadata, callbacks, new RotationFactStore([], new TimelineInterpreter()));
        var host = new Host();

        // 1) 同 stepId="shared" 在 15s 轨、5s 轨与进战起手间互不覆盖。
        var sched15 = new CombatScheduler();
        sched15.InstallPublication(proxy);
        WithCountdownFrame(frame => sched15.ExecuteFrame(frame, State(100, gcd: 0), host, proxy, true, false), countdownMs: 15_000, nowMs: 100);
        Assert.Equal(30u, Assert.Single(sched15.Attempts).ActualId);
        Assert.Equal("acr:15s", hookLog[^1]);

        var sched5 = new CombatScheduler();
        sched5.InstallPublication(proxy);
        WithCountdownFrame(frame => sched5.ExecuteFrame(frame, State(100, gcd: 0), host, proxy, true, false), countdownMs: 5_000, nowMs: 100);
        Assert.Equal(31u, Assert.Single(sched5.Attempts).ActualId);
        Assert.Equal("acr:5s", hookLog[^1]);

        var schedOp = new CombatScheduler();
        schedOp.InstallPublication(proxy);
        WithCombatFrame(frame => schedOp.ExecuteFrame(frame, State(100, gcd: 0), host, proxy, true, false), nowMs: 100);
        Assert.Equal(10u, Assert.Single(schedOp.Attempts).ActualId);
        Assert.Equal("acr:opening", hookLog[^1]);

        // 2) Timeline OverrideParts（无 DisplayName，继承 openerId="std"）用自定义钩子覆盖 CombatOpening 且同 stepId="shared"：
        //    必须调用时间轴钩子（13u），绝不串路由到 ACR 旧钩子（10u）。
        OpenerStepHook timelineHook = (in OpenerStepContext _) => { hookLog.Add("timeline:opening"); return OpenerHookResult.Execute(Intent(13, ActionLane.Gcd)); };
        var schedTl = new CombatScheduler();
        schedTl.InstallPublication(proxy);
        schedTl.InstallTimelineOpener(new TimelineOpenerOverrideSpec(
            TimelineOpenerOverrideMode.OverrideParts,
            DisplayName: null,
            Countdown: new TimelineCountdownPartOverride(TimelineOpenerPartMode.Inherit),
            CombatOpening: new TimelineCombatOpeningPartOverride(
                TimelineOpenerPartMode.Custom,
                CustomModule: new CombatOpeningModule([
                    new OpeningStep("shared", OpenerActionRef.FromAction(GcdAlt), Target: OpenerTargetSpec.Self, Hook: timelineHook),
                ]))));
        WithCombatFrame(frame => schedTl.ExecuteFrame(frame, State(100, gcd: 0), host, proxy, true, false), nowMs: 100);
        Assert.Equal(13u, Assert.Single(schedTl.Attempts).ActualId);
        Assert.Equal("timeline:opening", hookLog[^1]);

        // 3) Timeline OverrideParts 设置了 DisplayName="M1S-Fast" 同时继承 ACR Countdown：
        //    倒计时步骤仍保留 ACR 归属（SourceKind=AcrPreset, SourceOpenerId="std"），走 PackageInvocationRegistry 隔离边界。
        var schedNamed = new CombatScheduler();
        schedNamed.InstallPublication(proxy);
        schedNamed.InstallTimelineOpener(new TimelineOpenerOverrideSpec(
            TimelineOpenerOverrideMode.OverrideParts,
            DisplayName: "M1S-Fast",
            Countdown: new TimelineCountdownPartOverride(TimelineOpenerPartMode.Inherit),
            CombatOpening: new TimelineCombatOpeningPartOverride(TimelineOpenerPartMode.None)));
        // 关闭 session 后，若走注册表边界会返回 CompleteOpener（不执行 ACR 委托）；若漏掉注册表直接调 directHook 才会打出 31u。
        registry.Close(session);
        hookLog.Clear();
        WithCountdownFrame(frame => schedNamed.ExecuteFrame(frame, State(100, gcd: 0), host, proxy, true, false), countdownMs: 5_000, nowMs: 100);
        Assert.Empty(hookLog);
        Assert.Empty(schedNamed.Attempts);
    }

    [Fact]
    public void ProcessManualReceipts_ConsumesInChronologicalSequenceOrderDespiteSlotReuse()
    {
        var opener = OpenerProgram.Create(
            "seq-order", "opener.seq",
            combatOpening: new CombatOpeningModule([
                new OpeningStep("s0", OpenerActionRef.FromAction(Gcd1), Target: OpenerTargetSpec.Self),
                new OpeningStep("s1", OpenerActionRef.FromAction(Gcd2), Target: OpenerTargetSpec.Self),
                new OpeningStep("s2", OpenerActionRef.FromAction(Gcd3), Target: OpenerTargetSpec.Self),
            ], DefaultManualDeviation: ManualDeviationPolicy.HandBackToRotation),
            isDefault: true);

        var coord = new OpenerCoordinator();
        var catalog = FullCatalog();
        coord.InstallPublication([opener], catalog);
        var runtime = new OpenerRuntime();
        var rotation = new OpenerTestRotation(opener, catalog);

        var frame = default(CombatFrame) with
        {
            Header = new(1_000, 100u, 1UL),
            Player = new(7UL, JobId.Bard, 100, default, 0f, 100u, 100u, 10_000u, 10_000u, InCombat: true),
            Encounter = new EncounterSnapshot { InCombat = true },
            ExecutionWindow = default(ExecutionWindow) with { GcdDurationMs = 2_500 },
        };
        var state = State(1_000, gcd: 1_500);
        runtime.ObserveFrameLifecycle(in frame, in state, coord);
        Assert.Equal(OpenerPhase.CombatOpening, runtime.Phase);
        Assert.Equal(0, runtime.Snapshot.StepIndex);

        // 构造槽位复用乱序：
        // 1) 挂起尝试 P1 占用 slot 0；
        // 2) 较早确认收据 R1（Gcd1，Sequence=1）落入 slot 1；
        // 3) P1 取消释放 slot 0；
        // 4) 较晚确认收据 R2（Gcd2，Sequence=2）复用空出的 slot 0！
        // 若按槽位索引 0..7 扫描会先读到 R2（Gcd2）误判偏离交还；按单调 Sequence 消费则依次匹配 s0 -> s1 并推进至 s2。
        var cancelledAttempt = new ActionAttempt(
            new AttemptId(1, 1),
            ActorId: 7UL,
            ActionKey: GcdAlt,
            ActionKind: ActionKind.Gcd,
            ActualId: 13u,
            Lane: ActionLane.Gcd,
            TargetObjectId: 7UL,
            SubmittedAfterEventSequence: 0,
            DeadlineMs: 3_000,
            State: ActionAttemptState.Cancelled,
            GcdCycle: 1,
            Source: ManualActionQueue.Source)
        {
            SubmittedAtMs = 900,
            ConfirmPolicy = ConfirmPolicy.AwaitServer,
            Origin = ExecutionOrigin.HostManual
        };
        runtime.RecordSubmittedManualAttempt(cancelledAttempt.Id, ActionLane.Gcd);
        runtime.RecordConfirmedManualReceipt(Gcd1, 10u, 7UL, null, ActionLane.Gcd, 950L);
        runtime.ObserveManualAttemptSettled(in cancelledAttempt, ActionAttemptState.Cancelled, 960L);
        runtime.RecordConfirmedManualReceipt(Gcd2, 11u, 7UL, null, ActionLane.Gcd, 980L);

        runtime.ObserveManualReceipts(in frame, 2_500L, rotation);
        Assert.Equal(OpenerPhase.CombatOpening, runtime.Phase);
        Assert.Equal(2, runtime.Snapshot.StepIndex);
    }

    [Fact]
    public void CoordinatorGetSelectorSnapshot_CachesPresetOptionsByVersionAndLevel()
    {
        var preset = OpenerProgram.Create(
            "cache-100", "opener.cache",
            combatOpening: new CombatOpeningModule([new OpeningStep("s0", OpenerActionRef.FromAction(Gcd1))]),
            minLevel: 90, maxLevel: 100, isDefault: true);
        var coordinator = new OpenerCoordinator();
        coordinator.InstallPublication([preset], FullCatalog());

        var live = new OpenerRuntimeSnapshot(OpenerPhase.Inactive, OpenerSourceKind.None, null, null, 0, 0, false, null);
        var snap1 = coordinator.GetSelectorSnapshot(in live, 100);
        var snap2 = coordinator.GetSelectorSnapshot(in live, 100);
        Assert.True(ReferenceEquals(snap1.BuiltInPresets, snap2.BuiltInPresets));

        var snap70 = coordinator.GetSelectorSnapshot(in live, 70);
        Assert.False(ReferenceEquals(snap1.BuiltInPresets, snap70.BuiltInPresets));
        Assert.False(snap70.BuiltInPresets[0].IsAvailableForLevel);

        coordinator.SetSelectedPreset(OpenerSelectorSnapshot.OffPresetId);
        var snapAfterChange = coordinator.GetSelectorSnapshot(in live, 70);
        Assert.False(ReferenceEquals(snap70.BuiltInPresets, snapAfterChange.BuiltInPresets));
    }

    private sealed class OpenerTestRotation(OpenerProgram opener, ActionCatalog catalog, ActionIntent? fallbackGcd = null) : IRotationCallbackHost
    {
        public string Name => "opener-test";
        public string Author => "test";
        public IReadOnlyList<ResolverRegistration> ResolverRegistrations => fallbackGcd.HasValue ? [new("gcd", ResolverLane.Gcd)] : [];
        public IReadOnlyList<OpenerProgram> Openers => [opener];
        public ActionCatalog ActionCatalog => catalog;
        public bool ObservedYieldingForMechanics { get; private set; }
        public ResolverResult Resolve(ICombatFrame frame, string resolverKey, long epoch)
        {
            if (frame.Opener.IsYieldingForMechanics)
                ObservedYieldingForMechanics = true;
            return fallbackGcd is { } intent ? ResolverResult.Execute(intent) : ResolverResult.NoDecision;
        }
        public void Dispose() { }
    }

    private sealed class ManualRaceHost : IActionExecutionHost, IManualActionExecutionHost
    {
        private readonly Host _inner = new();
        public FrozenSubmission Freeze(ActionIntent intent, CombatFrame frame) => _inner.Freeze(intent, frame);
        public ErrorCode ValidateLive(ActionIntent intent, uint actualId, ResolvedActionTarget target) => ErrorCode.None;
        public ErrorCode ValidateManualAction(ActionIntent intent, uint actualId, ResolvedActionTarget target) => ErrorCode.None;
        public bool Request(ActionIntent intent, uint actualId, ResolvedActionTarget target) => _inner.Request(intent, actualId, target);
    }

    private sealed class RangePreviewHost(uint blockedActionId) : IActionExecutionHost
    {
        private readonly Host _inner = new();
        public FrozenSubmission Freeze(ActionIntent intent, CombatFrame frame) => _inner.Freeze(intent, frame);
        public ErrorCode ValidateLive(ActionIntent intent, uint actualId, ResolvedActionTarget target) => ErrorCode.None;
        public bool Request(ActionIntent intent, uint actualId, ResolvedActionTarget target) => _inner.Request(intent, actualId, target);
        public CandidateRangePreview PreviewCandidateRange(uint actualId, ResolvedActionTarget target)
            => actualId == blockedActionId ? CandidateRangePreview.OutOfRange : CandidateRangePreview.InRange;
    }
}
