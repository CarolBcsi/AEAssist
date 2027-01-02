using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.CombatRoutine;

/// <summary>
/// 起手来源解析与编译协调器：按「活跃时间轴起手（除非忽略）&gt; 用户自定义起手 &gt; ACR 内置预设（等级同步过滤）&gt; 关闭」
/// 的确定性优先级组合双子模块并缓存零分配 <see cref="CompiledOpenerProgram"/>，同时为宿主 UI 构建 <see cref="OpenerSelectorSnapshot"/>。
/// </summary>
internal sealed class OpenerCoordinator
{
    private OpenerProgram[] _builtInOpeners = [];
    private ActionCatalog _catalog = ActionCatalog.Empty;

    private string? _selectedPresetId;
    private OpenerCountdownMode _countdownMode = OpenerCountdownMode.Auto;
    private long? _explicitCountdownMs;
    private bool _ignoreTimelineOpener;
    private string? _userCustomName;
    private TimelineOpenerOverrideSpec? _userCustomSpec;

    private TimelineOpenerOverrideSpec? _timelineSpec;
    private IReadOnlyDictionary<string, string>? _timelineOptions;
    private string? _timelineSummary;

    private long _configVersion = 1;
    private long _compiledVersion;
    private int _compiledLevel = -1;
    private CompiledOpenerProgram? _compiled;
    private OpenerPresetOption[]? _cachedPresetOptions;
    private long _cachedPresetOptionsVersion;
    private int _cachedPresetOptionsLevel = -1;
    private OpenerSourceKind _resolvedSource = OpenerSourceKind.None;
    private string? _resolvedOpenerId;
    private string? _resolvedDisplayNameKey;

    /// <summary>当前配置的倒计时档位模式。</summary>
    public OpenerCountdownMode CountdownMode => _countdownMode;

    /// <summary>当前配置的显式倒计时长度（毫秒）。</summary>
    public long? ExplicitCountdownMs => _explicitCountdownMs;

    /// <summary>当前配置版本号（变化时通知运行时刷新编译产物）。</summary>
    public long ConfigVersion => _configVersion;

    /// <summary>安装当前循环发布的内置起手与动作目录。</summary>
    public void InstallPublication(IReadOnlyList<OpenerProgram> builtInOpeners, ActionCatalog catalog)
    {
        _builtInOpeners = builtInOpeners is { Count: > 0 } ? builtInOpeners.ToArray() : [];
        _catalog = catalog;
        Invalidate();
    }

    /// <summary>卸载当前循环发布，清空内置起手与时间轴覆盖。</summary>
    public void UnloadPublication()
    {
        _builtInOpeners = [];
        _catalog = ActionCatalog.Empty;
        _timelineSpec = null;
        _timelineOptions = null;
        _timelineSummary = null;
        _compiled = null;
        _resolvedSource = OpenerSourceKind.None;
        _resolvedOpenerId = null;
        _resolvedDisplayNameKey = null;
        Invalidate();
    }

    /// <summary>应用持久化的用户起手偏好（切换 ACR 时调用）。</summary>
    public void ApplyUserPreferences(
        string? selectedPresetId,
        OpenerCountdownMode countdownMode,
        long? explicitCountdownMs,
        bool ignoreTimelineOpener,
        string? userCustomName,
        TimelineOpenerOverrideSpec? userCustomSpec)
    {
        _selectedPresetId = string.IsNullOrWhiteSpace(selectedPresetId) ? null : selectedPresetId;
        _countdownMode = Enum.IsDefined(countdownMode) ? countdownMode : OpenerCountdownMode.Auto;
        _explicitCountdownMs = explicitCountdownMs is > 0 ? explicitCountdownMs : null;
        _ignoreTimelineOpener = ignoreTimelineOpener;
        _userCustomName = string.IsNullOrWhiteSpace(userCustomName) ? null : userCustomName;
        _userCustomSpec = userCustomSpec;
        Invalidate();
    }

    /// <summary>更新用户选择的内置预设（null=自动默认，OffPresetId=显式关闭）。</summary>
    public void SetSelectedPreset(string? openerId)
    {
        var normalized = string.IsNullOrWhiteSpace(openerId) ? null : openerId;
        if (string.Equals(_selectedPresetId, normalized, StringComparison.Ordinal))
            return;
        _selectedPresetId = normalized;
        Invalidate();
    }

    /// <summary>更新用户的倒计时档位模式与可选显式时长。</summary>
    public void SetCountdownMode(OpenerCountdownMode mode, long? explicitCountdownMs = null)
    {
        var normalizedMode = Enum.IsDefined(mode) ? mode : OpenerCountdownMode.Auto;
        var normalizedMs = explicitCountdownMs is > 0 ? explicitCountdownMs : null;
        if (_countdownMode == normalizedMode && _explicitCountdownMs == normalizedMs)
            return;
        _countdownMode = normalizedMode;
        _explicitCountdownMs = normalizedMs;
        Invalidate();
    }

    /// <summary>更新「忽略时间轴起手」开关。</summary>
    public void SetIgnoreTimelineOpener(bool ignore)
    {
        if (_ignoreTimelineOpener == ignore)
            return;
        _ignoreTimelineOpener = ignore;
        Invalidate();
    }

    /// <summary>设置或清除用户自定义起手规格。</summary>
    public void SetUserCustomOpener(string? name, TimelineOpenerOverrideSpec? spec)
    {
        _userCustomName = spec is null ? null : (string.IsNullOrWhiteSpace(name) ? spec.DisplayName : name);
        _userCustomSpec = spec;
        Invalidate();
    }

    /// <summary>安装或更新当前活跃时间轴的起手覆写与选项取值。</summary>
    public void InstallTimelineOpener(
        TimelineOpenerOverrideSpec? spec,
        IReadOnlyDictionary<string, string>? optionValues = null,
        string? summary = null)
    {
        _timelineSpec = spec;
        _timelineOptions = optionValues;
        _timelineSummary = spec is null ? null : (string.IsNullOrWhiteSpace(summary) ? BuildSpecSummary(spec) : summary);
        Invalidate();
    }

    /// <summary>按当前玩家等级（含等级同步）返回缓存的编译起手程序；未变化时零分配。</summary>
    public CompiledOpenerProgram? ResolveForLevel(int playerLevel)
    {
        var effectiveLevel = playerLevel > 0 ? playerLevel : 100;
        if (_compiledVersion == _configVersion && _compiledLevel == effectiveLevel)
            return _compiled;

        Recompile(effectiveLevel);
        return _compiled;
    }

    /// <summary>构建供宿主状态胶囊与设置面板渲染的只读快照。</summary>
    public OpenerSelectorSnapshot GetSelectorSnapshot(in OpenerRuntimeSnapshot live, int playerLevel)
    {
        var effectiveLevel = playerLevel > 0 ? playerLevel : 100;
        _ = ResolveForLevel(effectiveLevel);

        OpenerPresetOption[] presetOptions;
        if (_cachedPresetOptions is not null
            && _cachedPresetOptionsVersion == _configVersion
            && _cachedPresetOptionsLevel == effectiveLevel)
        {
            presetOptions = _cachedPresetOptions;
        }
        else
        {
            presetOptions = new OpenerPresetOption[_builtInOpeners.Length];
            for (var i = 0; i < _builtInOpeners.Length; i++)
            {
                var preset = _builtInOpeners[i];
                long? recommendedMs = null;
                if (preset.Countdown is { Tracks.Count: > 0 } cd)
                {
                    long maxMin = 0;
                    for (var t = 0; t < cd.Tracks.Count; t++)
                    {
                        if (cd.Tracks[t].MinStartCountdownMs > maxMin)
                            maxMin = cd.Tracks[t].MinStartCountdownMs;
                    }
                    recommendedMs = maxMin;
                }

                presetOptions[i] = new OpenerPresetOption(
                    preset.Id,
                    preset.DisplayNameKey,
                    preset.DescriptionKey,
                    HasCountdown: preset.Countdown is { Tracks.Count: > 0 },
                    HasCombatOpening: preset.CombatOpening is { Steps.Count: > 0 },
                    RecommendedCountdownMs: recommendedMs,
                    IsDefault: preset.IsDefault,
                    IsAvailableForLevel: effectiveLevel >= preset.MinLevel && effectiveLevel <= preset.MaxLevel);
            }
            _cachedPresetOptions = presetOptions;
            _cachedPresetOptionsVersion = _configVersion;
            _cachedPresetOptionsLevel = effectiveLevel;
        }

        return new OpenerSelectorSnapshot(
            _resolvedSource,
            _resolvedOpenerId,
            _resolvedDisplayNameKey,
            _selectedPresetId,
            _countdownMode,
            _explicitCountdownMs,
            _ignoreTimelineOpener,
            HasTimelineOpener: _timelineSpec is not null,
            TimelineOpenerSummary: _timelineSummary,
            UserCustomOpenerName: _userCustomName,
            HasUserCustomOpener: _userCustomSpec is not null,
            BuiltInPresets: presetOptions,
            LivePhase: live.Phase,
            LiveStepIndex: live.StepIndex,
            LiveStepCount: live.StepCount);
    }

    private void Invalidate()
    {
        _configVersion++;
        _compiled = null;
        _compiledVersion = 0;
        _compiledLevel = -1;
        _cachedPresetOptions = null;
        _cachedPresetOptionsVersion = 0;
        _cachedPresetOptionsLevel = -1;
    }

    private void Recompile(int playerLevel)
    {
        _compiledVersion = _configVersion;
        _compiledLevel = playerLevel;

        // 第 3 层：ACR 内置预设（按等级同步过滤）。
        var basePreset = ResolveBuiltInPreset(playerLevel);
        var source = basePreset is not null ? OpenerSourceKind.AcrPreset : OpenerSourceKind.None;
        var openerId = basePreset?.Id;
        var displayNameKey = basePreset?.DisplayNameKey;
        var countdown = basePreset?.Countdown;
        var countdownSource = countdown is not null ? OpenerSourceKind.AcrPreset : OpenerSourceKind.None;
        var countdownSourceOpenerId = countdown is not null ? basePreset?.Id : null;
        var combatOpening = basePreset?.CombatOpening;
        var combatOpeningSource = combatOpening is not null ? OpenerSourceKind.AcrPreset : OpenerSourceKind.None;
        var combatOpeningSourceOpenerId = combatOpening is not null ? basePreset?.Id : null;

        // 第 2 层：用户自定义起手。
        if (_userCustomSpec is not null)
        {
            ApplySpecOverride(
                _userCustomSpec,
                OpenerSourceKind.UserCustom,
                _userCustomName ?? _userCustomSpec.DisplayName ?? "custom",
                playerLevel,
                ref source,
                ref openerId,
                ref displayNameKey,
                ref countdown,
                ref countdownSource,
                ref countdownSourceOpenerId,
                ref combatOpening,
                ref combatOpeningSource,
                ref combatOpeningSourceOpenerId);
        }

        // 第 1 层：活跃时间轴起手（除非用户勾选「忽略时间轴起手」）。
        if (_timelineSpec is not null && !_ignoreTimelineOpener)
        {
            var effectiveTimelineSpec = ResolveVariant(_timelineSpec, _timelineOptions);
            ApplySpecOverride(
                effectiveTimelineSpec,
                OpenerSourceKind.Timeline,
                effectiveTimelineSpec.DisplayName ?? _timelineSummary ?? "timeline",
                playerLevel,
                ref source,
                ref openerId,
                ref displayNameKey,
                ref countdown,
                ref countdownSource,
                ref countdownSourceOpenerId,
                ref combatOpening,
                ref combatOpeningSource,
                ref combatOpeningSourceOpenerId);
        }

        if (source == OpenerSourceKind.None || (countdown is null && combatOpening is null))
        {
            _compiled = null;
            _resolvedSource = OpenerSourceKind.None;
            _resolvedOpenerId = null;
            _resolvedDisplayNameKey = null;
            return;
        }

        _compiled = CompiledOpenerProgram.Compile(
            source,
            openerId ?? "opener",
            displayNameKey ?? openerId ?? "opener",
            countdown,
            combatOpening,
            _catalog,
            countdownSource: countdownSource,
            countdownSourceOpenerId: countdownSourceOpenerId,
            combatOpeningSource: combatOpeningSource,
            combatOpeningSourceOpenerId: combatOpeningSourceOpenerId);
        if (_compiled is null)
        {
            _resolvedSource = OpenerSourceKind.None;
            _resolvedOpenerId = null;
            _resolvedDisplayNameKey = null;
            return;
        }

        _resolvedSource = _compiled.Source;
        _resolvedOpenerId = _compiled.OpenerId;
        _resolvedDisplayNameKey = _compiled.DisplayNameKey;
    }

    private OpenerProgram? ResolveBuiltInPreset(int playerLevel)
    {
        if (_builtInOpeners.Length == 0)
            return null;

        if (IsExplicitOffSelection(_selectedPresetId))
            return null;

        if (!string.IsNullOrWhiteSpace(_selectedPresetId))
        {
            var explicitPreset = FindCompatiblePreset(_selectedPresetId, playerLevel);
            if (explicitPreset is not null)
                return explicitPreset;
        }

        for (var i = 0; i < _builtInOpeners.Length; i++)
        {
            var candidate = _builtInOpeners[i];
            if (candidate.IsDefault && playerLevel >= candidate.MinLevel && playerLevel <= candidate.MaxLevel)
                return candidate;
        }

        for (var i = 0; i < _builtInOpeners.Length; i++)
        {
            var candidate = _builtInOpeners[i];
            if (playerLevel >= candidate.MinLevel && playerLevel <= candidate.MaxLevel)
                return candidate;
        }

        return null;
    }

    private bool IsExplicitOffSelection(string? presetId)
    {
        if (string.IsNullOrWhiteSpace(presetId))
            return false;
        if (string.Equals(presetId, OpenerSelectorSnapshot.OffPresetId, StringComparison.Ordinal))
            return true;
        if (string.Equals(presetId, "off", StringComparison.OrdinalIgnoreCase)
            || string.Equals(presetId, "none", StringComparison.OrdinalIgnoreCase))
        {
            for (var i = 0; i < _builtInOpeners.Length; i++)
            {
                if (string.Equals(_builtInOpeners[i].Id, presetId, StringComparison.OrdinalIgnoreCase))
                    return false;
            }
            return true;
        }
        return false;
    }

    private OpenerProgram? FindCompatiblePreset(string presetId, int playerLevel)
    {
        for (var i = 0; i < _builtInOpeners.Length; i++)
        {
            var preset = _builtInOpeners[i];
            if (string.Equals(preset.Id, presetId, StringComparison.Ordinal)
                && playerLevel >= preset.MinLevel
                && playerLevel <= preset.MaxLevel)
            {
                return preset;
            }
        }
        return null;
    }

    private static TimelineOpenerOverrideSpec ResolveVariant(
        TimelineOpenerOverrideSpec spec,
        IReadOnlyDictionary<string, string>? optionValues)
    {
        if (string.IsNullOrWhiteSpace(spec.OptionKey) || spec.Variants.Count == 0 || optionValues is null)
            return spec;

        if (!optionValues.TryGetValue(spec.OptionKey, out var selectedValue) || string.IsNullOrWhiteSpace(selectedValue))
            return spec;

        for (var i = 0; i < spec.Variants.Count; i++)
        {
            if (string.Equals(spec.Variants[i].OptionValue, selectedValue, StringComparison.Ordinal))
                return spec.Variants[i].Spec;
        }

        return spec;
    }

    private void ApplySpecOverride(
        TimelineOpenerOverrideSpec spec,
        OpenerSourceKind overrideSource,
        string fallbackLabel,
        int playerLevel,
        ref OpenerSourceKind source,
        ref string? openerId,
        ref string? displayNameKey,
        ref CountdownModule? countdown,
        ref OpenerSourceKind countdownSource,
        ref string? countdownSourceOpenerId,
        ref CombatOpeningModule? combatOpening,
        ref OpenerSourceKind combatOpeningSource,
        ref string? combatOpeningSourceOpenerId)
    {
        switch (spec.Mode)
        {
            case TimelineOpenerOverrideMode.Inherit:
                return;

            case TimelineOpenerOverrideMode.None:
                source = OpenerSourceKind.None;
                openerId = null;
                displayNameKey = null;
                countdown = null;
                countdownSource = OpenerSourceKind.None;
                countdownSourceOpenerId = null;
                combatOpening = null;
                combatOpeningSource = OpenerSourceKind.None;
                combatOpeningSourceOpenerId = null;
                return;

            case TimelineOpenerOverrideMode.SelectPreset:
                var selected = !string.IsNullOrWhiteSpace(spec.PresetId)
                    ? FindCompatiblePreset(spec.PresetId, playerLevel)
                    : null;
                if (selected is not null)
                {
                    source = overrideSource;
                    openerId = selected.Id;
                    displayNameKey = spec.DisplayName ?? selected.DisplayNameKey;
                    countdown = selected.Countdown;
                    countdownSource = countdown is not null ? OpenerSourceKind.AcrPreset : OpenerSourceKind.None;
                    countdownSourceOpenerId = countdown is not null ? selected.Id : null;
                    combatOpening = selected.CombatOpening;
                    combatOpeningSource = combatOpening is not null ? OpenerSourceKind.AcrPreset : OpenerSourceKind.None;
                    combatOpeningSourceOpenerId = combatOpening is not null ? selected.Id : null;
                }
                return;

            case TimelineOpenerOverrideMode.ReplaceAll:
                source = overrideSource;
                openerId = spec.PresetId ?? fallbackLabel;
                displayNameKey = spec.DisplayName ?? fallbackLabel;
                countdown = spec.Countdown is { Mode: TimelineOpenerPartMode.Custom } cdCustom
                    ? cdCustom.CustomModule
                    : null;
                countdownSource = countdown is not null ? overrideSource : OpenerSourceKind.None;
                countdownSourceOpenerId = countdown is not null ? openerId : null;
                combatOpening = spec.CombatOpening is { Mode: TimelineOpenerPartMode.Custom } opCustom
                    ? opCustom.CustomModule
                    : null;
                combatOpeningSource = combatOpening is not null ? overrideSource : OpenerSourceKind.None;
                combatOpeningSourceOpenerId = combatOpening is not null ? openerId : null;
                return;

            case TimelineOpenerOverrideMode.OverrideParts:
                var changed = false;
                if (spec.Countdown is { } cdPart)
                {
                    switch (cdPart.Mode)
                    {
                        case TimelineOpenerPartMode.None:
                            countdown = null;
                            countdownSource = OpenerSourceKind.None;
                            countdownSourceOpenerId = null;
                            changed = true;
                            break;
                        case TimelineOpenerPartMode.Preset:
                            var cdPreset = !string.IsNullOrWhiteSpace(cdPart.PresetId)
                                ? FindCompatiblePreset(cdPart.PresetId, playerLevel)
                                : null;
                            countdown = cdPreset?.Countdown;
                            countdownSource = countdown is not null ? OpenerSourceKind.AcrPreset : OpenerSourceKind.None;
                            countdownSourceOpenerId = countdown is not null ? cdPreset?.Id : null;
                            changed = true;
                            break;
                        case TimelineOpenerPartMode.Custom:
                            countdown = cdPart.CustomModule;
                            countdownSource = countdown is not null ? overrideSource : OpenerSourceKind.None;
                            countdownSourceOpenerId = countdown is not null ? (spec.DisplayName ?? fallbackLabel) : null;
                            changed = true;
                            break;
                    }
                }

                if (spec.CombatOpening is { } opPart)
                {
                    switch (opPart.Mode)
                    {
                        case TimelineOpenerPartMode.None:
                            combatOpening = null;
                            combatOpeningSource = OpenerSourceKind.None;
                            combatOpeningSourceOpenerId = null;
                            changed = true;
                            break;
                        case TimelineOpenerPartMode.Preset:
                            var opPreset = !string.IsNullOrWhiteSpace(opPart.PresetId)
                                ? FindCompatiblePreset(opPart.PresetId, playerLevel)
                                : null;
                            combatOpening = opPreset?.CombatOpening;
                            combatOpeningSource = combatOpening is not null ? OpenerSourceKind.AcrPreset : OpenerSourceKind.None;
                            combatOpeningSourceOpenerId = combatOpening is not null ? opPreset?.Id : null;
                            changed = true;
                            break;
                        case TimelineOpenerPartMode.Custom:
                            combatOpening = opPart.CustomModule;
                            combatOpeningSource = combatOpening is not null ? overrideSource : OpenerSourceKind.None;
                            combatOpeningSourceOpenerId = combatOpening is not null ? (spec.DisplayName ?? fallbackLabel) : null;
                            changed = true;
                            break;
                    }
                }

                if (changed)
                {
                    source = countdown is null && combatOpening is null ? OpenerSourceKind.None : overrideSource;
                    openerId = spec.DisplayName ?? openerId ?? fallbackLabel;
                    displayNameKey = spec.DisplayName ?? displayNameKey ?? fallbackLabel;
                }
                return;
        }
    }

    private static string BuildSpecSummary(TimelineOpenerOverrideSpec spec)
    {
        if (!string.IsNullOrWhiteSpace(spec.DisplayName))
            return spec.DisplayName;
        return spec.Mode switch
        {
            TimelineOpenerOverrideMode.None => "none",
            TimelineOpenerOverrideMode.SelectPreset => spec.PresetId ?? "preset",
            TimelineOpenerOverrideMode.ReplaceAll => "custom",
            TimelineOpenerOverrideMode.OverrideParts => "override_parts",
            _ => "inherit"
        };
    }
}
