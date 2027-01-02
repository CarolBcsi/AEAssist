namespace AEAssist4.CombatRoutine.Contracts;

/// <summary>单个起手方案（包含倒计时与进战起手两个独立子模块）。</summary>
public sealed class OpenerProgram
{
    /// <summary>进战起手子模块允许声明的最大步骤数。</summary>
    public const int MaxOpeningSteps = 40;

    /// <summary>构造起手方案实例。</summary>
    public OpenerProgram(
        string id,
        string displayNameKey,
        CountdownModule? countdown = null,
        CombatOpeningModule? combatOpening = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        ArgumentException.ThrowIfNullOrWhiteSpace(displayNameKey);
        Id = id;
        DisplayNameKey = displayNameKey;
        Countdown = countdown;
        CombatOpening = combatOpening;
    }

    /// <summary>稳定唯一标识（如 "standard-15s"、"2g-burst"、"doton-16s"）。</summary>
    public string Id { get; }

    /// <summary>本地化显示名称键（或纯展示标签）。</summary>
    public string DisplayNameKey { get; }

    /// <summary>可选悬停说明本地化键。</summary>
    public string? DescriptionKey { get; init; }

    /// <summary>等级同步过滤下界（默认 1）。</summary>
    public int MinLevel { get; init; } = 1;

    /// <summary>等级同步过滤上界（默认 100）。</summary>
    public int MaxLevel { get; init; } = 100;

    /// <summary>是否为本循环的默认预设（每个 Rotation 至多一个）。</summary>
    public bool IsDefault { get; init; }

    /// <summary>子模块 A：倒计时编排（null 表示无倒计时动作）。</summary>
    public CountdownModule? Countdown { get; }

    /// <summary>子模块 B：进战前 N 步编排（null 或 Steps 为空表示 N = 0，开怪即交还常规循环）。</summary>
    public CombatOpeningModule? CombatOpening { get; }

    /// <summary>创建起手方案。</summary>
    public static OpenerProgram Create(
        string id,
        string displayNameKey,
        CountdownModule? countdown = null,
        CombatOpeningModule? combatOpening = null,
        string? descriptionKey = null,
        int minLevel = 1,
        int maxLevel = 100,
        bool isDefault = false) =>
        new(id, displayNameKey, countdown, combatOpening)
        {
            DescriptionKey = descriptionKey,
            MinLevel = minLevel,
            MaxLevel = maxLevel,
            IsDefault = isDefault
        };

    internal OpenerProgram CloneForFreeze() =>
        new(Id, DisplayNameKey, Countdown?.CloneForFreeze(), CombatOpening?.CloneForFreeze())
        {
            DescriptionKey = DescriptionKey,
            MinLevel = MinLevel,
            MaxLevel = MaxLevel,
            IsDefault = IsDefault
        };

    internal void ClearDelegates()
    {
        Countdown?.ClearDelegates();
        CombatOpening?.ClearDelegates();
    }
}
