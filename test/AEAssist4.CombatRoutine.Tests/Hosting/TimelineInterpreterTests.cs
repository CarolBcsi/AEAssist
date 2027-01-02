using System.Text.Json;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Scripting;
using Xunit;
using static AEAssist4.CombatRoutine.Tests.SchedulerScaffold;

namespace AEAssist4.CombatRoutine.Tests;

/// <summary>
/// 时间轴 v5 契约与运行时行为测试：
/// 覆盖 <c>PullWindowOpen</c> 保持 Countdown → PullWindow → InCombat 连续生命周期（不重置 OnPullInit/黑板）、
/// <c>.job.json</c> schema v5 <c>"opener"</c> 校验与解析、<c>ITimelineJobPlan.Opener(...)</c> 静态提取（shape-v7）与
/// <c>TLPL020</c> 冲突诊断，以及进战起手期间早期时间轴减伤 <c>Preempt</c> 非破坏性共存。
/// </summary>
public sealed class TimelineInterpreterTests
{
    [Fact]
    public void PullWindowOpenKeepsCountdownToCombatContinuousWithoutResettingOnPullInitOrBlackboard()
    {
        const string pullInitScript = """
            using AEAssist4.CombatRoutine.Contracts;

            namespace TestPullWindowScripts;

            public sealed class PullInitScript : ITimelineJobScript
            {
                public void Configure(ITimelineJobPlan plan)
                {
                    plan.Phases("p1");
                    plan.OnPullInit().UseCommand("init.cmd");
                }
            }
            """;

        var schedule = new TimelineSchedule(
            60_000, [], [], [], [], [],
            new TimelinePhaseGraph("p1", [new TimelinePhase("p1", "P1", null, [], [], [], [])]));

        using var temp = new TemporaryDirectory();
        var scriptPath = Path.Combine(temp.Path, "PullInitScript.cs");
        File.WriteAllText(scriptPath, pullInitScript);
        var compile = TimelineScriptCompiler.CompileOrLoadFromCache(
            [new TimelineScriptSource("PullInitScript.cs", scriptPath, pullInitScript)],
            Path.Combine(temp.Path, ".cache"),
            cancellationToken: TestContext.Current.CancellationToken);
        Assert.True(compile.Success, string.Join("; ", compile.Diagnostics.Select(d => d.Message)));
        using var compiled = compile.Compiled!;
        var extraction = TimelineScriptPlanExtractor.Extract(compiled, schedule);
        Assert.True(extraction.Success, string.Join("; ", extraction.Diagnostics.Select(d => d.Message)));

        var session = PackageSessionKey.Create("tl-pullwindow");
        var publication = new TimelinePublication(session, schedule, null, extraction.Plan!, compiled);
        var interpreter = new TimelineInterpreter();
        Assert.Equal(TimelineRejectionReason.None, interpreter.Publish(publication, session));
        using var scriptHost = new TimelineScriptHost(
            compiled,
            extraction.Plan!,
            schedule,
            new HashSet<string>(StringComparer.Ordinal),
            new HashSet<string>(StringComparer.Ordinal) { "init.cmd" },
            new HashSet<string>(StringComparer.Ordinal));
        var clock = new CountdownClockTracker();
        var pullInitCount = 0;

        // 1) 倒计时 -5s：激活并触发一次 OnPullInit，向黑板写入状态。
        var f1 = MakeFrame(1_000, inCombat: false, countdownMs: 5_000);
        clock.Observe(ref f1);
        interpreter.Tick(in f1, null, scriptHost);
        pullInitCount += CountNamedCommands(interpreter, "init.cmd");
        Assert.Equal(1, pullInitCount);
        interpreter.Blackboard.SetFlag("opener.init.done", true);
        var genDuringCountdown = interpreter.RunGeneration;

        // 2) 倒计时 -200ms -> 250ms 后消失（自然归零 -> PullWindowOpen = true，尚未 InCombat）：
        //    绝对不得触发 ResetRun("out_of_combat")！RunGeneration 与黑板保持连续，不重复跑 OnPullInit。
        var f2 = MakeFrame(5_800, inCombat: false, countdownMs: 200);
        clock.Observe(ref f2);
        interpreter.Tick(in f2, null, scriptHost);
        _ = interpreter.DrainDispatched();

        var f3 = MakeFrame(6_050, inCombat: false, countdownMs: null);
        clock.Observe(ref f3);
        Assert.True(f3.Encounter.PullWindowOpen);
        interpreter.Tick(in f3, null, scriptHost);
        pullInitCount += CountNamedCommands(interpreter, "init.cmd");
        Assert.Equal(genDuringCountdown, interpreter.RunGeneration);
        Assert.True(interpreter.BlackboardReadView.GetFlag("opener.init.done"));
        Assert.Equal(1, pullInitCount);

        // 3) 400ms 后真正进战（InCombat = true）：仍保持同一 RunGeneration 与黑板，OnPullInit 仅触发一次。
        var f4 = MakeFrame(6_450, inCombat: true, countdownMs: null);
        clock.Observe(ref f4);
        interpreter.Tick(in f4, null, scriptHost);
        pullInitCount += CountNamedCommands(interpreter, "init.cmd");
        Assert.Equal(genDuringCountdown, interpreter.RunGeneration);
        Assert.True(interpreter.BlackboardReadView.GetFlag("opener.init.done"));
        Assert.Equal(1, pullInitCount);
    }

    [Fact]
    public void JobJsonSchemaV5ValidatorAcceptsOpenerWithoutScriptsAndRejectsLegacyV4JobDoc()
    {
        const string validV5JobJson = """
            {
              "schemaVersion": 5,
              "kind": "job",
              "id": "test-job-v5",
              "title": "Test Job V5",
              "acrId": "AEAssist.ACR.BardAI::ai.bard",
              "encounterId": "test-enc",
              "encounterHash": "0123456789abcdef",
              "opener": {
                "mode": "replace_all",
                "combatOpening": {
                  "mode": "custom",
                  "defaultManualDeviation": "hand_back_to_rotation",
                  "steps": [
                    { "stepId": "s1", "action": "brd.burst_shot" }
                  ]
                }
              }
            }
            """;

        TimelineDocumentValidator.Validate(validV5JobJson, "test.job.json", requireAcrId: true);
        Assert.Equal(5, TimelineDocumentValidator.SupportedJobSchemaVersion);
        Assert.Equal(4, TimelineDocumentValidator.SupportedEncounterSchemaVersion);

        using var doc = JsonDocument.Parse(validV5JobJson);
        var spec = TimelineOpenerSpecReader.Read(doc.RootElement.GetProperty("opener"), "test.job.json");
        Assert.Equal(TimelineOpenerOverrideMode.ReplaceAll, spec.Mode);
        Assert.NotNull(spec.CombatOpening?.CustomModule);
        Assert.Equal(ManualDeviationPolicy.HandBackToRotation, spec.CombatOpening!.CustomModule!.DefaultManualDeviation);
        Assert.Single(spec.CombatOpening.CustomModule.Steps);

        // 旧 v4 .job.json 必须被拒绝。
        var legacyV4 = validV5JobJson.Replace("\"schemaVersion\": 5", "\"schemaVersion\": 4", StringComparison.Ordinal);
        Assert.Throws<FormatException>(() => TimelineDocumentValidator.Validate(legacyV4, "legacy.job.json", requireAcrId: true));
    }

    [Fact]
    public void ScriptPlanExtractorExtractsOpenerAndDetectsTLPL020ConflictWithJobJson()
    {
        const string scriptSource = """
            using AEAssist4.CombatRoutine.Contracts;

            namespace TestTimelineScripts;

            public sealed class OpenerScript : ITimelineJobScript
            {
                public void Configure(ITimelineJobPlan plan)
                {
                    plan.Phases("p1");
                    plan.Opener(ConfigureOpener);
                }

                private static void ConfigureOpener(ITimelineOpenerBuilder opener)
                {
                    opener.CombatOpening(ConfigureOpening);
                }

                private static void ConfigureOpening(ITimelineCombatOpeningBuilder opening)
                {
                    opening.Step(new OpeningStep("s1", OpenerActionRef.FromAction(new ActionCatalogKey("action-10"))));
                }
            }
            """;

        using var temp = new TemporaryDirectory();
        var scriptPath = Path.Combine(temp.Path, "OpenerScript.cs");
        File.WriteAllText(scriptPath, scriptSource);
        var compile = TimelineScriptCompiler.CompileOrLoadFromCache(
            [new TimelineScriptSource("OpenerScript.cs", scriptPath, scriptSource)],
            Path.Combine(temp.Path, ".cache"),
            cancellationToken: TestContext.Current.CancellationToken);
        Assert.True(compile.Success, string.Join("; ", compile.Diagnostics.Select(d => d.Message)));
        Assert.NotNull(compile.Compiled);

        // 1) 纯脚本提取：OpenerOverride 包含 CombatOpening。
        var pureExtract = TimelineScriptPlanExtractor.Extract(compile.Compiled!);
        Assert.True(pureExtract.Success, string.Join("; ", pureExtract.Diagnostics.Select(d => d.Message)));
        Assert.NotNull(pureExtract.Plan?.OpenerOverride?.CombatOpening?.CustomModule);
        Assert.Equal("s1", pureExtract.Plan!.OpenerOverride!.CombatOpening!.CustomModule!.Steps[0].StepId);

        // 2) .job.json 只覆写 Countdown、脚本只覆写 CombatOpening -> 无冲突成功合并！
        var jsonCountdownOnly = new TimelineOpenerOverrideSpec(
            TimelineOpenerOverrideMode.OverrideParts,
            Countdown: new TimelineCountdownPartOverride(
                TimelineOpenerPartMode.Custom,
                CustomModule: new CountdownModule([
                    new CountdownTrack("5s", 0, null, [
                        new CountdownStep("cd1", OpenerActionRef.FromAction(new("action-30")), CountdownTriggerKind.FixedWindow, 2_000)
                    ])
                ])));
        var mergedOk = TimelineScriptPlanExtractor.Extract(compile.Compiled!, null, jsonCountdownOnly, "test.job.json");
        Assert.True(mergedOk.Success, string.Join("; ", mergedOk.Diagnostics.Select(d => d.Message)));
        Assert.NotNull(mergedOk.Plan?.OpenerOverride?.Countdown?.CustomModule);
        Assert.NotNull(mergedOk.Plan?.OpenerOverride?.CombatOpening?.CustomModule);

        // 3) .job.json 与脚本同时自定义 CombatOpening -> 报 TLPL020 冲突诊断！
        var jsonConflict = new TimelineOpenerOverrideSpec(
            TimelineOpenerOverrideMode.OverrideParts,
            CombatOpening: new TimelineCombatOpeningPartOverride(
                TimelineOpenerPartMode.Custom,
                CustomModule: new CombatOpeningModule([
                    new OpeningStep("json.s1", OpenerActionRef.FromAction(new("action-11")))
                ])));
        var conflict = TimelineScriptPlanExtractor.Extract(compile.Compiled!, null, jsonConflict, "test.job.json");
        Assert.Contains(conflict.Diagnostics, d => d.Code == "TLPL020");
    }

    [Fact]
    public void EarlyTimelineMitigationPreemptsDuringCombatOpeningWithoutAbortingOpener()
    {
        var gcdKey = new ActionCatalogKey("action-10");
        var mitKey = new ActionCatalogKey("action-20");
        var opener = OpenerProgram.Create(
            "opening", "opener.std",
            combatOpening: new CombatOpeningModule([
                new OpeningStep("s1", OpenerActionRef.FromAction(gcdKey), Target: OpenerTargetSpec.Self),
                new OpeningStep("s2", OpenerActionRef.FromAction(gcdKey), Target: OpenerTargetSpec.Self),
            ]),
            isDefault: true);

        var rotation = new TimelineMitOpenerRotation(opener, [
            new(gcdKey, ActionKind.Gcd, 10u, ActionTargetCompatibility.Self, false),
            new(mitKey, ActionKind.Ogcd, 20u, ActionTargetCompatibility.Self, false),
        ]);
        var scheduler = new CombatScheduler();
        scheduler.InstallPublication(rotation);
        var host = new Host();

        // 进战起手开始：提交第 1 步 GCD 10。
        CombatFrame combatFrame = default;
        WithCombatFrame(frame =>
        {
            combatFrame = frame;
            scheduler.ExecuteFrame(frame, State(1_000, gcd: 0), host, rotation, true, false);
        }, nowMs: 1_000);
        Assert.Equal(OpenerPhase.CombatOpening, scheduler.OpenerSnapshot.Phase);
        Assert.Equal(10u, Assert.Single(scheduler.Attempts).ActualId);

        // 5s 早期时间轴减伤事件使用默认 Preempt 策略：在起手 GCD 期间成功插出减伤 20，且起手保持 CombatOpening 不中止！
        var tlMit = CombatRoutineService.CodePathRequest("tl.early_mit", new ActionIntent(mitKey, ActionKind.Ogcd, ActionLane.Ogcd, ActionTarget.Self, Source: "timeline"));
        Assert.Equal(PriorityInterruptionPolicy.Preempt, tlMit.InterruptionPolicy);
        Assert.Equal(PriorityRequestSubmitOutcome.Accepted,
            scheduler.SubmitPriorityRequest(tlMit, rotation.SessionKey, scheduler.Epoch,
                new(new(new("pkg"), new("rot")), InvocationKind.Timeline, "tl.early_mit"), combatFrame, host, rotation, allowIdleOgcd: true).Outcome);

        WithCombatFrame(frame => scheduler.ExecuteFrame(frame, State(1_200, gcd: 1_800), host, rotation, true, false),
            [new(CombatEventKind.ActionEffect, 7, 10u, 1_100, 1, 1)], nowMs: 1_200);
        Assert.Equal(20u, scheduler.Attempts[^1].ActualId);
        Assert.Equal(OpenerPhase.CombatOpening, scheduler.OpenerSnapshot.Phase);
        Assert.Equal(1, scheduler.OpenerSnapshot.StepIndex);
    }

    private static int CountNamedCommands(TimelineInterpreter interpreter, string name)
    {
        var actions = interpreter.DrainDispatched();
        var count = 0;
        for (var i = 0; i < actions.Length; i++)
        {
            if (actions[i] is NamedCommandInvocationAction cmd && cmd.Name == name)
                count++;
        }
        return count;
    }

    private static CombatFrame MakeFrame(long nowMs, bool inCombat, long? countdownMs) => new()
    {
        Header = new CombatFrameHeader(nowMs, TerritoryId: 100u, RuntimeSessionId: 1UL),
        Player = new PlayerSnapshot(1UL, JobId.Bard, 100, default, 0f, 100u, 100u, 10_000u, 10_000u, InCombat: inCombat),
        Encounter = new EncounterSnapshot(inCombat, inCombat ? 0L : null, countdownMs, 100u, 1u, DutyState.InProgress, 0, false, true, false, null),
    };

    private sealed class TimelineMitOpenerRotation(OpenerProgram opener, ActionCatalogEntry[] entries) : IRotationCallbackHost
    {
        public PackageSessionKey SessionKey { get; } = PackageSessionKey.Create("tl-mit-opener");
        public string Name => "tl-mit-opener";
        public string Author => "test";
        public IReadOnlyList<OpenerProgram> Openers => [opener];
        public ActionCatalog ActionCatalog { get; } = new(entries);
        public ResolverResult Resolve(ICombatFrame frame, string resolverKey, long epoch) => ResolverResult.NoDecision;
        public void Dispose() { }
    }
}
