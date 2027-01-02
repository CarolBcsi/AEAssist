using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.Scripting;

/// <summary>
/// 合并 <c>.job.json</c> 顶层 <c>"opener"</c> 声明与 <see cref="ITimelineJobScript"/> 的 <c>plan.Opener(...)</c> 声明，
/// 对同子模块、顶层模式或选项变体的冲突发射 <c>TLPL020</c>+ 诊断。
/// </summary>
public static class TimelineOpenerMerger
{
    /// <summary>
    /// 合并 JSON 与脚本两侧的起手覆写规格。
    /// 若无冲突且任一侧非空则返回合并后的 <see cref="TimelineOpenerOverrideSpec"/>；
    /// 若存在冲突则通过 <paramref name="diagnostics"/> 发射 <c>TLPL020</c>+ 错误诊断并返回 <see langword="null"/>。
    /// </summary>
    public static TimelineOpenerOverrideSpec? Merge(
        TimelineOpenerOverrideSpec? jsonOpener,
        TimelineOpenerOverrideSpec? scriptOpener,
        out IReadOnlyList<TimelinePlanDiagnostic> diagnostics,
        TimelineSourceSpan? scriptSpan = null,
        string? jsonOrigin = null)
    {
        if (jsonOpener is null && scriptOpener is null)
        {
            diagnostics = [];
            return null;
        }

        if (jsonOpener is null)
        {
            diagnostics = [];
            return scriptOpener;
        }

        if (scriptOpener is null)
        {
            diagnostics = [];
            return jsonOpener;
        }

        var diagList = new List<TimelinePlanDiagnostic>();
        var span = scriptSpan ?? new TimelineSourceSpan(string.IsNullOrWhiteSpace(jsonOrigin) ? "<timeline>" : jsonOrigin, 1, 1);

        var merged = MergeTwoSpecs(
            jsonOpener,
            scriptOpener,
            leftSourceLabel: ".job.json",
            rightSourceLabel: "ITimelineJobScript",
            variantContext: null,
            span,
            diagList);

        diagnostics = diagList;
        return diagList.Any(static d => d.Severity == TimelinePlanDiagnosticSeverity.Error)
            ? null
            : merged;
    }

    internal static TimelineOpenerOverrideSpec? MergeTwoSpecs(
        TimelineOpenerOverrideSpec left,
        TimelineOpenerOverrideSpec right,
        string leftSourceLabel,
        string rightSourceLabel,
        string? variantContext,
        TimelineSourceSpan span,
        List<TimelinePlanDiagnostic> diagnostics)
    {
        var baseMerged = MergeBaseWithoutVariants(
            left,
            right,
            leftSourceLabel,
            rightSourceLabel,
            variantContext,
            span,
            diagnostics);

        string? mergedOptionKey = null;
        if (left.OptionKey is not null && right.OptionKey is not null)
        {
            if (!string.Equals(left.OptionKey, right.OptionKey, StringComparison.Ordinal))
            {
                AddError(
                    diagnostics,
                    "TLPL022",
                    $"Conflicting opener optionKey between {leftSourceLabel} ('{left.OptionKey}') and {rightSourceLabel} ('{right.OptionKey}').",
                    span);
            }
            else
            {
                mergedOptionKey = right.OptionKey;
            }
        }
        else
        {
            mergedOptionKey = right.OptionKey ?? left.OptionKey;
        }

        IReadOnlyList<TimelineOpenerVariantOverride>? mergedVariants = null;
        if (left.Variants.Count > 0 || right.Variants.Count > 0)
        {
            var variantList = new List<TimelineOpenerVariantOverride>(left.Variants.Count + right.Variants.Count);
            var indexByValue = new Dictionary<string, int>(StringComparer.Ordinal);

            for (var i = 0; i < left.Variants.Count; i++)
            {
                var v = left.Variants[i];
                indexByValue[v.OptionValue] = variantList.Count;
                variantList.Add(v);
            }

            for (var i = 0; i < right.Variants.Count; i++)
            {
                var rv = right.Variants[i];
                if (indexByValue.TryGetValue(rv.OptionValue, out var existingIdx))
                {
                    var lv = variantList[existingIdx];
                    var mergedVariantSpec = MergeBaseWithoutVariants(
                        lv.Spec,
                        rv.Spec,
                        leftSourceLabel,
                        rightSourceLabel,
                        variantContext: rv.OptionValue,
                        span,
                        diagnostics);
                    if (mergedVariantSpec is not null)
                        variantList[existingIdx] = new TimelineOpenerVariantOverride(rv.OptionValue, mergedVariantSpec);
                }
                else
                {
                    indexByValue[rv.OptionValue] = variantList.Count;
                    variantList.Add(rv);
                }
            }

            mergedVariants = Array.AsReadOnly(variantList.ToArray());
        }

        if (baseMerged is null)
            return null;

        return new TimelineOpenerOverrideSpec(
            baseMerged.Mode,
            baseMerged.PresetId,
            mergedOptionKey,
            right.DisplayName ?? left.DisplayName,
            baseMerged.Countdown,
            baseMerged.CombatOpening,
            mergedVariants);
    }

    internal static TimelineOpenerOverrideSpec? MergeBaseWithoutVariants(
        TimelineOpenerOverrideSpec left,
        TimelineOpenerOverrideSpec right,
        string leftSourceLabel,
        string rightSourceLabel,
        string? variantContext,
        TimelineSourceSpan span,
        List<TimelinePlanDiagnostic> diagnostics)
    {
        var scopeSuffix = string.IsNullOrEmpty(variantContext) ? string.Empty : $" (variant '{variantContext}')";

        if (IsNoOpInherit(left))
            return right with { DisplayName = right.DisplayName ?? left.DisplayName };

        if (IsNoOpInherit(right))
            return left with { DisplayName = right.DisplayName ?? left.DisplayName };

        var leftWhole = left.Mode is TimelineOpenerOverrideMode.None or TimelineOpenerOverrideMode.SelectPreset;
        var rightWhole = right.Mode is TimelineOpenerOverrideMode.None or TimelineOpenerOverrideMode.SelectPreset;
        if (leftWhole || rightWhole)
        {
            AddError(
                diagnostics,
                "TLPL020",
                $"Conflicting opener override{scopeSuffix}: {leftSourceLabel} specifies mode '{left.Mode}' while {rightSourceLabel} specifies mode '{right.Mode}'.",
                span);
            return null;
        }

        var leftDefinesCountdown = DefinesCountdown(left);
        var rightDefinesCountdown = DefinesCountdown(right);
        var hasConflict = false;

        if (leftDefinesCountdown && rightDefinesCountdown)
        {
            AddError(
                diagnostics,
                "TLPL020",
                $"Conflicting opener countdown override{scopeSuffix}: both {leftSourceLabel} and {rightSourceLabel} override the countdown submodule.",
                span);
            hasConflict = true;
        }

        var leftDefinesOpening = DefinesCombatOpening(left);
        var rightDefinesOpening = DefinesCombatOpening(right);
        if (leftDefinesOpening && rightDefinesOpening)
        {
            AddError(
                diagnostics,
                "TLPL020",
                $"Conflicting opener combatOpening override{scopeSuffix}: both {leftSourceLabel} and {rightSourceLabel} override the combatOpening submodule.",
                span);
            hasConflict = true;
        }

        if (hasConflict)
            return null;

        var mergedCountdown = rightDefinesCountdown
            ? NormalizeReplaceAllNullCountdown(right)
            : leftDefinesCountdown
                ? NormalizeReplaceAllNullCountdown(left)
                : right.Countdown ?? left.Countdown;

        var mergedOpening = rightDefinesOpening
            ? NormalizeReplaceAllNullOpening(right)
            : leftDefinesOpening
                ? NormalizeReplaceAllNullOpening(left)
                : right.CombatOpening ?? left.CombatOpening;

        var mergedMode = InferCombinedMode(mergedCountdown, mergedOpening);
        return new TimelineOpenerOverrideSpec(
            mergedMode,
            PresetId: null,
            OptionKey: null,
            DisplayName: right.DisplayName ?? left.DisplayName,
            Countdown: mergedCountdown,
            CombatOpening: mergedOpening,
            Variants: null);
    }

    internal static TimelineOpenerOverrideMode InferCombinedMode(
        TimelineCountdownPartOverride? countdown,
        TimelineCombatOpeningPartOverride? combatOpening)
    {
        if (countdown is not null
            && combatOpening is not null
            && countdown.Mode is TimelineOpenerPartMode.Custom or TimelineOpenerPartMode.None
            && combatOpening.Mode is TimelineOpenerPartMode.Custom or TimelineOpenerPartMode.None)
        {
            return TimelineOpenerOverrideMode.ReplaceAll;
        }

        return TimelineOpenerOverrideMode.OverrideParts;
    }

    private static bool IsNoOpInherit(TimelineOpenerOverrideSpec spec)
        => spec.Mode == TimelineOpenerOverrideMode.Inherit
           && spec.Countdown is null
           && spec.CombatOpening is null
           && spec.PresetId is null;

    private static bool DefinesCountdown(TimelineOpenerOverrideSpec spec)
        => spec.Mode == TimelineOpenerOverrideMode.ReplaceAll
           || (spec.Countdown is not null && spec.Countdown.Mode != TimelineOpenerPartMode.Inherit);

    private static bool DefinesCombatOpening(TimelineOpenerOverrideSpec spec)
        => spec.Mode == TimelineOpenerOverrideMode.ReplaceAll
           || (spec.CombatOpening is not null && spec.CombatOpening.Mode != TimelineOpenerPartMode.Inherit);

    private static TimelineCountdownPartOverride NormalizeReplaceAllNullCountdown(TimelineOpenerOverrideSpec spec)
        => spec.Countdown ?? new TimelineCountdownPartOverride(TimelineOpenerPartMode.None);

    private static TimelineCombatOpeningPartOverride NormalizeReplaceAllNullOpening(TimelineOpenerOverrideSpec spec)
        => spec.CombatOpening ?? new TimelineCombatOpeningPartOverride(TimelineOpenerPartMode.None);

    private static void AddError(
        List<TimelinePlanDiagnostic> diagnostics,
        string code,
        string message,
        TimelineSourceSpan span)
        => diagnostics.Add(new TimelinePlanDiagnostic(
            TimelinePlanDiagnosticSeverity.Error,
            code,
            message,
            span.RelativePath,
            span.StartLine,
            span.EndLine));
}
