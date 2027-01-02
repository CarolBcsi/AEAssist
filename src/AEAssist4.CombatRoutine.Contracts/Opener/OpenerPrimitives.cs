namespace AEAssist4.CombatRoutine.Contracts;

/// <summary>倒计时步骤的触发模式。</summary>
public enum CountdownTriggerKind : byte
{
    /// <summary>剩余时间落入 <c>[ExpireBelowRemainingMs, TriggerAtRemainingMs]</c> 区间时触发。</summary>
    FixedWindow = 0,

    /// <summary>宿主按 <c>ActualCastTimeMs + LatencyMs + SafetyMarginMs + TargetImpactOffsetMs</c> 动态计算预读时机。</summary>
    DynamicPrecast = 1,

    /// <summary>前一步确认后经过 <c>MinDelayMs</c>（存于 <see cref="CountdownStep.TriggerAtRemainingMs"/>）触发。</summary>
    AfterPreviousStep = 2,

    /// <summary>归零/拉怪前 <c>PullLeadMs</c>（存于 <see cref="CountdownStep.TriggerAtRemainingMs"/>）触发。</summary>
    AtPull = 3
}

/// <summary>起手步骤统一动作引用的种类。</summary>
public enum OpenerActionRefKind : byte
{
    /// <summary>引用冻结动作目录中的 <see cref="ActionCatalogKey"/>。</summary>
    ActionCatalogKey = 0,

    /// <summary>引用已声明命名命令或框架共通命令。</summary>
    Command = 1,

    /// <summary>宿主按玩家职业与配置解析的爆发药。</summary>
    Potion = 2,

    /// <summary>直接指定原始游戏动作 ID（供特殊外部时间轴或未入目录共通技使用）。</summary>
    RawActionId = 3
}

/// <summary>统一动作引用（在编译/发布期解析为目录索引，热路径零分配）。</summary>
public readonly record struct OpenerActionRef(
    // 动作引用种类。
    OpenerActionRefKind Kind,
    // 动作目录键（Kind=ActionCatalogKey 时有效）。
    ActionCatalogKey ActionKey = default,
    // 命令名（Kind=Command 时有效）。
    string? CommandName = null,
    // 原始动作 ID（Kind=RawActionId 时有效）。
    uint RawActionId = 0)
{
    /// <summary>构造引用动作目录键的动作引用。</summary>
    public static OpenerActionRef FromAction(ActionCatalogKey key) =>
        new(OpenerActionRefKind.ActionCatalogKey, ActionKey: key);

    /// <summary>构造引用命名命令的动作引用。</summary>
    public static OpenerActionRef FromCommand(string commandName) =>
        new(OpenerActionRefKind.Command, CommandName: commandName);

    /// <summary>构造宿主解析爆发药的动作引用。</summary>
    public static OpenerActionRef Potion() =>
        new(OpenerActionRefKind.Potion);

    /// <summary>构造引用原始动作 ID 的动作引用。</summary>
    public static OpenerActionRef FromRawActionId(uint actionId) =>
        new(OpenerActionRefKind.RawActionId, RawActionId: actionId);
}

/// <summary>起手步骤的目标形式。</summary>
public enum OpenerTargetKind : byte
{
    /// <summary>当前目标。</summary>
    CurrentTarget = 0,

    /// <summary>本地玩家自身。</summary>
    Self = 1,

    /// <summary>当前 Boss 实体。</summary>
    Boss = 2,

    /// <summary>指定 8 人队伍标准位置（MT..D4）。</summary>
    PartyPosition = 3,

    /// <summary>焦点目标。</summary>
    Focus = 4,

    /// <summary>在当前目标脚下放置地面技能。</summary>
    GroundOnTarget = 5,

    /// <summary>在玩家自身脚下放置地面技能。</summary>
    GroundOnSelf = 6
}

/// <summary>起手步骤的声明式目标规格（纯值）。</summary>
public readonly record struct OpenerTargetSpec(
    // 目标种类。
    OpenerTargetKind Kind,
    // 队伍标准站位（Kind=PartyPosition 时有效）。
    PartyPosition PartySlot = PartyPosition.None)
{
    /// <summary>当前目标。</summary>
    public static OpenerTargetSpec CurrentTarget => new(OpenerTargetKind.CurrentTarget);

    /// <summary>本地玩家自身。</summary>
    public static OpenerTargetSpec Self => new(OpenerTargetKind.Self);

    /// <summary>当前 Boss 实体。</summary>
    public static OpenerTargetSpec Boss => new(OpenerTargetKind.Boss);

    /// <summary>焦点目标。</summary>
    public static OpenerTargetSpec Focus => new(OpenerTargetKind.Focus);

    /// <summary>当前目标脚下地面位置。</summary>
    public static OpenerTargetSpec GroundOnTarget => new(OpenerTargetKind.GroundOnTarget);

    /// <summary>自身脚下地面位置。</summary>
    public static OpenerTargetSpec GroundOnSelf => new(OpenerTargetKind.GroundOnSelf);

    /// <summary>指定队伍标准位置。</summary>
    public static OpenerTargetSpec Party(PartyPosition slot) => new(OpenerTargetKind.PartyPosition, slot);
}

/// <summary>起手步骤零分配声明式准入条件种类。</summary>
public enum OpenerConditionKind : byte
{
    /// <summary>无额外条件，总是允许。</summary>
    None = 0,

    /// <summary>玩家持有指定状态 ID。</summary>
    HasStatus = 1,

    /// <summary>玩家缺少指定状态 ID（常用于倒计时重启去重）。</summary>
    MissingStatus = 2,

    /// <summary>指定动作目录条目当前已就绪可用。</summary>
    ActionReady = 3,

    /// <summary>框架全局爆发开关已开启（未禁止爆发）。</summary>
    BurstEnabled = 4,

    /// <summary>宿主全局自动爆发药开关已开启且未禁止爆发。</summary>
    PotionEnabled = 5,

    /// <summary>当前有效范围内敌对目标数达到阈值。</summary>
    AoeCountAtLeast = 6,

    /// <summary>指定已声明布尔设置键当前值为 true。</summary>
    SettingBoolTrue = 7,

    /// <summary>交由步骤绑定的 <see cref="OpenerStepHook"/> 动态判定。</summary>
    Hook = 8
}

/// <summary>零分配声明式步骤准入条件。</summary>
public readonly record struct OpenerCondition(
    // 条件种类。
    OpenerConditionKind Kind,
    // 状态 ID（HasStatus / MissingStatus 时有效）。
    uint StatusId = 0,
    // 动作目录键（ActionReady 时有效）。
    ActionCatalogKey ActionKey = default,
    // 数值阈值（AoeCountAtLeast 时有效）。
    int Threshold = 0,
    // 布尔设置键（SettingBoolTrue 时有效）。
    string? SettingKey = null)
{
    /// <summary>无条件。</summary>
    public static OpenerCondition None => default;

    /// <summary>缺少指定状态 ID 时满足。</summary>
    public static OpenerCondition MissingStatus(uint statusId) =>
        new(OpenerConditionKind.MissingStatus, StatusId: statusId);

    /// <summary>持有指定状态 ID 时满足。</summary>
    public static OpenerCondition HasStatus(uint statusId) =>
        new(OpenerConditionKind.HasStatus, StatusId: statusId);

    /// <summary>指定动作就绪时满足。</summary>
    public static OpenerCondition ActionReady(ActionCatalogKey key) =>
        new(OpenerConditionKind.ActionReady, ActionKey: key);

    /// <summary>允许爆发时满足。</summary>
    public static OpenerCondition BurstEnabled => new(OpenerConditionKind.BurstEnabled);

    /// <summary>允许自动爆发药时满足。</summary>
    public static OpenerCondition PotionEnabled => new(OpenerConditionKind.PotionEnabled);

    /// <summary>目标数量不小于 <paramref name="count"/> 时满足。</summary>
    public static OpenerCondition AoeCountAtLeast(int count) =>
        new(OpenerConditionKind.AoeCountAtLeast, Threshold: count);

    /// <summary>指定布尔设置键为 true 时满足。</summary>
    public static OpenerCondition SettingBoolTrue(string settingKey) =>
        new(OpenerConditionKind.SettingBoolTrue, SettingKey: settingKey);

    /// <summary>由步骤钩子动态求值。</summary>
    public static OpenerCondition Hook => new(OpenerConditionKind.Hook);
}

/// <summary>起手步骤失败或超时后的处理策略。</summary>
public enum OpenerStepFailurePolicy : byte
{
    /// <summary>在允许的重试上限内重试本步。</summary>
    Retry = 0,

    /// <summary>跳过本步并推进至下一步。</summary>
    Skip = 1,

    /// <summary>立即结束起手并零空档交还常规纯优先级循环。</summary>
    HandBackToRotation = 2
}

/// <summary>进战起手子模块的常规循环回退与协同模式。</summary>
public enum OpeningFallbackMode : byte
{
    /// <summary>默认：常规帧由起手推进；遇机制/走位/射程/朝向阻断时单帧让渡给带候选与前瞻能力的常规 Resolver。</summary>
    YieldOnMechanicsBlock = 0,

    /// <summary>稀疏交错：仅在 <see cref="OpeningStep.GcdAnchor"/> 命中的锚点执行起手步，其余帧由常规纯优先级 Resolver 填充。</summary>
    InterleaveResolver = 1,

    /// <summary>严格等待当前步（仍遵守停止读条、强制断条、死亡、脱战与超时上限，不发生死锁）。</summary>
    StrictWait = 2
}

/// <summary>进战起手期间遭遇机制或走位环境阻断时的让渡策略。</summary>
public enum MechanicsYieldPolicy : byte
{
    /// <summary>GCD 默认策略：当帧让渡给带候选/前瞻的常规 Resolver 并暂停步超时计时（受最大让渡时长上界约束）。</summary>
    YieldToCandidateResolver = 0,

    /// <summary>oGCD 默认策略：暂停步超时计时原地等待安全帧。</summary>
    PauseStepWait = 1,

    /// <summary>跳过当前步直接进入下一步。</summary>
    SkipStep = 2,

    /// <summary>立即结束进战起手并零空档交还常规循环。</summary>
    HandBackToRotation = 3
}

/// <summary>
/// 进战起手期间玩家插入不匹配手动 GCD 时的偏离处理策略。
/// 默认值锁定为 <see cref="HandBackToRotation"/>（当帧零空档立即交还常规纯优先级循环）；
/// <see cref="ResyncToLaterStep"/> 与 <see cref="PauseAndResume"/> 仅作为按起手或按步骤显式 opt-in 的可选策略。
/// </summary>
public enum ManualDeviationPolicy : byte
{
    /// <summary>默认：当帧零空档立即交还常规纯优先级循环。</summary>
    HandBackToRotation = 0,

    /// <summary>可选 opt-in：向后扫描近期步骤尝试匹配重同步，无法匹配时按有界策略退化交还。</summary>
    ResyncToLaterStep = 1,

    /// <summary>可选 opt-in：在不超过最大插入 GCD 上限内暂挂起手并在前置仍有效时恢复。</summary>
    PauseAndResume = 2
}
