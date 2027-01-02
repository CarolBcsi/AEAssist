using System.Text.Json;

namespace AEAssist4.CombatRoutine.Contracts;

/// <summary>
/// 声明式起手 JSON（<c>.job.json</c> schema v5 <c>"opener"</c> 块及宿主用户自定义起手文件）的纯 BCL 解析与结构校验器；
/// 任何语法或结构非法统一抛 <see cref="FormatException"/>。
/// </summary>
public static class TimelineOpenerSpecReader
{
    private static readonly string[] RootProperties =
    [
        "mode",
        "presetId",
        "optionKey",
        "displayName",
        "countdown",
        "combatOpening",
        "variants",
    ];

    private static readonly string[] CountdownPartProperties =
    [
        "mode",
        "presetId",
        "tracks",
    ];

    private static readonly string[] CountdownTrackProperties =
    [
        "trackId",
        "minStartCountdownMs",
        "maxStartCountdownMs",
        "steps",
    ];

    private static readonly string[] CountdownStepProperties =
    [
        "stepId",
        "action",
        "triggerKind",
        "triggerAtRemainingMs",
        "expireBelowRemainingMs",
        "safetyMarginMs",
        "target",
        "condition",
        "isPullInitiator",
        "failurePolicy",
        "maxRetries",
    ];

    private static readonly string[] CombatOpeningPartProperties =
    [
        "mode",
        "presetId",
        "steps",
        "fallbackMode",
        "defaultManualDeviation",
        "maxDurationMs",
        "earlyPullEntryStepIndex",
        "maxMechanicsYieldMs",
        "maxPauseInsertedGcds",
    ];

    private static readonly string[] OpeningStepProperties =
    [
        "stepId",
        "action",
        "fallbackAction",
        "weave",
        "delayUntilGcdRemainingMs",
        "target",
        "gcdAnchor",
        "holdGcdCycle",
        "condition",
        "mechanicsYield",
        "manualDeviation",
        "failurePolicy",
        "maxRetries",
        "stepTimeoutMs",
    ];

    private static readonly string[] ActionRefProperties =
    [
        "kind",
        "actionKey",
        "commandName",
        "rawActionId",
    ];

    private static readonly string[] TargetSpecProperties =
    [
        "kind",
        "partySlot",
    ];

    private static readonly string[] ConditionProperties =
    [
        "kind",
        "statusId",
        "actionKey",
        "threshold",
        "settingKey",
    ];

    /// <summary>解析并校验一段独立起手 JSON 文本。</summary>
    public static TimelineOpenerOverrideSpec Read(string json, string origin = "<inline>")
    {
        ArgumentNullException.ThrowIfNull(json);
        ArgumentNullException.ThrowIfNull(origin);

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(json);
        }
        catch (JsonException exception)
        {
            throw new FormatException($"{origin}: invalid opener JSON: {exception.Message}", exception);
        }

        using (document)
        {
            return Read(document.RootElement, origin);
        }
    }

    /// <summary>解析并校验已读取的 <c>"opener"</c> <see cref="JsonElement"/> 对象。</summary>
    public static TimelineOpenerOverrideSpec Read(JsonElement element, string origin = "<inline>")
    {
        ArgumentNullException.ThrowIfNull(origin);
        return ReadCore(element, origin, "opener", allowVariants: true);
    }

    private static TimelineOpenerOverrideSpec ReadCore(
        JsonElement element,
        string origin,
        string path,
        bool allowVariants)
    {
        if (element.ValueKind != JsonValueKind.Object)
            throw new FormatException($"{origin}: {path} must be a JSON object.");

        EnsureOnlyProperties(element, origin, path, RootProperties);

        var modeText = ReadRequiredString(element, "mode", origin, path);
        var mode = ParseOverrideMode(modeText, origin, $"{path}.mode");

        var presetId = ReadOptionalNonBlankString(element, "presetId", origin, path);
        var optionKey = ReadOptionalNonBlankString(element, "optionKey", origin, path);
        var displayName = ReadOptionalNonBlankString(element, "displayName", origin, path);

        var hasCountdown = element.TryGetProperty("countdown", out var countdownEl) && countdownEl.ValueKind != JsonValueKind.Null;
        var hasCombatOpening = element.TryGetProperty("combatOpening", out var openingEl) && openingEl.ValueKind != JsonValueKind.Null;
        var hasVariants = element.TryGetProperty("variants", out var variantsEl) && variantsEl.ValueKind != JsonValueKind.Null;

        if (!allowVariants && (optionKey is not null || hasVariants))
            throw new FormatException($"{origin}: {path} nested variant cannot declare optionKey or variants.");

        if (hasVariants && optionKey is null)
            throw new FormatException($"{origin}: {path}.variants requires top-level optionKey.");

        TimelineCountdownPartOverride? countdown = null;
        TimelineCombatOpeningPartOverride? combatOpening = null;

        switch (mode)
        {
            case TimelineOpenerOverrideMode.SelectPreset:
                if (presetId is null)
                    throw new FormatException($"{origin}: {path}.presetId is required when mode is 'select_preset'.");
                if (hasCountdown || hasCombatOpening)
                    throw new FormatException($"{origin}: {path} cannot specify countdown or combatOpening when mode is 'select_preset'.");
                break;

            case TimelineOpenerOverrideMode.None:
            case TimelineOpenerOverrideMode.Inherit:
                if (presetId is not null || hasCountdown || hasCombatOpening)
                    throw new FormatException($"{origin}: {path} cannot specify presetId, countdown, or combatOpening when mode is '{modeText}'.");
                break;

            case TimelineOpenerOverrideMode.ReplaceAll:
                if (!hasCountdown && !hasCombatOpening)
                    throw new FormatException($"{origin}: {path} requires countdown and/or combatOpening when mode is 'replace_all'.");
                if (hasCountdown)
                {
                    countdown = ReadCountdownPart(countdownEl, origin, $"{path}.countdown", defaultMode: TimelineOpenerPartMode.Custom);
                    if (countdown.Mode is not (TimelineOpenerPartMode.Custom or TimelineOpenerPartMode.None))
                        throw new FormatException($"{origin}: {path}.countdown.mode must be 'custom' or 'none' in replace_all mode.");
                }
                if (hasCombatOpening)
                {
                    combatOpening = ReadCombatOpeningPart(openingEl, origin, $"{path}.combatOpening", defaultMode: TimelineOpenerPartMode.Custom);
                    if (combatOpening.Mode is not (TimelineOpenerPartMode.Custom or TimelineOpenerPartMode.None))
                        throw new FormatException($"{origin}: {path}.combatOpening.mode must be 'custom' or 'none' in replace_all mode.");
                }
                break;

            case TimelineOpenerOverrideMode.OverrideParts:
                if (!hasCountdown && !hasCombatOpening)
                    throw new FormatException($"{origin}: {path} requires countdown and/or combatOpening when mode is 'override_parts'.");
                if (hasCountdown)
                    countdown = ReadCountdownPart(countdownEl, origin, $"{path}.countdown", defaultMode: null);
                if (hasCombatOpening)
                    combatOpening = ReadCombatOpeningPart(openingEl, origin, $"{path}.combatOpening", defaultMode: null);
                break;
        }

        IReadOnlyList<TimelineOpenerVariantOverride>? variants = null;
        if (hasVariants)
        {
            if (variantsEl.ValueKind != JsonValueKind.Object)
                throw new FormatException($"{origin}: {path}.variants must be a JSON object mapping option values to opener specs.");

            var variantList = new List<TimelineOpenerVariantOverride>();
            var seenValues = new HashSet<string>(StringComparer.Ordinal);
            foreach (var prop in variantsEl.EnumerateObject())
            {
                if (string.IsNullOrWhiteSpace(prop.Name))
                    throw new FormatException($"{origin}: {path}.variants contains a blank option value key.");
                if (!seenValues.Add(prop.Name))
                    throw new FormatException($"{origin}: {path}.variants contains duplicate option value '{prop.Name}'.");

                var variantSpec = ReadCore(prop.Value, origin, $"{path}.variants.{prop.Name}", allowVariants: false);
                variantList.Add(new TimelineOpenerVariantOverride(prop.Name, variantSpec));
            }

            if (variantList.Count == 0)
                throw new FormatException($"{origin}: {path}.variants must not be empty.");

            variants = Array.AsReadOnly(variantList.ToArray());
        }

        return new TimelineOpenerOverrideSpec(
            mode,
            presetId,
            optionKey,
            displayName,
            countdown,
            combatOpening,
            variants);
    }

    private static TimelineCountdownPartOverride ReadCountdownPart(
        JsonElement element,
        string origin,
        string path,
        TimelineOpenerPartMode? defaultMode)
    {
        if (element.ValueKind != JsonValueKind.Object)
            throw new FormatException($"{origin}: {path} must be a JSON object.");

        EnsureOnlyProperties(element, origin, path, CountdownPartProperties);

        TimelineOpenerPartMode partMode;
        if (element.TryGetProperty("mode", out var modeEl) && modeEl.ValueKind != JsonValueKind.Null)
        {
            if (modeEl.ValueKind != JsonValueKind.String || modeEl.GetString() is not { Length: > 0 } raw)
                throw new FormatException($"{origin}: {path}.mode must be a non-empty string.");
            partMode = ParsePartMode(raw, origin, $"{path}.mode");
        }
        else if (defaultMode.HasValue)
        {
            partMode = defaultMode.Value;
        }
        else
        {
            throw new FormatException($"{origin}: {path}.mode is required.");
        }

        var presetId = ReadOptionalNonBlankString(element, "presetId", origin, path);
        var hasTracks = element.TryGetProperty("tracks", out var tracksEl) && tracksEl.ValueKind != JsonValueKind.Null;

        return partMode switch
        {
            TimelineOpenerPartMode.Preset => presetId is not null && !hasTracks
                ? new TimelineCountdownPartOverride(partMode, PresetId: presetId)
                : throw new FormatException($"{origin}: {path} in 'preset' mode requires presetId and must not include tracks."),
            TimelineOpenerPartMode.Custom => hasTracks && presetId is null
                ? new TimelineCountdownPartOverride(partMode, CustomModule: ReadCountdownModule(tracksEl, origin, $"{path}.tracks"))
                : throw new FormatException($"{origin}: {path} in 'custom' mode requires tracks and must not include presetId."),
            TimelineOpenerPartMode.Inherit or TimelineOpenerPartMode.None => presetId is null && !hasTracks
                ? new TimelineCountdownPartOverride(partMode)
                : throw new FormatException($"{origin}: {path} in '{partMode}' mode cannot include presetId or tracks."),
            _ => throw new FormatException($"{origin}: {path}.mode is invalid.")
        };
    }

    private static CountdownModule ReadCountdownModule(JsonElement tracksEl, string origin, string path)
    {
        if (tracksEl.ValueKind != JsonValueKind.Array)
            throw new FormatException($"{origin}: {path} must be an array.");

        var count = tracksEl.GetArrayLength();
        var tracks = new CountdownTrack[count];
        var trackIds = new HashSet<string>(StringComparer.Ordinal);
        var index = 0;

        foreach (var item in tracksEl.EnumerateArray())
        {
            var itemPath = $"{path}[{index}]";
            if (item.ValueKind != JsonValueKind.Object)
                throw new FormatException($"{origin}: {itemPath} must be an object.");

            EnsureOnlyProperties(item, origin, itemPath, CountdownTrackProperties);

            var trackId = ReadRequiredString(item, "trackId", origin, itemPath);
            if (!trackIds.Add(trackId))
                throw new FormatException($"{origin}: duplicate countdown trackId '{trackId}'.");

            var minMs = ReadRequiredNonNegativeInt64(item, "minStartCountdownMs", origin, itemPath);
            var maxMs = ReadOptionalNonNegativeInt64(item, "maxStartCountdownMs", origin, itemPath);
            if (maxMs.HasValue && maxMs.Value < minMs)
                throw new FormatException($"{origin}: {itemPath}.maxStartCountdownMs must be >= minStartCountdownMs.");

            if (!item.TryGetProperty("steps", out var stepsEl) || stepsEl.ValueKind != JsonValueKind.Array)
                throw new FormatException($"{origin}: {itemPath}.steps must be an array.");

            var steps = ReadCountdownSteps(stepsEl, origin, $"{itemPath}.steps");
            tracks[index] = new CountdownTrack(trackId, minMs, maxMs, steps);
            index++;
        }

        ValidateCountdownTracksMonotonicity(tracks, origin, path);
        return new CountdownModule(tracks);
    }

    internal static void ValidateCountdownTracksMonotonicity(
        IReadOnlyList<CountdownTrack> tracks,
        string origin,
        string path)
    {
        if (tracks.Count <= 1)
            return;

        int? direction = null;
        for (var i = 1; i < tracks.Count; i++)
        {
            var prev = tracks[i - 1];
            var curr = tracks[i];
            if (curr.MinStartCountdownMs == prev.MinStartCountdownMs)
                throw new FormatException($"{origin}: {path} tracks '{prev.TrackId}' and '{curr.TrackId}' share duplicate minStartCountdownMs ({curr.MinStartCountdownMs}).");

            var stepDir = curr.MinStartCountdownMs > prev.MinStartCountdownMs ? 1 : -1;
            if (direction is null)
            {
                direction = stepDir;
            }
            else if (direction.Value != stepDir)
            {
                throw new FormatException($"{origin}: {path} tracks must be ordered strictly monotonically by minStartCountdownMs.");
            }

            var low = stepDir > 0 ? prev : curr;
            var high = stepDir > 0 ? curr : prev;
            if (low.MaxStartCountdownMs.HasValue && low.MaxStartCountdownMs.Value >= high.MinStartCountdownMs)
            {
                throw new FormatException(
                    $"{origin}: {path} tracks '{low.TrackId}' and '{high.TrackId}' have overlapping countdown ranges.");
            }
        }
    }

    private static CountdownStep[] ReadCountdownSteps(JsonElement stepsEl, string origin, string path)
    {
        var steps = new CountdownStep[stepsEl.GetArrayLength()];
        var stepIds = new HashSet<string>(StringComparer.Ordinal);
        var index = 0;

        foreach (var item in stepsEl.EnumerateArray())
        {
            var itemPath = $"{path}[{index}]";
            if (item.ValueKind != JsonValueKind.Object)
                throw new FormatException($"{origin}: {itemPath} must be an object.");

            EnsureOnlyProperties(item, origin, itemPath, CountdownStepProperties);

            var stepId = ReadRequiredString(item, "stepId", origin, itemPath);
            if (!stepIds.Add(stepId))
                throw new FormatException($"{origin}: duplicate countdown stepId '{stepId}'.");

            if (!item.TryGetProperty("action", out var actionEl))
                throw new FormatException($"{origin}: {itemPath}.action is required.");
            var action = ReadActionRef(actionEl, origin, $"{itemPath}.action");

            var triggerKind = ParseTriggerKind(ReadRequiredString(item, "triggerKind", origin, itemPath), origin, $"{itemPath}.triggerKind");
            var triggerAtMs = ReadOptionalNonNegativeInt64(item, "triggerAtRemainingMs", origin, itemPath) ?? 0;
            var expireBelowMs = ReadOptionalNonNegativeInt64(item, "expireBelowRemainingMs", origin, itemPath) ?? 0;
            var safetyMarginMs = ReadOptionalNonNegativeInt64(item, "safetyMarginMs", origin, itemPath) ?? 100;

            if (triggerKind == CountdownTriggerKind.FixedWindow && expireBelowMs > triggerAtMs)
                throw new FormatException($"{origin}: {itemPath}.expireBelowRemainingMs must be <= triggerAtRemainingMs for FixedWindow.");

            var target = item.TryGetProperty("target", out var targetEl) && targetEl.ValueKind != JsonValueKind.Null
                ? ReadTargetSpec(targetEl, origin, $"{itemPath}.target")
                : default;

            var condition = item.TryGetProperty("condition", out var condEl) && condEl.ValueKind != JsonValueKind.Null
                ? ReadCondition(condEl, origin, $"{itemPath}.condition")
                : default;

            var isPullInitiator = ReadOptionalBool(item, "isPullInitiator", origin, itemPath) ?? false;
            var failurePolicy = item.TryGetProperty("failurePolicy", out var fpEl) && fpEl.ValueKind != JsonValueKind.Null
                ? ParseFailurePolicy(ReadStringValue(fpEl, origin, $"{itemPath}.failurePolicy"), origin, $"{itemPath}.failurePolicy")
                : OpenerStepFailurePolicy.Skip;
            var maxRetries = ReadOptionalNonNegativeInt32(item, "maxRetries", origin, itemPath) ?? 1;

            steps[index] = new CountdownStep(
                stepId,
                action,
                triggerKind,
                triggerAtMs,
                expireBelowMs,
                safetyMarginMs,
                target,
                condition,
                isPullInitiator,
                failurePolicy,
                maxRetries);
            index++;
        }

        return steps;
    }

    private static TimelineCombatOpeningPartOverride ReadCombatOpeningPart(
        JsonElement element,
        string origin,
        string path,
        TimelineOpenerPartMode? defaultMode)
    {
        if (element.ValueKind != JsonValueKind.Object)
            throw new FormatException($"{origin}: {path} must be a JSON object.");

        EnsureOnlyProperties(element, origin, path, CombatOpeningPartProperties);

        TimelineOpenerPartMode partMode;
        if (element.TryGetProperty("mode", out var modeEl) && modeEl.ValueKind != JsonValueKind.Null)
        {
            if (modeEl.ValueKind != JsonValueKind.String || modeEl.GetString() is not { Length: > 0 } raw)
                throw new FormatException($"{origin}: {path}.mode must be a non-empty string.");
            partMode = ParsePartMode(raw, origin, $"{path}.mode");
        }
        else if (defaultMode.HasValue)
        {
            partMode = defaultMode.Value;
        }
        else
        {
            throw new FormatException($"{origin}: {path}.mode is required.");
        }

        var presetId = ReadOptionalNonBlankString(element, "presetId", origin, path);
        var hasSteps = element.TryGetProperty("steps", out var stepsEl) && stepsEl.ValueKind != JsonValueKind.Null;
        var hasCustomOptions =
            element.TryGetProperty("fallbackMode", out _)
            || element.TryGetProperty("defaultManualDeviation", out _)
            || element.TryGetProperty("maxDurationMs", out _)
            || element.TryGetProperty("earlyPullEntryStepIndex", out _)
            || element.TryGetProperty("maxMechanicsYieldMs", out _)
            || element.TryGetProperty("maxPauseInsertedGcds", out _);

        switch (partMode)
        {
            case TimelineOpenerPartMode.Preset:
                if (presetId is null || hasSteps || hasCustomOptions)
                    throw new FormatException($"{origin}: {path} in 'preset' mode requires presetId and cannot include custom opening fields.");
                return new TimelineCombatOpeningPartOverride(partMode, PresetId: presetId);

            case TimelineOpenerPartMode.Inherit:
            case TimelineOpenerPartMode.None:
                if (presetId is not null || hasSteps || hasCustomOptions)
                    throw new FormatException($"{origin}: {path} in '{partMode}' mode cannot include presetId or custom opening fields.");
                return new TimelineCombatOpeningPartOverride(partMode);

            case TimelineOpenerPartMode.Custom:
                if (presetId is not null || !hasSteps)
                    throw new FormatException($"{origin}: {path} in 'custom' mode requires steps and cannot include presetId.");
                var module = ReadCombatOpeningModule(element, stepsEl, origin, path);
                return new TimelineCombatOpeningPartOverride(partMode, CustomModule: module);

            default:
                throw new FormatException($"{origin}: {path}.mode is invalid.");
        }
    }

    private static CombatOpeningModule ReadCombatOpeningModule(
        JsonElement partEl,
        JsonElement stepsEl,
        string origin,
        string path)
    {
        if (stepsEl.ValueKind != JsonValueKind.Array)
            throw new FormatException($"{origin}: {path}.steps must be an array.");

        var stepCount = stepsEl.GetArrayLength();
        if (stepCount > OpenerProgram.MaxOpeningSteps)
            throw new FormatException($"{origin}: {path}.steps count ({stepCount}) exceeds maximum {OpenerProgram.MaxOpeningSteps}.");

        var steps = new OpeningStep[stepCount];
        var stepIds = new HashSet<string>(StringComparer.Ordinal);
        var index = 0;

        foreach (var item in stepsEl.EnumerateArray())
        {
            var itemPath = $"{path}.steps[{index}]";
            if (item.ValueKind != JsonValueKind.Object)
                throw new FormatException($"{origin}: {itemPath} must be an object.");

            EnsureOnlyProperties(item, origin, itemPath, OpeningStepProperties);

            var stepId = ReadRequiredString(item, "stepId", origin, itemPath);
            if (!stepIds.Add(stepId))
                throw new FormatException($"{origin}: duplicate opening stepId '{stepId}'.");

            if (!item.TryGetProperty("action", out var actionEl))
                throw new FormatException($"{origin}: {itemPath}.action is required.");
            var action = ReadActionRef(actionEl, origin, $"{itemPath}.action");

            OpenerActionRef? fallbackAction = null;
            if (item.TryGetProperty("fallbackAction", out var fbEl) && fbEl.ValueKind != JsonValueKind.Null)
                fallbackAction = ReadActionRef(fbEl, origin, $"{itemPath}.fallbackAction");

            var weave = item.TryGetProperty("weave", out var weaveEl) && weaveEl.ValueKind != JsonValueKind.Null
                ? ParseWeaveTiming(ReadStringValue(weaveEl, origin, $"{itemPath}.weave"), origin, $"{itemPath}.weave")
                : WeaveTiming.Asap;

            var delayUntilGcdRemainingMs = ReadOptionalNonNegativeInt64(item, "delayUntilGcdRemainingMs", origin, itemPath);
            var target = item.TryGetProperty("target", out var targetEl) && targetEl.ValueKind != JsonValueKind.Null
                ? ReadTargetSpec(targetEl, origin, $"{itemPath}.target")
                : default;

            var gcdAnchor = ReadOptionalNonNegativeInt32(item, "gcdAnchor", origin, itemPath);
            var holdGcdCycle = ReadOptionalBool(item, "holdGcdCycle", origin, itemPath) ?? false;

            var condition = item.TryGetProperty("condition", out var condEl) && condEl.ValueKind != JsonValueKind.Null
                ? ReadCondition(condEl, origin, $"{itemPath}.condition")
                : default;

            MechanicsYieldPolicy? mechanicsYield = null;
            if (item.TryGetProperty("mechanicsYield", out var myEl) && myEl.ValueKind != JsonValueKind.Null)
                mechanicsYield = ParseMechanicsYield(ReadStringValue(myEl, origin, $"{itemPath}.mechanicsYield"), origin, $"{itemPath}.mechanicsYield");

            ManualDeviationPolicy? manualDeviation = null;
            if (item.TryGetProperty("manualDeviation", out var mdEl) && mdEl.ValueKind != JsonValueKind.Null)
                manualDeviation = ParseManualDeviation(ReadStringValue(mdEl, origin, $"{itemPath}.manualDeviation"), origin, $"{itemPath}.manualDeviation");

            var failurePolicy = item.TryGetProperty("failurePolicy", out var fpEl) && fpEl.ValueKind != JsonValueKind.Null
                ? ParseFailurePolicy(ReadStringValue(fpEl, origin, $"{itemPath}.failurePolicy"), origin, $"{itemPath}.failurePolicy")
                : OpenerStepFailurePolicy.Retry;

            var maxRetries = ReadOptionalNonNegativeInt32(item, "maxRetries", origin, itemPath) ?? 2;
            var stepTimeoutMs = ReadOptionalNonNegativeInt64(item, "stepTimeoutMs", origin, itemPath) ?? 2_500;

            steps[index] = new OpeningStep(
                stepId,
                action,
                fallbackAction,
                weave,
                delayUntilGcdRemainingMs,
                target,
                gcdAnchor,
                holdGcdCycle,
                condition,
                mechanicsYield,
                manualDeviation,
                failurePolicy,
                maxRetries,
                stepTimeoutMs);
            index++;
        }

        var fallbackMode = partEl.TryGetProperty("fallbackMode", out var fmEl) && fmEl.ValueKind != JsonValueKind.Null
            ? ParseFallbackMode(ReadStringValue(fmEl, origin, $"{path}.fallbackMode"), origin, $"{path}.fallbackMode")
            : OpeningFallbackMode.YieldOnMechanicsBlock;

        var defaultManualDeviation = partEl.TryGetProperty("defaultManualDeviation", out var dmdEl) && dmdEl.ValueKind != JsonValueKind.Null
            ? ParseManualDeviation(ReadStringValue(dmdEl, origin, $"{path}.defaultManualDeviation"), origin, $"{path}.defaultManualDeviation")
            : ManualDeviationPolicy.HandBackToRotation;

        var maxDurationMs = ReadOptionalNonNegativeInt64(partEl, "maxDurationMs", origin, path) ?? 35_000;
        var earlyPullEntryStepIndex = ReadOptionalNonNegativeInt32(partEl, "earlyPullEntryStepIndex", origin, path) ?? 0;
        if (earlyPullEntryStepIndex > stepCount)
            throw new FormatException($"{origin}: {path}.earlyPullEntryStepIndex ({earlyPullEntryStepIndex}) exceeds step count ({stepCount}).");

        var maxMechanicsYieldMs = ReadOptionalNonNegativeInt64(partEl, "maxMechanicsYieldMs", origin, path) ?? 5_000;
        var maxPauseInsertedGcds = ReadOptionalNonNegativeInt32(partEl, "maxPauseInsertedGcds", origin, path) ?? 2;

        return new CombatOpeningModule(
            steps,
            fallbackMode,
            defaultManualDeviation,
            maxDurationMs,
            earlyPullEntryStepIndex,
            maxMechanicsYieldMs,
            maxPauseInsertedGcds);
    }

    private static OpenerActionRef ReadActionRef(JsonElement element, string origin, string path)
    {
        if (element.ValueKind == JsonValueKind.String)
        {
            var key = element.GetString();
            if (string.IsNullOrWhiteSpace(key))
                throw new FormatException($"{origin}: {path} cannot be blank.");
            return OpenerActionRef.FromAction(new ActionCatalogKey(key));
        }

        if (element.ValueKind != JsonValueKind.Object)
            throw new FormatException($"{origin}: {path} must be a string actionKey or an action reference object.");

        EnsureOnlyProperties(element, origin, path, ActionRefProperties);

        var kind = ParseActionRefKind(ReadRequiredString(element, "kind", origin, path), origin, $"{path}.kind");
        var actionKey = ReadOptionalNonBlankString(element, "actionKey", origin, path);
        var commandName = ReadOptionalNonBlankString(element, "commandName", origin, path);
        var rawActionId = ReadOptionalPositiveUInt32(element, "rawActionId", origin, path);

        return kind switch
        {
            OpenerActionRefKind.ActionCatalogKey => actionKey is not null
                ? OpenerActionRef.FromAction(new ActionCatalogKey(actionKey))
                : throw new FormatException($"{origin}: {path}.actionKey is required when kind is 'actionCatalogKey'."),
            OpenerActionRefKind.Command => commandName is not null
                ? OpenerActionRef.FromCommand(commandName)
                : throw new FormatException($"{origin}: {path}.commandName is required when kind is 'command'."),
            OpenerActionRefKind.Potion => OpenerActionRef.Potion(),
            OpenerActionRefKind.RawActionId => rawActionId.HasValue
                ? OpenerActionRef.FromRawActionId(rawActionId.Value)
                : throw new FormatException($"{origin}: {path}.rawActionId is required and must be positive when kind is 'rawActionId'."),
            _ => throw new FormatException($"{origin}: {path}.kind is invalid.")
        };
    }

    private static OpenerTargetSpec ReadTargetSpec(JsonElement element, string origin, string path)
    {
        if (element.ValueKind == JsonValueKind.String)
        {
            var kind = ParseTargetKind(ReadStringValue(element, origin, path), origin, path);
            if (kind == OpenerTargetKind.PartyPosition)
                throw new FormatException($"{origin}: {path} 'partyPosition' requires object form with partySlot.");
            return new OpenerTargetSpec(kind);
        }

        if (element.ValueKind != JsonValueKind.Object)
            throw new FormatException($"{origin}: {path} must be a string or target spec object.");

        EnsureOnlyProperties(element, origin, path, TargetSpecProperties);

        var targetKind = ParseTargetKind(ReadRequiredString(element, "kind", origin, path), origin, $"{path}.kind");
        if (targetKind == OpenerTargetKind.PartyPosition)
        {
            var slotText = ReadRequiredString(element, "partySlot", origin, path);
            if (!PartyPositionExtensions.TryParse(slotText, out var slot) || slot == PartyPosition.None)
                throw new FormatException($"{origin}: {path}.partySlot '{slotText}' must be one of MT, ST, H1, H2, D1, D2, D3, D4.");
            return OpenerTargetSpec.Party(slot);
        }

        return new OpenerTargetSpec(targetKind);
    }

    private static OpenerCondition ReadCondition(JsonElement element, string origin, string path)
    {
        if (element.ValueKind != JsonValueKind.Object)
            throw new FormatException($"{origin}: {path} must be an object.");

        EnsureOnlyProperties(element, origin, path, ConditionProperties);

        var kind = ParseConditionKind(ReadRequiredString(element, "kind", origin, path), origin, $"{path}.kind");
        var statusId = ReadOptionalPositiveUInt32(element, "statusId", origin, path);
        var actionKey = ReadOptionalNonBlankString(element, "actionKey", origin, path);
        var threshold = ReadOptionalNonNegativeInt32(element, "threshold", origin, path);
        var settingKey = ReadOptionalNonBlankString(element, "settingKey", origin, path);

        return kind switch
        {
            OpenerConditionKind.None => OpenerCondition.None,
            OpenerConditionKind.HasStatus => statusId.HasValue
                ? OpenerCondition.HasStatus(statusId.Value)
                : throw new FormatException($"{origin}: {path}.statusId is required and must be positive."),
            OpenerConditionKind.MissingStatus => statusId.HasValue
                ? OpenerCondition.MissingStatus(statusId.Value)
                : throw new FormatException($"{origin}: {path}.statusId is required and must be positive."),
            OpenerConditionKind.ActionReady => actionKey is not null
                ? OpenerCondition.ActionReady(new ActionCatalogKey(actionKey))
                : throw new FormatException($"{origin}: {path}.actionKey is required."),
            OpenerConditionKind.BurstEnabled => OpenerCondition.BurstEnabled,
            OpenerConditionKind.PotionEnabled => OpenerCondition.PotionEnabled,
            OpenerConditionKind.AoeCountAtLeast => threshold is > 0
                ? OpenerCondition.AoeCountAtLeast(threshold.Value)
                : throw new FormatException($"{origin}: {path}.threshold must be a positive integer."),
            OpenerConditionKind.SettingBoolTrue => settingKey is not null
                ? OpenerCondition.SettingBoolTrue(settingKey)
                : throw new FormatException($"{origin}: {path}.settingKey is required."),
            _ => throw new FormatException($"{origin}: {path}.kind '{kind}' is not supported in declarative JSON.")
        };
    }

    private static TimelineOpenerOverrideMode ParseOverrideMode(string raw, string origin, string path) =>
        NormalizeToken(raw) switch
        {
            "inherit" => TimelineOpenerOverrideMode.Inherit,
            "none" => TimelineOpenerOverrideMode.None,
            "selectpreset" or "preset" => TimelineOpenerOverrideMode.SelectPreset,
            "replaceall" or "custom" => TimelineOpenerOverrideMode.ReplaceAll,
            "overrideparts" => TimelineOpenerOverrideMode.OverrideParts,
            _ => throw new FormatException($"{origin}: {path} has unsupported value '{raw}'.")
        };

    private static TimelineOpenerPartMode ParsePartMode(string raw, string origin, string path) =>
        NormalizeToken(raw) switch
        {
            "inherit" => TimelineOpenerPartMode.Inherit,
            "none" => TimelineOpenerPartMode.None,
            "preset" => TimelineOpenerPartMode.Preset,
            "custom" => TimelineOpenerPartMode.Custom,
            _ => throw new FormatException($"{origin}: {path} has unsupported value '{raw}'.")
        };

    private static CountdownTriggerKind ParseTriggerKind(string raw, string origin, string path) =>
        NormalizeToken(raw) switch
        {
            "fixedwindow" => CountdownTriggerKind.FixedWindow,
            "dynamicprecast" => CountdownTriggerKind.DynamicPrecast,
            "afterpreviousstep" => CountdownTriggerKind.AfterPreviousStep,
            "atpull" => CountdownTriggerKind.AtPull,
            _ => throw new FormatException($"{origin}: {path} has unsupported value '{raw}'.")
        };

    private static OpenerActionRefKind ParseActionRefKind(string raw, string origin, string path) =>
        NormalizeToken(raw) switch
        {
            "actioncatalogkey" or "action" => OpenerActionRefKind.ActionCatalogKey,
            "command" => OpenerActionRefKind.Command,
            "potion" => OpenerActionRefKind.Potion,
            "rawactionid" => OpenerActionRefKind.RawActionId,
            _ => throw new FormatException($"{origin}: {path} has unsupported value '{raw}'.")
        };

    private static OpenerTargetKind ParseTargetKind(string raw, string origin, string path) =>
        NormalizeToken(raw) switch
        {
            "currenttarget" => OpenerTargetKind.CurrentTarget,
            "self" => OpenerTargetKind.Self,
            "boss" => OpenerTargetKind.Boss,
            "partyposition" => OpenerTargetKind.PartyPosition,
            "focus" => OpenerTargetKind.Focus,
            "groundontarget" => OpenerTargetKind.GroundOnTarget,
            "groundonself" => OpenerTargetKind.GroundOnSelf,
            _ => throw new FormatException($"{origin}: {path} has unsupported value '{raw}'.")
        };

    private static OpenerConditionKind ParseConditionKind(string raw, string origin, string path) =>
        NormalizeToken(raw) switch
        {
            "none" => OpenerConditionKind.None,
            "hasstatus" => OpenerConditionKind.HasStatus,
            "missingstatus" => OpenerConditionKind.MissingStatus,
            "actionready" => OpenerConditionKind.ActionReady,
            "burstenabled" => OpenerConditionKind.BurstEnabled,
            "potionenabled" => OpenerConditionKind.PotionEnabled,
            "aoecountatleast" => OpenerConditionKind.AoeCountAtLeast,
            "settingbooltrue" => OpenerConditionKind.SettingBoolTrue,
            _ => throw new FormatException($"{origin}: {path} has unsupported value '{raw}'.")
        };

    private static OpenerStepFailurePolicy ParseFailurePolicy(string raw, string origin, string path) =>
        NormalizeToken(raw) switch
        {
            "retry" => OpenerStepFailurePolicy.Retry,
            "skip" => OpenerStepFailurePolicy.Skip,
            "handbacktorotation" => OpenerStepFailurePolicy.HandBackToRotation,
            _ => throw new FormatException($"{origin}: {path} has unsupported value '{raw}'.")
        };

    private static WeaveTiming ParseWeaveTiming(string raw, string origin, string path) =>
        NormalizeToken(raw) switch
        {
            "asap" => WeaveTiming.Asap,
            "secondhalf" => WeaveTiming.SecondHalf,
            _ => throw new FormatException($"{origin}: {path} has unsupported value '{raw}'.")
        };

    private static OpeningFallbackMode ParseFallbackMode(string raw, string origin, string path) =>
        NormalizeToken(raw) switch
        {
            "yieldonmechanicsblock" => OpeningFallbackMode.YieldOnMechanicsBlock,
            "interleaveresolver" => OpeningFallbackMode.InterleaveResolver,
            "strictwait" => OpeningFallbackMode.StrictWait,
            _ => throw new FormatException($"{origin}: {path} has unsupported value '{raw}'.")
        };

    private static MechanicsYieldPolicy ParseMechanicsYield(string raw, string origin, string path) =>
        NormalizeToken(raw) switch
        {
            "yieldtocandidateresolver" => MechanicsYieldPolicy.YieldToCandidateResolver,
            "pausestepwait" => MechanicsYieldPolicy.PauseStepWait,
            "skipstep" => MechanicsYieldPolicy.SkipStep,
            "handbacktorotation" => MechanicsYieldPolicy.HandBackToRotation,
            _ => throw new FormatException($"{origin}: {path} has unsupported value '{raw}'.")
        };

    private static ManualDeviationPolicy ParseManualDeviation(string raw, string origin, string path) =>
        NormalizeToken(raw) switch
        {
            "handbacktorotation" => ManualDeviationPolicy.HandBackToRotation,
            "resynctolaterstep" => ManualDeviationPolicy.ResyncToLaterStep,
            "pauseandresume" => ManualDeviationPolicy.PauseAndResume,
            _ => throw new FormatException($"{origin}: {path} has unsupported value '{raw}'.")
        };

    private static string NormalizeToken(string raw)
    {
        var buffer = new char[raw.Length];
        var write = 0;
        for (var i = 0; i < raw.Length; i++)
        {
            var ch = raw[i];
            if (ch is '_' or '-')
                continue;
            buffer[write++] = char.ToLowerInvariant(ch);
        }
        return new string(buffer, 0, write);
    }

    private static string ReadStringValue(JsonElement element, string origin, string path)
    {
        if (element.ValueKind != JsonValueKind.String || element.GetString() is not { Length: > 0 } text || string.IsNullOrWhiteSpace(text))
            throw new FormatException($"{origin}: {path} must be a non-empty string.");
        return text;
    }

    private static string ReadRequiredString(JsonElement obj, string propertyName, string origin, string path)
    {
        if (!obj.TryGetProperty(propertyName, out var el))
            throw new FormatException($"{origin}: {path}.{propertyName} is required.");
        return ReadStringValue(el, origin, $"{path}.{propertyName}");
    }

    private static string? ReadOptionalNonBlankString(JsonElement obj, string propertyName, string origin, string path)
    {
        if (!obj.TryGetProperty(propertyName, out var el) || el.ValueKind == JsonValueKind.Null)
            return null;
        return ReadStringValue(el, origin, $"{path}.{propertyName}");
    }

    private static long ReadRequiredNonNegativeInt64(JsonElement obj, string propertyName, string origin, string path)
    {
        if (!obj.TryGetProperty(propertyName, out var el)
            || el.ValueKind != JsonValueKind.Number
            || !el.TryGetInt64(out var value)
            || value < 0)
        {
            throw new FormatException($"{origin}: {path}.{propertyName} must be a non-negative 64-bit integer.");
        }
        return value;
    }

    private static long? ReadOptionalNonNegativeInt64(JsonElement obj, string propertyName, string origin, string path)
    {
        if (!obj.TryGetProperty(propertyName, out var el) || el.ValueKind == JsonValueKind.Null)
            return null;
        if (el.ValueKind != JsonValueKind.Number || !el.TryGetInt64(out var value) || value < 0)
            throw new FormatException($"{origin}: {path}.{propertyName} must be a non-negative 64-bit integer or null.");
        return value;
    }

    private static int? ReadOptionalNonNegativeInt32(JsonElement obj, string propertyName, string origin, string path)
    {
        if (!obj.TryGetProperty(propertyName, out var el) || el.ValueKind == JsonValueKind.Null)
            return null;
        if (el.ValueKind != JsonValueKind.Number || !el.TryGetInt32(out var value) || value < 0)
            throw new FormatException($"{origin}: {path}.{propertyName} must be a non-negative 32-bit integer or null.");
        return value;
    }

    private static uint? ReadOptionalPositiveUInt32(JsonElement obj, string propertyName, string origin, string path)
    {
        if (!obj.TryGetProperty(propertyName, out var el) || el.ValueKind == JsonValueKind.Null)
            return null;
        if (el.ValueKind != JsonValueKind.Number || !el.TryGetUInt32(out var value) || value == 0)
            throw new FormatException($"{origin}: {path}.{propertyName} must be a positive unsigned 32-bit integer.");
        return value;
    }

    private static bool? ReadOptionalBool(JsonElement obj, string propertyName, string origin, string path)
    {
        if (!obj.TryGetProperty(propertyName, out var el) || el.ValueKind == JsonValueKind.Null)
            return null;
        if (el.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
            throw new FormatException($"{origin}: {path}.{propertyName} must be a boolean.");
        return el.GetBoolean();
    }

    private static void EnsureOnlyProperties(JsonElement element, string origin, string path, IReadOnlyList<string> allowed)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var property in element.EnumerateObject())
        {
            var known = false;
            for (var i = 0; i < allowed.Count; i++)
            {
                if (string.Equals(allowed[i], property.Name, StringComparison.Ordinal))
                {
                    known = true;
                    break;
                }
            }

            if (!known)
                throw new FormatException($"{origin}: unknown field '{property.Name}' in {path}.");
            if (!seen.Add(property.Name))
                throw new FormatException($"{origin}: duplicate field '{property.Name}' in {path}.");
        }
    }
}
