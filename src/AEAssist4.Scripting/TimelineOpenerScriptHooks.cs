using System.Collections.Frozen;
using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.Scripting;

/// <summary>
/// 单条时间轴起手脚本动态步骤钩子的绑定记录（归属变体、子模块、步骤标识、处理函数键、源码范围与运行时委托）。
/// </summary>
public sealed record TimelineOpenerStepHookBinding(
    string HookKey,
    string HandlerKey,
    string? VariantOptionValue,
    bool IsCountdown,
    string? TrackId,
    string StepId,
    OpenerStepHook Hook,
    TimelineSourceSpan? HandlerSpan);

/// <summary>
/// 已提取时间轴起手脚本的动态步骤钩子只读注册表：
/// 供宿主在构建 <c>CompiledOpenerProgram</c> 时一次性解析并绑定 <see cref="OpenerStepHook"/> 委托，保证热路径零分配。
/// </summary>
public sealed class TimelineOpenerScriptHooks
{
    private readonly FrozenDictionary<string, OpenerStepHook> _byHookKey;
    private readonly FrozenDictionary<string, OpenerStepHook> _byHandlerKey;

    /// <summary>无任何步骤钩子的空注册表实例。</summary>
    public static TimelineOpenerScriptHooks Empty { get; } = new([]);

    /// <summary>使用已验证的起手步骤钩子绑定列表构造只读注册表。</summary>
    public TimelineOpenerScriptHooks(IReadOnlyList<TimelineOpenerStepHookBinding> bindings)
    {
        ArgumentNullException.ThrowIfNull(bindings);

        if (bindings.Count == 0)
        {
            Bindings = [];
            _byHookKey = FrozenDictionary<string, OpenerStepHook>.Empty;
            _byHandlerKey = FrozenDictionary<string, OpenerStepHook>.Empty;
            return;
        }

        var copied = new TimelineOpenerStepHookBinding[bindings.Count];
        var byHookKey = new Dictionary<string, OpenerStepHook>(bindings.Count, StringComparer.Ordinal);
        var byHandlerKey = new Dictionary<string, OpenerStepHook>(bindings.Count, StringComparer.Ordinal);

        for (var i = 0; i < bindings.Count; i++)
        {
            var binding = bindings[i];
            copied[i] = binding;
            byHookKey[binding.HookKey] = binding.Hook;
            byHandlerKey.TryAdd(binding.HandlerKey, binding.Hook);
        }

        Bindings = Array.AsReadOnly(copied);
        _byHookKey = byHookKey.ToFrozenDictionary(StringComparer.Ordinal);
        _byHandlerKey = byHandlerKey.ToFrozenDictionary(StringComparer.Ordinal);
    }

    /// <summary>全部起手步骤钩子绑定记录（按提取顺序排列）。</summary>
    public IReadOnlyList<TimelineOpenerStepHookBinding> Bindings { get; }

    /// <summary>按确定性钩子键索引的步骤钩子委托只读映射。</summary>
    public IReadOnlyDictionary<string, OpenerStepHook> ByHookKey => _byHookKey;

    /// <summary>按静态分析处理函数键索引的步骤钩子委托只读映射。</summary>
    public IReadOnlyDictionary<string, OpenerStepHook> ByHandlerKey => _byHandlerKey;

    /// <summary>已绑定的步骤钩子总数。</summary>
    public int Count => Bindings.Count;

    /// <summary>注册表是否为空。</summary>
    public bool IsEmpty => Bindings.Count == 0;

    /// <summary>按确定性钩子键查找对应的 <see cref="OpenerStepHook"/> 委托。</summary>
    public bool TryGetHook(string hookKey, out OpenerStepHook? hook)
    {
        if (string.IsNullOrEmpty(hookKey))
        {
            hook = null;
            return false;
        }

        return _byHookKey.TryGetValue(hookKey, out hook);
    }

    /// <summary>按倒计时轨道与步骤标识查找对应的 <see cref="OpenerStepHook"/> 委托。</summary>
    public bool TryGetCountdownHook(
        string trackId,
        string stepId,
        out OpenerStepHook? hook,
        string? variantOptionValue = null)
        => TryGetHook(BuildCountdownHookKey(trackId, stepId, variantOptionValue), out hook);

    /// <summary>按进战起手步骤标识查找对应的 <see cref="OpenerStepHook"/> 委托。</summary>
    public bool TryGetOpeningHook(
        string stepId,
        out OpenerStepHook? hook,
        string? variantOptionValue = null)
        => TryGetHook(BuildOpeningHookKey(stepId, variantOptionValue), out hook);

    /// <summary>构造倒计时步骤的确定性钩子键。</summary>
    public static string BuildCountdownHookKey(
        string trackId,
        string stepId,
        string? variantOptionValue = null)
        => string.IsNullOrEmpty(variantOptionValue)
            ? $"countdown:{trackId}:{stepId}"
            : $"variant:{variantOptionValue}:countdown:{trackId}:{stepId}";

    /// <summary>构造进战起手步骤的确定性钩子键。</summary>
    public static string BuildOpeningHookKey(
        string stepId,
        string? variantOptionValue = null)
        => string.IsNullOrEmpty(variantOptionValue)
            ? $"opening:{stepId}"
            : $"variant:{variantOptionValue}:opening:{stepId}";
}
