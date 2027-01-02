using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.CombatRoutine;

/// <summary>编译期一次性降级后的起手动作引用（热路径按目录索引访问，零字典查找、零分配）。</summary>
internal readonly record struct CompiledOpenerAction(
    OpenerActionRefKind Kind,
    ActionCatalogKey ActionKey,
    int CatalogIndex,
    string? CommandName,
    uint RawActionId,
    ActionKind ResolvedKind,
    ActionLane ResolvedLane)
{
    /// <summary>是否存在有效动作引用。</summary>
    public bool IsValid => Kind switch
    {
        OpenerActionRefKind.ActionCatalogKey => !string.IsNullOrEmpty(ActionKey.Value),
        OpenerActionRefKind.Command => !string.IsNullOrWhiteSpace(CommandName),
        OpenerActionRefKind.Potion => true,
        OpenerActionRefKind.RawActionId => RawActionId != 0u,
        _ => false
    };
}

/// <summary>编译期降级后的单条倒计时起手步骤。</summary>
internal sealed class CompiledCountdownStep(
    string stepId,
    CompiledOpenerAction action,
    CountdownTriggerKind triggerKind,
    long triggerAtRemainingMs,
    long expireBelowRemainingMs,
    long safetyMarginMs,
    OpenerTargetSpec target,
    OpenerCondition condition,
    bool isPullInitiator,
    OpenerStepFailurePolicy failurePolicy,
    int maxRetries,
    OpenerStepHook? hook,
    OpenerSourceKind sourceKind,
    string sourceOpenerId,
    string trackId)
{
    public string StepId { get; } = stepId;
    public CompiledOpenerAction Action { get; } = action;
    public CountdownTriggerKind TriggerKind { get; } = triggerKind;
    public long TriggerAtRemainingMs { get; } = triggerAtRemainingMs;
    public long ExpireBelowRemainingMs { get; } = expireBelowRemainingMs;
    public long SafetyMarginMs { get; } = safetyMarginMs;
    public OpenerTargetSpec Target { get; } = target;
    public OpenerCondition Condition { get; } = condition;
    public bool IsPullInitiator { get; } = isPullInitiator;
    public OpenerStepFailurePolicy FailurePolicy { get; } = failurePolicy;
    public int MaxRetries { get; } = maxRetries;
    public OpenerStepHook? Hook { get; } = hook;
    public OpenerSourceKind SourceKind { get; } = sourceKind;
    public string SourceOpenerId { get; } = sourceOpenerId;
    public string TrackId { get; } = trackId;
}

/// <summary>编译期降级后的单条倒计时档位轨道（按 MinStartCountdownMs 升序排列）。</summary>
internal sealed class CompiledCountdownTrack(
    string trackId,
    long minStartCountdownMs,
    long? maxStartCountdownMs,
    CompiledCountdownStep[] steps)
{
    public string TrackId { get; } = trackId;
    public long MinStartCountdownMs { get; } = minStartCountdownMs;
    public long? MaxStartCountdownMs { get; } = maxStartCountdownMs;
    public CompiledCountdownStep[] Steps { get; } = steps;
}

/// <summary>编译期降级后的单条进战起手步骤。</summary>
internal sealed class CompiledOpeningStep(
    string stepId,
    CompiledOpenerAction action,
    CompiledOpenerAction? fallbackAction,
    WeaveTiming weave,
    long? delayUntilGcdRemainingMs,
    OpenerTargetSpec target,
    int? gcdAnchor,
    bool holdGcdCycle,
    OpenerCondition condition,
    MechanicsYieldPolicy mechanicsYield,
    ManualDeviationPolicy manualDeviation,
    OpenerStepFailurePolicy failurePolicy,
    int maxRetries,
    long stepTimeoutMs,
    OpenerStepHook? hook,
    OpenerSourceKind sourceKind,
    string sourceOpenerId)
{
    public string StepId { get; } = stepId;
    public CompiledOpenerAction Action { get; } = action;
    public CompiledOpenerAction? FallbackAction { get; } = fallbackAction;
    public WeaveTiming Weave { get; } = weave;
    public long? DelayUntilGcdRemainingMs { get; } = delayUntilGcdRemainingMs;
    public OpenerTargetSpec Target { get; } = target;
    public int? GcdAnchor { get; } = gcdAnchor;
    public bool HoldGcdCycle { get; } = holdGcdCycle;
    public OpenerCondition Condition { get; } = condition;
    public MechanicsYieldPolicy MechanicsYield { get; } = mechanicsYield;
    public ManualDeviationPolicy ManualDeviation { get; } = manualDeviation;
    public OpenerStepFailurePolicy FailurePolicy { get; } = failurePolicy;
    public int MaxRetries { get; } = maxRetries;
    public long StepTimeoutMs { get; } = stepTimeoutMs;
    public OpenerStepHook? Hook { get; } = hook;
    public OpenerSourceKind SourceKind { get; } = sourceKind;
    public string SourceOpenerId { get; } = sourceOpenerId;
}

/// <summary>
/// 不可变平坦数组起手执行模型：由 ACR 内置预设、用户自定义起手与时间轴起手统一降级生成，
/// 供 <see cref="OpenerRuntime"/> 在每帧热路径以零分配执行。
/// </summary>
internal sealed class CompiledOpenerProgram
{
    public CompiledOpenerProgram(
        OpenerSourceKind source,
        string openerId,
        string displayNameKey,
        CompiledCountdownTrack[] countdownTracks,
        CompiledOpeningStep[] openingSteps,
        OpeningFallbackMode fallbackMode,
        ManualDeviationPolicy defaultManualDeviation,
        long maxDurationMs,
        int earlyPullEntryStepIndex,
        long maxMechanicsYieldMs,
        int maxPauseInsertedGcds)
    {
        Source = source;
        OpenerId = openerId;
        DisplayNameKey = displayNameKey;
        CountdownTracks = countdownTracks;
        OpeningSteps = openingSteps;
        FallbackMode = fallbackMode;
        DefaultManualDeviation = defaultManualDeviation;
        MaxDurationMs = maxDurationMs;
        EarlyPullEntryStepIndex = earlyPullEntryStepIndex;
        MaxMechanicsYieldMs = maxMechanicsYieldMs;
        MaxPauseInsertedGcds = maxPauseInsertedGcds;
    }

    public OpenerSourceKind Source { get; }
    public string OpenerId { get; }
    public string DisplayNameKey { get; }
    public CompiledCountdownTrack[] CountdownTracks { get; }
    public CompiledOpeningStep[] OpeningSteps { get; }
    public OpeningFallbackMode FallbackMode { get; }
    public ManualDeviationPolicy DefaultManualDeviation { get; }
    public long MaxDurationMs { get; }
    public int EarlyPullEntryStepIndex { get; }
    public long MaxMechanicsYieldMs { get; }
    public int MaxPauseInsertedGcds { get; }

    public bool HasCountdown => CountdownTracks.Length > 0;
    public bool HasCombatOpening => OpeningSteps.Length > 0;

    /// <summary>根据倒计时模式与初始倒计时长度选择兼容的最高档位倒计时轨道；无可用轨道返回 null。</summary>
    public CompiledCountdownTrack? SelectCountdownTrack(
        OpenerCountdownMode mode,
        long? explicitCountdownMs,
        long? initialCountdownMs)
    {
        if (mode == OpenerCountdownMode.Off || CountdownTracks.Length == 0)
            return null;

        if (mode == OpenerCountdownMode.Fixed0s)
        {
            for (var i = 0; i < CountdownTracks.Length; i++)
            {
                if (CountdownTracks[i].MinStartCountdownMs == 0L
                    && (CountdownTracks[i].MaxStartCountdownMs is null or 0L
                        || string.Equals(CountdownTracks[i].TrackId, "0s", StringComparison.OrdinalIgnoreCase)))
                {
                    return CountdownTracks[i];
                }
            }
            return null;
        }

        long? targetMs = mode switch
        {
            OpenerCountdownMode.Fixed21s => explicitCountdownMs ?? 21_000L,
            OpenerCountdownMode.Fixed15s => explicitCountdownMs ?? 15_000L,
            OpenerCountdownMode.Fixed10s => explicitCountdownMs ?? 10_000L,
            OpenerCountdownMode.Fixed5s => explicitCountdownMs ?? 5_000L,
            OpenerCountdownMode.Auto => explicitCountdownMs ?? initialCountdownMs,
            _ => initialCountdownMs
        };

        if (targetMs is not { } ms || ms < 0L)
            return null;

        // CountdownTracks 已按 MinStartCountdownMs 升序排列：反向扫描取最高满足区间的轨道。
        for (var i = CountdownTracks.Length - 1; i >= 0; i--)
        {
            var track = CountdownTracks[i];
            if (ms >= track.MinStartCountdownMs
                && (!track.MaxStartCountdownMs.HasValue || ms <= track.MaxStartCountdownMs.Value))
            {
                return track;
            }
        }

        // 显式档位未精确落在区间时，回退至不超过目标值的最高下界轨道。
        if (mode != OpenerCountdownMode.Auto)
        {
            for (var i = CountdownTracks.Length - 1; i >= 0; i--)
            {
                if (ms >= CountdownTracks[i].MinStartCountdownMs)
                    return CountdownTracks[i];
            }
        }

        return null;
    }

    /// <summary>将解析后的双子模块一次性降级为不可变平坦数组执行程序（保留各子模块原始来源供钩子隔离路由）。</summary>
    public static CompiledOpenerProgram? Compile(
        OpenerSourceKind source,
        string openerId,
        string displayNameKey,
        CountdownModule? countdown,
        CombatOpeningModule? combatOpening,
        ActionCatalog catalog,
        OpenerSourceKind? countdownSource = null,
        string? countdownSourceOpenerId = null,
        OpenerSourceKind? combatOpeningSource = null,
        string? combatOpeningSourceOpenerId = null)
    {
        var cdSource = countdownSource ?? source;
        var cdOpenerId = countdownSourceOpenerId ?? openerId;
        var opSource = combatOpeningSource ?? source;
        var opOpenerId = combatOpeningSourceOpenerId ?? openerId;
        var compiledTracks = CompileCountdownTracks(countdown, catalog, cdSource, cdOpenerId);
        var compiledSteps = CompileOpeningSteps(combatOpening, catalog, opSource, opOpenerId);
        if (compiledTracks.Length == 0 && compiledSteps.Length == 0)
            return null;

        var fallbackMode = combatOpening?.FallbackMode ?? OpeningFallbackMode.YieldOnMechanicsBlock;
        var defaultDeviation = combatOpening?.DefaultManualDeviation ?? ManualDeviationPolicy.HandBackToRotation;
        var maxDurationMs = combatOpening is { MaxDurationMs: > 0 } ? combatOpening.MaxDurationMs : 35_000L;
        var earlyPullEntry = combatOpening is not null
            ? Math.Clamp(combatOpening.EarlyPullEntryStepIndex, 0, compiledSteps.Length)
            : 0;
        var maxYieldMs = combatOpening is { MaxMechanicsYieldMs: > 0 } ? combatOpening.MaxMechanicsYieldMs : 5_000L;
        var maxPauseGcds = combatOpening is { MaxPauseInsertedGcds: >= 0 } ? combatOpening.MaxPauseInsertedGcds : 2;

        return new CompiledOpenerProgram(
            source,
            openerId,
            displayNameKey,
            compiledTracks,
            compiledSteps,
            fallbackMode,
            defaultDeviation,
            maxDurationMs,
            earlyPullEntry,
            maxYieldMs,
            maxPauseGcds);
    }

    private static CompiledCountdownTrack[] CompileCountdownTracks(
        CountdownModule? module,
        ActionCatalog catalog,
        OpenerSourceKind sourceKind,
        string sourceOpenerId)
    {
        if (module is null || module.Tracks.Count == 0)
            return [];

        var list = new List<CompiledCountdownTrack>(module.Tracks.Count);
        for (var t = 0; t < module.Tracks.Count; t++)
        {
            var track = module.Tracks[t];
            var trackId = track.TrackId ?? string.Empty;
            var steps = new CompiledCountdownStep[track.Steps.Count];
            for (var s = 0; s < track.Steps.Count; s++)
            {
                var step = track.Steps[s];
                steps[s] = new CompiledCountdownStep(
                    step.StepId,
                    CompileActionRef(step.Action, catalog),
                    step.TriggerKind,
                    step.TriggerAtRemainingMs,
                    step.ExpireBelowRemainingMs,
                    step.SafetyMarginMs,
                    step.Target,
                    step.Condition,
                    step.IsPullInitiator,
                    step.FailurePolicy,
                    Math.Max(0, step.MaxRetries),
                    step.Hook,
                    sourceKind,
                    sourceOpenerId,
                    trackId);
            }
            list.Add(new CompiledCountdownTrack(trackId, track.MinStartCountdownMs, track.MaxStartCountdownMs, steps));
        }

        list.Sort(static (a, b) => a.MinStartCountdownMs.CompareTo(b.MinStartCountdownMs));
        return list.ToArray();
    }

    private static CompiledOpeningStep[] CompileOpeningSteps(
        CombatOpeningModule? module,
        ActionCatalog catalog,
        OpenerSourceKind sourceKind,
        string sourceOpenerId)
    {
        if (module is null || module.Steps.Count == 0)
            return [];

        var count = Math.Min(module.Steps.Count, OpenerProgram.MaxOpeningSteps);
        var steps = new CompiledOpeningStep[count];
        for (var i = 0; i < count; i++)
        {
            var step = module.Steps[i];
            var action = CompileActionRef(step.Action, catalog);
            CompiledOpenerAction? fallback = step.FallbackAction is { } fb ? CompileActionRef(fb, catalog) : null;
            var mechanicsYield = step.MechanicsYield
                ?? (action.ResolvedLane == ActionLane.Gcd
                    ? MechanicsYieldPolicy.YieldToCandidateResolver
                    : MechanicsYieldPolicy.PauseStepWait);
            var manualDeviation = step.ManualDeviation ?? module.DefaultManualDeviation;

            steps[i] = new CompiledOpeningStep(
                step.StepId,
                action,
                fallback,
                step.Weave,
                step.DelayUntilGcdRemainingMs,
                step.Target,
                step.GcdAnchor,
                step.HoldGcdCycle,
                step.Condition,
                mechanicsYield,
                manualDeviation,
                step.FailurePolicy,
                Math.Max(0, step.MaxRetries),
                step.StepTimeoutMs > 0 ? step.StepTimeoutMs : 2_500L,
                step.Hook,
                sourceKind,
                sourceOpenerId);
        }

        return steps;
    }

    private static CompiledOpenerAction CompileActionRef(OpenerActionRef actionRef, ActionCatalog catalog)
    {
        var entries = catalog.Entries;
        switch (actionRef.Kind)
        {
            case OpenerActionRefKind.ActionCatalogKey:
                for (var i = 0; i < entries.Count; i++)
                {
                    if (entries[i].Key == actionRef.ActionKey)
                    {
                        var kind = entries[i].Kind;
                        return new CompiledOpenerAction(
                            OpenerActionRefKind.ActionCatalogKey,
                            entries[i].Key,
                            i,
                            null,
                            entries[i].CanonicalId,
                            kind,
                            kind == ActionKind.Gcd ? ActionLane.Gcd : ActionLane.Ogcd);
                    }
                }
                return new CompiledOpenerAction(
                    OpenerActionRefKind.ActionCatalogKey,
                    actionRef.ActionKey,
                    -1,
                    null,
                    0u,
                    ActionKind.Gcd,
                    ActionLane.Gcd);

            case OpenerActionRefKind.Potion:
                for (var i = 0; i < entries.Count; i++)
                {
                    if (entries[i].Kind == ActionKind.Potion)
                    {
                        return new CompiledOpenerAction(
                            OpenerActionRefKind.Potion,
                            entries[i].Key,
                            i,
                            FrameworkHostCommands.Potion,
                            entries[i].CanonicalId,
                            ActionKind.Potion,
                            ActionLane.Ogcd);
                    }
                }
                return new CompiledOpenerAction(
                    OpenerActionRefKind.Potion,
                    new ActionCatalogKey(FrameworkHostCommands.Potion),
                    -1,
                    FrameworkHostCommands.Potion,
                    0u,
                    ActionKind.Potion,
                    ActionLane.Ogcd);

            case OpenerActionRefKind.Command:
                return new CompiledOpenerAction(
                    OpenerActionRefKind.Command,
                    default,
                    -1,
                    actionRef.CommandName,
                    0u,
                    ActionKind.Ogcd,
                    ActionLane.Ogcd);

            case OpenerActionRefKind.RawActionId:
                for (var i = 0; i < entries.Count; i++)
                {
                    if (entries[i].CanonicalId == actionRef.RawActionId
                        || entries[i].AoeReplacementId == actionRef.RawActionId
                        || entries[i].AreaDamageReplacementId == actionRef.RawActionId)
                    {
                        var kind = entries[i].Kind;
                        return new CompiledOpenerAction(
                            OpenerActionRefKind.ActionCatalogKey,
                            entries[i].Key,
                            i,
                            null,
                            actionRef.RawActionId,
                            kind,
                            kind == ActionKind.Gcd ? ActionLane.Gcd : ActionLane.Ogcd);
                    }
                }
                return new CompiledOpenerAction(
                    OpenerActionRefKind.RawActionId,
                    default,
                    -1,
                    null,
                    actionRef.RawActionId,
                    ActionKind.Ogcd,
                    ActionLane.Ogcd);

            default:
                return default;
        }
    }
}
