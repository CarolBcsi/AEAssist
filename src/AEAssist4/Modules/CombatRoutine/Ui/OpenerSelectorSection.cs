using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.ImGuiEx.Controls;
using AEAssist4.ImGuiEx.Layout;
using AEAssist4.ImGuiEx.Primitives;
using AEAssist4.ImGuiEx.Safety;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;

namespace AEAssist4.CombatRoutine.Ui;

/// <summary>
/// 宿主原生起手与倒计时选择器区块（浮岛风格，供设置抽屉与 ACR 总览共用）：
/// 展示当前生效来源、实时阶段/步数、ACR 内置预设、倒计时档位、忽略时间轴起手开关及自定义起手 JSON 导入。
/// </summary>
internal sealed class OpenerSelectorSection
{
    private const int CustomNameMaxLength = 128;
    private const int CustomJsonMaxLength = 32_768;

    /// <summary>全部可选倒计时档位模式（按 UI 展示顺序）。</summary>
    internal static readonly System.Collections.Immutable.ImmutableArray<OpenerCountdownMode> CountdownModes =
    [
        OpenerCountdownMode.Auto,
        OpenerCountdownMode.Fixed21s,
        OpenerCountdownMode.Fixed15s,
        OpenerCountdownMode.Fixed10s,
        OpenerCountdownMode.Fixed5s,
        OpenerCountdownMode.Fixed0s,
        OpenerCountdownMode.Off,
    ];

    private readonly Action _drawCardBody;
    private readonly Action _drawPresetOptions;
    private readonly Action _drawCountdownOptions;

    private bool _expanded = true;
    private bool _showCustomEditor;
    private string _customName = string.Empty;
    private string _customJson = string.Empty;
    private string? _customError;
    private bool _customSaved;

    private ICombatRoutineService? _drawService;
    private OpenerSelectorSnapshot? _drawSnapshot;
    private Vector4 _drawAccent;

    // 标题栏右侧摘要缓存：稳态每帧零堆分配。
    private OpenerSourceKind _cachedSummarySource;
    private string? _cachedSummaryOpenerId;
    private string? _cachedSummaryDisplayKey;
    private string? _cachedSummaryTimelineSummary;
    private string? _cachedSummaryCustomName;
    private OpenerPhase _cachedSummaryPhase;
    private int _cachedSummaryStepIndex;
    private int _cachedSummaryStepCount;
    private string? _cachedSummaryTitleCheck;
    private string _cachedSummaryText = string.Empty;

    public OpenerSelectorSection()
    {
        _drawCardBody = DrawCardBody;
        _drawPresetOptions = DrawPresetOptions;
        _drawCountdownOptions = DrawCountdownOptions;
    }

    /// <summary>清空编辑草稿与临时提示状态（切换 ACR 时调用）。</summary>
    public void Reset()
    {
        _showCustomEditor = false;
        _customName = string.Empty;
        _customJson = string.Empty;
        _customError = null;
        _customSaved = false;
        _cachedSummaryTitleCheck = null;
    }

    /// <summary>绘制起手与倒计时可折叠卡片。</summary>
    public void Draw(ICombatRoutineService combatRoutine, Vector4 accent, string cardId = "opener-selector")
    {
        var snapshot = combatRoutine.GetOpenerSelectorSnapshot();
        _drawService = combatRoutine;
        _drawSnapshot = snapshot;
        _drawAccent = accent;
        try
        {
            CollapsibleCard.Draw(
                cardId,
                App.Loc("combat.opener_section_title"), // 起手与倒计时
                IslandGlyph.Play,
                accent,
                ref _expanded,
                _drawCardBody,
                summary: CachedHeaderSummary(snapshot));
        }
        finally
        {
            _drawService = null;
            _drawSnapshot = null;
        }
    }

    private void DrawCardBody()
    {
        if (_drawService is not { } service || _drawSnapshot is not { } snapshot)
            return;

        var scale = ImGuiHelpers.GlobalScale;
        var overriddenByTimeline = snapshot.HasTimelineOpener && !snapshot.IgnoreTimelineOpener;

        // 1. 当前生效起手状态、来源徽章与实时阶段/步数。
        StatusBadge.Draw(SourceLabel(snapshot.ActiveSource), SourceColor(snapshot.ActiveSource, _drawAccent), "##opener-src-badge");
        ImGui.SameLine(0f, 8f * scale);
        UiText.Label(FormatActiveOpenerName(snapshot));
        if (snapshot.LivePhase != OpenerPhase.Inactive)
        {
            ImGui.SameLine(0f, 8f * scale);
            StatusBadge.Draw(FormatLivePhaseBadge(snapshot), PhaseColor(snapshot.LivePhase, _drawAccent), "##opener-live-phase");
        }

        if (overriddenByTimeline && !string.IsNullOrWhiteSpace(snapshot.TimelineOpenerSummary))
            UiText.Disabled(snapshot.TimelineOpenerSummary);
        else if (!overriddenByTimeline && snapshot.HasUserCustomOpener)
            UiText.Disabled(App.Loc("combat.opener_overridden_by_custom_hint")); // 当前正使用自定义起手，清除自定义起手后内置预设生效。

        // 2. ACR 内置起手预设选择（受等级同步过滤；时间轴覆盖时置灰并说明原因）。
        var presetDescription = overriddenByTimeline
            ? App.Loc("combat.opener_overridden_by_timeline_hint") // 当前正由时间轴起手覆盖，开启「忽略时间轴起手」后可切换预设。
            : snapshot.BuiltInPresets.Count == 0
                ? App.Loc("combat.opener_preset_empty_hint") // 当前 ACR 未声明内置起手预设，可直接进入常规循环或导入自定义起手。
                : null;
        SettingRow.Combo(
            "opener-preset",
            App.Loc("combat.opener_preset_label"), // 内置起手预设
            FormatSelectedPresetPreview(snapshot),
            _drawPresetOptions,
            description: presetDescription,
            enabled: !overriddenByTimeline);

        // 3. 倒计时档位模式（Auto / 21s / 15s / 10s / 5s / 0s / Off）。
        SettingRow.Combo(
            "opener-countdown",
            App.Loc("combat.opener_countdown_label"), // 倒计时档位
            CountdownModeLabel(snapshot.CountdownMode),
            _drawCountdownOptions,
            description: App.Loc("combat.opener_countdown_hint")); // 自动按小队倒计时长度匹配兼容轨道；设为 0 秒或关闭可跳过倒计时准备。

        // 4. 忽略时间轴起手开关。
        if (SettingRow.Toggle(
                "opener-ignore-timeline",
                App.Loc("combat.opener_ignore_timeline"), // 忽略时间轴起手
                snapshot.IgnoreTimelineOpener,
                out var nextIgnore,
                description: App.Loc("combat.opener_ignore_timeline_hint"), // 开启后跳过当前时间轴声明的起手，回退使用自定义起手或 ACR 预设。
                accentColor: _drawAccent,
                badge: snapshot.HasTimelineOpener ? App.Loc("combat.opener_timeline_detected_badge") : null, // 含起手
                badgeColor: UiColors.Info))
        {
            service.SetIgnoreTimelineOpener(nextIgnore);
        }

        // 5. 用户自定义起手 JSON 导入 / 粘贴 / 清除。
        UiLayout.Divider();
        DrawCustomOpenerArea(service, snapshot, scale);
    }

    private void DrawPresetOptions()
    {
        if (_drawService is not { } service || _drawSnapshot is not { } snapshot)
            return;

        DrawPresetSelectables(service, snapshot);
    }

    private void DrawCountdownOptions()
    {
        if (_drawService is not { } service || _drawSnapshot is not { } snapshot)
            return;

        DrawCountdownModeSelectables(service, snapshot.CountdownMode);
    }

    private void DrawCustomOpenerArea(ICombatRoutineService service, OpenerSelectorSnapshot snapshot, float scale)
    {
        UiText.Label(App.Loc("combat.opener_custom_label")); // 自定义起手 JSON
        ImGui.SameLine(0f, 8f * scale);
        if (snapshot.HasUserCustomOpener)
        {
            var customLabel = string.IsNullOrWhiteSpace(snapshot.UserCustomOpenerName)
                ? App.Loc("combat.opener_custom_default_name") // 自定义起手
                : snapshot.UserCustomOpenerName;
            UiText.Disabled(App.Loc("combat.opener_custom_active_status", customLabel)); // 已启用：{0}
        }
        else
        {
            UiText.Disabled(App.Loc("combat.opener_custom_none_status")); // 未设置
        }

        var toggleLabel = _showCustomEditor
            ? App.Loc("combat.opener_custom_toggle_hide") // 收起编辑
            : App.Loc("combat.opener_custom_toggle_edit"); // 编辑 JSON
        if (IslandButton.Draw("##opener-custom-toggle", toggleLabel, IslandButtonKind.Bordered, _drawAccent, isOn: _showCustomEditor))
        {
            _showCustomEditor = !_showCustomEditor;
            if (_showCustomEditor && string.IsNullOrEmpty(_customName) && !string.IsNullOrWhiteSpace(snapshot.UserCustomOpenerName))
                _customName = snapshot.UserCustomOpenerName;
        }

        if (snapshot.HasUserCustomOpener)
        {
            ImGui.SameLine(0f, 6f * scale);
            if (IslandButton.Draw("##opener-custom-clear-quick", App.Loc("combat.opener_custom_clear"), IslandButtonKind.Ghost, _drawAccent)) // 清除自定义
            {
                service.TrySetUserCustomOpenerJson(null, null, out _);
                _customName = string.Empty;
                _customJson = string.Empty;
                _customError = null;
                _customSaved = false;
            }
        }

        if (!_showCustomEditor)
            return;

        UiLayout.Spacer();
        var nameLabel = App.Loc("combat.opener_custom_name_label"); // 名称
        UiText.Label(nameLabel);
        ImGui.SameLine(0f, 8f * scale);
        using (UiLayout.WithItemWidth(220f))
            UiInput.Text("##opener-custom-name", ref _customName, CustomNameMaxLength);
        UiTooltip.ForLast(App.Loc("combat.opener_custom_name_hint")); // 可选显示名称，留空则使用 JSON 内声明的名称。

        UiText.Disabled(App.Loc("combat.opener_custom_json_hint")); // 粘贴起手 JSON 后点击应用；语法或步骤有误时会显示具体错误。
        ImGui.InputTextMultiline("##opener-custom-json", ref _customJson, CustomJsonMaxLength, new Vector2(-1f, 130f * scale));

        if (IslandButton.Draw("##opener-custom-apply", App.Loc("combat.opener_custom_apply"), IslandButtonKind.Primary, _drawAccent)) // 应用
        {
            if (string.IsNullOrWhiteSpace(_customJson))
            {
                _customSaved = false;
                _customError = App.Loc("combat.opener_custom_empty_error"); // 请先输入或粘贴起手 JSON 内容。
            }
            else if (service.TrySetUserCustomOpenerJson(
                string.IsNullOrWhiteSpace(_customName) ? null : _customName.Trim(),
                _customJson,
                out var error))
            {
                _customError = null;
                _customSaved = true;
            }
            else
            {
                _customSaved = false;
                _customError = string.IsNullOrWhiteSpace(error)
                    ? App.Loc("combat.opener_custom_error_badge") // JSON 校验失败
                    : error;
            }
        }

        ImGui.SameLine(0f, 6f * scale);
        if (IslandButton.Draw("##opener-custom-paste", App.Loc("combat.opener_custom_paste"), IslandButtonKind.Bordered, _drawAccent)) // 从剪贴板粘贴
        {
            var clipboard = ImGui.GetClipboardText();
            if (string.IsNullOrWhiteSpace(clipboard))
            {
                _customSaved = false;
                _customError = App.Loc("combat.opener_custom_clipboard_empty_error"); // 剪贴板为空，未读取到 JSON 内容。
            }
            else
            {
                _customJson = clipboard;
                _customError = null;
                _customSaved = false;
            }
        }

        var canClear = snapshot.HasUserCustomOpener
            || !string.IsNullOrEmpty(_customJson)
            || !string.IsNullOrEmpty(_customName);
        ImGui.SameLine(0f, 6f * scale);
        if (IslandButton.Draw("##opener-custom-clear", App.Loc("combat.opener_custom_clear"), IslandButtonKind.Ghost, _drawAccent, enabled: canClear)) // 清除自定义
        {
            service.TrySetUserCustomOpenerJson(null, null, out _);
            _customName = string.Empty;
            _customJson = string.Empty;
            _customError = null;
            _customSaved = false;
        }

        if (_customError is not null)
        {
            UiLayout.Spacer();
            StatusBadge.Error(App.Loc("combat.opener_custom_error_badge")); // JSON 校验失败
            UiText.Wrapped(_customError);
        }
        else if (_customSaved)
        {
            UiLayout.Spacer();
            StatusBadge.Success(App.Loc("combat.opener_custom_saved_badge")); // 已应用自定义起手
        }
    }

    private string CachedHeaderSummary(OpenerSelectorSnapshot snapshot)
    {
        var check = App.Loc("combat.opener_section_title"); // 起手与倒计时
        if (string.Equals(_cachedSummaryTitleCheck, check, StringComparison.Ordinal)
            && _cachedSummarySource == snapshot.ActiveSource
            && string.Equals(_cachedSummaryOpenerId, snapshot.ActiveOpenerId, StringComparison.Ordinal)
            && string.Equals(_cachedSummaryDisplayKey, snapshot.ActiveDisplayNameKey, StringComparison.Ordinal)
            && string.Equals(_cachedSummaryTimelineSummary, snapshot.TimelineOpenerSummary, StringComparison.Ordinal)
            && string.Equals(_cachedSummaryCustomName, snapshot.UserCustomOpenerName, StringComparison.Ordinal)
            && _cachedSummaryPhase == snapshot.LivePhase
            && _cachedSummaryStepIndex == snapshot.LiveStepIndex
            && _cachedSummaryStepCount == snapshot.LiveStepCount)
        {
            return _cachedSummaryText;
        }

        _cachedSummaryTitleCheck = check;
        _cachedSummarySource = snapshot.ActiveSource;
        _cachedSummaryOpenerId = snapshot.ActiveOpenerId;
        _cachedSummaryDisplayKey = snapshot.ActiveDisplayNameKey;
        _cachedSummaryTimelineSummary = snapshot.TimelineOpenerSummary;
        _cachedSummaryCustomName = snapshot.UserCustomOpenerName;
        _cachedSummaryPhase = snapshot.LivePhase;
        _cachedSummaryStepIndex = snapshot.LiveStepIndex;
        _cachedSummaryStepCount = snapshot.LiveStepCount;
        _cachedSummaryText = FormatHeaderSummary(snapshot);
        return _cachedSummaryText;
    }

    /// <summary>绘制内置起手预设的可点选下拉条目（供状态胶囊与设置抽屉共用）。</summary>
    internal static void DrawPresetSelectables(ICombatRoutineService service, OpenerSelectorSnapshot snapshot)
    {
        var selected = snapshot.SelectedPresetId;
        var isAuto = string.IsNullOrWhiteSpace(selected);
        var defaultPreset = FindDefaultPreset(snapshot.BuiltInPresets);
        var autoLabel = defaultPreset is not null
            ? App.Loc("combat.opener_preset_auto_named", ResolveDisplayLabel(defaultPreset.DisplayNameKey)) // 自动默认（{0}）
            : App.Loc("combat.opener_preset_auto"); // 自动默认
        using (ImRaii.PushId("auto"))
        {
            if (UiSelect.Selectable(autoLabel, isAuto))
                service.SetSelectedOpenerPreset(null);
        }

        for (var index = 0; index < snapshot.BuiltInPresets.Count; index++)
        {
            var preset = snapshot.BuiltInPresets[index];
            using var id = ImRaii.PushId(index);
            var isSelected = string.Equals(selected, preset.Id, StringComparison.Ordinal);
            var label = FormatPresetOptionLabel(preset);
            using (UiLayout.Disabled(!preset.IsAvailableForLevel))
            {
                if (UiSelect.Selectable(label, isSelected))
                    service.SetSelectedOpenerPreset(preset.Id);
            }

            var tooltip = FormatPresetTooltip(preset);
            if (!string.IsNullOrEmpty(tooltip))
                UiTooltip.ForLast(tooltip, allowWhenDisabled: !preset.IsAvailableForLevel);
        }

        UiLayout.Divider();
        var isOff = IsOffPresetId(selected);
        using (ImRaii.PushId("off"))
        {
            if (UiSelect.Selectable(App.Loc("combat.opener_preset_off"), isOff)) // 关闭起手
                service.SetSelectedOpenerPreset(OpenerSelectorSnapshot.OffPresetId);
        }
    }

    /// <summary>绘制倒计时档位的可点选下拉条目（供状态胶囊与设置抽屉共用）。</summary>
    internal static void DrawCountdownModeSelectables(ICombatRoutineService service, OpenerCountdownMode current)
    {
        for (var index = 0; index < CountdownModes.Length; index++)
        {
            var mode = CountdownModes[index];
            using var id = ImRaii.PushId(index);
            if (UiSelect.Selectable(CountdownModeLabel(mode), mode == current))
                service.SetOpenerCountdownMode(mode);
        }
    }

    /// <summary>判断选中的预设标识是否表示显式关闭内置起手。</summary>
    internal static bool IsOffPresetId(string? selectedPresetId)
        => string.Equals(selectedPresetId, OpenerSelectorSnapshot.OffPresetId, StringComparison.OrdinalIgnoreCase);

    /// <summary>将起手来源映射为本地化短标签。</summary>
    internal static string SourceLabel(OpenerSourceKind source) => source switch
    {
        OpenerSourceKind.Timeline => App.Loc("combat.opener_source_timeline"), // 时间轴
        OpenerSourceKind.UserCustom => App.Loc("combat.opener_source_custom"), // 自定义
        OpenerSourceKind.AcrPreset => App.Loc("combat.opener_source_acr"),     // ACR
        _ => App.Loc("combat.opener_source_off"),                              // 关闭
    };

    /// <summary>将起手来源映射为浮岛语义色。</summary>
    internal static Vector4 SourceColor(OpenerSourceKind source, Vector4 accent) => source switch
    {
        OpenerSourceKind.Timeline => UiColors.Info,
        OpenerSourceKind.UserCustom => accent,
        OpenerSourceKind.AcrPreset => UiColors.Success,
        _ => UiColors.IslandGrip,
    };

    /// <summary>将倒计时档位模式映射为本地化显示文案。</summary>
    internal static string CountdownModeLabel(OpenerCountdownMode mode) => mode switch
    {
        OpenerCountdownMode.Fixed21s => App.Loc("combat.opener_cd_21s"), // 21 秒
        OpenerCountdownMode.Fixed15s => App.Loc("combat.opener_cd_15s"), // 15 秒
        OpenerCountdownMode.Fixed10s => App.Loc("combat.opener_cd_10s"), // 10 秒
        OpenerCountdownMode.Fixed5s => App.Loc("combat.opener_cd_5s"),   // 5 秒
        OpenerCountdownMode.Fixed0s => App.Loc("combat.opener_cd_0s"),   // 0 秒
        OpenerCountdownMode.Off => App.Loc("combat.opener_cd_off"),      // 关闭
        _ => App.Loc("combat.opener_cd_auto"),                           // 自动
    };

    /// <summary>将起手实时阶段映射为本地化显示文案。</summary>
    internal static string PhaseLabel(OpenerPhase phase) => phase switch
    {
        OpenerPhase.Countdown => App.Loc("combat.opener_phase_countdown"),       // 倒计时
        OpenerPhase.CombatOpening => App.Loc("combat.opener_phase_opening"),     // 进战起手
        OpenerPhase.Completed => App.Loc("combat.opener_phase_completed"),       // 已完成
        OpenerPhase.HandedBack => App.Loc("combat.opener_phase_handed_back"),    // 已交还循环
        OpenerPhase.Aborted => App.Loc("combat.opener_phase_aborted"),           // 已中止
        _ => App.Loc("combat.opener_phase_inactive"),                            // 待机
    };

    /// <summary>将起手实时阶段映射为浮岛语义色。</summary>
    internal static Vector4 PhaseColor(OpenerPhase phase, Vector4 accent) => phase switch
    {
        OpenerPhase.Countdown => UiColors.Info,
        OpenerPhase.CombatOpening => accent,
        OpenerPhase.Completed => UiColors.Success,
        OpenerPhase.HandedBack => UiColors.Warning,
        OpenerPhase.Aborted => UiColors.Error,
        _ => UiColors.IslandGrip,
    };

    /// <summary>解析本地化键或用户纯展示名称：键命中译文则返回译文，否则保留原始展示文本。</summary>
    internal static string ResolveDisplayLabel(string? keyOrText)
    {
        if (string.IsNullOrWhiteSpace(keyOrText))
            return string.Empty;

        var translated = App.Loc(keyOrText); // 起手名称或说明
        return string.Equals(translated, keyOrText, StringComparison.Ordinal)
            ? keyOrText
            : translated;
    }

    /// <summary>格式化当前生效起手的展示名称。</summary>
    internal static string FormatActiveOpenerName(OpenerSelectorSnapshot snapshot)
    {
        if (snapshot.ActiveSource == OpenerSourceKind.None)
            return App.Loc("combat.opener_source_off"); // 关闭

        var display = ResolveDisplayLabel(snapshot.ActiveDisplayNameKey);
        if (!string.IsNullOrEmpty(display))
            return display;

        if (snapshot.ActiveSource == OpenerSourceKind.Timeline && !string.IsNullOrWhiteSpace(snapshot.TimelineOpenerSummary))
            return snapshot.TimelineOpenerSummary;

        if (snapshot.ActiveSource == OpenerSourceKind.UserCustom && !string.IsNullOrWhiteSpace(snapshot.UserCustomOpenerName))
            return snapshot.UserCustomOpenerName;

        if (!string.IsNullOrWhiteSpace(snapshot.ActiveOpenerId))
            return snapshot.ActiveOpenerId;

        return SourceLabel(snapshot.ActiveSource);
    }

    /// <summary>格式化状态胶囊折叠提示或卡片标题栏右侧的精简起手摘要。</summary>
    internal static string FormatHeaderSummary(OpenerSelectorSnapshot snapshot)
    {
        if (snapshot.ActiveSource == OpenerSourceKind.None)
            return App.Loc("combat.opener_source_off"); // 关闭

        return App.Loc("combat.opener_source_and_name", SourceLabel(snapshot.ActiveSource), FormatActiveOpenerName(snapshot)); // {0} · {1}
    }

    /// <summary>格式化实时阶段与步数徽章文案。</summary>
    internal static string FormatLivePhaseBadge(OpenerSelectorSnapshot snapshot)
    {
        var phase = PhaseLabel(snapshot.LivePhase);
        if (snapshot.LiveStepCount <= 0 || snapshot.LivePhase is not (OpenerPhase.Countdown or OpenerPhase.CombatOpening))
            return phase;

        var step = Math.Clamp(snapshot.LiveStepIndex + 1, 1, snapshot.LiveStepCount);
        return App.Loc("combat.opener_live_step", phase, step, snapshot.LiveStepCount); // {0} {1}/{2}
    }

    /// <summary>格式化内置预设下拉框的当前选中预览文案。</summary>
    internal static string FormatSelectedPresetPreview(OpenerSelectorSnapshot snapshot)
    {
        var selected = snapshot.SelectedPresetId;
        if (IsOffPresetId(selected))
            return App.Loc("combat.opener_preset_off"); // 关闭起手

        if (!string.IsNullOrWhiteSpace(selected))
        {
            for (var index = 0; index < snapshot.BuiltInPresets.Count; index++)
            {
                var preset = snapshot.BuiltInPresets[index];
                if (string.Equals(preset.Id, selected, StringComparison.Ordinal))
                    return FormatPresetOptionLabel(preset);
            }

            return selected;
        }

        var defaultPreset = FindDefaultPreset(snapshot.BuiltInPresets);
        return defaultPreset is not null
            ? App.Loc("combat.opener_preset_auto_named", ResolveDisplayLabel(defaultPreset.DisplayNameKey)) // 自动默认（{0}）
            : App.Loc("combat.opener_preset_auto"); // 自动默认
    }

    /// <summary>格式化单条内置预设在下拉列表中的显示文案。</summary>
    internal static string FormatPresetOptionLabel(OpenerPresetOption preset)
    {
        var name = ResolveDisplayLabel(preset.DisplayNameKey);
        if (string.IsNullOrEmpty(name))
            name = preset.Id;
        return preset.IsAvailableForLevel
            ? name
            : App.Loc("combat.opener_preset_level_locked", name); // {0}（等级不符）
    }

    /// <summary>格式化单条内置预设的悬停说明（等级限制、模块组成、推荐倒计时与作者说明）。</summary>
    internal static string? FormatPresetTooltip(OpenerPresetOption preset)
    {
        var parts = new List<string>(4);
        if (!preset.IsAvailableForLevel)
            parts.Add(App.Loc("combat.opener_preset_level_unavailable_hint")); // 当前同步等级不适用该起手预设。

        if (preset.HasCountdown && preset.HasCombatOpening)
            parts.Add(App.Loc("combat.opener_preset_caps_both")); // 含倒计时与进战起手
        else if (preset.HasCountdown)
            parts.Add(App.Loc("combat.opener_preset_caps_cd")); // 仅倒计时准备
        else if (preset.HasCombatOpening)
            parts.Add(App.Loc("combat.opener_preset_caps_opening")); // 仅进战起手

        if (preset.RecommendedCountdownMs is > 0 and var cdMs)
            parts.Add(App.Loc("combat.opener_preset_recommended_cd", (int)Math.Ceiling(cdMs / 1000.0))); // 推荐倒计时：{0} 秒

        var desc = ResolveDisplayLabel(preset.DescriptionKey);
        if (!string.IsNullOrEmpty(desc))
            parts.Add(desc);

        return parts.Count == 0 ? null : string.Join("\n", parts);
    }

    private static OpenerPresetOption? FindDefaultPreset(IReadOnlyList<OpenerPresetOption> presets)
    {
        for (var index = 0; index < presets.Count; index++)
        {
            if (presets[index].IsDefault && presets[index].IsAvailableForLevel)
                return presets[index];
        }

        for (var index = 0; index < presets.Count; index++)
        {
            if (presets[index].IsDefault)
                return presets[index];
        }

        return null;
    }
}
