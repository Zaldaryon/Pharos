using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Zaldaryon.Pharos.Cli.ParallelRuns.Compare;
using Zaldaryon.Pharos.Metrics;
using Zaldaryon.Pharos.Metrics.History;
using Zaldaryon.Pharos.Platform;

namespace Zaldaryon.Pharos.Cli.ParallelRuns.History;

/// <summary>
/// <c>pharos history</c>: appends run manifests to a JSON-lines metric history store and exports
/// history to BenchmarkDotNet JSON, Bencher JSON, or CSV.
/// </summary>
internal static class HistoryCommand
{
    /// <summary>Help text for <c>pharos history</c>.</summary>
    public const string HelpText = """
        pharos history - record and export metric history

        Usage:
          pharos history add <pharos-run.json> [options]
          pharos history export --format benchmarkdotnet-json|bencher|csv [options]

        Add options:
          --store <path>          JSONL file or directory (default: $PHAROS_HISTORY_STORE or pharos-history/history.jsonl)
          --branch <name>         Git branch name (default: main)
          --commit <sha>          Git commit SHA
          --testbed <key>         Testbed key such as linux-llvmpipe or windows-nvidia (default: <os>-unknown)
          --timestamp <iso8601>   Override UTC timestamp (default: manifest finishedUtc)
          --max-size <MiB>        Drop the oldest recordings past this size (default: 48, at most 100)

        Export options:
          --store <path>          JSONL file or directory (default: $PHAROS_HISTORY_STORE or pharos-history/history.jsonl)
          --format <fmt>          benchmarkdotnet-json | bencher | csv
          --out <path>            Output file path (default: stdout)
          --testbed <key>         Filter by exact testbed key
          --branch <name>         Filter by exact branch name
          --metric <pattern>      Filter metric names using * and ? wildcards
          --limit <n>             Keep only the last N matching entries per series

        Examples:
          pharos history add pharos-run/pharos-run.json --store pharos-history --branch main --commit $SHA --testbed linux-llvmpipe
          pharos history export --store pharos-history --format bencher --out bencher.json
          pharos history export --store pharos-history --format csv --out metrics.csv
        """;

    private static readonly JsonSerializerOptions s_indentedJson = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    /// <summary>Runs <c>pharos history</c> with the arguments that follow <c>history</c>.</summary>
    public static int Run(IReadOnlyList<string> args, TextWriter stdout, TextWriter stderr)
    {
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(stdout);
        ArgumentNullException.ThrowIfNull(stderr);

        if (args.Count == 0 || args[0] is "-h" or "--help" or "help")
        {
            stdout.WriteLine(HelpText);
            return PhCliRunner.ExitCodeSuccess;
        }

        try
        {
            return args[0] switch
            {
                "add" => RunAdd(args.Skip(1).ToArray(), stdout, stderr),
                "export" => RunExport(args.Skip(1).ToArray(), stdout, stderr),
                _ => throw new ArgumentException($"Unknown history subcommand '{args[0]}'. Expected 'add' or 'export'."),
            };
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException or FormatException or InvalidDataException or JsonException)
        {
            stderr.WriteLine($"Error: {ex.Message}");
            return PhCliRunner.ExitCodeError;
        }
    }

    // The name is stored, never passed to git; reject what is plainly an option or not a name.
    internal static bool IsSafeBranchName(string branch) =>
        !string.IsNullOrWhiteSpace(branch)
        && !branch.StartsWith('-')
        && !branch.Any(character => char.IsControl(character) || char.IsWhiteSpace(character));

    /// <summary>Ingests a <see cref="ScenarioRunManifest"/> into a <see cref="MetricHistoryStore"/>.</summary>
    internal static (int MetricCount, int RunCount) AddManifest(
        ScenarioRunManifest manifest,
        MetricHistoryStore store,
        string branch,
        string commit,
        string testbed,
        DateTimeOffset? timestampOverride = null)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        ArgumentNullException.ThrowIfNull(store);

        DateTimeOffset timestamp = (timestampOverride ?? manifest.FinishedUtc).ToUniversalTime();
        List<MetricHistoryEntry> metricEntries = [];
        List<RunHistoryEntry> runEntries = [];

        foreach (ScenarioRunTest test in manifest.Tests)
        {
            int seriesVersion = ParseSeriesVersion(test.Configuration);
            double? bootMs = null;

            if (test.Metrics != null)
            {
                foreach ((string metricName, MetricSummary summary) in test.Metrics.OrderBy(kv => kv.Key, StringComparer.Ordinal))
                {
                    if (string.Equals(metricName, "boot.isolation.ms", StringComparison.Ordinal))
                    {
                        bootMs = summary.P50;
                    }

                    metricEntries.Add(new MetricHistoryEntry
                    {
                        TimestampUtc = timestamp,
                        Branch = branch,
                        Commit = commit,
                        Testbed = testbed,
                        Test = test.FullyQualifiedName,
                        Row = MetricHistoryEntry.RowOf(test.FullyQualifiedName, test.DisplayName),
                        Metric = metricName,
                        SeriesVersion = seriesVersion,
                        Unit = summary.Unit,
                        Direction = summary.Direction,
                        Clock = summary.Clock,
                        Value = summary.Value,
                        P50 = summary.P50,
                        P95 = summary.P95,
                        P99 = summary.P99,
                        Mean = summary.Mean,
                        Min = summary.Min,
                        Max = summary.Max,
                        Count = summary.Count,
                    });
                }
            }

            string testClass = ExtractTestClass(test.FullyQualifiedName);
            runEntries.Add(new RunHistoryEntry
            {
                TimestampUtc = timestamp,
                Branch = branch,
                Commit = commit,
                Testbed = testbed,
                RunId = manifest.RunId,
                Test = test.FullyQualifiedName,
                TestClass = testClass,
                Outcome = test.FinalOutcome ?? test.RawOutcome,
                Flaky = test.Flaky ?? false,
                DurationMs = test.DurationMs,
                BootMs = bootMs,
            });
        }

        store.Append(metricEntries, runEntries);
        return (metricEntries.Count, runEntries.Count);
    }

    private static int RunAdd(string[] args, TextWriter stdout, TextWriter stderr)
    {
        string? runPath = null;
        string? storePath = Environment.GetEnvironmentVariable(Metrics.History.History.StoreVariable);
        string branch = "main";
        string commit = "";
        string testbed = GlRendererInfo.BuildTestbedKey(GlRendererInfo.CurrentOsKey(), "unknown");
        DateTimeOffset? timestamp = null;
        long maxBytes = MetricHistoryStore.DefaultPruneBytes;

        for (int i = 0; i < args.Length; i++)
        {
            string arg = args[i];
            string Value() => i + 1 < args.Length ? args[++i] : throw new ArgumentException($"{arg} needs a value.");

            switch (arg)
            {
                case "-h" or "--help":
                    stdout.WriteLine(HelpText);
                    return PhCliRunner.ExitCodeSuccess;
                case "--store" or "--history":
                    storePath = Value();
                    break;
                case "--branch":
                    branch = Value();
                    if (!IsSafeBranchName(branch))
                    {
                        throw new ArgumentException($"Invalid branch name '{branch}'.");
                    }
                    break;
                case "--commit":
                    commit = Value().Trim();
                    break;
                case "--testbed":
                    testbed = Value().Trim();
                    if (string.IsNullOrWhiteSpace(testbed))
                    {
                        throw new ArgumentException("--testbed cannot be empty.");
                    }
                    break;
                case "--max-size":
                    string rawSize = Value();
                    long limitMiB = MetricHistoryStore.MaxFileBytes / (1024 * 1024);
                    if (!int.TryParse(rawSize, NumberStyles.Integer, CultureInfo.InvariantCulture, out int mebibytes)
                        || mebibytes < 1 || mebibytes > limitMiB)
                    {
                        throw new ArgumentException($"--max-size must be 1 to {limitMiB} (MiB), not '{rawSize}'.");
                    }
                    maxBytes = mebibytes * 1024L * 1024;
                    break;
                case "--timestamp":
                    string rawTs = Value();
                    if (!DateTimeOffset.TryParse(rawTs, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out DateTimeOffset parsedTs))
                    {
                        throw new ArgumentException($"Invalid --timestamp '{rawTs}'. Expected ISO-8601 UTC timestamp.");
                    }
                    timestamp = parsedTs;
                    break;
                default:
                    if (arg.StartsWith('-')) throw new ArgumentException($"Unknown option '{arg}'.");
                    if (runPath != null) throw new ArgumentException($"Only one run manifest can be added at a time, not '{runPath}' and '{arg}'.");
                    runPath = arg;
                    break;
            }
        }

        if (string.IsNullOrWhiteSpace(runPath))
        {
            throw new ArgumentException("Name a pharos-run.json file to add to history.");
        }

        if (Directory.Exists(runPath))
        {
            runPath = Path.Combine(runPath, "pharos-run.json");
        }

        if (!File.Exists(runPath))
        {
            throw new FileNotFoundException($"Run manifest '{runPath}' does not exist.", runPath);
        }

        storePath ??= Path.Combine("pharos-history", MetricHistoryStore.DefaultFileName);
        ScenarioRunManifest manifest = ScenarioRunManifestWriter.Load(runPath);
        MetricHistoryStore store = new(storePath);
        (int metricCount, int runCount) = AddManifest(manifest, store, branch, commit, testbed, timestamp);
        stdout.WriteLine($"Added {metricCount} metric(s) and {runCount} test run(s) to {store.FilePath} (branch={branch}, testbed={testbed}).");
        int removed = store.Prune(maxBytes);
        if (removed > 0)
        {
            stdout.WriteLine($"Removed {removed} line(s) of the oldest recordings to keep the store within {maxBytes / (1024 * 1024)} MiB.");
        }
        return PhCliRunner.ExitCodeSuccess;
    }

    private static int RunExport(string[] args, TextWriter stdout, TextWriter stderr)
    {
        string? storePath = Environment.GetEnvironmentVariable(Metrics.History.History.StoreVariable);
        string? format = null;
        string? outputPath = null;
        string? testbed = null;
        string? branch = null;
        string? metricPattern = null;
        int? limit = null;

        for (int i = 0; i < args.Length; i++)
        {
            string arg = args[i];
            string Value() => i + 1 < args.Length ? args[++i] : throw new ArgumentException($"{arg} needs a value.");

            switch (arg)
            {
                case "-h" or "--help":
                    stdout.WriteLine(HelpText);
                    return PhCliRunner.ExitCodeSuccess;
                case "--store" or "--history":
                    storePath = Value();
                    break;
                case "--format" or "-f":
                    format = Value().Trim().ToLowerInvariant();
                    break;
                case "--out" or "-o":
                    outputPath = Value();
                    break;
                case "--testbed":
                    testbed = Value().Trim();
                    break;
                case "--branch":
                    branch = Value().Trim();
                    break;
                case "--metric":
                    metricPattern = Value();
                    break;
                case "--limit":
                    string rawLimit = Value();
                    if (!int.TryParse(rawLimit, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed) || parsed < 1)
                    {
                        throw new ArgumentException($"--limit must be a positive integer, not '{rawLimit}'.");
                    }
                    limit = parsed;
                    break;
                default:
                    throw new ArgumentException($"Unknown option '{arg}'.");
            }
        }

        if (string.IsNullOrWhiteSpace(format))
        {
            throw new ArgumentException("Specify an export format with --format benchmarkdotnet-json|bencher|csv.");
        }

        storePath ??= Path.Combine("pharos-history", MetricHistoryStore.DefaultFileName);
        MetricHistoryStore store = new(storePath);
        HistoryReadResult read = store.ReadAll();

        IEnumerable<MetricHistoryEntry> filtered = read.Metrics.Where(entry =>
            (testbed == null || string.Equals(entry.Testbed, testbed, StringComparison.Ordinal))
            && (branch == null || string.Equals(entry.Branch, branch, StringComparison.Ordinal))
            && (metricPattern == null || Glob.IsMatch(metricPattern, entry.Metric)));

        List<MetricHistoryEntry> entries = [.. filtered];
        if (limit is { } maxPerSeries)
        {
            entries = entries
                .GroupBy(e => (e.Test, e.Row, e.Metric, e.Testbed, e.SeriesVersion))
                .SelectMany(g => g.TakeLast(maxPerSeries))
                .OrderBy(e => e.TimestampUtc)
                .ToList();
        }

        string rendered = format switch
        {
            "benchmarkdotnet-json" => ExportBenchmarkDotNetJson(entries),
            "bencher" => ExportBencherJson(entries),
            "csv" => ExportCsv(entries),
            _ => throw new ArgumentException($"Unsupported export format '{format}'. Expected benchmarkdotnet-json, bencher, or csv."),
        };

        if (!string.IsNullOrWhiteSpace(outputPath))
        {
            string full = Path.GetFullPath(outputPath);
            string? dir = Path.GetDirectoryName(full);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            File.WriteAllText(full, rendered, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            stdout.WriteLine($"Exported {entries.Count} metric entry(ies) as {format} to {full}.");
        }
        else
        {
            stdout.Write(rendered);
        }

        return PhCliRunner.ExitCodeSuccess;
    }

    /// <summary>Exports entries in BenchmarkDotNet summary JSON format.</summary>
    public static string ExportBenchmarkDotNetJson(IReadOnlyList<MetricHistoryEntry> entries)
    {
        ArgumentNullException.ThrowIfNull(entries);

        var benchmarks = entries
            .GroupBy(e => (Test: e.SeriesName, e.Metric, e.Testbed, e.SeriesVersion))
            .Select(group =>
            {
                MetricHistoryEntry latest = group.Last();
                double[] values = [.. group.Select(e => e.RepresentativeValue)];
                Array.Sort(values);
                double mean = values.Length == 0 ? 0 : values.Average();
                double median = Statistics.RankStatistics.Median(values);
                double min = values.Length == 0 ? 0 : values[0];
                double max = values.Length == 0 ? 0 : values[^1];
                int p95Rank = values.Length == 0 ? 0 : Math.Clamp((int)Math.Ceiling(0.95 * values.Length) - 1, 0, values.Length - 1);
                double p95 = values.Length == 0 ? 0 : values[p95Rank];
                string fullName = string.IsNullOrWhiteSpace(group.Key.Test)
                    ? $"{group.Key.Metric} [{group.Key.Testbed} v{group.Key.SeriesVersion}]"
                    : $"{group.Key.Test}.{group.Key.Metric} [{group.Key.Testbed} v{group.Key.SeriesVersion}]";

                return new
                {
                    DisplayInfo = fullName,
                    FullName = fullName,
                    Method = group.Key.Metric,
                    Unit = latest.Unit,
                    Testbed = group.Key.Testbed,
                    SeriesVersion = group.Key.SeriesVersion,
                    Statistics = new
                    {
                        N = values.Length,
                        Min = min,
                        Max = max,
                        Mean = mean,
                        Median = median,
                        Percentiles = new
                        {
                            P50 = median,
                            P95 = p95,
                        },
                    },
                };
            })
            .OrderBy(b => b.FullName, StringComparer.Ordinal)
            .ToArray();

        var payload = new
        {
            Title = "Pharos Metric History",
            HostEnvironmentInfo = new
            {
                RuntimeVersion = Environment.Version.ToString(),
                OsVersion = Environment.OSVersion.ToString(),
            },
            Benchmarks = benchmarks,
        };

        return JsonSerializer.Serialize(payload, s_indentedJson) + "\n";
    }

    /// <summary>Exports entries in Bencher Metric Format (BMF) JSON.</summary>
    public static string ExportBencherJson(IReadOnlyList<MetricHistoryEntry> entries)
    {
        ArgumentNullException.ThrowIfNull(entries);

        SortedDictionary<string, SortedDictionary<string, object>> bmf = new(StringComparer.Ordinal);
        foreach (var group in entries.GroupBy(e => (Test: e.SeriesName, e.Metric, e.Testbed, e.SeriesVersion)))
        {
            MetricHistoryEntry latest = group.Last();
            string benchmarkName = string.IsNullOrWhiteSpace(group.Key.Test)
                ? $"{group.Key.Metric} ({group.Key.Testbed}, v{group.Key.SeriesVersion})"
                : $"{group.Key.Test}::{group.Key.Metric} ({group.Key.Testbed}, v{group.Key.SeriesVersion})";

            string measure = latest.Unit switch
            {
                "ms" => "latency",
                "bytes" => "memory",
                _ => latest.Unit,
            };

            if (!bmf.TryGetValue(benchmarkName, out SortedDictionary<string, object>? measures))
            {
                measures = new SortedDictionary<string, object>(StringComparer.Ordinal);
                bmf[benchmarkName] = measures;
            }

            measures[measure] = new
            {
                value = latest.RepresentativeValue,
                lower_value = latest.Min,
                upper_value = latest.Max,
            };
        }

        return JsonSerializer.Serialize(bmf, s_indentedJson) + "\n";
    }

    /// <summary>Exports entries as RFC 4180 CSV with formula-injection protection and invariant culture numbers.</summary>
    public static string ExportCsv(IReadOnlyList<MetricHistoryEntry> entries)
    {
        ArgumentNullException.ThrowIfNull(entries);

        StringBuilder sb = new();
        sb.Append("timestamp,branch,commit,testbed,test,metric,series_version,unit,direction,clock,value,p50,p95,p99,mean,min,max,count,row\n");

        foreach (MetricHistoryEntry e in entries)
        {
            sb.Append(CsvCell(e.TimestampUtc.ToString("O", CultureInfo.InvariantCulture))).Append(',');
            sb.Append(CsvCell(e.Branch)).Append(',');
            sb.Append(CsvCell(e.Commit)).Append(',');
            sb.Append(CsvCell(e.Testbed)).Append(',');
            sb.Append(CsvCell(e.Test)).Append(',');
            sb.Append(CsvCell(e.Metric)).Append(',');
            sb.Append(e.SeriesVersion.ToString(CultureInfo.InvariantCulture)).Append(',');
            sb.Append(CsvCell(e.Unit)).Append(',');
            sb.Append(CsvCell(e.Direction)).Append(',');
            sb.Append(CsvCell(e.Clock)).Append(',');
            sb.Append(e.Value.ToString("G17", CultureInfo.InvariantCulture)).Append(',');
            sb.Append(e.P50.ToString("G17", CultureInfo.InvariantCulture)).Append(',');
            sb.Append(e.P95.ToString("G17", CultureInfo.InvariantCulture)).Append(',');
            sb.Append(e.P99.ToString("G17", CultureInfo.InvariantCulture)).Append(',');
            sb.Append(e.Mean.ToString("G17", CultureInfo.InvariantCulture)).Append(',');
            sb.Append(e.Min.ToString("G17", CultureInfo.InvariantCulture)).Append(',');
            sb.Append(e.Max.ToString("G17", CultureInfo.InvariantCulture)).Append(',');
            sb.Append(e.Count.ToString(CultureInfo.InvariantCulture)).Append(',');
            sb.Append(CsvCell(e.Row)).Append('\n');
        }

        return sb.ToString();
    }

    /// <summary>Escapes a CSV text cell and neutralizes spreadsheet formula prefixes (=, +, -, @, tab, CR).</summary>
    internal static string CsvCell(string? value)
    {
        if (string.IsNullOrEmpty(value)) return "";
        string safe = value[0] is '=' or '+' or '-' or '@' or '\t' or '\r' ? "'" + value : value;
        if (safe.Contains(',') || safe.Contains('"') || safe.Contains('\n') || safe.Contains('\r'))
        {
            return "\"" + safe.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"";
        }
        return safe;
    }

    private static int ParseSeriesVersion(IReadOnlyDictionary<string, string>? configuration)
    {
        if (configuration != null
            && configuration.TryGetValue("metricsVersion", out string? raw)
            && int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed)
            && parsed >= 1)
        {
            return parsed;
        }
        return 1;
    }

    private static string ExtractTestClass(string fullyQualifiedName)
    {
        int paren = fullyQualifiedName.IndexOf('(');
        string trimmed = paren >= 0 ? fullyQualifiedName[..paren] : fullyQualifiedName;
        int dot = trimmed.LastIndexOf('.');
        return dot > 0 ? trimmed[..dot] : trimmed;
    }
}
