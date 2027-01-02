using AEAssist4.CombatRoutine;
using AEAssist4.CombatRoutine.Contracts;
using Xunit;
using static AEAssist4.CombatRoutine.Tests.SchedulerScaffold;

namespace AEAssist4.CombatRoutine.Tests;

// 倒计时归零后的"开怪窗口"与 v4 CountdownClockTracker + OpenerRuntime 衔接回归测试。
public sealed class PullWindowTests
{
    [Fact]
    public void CountdownEndLetsTheResolverLaneOpenWithoutAnyOpenerProgram()
    {
        var scheduler = new CombatScheduler();
        var rotation = new TestRotation(Intent(10));
        var host = new Host();

        // 倒计时还有 13 秒：战斗外，resolver 不许出手。
        WithCountdownFrame(frame => scheduler.ExecuteFrame(frame, State(100), host, rotation, true, false), countdownMs: 13_000, nowMs: 100);
        Assert.Empty(scheduler.Attempts);

        // 归零那一帧：没有任何起手，resolver 必须出得了手——那就是开怪的那一发。
        WithCountdownFrame(frame => scheduler.ExecuteFrame(frame, State(1_000), host, rotation, true, false), countdownMs: 0, nowMs: 1_000);
        Assert.Single(scheduler.Attempts);
        Assert.True(scheduler.LastWindow.PullWindowOpen);
    }

    [Fact]
    public void CountdownNaturalZeroAcrossFrameDropOpensThePullWindow()
    {
        // 上一帧 350ms，过 400ms 掉帧后倒计时消失：墙钟投影 expectedRemaining = -50 <= 150ms -> NaturalZero，开怪窗开放。
        var scheduler = new CombatScheduler();
        var rotation = new TestRotation(Intent(10));
        var host = new Host();

        WithCountdownFrame(frame => scheduler.ExecuteFrame(frame, State(100), host, rotation, true, false), countdownMs: 350, nowMs: 100);
        Assert.Empty(scheduler.Attempts);

        WithCountdownFrame(frame => scheduler.ExecuteFrame(frame, State(500), host, rotation, true, false), countdownMs: null, nowMs: 500);
        Assert.True(scheduler.LastWindow.PullWindowOpen);
        Assert.Single(scheduler.Attempts);
    }

    [Fact]
    public void RestartingTheCountdownRevokesThePreviousPullWindow()
    {
        var scheduler = new CombatScheduler();
        var rotation = new GcdTestRotation(Intent(10, ActionLane.Gcd));
        var host = new Host();
        WithCountdownFrame(frame => scheduler.ExecuteFrame(frame, State(100, gcd: 1_500), host, rotation, true, false),
            countdownMs: 100, nowMs: 100);
        WithCountdownFrame(frame => scheduler.ExecuteFrame(frame, State(200, gcd: 1_400), host, rotation, true, false),
            countdownMs: null, nowMs: 200);
        Assert.True(scheduler.LastWindow.PullWindowOpen);
        Assert.Empty(scheduler.Attempts);

        WithCountdownFrame(frame => scheduler.ExecuteFrame(frame, State(500, gcd: 0), host, rotation, true, false),
            countdownMs: 15_000, nowMs: 500);
        Assert.False(scheduler.LastWindow.PullWindowOpen);
        Assert.Empty(scheduler.Attempts);
    }

    [Theory]
    [InlineData(8_000L, 100L)]
    [InlineData(800L, 16L)]
    [InlineData(1_400L, 100L)]
    public void ACancelledCountdownNeverOpensThePullWindow(long prevCountdownMs, long elapsedMs)
    {
        var scheduler = new CombatScheduler();
        var rotation = new TestRotation(Intent(10));
        var host = new Host();

        WithCountdownFrame(frame => scheduler.ExecuteFrame(frame, State(100), host, rotation, true, false), countdownMs: prevCountdownMs, nowMs: 100);
        WithCountdownFrame(frame => scheduler.ExecuteFrame(frame, State(100 + elapsedMs), host, rotation, true, false), countdownMs: null, nowMs: 100 + elapsedMs);
        Assert.False(scheduler.LastWindow.PullWindowOpen);
        Assert.Empty(scheduler.Attempts);
        WithCountdownFrame(frame => scheduler.ExecuteFrame(frame, State(100 + elapsedMs + 100), host, rotation, true, false), countdownMs: null, nowMs: 100 + elapsedMs + 100);
        Assert.Empty(scheduler.Attempts);
    }

    [Fact]
    public void TheWindowClosesOnItsOwnWhenCombatNeverStarts()
    {
        var scheduler = new CombatScheduler();
        var rotation = new TestRotation(Intent(10));
        var host = new Host();

        WithCountdownFrame(frame => scheduler.ExecuteFrame(frame, State(100), host, rotation, true, false), countdownMs: 0, nowMs: 100);
        Assert.Single(scheduler.Attempts);

        // 窗口是 3 秒：超过 3000ms 未进战自动关闭，回到战斗外不出手。
        WithCountdownFrame(frame => scheduler.ExecuteFrame(frame, State(3_200), host, rotation, true, false), countdownMs: null, nowMs: 3_200);
        Assert.False(scheduler.LastWindow.PullWindowOpen);
        Assert.Single(scheduler.Attempts);
    }

    [Fact]
    public void ActiveCastAtZeroStillProtectsPrecastingJob()
    {
        var scheduler = new CombatScheduler();
        var rotation = new ScriptedRotation([new("gcd", ResolverLane.Gcd)], [ResolverResult.Execute(Intent(10, ActionLane.Gcd))]);
        var host = new Host();

        WithCountdownFrame(frame => scheduler.ExecuteFrame(frame, State(200, gcd: 0, casting: true), host, rotation, true, false), countdownMs: 0, nowMs: 200);
        Assert.True(scheduler.LastWindow.PullWindowOpen);
        Assert.False(scheduler.LastWindow.CanSubmitGcd);
        Assert.False(scheduler.LastWindow.CanSubmitOgcd);
        Assert.Empty(scheduler.Attempts);
    }

    [Fact]
    public void PullWindowEntersCombatOpeningAndDoesNotRetriggerOnCombatStart()
    {
        var scheduler = new CombatScheduler();
        var opener = OpenerProgram.Create(
            "combat-opener",
            "opener.combat",
            combatOpening: new CombatOpeningModule([
                new OpeningStep("01.hit", OpenerActionRef.FromAction(new("action-10")), Target: OpenerTargetSpec.Self)
            ]), isDefault: true);
        var rotation = new OpenerProbeRotation(opener, Intent(11, ActionLane.Gcd));
        scheduler.InstallPublication(rotation);
        var host = new Host();

        // 500ms：无 Countdown 模块，CombatOpening 不提前激活。
        WithCountdownFrame(frame => scheduler.ExecuteFrame(frame, State(100, gcd: 0), host, rotation, true, false), countdownMs: 500, nowMs: 100);
        Assert.Equal(OpenerPhase.Inactive, scheduler.OpenerSnapshot.Phase);
        Assert.Empty(scheduler.Attempts);

        // 0ms：自然归零进入 PullWindowOpen，直接进入 CombatOpening 并提交第一步。
        WithCountdownFrame(frame => scheduler.ExecuteFrame(frame, State(600, gcd: 0), host, rotation, true, false), countdownMs: 0, nowMs: 600);
        Assert.Equal(OpenerPhase.CombatOpening, scheduler.OpenerSnapshot.Phase);
        var openerAttempt = Assert.Single(scheduler.Attempts);
        Assert.Equal(10u, openerAttempt.ActualId);

        // 确认起手步完成，随后真正进战（InCombat=true）：同场战斗去重阻止 CombatOpening 再次激活。
        WithFrame(frame => scheduler.ExecuteFrame(
            frame with { Encounter = frame.Encounter with { InCombat = true, CombatElapsedMs = 0, CountdownRemainingMs = null } },
            State(700, gcd: 0),
            host,
            rotation,
            true,
            false),
            [new(CombatEventKind.ActionEffect, 7, 10, 700, 1, 1)],
            nowMs: 700);
        Assert.Equal(OpenerPhase.Completed, scheduler.OpenerSnapshot.Phase);
    }

    [Fact]
    public void EarlyPullTransitionsCountdownOpenerDirectlyToCombatOpeningOrRotation()
    {
        var scheduler = new CombatScheduler();
        var opener = OpenerProgram.Create(
            "countdown-only",
            "opener.cd",
            countdown: new CountdownModule([
                new CountdownTrack("5s", 0, null, [
                    new CountdownStep("precast", OpenerActionRef.FromAction(new("action-10")), CountdownTriggerKind.FixedWindow, TriggerAtRemainingMs: 1_500, Target: OpenerTargetSpec.Self)
                ])
            ]), isDefault: true);
        using var rotation = new OpenerProbeRotation(opener, Intent(11, ActionLane.Gcd));
        scheduler.InstallPublication(rotation);
        var host = new Host();

        WithCountdownFrame(frame => scheduler.ExecuteFrame(frame, State(100, gcd: 0), host, rotation, true, false), 8_000, 100);
        Assert.Equal(OpenerPhase.Countdown, scheduler.OpenerSnapshot.Phase);

        // 提前抢开（剩余 7.9s 但已 InCombat=true）：立即结束倒计时，因为 N=0 无战斗起手步，直接 Completed 并交还常规 GCD 11。
        WithCountdownFrame(frame =>
        {
            var pulled = frame with { Encounter = frame.Encounter with { InCombat = true, CombatElapsedMs = 0 } };
            scheduler.ExecuteFrame(pulled, State(200, gcd: 0), host, rotation, true, false);
        }, 7_900, 200);

        Assert.Equal(OpenerPhase.Completed, scheduler.OpenerSnapshot.Phase);
        Assert.Equal(11u, Assert.Single(scheduler.Attempts).ActualId);
    }

    [Fact]
    public void CountdownVanishingAtNaturalZeroReleasesAtPullStep()
    {
        var scheduler = new CombatScheduler();
        var opener = OpenerProgram.Create(
            "at-pull",
            "opener.atpull",
            countdown: new CountdownModule([
                new CountdownTrack("5s", 0, null, [
                    new CountdownStep("pull", OpenerActionRef.FromAction(new("action-10")), CountdownTriggerKind.AtPull, TriggerAtRemainingMs: 100, Target: OpenerTargetSpec.Self)
                ])
            ]), isDefault: true);
        using var rotation = new OpenerProbeRotation(opener, Intent(11, ActionLane.Gcd));
        scheduler.InstallPublication(rotation);
        var host = new Host();

        WithCountdownFrame(frame => scheduler.ExecuteFrame(frame, State(100, gcd: 0), host, rotation, true, false), 400, 100);
        Assert.Empty(scheduler.Attempts);
        // 400ms 后消失：expectedRemaining = 0 <= 150ms -> NaturalZero -> 释放 AtPull 步。
        WithCountdownFrame(frame => scheduler.ExecuteFrame(frame, State(500, gcd: 0), host, rotation, true, false), null, 500);
        Assert.Equal(10u, Assert.Single(scheduler.Attempts).ActualId);
    }

    private sealed class GcdTestRotation(ActionIntent intent) : TestRotation(intent)
    {
        public override IReadOnlyList<ResolverRegistration> ResolverRegistrations => [new("gcd", ResolverLane.Gcd)];
    }

    private sealed class OpenerProbeRotation(OpenerProgram opener, ActionIntent fallbackGcdIntent) : TestRotation(fallbackGcdIntent)
    {
        public override IReadOnlyList<ResolverRegistration> ResolverRegistrations => [new("gcd", ResolverLane.Gcd)];
        public override IReadOnlyList<OpenerProgram> Openers => [opener];
        public override ActionCatalog ActionCatalog { get; } = new([
            new ActionCatalogEntry(new("action-10"), ActionKind.Gcd, 10, ActionTargetCompatibility.Self, false),
            new ActionCatalogEntry(new("action-11"), ActionKind.Gcd, 11, ActionTargetCompatibility.Self, false),
        ]);
    }
}
