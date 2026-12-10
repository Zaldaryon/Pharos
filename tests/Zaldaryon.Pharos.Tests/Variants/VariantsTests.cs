using System.Diagnostics;
using System.Reflection;
using System.Text.Json;
using System.Xml.Linq;
using Vintagestory.API.Common;
using Xunit;
using Zaldaryon.Pharos.Cli.ParallelRuns;
using Zaldaryon.Pharos.Cli.ParallelRuns.Compare;
using Zaldaryon.Pharos.Core;
using Zaldaryon.Pharos.Metrics;
using PharosMetrics = Zaldaryon.Pharos.Metrics.Metrics;
using Zaldaryon.Pharos.Scenarios;
using Zaldaryon.Pharos.Variants;
using Zaldaryon.Pharos.XUnit;

namespace Zaldaryon.Pharos.Tests.Variants;

public sealed class VariantsTests
{
    private sealed class SampleConfig
    {
        public bool UseNewPathfinder { get; set; }
        public int MaxSteps { get; set; } = 100;
    }

    private sealed class SampleVariantSet : VariantSet
    {
        public SampleVariantSet()
        {
            Add("old", new ConfigVariant<SampleConfig>("mymod.json", c => c.UseNewPathfinder = false));
            Add("new", new ConfigVariant<SampleConfig>("mymod.json", c => c.UseNewPathfinder = true));
        }
    }

    private sealed class EmptyVariantSet : VariantSet { }
    private abstract class AbstractVariantSet : VariantSet { }
    private sealed class GenericVariantSet<T> : VariantSet { }

    private sealed class DummyModSystem : ModSystem { }
    private sealed class OtherModSystem : ModSystem { }

    [Fact]
    public void VariantSchedule_Interleave_AlternatesInBalancedPairs()
    {
        var schedule = VariantSchedule.Build(["old", "new"], repeat: 3, interleave: true);
        Assert.Equal(
            [("old", 1), ("new", 1), ("new", 2), ("old", 2), ("old", 3), ("new", 3)],
            schedule);
    }

    [Fact]
    public void VariantSchedule_NonInterleaved_GroupsByVariant()
    {
        var schedule = VariantSchedule.Build(["old", "new"], repeat: 2, interleave: false);
        Assert.Equal(
            [("old", 1), ("old", 2), ("new", 1), ("new", 2)],
            schedule);
    }

    [Fact]
    public void VariantResolver_RejectsInvalidVariantSetTypes()
    {
        Assert.Throws<ArgumentException>(() => VariantResolver.CreateVariantSet(typeof(string)));
        Assert.Throws<ArgumentException>(() => VariantResolver.CreateVariantSet(typeof(AbstractVariantSet)));
        Assert.Throws<ArgumentException>(() => VariantResolver.CreateVariantSet(typeof(GenericVariantSet<>)));
        Assert.Throws<ArgumentException>(() => VariantResolver.CreateVariantSet(typeof(EmptyVariantSet)));
    }

    [Fact]
    public void VariantResolver_ResolvesRegisteredVariants()
    {
        VariantSet set = VariantResolver.CreateVariantSet(typeof(SampleVariantSet));
        Assert.Equal(["old", "new"], set.Entries.Select(e => e.Name));
        Assert.IsType<ConfigVariant<SampleConfig>>(set.Resolve("old"));
        Assert.Throws<KeyNotFoundException>(() => set.Resolve("missing"));
    }

    [Fact]
    public async Task ConfigVariant_AppliesMutatedJsonAndRestoresOriginalBytes()
    {
        string tempRoot = Path.Combine(Path.GetTempPath(), "pharos-variant-cfg-" + Guid.NewGuid().ToString("N"));
        try
        {
            string modConfigDir = Path.Combine(tempRoot, "ModConfig");
            Directory.CreateDirectory(modConfigDir);
            string configPath = Path.Combine(modConfigDir, "mymod.json");
            string originalText = "{\"UseNewPathfinder\":false,\"MaxSteps\":42}";
            await File.WriteAllTextAsync(configPath, originalText);

            bool? reloadedFlag = null;
            var variant = new ConfigVariant<SampleConfig>(
                "mymod.json",
                c => c.UseNewPathfinder = true,
                onReloadAsync: (_, cfg, _) => { reloadedFlag = cfg.UseNewPathfinder; return Task.CompletedTask; });

            var ctx = new VariantContext("new", serverDataPath: tempRoot);
            await variant.ApplyAsync(ctx, CancellationToken.None);

            Assert.True(reloadedFlag);
            string applied = await File.ReadAllTextAsync(configPath);
            Assert.Contains("\"UseNewPathfinder\": true", applied);
            Assert.Contains("\"MaxSteps\": 42", applied);

            await variant.RevertAsync(ctx, CancellationToken.None);
            Assert.Equal(originalText, await File.ReadAllTextAsync(configPath));
            Assert.False(reloadedFlag);
        }
        finally
        {
            if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, recursive: true);
        }
    }

    [Fact]
    public async Task ConfigVariant_DeletesNewlyCreatedFileOnRevert()
    {
        string tempRoot = Path.Combine(Path.GetTempPath(), "pharos-variant-cfg-new-" + Guid.NewGuid().ToString("N"));
        try
        {
            var variant = new ConfigVariant<SampleConfig>("fresh.json", c => c.MaxSteps = 7);
            var ctx = new VariantContext("fresh", serverDataPath: tempRoot);
            string expectedPath = Path.Combine(tempRoot, "ModConfig", "fresh.json");

            await variant.ApplyAsync(ctx, CancellationToken.None);
            Assert.True(File.Exists(expectedPath));

            await variant.RevertAsync(ctx, CancellationToken.None);
            Assert.False(File.Exists(expectedPath));
        }
        finally
        {
            if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, recursive: true);
        }
    }

    [Theory]
    [InlineData("../secrets.json")]
    [InlineData("sub/../../../etc/passwd")]
    [InlineData("/etc/passwd")]
    [InlineData("a/\0/b.json")]
    public void ConfigVariant_RejectsPathTraversal(string badPath)
    {
        Assert.Throws<ArgumentException>(() => new ConfigVariant<SampleConfig>(badPath, _ => { }));
    }

    [Fact]
    public void WorldConfigVariant_SetsBootKeyAndWorldConfig()
    {
        var variant = new WorldConfigVariant("temporalStorms", "off");
        Assert.NotNull(variant.BootKey);
        var boot = new VariantBootContext("no-storms");
        variant.ConfigureBoot(boot);
        Assert.True(boot.WorldConfig.ContainsKey("temporalStorms"));
        Assert.Equal("off", boot.WorldConfig["temporalStorms"].ToString());
    }

    [Fact]
    public void ModSystemVariant_HooksFilterExactMatchAndCleanUpOnDisposeAndClearAll()
    {
        var variant = ModSystemVariant.Disable<DummyModSystem>(EnumAppSide.Server, requiresReboot: true);
        Assert.NotNull(variant.BootKey);

        var boot = new VariantBootContext("no-dummy");
        variant.ConfigureBoot(boot);
        using (IDisposable scope = ModSystemVariantHooks.Activate(boot.DisabledModSystems))
        {
            Assert.True(ModSystemVariantHooks.IsDisabled(typeof(DummyModSystem), EnumAppSide.Server));
            Assert.False(ModSystemVariantHooks.IsDisabled(typeof(DummyModSystem), EnumAppSide.Client));
            Assert.False(ModSystemVariantHooks.IsDisabled(typeof(OtherModSystem), EnumAppSide.Server));
        }

        Assert.False(ModSystemVariantHooks.IsDisabled(typeof(DummyModSystem), EnumAppSide.Server));

        // Simulate leaked scope cleared by ScenarioHostPool.Poison/Clear.
        _ = ModSystemVariantHooks.Activate(boot.DisabledModSystems);
        Assert.True(ModSystemVariantHooks.IsDisabled(typeof(DummyModSystem), EnumAppSide.Server));
        ModSystemVariantHooks.ClearAll();
        Assert.False(ModSystemVariantHooks.IsDisabled(typeof(DummyModSystem), EnumAppSide.Server));
    }

    [Fact]
    public void ModPresenceVariant_ExcludesMatchingModAndRejectsTraversal()
    {
        Assert.Throws<ArgumentException>(() => ModPresenceVariant.Absent("../evil"));
        Assert.Throws<ArgumentException>(() => ModPresenceVariant.Absent("/etc/passwd"));

        var absent = ModPresenceVariant.Absent("mymod");
        Assert.NotNull(absent.BootKey);
        var boot = new VariantBootContext("vanilla");
        absent.ConfigureBoot(boot);

        IReadOnlyList<string> filtered = boot.FilterMods(
            ["/mods/mymod.zip", "/mods/other.zip"],
            EnumAppSide.Server);
        Assert.Equal(["/mods/other.zip"], filtered);
    }

    [Fact]
    public void VariantGlob_HandlesAdversarialWildcardPatternInLinearTime()
    {
        string pattern = new string('*', 30) + "x";
        string input = new string('a', 2000);
        Stopwatch sw = Stopwatch.StartNew();
        bool matched = VariantGlob.IsMatch(pattern, input);
        sw.Stop();
        Assert.False(matched);
        Assert.True(sw.ElapsedMilliseconds < 200, $"Linear glob took {sw.ElapsedMilliseconds}ms.");
    }

    [Fact]
    public void MetricBudget_EvaluatesPercentAbsoluteAndExtensions()
    {
        Assert.Equal(MetricBudget.Percent(5), 5.Percent());
        Assert.False(5.Percent().IsExceeded(100, 104, MetricDirection.LowerIsBetter));
        Assert.True(5.Percent().IsExceeded(100, 106, MetricDirection.LowerIsBetter));
        Assert.False(5.Percent().IsExceeded(100, 96, MetricDirection.HigherIsBetter));
        Assert.True(5.Percent().IsExceeded(100, 94, MetricDirection.HigherIsBetter));
        Assert.False(MetricBudget.Zero.IsExceeded(100, 200, MetricDirection.Neutral));
        Assert.True(MetricBudget.Absolute(2).IsExceeded(10, 13, MetricDirection.LowerIsBetter));
    }

    [Fact]
    public void EventDiff_ComputesDifferencesAndSupportsExceptWithNoneEquality()
    {
        RecordedEventSummary[] a =
        [
            new("BlockPlaced:game:stone", 1),
            new("EntitySpawned:game:wolf-male", 2),
        ];
        RecordedEventSummary[] b =
        [
            new("BlockPlaced:game:stone", 1),
            new("EntitySpawned:mymod:slag-spawned", 2),
            new("EntitySpawned:game:wolf-male", 3),
        ];

        EventDiff diff = EventDiff.Compute(a, b);
        Assert.NotEqual(EventDiff.None, diff);
        Assert.Equal(["EntitySpawned:mymod:slag-spawned"], diff.OnlyInB);
        Assert.Empty(diff.OnlyInA);
        Assert.Equal(1, diff.FirstDifferingEvent?.Index);

        EventDiff filtered = diff.Except("mymod:slag-spawned");
        Assert.Equal(EventDiff.None, filtered);
        Assert.True(filtered.IsEmpty);
    }

    [Fact]
    public void EntityNetworkAndFrameDiffs_ReportExactDeltas()
    {
        var entityDiff = EntityDiff.Compute(
            new Dictionary<string, int> { ["game:wolf"] = 2 },
            new Dictionary<string, int> { ["game:wolf"] = 2, ["mymod:slag"] = 3 });
        Assert.False(entityDiff.IsEmpty);
        Assert.Equal(3, entityDiff.OnlyInB["mymod:slag"]);
        Assert.Contains("mymod:slag", entityDiff.Summary("old", "new"));

        var netDiff = NetworkDiff.Compute(
            new Dictionary<string, (int, long)> { ["ch1"] = (2, 100) },
            new Dictionary<string, (int, long)> { ["ch1"] = (2, 100), ["ch2"] = (1, 64) });
        Assert.Equal(["ch2"], netDiff.ChannelsOnlyInB);

        byte[] rgbaA = [255, 0, 0, 255, 0, 255, 0, 255];
        byte[] rgbaB = [255, 0, 0, 255, 0, 0, 255, 255];
        var snapA = new FramebufferSnapshot(rgbaA, 2, 1);
        var snapB = new FramebufferSnapshot(rgbaB, 2, 1);
        var frameDiff = FrameDiff.From(snapA, snapB, tolerance: 0.01f);
        Assert.False(frameDiff.Identical);
        Assert.Equal(1, frameDiff.DifferingPixels);
    }

    [Fact]
    public async Task VariantComparison_CompareAsync_InterleavesRollsBackAndComputesVerdicts()
    {
        List<string> order = [];
        int rollbacks = 0;

        VariantComparisonResult result = await VariantComparison.CompareAsync(
            a: () =>
            {
                order.Add("a");
                PharosMetrics.Record("tick.modsystem.mymod:ForgeSystem.ms", 10.0, MetricUnit.Milliseconds, MetricDirection.LowerIsBetter, MetricClock.Tick);
                PharosMetrics.Count("exact.items", 4, MetricDirection.LowerIsBetter);
                PharosMetrics.Count("only.in.a", 1);
            },
            b: () =>
            {
                order.Add("b");
                PharosMetrics.Record("tick.modsystem.mymod:ForgeSystem.ms", 12.0, MetricUnit.Milliseconds, MetricDirection.LowerIsBetter, MetricClock.Tick);
                PharosMetrics.Count("exact.items", 4, MetricDirection.LowerIsBetter);
                PharosMetrics.Count("only.in.b", 2);
            },
            repeat: 4,
            options: new VariantCompareOptions
            {
                CollectMetrics = Metric.None,
                CaptureStateHash = false,
                CaptureEvents = false,
                CaptureEntities = false,
                CaptureNetwork = false,
                RollbackAsync = _ => { rollbacks++; return Task.CompletedTask; },
            });

        Assert.Equal(["a", "b", "b", "a", "a", "b", "b", "a"], order);
        Assert.Equal(7, rollbacks);

        VariantMetricVerdict tick = result.Metric("tick.modsystem.mymod:ForgeSystem.ms");
        Assert.Equal(VariantVerdict.Regressed, tick.Verdict);
        Assert.False(tick.NotRegressed(MetricBudget.Percent(5)));
        Assert.True(tick.NotRegressed(MetricBudget.Percent(25)));

        // Glob pattern lookup
        VariantMetricVerdict wildcard = result.Metric("tick.modsystem.mymod:*");
        Assert.Equal(tick.Name, wildcard.Name);

        Assert.Equal(VariantVerdict.Unchanged, result.Metric("exact.items").Verdict);
        Assert.Single(result.AddedMetrics, m => m.Name == "only.in.b");
        Assert.Single(result.RemovedMetrics, m => m.Name == "only.in.a");
        Assert.Contains("tick.modsystem.mymod:ForgeSystem.ms", result.ToMarkdown());
    }

    [Fact]
    public async Task VariantComparison_WithIVariants_AppliesAndRevertsEachRun()
    {
        List<string> trace = [];
        var a = new DelegateVariant(
            (ctx, _) => { trace.Add("apply:" + ctx.Name); return Task.CompletedTask; },
            (ctx, _) => { trace.Add("revert:" + ctx.Name); return Task.CompletedTask; });
        var b = new DelegateVariant(
            (ctx, _) => { trace.Add("apply:" + ctx.Name); return Task.CompletedTask; },
            (ctx, _) => { trace.Add("revert:" + ctx.Name); return Task.CompletedTask; });

        await VariantComparison.CompareAsync(a, b, () => { trace.Add("body"); return Task.CompletedTask; }, repeat: 1,
            new VariantCompareOptions { LabelA = "old", LabelB = "new", CollectMetrics = Metric.None, CaptureStateHash = false, CaptureEvents = false, CaptureEntities = false, CaptureNetwork = false });

        Assert.Equal(["apply:old", "body", "revert:old", "apply:new", "body", "revert:new"], trace);
    }

    [Fact]
    public void VariantsAttribute_GeneratesInterleavedRowsForXUnit()
    {
        MethodInfo method = typeof(VariantsTests).GetMethod(nameof(DummyVariantMethod), BindingFlags.NonPublic | BindingFlags.Static)!;
        var attr = new VariantsAttribute(typeof(SampleVariantSet)) { Repeat = 2, Interleave = true };
        string[] rows = [.. attr.GetData(method).Select(args => (string)args[0])];
        Assert.Equal(["old", "new", "new", "old"], rows);
    }

    private static void DummyVariantMethod(string variant) { }

    [Fact]
    public void ScenarioRunManifestWriter_PreservesRepeatedVariantFragmentsWithoutDuplicateDrop()
    {
        string temp = Path.Combine(Path.GetTempPath(), "pharos-variant-manifest-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(temp);
            string attemptsDir = Path.Combine(temp, "attempts");
            Directory.CreateDirectory(attemptsDir);
            string assembly = typeof(VariantsTests).Assembly.Location;
            string assemblyFullName = AssemblyName.GetAssemblyName(assembly).FullName!;
            string fqn = "MyTests.MyClass.MyVariantTest";
            string displayOld = "MyTests.MyClass.MyVariantTest(variant: \"old\")";
            string displayNew = "MyTests.MyClass.MyVariantTest(variant: \"new\")";

            // Write 2 repeat fragments for "old" and 2 for "new" with identical (FQN, DisplayName).
            for (int r = 1; r <= 2; r++)
            {
                WriteFragment(attemptsDir, "run1", assemblyFullName, fqn, displayOld, "old", 10.0 + r);
                WriteFragment(attemptsDir, "run1", assemblyFullName, fqn, displayNew, "new", 20.0 + r);
            }

            XDocument trx = CreateTrx((fqn, displayOld, "Passed"), (fqn, displayNew, "Passed"));
            string trxPath = Path.Combine(temp, "pharos.trx");
            trx.Save(trxPath);
            string manifestPath = Path.Combine(temp, "pharos-run.json");

            ScenarioRunManifest manifest = ScenarioRunManifestWriter.Write(
                manifestPath, "run1", DateTimeOffset.UtcNow, DateTimeOffset.UtcNow,
                assembly, trxPath, trx, [], [], attemptsDir, quarantinePolicy: null);

            Assert.Empty(manifest.MetadataWarnings);
            ScenarioRunTest oldRow = Assert.Single(manifest.Tests, t => t.Configuration?["variant"] == "old");
            ScenarioRunTest newRow = Assert.Single(manifest.Tests, t => t.Configuration?["variant"] == "new");
            Assert.NotNull(oldRow.VariantSamples);
            Assert.Equal(2, oldRow.VariantSamples!.Count);
            Assert.NotNull(newRow.VariantSamples);
            Assert.Equal(2, newRow.VariantSamples!.Count);

            // Also verify pharos compare --variants runs cleanly on this manifest!
            string budgetsPath = Path.Combine(temp, "budgets.json");
            File.WriteAllText(budgetsPath, "{\"exact.work\": \"+10%\"}");
            string mdPath = Path.Combine(temp, "compare.md");
            string jsonPath = Path.Combine(temp, "compare.json");
            StringWriter stdout = new();
            StringWriter stderr = new();

            int exitCode = CompareCommand.Run(
                [manifestPath, "--variants", "--budgets", budgetsPath, "--md", mdPath, "--json", jsonPath],
                stdout, stderr);

            Assert.Equal(CompareCommand.ExitOverBudget, exitCode);
            Assert.Contains("variant:old", stdout.ToString());
            Assert.Contains("variant:new", stdout.ToString());
            Assert.True(File.Exists(mdPath));
            Assert.True(File.Exists(jsonPath));

            // Also verify ReportCommand groups variant rows in HTML and Markdown.
            ReportPaths report = ReportCommand.Generate(
                trxPath, manifestPath, Path.Combine(temp, "artifacts"),
                Path.Combine(temp, "report.html"), Path.Combine(temp, "report.md"), Path.Combine(temp, "timings.json"));
            Assert.Contains("<h2>Variants</h2>", File.ReadAllText(report.Html));
            Assert.Contains("### Variants", File.ReadAllText(report.Markdown));
        }
        finally
        {
            if (Directory.Exists(temp)) Directory.Delete(temp, recursive: true);
        }
    }

    [Fact]
    public void CompareCommand_VariantsMode_FailsCleanlyWhenNoVariantsExist()
    {
        string temp = Path.Combine(Path.GetTempPath(), "pharos-no-variants-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(temp);
            string manifestPath = Path.Combine(temp, "pharos-run.json");
            ScenarioRunManifest empty = new(1, "r1", DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, "a.dll", "a.trx", [], [], [], []);
            ScenarioRunManifestWriter.Save(manifestPath, empty);

            StringWriter stdout = new();
            StringWriter stderr = new();
            int exit = CompareCommand.Run([manifestPath, "--variants"], stdout, stderr);
            Assert.Equal(CompareCommand.ExitError, exit);
            Assert.Contains("No variant rows", stderr.ToString());
        }
        finally
        {
            if (Directory.Exists(temp)) Directory.Delete(temp, recursive: true);
        }
    }

    private static void WriteFragment(string dir, string runId, string assembly, string fqn, string display, string variant, double work)
    {
        ScenarioAttemptFragment fragment = new(
            1, runId, assembly, fqn, display, 1, 1, "Passed", "Passed", false,
            [new ScenarioAttemptEntry(1, "body", "Passed", 0.1, null, [])],
            Metrics: new Dictionary<string, MetricSummary>
            {
                ["exact.work"] = new MetricSummary
                {
                    Unit = "count",
                    Direction = "lowerIsBetter",
                    Clock = "exact",
                    Count = 1,
                    Sum = work,
                    Min = work,
                    Max = work,
                    Mean = work,
                    P50 = work,
                    P95 = work,
                    P99 = work,
                    Value = work,
                },
            },
            Configuration: new Dictionary<string, string> { ["variant"] = variant });
        File.WriteAllText(
            Path.Combine(dir, Guid.NewGuid().ToString("N") + ".json"),
            JsonSerializer.Serialize(fragment, new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase }));
    }

    private static XDocument CreateTrx(params (string Fqn, string Display, string Outcome)[] entries)
    {
        XNamespace ns = "http://microsoft.com/schemas/VisualStudio/TeamTest/2010";
        XElement results = new(ns + "Results");
        XElement defs = new(ns + "TestDefinitions");
        foreach ((string fqn, string display, string outcome) in entries)
        {
            string id = Guid.NewGuid().ToString();
            string execId = Guid.NewGuid().ToString();
            int lastDot = fqn.LastIndexOf('.');
            string className = fqn[..lastDot];
            string methodName = fqn[(lastDot + 1)..];
            results.Add(new XElement(ns + "UnitTestResult",
                new XAttribute("executionId", execId),
                new XAttribute("testId", id),
                new XAttribute("testName", display),
                new XAttribute("outcome", outcome),
                new XAttribute("duration", "00:00:00.1000000")));
            defs.Add(new XElement(ns + "UnitTest",
                new XAttribute("id", id),
                new XAttribute("name", display),
                new XElement(ns + "Execution", new XAttribute("id", execId)),
                new XElement(ns + "TestMethod",
                    new XAttribute("codeBase", "test.dll"),
                    new XAttribute("className", className),
                    new XAttribute("name", methodName))));
        }

        return new XDocument(new XElement(ns + "TestRun", results, defs));
    }
}
