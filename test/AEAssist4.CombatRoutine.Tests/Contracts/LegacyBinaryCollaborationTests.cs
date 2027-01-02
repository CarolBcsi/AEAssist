using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Framework.MemApi;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

/// <summary>
/// Contracts v4 契约版本握手验收：验证未重编的旧 v1/v2 包在实例化前即以 <see cref="PackageResultReason.IncompatibleContractVersion"/>
/// 拒绝装载（零包侧回调），另验证声明 v4 但未注册候选/Outlook 能力的包仍可正常走常规回调并在卸载后回收 ALC。
/// </summary>
[Collection(LegacyBinaryCollaborationTests.ProbeCollection)]
public sealed class LegacyBinaryCollaborationTests
{
    internal const string ProbeCollection = "Legacy package AppDomain probes";
    private const string TraceKey = "AEASSIST.B04.TRACE";
    private const string WeakKey = "AEASSIST.B04.WEAK";
    private const string V1Folder = "LegacyV1Package";
    private const string V2Folder = "LegacyV2Package";
    private const string V1Resource = "AEAssist4.CombatRoutine.Tests.Assets.legacy-packages.LegacyV1Package.dll";
    private const string V2Resource = "AEAssist4.CombatRoutine.Tests.Assets.legacy-packages.LegacyV2Package.dll";

    [Fact]
    public void LegacyV1PackageRejectedByV4HandshakeWithoutInstantiation()
    {
        using var root = new TemporaryDirectory();
        InstallLegacyFixture(root.Path, V1Folder, V1Resource);
        var trace = new List<string>();
        var weak = new List<WeakReference>();
        AppDomain.CurrentDomain.SetData(TraceKey, trace);
        AppDomain.CurrentDomain.SetData(WeakKey, weak);
        try
        {
            var client = DispatchProxyStub.Create<IMemApiClient>((method, _) => method.Name switch
            {
                "get_IsLoggedIn" => true,
                "get_CurrentJob" => JobId.Bard,
                _ => DispatchProxyStub.Default(method.ReturnType),
            });
            using var harness = new RotationManagerTestHarness(acrRootDirectory: root.Path, client: client, initialJob: null);
            var manager = harness.Manager;

            manager.ReloadAll();
            var snapshot = manager.Snapshot;
            Assert.Equal(0, snapshot.LoadedRotationCount);
            Assert.Null(snapshot.CurrentRotation);
            var record = Assert.Single(snapshot.Records, item => item.FolderName == V1Folder);
            Assert.Equal(RotationLoadState.Failed, record.State);
            Assert.Equal(PackageResultReason.IncompatibleContractVersion, record.Reason);
            Assert.Empty(trace);
            Assert.Empty(weak);
        }
        finally
        {
            AppDomain.CurrentDomain.SetData(TraceKey, null);
            AppDomain.CurrentDomain.SetData(WeakKey, null);
        }
    }

    [Fact]
    public void LegacyV2PackageRejectedByV4HandshakeWithoutInstantiation()
    {
        using var root = new TemporaryDirectory();
        InstallLegacyFixture(root.Path, V2Folder, V2Resource);
        var trace = new List<string>();
        var weak = new List<WeakReference>();
        AppDomain.CurrentDomain.SetData(TraceKey, trace);
        AppDomain.CurrentDomain.SetData(WeakKey, weak);
        try
        {
            var client = DispatchProxyStub.Create<IMemApiClient>((method, _) => method.Name switch
            {
                "get_IsLoggedIn" => true,
                "get_CurrentJob" => JobId.Bard,
                _ => DispatchProxyStub.Default(method.ReturnType),
            });
            using var harness = new RotationManagerTestHarness(acrRootDirectory: root.Path, client: client, initialJob: null);
            var manager = harness.Manager;

            manager.ReloadAll();
            var snapshot = manager.Snapshot;
            Assert.Equal(0, snapshot.LoadedRotationCount);
            Assert.Null(snapshot.CurrentRotation);
            var record = Assert.Single(snapshot.Records, item => item.FolderName == V2Folder);
            Assert.Equal(RotationLoadState.Failed, record.State);
            Assert.Equal(PackageResultReason.IncompatibleContractVersion, record.Reason);
            Assert.Empty(trace);
            Assert.Empty(weak);
        }
        finally
        {
            AppDomain.CurrentDomain.SetData(TraceKey, null);
            AppDomain.CurrentDomain.SetData(WeakKey, null);
        }
    }

    [Fact]
    public void V4DeclaredPackageWithoutRegisteredCapabilitiesStillUsesOldCallbacks()
    {
        using var root = new TemporaryDirectory();
        const string folder = "TestB04V4NoCapability";
        var dir = Path.Combine(root.Path, folder);
        Directory.CreateDirectory(dir);
        EmitDynamicPackage(Path.Combine(dir, folder + ".dll"), BuildV4NoCapabilityPackageSource());
        var trace = new List<string>();
        var weak = new List<WeakReference>();
        AppDomain.CurrentDomain.SetData(TraceKey, trace);
        AppDomain.CurrentDomain.SetData(WeakKey, weak);
        try
        {
            JobId? currentJob = null;
            var client = DispatchProxyStub.Create<IMemApiClient>((method, _) => method.Name switch
            {
                "get_IsLoggedIn" => true,
                "get_CurrentJob" => currentJob,
                _ => DispatchProxyStub.Default(method.ReturnType),
            });
            using var harness = new RotationManagerTestHarness(acrRootDirectory: root.Path, client: client, initialJob: null);
            var manager = harness.Manager;
            manager.ReloadAll();

            var loaded = Assert.Single(manager.Snapshot.LoadedRotations);
            Assert.Equal(4, loaded.ContractVersion);
            Assert.Equal(4, loaded.Rotation.ContractVersion);
            // 声明 v4 但未显式注册候选/Outlook：不得启用新能力，也不得误报为支持。
            Assert.False(loaded.Rotation.SupportsCandidates("Gcd:legacy-gcd"));
            Assert.False(loaded.Rotation.SupportsOutlook);
            var frame = Frame(JobId.Bard);
            Assert.Equal(CandidateBuildOutcome.Unsupported, loaded.Rotation.BuildCandidates(frame, "Gcd:legacy-gcd", 1).Outcome);
            Assert.Equal(OutlookInvocationOutcome.Unsupported, loaded.Rotation.InvokeOutlook(frame, 1).Outcome);
            Assert.False(loaded.Rotation.NotifyCandidateAccepted("Gcd:legacy-gcd", new AcceptedCandidate(1, new AttemptId(0, 1), 1, new FrozenTarget(), 0)));

            currentJob = JobId.Bard;
            Assert.True(manager.SelectRotationByKey("test.b04.v4nocap::main"));
            Assert.Equal(["v4.enter"], trace);
            var generation = Assert.Single(weak);

            // v4 常规调用入口仍走常规回调与 WorldHints 字段。
            var hintsFrame = Frame(JobId.Bard, new WorldHints { IsAvailable = true, MaxCastTimeMs = 900 }, holdCasts: true);
            var resolved = loaded.Rotation.Resolve(hintsFrame, "Gcd:legacy-gcd", 4);
            Assert.Equal(ResolverOutcome.Execute, resolved.Outcome);
            Assert.Equal("v4-legacy", resolved.Intent.Source);
            Assert.Equal(["v4.gcd", "v4.gcd.hints=1|900"], trace.Skip(1).ToArray());
            Assert.Equal(NamedCommandResult.Completed, loaded.Rotation.InvokeNamedCommand(hintsFrame, "legacy.cmd", 4));
            loaded.Rotation.OnUpdate(hintsFrame, 4);
            Assert.Equal("v4.command", trace[^2]);
            Assert.Equal("v4.update", trace[^1]);

            var proxy = loaded.Rotation;
            Assert.True(manager.Unload(folder));
            Assert.Equal(0, manager.Snapshot.LoadedRotationCount);
            Assert.Equal("v4.exit", trace[^1]);
            var traceCount = trace.Count;
            Assert.Equal(ResolverOutcome.NoDecision, proxy.Resolve(hintsFrame, "Gcd:legacy-gcd", 5).Outcome);
            Assert.Equal(NamedCommandResult.Rejected, proxy.InvokeNamedCommand(hintsFrame, "legacy.cmd", 5));
            proxy.OnUpdate(hintsFrame, 5);
            Assert.Equal(traceCount, trace.Count);
            CollectUntilUnloaded(generation);
            Assert.False(generation.IsAlive, "卸载后 v4 无能力包 ALC 未被 GC 回收");
        }
        finally
        {
            AppDomain.CurrentDomain.SetData(TraceKey, null);
            AppDomain.CurrentDomain.SetData(WeakKey, null);
        }
    }

    private static FrameView Frame(JobId job, WorldHints? hints = null, bool holdCasts = false)
    {
        var frame = new CombatFrame { Player = new() { JobId = job } };
        if (hints is { } value)
            frame = frame with { WorldHints = value };
        var view = new FrameView();
        view.Update(in frame, holdCasts);
        return view;
    }

    private static void InstallLegacyFixture(string acrRoot, string folder, string resourceName)
    {
        var dir = Path.Combine(acrRoot, folder);
        Directory.CreateDirectory(dir);
        using var stream = typeof(LegacyBinaryCollaborationTests).Assembly.GetManifestResourceStream(resourceName)
            ?? throw new InvalidOperationException($"Missing embedded legacy package resource '{resourceName}'.");
        using var file = File.Create(Path.Combine(dir, folder + ".dll"));
        stream.CopyTo(file);
    }

    private static void EmitDynamicPackage(string outputPath, string source)
    {
        var runtimeDir = Path.GetDirectoryName(typeof(object).Assembly.Location)!;
        var references = new MetadataReference[]
        {
            MetadataReference.CreateFromFile(typeof(object).Assembly.Location),
            MetadataReference.CreateFromFile(Path.Combine(runtimeDir, "System.Runtime.dll")),
            MetadataReference.CreateFromFile(Path.Combine(runtimeDir, "System.Collections.dll")),
            MetadataReference.CreateFromFile(typeof(IRoutinePackage).Assembly.Location),
        };
        var compilation = CSharpCompilation.Create(
            Path.GetFileNameWithoutExtension(outputPath),
            [CSharpSyntaxTree.ParseText(source)],
            references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        var result = compilation.Emit(outputPath);
        Assert.True(result.Success, string.Join(Environment.NewLine, result.Diagnostics));
    }

    private static string BuildV4NoCapabilityPackageSource() => """
        using System;
        using System.Collections.Generic;
        using AEAssist4.CombatRoutine.Contracts;

        [assembly: CombatRoutinePackage("test.b04.v4nocap", ContractVersion = 4)]

        namespace TestB04V4NoCapability;

        public sealed class Entry : IRoutinePackage
        {
            public PackageId PackageId => new("test.b04.v4nocap");

            public IReadOnlyList<RotationInfo> GetRotations() => new RotationInfo[]
            {
                new RotationInfo(new RotationId("main"), "V4 No Capability", "Tests", new[] { JobId.Bard }, 1, 100),
            };

            public Rotation CreateRotation(RotationId rotationId) => Rotation.Create()
                .Resolver(ResolverLane.Gcd, "legacy-gcd", OldGcd)
                .Command("legacy.cmd", OldCommand)
                .OnEnter(Enter)
                .OnExit(Exit)
                .OnUpdate(Update);

            private static ResolverResult OldGcd(ICombatFrame frame, IResolverContext context)
            {
                Trace("v4.gcd");
                var hints = frame.WorldHints;
                Trace("v4.gcd.hints=" + (hints.IsAvailable ? "1" : "0")
                    + "|" + (hints.MaxCastTimeMs.HasValue ? hints.MaxCastTimeMs.Value.ToString() : "null"));
                return ResolverResult.Execute(new ActionIntent(new ActionCatalogKey("legacy-gcd"), ActionKind.Gcd, ActionLane.Gcd, ActionTarget.Self, Source: "v4-legacy"));
            }

            private static NamedCommandResult OldCommand(ICombatFrame frame, INamedCommandContext context)
            {
                Trace("v4.command");
                return NamedCommandResult.Completed;
            }

            private static void Enter(ILifecycleContext context)
            {
                Trace("v4.enter");
                Register();
            }

            private static void Exit(ILifecycleContext context) => Trace("v4.exit");

            private static void Update(ICombatFrame frame, ILifecycleContext context) => Trace("v4.update");

            private static void Trace(string line)
            {
                if (AppDomain.CurrentDomain.GetData("AEASSIST.B04.TRACE") is List<string> lines)
                    lines.Add(line);
            }

            private static void Register()
            {
                if (AppDomain.CurrentDomain.GetData("AEASSIST.B04.WEAK") is List<WeakReference> weak)
                    weak.Add(new WeakReference(typeof(Entry).Assembly));
            }
        }
        """;

    private static void CollectUntilUnloaded(WeakReference weak)
    {
        var retries = int.TryParse(Environment.GetEnvironmentVariable("AEASSIST_UNLOAD_GC_RETRIES"), out var configured)
            ? configured
            : 10;
        for (var attempt = 0; weak.IsAlive && attempt < retries; attempt++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
        }
    }

    // 在独立非内联帧里比较弱引用目标，避免测试方法栈上残留旧程序集的强引用而干扰 GC 回收断言。
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private static bool SameGeneration(WeakReference left, WeakReference right)
        => ReferenceEquals(left.Target, right.Target);
}
