using Vintagestory.API.Common;
using Vintagestory.Common;
using Zaldaryon.Pharos.Assertions;
using Zaldaryon.Pharos.Mods;

namespace Zaldaryon.Pharos.Tests.Mods;

public sealed class ModConflictTests
{
    [Fact]
    public void Analyze_ReportsAssetPatchOrderAndHarmonySkipMetadata()
    {
        ModLoadReport report = Report(
            patches:
            [
                new PatchResult("first:patches/a.json", "first", 0, "add", "game:recipes/bread.json", "$.output", "Universal", true, PatchOutcome.Applied) { ApplyOrder = 2 },
                new PatchResult("second:patches/b.json", "second", 3, "replace", "game:recipes/bread.json", "$.output", "Universal", true, PatchOutcome.Applied) { ApplyOrder = 1 },
                new PatchResult("third:patches/c.json", "third", 1, "replace", "game:recipes/bread.json", "$.Output", "Universal", true, PatchOutcome.Applied) { ApplyOrder = 3 },
            ],
            harmony:
            [
                new HarmonyPatchRecord("Game.Foo.Run", "first.harmony", "Prefix", "First.Patches.Foo", 500, [], [], true, "first"),
                new HarmonyPatchRecord("Game.Foo.Run", "second.harmony", "Postfix", "Second.Patches.Foo", 400, ["first.harmony"], [], false, "second"),
            ]);

        ModConflictReport conflicts = ModConflicts.Analyze(report);

        ModConflictFinding overlap = Assert.Single(conflicts.Findings, finding => finding.Kind == ModConflictKind.AssetPatchOverlap);
        Assert.Equal("game:recipes/bread.json$.output", overlap.Key);
        Assert.Equal(["first", "second"], overlap.Mods);
        Assert.Contains("second[3] replace -> first[0] add", overlap.Evidence, StringComparison.Ordinal);
        Assert.Contains(conflicts.Findings, finding => finding.Kind == ModConflictKind.HarmonyPatchOverlap
            && finding.Key == "Game.Foo.Run"
            && finding.Evidence.Contains("bool prefix can skip the original", StringComparison.Ordinal));
    }

    [Fact]
    public void Analyze_ReportsPatchesFromDifferentModsThatReuseAHarmonyOwner()
    {
        ModLoadReport report = Report(harmony:
        [
            new HarmonyPatchRecord("Game.Foo.Run", "shared.harmony", "Prefix", "First.Patches.Foo", 500, [], [], false, "first"),
            new HarmonyPatchRecord("Game.Foo.Run", "shared.harmony", "Postfix", "Second.Patches.Foo", 400, [], [], false, "second"),
        ]);

        ModConflictFinding overlap = Assert.Single(ModConflicts.Analyze(report).Findings,
            finding => finding.Kind == ModConflictKind.HarmonyPatchOverlap);

        Assert.Equal(["first", "second"], overlap.Mods);
        Assert.Equal("Game.Foo.Run", overlap.Key);
    }

    [Fact]
    public void Analyze_ReportsRegistryCollisionsAndLoaderFailures()
    {
        ModLoadReport report = Report(
            loaded:
            [
                Mod("disabled", ModStatus.Disabled),
                Mod("broken", ModStatus.Errored, ModError.Loading),
            ],
            missing: ["missing@1.0"],
            registrations:
            [
                new RegistryRegistration("block", "game:stone", "first", EnumAppSide.Server, 0),
                new RegistryRegistration("block", "game:stone", "second", EnumAppSide.Server, 1),
                new RegistryRegistration("channel-tcp", "shared-channel", "first", EnumAppSide.Server, 2),
                new RegistryRegistration("channel-tcp", "shared-channel", "second", EnumAppSide.Server, 3),
                new RegistryRegistration("recipe-output", "game:bread", "first", EnumAppSide.Server, 4),
                new RegistryRegistration("recipe-output", "game:bread", "second", EnumAppSide.Server, 5),
            ]);

        ModConflictReport conflicts = ModConflicts.Analyze(report);

        Assert.Contains(conflicts.Findings, finding => finding.Kind == ModConflictKind.DuplicateBlockCode);
        Assert.Contains(conflicts.Findings, finding => finding.Kind == ModConflictKind.DuplicateNetworkChannel);
        Assert.Contains(conflicts.Findings, finding => finding.Kind == ModConflictKind.RecipeOutputCollision);
        Assert.Contains(conflicts.Findings, finding => finding.Kind == ModConflictKind.DependencyFailure);
        Assert.Contains(conflicts.Findings, finding => finding.Kind == ModConflictKind.DisabledOrErroredMod);
    }

    [Fact]
    public void Analyze_OnlyReportsChannelCollisionsWithinTheSameTransport()
    {
        ModLoadReport report = Report(registrations:
        [
            new RegistryRegistration("channel-tcp", "shared", "first", EnumAppSide.Server, 0),
            new RegistryRegistration("channel-tcp", "shared", "second", EnumAppSide.Server, 1),
            new RegistryRegistration("channel-udp", "shared", "third", EnumAppSide.Server, 4),
            new RegistryRegistration("channel-udp", "shared", "fourth", EnumAppSide.Server, 5),
            new RegistryRegistration("block", "game:stone", "single", EnumAppSide.Server, 2),
            new RegistryRegistration("block", "game:stone", "single", EnumAppSide.Server, 3),
        ]);

        ModConflictReport conflicts = ModConflicts.Analyze(report);

        ModConflictFinding[] channels = conflicts.Findings.Where(finding => finding.Kind == ModConflictKind.DuplicateNetworkChannel).ToArray();
        Assert.Equal(2, channels.Length);
        Assert.All(channels, finding => Assert.Equal("shared", finding.Key));
        Assert.Contains(channels, finding => finding.Mods.SequenceEqual(["first", "second"]));
        Assert.Contains(channels, finding => finding.Mods.SequenceEqual(["fourth", "third"]));
        Assert.DoesNotContain(channels, finding => finding.Mods.Contains("first") && finding.Mods.Contains("third"));
        Assert.DoesNotContain(conflicts.Findings, finding => finding.Kind == ModConflictKind.DuplicateBlockCode);
    }

    [Fact]
    public void Analyze_DoesNotReportRepeatedRegistrationsFromTheSameModAsConflicts()
    {
        ModLoadReport report = Report(registrations:
        [
            new RegistryRegistration("block", "game:stone", "survival", EnumAppSide.Server, 0),
            new RegistryRegistration("block", "game:stone", "survival", EnumAppSide.Server, 1),
            new RegistryRegistration("recipe-output", "game:bread", "survival", EnumAppSide.Server, 2),
            new RegistryRegistration("recipe-output", "game:bread", "survival", EnumAppSide.Server, 3),
            new RegistryRegistration("channel-tcp", "worldedit", "creative", EnumAppSide.Server, 4),
            new RegistryRegistration("channel-tcp", "worldedit", "creative", EnumAppSide.Server, 5),
        ]);

        ModConflictReport conflicts = ModConflicts.Analyze(report);

        Assert.Empty(conflicts.Findings);
    }

    [Fact]
    public void Analyze_MarksDuplicateRegistrationsWithUnknownOwnershipAsIncomplete()
    {
        ModLoadReport report = Report(registrations:
        [
            new RegistryRegistration("block", "game:stone", "known-mod", EnumAppSide.Server, 0),
            new RegistryRegistration("block", "game:stone", null, EnumAppSide.Server, 1),
        ]);

        ModConflictReport conflicts = ModConflicts.Analyze(report);

        Assert.Empty(conflicts.Findings);
        Assert.False(conflicts.IsComplete);
        Assert.Contains(conflicts.Notes, note => note.Contains("ownership is unknown for block 'game:stone'", StringComparison.Ordinal));
        Assert.Throws<PharosAssertException>(() => PharosAssert.NoConflicts(conflicts));

        ModConflictReport singleUnknownRegistration = ModConflicts.Analyze(Report(registrations:
        [
            new RegistryRegistration("block", "game:single", null, EnumAppSide.Server, 0),
        ]));
        Assert.True(singleUnknownRegistration.IsComplete);
    }

    [Fact]
    public void NoConflicts_AppliesAllowPatternsAndFailsOnCoverageGaps()
    {
        ModConflictReport report = new(
            [new ModConflictFinding(ModConflictKind.AssetPatchOverlap, ModConflictSeverity.Warning, EnumAppSide.Server,
                "game:recipes/grid/bread", ["first", "second"], "order")], []);

        PharosAssert.NoConflicts(report, "game:recipes/grid/bread*");
        PharosAssertException failure = Assert.Throws<PharosAssertException>(() => PharosAssert.NoConflicts(report));
        Assert.Contains("AssetPatchOverlap", failure.Message);
        Assert.Throws<PharosAssertException>(() => PharosAssert.NoConflicts(new ModConflictReport([], ["registry hooks unavailable"])));
        Assert.Throws<PharosAssertException>(() => PharosAssert.NoConflicts(new ModConflictReport([], ["Server: JSON patch inspection is unavailable."])));
        Assert.Throws<PharosAssertException>(() => PharosAssert.NoConflicts(new ModConflictReport([], ["Server: Registry conflict inspection is incomplete: item hook missing."])));
    }

    [Fact]
    public void NoPatchOverlap_OnlyFailsWhenTheSelectedModIsInAnAssetOverlap()
    {
        ModConflictReport report = new(
            [new ModConflictFinding(ModConflictKind.AssetPatchOverlap, ModConflictSeverity.Warning, EnumAppSide.Client,
                "game:entities/hare", ["first", "second"], "overlap")], []);

        PharosAssert.NoPatchOverlap(report, "unrelated");
        PharosAssertException failure = Assert.Throws<PharosAssertException>(() => PharosAssert.NoPatchOverlap(report, "second"));
        Assert.Contains("game:entities/hare", failure.Message);
    }

    private static ModLoadReport Report(
        IReadOnlyList<LoadedMod>? loaded = null,
        IReadOnlyList<string>? missing = null,
        IReadOnlyList<PatchResult>? patches = null,
        IReadOnlyList<HarmonyPatchRecord>? harmony = null,
        IReadOnlyList<RegistryRegistration>? registrations = null,
        IReadOnlyList<string>? notes = null) =>
        new(EnumAppSide.Server, loaded ?? [], missing ?? [], [], [], [], patches ?? [], [], harmony ?? [], registrations ?? [], notes ?? []);

    private static LoadedMod Mod(string id, ModStatus status, ModError? error = null) =>
        new(id, id, "1.0.0", "1.0.0", EnumAppSide.Server, EnumModType.Code, status, error, [], [], 0);
}
