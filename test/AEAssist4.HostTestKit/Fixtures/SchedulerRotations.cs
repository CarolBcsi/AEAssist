using AEAssist4.CombatRoutine.Contracts;
using static AEAssist4.CombatRoutine.Tests.SchedulerScaffold;

namespace AEAssist4.CombatRoutine.Tests;

// 调度器测试用的 rotation 替身集合：基类 `TestRotation` 每帧给固定意图，其余子类各自覆盖单项行为。

public class TestRotation(ActionIntent intent) : IRotationCallbackHost
{
    public string Name => "test";
    public string Author => "test";
    public virtual IReadOnlyList<ResolverRegistration> ResolverRegistrations => [new("resolver", ResolverLane.Ogcd)];
    public virtual IReadOnlyList<OpenerProgram> Openers => [];
    public virtual ActionCatalog ActionCatalog => ActionCatalog.Empty;
    public int Calls { get; private set; }
    public virtual ResolverResult Resolve(ICombatFrame frame, string resolverKey, long epoch) { Calls++; return ResolverResult.Execute(intent); }
    public virtual LifecycleNoticeResult OnEnter() => LifecycleNoticeResult.Success;
    public virtual LifecycleNoticeResult OnExit() => LifecycleNoticeResult.Success;
    public virtual void OnUpdate(ICombatFrame frame, long epoch) { }
    public virtual void OnExecutionEvent(ExecutionEvent value, ICombatFrame frame) { }
    public void Dispose() { }
}

// 统计 OnUpdate 调用次数的 rotation 替身。
public sealed class CountingRotation(ActionIntent intent) : TestRotation(intent)
{
    public int Updates { get; private set; }
    public override void OnUpdate(ICombatFrame frame, long epoch) => Updates++;
}

// 按注册列表与预设结果序列驱动的 resolver 替身（序列项为 null 时抛异常）。
public sealed class ScriptedRotation(IReadOnlyList<ResolverRegistration> registrations, IReadOnlyList<ResolverResult?> results) : IRotationCallbackHost
{
    private int _index;
    public string Name => "scripted"; public string Author => "test";
    public IReadOnlyList<ResolverRegistration> ResolverRegistrations => registrations;
    public int Calls { get; private set; }
    public List<string> Keys { get; } = [];
    public ResolverResult Resolve(ICombatFrame frame, string key, long epoch) { Calls++; Keys.Add(key); var value = _index < results.Count ? results[_index++] : ResolverResult.NoDecision; return value ?? throw new InvalidOperationException("test"); }
    public void Dispose() { }
}

// 带三条命名命令（complete/reject/execute）的替身。
public class NamedRotation : IRotationCallbackHost
{
    public string Name => "named"; public string Author => "test";
    public IReadOnlyList<ResolverRegistration> ResolverRegistrations => [new("none", ResolverLane.Always)];
    public virtual IReadOnlyList<Command> NamedCommands => [new("complete"), new("reject"), new("execute")];
    public ResolverResult Resolve(ICombatFrame frame, string key, long epoch) => ResolverResult.NoDecision;
    public NamedCommandResult InvokeNamedCommand(ICombatFrame frame, string name, long epoch) => name switch { "complete" => NamedCommandResult.Completed, "execute" => NamedCommandResult.Execute(new(new("burst-plan"), ActionKind.Ogcd, ActionLane.Ogcd, ActionTarget.Self, Source: "command.execute")), _ => NamedCommandResult.Rejected };
    public void Dispose() { }
}

// 声明重复命名命令的替身，用于校验注册去重/冲突拒绝。
public sealed class DuplicateCommandRotation : NamedRotation
{
    public override IReadOnlyList<Command> NamedCommands => [new("same"), new("same")];
}

// 录制 Enter/Exit 与执行事件序列的替身。
public sealed class EventRotation(ActionIntent intent) : TestRotation(intent)
{
    public List<string> Events { get; } = [];
    public override LifecycleNoticeResult OnEnter() { Events.Add("Enter"); return LifecycleNoticeResult.Success; }
    public override LifecycleNoticeResult OnExit() { Events.Add("Exit"); return LifecycleNoticeResult.Success; }
    public override void OnExecutionEvent(ExecutionEvent value, ICombatFrame frame) => Events.Add(value.AttemptState?.ToString() ?? value.Kind.ToString());
}

// 每次 OnUpdate 计数并抛出异常的替身，用于验证单帧异常隔离。
public sealed class ThrowingUpdateRotation : TestRotation
{
    public ThrowingUpdateRotation() : base(Intent(10)) { }
    public int UpdateCalls { get; private set; }
    public override void OnUpdate(ICombatFrame frame, long epoch) { UpdateCalls++; throw new InvalidOperationException("test"); }
}
