namespace AEAssist4.CombatRoutine.Contracts;

/// <summary>通用（非战斗）动作种类：药水与物品走普通 catalog 条目
/// （药水把 CanonicalId 声明为 0，由宿主按用户配置解析物品 id）。</summary>
public enum UtilityKind : byte
{
    /// <summary>冲刺。</summary>
    Sprint
}

/// <summary>通用动作请求。</summary>
public readonly record struct UtilityRequest(
    // 动作种类。
    UtilityKind Kind,
    // 动作白名单键（作者设置中声明）。
    string AllowlistKey,
    // 请求来源标识。
    string Source);

/// <summary>执行事件种类（宿主在尝试/起手/请求状态发生变化时通知作者）。</summary>
public enum ExecutionEventKind : byte
{
    /// <summary>动作尝试状态变化（提交→确认/拒绝/超时/取消）。</summary>
    AttemptTransition,
    /// <summary>起手状态迁移（激活/切阶段/完成/交还/中止）。</summary>
    OpenerStateChanged,
    /// <summary>命名请求结束。</summary>
    NamedRequestTerminal
}

/// <summary>执行事件值。</summary>
public readonly record struct ExecutionEvent(
    // 事件种类。
    ExecutionEventKind Kind,
    // 关联的尝试 id；非 AttemptTransition 为 null。
    AttemptId? AttemptId,
    // 变化后的尝试状态。
    ActionAttemptState? AttemptState,
    // 事件主体的键（起手标识 / 请求源键等）。
    string Key,
    // 错误码。
    ErrorCode ErrorCode);
