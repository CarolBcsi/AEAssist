namespace AEAssist4.CombatRoutine.Contracts;

/// <summary>时间轴或用户自定义起手声明的顶层覆盖模式。</summary>
public enum TimelineOpenerOverrideMode : byte
{
    /// <summary>继承下层起手解析结果。</summary>
    Inherit = 0,

    /// <summary>显式禁用起手，直接进入纯优先级循环。</summary>
    None = 1,

    /// <summary>指定选择 ACR 声明的具名起手预设。</summary>
    SelectPreset = 2,

    /// <summary>整体替换起手（可同时提供倒计时与进战起手子模块）。</summary>
    ReplaceAll = 3,

    /// <summary>按子模块独立覆写（倒计时与进战起手各自选择 custom/preset/inherit/none）。</summary>
    OverrideParts = 4
}

/// <summary>起手单个子模块（倒计时或进战起手）的覆盖模式。</summary>
public enum TimelineOpenerPartMode : byte
{
    /// <summary>继承下层该子模块。</summary>
    Inherit = 0,

    /// <summary>禁用该子模块。</summary>
    None = 1,

    /// <summary>从指定 ACR 预设中借用该子模块。</summary>
    Preset = 2,

    /// <summary>使用自定义声明的该子模块。</summary>
    Custom = 3
}

/// <summary>倒计时子模块的覆写声明。</summary>
public sealed record TimelineCountdownPartOverride(
    // 子模块覆写模式。
    TimelineOpenerPartMode Mode,
    // Mode=Preset 时引用的 ACR 预设标识。
    string? PresetId = null,
    // Mode=Custom 时的自定义倒计时模块。
    CountdownModule? CustomModule = null);

/// <summary>进战起手子模块的覆写声明。</summary>
public sealed record TimelineCombatOpeningPartOverride(
    // 子模块覆写模式。
    TimelineOpenerPartMode Mode,
    // Mode=Preset 时引用的 ACR 预设标识。
    string? PresetId = null,
    // Mode=Custom 时的自定义进战起手模块。
    CombatOpeningModule? CustomModule = null);

/// <summary>绑定到指定时间轴选项取值的起手变体覆写声明。</summary>
public sealed record TimelineOpenerVariantOverride(
    // 对应的选项取值（匹配 TimelineOptionDefinition 允许值）。
    string OptionValue,
    // 该选项取值下生效的起手覆写规格。
    TimelineOpenerOverrideSpec Spec);

/// <summary>
/// 时间轴（<c>.job.json</c> schema v5 <c>"opener"</c> 或 <c>ITimelineJobPlan.Opener</c>）与宿主用户自定义起手共用的声明式覆写规格。
/// </summary>
public sealed record TimelineOpenerOverrideSpec(
    // 顶层覆盖模式。
    TimelineOpenerOverrideMode Mode,
    // Mode=SelectPreset 时选择的 ACR 预设标识。
    string? PresetId = null,
    // 可选绑定的时间轴策略选项键（配合 Variants 切换多起手路线）。
    string? OptionKey = null,
    // 可选显示名称（用于宿主 UI 展示）。
    string? DisplayName = null,
    // 倒计时子模块覆写声明。
    TimelineCountdownPartOverride? Countdown = null,
    // 进战起手子模块覆写声明。
    TimelineCombatOpeningPartOverride? CombatOpening = null,
    // 按 OptionKey 取值分派的起手变体列表。
    IReadOnlyList<TimelineOpenerVariantOverride>? Variants = null)
{
    /// <summary>不可变起手变体列表（null 归一化为空列表并防御性复制）。</summary>
    public IReadOnlyList<TimelineOpenerVariantOverride> Variants { get; } =
        Variants is null ? [] : Array.AsReadOnly(Variants.ToArray());
}
