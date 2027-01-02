using AEAssist4.CombatRoutine.Contracts;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

// 调度链时间统一使用插件级单调帧时钟，禁止混用系统开机时钟（如 `Environment.TickCount64` / `Stopwatch.GetTimestamp()`）。
public sealed class SchedulingClockTests
{
    [Fact]
    public void OpenerStepTimeoutStaysOnTheFrameClockAcrossPauseAndResume()
    {
        var harness = new HeadlessCombatHarness();
        var scheduler = new CombatScheduler(false);
        var opener = OpenerProgram.Create(
            "waiting",
            "opener.wait",
            combatOpening: new CombatOpeningModule([
                new OpeningStep("wait", OpenerActionRef.FromAction(new("action-10")), Target: OpenerTargetSpec.Self,
                    StepTimeoutMs: 1_000, FailurePolicy: OpenerStepFailurePolicy.HandBackToRotation,
                    Hook: (in OpenerStepContext _) => OpenerHookResult.Wait)
            ]),
            isDefault: true);
        var rotation = new WaitingOpenerRotation(opener);
        scheduler.InstallPublication(rotation);

        var host = new HarnessExecutionHost();
        for (var index = 0; index < 5; index++)
        {
            harness.NowMs += 50;
            harness.Publish(frame => scheduler.ExecuteFrame(frame, harness.OpenState(), host, rotation, true, false));
        }
        Assert.Equal(OpenerPhase.CombatOpening, scheduler.OpenerSnapshot.Phase);

        // 暂停 5000ms 再恢复：暂停期间不得累加步骤超时，恢复后仍保持 CombatOpening。
        scheduler.SetPaused(true, scheduler.LastFrame.Header.SampledAtMs);
        harness.NowMs += 5_000;
        harness.Publish(frame => scheduler.ExecuteFrame(frame, harness.OpenState(), host, rotation, true, true));
        scheduler.SetPaused(false, scheduler.LastFrame.Header.SampledAtMs);
        harness.Publish(frame => scheduler.ExecuteFrame(frame, harness.OpenState(), host, rotation, true, false));
        Assert.Equal(OpenerPhase.CombatOpening, scheduler.OpenerSnapshot.Phase);
    }

    [Fact]
    public void FrameTimestampsStartNearZeroInsteadOfSystemUptime()
    {
        var harness = new HeadlessCombatHarness();
        harness.NowMs = 1_234;
        harness.Publish(frame => Assert.Equal(1_234, frame.Header.SampledAtMs));
    }

    private sealed class WaitingOpenerRotation(OpenerProgram opener) : IRotationCallbackHost
    {
        public string Name => "clock-test";
        public string Author => "test";
        public IReadOnlyList<OpenerProgram> Openers => [opener];
        public ActionCatalog ActionCatalog { get; } = new([
            new ActionCatalogEntry(new("action-10"), ActionKind.Ogcd, 10, ActionTargetCompatibility.Self, false)
        ]);
        public ResolverResult Resolve(ICombatFrame frame, string resolverKey, long epoch) => ResolverResult.NoDecision;
        public void Dispose() { }
    }
}
