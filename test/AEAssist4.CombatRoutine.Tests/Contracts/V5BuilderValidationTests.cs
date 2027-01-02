using AEAssist4.CombatRoutine.Contracts;

using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

// builder 的注册约束：AoE 目标回调只许注册一次，plan 与热键绑定在 `Freeze` 时校验。
public sealed class V5BuilderValidationTests
{
    [Fact]
    public void AoeTargetingIsOptionalSingleRegistrationAndClearedWithOtherDelegates()
    {
        var builder = Rotation.Create().Resolver(ResolverLane.Always, (_, _) => ResolverResult.NoDecision);
        AoeTargetingCallback callback = (_, _, _) => default;
        builder.AoeTargeting(callback);
        Assert.Throws<InvalidOperationException>(() => builder.AoeTargeting(callback));
        var frozen = builder.Freeze();
        Assert.Same(callback, frozen.AoeTargeting);
        Assert.Throws<InvalidOperationException>(() => builder.AoeTargeting(callback));
        frozen.ClearDelegates();
        Assert.Null(frozen.AoeTargeting);
        Assert.Null(Rotation.Create().Resolver(ResolverLane.Always, (_, _) => ResolverResult.NoDecision).Freeze().AoeTargeting);
    }

    [Fact]
    public void OpenerProgramWithInvalidActionKeyOrOverlappingTracksIsRejectedAtFreeze()
    {
        var catalog = new ActionCatalog([
            new ActionCatalogEntry(new("gcd.a"), ActionKind.Gcd, 100, ActionTargetCompatibility.Hostile, false),
        ]);

        var badKeyOpener = OpenerProgram.Create(
            "bad-key",
            "opener.bad",
            combatOpening: new CombatOpeningModule([
                new OpeningStep("s1", OpenerActionRef.FromAction(new("missing.action")))
            ]));

        Assert.Throws<InvalidOperationException>(() =>
            Rotation.Create()
                .ActionCatalog(catalog)
                .Resolver(ResolverLane.Always, (_, _) => ResolverResult.NoDecision)
                .Openers(badKeyOpener)
                .Freeze());

        var overlapTracks = OpenerProgram.Create(
            "overlap",
            "opener.overlap",
            countdown: new CountdownModule([
                new CountdownTrack("5s", 4_000, 10_000, [new CountdownStep("c1", OpenerActionRef.FromAction(new("gcd.a")), CountdownTriggerKind.FixedWindow, 1_500)]),
                new CountdownTrack("10s", 9_000, 20_000, [new CountdownStep("c2", OpenerActionRef.FromAction(new("gcd.a")), CountdownTriggerKind.FixedWindow, 5_000)]),
            ]));

        Assert.Throws<InvalidOperationException>(() =>
            Rotation.Create()
                .ActionCatalog(catalog)
                .Resolver(ResolverLane.Always, (_, _) => ResolverResult.NoDecision)
                .Openers(overlapTracks)
                .Freeze());
    }

    [Fact]
    public void HotkeyBindingWithoutMatchingDeclarationIsRejectedAtFreeze()
    {
        var hotkey = new RotationHotkey("hk.bad", "label", new(VirtualKeys.VK_A), new Binding(BindingKind.Command, "nonexistent"));
        var ui = new RotationUi([], [], [hotkey]);

        Assert.Throws<InvalidOperationException>(() =>
            Rotation.Create()
                .Resolver(ResolverLane.Always, (_, _) => ResolverResult.NoDecision)
                .Command((_, _) => NamedCommandResult.Completed)
                .Ui(ui)
                .Freeze());
    }


}
