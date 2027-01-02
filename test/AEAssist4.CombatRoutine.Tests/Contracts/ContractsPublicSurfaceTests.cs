using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using System.Security.Cryptography;
using AEAssist4.CombatRoutine.Contracts;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

/// <summary>
/// Contracts v4 公开表面快照验收：
/// 1) 当前公开表面与基线逐行一致（任何增删改签名都必须显式审阅并更新基线）；
/// 2) record 合成成员被完整收录；
/// 3) 锁定 v4 破坏性切版（Current = 4, MinSupported = 4），确认遗留 Plan*/CustomOpenerStep/PrePull 表面已彻底移除，
///    且新 Opener IR / ManualInterventionSnapshot / Timeline v5 表面完整暴露。
/// </summary>
public sealed class ContractsPublicSurfaceTests
{
    private const string CurrentSurfaceResource = "AEAssist4.CombatRoutine.Tests.Assets.contracts-surface.CurrentContractsSurface.txt";
    private const string RegenerateCommand = "powershell -NoProfile -ExecutionPolicy Bypass -File test/AEAssist4.CombatRoutine.Tests/Assets/contracts-surface/generate-surface.ps1 -AssemblyPath Output/Release/AEAssist4/AEAssist4.CombatRoutine.Contracts.dll -OutputPath test/AEAssist4.CombatRoutine.Tests/Assets/contracts-surface/CurrentContractsSurface.txt";

    [Fact]
    public void CurrentPublicSurfaceMatchesBaselineLineByLine()
    {
        var expected = ContractsPublicSurface.ReadBaseline(ReadText(CurrentSurfaceResource));
        var actual = ContractsPublicSurface.Format(typeof(IRoutinePackage).Assembly);

        var missing = expected.Except(actual, StringComparer.Ordinal).ToArray();
        var added = actual.Except(expected, StringComparer.Ordinal).ToArray();
        if (missing.Length > 0 || added.Length > 0)
        {
            var detail = string.Join(Environment.NewLine, new[]
            {
                $"Contracts 公开表面与基线不一致：基线有而当前没有 {missing.Length} 行（删除/改签名），当前有而基线没有 {added.Length} 行（新增/改动）。",
                "若为预期内的加法演化或允许的版本常量变化，请审阅 diff 后显式刷新基线：",
                RegenerateCommand,
                "── 基线有、当前缺失/变更 ──",
                string.Join(Environment.NewLine, missing.Take(40)),
                "── 基线没有、当前新增/变更 ──",
                string.Join(Environment.NewLine, added.Take(40)),
            });
            Assert.Fail(detail);
        }

        Assert.NotEmpty(expected);
        Assert.True(expected.Length > 4000, $"表面基线行数异常（{expected.Length}），可能格式化器或嵌入资源损坏。");
    }

    [Fact]
    public void RecordGeneratedMembersAreIncludedInPublicSurface()
    {
        var surface = ContractsPublicSurface.Format(typeof(IRoutinePackage).Assembly);

        // 位置 record 的 Deconstruct、数组/结构相等与 <Clone>$；sealed record 的 private PrintMembers。
        Assert.Contains(surface, line => line.StartsWith("method|AEAssist4.CombatRoutine.Contracts.RotationInfo|public void Deconstruct(", StringComparison.Ordinal));
        Assert.Contains(surface, line => line.StartsWith("method|AEAssist4.CombatRoutine.Contracts.RotationInfo|public bool Equals(AEAssist4.CombatRoutine.Contracts.RotationInfo other)", StringComparison.Ordinal));
        Assert.Contains(surface, line => line.StartsWith("method|AEAssist4.CombatRoutine.Contracts.RotationInfo|public static bool op_Equality(", StringComparison.Ordinal));
        Assert.Contains(surface, line => line.StartsWith("method|AEAssist4.CombatRoutine.Contracts.RotationInfo|public AEAssist4.CombatRoutine.Contracts.RotationInfo <Clone>$()", StringComparison.Ordinal));
        Assert.Contains(surface, line => line.StartsWith("method|AEAssist4.CombatRoutine.Contracts.RotationInfo|private bool PrintMembers(System.Text.StringBuilder builder)", StringComparison.Ordinal));
        Assert.Contains(surface, line => line.StartsWith("method|AEAssist4.CombatRoutine.Contracts.WorldHints|public bool Equals(AEAssist4.CombatRoutine.Contracts.WorldHints other)", StringComparison.Ordinal));
        Assert.Contains(surface, line => line.StartsWith("method|AEAssist4.CombatRoutine.Contracts.WorldHints|private bool PrintMembers(System.Text.StringBuilder builder)", StringComparison.Ordinal));
        Assert.Contains(surface, line => line.StartsWith("method|AEAssist4.CombatRoutine.Contracts.CombatFrame|public void Deconstruct(", StringComparison.Ordinal));
        Assert.True(surface.Count(line => line.Contains("|private bool PrintMembers(System.Text.StringBuilder builder)", StringComparison.Ordinal)) >= 20,
            "record 生成的 PrintMembers 行数少于预期，表面格式化器可能漏收 private 合成成员。");
    }

    [Fact]
    public void V4ContractVersionAndBreakingCutoverAreLockedInPublicSurface()
    {
        var current = ContractsPublicSurface.Format(typeof(IRoutinePackage).Assembly);

        Assert.Equal(4, CombatRoutineContractVersion.Current);
        Assert.Equal(4, CombatRoutineContractVersion.MinSupported);

        Assert.Contains("field|AEAssist4.CombatRoutine.Contracts.CombatRoutineContractVersion|public const int Current = 4", current);
        Assert.Contains("field|AEAssist4.CombatRoutine.Contracts.CombatRoutineContractVersion|public const int MinSupported = 4", current);

        // 确认 v4 新增核心类型全部进入公开面。
        Assert.Contains("type|sealed class|AEAssist4.CombatRoutine.Contracts.OpenerProgram", current);
        Assert.Contains("type|sealed class|AEAssist4.CombatRoutine.Contracts.CountdownModule", current);
        Assert.Contains("type|sealed class|AEAssist4.CombatRoutine.Contracts.CombatOpeningModule", current);
        Assert.Contains("type|readonly struct|AEAssist4.CombatRoutine.Contracts.OpenerRuntimeSnapshot", current);
        Assert.Contains("type|readonly struct|AEAssist4.CombatRoutine.Contracts.ManualInterventionSnapshot", current);
        Assert.Contains("type|sealed class|AEAssist4.CombatRoutine.Contracts.TimelineOpenerOverrideSpec", current);
        Assert.Contains("type|interface|AEAssist4.CombatRoutine.Contracts.ITimelineOpenerBuilder", current);
        Assert.Contains("enumval|AEAssist4.CombatRoutine.Contracts.ExecutionOrigin|HostManualExternal = 7", current);
        Assert.Contains("field|AEAssist4.CombatRoutine.Contracts.TimelineDocumentValidator|public const int SupportedJobSchemaVersion = 5", current);

        // 确认 v4 破坏性清理的遗留类型与成员彻底消失。
        Assert.DoesNotContain(current, line => line.Contains("PlanDefinition", StringComparison.Ordinal));
        Assert.DoesNotContain(current, line => line.Contains("CustomOpenerStep", StringComparison.Ordinal));
        Assert.DoesNotContain(current, line => line.Contains("PrePullOpenMs", StringComparison.Ordinal));
        Assert.DoesNotContain(current, line => line.Contains("WithoutResolverFallback", StringComparison.Ordinal));
        Assert.DoesNotContain(current, line => line.Contains("RequestPlan", StringComparison.Ordinal));
        Assert.DoesNotContain(current, line => line.Contains("StructuredList", StringComparison.Ordinal));

        // 归一化规则仍只放过版本常量，不放过无关类型。
        Assert.Equal(
            "field|AEAssist4.CombatRoutine.Contracts.CombatRoutineContractVersion|public const int Current = *",
            ContractsPublicSurface.NormalizeForSubset("field|AEAssist4.CombatRoutine.Contracts.CombatRoutineContractVersion|public const int Current = 4"));
        Assert.NotEqual(
            "field|AEAssist4.CombatRoutine.Contracts.Other|public const int Current = *",
            ContractsPublicSurface.NormalizeForSubset("field|AEAssist4.CombatRoutine.Contracts.Other|public const int Current = 4"));
    }

    private static string ReadText(string resourceName)
    {
        using var stream = typeof(ContractsPublicSurfaceTests).Assembly.GetManifestResourceStream(resourceName)
            ?? throw new InvalidOperationException($"Missing embedded resource '{resourceName}'. Available: {string.Join(", ", typeof(ContractsPublicSurfaceTests).Assembly.GetManifestResourceNames())}");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
