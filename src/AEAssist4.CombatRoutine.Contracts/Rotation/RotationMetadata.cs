using System.Numerics;

namespace AEAssist4.CombatRoutine.Contracts;

/// <summary>Rotation 元数据：作者 UI 与宿主展示/加载所用的完整描述。可空集合/目录参数在构造时规范化为空集合（而非 null）。</summary>
public readonly record struct RotationMetadata(
    // 稳定身份（包 + 循环）。
    RotationIdentity Identity,
    // 显示名称。
    string Name,
    // 作者名。
    string Author,
    // 支持的职业列表（值 = ClassJob RowId，见 <see cref="JobId"/>）。
    IReadOnlyList<JobId> SupportedJobs,
    // 最低可用等级。
    int MinLevel,
    // 最高可用等级。
    int MaxLevel,
    // 类型标签（如 "Combat"）。
    string Kind,
    // Resolver 注册列表；null 视作空。
    IReadOnlyList<ResolverRegistration>? ResolverRegistrations = null,
    // 内置起手方案列表；null 视作空。
    IReadOnlyList<OpenerProgram>? Openers = null,
    // 命名命令列表；null 视作空。
    IReadOnlyList<Command>? Commands = null,
    // 动作目录；null 视作空目录。
    ActionCatalog? ActionCatalog = null,
    // 自定义 UI tab 列表；null 视作空。
    IReadOnlyList<ICustomUiTab>? CustomUiTabs = null)
{
    /// <summary>Resolver 注册列表（null 已规范化为空集合）。</summary>
    public IReadOnlyList<ResolverRegistration> ResolverRegistrations { get; } = ResolverRegistrations ?? [];

    /// <summary>内置起手方案列表（null 已规范化为空集合）。</summary>
    public IReadOnlyList<OpenerProgram> Openers { get; } = Openers ?? [];

    /// <summary>命名命令列表（null 已规范化为空集合）。</summary>
    public IReadOnlyList<Command> Commands { get; } = Commands ?? [];

    /// <summary>动作目录（null 已规范化为空目录）。</summary>
    public ActionCatalog ActionCatalog { get; } = ActionCatalog ?? Contracts.ActionCatalog.Empty;

    /// <summary>自定义 UI tab 列表（null 已规范化为空集合）。</summary>
    public IReadOnlyList<ICustomUiTab> CustomUiTabs { get; } = CustomUiTabs ?? [];

    /// <summary>独立工具面板列表（默认为空集合）。</summary>
    public IReadOnlyList<IAcrStandalonePanel> StandalonePanels { get; init; } = [];

    /// <summary>适用内容类型；默认 Both（日常与高难通用）。</summary>
    public RotationContentKind ContentKind { get; init; } = RotationContentKind.Both;

    /// <summary>
    /// 包显式声明的契约 ABI 版本（由宿主从程序集特性命名参数解析；未标版本按 1 校验并在 v4 宿主上拒绝）。
    /// </summary>
    public int ContractVersion { get; init; } = CombatRoutineContractVersion.MinSupported;
}
