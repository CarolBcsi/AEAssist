using System.Collections.ObjectModel;

namespace AEAssist4.CombatRoutine.Contracts;

/// <summary>能力清单中的起手预设摘要条目，供 L3 校验与 Studio Gantt 使用。</summary>
public sealed record OpenerPresetManifestEntry(
    // 起手预设稳定标识。
    string Id,
    // 本地化显示名称键。
    string DisplayNameKey,
    // 等级同步过滤下界。
    int MinLevel,
    // 等级同步过滤上界。
    int MaxLevel,
    // 是否为默认起手预设。
    bool IsDefault,
    // 声明的倒计时轨道标识列表（保持声明序）。
    IReadOnlyList<string> CountdownTracks,
    // 是否包含非空的进战起手子模块。
    bool HasCombatOpening,
    // 进战起手步骤数量（0 表示纯倒计时起手）。
    int OpeningStepCount);

/// <summary>能力清单中的动作元数据条目，供 L3 校验与联合冷却推演使用。</summary>
public sealed record ActionCatalogManifestEntry(
    // 动作目录声明键。
    string Key,
    // 动作种类。
    ActionKind Kind,
    // 规范动作 ID（药水可为 0）。
    uint CanonicalId,
    // 是否为爆发起始动作。
    bool StartsBurst,
    // 是否为纯多目标 AoE 动作。
    bool IsOffensiveAoe);

/// <summary>
/// ACR 对外可调度与可观测的能力清单纯值：包含稳定 <see cref="AcrId"/>、动作键、设置变更键（含框架爆发开关）、
/// 命名命令名、热键键、命名事实名、职业量谱字段名、起手预设摘要与动作元数据，供时间轴编辑器与离线校验工具使用。
/// </summary>
public sealed record AcrCapabilityManifest(
    string AcrId,
    IReadOnlyList<string> ActionKeys,
    IReadOnlyList<string> MutationKeys,
    IReadOnlyList<string> CommandNames,
    IReadOnlyList<string> HotkeyKeys,
    IReadOnlyList<string> FactNames,
    IReadOnlyList<string> JobGaugeFields)
{
    /// <summary>已声明的 ACR 内置起手预设摘要列表（按 Id 升序）。</summary>
    public IReadOnlyList<OpenerPresetManifestEntry> OpenerPresets { get; init; } = [];

    /// <summary>已声明的动作目录元数据列表（按 Key 升序）。</summary>
    public IReadOnlyList<ActionCatalogManifestEntry> ActionMetadata { get; init; } = [];

    /// <summary>从 <see cref="RotationInfo"/>、未冻结或已声明的 <see cref="Rotation"/> 与可选量谱字段集合构建能力清单。</summary>
    public static AcrCapabilityManifest FromRotation(
        RotationInfo info,
        Rotation rotation,
        IReadOnlyList<string>? jobGaugeFields = null)
    {
        ArgumentNullException.ThrowIfNull(info);
        ArgumentNullException.ThrowIfNull(rotation);
        return rotation.ExportCapabilityManifest(info, jobGaugeFields);
    }

    /// <summary>从已冻结的 <see cref="FrozenRotation"/> 构建能力清单。</summary>
    public static AcrCapabilityManifest FromFrozenRotation(
        RotationInfo info,
        FrozenRotation rotation,
        IReadOnlyList<string>? jobGaugeFields = null)
    {
        ArgumentNullException.ThrowIfNull(info);
        ArgumentNullException.ThrowIfNull(rotation);
        return Build(
            info.RotationId.Value,
            rotation.ActionCatalog.Entries,
            rotation.Ui,
            rotation.Commands,
            rotation.Facts,
            jobGaugeFields,
            rotation.Openers);
    }

    internal static readonly System.Collections.Immutable.ImmutableArray<(string Key, string SettingKey, string ValuePreview, string Summary)> FrameworkMutations =
    [
        (FrameworkBurst.Enable, "framework.burst", "true", "Enable automatic burst actions."),
        (FrameworkBurst.Disable, "framework.burst", "false", "Suppress automatic burst actions."),
        (FrameworkInterrupt.Enable, "framework.interrupt", "true", "Enable automatic interrupt actions."),
        (FrameworkInterrupt.Disable, "framework.interrupt", "false", "Suppress automatic interrupt actions."),
        (FrameworkAoe.Enable, "framework.aoe", "true", "Enable automatic AoE actions."),
        (FrameworkAoe.Disable, "framework.aoe", "false", "Suppress automatic AoE actions."),
    ];

    internal static AcrCapabilityManifest Build(
        string acrId,
        IReadOnlyList<ActionCatalogEntry> actions,
        RotationUi? ui,
        IReadOnlyList<Command> commands,
        IReadOnlyList<RotationFactDeclaration> facts,
        IReadOnlyList<string>? jobGaugeFields,
        IReadOnlyList<OpenerProgram>? openers = null)
    {
        var actionKeys = DistinctSorted(actions.Select(static a => a.Key.Value));

        var mutationList = new List<string>();
        if (ui is not null)
        {
            for (var index = 0; index < ui.Mutations.Count; index++)
                mutationList.Add(ui.Mutations[index].Key);
        }
        for (var index = 0; index < FrameworkMutations.Length; index++)
            mutationList.Add(FrameworkMutations[index].Key);
        var mutationKeys = DistinctSorted(mutationList);

        var commandNames = DistinctSorted(commands.Select(static c => c.Name).Concat(FrameworkHostCommands.All));
        var hotkeyKeys = DistinctSorted(ui?.Hotkeys.Select(static h => h.Key));
        var factNames = DistinctSorted(facts.Select(static f => f.Name));
        var gaugeFields = DistinctSorted(jobGaugeFields);

        var actionMetaMap = new Dictionary<string, ActionCatalogManifestEntry>(StringComparer.Ordinal);
        for (var i = 0; i < actions.Count; i++)
        {
            var entry = actions[i];
            if (string.IsNullOrWhiteSpace(entry.Key.Value))
                continue;
            actionMetaMap.TryAdd(
                entry.Key.Value,
                new ActionCatalogManifestEntry(
                    entry.Key.Value,
                    entry.Kind,
                    entry.CanonicalId,
                    entry.StartsBurst,
                    entry.IsOffensiveAoe));
        }
        var actionMetadata = actionMetaMap.Values
            .OrderBy(static a => a.Key, StringComparer.Ordinal)
            .ToArray();

        IReadOnlyList<OpenerPresetManifestEntry> openerPresets = [];
        if (openers is { Count: > 0 })
        {
            var presetList = new List<OpenerPresetManifestEntry>(openers.Count);
            for (var i = 0; i < openers.Count; i++)
            {
                var opener = openers[i];
                if (opener is null || string.IsNullOrWhiteSpace(opener.Id))
                    continue;

                var trackIds = opener.Countdown is { Tracks.Count: > 0 }
                    ? Array.AsReadOnly(opener.Countdown.Tracks.Select(static t => t.TrackId).ToArray())
                    : ReadOnlyCollection<string>.Empty;
                var openingStepCount = opener.CombatOpening?.Steps.Count ?? 0;

                presetList.Add(new OpenerPresetManifestEntry(
                    opener.Id,
                    opener.DisplayNameKey,
                    opener.MinLevel,
                    opener.MaxLevel,
                    opener.IsDefault,
                    trackIds,
                    openingStepCount > 0,
                    openingStepCount));
            }

            presetList.Sort(static (left, right) => StringComparer.Ordinal.Compare(left.Id, right.Id));
            openerPresets = Array.AsReadOnly(presetList.ToArray());
        }

        return new AcrCapabilityManifest(
            acrId,
            actionKeys,
            mutationKeys,
            commandNames,
            hotkeyKeys,
            factNames,
            gaugeFields)
        {
            OpenerPresets = openerPresets,
            ActionMetadata = Array.AsReadOnly(actionMetadata)
        };
    }

    internal static ReadOnlyCollection<string> DistinctSorted(IEnumerable<string>? items)
    {
        if (items is null)
            return ReadOnlyCollection<string>.Empty;

        var set = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in items)
        {
            if (!string.IsNullOrWhiteSpace(item))
                set.Add(item);
        }

        if (set.Count == 0)
            return ReadOnlyCollection<string>.Empty;

        var result = set.ToArray();
        Array.Sort(result, StringComparer.Ordinal);
        return Array.AsReadOnly(result);
    }
}
