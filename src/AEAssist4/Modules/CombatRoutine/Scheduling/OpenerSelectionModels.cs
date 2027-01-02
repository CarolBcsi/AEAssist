using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.CombatRoutine;

/// <summary>单个 ACR 内置起手预设在宿主选择界面中的只读展示条目。</summary>
public sealed record OpenerPresetOption(
    // 起手方案稳定唯一标识。
    string Id,
    // 显示名称本地化键（或纯展示标签）。
    string DisplayNameKey,
    // 可选说明本地化键。
    string? DescriptionKey,
    // 是否包含倒计时子模块。
    bool HasCountdown,
    // 是否包含进战前 N 步子模块。
    bool HasCombatOpening,
    // 建议倒计时长度（毫秒，取最高倒计时轨道下界；无倒计时时为 null）。
    long? RecommendedCountdownMs,
    // 是否为当前 ACR 的默认预设。
    bool IsDefault,
    // 是否兼容当前玩家实际/同步等级。
    bool IsAvailableForLevel);

/// <summary>宿主原生起手选择器与状态胶囊共用的只读状态快照。</summary>
public sealed record OpenerSelectorSnapshot(
    // 当前实际生效的起手来源。
    OpenerSourceKind ActiveSource,
    // 当前实际生效的起手标识；未启用时为 null。
    string? ActiveOpenerId,
    // 当前实际生效的起手显示名称键；未启用时为 null。
    string? ActiveDisplayNameKey,
    // 用户为当前循环持久化的内置预设选择（null=自动默认，OffPresetId=显式关闭）。
    string? SelectedPresetId,
    // 用户配置的倒计时档位选择模式。
    OpenerCountdownMode CountdownMode,
    // 可选显式倒计时长度（毫秒）。
    long? ExplicitCountdownMs,
    // 是否忽略活跃时间轴覆盖的起手。
    bool IgnoreTimelineOpener,
    // 当前活跃时间轴是否提供了起手覆写。
    bool HasTimelineOpener,
    // 当前活跃时间轴起手的摘要展示文本；无时间轴起手时为 null。
    string? TimelineOpenerSummary,
    // 用户自定义起手的名称；未配置时为 null。
    string? UserCustomOpenerName,
    // 当前循环是否已配置有效的用户自定义起手。
    bool HasUserCustomOpener,
    // 当前 ACR 声明的全部内置预设列表（含等级兼容标记）。
    IReadOnlyList<OpenerPresetOption> BuiltInPresets,
    // 起手运行时当前阶段。
    OpenerPhase LivePhase,
    // 起手运行时当前 0 基步骤索引。
    int LiveStepIndex,
    // 起手运行时当前模块总步骤数。
    int LiveStepCount)
{
    /// <summary>显式关闭 ACR 内置起手预设的哨兵标识（传入 SetSelectedOpenerPreset）。</summary>
    public const string OffPresetId = "__off__";

    /// <summary>无活动循环时的默认空快照。</summary>
    public static OpenerSelectorSnapshot Empty { get; } = new(
        OpenerSourceKind.None,
        null,
        null,
        null,
        OpenerCountdownMode.Auto,
        null,
        false,
        false,
        null,
        null,
        false,
        [],
        OpenerPhase.Inactive,
        0,
        0);
}
