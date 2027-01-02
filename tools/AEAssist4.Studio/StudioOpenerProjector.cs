using System.Text.Json;
using System.Text.Json.Serialization;
using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.Studio;

/// <summary>
/// 将 <c>.job.json</c> schema v5 声明式 <c>opener</c> 规格投影为与 <c>JobPlanProjection.opener</c>
/// 同构的前端甘特图 JSON 契约，并优先透传校验器 <c>parse-job</c> 产出的 <c>projection.opener</c>。
/// </summary>
internal static class StudioOpenerProjector
{
    private const long DefaultGcdMs = 2_500;
    private const long DefaultOgcdOffsetMs = 700;
    private const long DefaultDynamicPrecastEstimateMs = 1_500;
    private const long DefaultAfterPreviousDelayMs = 1_000;

    private static readonly JsonSerializerOptions SerializerOptions = new(JsonSerializerDefaults.Web);

    internal sealed record OpenerProjectionDto(
        [property: JsonPropertyName("mode")] string Mode,
        [property: JsonPropertyName("presetId")] string? PresetId,
        [property: JsonPropertyName("optionKey")] string? OptionKey,
        [property: JsonPropertyName("maxCountdownMs")] long MaxCountdownMs,
        [property: JsonPropertyName("estimatedCombatOpeningMs")] long EstimatedCombatOpeningMs,
        [property: JsonPropertyName("countdownTiers")] IReadOnlyList<CountdownTierDto> CountdownTiers,
        [property: JsonPropertyName("combatOpeningSteps")] IReadOnlyList<CombatOpeningStepDto> CombatOpeningSteps,
        [property: JsonPropertyName("sourceSpan")] object? SourceSpan);

    internal sealed record CountdownTierDto(
        [property: JsonPropertyName("id")] string Id,
        [property: JsonPropertyName("minStartCountdownMs")] long MinStartCountdownMs,
        [property: JsonPropertyName("maxStartCountdownMs")] long? MaxStartCountdownMs,
        [property: JsonPropertyName("steps")] IReadOnlyList<CountdownStepDto> Steps);

    internal sealed record CountdownStepDto(
        [property: JsonPropertyName("stepId")] string StepId,
        [property: JsonPropertyName("actionLabel")] string ActionLabel,
        [property: JsonPropertyName("triggerKind")] string TriggerKind,
        [property: JsonPropertyName("offsetMs")] long OffsetMs,
        [property: JsonPropertyName("expireOffsetMs")] long? ExpireOffsetMs,
        [property: JsonPropertyName("isPullInitiator")] bool IsPullInitiator);

    internal sealed record CombatOpeningStepDto(
        [property: JsonPropertyName("index")] int Index,
        [property: JsonPropertyName("stepId")] string StepId,
        [property: JsonPropertyName("actionLabel")] string ActionLabel,
        [property: JsonPropertyName("lane")] string Lane,
        [property: JsonPropertyName("estimatedOffsetMs")] long EstimatedOffsetMs,
        [property: JsonPropertyName("weave")] string Weave,
        [property: JsonPropertyName("gcdAnchor")] int? GcdAnchor);

    /// <summary>
    /// 优先返回 <c>parse-job</c> 投影中的 <c>opener</c>；若缺失则直接从 <c>.job.json</c> 顶层 <c>opener</c> 块解析投影。
    /// </summary>
    public static JsonElement? TryResolveOpenerProjection(
        JsonElement jobRoot,
        JsonElement? validatorProjection,
        string origin)
    {
        if (validatorProjection is { ValueKind: JsonValueKind.Object } proj
            && proj.TryGetProperty("opener", out var projectedOpener)
            && projectedOpener.ValueKind == JsonValueKind.Object)
        {
            return projectedOpener.Clone();
        }

        if (jobRoot.ValueKind == JsonValueKind.Object
            && jobRoot.TryGetProperty("opener", out var openerEl)
            && openerEl.ValueKind == JsonValueKind.Object)
        {
            var spec = TimelineOpenerSpecReader.Read(openerEl, origin);
            var dto = Project(spec);
            return JsonSerializer.SerializeToElement(dto, SerializerOptions);
        }

        return null;
    }

    /// <summary>将契约侧 <see cref="TimelineOpenerOverrideSpec"/> 投影为标准 <c>projection.opener</c> 对象。</summary>
    public static OpenerProjectionDto Project(TimelineOpenerOverrideSpec spec)
    {
        ArgumentNullException.ThrowIfNull(spec);

        var mode = spec.Mode switch
        {
            TimelineOpenerOverrideMode.ReplaceAll => "custom",
            TimelineOpenerOverrideMode.OverrideParts => "override_parts",
            TimelineOpenerOverrideMode.SelectPreset => "preset",
            TimelineOpenerOverrideMode.Inherit => "inherit",
            TimelineOpenerOverrideMode.None => "none",
            _ => "inherit",
        };

        var presetId = spec.PresetId
            ?? spec.Countdown?.PresetId
            ?? spec.CombatOpening?.PresetId;

        var tiers = new List<CountdownTierDto>();
        var maxCountdownMs = 0L;
        if (spec.Countdown?.CustomModule is { Tracks.Count: > 0 } countdown)
        {
            foreach (var track in countdown.Tracks)
            {
                var stepDtos = new List<CountdownStepDto>(track.Steps.Count);
                var prevOffsetMs = -track.MinStartCountdownMs;
                foreach (var step in track.Steps)
                {
                    var offsetMs = EstimateCountdownOffsetMs(step, prevOffsetMs);
                    long? expireOffsetMs = step.ExpireBelowRemainingMs > 0
                        ? -step.ExpireBelowRemainingMs
                        : null;
                    stepDtos.Add(new CountdownStepDto(
                        step.StepId,
                        FormatActionLabel(step.Action),
                        FormatTriggerKind(step.TriggerKind),
                        offsetMs,
                        expireOffsetMs,
                        step.IsPullInitiator));
                    prevOffsetMs = offsetMs;
                    if (-offsetMs > maxCountdownMs)
                        maxCountdownMs = -offsetMs;
                }

                if (track.MinStartCountdownMs > maxCountdownMs)
                    maxCountdownMs = track.MinStartCountdownMs;

                tiers.Add(new CountdownTierDto(
                    track.TrackId,
                    track.MinStartCountdownMs,
                    track.MaxStartCountdownMs,
                    stepDtos));
            }
        }

        var openingSteps = new List<CombatOpeningStepDto>();
        var estimatedCombatOpeningMs = 0L;
        if (spec.CombatOpening?.CustomModule is { Steps.Count: > 0 } opening)
        {
            var gcdCursorMs = 0L;
            var ogcdSlotInGcd = 0;
            for (var i = 0; i < opening.Steps.Count; i++)
            {
                var step = opening.Steps[i];
                var lane = ClassifyOpeningLane(step);
                long estimatedOffsetMs;
                if (lane == "gcd")
                {
                    estimatedOffsetMs = step.GcdAnchor is { } anchor && anchor >= 0
                        ? anchor * DefaultGcdMs
                        : gcdCursorMs;
                    gcdCursorMs = Math.Max(gcdCursorMs, estimatedOffsetMs) + DefaultGcdMs;
                    ogcdSlotInGcd = 0;
                }
                else
                {
                    var baseGcdMs = step.GcdAnchor is { } anchor && anchor >= 0
                        ? anchor * DefaultGcdMs
                        : Math.Max(0L, gcdCursorMs - DefaultGcdMs);
                    var weaveAdvanceMs = step.Weave == WeaveTiming.SecondHalf
                        ? DefaultGcdMs - 800
                        : DefaultOgcdOffsetMs * (ogcdSlotInGcd + 1);
                    estimatedOffsetMs = baseGcdMs + Math.Min(DefaultGcdMs - 300, weaveAdvanceMs);
                    ogcdSlotInGcd++;
                }

                openingSteps.Add(new CombatOpeningStepDto(
                    i,
                    step.StepId,
                    FormatActionLabel(step.Action),
                    lane,
                    estimatedOffsetMs,
                    FormatWeave(step.Weave),
                    step.GcdAnchor));

                var stepEndMs = estimatedOffsetMs + (lane == "gcd" ? DefaultGcdMs : DefaultOgcdOffsetMs);
                if (stepEndMs > estimatedCombatOpeningMs)
                    estimatedCombatOpeningMs = stepEndMs;
            }
        }

        return new OpenerProjectionDto(
            mode,
            presetId,
            spec.OptionKey,
            maxCountdownMs,
            estimatedCombatOpeningMs,
            tiers,
            openingSteps,
            SourceSpan: null);
    }

    private static long EstimateCountdownOffsetMs(CountdownStep step, long prevOffsetMs) =>
        step.TriggerKind switch
        {
            CountdownTriggerKind.FixedWindow => -Math.Max(0L, step.TriggerAtRemainingMs),
            CountdownTriggerKind.DynamicPrecast => step.TriggerAtRemainingMs > 0
                ? -(step.TriggerAtRemainingMs + Math.Max(0L, step.SafetyMarginMs))
                : -(DefaultDynamicPrecastEstimateMs + Math.Max(0L, step.SafetyMarginMs)),
            CountdownTriggerKind.AfterPreviousStep => Math.Min(
                0L,
                prevOffsetMs + Math.Max(DefaultAfterPreviousDelayMs, step.TriggerAtRemainingMs)),
            CountdownTriggerKind.AtPull => -Math.Max(0L, step.TriggerAtRemainingMs),
            _ => -Math.Max(0L, step.TriggerAtRemainingMs),
        };

    private static string FormatTriggerKind(CountdownTriggerKind kind) =>
        kind switch
        {
            CountdownTriggerKind.FixedWindow => "fixed_window",
            CountdownTriggerKind.DynamicPrecast => "dynamic_precast",
            CountdownTriggerKind.AfterPreviousStep => "after_previous_step",
            CountdownTriggerKind.AtPull => "at_pull",
            _ => "fixed_window",
        };

    private static string ClassifyOpeningLane(OpeningStep step)
    {
        if (step.Action.Kind == OpenerActionRefKind.Potion)
            return "potion";
        if (step.Action.Kind == OpenerActionRefKind.Command)
        {
            return string.Equals(step.Action.CommandName, FrameworkHostCommands.Potion, StringComparison.OrdinalIgnoreCase)
                ? "potion"
                : "ogcd";
        }
        if (step.DelayUntilGcdRemainingMs.HasValue
            || step.Weave != WeaveTiming.Asap)
            return "ogcd";
        return "gcd";
    }

    private static string FormatWeave(WeaveTiming weave) =>
        weave switch
        {
            WeaveTiming.Asap => "asap",
            WeaveTiming.SecondHalf => "second_half",
            _ => weave.ToString().ToLowerInvariant(),
        };

    private static string FormatActionLabel(OpenerActionRef action) =>
        action.Kind switch
        {
            OpenerActionRefKind.ActionCatalogKey => string.IsNullOrWhiteSpace(action.ActionKey.Value)
                ? "Action"
                : action.ActionKey.Value,
            OpenerActionRefKind.Command => string.IsNullOrWhiteSpace(action.CommandName)
                ? "Command"
                : action.CommandName,
            OpenerActionRefKind.Potion => "Potion",
            OpenerActionRefKind.RawActionId => $"#{action.RawActionId}",
            _ => "Action",
        };
}
