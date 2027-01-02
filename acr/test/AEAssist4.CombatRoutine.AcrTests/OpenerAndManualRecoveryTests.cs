using System.Numerics;
using System.Reflection;
using System.Runtime.Loader;
using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.CombatRoutine.Ui;
using AEAssist4.Jobs;
using AEAssist4.Jobs.Astrologian;
using AEAssist4.Jobs.Bard;
using AEAssist4.Jobs.Beastmaster;
using AEAssist4.Jobs.BlackMage;
using AEAssist4.Jobs.BlueMage;
using AEAssist4.Jobs.Dancer;
using AEAssist4.Jobs.DarkKnight;
using AEAssist4.Jobs.Dragoon;
using AEAssist4.Jobs.Gunbreaker;
using AEAssist4.Jobs.Machinist;
using AEAssist4.Jobs.Monk;
using AEAssist4.Jobs.Ninja;
using AEAssist4.Jobs.Paladin;
using AEAssist4.Jobs.Pictomancer;
using AEAssist4.Jobs.Reaper;
using AEAssist4.Jobs.RedMage;
using AEAssist4.Jobs.Sage;
using AEAssist4.Jobs.Samurai;
using AEAssist4.Jobs.Scholar;
using AEAssist4.Jobs.Summoner;
using AEAssist4.Jobs.Viper;
using AEAssist4.Jobs.Warrior;
using AEAssist4.Jobs.WhiteMage;
using AEAssist4.Simulation;
using AEAssist4.Simulator.Mocks;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

/// <summary>
/// v4 统一开怪起手与四来源手动介入回归矩阵测试：
/// 覆盖多档倒计时（21s/15s/10s/5s/0s、Auto/显式/Off）、抢开、取消防误拉、无缝重开、
/// 既有缺陷修复（DNC 爆发药时机 / NIN doton-16s / RDM standard 与 lv100-full / 四坦克 PullAlreadyStarted）、
/// 全 14 连击职业三来源 1 帧滞后、全 9 处资源在途点 + 机工插槽锁、FollowUpGuard 状态过渡及 RDM 偏离即刻交还。
/// </summary>
[Collection(CoreLoggerSinkCollection.Name)]
public sealed class OpenerAndManualRecoveryTests
{
    private const ulong PlayerId = 1;
    private const ulong AllyId = 2;
    private const ulong BossId = 10;
    private const int StepMs = 200;

    // ─────────────────────────── 1. 多档倒计时矩阵（代表性 Tier 1/2/3 12 职业） ───────────────────────────

    [Theory]
    [InlineData("DancerAI", JobId.Dancer, 21_000, "15s")]
    [InlineData("DancerAI", JobId.Dancer, 15_000, "15s")]
    [InlineData("DancerAI", JobId.Dancer, 10_000, "5s")]
    [InlineData("DancerAI", JobId.Dancer, 5_000, "5s")]
    [InlineData("DancerAI", JobId.Dancer, 0, null)]
    [InlineData("SamuraiAI", JobId.Samurai, 21_000, "14s")]
    [InlineData("SamuraiAI", JobId.Samurai, 15_000, "14s")]
    [InlineData("SamuraiAI", JobId.Samurai, 10_000, "5s")]
    [InlineData("SamuraiAI", JobId.Samurai, 5_000, "5s")]
    [InlineData("SamuraiAI", JobId.Samurai, 0, null)]
    [InlineData("NinjaAI", JobId.Ninja, 21_000, "16s")]
    [InlineData("NinjaAI", JobId.Ninja, 15_000, "5s")]
    [InlineData("NinjaAI", JobId.Ninja, 10_000, "5s")]
    [InlineData("NinjaAI", JobId.Ninja, 5_000, "5s")]
    [InlineData("NinjaAI", JobId.Ninja, 0, null)]
    [InlineData("RedMageAI", JobId.RedMage, 21_000, "15s")]
    [InlineData("RedMageAI", JobId.RedMage, 15_000, "15s")]
    [InlineData("RedMageAI", JobId.RedMage, 10_000, "5s")]
    [InlineData("RedMageAI", JobId.RedMage, 5_000, "5s")]
    [InlineData("RedMageAI", JobId.RedMage, 0, null)]
    [InlineData("PictomancerAI", JobId.Pictomancer, 15_000, "15s")]
    [InlineData("PictomancerAI", JobId.Pictomancer, 5_000, "5s")]
    [InlineData("AstrologianAI", JobId.Astrologian, 15_000, "10s")]
    [InlineData("AstrologianAI", JobId.Astrologian, 5_000, "5s")]
    [InlineData("ScholarAI", JobId.Scholar, 15_000, "15s")]
    [InlineData("ScholarAI", JobId.Scholar, 5_000, "5s")]
    [InlineData("MonkAI", JobId.Monk, 15_000, "15s")]
    [InlineData("MonkAI", JobId.Monk, 5_000, "5s")]
    [InlineData("MachinistAI", JobId.Machinist, 10_000, "5s")]
    [InlineData("MachinistAI", JobId.Machinist, 5_000, "5s")]
    [InlineData("BlackMageAI", JobId.BlackMage, 10_000, "5s")]
    [InlineData("PaladinAI", JobId.Paladin, 10_000, "5s")]
    [InlineData("WhiteMageAI", JobId.WhiteMage, 10_000, "5s")]
    public void MultiCountdownMatrixSelectsExpectedTrackAndExecutesWithoutFailures(
        string folder, JobId job, int countdownMs, string? expectedTrackId)
    {
        var result = RunJobSimulation(
            folder,
            job,
            countdownMs: countdownMs > 0 ? countdownMs : null,
            combatDurationMs: 4_000,
            countdownMode: countdownMs == 0 ? OpenerCountdownMode.Fixed0s : OpenerCountdownMode.Auto);

        Assert.Equal(0u, result.LastFailureActionId);
        Assert.DoesNotContain(result.Attempts, a => a.State is ActionAttemptState.Rejected or ActionAttemptState.TimedOut);
        if (expectedTrackId is not null)
            Assert.Contains(expectedTrackId, result.ObservedTrackIds);
        Assert.NotEmpty(result.ConfirmedIds);
    }

    [Theory]
    [InlineData("BardAI", JobId.Bard, 5_000, "standard", SimulatedPotions.DexterityPotionItemId, BardActionIds.Stormbite)]
    [InlineData("BlackMageAI", JobId.BlackMage, 5_000, "standard", SimulatedPotions.IntelligencePotionItemId, 152u)]
    [InlineData("BlackMageAI", JobId.BlackMage, 4_000, "standard", SimulatedPotions.IntelligencePotionItemId, 152u)]
    [InlineData("PaladinAI", JobId.Paladin, 5_000, "pre-pot", SimulatedPotions.StrengthPotionItemId, 7384u)]
    [InlineData("PaladinAI", JobId.Paladin, 4_000, "pre-pot", SimulatedPotions.StrengthPotionItemId, 7384u)]
    [InlineData("WarriorAI", JobId.Warrior, 5_000, "pre-pot", SimulatedPotions.StrengthPotionItemId, 46u)]
    [InlineData("GunbreakerAI", JobId.Gunbreaker, 5_000, "pre-pot", SimulatedPotions.StrengthPotionItemId, 16143u)]
    public void AutoPotionPrePullHooksWaitThroughAnimLockAndExecutePullAction(
        string folder, JobId job, int countdownMs, string presetId, uint expectedPotionId, uint expectedPullId)
    {
        var result = RunJobSimulation(
            folder,
            job,
            countdownMs: countdownMs,
            combatDurationMs: 3_000,
            openerPresetId: presetId,
            autoPotion: true);

        Assert.Equal(0u, result.LastFailureActionId);
        Assert.DoesNotContain(result.Attempts, a => a.State is ActionAttemptState.Rejected or ActionAttemptState.TimedOut);
        Assert.Contains(expectedPotionId, result.PrePullIds);
        Assert.Contains(expectedPullId, result.PrePullIds);
    }

    [Fact]
    public void SamuraiAutoPotionWithTrueNorthExecutesMeikyoPotionTrueNorthAndGekkoPrePull()
    {
        // 让 Boss 朝向玩家（玩家位于正面而非背面），触发真北并在爆发药动画锁结束后正常释放。
        var result = RunJobSimulation(
            "SamuraiAI",
            JobId.Samurai,
            countdownMs: 15_000,
            combatDurationMs: 3_000,
            openerPresetId: "standard",
            autoPotion: true,
            configureWorld: world =>
                world.TryUpdateEntity(BossId, e => e with { Snapshot = e.Snapshot with { FacingRadians = MathF.PI } }));

        Assert.Equal(0u, result.LastFailureActionId);
        Assert.Contains(SamuraiActions.MeikyoShisui.CanonicalId, result.PrePullIds);
        Assert.Contains(SimulatedPotions.StrengthPotionItemId, result.PrePullIds);
        Assert.Contains(SamuraiActions.TrueNorth.CanonicalId, result.PrePullIds);
        Assert.Contains(SamuraiActions.Gekko.CanonicalId, result.PrePullIds);
    }

    [Fact]
    public void DarkKnightMtTbnExecutesTbnPotionAndUnmendPrePull()
    {
        var result = RunJobSimulation(
            "DarkKnightAI",
            JobId.DarkKnight,
            countdownMs: 5_000,
            combatDurationMs: 3_000,
            openerPresetId: "mt-tbn",
            autoPotion: true);

        Assert.Equal(0u, result.LastFailureActionId);
        Assert.Contains(DarkKnightActions.TheBlackestNight.CanonicalId, result.PrePullIds);
        Assert.Contains(SimulatedPotions.StrengthPotionItemId, result.PrePullIds);
        Assert.Contains(DarkKnightActions.Unmend.CanonicalId, result.PrePullIds);
    }

    [Theory]
    [InlineData(10_000)]
    [InlineData(5_000)]
    public void SagePreShieldPresetExecutesEukrasiaDiagnosisAndDosisPrecast(int countdownMs)
    {
        const uint DosisIIIId = 24312u;
        var result = RunJobSimulation(
            "SageAI",
            JobId.Sage,
            countdownMs: countdownMs,
            combatDurationMs: 3_000,
            openerPresetId: "pre-shield");

        Assert.Equal(0u, result.LastFailureActionId);
        Assert.Contains(SageActions.Eukrasia.CanonicalId, result.PrePullIds);
        Assert.Contains(SageActions.EukrasianDiagnosis.CanonicalId, result.PrePullIds);
        Assert.Contains(DosisIIIId, result.PrePullIds);
    }

    [Fact]
    public void ScholarDeployShieldPresetExecutesFullPrepChainAndPrecast()
    {
        var result = RunJobSimulation(
            "ScholarAI",
            JobId.Scholar,
            countdownMs: 15_000,
            combatDurationMs: 3_000,
            openerPresetId: "deploy-shield",
            configureWorld: world =>
                world.SetGauge(new JobGaugePayload(JobGaugeKind.Scholar, 1, null)
                {
                    Scholar = new ScholarGauge(0, 0, 0, ScholarDismissedFairy.None) { HasPet = false },
                }));

        Assert.Equal(0u, result.LastFailureActionId);
        Assert.Contains(ScholarActions.SummonEos.CanonicalId, result.PrePullIds);
        Assert.Contains(ScholarActions.Recitation.CanonicalId, result.PrePullIds);
        Assert.Contains(ScholarActions.Adloquium.CanonicalId, result.PrePullIds);
        Assert.Contains(ScholarActions.DeploymentTactics.CanonicalId, result.PrePullIds);
        Assert.Contains(ScholarJobFacts.BroilIVId, result.PrePullIds);
    }

    [Fact]
    public void RedMageMovingAtMinus15sStillCastsAccelerationAndOpeningPotionWaitsOnAnimLock()
    {
        // -16s..-13s 期间持续走位，验证瞬发促进不因移动被跳过，停步后赤暴雷预读正常执行。
        var result = RunJobSimulation(
            "RedMageAI",
            JobId.RedMage,
            countdownMs: 16_000,
            combatDurationMs: 3_000,
            openerPresetId: "standard",
            onAdvance: (world, elapsed) =>
            {
                var moving = elapsed < 3_000;
                world.SetPlayer(world.Player with { IsMoving = moving });
            });

        Assert.Equal(0u, result.LastFailureActionId);
        Assert.Contains(RedMageActions.Acceleration.CanonicalId, result.PrePullIds);
        Assert.Contains(RedMageActions.VerthunderIII.CanonicalId, result.PrePullIds);

        // lv100-full 的 burst-potion 在飞刺动画锁内应返回 Wait 而非 Skip。
        var frozen = LoadFrozenRotation("RedMageAI");
        var lv100 = Assert.Single(frozen.Openers, o => o.Id == "lv100-full");
        var potStep = Assert.Single(lv100.CombatOpening!.Steps, s => s.StepId == "burst-potion");
        var lockedFrame = BuildSingleFrame(frozen, JobId.RedMage, JobRole.MagicDps,
            new JobGaugePayload(JobGaugeKind.RedMage, 1, null) { RedMage = new RedMageGauge(0, 0, 0) },
            inCombat: true,
            actionOverride: s => s.ActionKey.Value == RedMageActions.Potion.Key.Value
                ? s with { Availability = Availability.Available, IsUnlocked = true, IsOffCooldown = true, IsUsable = false, ResolvedId = SimulatedPotions.IntelligencePotionItemId }
                : s);
        lockedFrame = lockedFrame with
        {
            AutoPotionEnabled = true,
            ExecutionWindow = lockedFrame.ExecutionWindow with { AnimationLockRemainingMs = 400 },
        };
        var hookCtx = new OpenerStepContext(lockedFrame, default, 2, potStep.StepId, 2, OpenerPhase.CombatOpening, 1, default);
        Assert.Equal(OpenerHookOutcome.Wait, potStep.Hook!(in hookCtx).Outcome);
    }

    [Fact]
    public void SummonerShortCountdownWithoutCarbuncleSummonsAndStillPrecastsRuin()
    {
        var result = RunJobSimulation(
            "SummonerAI",
            JobId.Summoner,
            countdownMs: 4_000,
            combatDurationMs: 3_000,
            openerPresetId: "standard",
            configureWorld: world =>
                world.SetGauge(new JobGaugePayload(JobGaugeKind.Summoner, 1, null)
                {
                    Summoner = default(SummonerGauge) with { HasPet = false, ReturnSummon = SummonerPet.None },
                }));

        Assert.Equal(0u, result.LastFailureActionId);
        Assert.Contains(SummonerActions.SummonCarbuncle.CanonicalId, result.PrePullIds);
        Assert.Contains(SummonerJobFacts.RuinIIIId, result.PrePullIds);
    }

    [Fact]
    public void BlueMageShortCountdown4sSelects5sTrackAndPrecastsTingle()
    {
        var result = RunJobSimulation(
            "BlueMageAI",
            JobId.BlueMage,
            countdownMs: 4_000,
            combatDurationMs: 3_000,
            level: 80);

        Assert.Equal(0u, result.LastFailureActionId);
        Assert.Contains("5s", result.ObservedTrackIds);
        Assert.Contains(BlueMageActions.Tingle.CanonicalId, result.PrePullIds);
    }

    [Fact]
    public void NinjaDotonTenWaitsWhileMovingInsteadOfSkipping()
    {
        var frozen = LoadFrozenRotation("NinjaAI");
        var doton16s = Assert.Single(frozen.Openers, o => o.Id == "doton-16s");
        var track16s = Assert.Single(doton16s.Countdown!.Tracks, t => t.TrackId == "16s");
        var dotonTen = Assert.Single(track16s.Steps, s => s.StepId == "doton-ten");

        var movingFrame = BuildSingleFrame(
            frozen,
            JobId.Ninja,
            JobRole.MeleeDps,
            JobCatalog.For(JobId.Ninja)!.World.CreateGaugeModel().GetPayload(),
            inCombat: false,
            targetInCombat: false,
            isMoving: true,
            countdownRemainingMs: 16_200,
            countdownState: CountdownLifecycleState.Active);
        movingFrame = movingFrame with { AoeDisabled = false };

        var hookCtx = new OpenerStepContext(movingFrame, default, 0, dotonTen.StepId, 0, OpenerPhase.Countdown, 1, default);
        Assert.Equal(OpenerHookOutcome.Wait, dotonTen.Hook!(in hookCtx).Outcome);
    }

    [Fact]
    public void TankDungeonEnmityAreaComboBridgesOneFrameStaleManualStarter()
    {
        var frozen = LoadFrozenRotation("PaladinAI");
        var baseFrame = BuildSingleFrame(
            frozen,
            JobId.Paladin,
            JobRole.Tank,
            JobCatalog.For(JobId.Paladin)!.World.CreateGaugeModel().GetPayload(),
            distanceYalms: 2.0f,
            actionOverride: s => s with
            {
                Availability = Availability.Available,
                IsUnlocked = true,
                IsUsable = true,
                IsResourceSufficient = true,
                IsOffCooldown = true,
                NativeAcceptedTargetObjectId = BossId,
            });

        // 构造迷宫小怪实体 + 1 帧滞后空 Combo + 已确认手动 TotalEclipse，验证自动桥接到 Prominence。
        var trashEntities = new[]
        {
            baseFrame.Entities.Span[0] with { IsBoss = false, IsDummy = false, InCombat = true },
        };
        var frameWithManualAoe = baseFrame with
        {
            AoeDisabled = false,
            Entities = trashEntities,
            EnemyList = new EnemyListSnapshot(
                Availability.Available,
                new[] { new EnemyListEntry(BossId, 1) { HasTopEnmity = false } }),
            Player = baseFrame.Player with { Combo = new ComboSnapshot(0, 0) },
            Encounter = baseFrame.Encounter with
            {
                IsDungeon = true,
                IsDutyStarted = true,
                IsPvp = false,
                DutyState = DutyState.InProgress,
                InBossBattle = false,
                IsHighEndDuty = false,
                CountdownRemainingMs = null,
            },
            ExecutionHistory = new ExecutionHistory(
                new[] { Manual(PaladinActions.TotalEclipse, baseFrame.Header.SampledAtMs - 100, ExecutionOrigin.HostManualExternal) }),
        };

        var settings = new Dictionary<string, SettingValue>(StringComparer.Ordinal)
        {
            ["ai.pld.auto_pull"] = SettingValue.FromBool(true),
        };
        var context = new ResolverContext(1, default, settings);
        var spec = new TankEnmitySpec(
            JobId.Paladin, 1, 100, "ai.pld.auto_pull",
            PaladinActions.FastBlade, PaladinActions.ShieldLob, 15,
            PaladinActions.TotalEclipse, PaladinActions.Prominence, PaladinActions.Provoke,
            3f, 20f, 25f, 5f,
            static (entry, resolved) => resolved == entry.CanonicalId);

        var decision = TankDungeonEnmity.Gcd(new ReachableCombatFrame(frameWithManualAoe), context, in spec);
        Assert.Equal(ResolverOutcome.Execute, decision.Outcome);
        Assert.Equal(PaladinActions.Prominence.Key, decision.Intent.ActionKey);
    }

    [Fact]
    public void CountdownModeAutoExplicitAndOffSwitchTracksDeterministically()
    {
        // Auto 下 15s 倒计时命中 Dancer 15s 轨道并预跳标准舞步。
        var autoResult = RunJobSimulation("DancerAI", JobId.Dancer, countdownMs: 15_000, combatDurationMs: 2_000,
            countdownMode: OpenerCountdownMode.Auto);
        Assert.Contains("15s", autoResult.ObservedTrackIds);
        Assert.Contains(DancerActions.StandardStep.CanonicalId, autoResult.PrePullIds);

        // Fixed5s 显式档位下即使 15s 倒计时也走 5s 轨道（不跳 -15s 标准舞步）。
        var fixed5Result = RunJobSimulation("DancerAI", JobId.Dancer, countdownMs: 15_000, combatDurationMs: 2_000,
            countdownMode: OpenerCountdownMode.Fixed5s);
        Assert.Contains("5s", fixed5Result.ObservedTrackIds);
        Assert.DoesNotContain("15s", fixed5Result.ObservedTrackIds);
        Assert.DoesNotContain(DancerActions.StandardStep.CanonicalId, fixed5Result.PrePullIds);

        // Off 模式下跳过整个倒计时子模块，直到进战前不发任何预读/开怪技能。
        var offResult = RunJobSimulation("DancerAI", JobId.Dancer, countdownMs: 15_000, combatDurationMs: 2_000,
            countdownMode: OpenerCountdownMode.Off);
        Assert.Empty(offResult.ObservedTrackIds);
        Assert.DoesNotContain(DancerActions.StandardStep.CanonicalId, offResult.PrePullIds);
        Assert.DoesNotContain(DancerActions.DoubleStandardFinish.CanonicalId, offResult.PrePullIds);
        Assert.NotEmpty(offResult.ConfirmedIds);
    }

    [Theory]
    [InlineData("SamuraiAI", JobId.Samurai, 12_000)]
    [InlineData("RedMageAI", JobId.RedMage, 9_000)]
    [InlineData("DancerAI", JobId.Dancer, 12_000)]
    [InlineData("PaladinAI", JobId.Paladin, 12_000)]
    public void EarlyPullAtMinus3sTransitionsOutOfCountdownAndEngagesImmediately(string folder, JobId job, int earlyPullAtMs)
    {
        var result = RunJobSimulation(
            folder,
            job,
            countdownMs: 15_000,
            combatDurationMs: 4_000,
            earlyPullAtElapsedMs: earlyPullAtMs); // 倒计时中途提前进战抢开（-3s / RDM 5s 预读前 -6s）

        Assert.Equal(0u, result.LastFailureActionId);
        Assert.Contains(CountdownLifecycleState.EarlyPulled, result.ObservedCountdownStates);
        Assert.Contains(result.ConfirmedAttempts, a => a.SubmittedAtMs >= earlyPullAtMs && a.SubmittedAtMs <= earlyPullAtMs + 2_500);
    }

    [Theory]
    [InlineData(8_000)]
    [InlineData(800)]
    public void CountdownCancelAtMinus8sOrMinus08sNeverCausesPhantomPull(int cancelRemainingMs)
    {
        // 使用 AtPull (-0.5s) 的战士，确保 -0.8s 取消发生在任何合法预读开始之前，验证绝不误开拉怪窗或误拉。
        var result = RunJobSimulation(
            "WarriorAI",
            JobId.Warrior,
            countdownMs: 15_000,
            combatDurationMs: 0,
            cancelCountdownAtRemainingMs: cancelRemainingMs,
            postCancelWaitMs: 3_000);

        Assert.Equal(0u, result.LastFailureActionId);
        Assert.Contains(CountdownLifecycleState.Cancelled, result.ObservedCountdownStates);
        Assert.False(result.ObservedPullWindowOpen);
        // 取消后未进战：绝不允许任何误拉攻击（尤其 -0.8s 边界）。
        Assert.Empty(result.ConfirmedIds);
    }

    [Fact]
    public void ImmediateCountdownRestartFromMinus8sToMinus15sIncrementsGenerationAndRestartsTrack()
    {
        var result = RunJobSimulation(
            "SamuraiAI",
            JobId.Samurai,
            countdownMs: 15_000,
            combatDurationMs: 3_000,
            restartCountdownAtElapsedMs: 7_000, // 剩余 8s 时无空帧直接跳回 15s
            restartedCountdownMs: 15_000);

        Assert.Equal(0u, result.LastFailureActionId);
        Assert.Contains(CountdownLifecycleState.Restarted, result.ObservedCountdownStates);
        Assert.True(result.MaxCountdownGeneration >= 2,
            $"Expected CountdownGeneration >= 2 after restart, got {result.MaxCountdownGeneration}");
        Assert.Contains("14s", result.ObservedTrackIds);
        Assert.NotEmpty(result.ConfirmedIds);
    }

    // ─────────────────────────── 2. 既有缺陷修复验证 ───────────────────────────

    [Fact]
    public void DancerDoesNotDrinkPotionBeforeStandardStepAndDrinksInCombatOpeningAfterFinish()
    {
        var result = RunJobSimulation(
            "DancerAI",
            JobId.Dancer,
            countdownMs: 16_000,
            combatDurationMs: 4_000,
            autoPotion: true);

        Assert.Equal(0u, result.LastFailureActionId);
        var stdStepIdx = Array.IndexOf(result.UseLogIds, DancerActions.StandardStep.CanonicalId);
        var finishIdx = Array.IndexOf(result.UseLogIds, DancerActions.DoubleStandardFinish.CanonicalId);
        var potIdx = Array.IndexOf(result.UseLogIds, SimulatedPotions.DexterityPotionItemId);

        Assert.True(stdStepIdx >= 0, "Expected Standard Step during 16s countdown.");
        Assert.True(finishIdx > stdStepIdx, "Expected Double Standard Finish after Standard Step.");
        Assert.True(potIdx > finishIdx,
            $"Expected Dexterity Potion AFTER Double Standard Finish (got std={stdStepIdx}, finish={finishIdx}, pot={potIdx}).");
        Assert.DoesNotContain(SimulatedPotions.DexterityPotionItemId, result.PrePullIds);
    }

    [Fact]
    public void NinjaDoton16sPresetExecutesDotonHideThenSuiton()
    {
        var result = RunJobSimulation(
            "NinjaAI",
            JobId.Ninja,
            countdownMs: 17_000,
            combatDurationMs: 2_000,
            openerPresetId: "doton-16s",
            isAoeEnabled: true);

        Assert.Equal(0u, result.LastFailureActionId);
        Assert.Contains("16s", result.ObservedTrackIds);
        // 模拟器 UseLog 记录原始技能 ID（忍术统一为 2260），因此直接校验完整 9 步印序：
        // 土遁（天→人→地→忍术）→ 隐遁 → 水遁（天→地→人→忍术）。
        uint[] expectedPrefix =
        [
            NinjaActions.Ten.CanonicalId,
            NinjaActions.Jin.CanonicalId,
            NinjaActions.Chi.CanonicalId,
            NinjaActions.Ninjutsu.CanonicalId,
            NinjaActions.Hide.CanonicalId,
            NinjaActions.Ten.CanonicalId,
            NinjaActions.Chi.CanonicalId,
            NinjaActions.Jin.CanonicalId,
            NinjaActions.Ninjutsu.CanonicalId,
        ];
        Assert.True(
            result.UseLogIds.Length >= expectedPrefix.Length
                && result.UseLogIds.AsSpan(0, expectedPrefix.Length).SequenceEqual(expectedPrefix),
            $"Expected Doton(Ten->Jin->Chi->Ninjutsu)->Hide->Suiton(Ten->Chi->Jin->Ninjutsu); actual uses=[{string.Join(",", result.UseLogIds)}]");
    }

    [Fact]
    public void RedMageStandardRunsCasterWindowImmediatelyAndLv100FullYieldsWithoutDeadlock()
    {
        // 1. 默认 "standard" 预设无 CombatOpening，15s 倒计时仅执行预读，进战后立即移交纯优先级与 CasterWindow。
        var standardResult = RunJobSimulation(
            "RedMageAI",
            JobId.RedMage,
            countdownMs: 15_000,
            combatDurationMs: 6_000,
            openerPresetId: "standard");

        Assert.Equal(0u, standardResult.LastFailureActionId);
        Assert.Contains(RedMageActions.VerthunderIII.CanonicalId, standardResult.UseLogIds);
        Assert.DoesNotContain(OpenerPhase.CombatOpening, standardResult.ObservedOpenerPhases);

        // 2. "lv100-full" 预设在近战步遭遇远离/走位阻断时，单帧让渡给常规循环而不锁死。
        var frozen = LoadFrozenRotation("RedMageAI");
        var lv100 = Assert.Single(frozen.Openers, o => o.Id == "lv100-full");
        Assert.NotNull(lv100.CombatOpening);
        Assert.Equal(OpeningFallbackMode.YieldOnMechanicsBlock, lv100.CombatOpening!.FallbackMode);
        Assert.Equal(ManualDeviationPolicy.HandBackToRotation, lv100.CombatOpening.DefaultManualDeviation);
        var burst8 = Assert.Single(lv100.CombatOpening.Steps, s => s.StepId == "burst-8");

        var distantFrame = BuildSingleFrame(frozen, JobId.RedMage, JobRole.MagicDps,
            new JobGaugePayload(JobGaugeKind.RedMage, 1, null) { RedMage = new RedMageGauge(50, 50, 0) },
            distanceYalms: 15f, isMoving: true);
        var hookCtx = new OpenerStepContext(distantFrame, default, 9, burst8.StepId, 4, OpenerPhase.CombatOpening, 1, default);
        Assert.Equal(OpenerHookOutcome.YieldToResolverThisFrame, burst8.Hook!(in hookCtx).Outcome);
    }

    [Theory]
    [InlineData("PaladinAI", JobId.Paladin)]
    [InlineData("WarriorAI", JobId.Warrior)]
    [InlineData("DarkKnightAI", JobId.DarkKnight)]
    [InlineData("GunbreakerAI", JobId.Gunbreaker)]
    public void AllFourTanksRespectPullAlreadyStartedDuringCountdown(string folder, JobId job)
    {
        var frozen = LoadFrozenRotation(folder);
        var gauge = JobCatalog.For(job)!.World.CreateGaugeModel().GetPayload();
        var gcd = frozen.ResolverHandlers[PrimaryGcdResolverKey(frozen)];
        var lifecycleCtx = new LifecycleContext(1, default);
        var resolverCtx = new ResolverContext(1, default);

        // 1. 正常倒计时等待中（双方均未入战）：常规 GCD 保持静默等待倒计时轨道。
        var waitingFrame = BuildSingleFrame(frozen, job, JobRole.Tank, gauge, inCombat: false, targetInCombat: false,
            countdownRemainingMs: 10_000, countdownState: CountdownLifecycleState.Active);
        frozen.Update?.Invoke(waitingFrame, lifecycleCtx);
        Assert.Equal(ResolverOutcome.NoDecision, gcd(waitingFrame, resolverCtx).Outcome);

        // 2. 倒计时期间发生抢开（目标已进战或 EarlyPulled）：PullAlreadyStarted == true，立即放行接战 GCD！
        var earlyPulledFrame = BuildSingleFrame(frozen, job, JobRole.Tank, gauge, inCombat: false, targetInCombat: true,
            countdownRemainingMs: 10_000, countdownState: CountdownLifecycleState.EarlyPulled);
        frozen.Update?.Invoke(earlyPulledFrame, lifecycleCtx);
        var earlyDecision = gcd(earlyPulledFrame, resolverCtx);
        Assert.Equal(ResolverOutcome.Execute, earlyDecision.Outcome);
    }

    // ─────────────────────────── 3. 手插矩阵：全 14 连击职业（三来源 1 帧滞后） ───────────────────────────

    [Theory]
    [InlineData("PaladinAI", JobId.Paladin, JobRole.Tank, "fast-blade", "riot-blade", "fast-blade")]
    [InlineData("WarriorAI", JobId.Warrior, JobRole.Tank, "heavy-swing", "maim", "heavy-swing")]
    [InlineData("DarkKnightAI", JobId.DarkKnight, JobRole.Tank, "hard-slash", "syphon-strike", "hard-slash")]
    [InlineData("GunbreakerAI", JobId.Gunbreaker, JobRole.Tank, "keen-edge", "brutal-shell", "keen-edge")]
    [InlineData("DragoonAI", JobId.Dragoon, JobRole.MeleeDps, "true-thrust", "disembowel", "true-thrust")]
    [InlineData("NinjaAI", JobId.Ninja, JobRole.MeleeDps, "spinning-edge", "gust-slash", "spinning-edge")]
    [InlineData("SamuraiAI", JobId.Samurai, JobRole.MeleeDps, "jinpu", "gekko", "hakaze")]
    [InlineData("ReaperAI", JobId.Reaper, JobRole.MeleeDps, "slice", "waxing-slice", "slice")]
    [InlineData("ViperAI", JobId.Viper, JobRole.MeleeDps, "steel-fangs", "hunters-sting", "steel-fangs")]
    [InlineData("MachinistAI", JobId.Machinist, JobRole.RangedDps, "heated-split-shot", "heated-slug-shot", "heated-split-shot")]
    [InlineData("DancerAI", JobId.Dancer, JobRole.RangedDps, "cascade", "fountain", "cascade")]
    [InlineData("RedMageAI", JobId.RedMage, JobRole.MagicDps, "enchanted-riposte", "enchanted-zwerchhau", "jolt-iii")]
    [InlineData("BeastmasterAI", JobId.Beastmaster, JobRole.MeleeDps, "smash", "bite", "smash")]
    [InlineData("BaseClassAI", JobId.Gladiator, JobRole.Tank, "fast-blade", "riot-blade", "fast-blade")]
    public void All14ComboJobsBridgeOneFrameStaleComboAcrossAllThreeManualOrigins(
        string folder,
        JobId job,
        JobRole role,
        string pressedKey,
        string expectedNextKey,
        string starterKey)
    {
        var frozen = LoadFrozenRotation(folder, job);
        var gcdResolverKey = PrimaryGcdResolverKey(frozen);
        var pressedEntry = Assert.Single(frozen.ActionCatalog.Entries, e => e.Key.Value == pressedKey);
        var level = job switch
        {
            JobId.Beastmaster => (byte)50,
            JobId.Gladiator => (byte)30,
            _ => (byte)100,
        };
        var gauge = CreateComboGauge(job);

        var baseFrame = BuildSingleFrame(
            frozen,
            job,
            role,
            gauge,
            level: level,
            distanceYalms: 2.0f,
            actionOverride: s =>
            {
                var k = s.ActionKey.Value;
                var enabled = k == pressedKey || k == expectedNextKey || k == starterKey;
                return s with
                {
                    IsUnlocked = enabled,
                    IsUsable = enabled,
                    IsResourceSufficient = enabled,
                    IsOffCooldown = enabled,
                    CooldownRemainingMs = enabled ? 0 : 30_000,
                    NativeAcceptedTargetObjectId = BossId,
                };
            });

        // 覆盖三种手动来源：拦截热栏 HostManual、未拦截原生施法 HostManualExternal（负 AttemptId）、自定义热键 HostCustomHotkey。
        foreach (var origin in new[] { ExecutionOrigin.HostManual, ExecutionOrigin.HostManualExternal, ExecutionOrigin.HostCustomHotkey })
        {
            var attemptId = origin == ExecutionOrigin.HostManualExternal ? new AttemptId(1, -1) : new AttemptId(1, 1);
            var receipt = new ExecutionHistoryEntry(
                1, attemptId, null, pressedEntry.Key, pressedEntry.CanonicalId,
                1, BossId, null, baseFrame.Header.SampledAtMs - 100,
                ExecutionHistoryState.Confirmed, ExecutionEvidenceKind.ActionEffect)
            {
                Origin = origin,
            };
            var frame = baseFrame with { ExecutionHistory = new(new[] { receipt }) };
            frozen.Update?.Invoke(frame, new LifecycleContext(1, default));

            var result = frozen.ResolverHandlers[gcdResolverKey](frame, new ResolverContext(1, default));
            Assert.Equal(ResolverOutcome.Execute, result.Outcome);
            Assert.Equal(expectedNextKey, result.Intent.ActionKey.Value);
        }

        // 取消条目与超 500ms 宽限期不得误续连击。
        var cancelledReceipt = Manual(pressedEntry, baseFrame.Header.SampledAtMs - 100, ExecutionOrigin.HostManual);
        Assert.Equal(0u, ComboStateQuery.EffectiveComboAction(
            baseFrame with { ExecutionHistory = new(new[] { cancelledReceipt, cancelledReceipt with { Sequence = 2, State = ExecutionHistoryState.Cancelled } }) },
            [pressedEntry.CanonicalId]));
        Assert.Equal(0u, ComboStateQuery.EffectiveComboAction(
            baseFrame with
            {
                Header = new(baseFrame.Header.SampledAtMs + 501, 1, 1),
                ExecutionHistory = new(new[] { cancelledReceipt }),
            },
            [pressedEntry.CanonicalId]));
    }

    // ─────────────────────────── 4. 全 9 处资源在途点 + 机工插槽锁 + FollowUpGuard ───────────────────────────

    [Fact]
    public void All9InFlightResourceSitesAndMachinistWeaveLockRecognizeAllManualOrigins()
    {
        const long nowMs = 10_000;
        var baseFrame = new CombatFrame
        {
            Header = new(nowMs, 1, 1),
            Player = new PlayerSnapshot { ObjectId = PlayerId },
        };

        // 1. DNC Feather (PendingResourceCost) & Dance (MatchesAction)
        var dncFan = InFlightManual(DancerActions.FanDance, nowMs - 150, ExecutionOrigin.HostManualExternal);
        var dncFrame = baseFrame with { ExecutionHistory = new(new[] { dncFan }) };
        Assert.Equal(1, PendingResourceQuery.PendingResourceCost(
            dncFrame, [new ResourceActionCost(DancerActions.FanDance, 1)], 600, includeNonEffectConfirmed: true));
        Assert.True(PendingResourceQuery.MatchesAction(dncFrame, in dncFan, in DancerActions.FanDance));

        // 2. NIN Ninki (PendingResourceCost)
        var ninBhava = InFlightManual(NinjaActions.Bhavacakra, nowMs - 120, ExecutionOrigin.HostManualExternal);
        var ninFrame = baseFrame with { ExecutionHistory = new(new[] { ninBhava }) };
        Assert.Equal(50, PendingResourceQuery.PendingResourceCost(
            ninFrame, [new ResourceActionCost(NinjaActions.Bhavacakra, 50)], 600, includeNonEffectConfirmed: true));

        // 3. SAM Kenki (PendingResourceCost)
        var samShinten = InFlightManual(SamuraiActions.Shinten, nowMs - 120, ExecutionOrigin.HostManual);
        var samFrame = baseFrame with { ExecutionHistory = new(new[] { samShinten }) };
        Assert.Equal(25, PendingResourceQuery.PendingResourceCost(
            samFrame, [new ResourceActionCost(SamuraiActions.Shinten, 25)], 600, includeNonEffectConfirmed: true));

        // 4. MNK Masterful Blitz (MatchesAction + HasRecentActiveAction)
        var mnkBlitz = Manual(MonkActions.PhantomRush, nowMs - 200, ExecutionOrigin.HostManualExternal);
        var mnkFrame = baseFrame with { ExecutionHistory = new(new[] { mnkBlitz }) };
        Assert.True(PendingResourceQuery.MatchesAction(mnkFrame, in mnkBlitz, in MonkActions.PhantomRush));
        Assert.True(PendingResourceQuery.HasRecentActiveAction(mnkFrame, in MonkActions.PhantomRush, 1_500));

        // 5. VPR Coil / Twin follow-up (MatchesAction)
        var vprCoil = Manual(ViperActions.UncoiledFury, nowMs - 150, ExecutionOrigin.HostManualExternal);
        var vprFrame = baseFrame with { ExecutionHistory = new(new[] { vprCoil }) };
        Assert.True(PendingResourceQuery.MatchesAction(vprFrame, in vprCoil, in ViperActions.UncoiledFury));

        // 6. SCH Aetherflow (CountInFlight)
        var schLustrate = InFlightManual(ScholarActions.Lustrate, nowMs - 180, ExecutionOrigin.HostManualExternal);
        var schFrame = baseFrame with { ExecutionHistory = new(new[] { schLustrate }) };
        Assert.Equal(1, PendingResourceQuery.CountInFlight(
            schFrame, [ScholarActions.Lustrate, ScholarActions.EnergyDrain], 1_500, includeNonEffectConfirmed: true));

        // 7. SGE Addersgall (CountInFlight)
        var sgeDruo = InFlightManual(SageActions.Druochole, nowMs - 180, ExecutionOrigin.HostManualExternal);
        var sgeFrame = baseFrame with { ExecutionHistory = new(new[] { sgeDruo }) };
        Assert.Equal(1, PendingResourceQuery.CountInFlight(
            sgeFrame, [SageActions.Druochole, SageActions.Kerachole], 1_500, includeNonEffectConfirmed: true));

        // 8. WHM Plenary stack (MatchesAction)
        var whmRapture = Manual(WhiteMageActions.Rapture, nowMs - 200, ExecutionOrigin.HostManualExternal);
        var whmFrame = baseFrame with { ExecutionHistory = new(new[] { whmRapture }) };
        Assert.True(PendingResourceQuery.MatchesAction(whmFrame, in whmRapture, in WhiteMageActions.Rapture));

        // 9. BLU Phantom Flurry (MatchesAction)
        var bluFlurry = Manual(BlueMageActions.PhantomFlurry, nowMs - 200, ExecutionOrigin.HostManualExternal);
        var bluFrame = baseFrame with { ExecutionHistory = new(new[] { bluFlurry }) };
        Assert.True(PendingResourceQuery.MatchesAction(bluFrame, in bluFlurry, in BlueMageActions.PhantomFlurry));

        // 10. MCH weave-lock (ActualId fallback on manual Wildfire/Potion)
        var mchWildfire = Manual(MachinistActions.Wildfire, nowMs - 100, ExecutionOrigin.HostManualExternal) with
        {
            ActionKey = default, // 验证即使 ActionKey 为空，ActualId 兜底仍能命中 MatchesAction
        };
        var mchFrame = baseFrame with { ExecutionHistory = new(new[] { mchWildfire }) };
        Assert.True(PendingResourceQuery.MatchesAction(mchFrame, in mchWildfire, in MachinistActions.Wildfire));
    }

    [Fact]
    public void FollowUpGuardTracksManualAndExternalBuffTransitionsAndClearsOnSpenderOrFailure()
    {
        (ActionCatalogEntry Trigger, ActionCatalogEntry Spender, bool AllowCooldown)[] pairs =
        [
            (SamuraiActions.MeikyoShisui, SamuraiActions.Gekko, true),
            (ReaperActions.Gluttony, ReaperActions.Gibbet, true),
            (NinjaActions.Kassatsu, NinjaActions.Ninjutsu, true),
            (DancerActions.Flourish, DancerActions.Fountainfall, true),
            (SageActions.Eukrasia, SageActions.Dosis, false),
            (PaladinActions.FightOrFlight, PaladinActions.GoringBlade, true),
            (WarriorActions.Burst, WarriorActions.SingleSpender, true),
            (DarkKnightActions.BloodWeapon, DarkKnightActions.Bloodspiller, true),
            (GunbreakerActions.NoMercy, GunbreakerActions.SonicBreak, true),
            (MachinistActions.Reassemble, MachinistActions.Drill, true),
            (RedMageActions.Manafication, RedMageActions.EnchantedRiposte, true),
            (PictomancerActions.StarryMuse, PictomancerActions.Rainbow, true),
            (MonkActions.PerfectBalance, MonkActions.DragonKick, true),
            (ViperActions.Reawaken, ViperActions.FirstGeneration, true),
            (ScholarActions.Recitation, ScholarActions.Adloquium, true),
            (AstrologianActions.Lightspeed, AstrologianActions.Filler, true),
            (BeastmasterActions.Borrow, BeastmasterActions.BeastTech, true),
        ];

        foreach (var (trigger, spender, allowCooldown) in pairs)
        {
            foreach (var origin in new[] { ExecutionOrigin.HostManual, ExecutionOrigin.HostManualExternal })
            {
                var entry = Manual(trigger, 4_800, origin);
                var frame = new CombatFrame
                {
                    Header = new(5_000, 1, 1),
                    Player = new PlayerSnapshot { ObjectId = PlayerId },
                    ExecutionHistory = new(new[] { entry }),
                };
                Assert.True(FollowUpGuard.IsAwaitingStatus(frame, in trigger, 1_000, [spender.CanonicalId], allowCooldown),
                    $"Expected FollowUpGuard awaiting for {trigger.Key.Value} ({origin})");

                var spent = Manual(spender, 4_990, origin) with { Sequence = 2, AttemptId = new(1, origin == ExecutionOrigin.HostManualExternal ? -2 : 2) };
                Assert.False(FollowUpGuard.IsAwaitingStatus(
                    frame with { ExecutionHistory = new(new[] { entry, spent }) },
                    in trigger, 1_000, [spender.CanonicalId], allowCooldown),
                    $"Expected FollowUpGuard cleared after spender {spender.Key.Value}");

                var rejected = entry with { Sequence = 2, State = ExecutionHistoryState.Rejected };
                Assert.False(FollowUpGuard.IsAwaitingStatus(
                    frame with { ExecutionHistory = new(new[] { entry, rejected }) },
                    in trigger, 1_000, [spender.CanonicalId], allowCooldown),
                    $"Expected FollowUpGuard cleared after rejection of {trigger.Key.Value}");
            }
        }
    }

    // ─────────────────────────── 5. RDM lv100-full 手插非匹配 GCD 立即交还常规循环 ───────────────────────────

    [Fact]
    public void NonMatchingManualGcdDuringRedMageLv100FullHandsBackImmediatelyToRotation()
    {
        var jobDef = JobCatalog.For(JobId.RedMage)!;
        var world = CreateWorld(JobId.RedMage, jobDef, level: 100, countdownMs: 15_000);

        using var dir = new TemporaryDirectory();
        using var host = new MockDalamudHost(world, dir.Path);
        var services = new ServiceCollection();
        services.AddSingleton<IDalamudHost>(host);
        using var core = CoreEntry.Initialize(services, overrides =>
        {
            SimulatorEnvironment.Apply(overrides, world);
            overrides.AddSingleton<ICombatHotkeyInput>(new HeadlessHotkeyInput());
        });

        var manager = App.Resolve<RotationManager>();
        RedMageCombatRunTests.InstallBuiltPackage(manager.AcrRootDirectory, "RedMageAI");
        manager.ReloadAll();
        Assert.True(manager.SelectRotation(r => r.FolderName.Equals("RedMageAI", StringComparison.OrdinalIgnoreCase)));
        App.Resolve<AEAssist4.Config.Configuration>().TargetSelector.Enabled = false;

        var combat = App.Resolve<ICombatRoutineService>();
        combat.IsEnabled = false;
        host.MockFramework.TriggerFrame();
        combat.SetSelectedOpenerPreset("lv100-full");
        combat.IsEnabled = true;
        combat.IsBurstEnabled = true;
        combat.IsAoeEnabled = false;

        var enteredCombatOpening = false;
        var injectedDeviation = false;
        var handedBack = false;

        for (var elapsed = 0; elapsed <= 22_000; elapsed += StepMs)
        {
            world.Advance(StepMs);
            if (elapsed >= 15_000 && world.Encounter.InCombat != true)
                world.SetEncounter(world.Encounter with { InCombat = true, CombatElapsedMs = 0, CountdownRemainingMs = null });

            host.MockFramework.TriggerFrame();
            host.MockFramework.TriggerFrame();

            if (combat.Snapshot.OpenerPhase == OpenerPhase.CombatOpening)
                enteredCombatOpening = true;

            // 进入 CombatOpening 后（且不在 GCD 动画锁中），玩家未拦截手动施放非起手步骤的 Jolt III：
            // 默认 ManualDeviationPolicy.HandBackToRotation 应立即将起手状态转为 HandedBack，无缝交还常规循环。
            if (enteredCombatOpening && !injectedDeviation && elapsed >= 16_000)
            {
                var manualUse = world.TryUseAction(
                    RedMageActions.JoltIII.CanonicalId,
                    AEAssist4.Framework.MemApi.NativeActionKind.Action,
                    AEAssist4.Framework.MemApi.ResolvedActionTarget.ForObjectId(BossId));
                if (manualUse.Succeeded)
                {
                    injectedDeviation = true;
                    // 推进一小步让服务器 ActionEffect 回包并触发 HostManualExternal 相关联与偏差检测。
                    world.Advance(100);
                    host.MockFramework.TriggerFrame();
                    host.MockFramework.TriggerFrame();
                }
            }

            if (injectedDeviation && combat.Snapshot.OpenerPhase == OpenerPhase.HandedBack)
            {
                handedBack = true;
                break;
            }
        }

        Assert.True(enteredCombatOpening, "Expected RedMage lv100-full to enter OpenerPhase.CombatOpening.");
        Assert.True(injectedDeviation, "Expected manual Jolt III cast to succeed in SimulatedCombatWorld.");
        Assert.True(handedBack,
            $"Expected OpenerPhase.HandedBack immediately after non-matching manual GCD, got {combat.Snapshot.OpenerPhase}");
    }

    // ─────────────────────────── 辅助方法 ───────────────────────────

    private sealed record SimulationOutcome(
        uint LastFailureActionId,
        ActionAttempt[] Attempts,
        ActionAttempt[] ConfirmedAttempts,
        uint[] ConfirmedIds,
        uint[] PrePullIds,
        uint[] UseLogIds,
        HashSet<string> ObservedTrackIds,
        HashSet<CountdownLifecycleState> ObservedCountdownStates,
        HashSet<OpenerPhase> ObservedOpenerPhases,
        bool ObservedPullWindowOpen,
        long MaxCountdownGeneration);

    private static SimulationOutcome RunJobSimulation(
        string folder,
        JobId job,
        int? countdownMs,
        int combatDurationMs,
        OpenerCountdownMode countdownMode = OpenerCountdownMode.Auto,
        string? openerPresetId = null,
        bool autoPotion = false,
        bool isAoeEnabled = false,
        int? earlyPullAtElapsedMs = null,
        int? cancelCountdownAtRemainingMs = null,
        int postCancelWaitMs = 0,
        int? restartCountdownAtElapsedMs = null,
        int? restartedCountdownMs = null,
        byte level = 100,
        Action<SimulatedCombatWorld>? configureWorld = null,
        Action<SimulatedCombatWorld, int>? onAdvance = null)
    {
        var jobDef = JobCatalog.For(job)!;
        var world = CreateWorld(job, jobDef, level: level, countdownMs: countdownMs);
        configureWorld?.Invoke(world);

        using var dir = new TemporaryDirectory();
        using var host = new MockDalamudHost(world, dir.Path);
        var services = new ServiceCollection();
        services.AddSingleton<IDalamudHost>(host);
        using var core = CoreEntry.Initialize(services, overrides =>
        {
            SimulatorEnvironment.Apply(overrides, world);
            overrides.AddSingleton<ICombatHotkeyInput>(new HeadlessHotkeyInput());
        });

        var manager = App.Resolve<RotationManager>();
        RedMageCombatRunTests.InstallBuiltPackage(manager.AcrRootDirectory, folder);
        manager.ReloadAll();
        Assert.True(manager.SelectRotation(r => r.FolderName.Equals(folder, StringComparison.OrdinalIgnoreCase)),
            $"Failed to select rotation for {folder}");

        var cfg = App.Resolve<AEAssist4.Config.Configuration>();
        cfg.TargetSelector.Enabled = false;
        cfg.CombatRoutine.AutoPotion = autoPotion;
        var combat = App.Resolve<ICombatRoutineService>();
        combat.IsEnabled = false;
        host.MockFramework.TriggerFrame();
        combat.IsAutoPotionEnabled = autoPotion;
        combat.SetOpenerCountdownMode(countdownMode);
        if (openerPresetId is not null)
            combat.SetSelectedOpenerPreset(openerPresetId);
        combat.IsEnabled = true;
        combat.IsBurstEnabled = true;
        combat.IsAoeEnabled = isAoeEnabled;

        var observedTracks = new HashSet<string>(StringComparer.Ordinal);
        var observedCountdownStates = new HashSet<CountdownLifecycleState>();
        var observedPhases = new HashSet<OpenerPhase>();
        var observedPullWindowOpen = false;
        long maxGeneration = 0;
        var confirmed = new Dictionary<AttemptId, ActionAttempt>();
        var prePullIds = new List<uint>();
        long? combatStartedAtMs = world.Encounter.InCombat == true ? world.MonotonicTimeMs : null;

        var effectiveCountdownMs = countdownMs ?? 0;
        var restarted = false;
        var cancelled = false;
        var earlyPulled = false;
        var countdownEndMs = effectiveCountdownMs;
        var totalDurationMs = cancelCountdownAtRemainingMs is { } cancelRem
            ? (effectiveCountdownMs - cancelRem) + postCancelWaitMs
            : (restartCountdownAtElapsedMs is { } rAt && restartedCountdownMs is { } rDur
                ? rAt + rDur + combatDurationMs
                : effectiveCountdownMs + combatDurationMs);

        for (var elapsed = 0; elapsed <= totalDurationMs; elapsed += StepMs)
        {
            world.Advance(StepMs);
            onAdvance?.Invoke(world, elapsed);

            if (cancelCountdownAtRemainingMs is { } cancelAtRem && !cancelled)
            {
                var currentRem = countdownEndMs - elapsed;
                if (currentRem <= cancelAtRem)
                {
                    cancelled = true;
                    world.SetEncounter(world.Encounter with { InCombat = false, CombatElapsedMs = null, CountdownRemainingMs = null });
                }
            }
            else if (restartCountdownAtElapsedMs is { } restartAt && restartedCountdownMs is { } restartDur && !restarted && elapsed >= restartAt)
            {
                restarted = true;
                countdownEndMs = elapsed + restartDur;
                world.SetEncounter(world.Encounter with { InCombat = false, CombatElapsedMs = null, CountdownRemainingMs = restartDur });
            }
            else if (earlyPullAtElapsedMs is { } earlyAt && !earlyPulled && elapsed >= earlyAt)
            {
                earlyPulled = true;
                combatStartedAtMs ??= world.MonotonicTimeMs;
                world.TryUpdateEntity(BossId, e => e with { Snapshot = e.Snapshot with { InCombat = true } });
                world.SetEncounter(world.Encounter with { InCombat = true, CombatElapsedMs = 0 });
            }
            else if (!cancelled && countdownMs is not null && elapsed >= countdownEndMs && world.Encounter.InCombat != true)
            {
                combatStartedAtMs ??= world.MonotonicTimeMs;
                world.TryUpdateEntity(BossId, e => e with { Snapshot = e.Snapshot with { InCombat = true } });
                world.SetEncounter(world.Encounter with { InCombat = true, CombatElapsedMs = 0, CountdownRemainingMs = null });
            }

            for (var tick = 0; tick < 2; tick++)
            {
                host.MockFramework.TriggerFrame();
                var snap = combat.Snapshot;
                observedPhases.Add(snap.OpenerPhase);
                if (!string.IsNullOrEmpty(snap.Opener.ActiveTrackId))
                    observedTracks.Add(snap.Opener.ActiveTrackId);
                observedCountdownStates.Add(snap.LastFrame.Encounter.CountdownState);
                if (snap.LastFrame.Encounter.PullWindowOpen || snap.Window.PullWindowOpen)
                    observedPullWindowOpen = true;
                if (snap.LastFrame.Encounter.CountdownGeneration > maxGeneration)
                    maxGeneration = snap.LastFrame.Encounter.CountdownGeneration;

                foreach (var attempt in snap.Attempts)
                {
                    if (attempt.State == ActionAttemptState.Confirmed && confirmed.TryAdd(attempt.Id, attempt))
                    {
                        if (combatStartedAtMs is null || attempt.SubmittedAtMs < combatStartedAtMs.Value)
                            prePullIds.Add(attempt.ActualId);
                    }
                }
            }
        }

        var confirmedList = confirmed.Values.OrderBy(a => a.SubmittedAtMs).ToArray();
        return new SimulationOutcome(
            world.LastFailureActionId,
            [.. combat.Snapshot.Attempts],
            confirmedList,
            [.. confirmedList.Select(a => a.ActualId)],
            [.. prePullIds],
            [.. world.UseLog.Select(u => u.ActionId)],
            observedTracks,
            observedCountdownStates,
            observedPhases,
            observedPullWindowOpen,
            maxGeneration);
    }

    private static SimulatedCombatWorld CreateWorld(JobId job, IJobDefinition jobDef, byte level, int? countdownMs)
    {
        var role = RoleForJob(job);
        var world = new SimulatedCombatWorld();
        world.DeclareProcSeed(1);
        world.SetPlayer(SimulatedPlayer.Default with { Job = job, Level = level, Role = role });
        world.DeclareRange(jobDef.World.ActionsForLevel(level));
        if (jobDef.World.Potion is { } potion)
        {
            world.Declare(potion);
            world.SetPotionItemId(potion.ActionId);
        }
        world.DeclareDamageModifiers([.. jobDef.World.DamageModifiers]);
        world.SetGauge(jobDef.World.CreateGaugeModel().GetPayload());

        var inCombat = countdownMs is null;
        world.SetHeader(1, 1);
        world.SetEncounter(world.Encounter with
        {
            InCombat = inCombat,
            CombatElapsedMs = inCombat ? 0 : null,
            CountdownRemainingMs = countdownMs,
            TerritoryId = 1,
            ContentId = 1,
            IsHighEndDuty = true,
            InBossBattle = true,
            DutyState = DutyState.InProgress,
        });
        world.SetCurrentTarget(BossId);
        world.SetUserTargetObservation(TargetObservationOrigin.User, BossId, CombatEntityCategory.Hostile);

        var ally = new PartyMemberSnapshot(2, AllyId, JobId.Dragoon, level, 100_000, 100_000, 10_000, 10_000, false)
        {
            IsTargetable = true,
            HitboxRadiusYalms = 0.5f,
            PositionYalms = new Vector3(2f, 0f, 0f),
            Role = JobRole.MeleeDps,
        };
        world.SetParty([ally]);
        world.SetEntities([
            new SimEntity(new(PlayerId, 0, CombatEntityCategory.Friendly, Vector3.Zero, 0.5f, 0f,
                false, false, null, null, true, false, false, inCombat, 100_000, 100_000, 10_000, 10_000, null), "Player"),
            new SimEntity(new(BossId, 1, CombatEntityCategory.Hostile, new Vector3(0f, 0f, 2.5f), 0.5f, 0f,
                false, false, null, null, true, true, false, inCombat, 10_000_000, 10_000_000, 0, 0, null, IsDummy: true) { IsBoss = true }, "Boss"),
            new SimEntity(new(AllyId, 2, CombatEntityCategory.PartyMember, new Vector3(2f, 0f, 0f), 0.5f, 0f,
                false, false, null, null, true, false, false, inCombat, 100_000, 100_000, 10_000, 10_000, null) { Role = JobRole.MeleeDps }, "Ally"),
        ]);
        return world;
    }

    private static FrozenRotation LoadFrozenRotation(string folder, JobId? supportedJob = null)
    {
        var package = CollaborationRollbackAcrTests.LoadPackage(folder);
        var info = supportedJob is { } job
            ? package.GetRotations().Single(r => r.SupportedJobs.Contains(job))
            : Assert.Single(package.GetRotations());
        return package.CreateRotation(info.RotationId).Freeze();
    }

    private static CombatFrame BuildSingleFrame(
        FrozenRotation frozen,
        JobId job,
        JobRole role,
        JobGaugePayload? gauge,
        byte level = 100,
        float distanceYalms = 2.0f,
        bool inCombat = true,
        bool targetInCombat = true,
        bool isMoving = false,
        long? countdownRemainingMs = null,
        CountdownLifecycleState countdownState = CountdownLifecycleState.Inactive,
        Func<ActionStateSnapshot, ActionStateSnapshot>? actionOverride = null)
    {
        return CollaborationRollbackAcrTests.BuildFrame(frozen, job, harness =>
        {
            harness.Entities[0] = harness.Entities[0] with
            {
                PositionYalms = new Vector3(0, 0, distanceYalms),
                IsBoss = true,
                InCombat = targetInCombat,
            };
            harness.Player = harness.Player!.Value with
            {
                Level = level,
                Role = role,
                InCombat = inCombat,
                IsMoving = isMoving,
            };
            harness.Encounter = harness.Encounter with
            {
                InCombat = inCombat,
                CombatElapsedMs = inCombat ? 5_000 : null,
                CountdownRemainingMs = countdownRemainingMs,
                CountdownState = countdownState,
                IsHighEndDuty = true,
                InBossBattle = true,
                SyncedLevel = level,
            };
            harness.Gauge = gauge;
        }, actionOverride: actionOverride);
    }

    private static JobGaugePayload? CreateComboGauge(JobId job) => job switch
    {
        JobId.RedMage => new(JobGaugeKind.RedMage, 1, null) { RedMage = new(40, 40, 1) },
        _ => JobCatalog.For(job)?.World.CreateGaugeModel().GetPayload(),
    };

    private static JobRole RoleForJob(JobId job) => job switch
    {
        JobId.Paladin or JobId.Warrior or JobId.DarkKnight or JobId.Gunbreaker or JobId.Gladiator or JobId.Marauder => JobRole.Tank,
        JobId.WhiteMage or JobId.Scholar or JobId.Astrologian or JobId.Sage or JobId.Conjurer => JobRole.Healer,
        JobId.Bard or JobId.Machinist or JobId.Dancer or JobId.Archer => JobRole.RangedDps,
        JobId.BlackMage or JobId.Summoner or JobId.RedMage or JobId.Pictomancer or JobId.BlueMage or JobId.Thaumaturge or JobId.Arcanist => JobRole.MagicDps,
        _ => JobRole.MeleeDps,
    };

    private static string PrimaryGcdResolverKey(FrozenRotation frozen) =>
        frozen.Resolvers.Single(r =>
            r.Lane == ResolverLane.Gcd
            && !r.Key.EndsWith("-window", StringComparison.Ordinal)
            && !r.Key.EndsWith("-enmity-gcd", StringComparison.Ordinal)).Key;

    internal sealed class HeadlessHotkeyInput : ICombatHotkeyInput
    {
        private static readonly HashSet<int> NoKeys = [];
        public HostInputState Capture(bool isPaused, bool inCombat) =>
            new(true, false, isPaused, inCombat, NoKeys, false, false, false);
    }

    private sealed class ReachableCombatFrame(CombatFrame inner) : ICombatFrame
    {
        public CombatFrameHeader Header => inner.Header;
        public PlayerSnapshot Player => inner.Player;
        public CurrentTargetSnapshot CurrentTarget => inner.CurrentTarget;
        public ReadOnlyMemory<PartyMemberSnapshot> Party => inner.Party;
        public ReadOnlyMemory<EntitySnapshot> Entities => inner.Entities;
        public ReadOnlyMemory<StatusSnapshot> Statuses => inner.Statuses;
        public JobGaugePayload? JobGauge => inner.JobGauge;
        public ReadOnlyMemory<ActionStateSnapshot> ActionStates => inner.ActionStates;
        public EncounterSnapshot Encounter => inner.Encounter;
        public ExecutionWindow ExecutionWindow => inner.ExecutionWindow;
        public CombatEventBatch Events => inner.Events;
        public ExecutionHistory ExecutionHistory => inner.ExecutionHistory;
        public PriorityRequestHistory PriorityRequestHistory => inner.PriorityRequestHistory;
        public TargetMemorySnapshot TargetMemory => inner.TargetMemory;
        public ActionStateIndex ActionIndex => inner.ActionIndex;
        public StatusIndex StatusIndex => inner.StatusIndex;
        public EntityIndex EntityIndex => inner.EntityIndex;
        public EnemyListSnapshot EnemyList => inner.EnemyList;
        public ReadOnlyMemory<BlockedTarget> BlockedTargets => inner.BlockedTargets;
        public AoeTargetingDecision AoeTargeting => inner.AoeTargeting;
        public bool AutoMitigationEnabled => inner.AutoMitigationEnabled;
        public bool BurstDisabled => inner.BurstDisabled;
        public bool AoeDisabled => inner.AoeDisabled;
        public bool HoldCasts => inner.HoldCasts;
        public bool? IsActionTargetReachable(ActionCatalogKey actionKey, ulong targetObjectId) => true;
    }

    private static ExecutionHistoryEntry InFlightManual(ActionCatalogEntry entry, long when, ExecutionOrigin origin) =>
        new(1, new(1, origin == ExecutionOrigin.HostManualExternal ? -1 : 1), null, entry.Key, entry.CanonicalId,
            1, BossId, null, when, ExecutionHistoryState.Submitted, ExecutionEvidenceKind.RequestAccepted)
        {
            Origin = origin,
        };

    private static ExecutionHistoryEntry Manual(ActionCatalogEntry entry, long when, ExecutionOrigin origin) =>
        new(1, new(1, origin == ExecutionOrigin.HostManualExternal ? -1 : 1), null, entry.Key, entry.CanonicalId,
            1, BossId, null, when, ExecutionHistoryState.Confirmed, ExecutionEvidenceKind.ActionEffect)
        {
            Origin = origin,
        };
}
