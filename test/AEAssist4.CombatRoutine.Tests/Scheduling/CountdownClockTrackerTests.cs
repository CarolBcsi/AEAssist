using AEAssist4.CombatRoutine.Contracts;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

/// <summary>
/// 统一倒计时时钟追踪器（<see cref="CountdownClockTracker"/>）业务行为测试：
/// 覆盖无空帧重启（&gt;500ms）、跨掉帧墙钟投影自然归零（3000ms PullWindowOpen）、
/// -0.8s / -8s 取消不误开拉怪窗、提前抢开以及同 Update 幂等性。
/// </summary>
public sealed class CountdownClockTrackerTests
{
    [Fact]
    public void RestartJumpAbove500MsIncrementsGenerationAndRefreshesInitialMsWhileJitterDoesNot()
    {
        var tracker = new CountdownClockTracker();

        var f1 = Frame(1_000, countdownMs: 10_000);
        tracker.Observe(ref f1);
        Assert.Equal(CountdownLifecycleState.Active, f1.Encounter.CountdownState);
        Assert.Equal(1L, f1.Encounter.CountdownGeneration);
        Assert.Equal(10_000L, f1.Encounter.CountdownInitialMs);
        Assert.False(f1.Encounter.PullWindowOpen);

        // 正常递减至 8000ms，随后小幅抖动 +400ms（<= 500ms 阈值）：不得判定为重开。
        var f2 = Frame(3_000, countdownMs: 8_000);
        tracker.Observe(ref f2);
        var f3 = Frame(3_016, countdownMs: 8_400);
        tracker.Observe(ref f3);
        Assert.Equal(CountdownLifecycleState.Active, f3.Encounter.CountdownState);
        Assert.Equal(1L, f3.Encounter.CountdownGeneration);
        Assert.Equal(10_000L, f3.Encounter.CountdownInitialMs);

        // 无空帧重开：单帧上跳 > 500ms（8400 -> 15000）：判定 Restarted、代次递增、刷新初始时长。
        var f4 = Frame(3_032, countdownMs: 15_000);
        tracker.Observe(ref f4);
        Assert.Equal(CountdownLifecycleState.Restarted, f4.Encounter.CountdownState);
        Assert.Equal(2L, f4.Encounter.CountdownGeneration);
        Assert.Equal(15_000L, f4.Encounter.CountdownInitialMs);
        Assert.False(f4.Encounter.PullWindowOpen);
    }

    [Fact]
    public void WallClockNaturalZeroAcross400MsFrameHitchOpens3000MsPullWindow()
    {
        var tracker = new CountdownClockTracker();

        var f1 = Frame(10_000, countdownMs: 350);
        tracker.Observe(ref f1);
        Assert.Equal(CountdownLifecycleState.Active, f1.Encounter.CountdownState);
        Assert.False(f1.Encounter.PullWindowOpen);

        // 400ms 帧卡顿后倒计时消失：expectedRemaining = 350 - 400 = -50 <= 150 && prev 350 <= 1000 -> NaturalZero。
        var f2 = Frame(10_400, countdownMs: null);
        tracker.Observe(ref f2);
        Assert.Equal(CountdownLifecycleState.NaturalZero, f2.Encounter.CountdownState);
        Assert.True(f2.Encounter.PullWindowOpen);
        Assert.Equal(3_000L, tracker.RemainingPullWindowMs(10_400));

        // 2999ms 后窗口仍保持开放。
        var f3 = Frame(13_399, countdownMs: null);
        tracker.Observe(ref f3);
        Assert.Equal(CountdownLifecycleState.NaturalZero, f3.Encounter.CountdownState);
        Assert.True(f3.Encounter.PullWindowOpen);

        // 满 3000ms 未进战自动关闭窗口并回到 Inactive。
        var f4 = Frame(13_400, countdownMs: null);
        tracker.Observe(ref f4);
        Assert.Equal(CountdownLifecycleState.Inactive, f4.Encounter.CountdownState);
        Assert.False(f4.Encounter.PullWindowOpen);
        Assert.Null(f4.Encounter.CountdownInitialMs);
    }

    [Theory]
    [InlineData(800L, 16L)]
    [InlineData(8_000L, 100L)]
    public void CancelAtMinus08sOrMinus8sTransitionsToCancelledWithoutPullWindowOpen(long prevCountdownMs, long dtMs)
    {
        var tracker = new CountdownClockTracker();

        var f1 = Frame(5_000, countdownMs: prevCountdownMs);
        tracker.Observe(ref f1);
        Assert.Equal(CountdownLifecycleState.Active, f1.Encounter.CountdownState);

        var f2 = Frame(5_000 + dtMs, countdownMs: null);
        tracker.Observe(ref f2);
        Assert.Equal(CountdownLifecycleState.Cancelled, f2.Encounter.CountdownState);
        Assert.False(f2.Encounter.PullWindowOpen);
        Assert.Equal(0L, tracker.RemainingPullWindowMs(5_000 + dtMs));

        // 后续空帧保持关闭，绝不补开拉怪窗。
        var f3 = Frame(5_000 + dtMs + 100, countdownMs: null);
        tracker.Observe(ref f3);
        Assert.Equal(CountdownLifecycleState.Inactive, f3.Encounter.CountdownState);
        Assert.False(f3.Encounter.PullWindowOpen);
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void EarlyPullTransitionsToEarlyPulledWithoutPullWindow(bool playerInCombat, bool targetInCombat)
    {
        var tracker = new CountdownClockTracker();

        var f1 = Frame(1_000, countdownMs: 5_000);
        tracker.Observe(ref f1);
        Assert.Equal(CountdownLifecycleState.Active, f1.Encounter.CountdownState);

        // 倒计时剩余 3000ms 时提前开怪（玩家进战或当前目标进战）。
        var f2 = Frame(3_000, countdownMs: 3_000, inCombat: playerInCombat, targetInCombat: targetInCombat);
        tracker.Observe(ref f2);
        Assert.Equal(CountdownLifecycleState.EarlyPulled, f2.Encounter.CountdownState);
        Assert.False(f2.Encounter.PullWindowOpen);

        // 随后倒计时消失仍不打开 PullWindowOpen。
        var f3 = Frame(3_050, countdownMs: null, inCombat: true);
        tracker.Observe(ref f3);
        Assert.False(f3.Encounter.PullWindowOpen);
    }

    [Fact]
    public void DuplicateObserveWithinSameUpdateScopeIsIdempotentAndResetClearsState()
    {
        var tracker = new CountdownClockTracker();
        using (FrameworkUpdateScope.EnterPipeline())
        {
            var f1 = Frame(2_000, countdownMs: 15_000);
            tracker.Observe(ref f1);
            var f2 = Frame(2_000, countdownMs: 15_000);
            tracker.Observe(ref f2);

            Assert.Equal(1L, f1.Encounter.CountdownGeneration);
            Assert.Equal(1L, f2.Encounter.CountdownGeneration);
            Assert.Equal(CountdownLifecycleState.Active, f2.Encounter.CountdownState);
        }

        tracker.Reset();
        Assert.Equal(CountdownLifecycleState.Inactive, tracker.State);
        Assert.Null(tracker.InitialMs);
        Assert.False(tracker.IsPullWindowOpen(2_000));
    }

    private static CombatFrame Frame(long nowMs, long? countdownMs, bool inCombat = false, bool targetInCombat = false)
    {
        var entities = targetInCombat
            ? new[]
            {
                new EntitySnapshot(10UL, 100u, CombatEntityCategory.Hostile, default, 1f, 0f, null, false, null, null, true, true, false, true, 100, 100, 0, 0, null)
            }
            : Array.Empty<EntitySnapshot>();

        return new CombatFrame
        {
            Header = new CombatFrameHeader(nowMs, TerritoryId: 100u, RuntimeSessionId: 1UL),
            Player = new PlayerSnapshot(1UL, JobId.Bard, 100, default, 0f, 100u, 100u, 10_000u, 10_000u, InCombat: inCombat),
            CurrentTarget = targetInCombat ? new CurrentTargetSnapshot(10UL) : default,
            Entities = entities,
            Encounter = new EncounterSnapshot(
                InCombat: inCombat,
                CombatElapsedMs: inCombat ? 0L : null,
                CountdownRemainingMs: countdownMs,
                TerritoryId: 100u,
                ContentId: 1u,
                DutyState: DutyState.InProgress,
                WeatherId: 0,
                IsPvp: false,
                IsHighEndDuty: true,
                IsLevelSynced: false,
                SyncedLevel: null),
        };
    }
}
