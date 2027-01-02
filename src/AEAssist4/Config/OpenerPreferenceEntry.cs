using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.Config;

/// <summary>按 (PackageId, RotationId) 持久化的用户起手偏好配置。</summary>
[Serializable]
public sealed class OpenerPreferenceEntry
{
    /// <summary>用户选择的 ACR 内置预设标识（null 表示自动默认，__off__ 表示显式关闭）。</summary>
    public string? SelectedPresetId { get; set; }

    /// <summary>倒计时起手轨道选择模式（默认 Auto）。</summary>
    public OpenerCountdownMode CountdownMode { get; set; } = OpenerCountdownMode.Auto;

    /// <summary>显式指定的倒计时长度（毫秒；可选）。</summary>
    public long? ExplicitCountdownMs { get; set; }

    /// <summary>是否忽略当前活跃时间轴覆盖的起手。</summary>
    public bool IgnoreTimelineOpener { get; set; }

    /// <summary>用户自定义起手显示名称。</summary>
    public string? UserCustomOpenerName { get; set; }

    /// <summary>用户自定义起手 JSON 文本（与 .job.json v5 "opener" 同源）。</summary>
    public string? UserCustomOpenerJson { get; set; }
}
