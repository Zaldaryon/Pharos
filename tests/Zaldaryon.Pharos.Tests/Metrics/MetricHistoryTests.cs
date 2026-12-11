using System.Reflection;
using System.Text.Json;
using Xunit;
using Zaldaryon.Pharos.Cli;
using Zaldaryon.Pharos.Cli.ParallelRuns;
using Zaldaryon.Pharos.Cli.ParallelRuns.Compare;
using Zaldaryon.Pharos.Cli.ParallelRuns.History;
using Zaldaryon.Pharos.Metrics;
using Zaldaryon.Pharos.Metrics.History;
using Zaldaryon.Pharos.Performance;
using Zaldaryon.Pharos.Platform;
using Zaldaryon.Pharos.Scenarios;
using HistoryApi = Zaldaryon.Pharos.Metrics.History.History;

namespace Zaldaryon.Pharos.Tests.Metrics;

public sealed class MetricHistoryTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("pharos-history-").FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    [Theory]
    [InlineData("Mesa", "llvmpipe (LLVM 19.1.1, 256 bits)", "llvmpipe")]
    [InlineData("NVIDIA Corporation", "NVIDIA GeForce RTX 3070/PCIe/SSE2", "nvidia")]
    [InlineData("AMD", "AMD Radeon RX 6700 XT (radeonsi, navi22)", "amd")]
    [InlineData("ATI Technologies Inc.", "Radeon RX 580", "amd")]
    [InlineData("Intel", "Mesa Intel(R) UHD Graphics 620 (KBL GT2)", "intel")]
    [InlineData("Intel Corporation", "Mesa DRI HD Graphics", "intel")]
    [InlineData("Microsoft Corporation", "GDI Generic", "microsoft-sw")]
    [InlineData("Apple", "Apple M2", "apple")]
    [InlineData("Mesa", "zink Vulkan 1.3 (NVIDIA GeForce RTX 3070)", "zink")]
    [InlineData("", "", "unknown")]
    public void DriverFamily_ClassifiesWholeWords(string vendor, string renderer, string expected) =>
        Assert.Equal(expected, GlRendererInfo.ClassifyDriverFamily(vendor, renderer));

    [Fact]
    public void Append_AfterATruncatedLine_KeepsTheNewRecord()
    {
        MetricHistoryStore store = new(_root);
        store.Append([Entry(1)]);
        File.AppendAllText(store.FilePath, "{\"schemaVersion\":1,\"metr");

        store.Append([Entry(2)]);

        HistoryReadResult read = store.ReadAll();
        Assert.Equal([1d, 2d], read.Metrics.Select(entry => entry.Value));
        Assert.Equal(1, read.SkippedLines);
    }

    [Fact]
    public void RunManifest_RoundTripsIntoABudgetForThatTestAndSeries()
    {
        MetricHistoryStore store = new(_root);
        Dictionary<string, string> second = new() { ["metricsVersion"] = "2" };
        ScenarioRunManifest manifest = Manifest(
            Test("Mod.Tests.Forge", "forge.count", 10, second, durationMs: 1234),
            Test("Mod.Tests.Other", "forge.count", 9000, second));

        HistoryCommand.AddManifest(manifest, store, "main", "abc", "linux-llvmpipe");

        PerfBudgetResult result = PerfBudget.CheckNoRegression("forge.count", [4, 7],
            HistoryApi.Last(20, "linux-llvmpipe", seriesVersion: 2, storePath: _root, test: "Mod.Tests.Forge"),
            MetricDirection.LowerIsBetter, MetricClock.Exact);

        Assert.Equal(PerfBudgetVerdict.Regressed, result.Verdict);
        Assert.Equal(1, result.HistorySamples);
        Assert.Equal(11, result.CandidateMedian);
        Assert.Equal(1234, store.ReadAll().Runs[0].DurationMs);
        Assert.Empty(HistoryApi.Last(20, storePath: _root).Load("forge.count"));
    }

    [Fact]
    public void TheoryRows_AreSeparateSeries()
    {
        MetricHistoryStore store = new(_root);
        ScenarioRunManifest manifest = Manifest(
            Test("Mod.Tests.Forge", "world.mapchunks", 225) with { DisplayName = "Mod.Tests.Forge(variant: \"on\")" },
            Test("Mod.Tests.Forge", "world.mapchunks", 49) with { DisplayName = "Mod.Tests.Forge(variant: \"off\")" });

        HistoryCommand.AddManifest(manifest, store, "main", "abc", "linux-llvmpipe");

        PerfBudgetResult result = PerfBudget.CheckNoRegression("world.mapchunks", [225],
            HistoryApi.Last(20, storePath: _root, test: "Mod.Tests.Forge"),
            MetricDirection.LowerIsBetter, MetricClock.Exact);
        Assert.Equal(PerfBudgetVerdict.Inconclusive, result.Verdict);
        Assert.Equal(2, HistoryCommand.ExportBencherJson(store.ReadAll().Metrics).Split("\"count\"").Length - 1);

        HistoryWindow on = HistoryApi.Last(20, storePath: _root, test: "Mod.Tests.Forge", row: "Mod.Tests.Forge(variant: \"on\")");
        Assert.Equal(225, Assert.Single(on.Load("world.mapchunks")).Value);
        Assert.Equal(PerfBudgetVerdict.Unchanged, PerfBudget.CheckNoRegression("world.mapchunks", [225], on,
            MetricDirection.LowerIsBetter, MetricClock.Exact).Verdict);
    }

    [Fact]
    public void Window_InARunningRow_ReadsWhatHistoryAddStoredForIt()
    {
        MethodInfo method = typeof(Versioned).GetMethod(nameof(Versioned.Row))!;
        string test = $"{typeof(Versioned).FullName}.{method.Name}";
        HistoryCommand.AddManifest(Manifest(
                Test(test, "forge.count", 1) with { DisplayName = test + "(size: 1)" },
                Test(test, "forge.count", 2) with { DisplayName = test + "(size: 2)" }),
            new MetricHistoryStore(_root), "main", "abc", "linux-llvmpipe");

        ScenarioTestInfo? previous = ScenarioTestInfo.Current;
        ScenarioTestInfo.Current = new ScenarioTestInfo(test + "(size: 2)", typeof(Versioned), method.Name, method);
        try
        {
            Assert.Equal(2, Assert.Single(HistoryApi.Last(20, storePath: _root).Load("forge.count")).Value);
        }
        finally
        {
            ScenarioTestInfo.Current = previous;
        }
    }

    [Fact]
    public void Add_DropsTheOldestRecordingsPastTheSizeLimit()
    {
        MetricHistoryStore store = new(_root);
        for (int commit = 0; commit < 3; commit++)
        {
            store.Append(Enumerable.Range(0, 2000).Select(_ => Entry(commit) with
            {
                Commit = $"c{commit}",
                TimestampUtc = DateTimeOffset.UnixEpoch.AddMinutes(commit),
            }));
        }

        string run = Path.Combine(_root, "pharos-run.json");
        ScenarioRunManifestWriter.Save(run, Manifest(Test("Mod.Tests.Forge", "forge.count", 1)));
        int exit = HistoryCommand.Run(["add", run, "--store", store.FilePath, "--commit", "new", "--max-size", "1"],
            TextWriter.Null, TextWriter.Null);

        Assert.Equal(0, exit);
        Assert.True(new FileInfo(store.FilePath).Length <= 1024 * 1024);
        string[] commits = [.. store.ReadAll().Metrics.Select(entry => entry.Commit).Distinct()];
        Assert.DoesNotContain("c0", commits);
        Assert.Equal("new", commits[^1]);
        Assert.Contains("c2", commits);
    }

    [Fact]
    public void Budget_IsInconclusiveWhenTheWindowMixesTestbeds()
    {
        new MetricHistoryStore(_root).Append([Entry(1, testbed: "linux-llvmpipe"), Entry(50, testbed: "windows-nvidia")]);

        PerfBudgetResult result = PerfBudget.CheckNoRegression("frame.time.ms", [100, 100],
            HistoryApi.Last(20, storePath: _root));

        Assert.Equal(PerfBudgetVerdict.Inconclusive, result.Verdict);
        Assert.True(result.Passed);
    }

    [Fact]
    public void Budget_IsInconclusiveWhenTheWindowMixesTests()
    {
        new MetricHistoryStore(_root).Append([Entry(1), Entry(50, test: "Mod.Tests.B")]);

        PerfBudgetResult result = PerfBudget.CheckNoRegression("frame.time.ms", [100, 100],
            HistoryApi.Last(20, storePath: _root));

        Assert.Equal(PerfBudgetVerdict.Inconclusive, result.Verdict);
        Assert.Equal(2, result.HistorySamples);
        Assert.True(result.Passed);
    }

    [Fact]
    public void Budget_FlagsATimedRegressionAndIgnoresASmallOne()
    {
        new MetricHistoryStore(_root).Append(Enumerable.Range(0, 20).Select(i => Entry(10 + (i % 3) * 0.1)));
        HistoryWindow window = HistoryApi.Last(20, storePath: _root);

        Assert.Equal(PerfBudgetVerdict.Regressed,
            PerfBudget.CheckNoRegression("frame.time.ms", [15, 15.1, 15.2, 15.3, 15.4], window).Verdict);
        Assert.Equal(PerfBudgetVerdict.Unchanged,
            PerfBudget.CheckNoRegression("frame.time.ms", [10.1, 10.2, 10.1, 10.2, 10.1], window).Verdict);
        Assert.Throws<PerfBudgetExceededException>(() =>
            PerfBudget.AssertNoRegression("frame.time.ms", [15, 15.1, 15.2, 15.3, 15.4], window));
    }

    [Fact]
    public void SeriesVersion_ComesFromTheAttributes()
    {
        Assert.Equal(3, CollectMetricsAttribute.ResolveVersion(typeof(Versioned), null));
        Assert.Equal(4, FrameBudgetAttribute.ResolveVersion(typeof(Versioned), null));
        Assert.Throws<ArgumentOutOfRangeException>(() => new FrameBudgetAttribute { Version = 0 });
    }

    [Fact]
    public void Exports_ProtectSpreadsheetsAndWriteBencherFormat()
    {
        MetricHistoryEntry entry = Entry(2) with { Test = "=HYPERLINK(\"x\")" };

        Assert.Contains("\"'=HYPERLINK(\"\"x\"\")\"", HistoryCommand.ExportCsv([entry]));
        using JsonDocument bencher = JsonDocument.Parse(HistoryCommand.ExportBencherJson([entry]));
        Assert.Equal(2, bencher.RootElement.EnumerateObject().Single().Value.GetProperty("latency").GetProperty("value").GetDouble());
        using JsonDocument dotnet = JsonDocument.Parse(HistoryCommand.ExportBenchmarkDotNetJson([entry]));
        Assert.Equal(1, dotnet.RootElement.GetProperty("Benchmarks").GetArrayLength());
    }

    [Fact]
    public void Dashboard_EscapesNamesAndMarksAStepPerTest()
    {
        string hostile = "../<script>alert(1)</script>";
        MetricHistoryStore store = new(_root);
        store.Append(Enumerable.Range(0, 12).Select(i => Entry((i < 6 ? 10 : 20) + i * 0.001) with { Metric = hostile, Commit = $"c{i:00}" }));
        store.Append(Enumerable.Range(0, 12).Select(i => Entry(500) with { Metric = hostile, Test = "Other", Commit = $"c{i:00}" }));
        string site = Path.Combine(_root, "site");

        DashboardPaths paths = DashboardCommand.Generate(_root, site);

        string page = File.ReadAllText(Assert.Single(paths.MetricPages));
        Assert.Equal(Path.Combine(site, "metrics"), Path.GetDirectoryName(paths.MetricPages[0]));
        Assert.DoesNotContain("<script>", page + File.ReadAllText(paths.IndexHtml));
        Assert.Equal(1, page.Split("(change point)").Length - 1);
    }

    [Fact]
    public void Comment_NeutralisesNamesAndIsRenderedFromTheJsonReport()
    {
        ScenarioRunManifest before = Manifest(Test("Mod.Tests.A", "net.@everyone`.bytes", 100));
        ScenarioRunManifest after = Manifest(Test("Mod.Tests.A", "net.@everyone`.bytes", 133));
        CompareAnalysisOptions options = new();
        ComparisonResult result = ComparisonModel.Build([before], [after], "git abc123", "candidate", options);
        string json = Path.Combine(_root, "compare.json");
        string comment = Path.Combine(_root, "comment.md");
        File.WriteAllText(json, ComparisonReport.Json(result, options, 0));
        StringWriter output = new();

        int exit = CompareCommand.Run(["--from-json", json, "--comment", comment, "--testbed", "linux-llvmpipe",
            "--dashboard-url", "https://example.test/site/", "--report-url", "javascript:alert(1)"], output, output);

        string body = File.ReadAllText(comment);
        Assert.Equal(CompareCommand.ExitOk, exit);
        Assert.Contains("1 regressed, 0 improved", body);
        Assert.Contains("`net.@everyone'.bytes` +33% (exact)", body);
        Assert.Contains("Behaviour: no test outcome changed.", body);
        Assert.Contains("https://example.test/site/metrics/", body);
        Assert.DoesNotContain("javascript:", body);
    }

    [Fact]
    public void Cli_AddsExportsAndBuildsTheDashboard()
    {
        string run = Path.Combine(_root, "pharos-run.json");
        File.WriteAllText(run, JsonSerializer.Serialize(Manifest(Test("Mod.Tests.A", "forge.count", 3)),
            new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase }));
        string store = Path.Combine(_root, "store");
        StringWriter output = new();

        Assert.Equal(0, PhCliRunner.Run(["history", "add", run, "--store", store, "--commit", "abc", "--testbed", "linux-llvmpipe"], output, output));
        Assert.Equal(0, PhCliRunner.Run(["history", "export", "--store", store, "--format", "csv"], output, output));
        Assert.Equal(0, PhCliRunner.Run(["dashboard", "--history", store, "--out", Path.Combine(_root, "site")], output, output));
        Assert.Contains("forge.count", output.ToString());
        Assert.Equal(PhCliRunner.ExitCodeError, PhCliRunner.Run(["history", "add", run, "--branch", "--evil"], output, output));
    }

    private static MetricHistoryEntry Entry(double value, string testbed = "linux-llvmpipe", string test = "Mod.Tests.A") => new()
    {
        Metric = "frame.time.ms",
        Test = test,
        Testbed = testbed,
        Unit = "ms",
        Direction = "lowerIsBetter",
        Clock = "frame",
        Value = value,
        P50 = value,
        Min = value,
        Max = value,
        TimestampUtc = DateTimeOffset.UnixEpoch,
    };

    private static ScenarioRunTest Test(string name, string metric, double value,
        IReadOnlyDictionary<string, string>? configuration = null, double? durationMs = null) =>
        new(name, name, "Passed", "Passed", false, false, null, null, null, null,
            new Dictionary<string, MetricSummary>
            {
                [metric] = new() { Unit = "count", Direction = "lowerIsBetter", Clock = "exact", Count = 1, Sum = value, Value = value, P50 = value },
            },
            configuration, DurationMs: durationMs);

    private static ScenarioRunManifest Manifest(params ScenarioRunTest[] tests) =>
        new(1, "run", DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch, "tests.dll", "results.trx", [], [], [], tests);

    [CollectMetrics(Version = 3)]
    [FrameBudget(Version = 4)]
    private sealed class Versioned
    {
        public static void Row() { }
    }
}
