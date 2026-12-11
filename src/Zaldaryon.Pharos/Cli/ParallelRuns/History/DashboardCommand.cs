using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Zaldaryon.Pharos.Cli.ParallelRuns.Compare;
using Zaldaryon.Pharos.Metrics.History;
using Zaldaryon.Pharos.Statistics;

namespace Zaldaryon.Pharos.Cli.ParallelRuns.History;

/// <summary>Files written by <see cref="DashboardCommand.Generate"/>.</summary>
/// <param name="OutputDirectory">Root directory of the static site.</param>
/// <param name="IndexHtml">Path to <c>index.html</c>.</param>
/// <param name="DataJson">Path to <c>data.json</c>.</param>
/// <param name="MetricPages">Paths to each per-metric HTML page under <c>metrics/</c>.</param>
internal sealed record DashboardPaths(
    string OutputDirectory,
    string IndexHtml,
    string DataJson,
    IReadOnlyList<string> MetricPages);

/// <summary>
/// <c>pharos dashboard</c>: generates a self-contained static HTML/SVG site with per-metric trend
/// charts, budget lines, change-point markers, per-test flaky rates, boot times per class, and an
/// optional compatibility table.
/// </summary>
internal static class DashboardCommand
{
    /// <summary>Help text for <c>pharos dashboard</c>.</summary>
    public const string HelpText = """
        pharos dashboard - generate a static HTML/SVG trend dashboard from metric history

        Usage: pharos dashboard --history <store> --out <dir> [options]

        Options:
          --history, --store <path>   JSONL history file or directory (default: $PHAROS_HISTORY_STORE or pharos-history/history.jsonl)
          --out, -o <dir>             Output directory for the static site (default: pharos-dashboard)
          --budgets <json>            Optional pharos.compare.json budgets file for budget lines
          --compat <path>             Optional compatibility table (Markdown or JSON)
          --title <text>              Site title (default: Pharos Metric Dashboard)
          -h, --help                  Show this help

        Examples:
          pharos dashboard --history pharos-history --out site/
          pharos dashboard --history pharos-history/history.jsonl --out site/ --budgets pharos.compare.json --compat docs/compatibility.md
        """;

    private static readonly Encoding s_utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
    private static readonly JsonSerializerOptions s_json = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    private static readonly string[] s_palette =
    [
        "#2563eb", "#dc2626", "#059669", "#d97706", "#7c3aed", "#0891b2", "#db2777", "#4f46e5",
    ];

    /// <summary>Runs <c>pharos dashboard</c> with the arguments that follow <c>dashboard</c>.</summary>
    public static int Run(IReadOnlyList<string> args, TextWriter stdout, TextWriter stderr)
    {
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(stdout);
        ArgumentNullException.ThrowIfNull(stderr);

        try
        {
            string? historyPath = Environment.GetEnvironmentVariable(Metrics.History.History.StoreVariable);
            string outputDir = "pharos-dashboard";
            string? budgetsPath = null;
            string? compatPath = null;
            string title = "Pharos Metric Dashboard";

            for (int i = 0; i < args.Count; i++)
            {
                string arg = args[i];
                string Value() => i + 1 < args.Count ? args[++i] : throw new ArgumentException($"{arg} needs a value.");

                switch (arg)
                {
                    case "-h" or "--help":
                        stdout.WriteLine(HelpText);
                        return PhCliRunner.ExitCodeSuccess;
                    case "--history" or "--store":
                        historyPath = Value();
                        break;
                    case "--out" or "-o":
                        outputDir = Value();
                        break;
                    case "--budgets":
                        budgetsPath = Value();
                        break;
                    case "--compat":
                        compatPath = Value();
                        break;
                    case "--title":
                        title = Value();
                        break;
                    default:
                        throw new ArgumentException($"Unknown option '{arg}'.");
                }
            }

            historyPath ??= Path.Combine("pharos-history", MetricHistoryStore.DefaultFileName);
            DashboardPaths paths = Generate(historyPath, outputDir, budgetsPath, compatPath, title);
            stdout.WriteLine($"Dashboard written to {paths.OutputDirectory}");
            stdout.WriteLine($"Index: {paths.IndexHtml}");
            stdout.WriteLine($"Metrics: {paths.MetricPages.Count} page(s)");
            return PhCliRunner.ExitCodeSuccess;
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException or FormatException or InvalidDataException or JsonException)
        {
            stderr.WriteLine($"Error: {ex.Message}");
            return PhCliRunner.ExitCodeError;
        }
    }

    /// <summary>Generates the static dashboard site from a history store.</summary>
    public static DashboardPaths Generate(
        string historyPath,
        string outputDirectory,
        string? budgetsPath = null,
        string? compatPath = null,
        string title = "Pharos Metric Dashboard")
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(historyPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(outputDirectory);

        MetricHistoryStore store = new(historyPath);
        HistoryReadResult data = store.ReadAll();
        BudgetPolicy budgets = budgetsPath != null ? BudgetPolicy.Load(budgetsPath) : BudgetPolicy.Empty;
        IReadOnlyList<IReadOnlyList<string>> compatRows = compatPath != null && File.Exists(compatPath)
            ? ParseCompatibilityTable(compatPath)
            : [];

        string fullOutDir = Path.GetFullPath(outputDirectory);
        string metricsDir = Path.Combine(fullOutDir, "metrics");
        Directory.CreateDirectory(fullOutDir);
        Directory.CreateDirectory(metricsDir);

        var metricGroups = data.Metrics
            .GroupBy(e => e.Metric, StringComparer.Ordinal)
            .OrderBy(g => g.Key, StringComparer.Ordinal)
            .ToList();

        List<MetricOverview> overviews = [];
        List<string> metricPagePaths = [];

        foreach (var group in metricGroups)
        {
            string metricName = group.Key;
            string slug = SafeSlug(metricName);
            string pagePath = Path.GetFullPath(Path.Combine(metricsDir, slug + ".html"));
            if (!pagePath.StartsWith(metricsDir + Path.DirectorySeparatorChar, StringComparison.Ordinal))
            {
                throw new InvalidOperationException($"Refused to write metric page outside '{metricsDir}'.");
            }

            List<MetricHistoryEntry> ordered = [.. group.OrderBy(e => e.TimestampUtc)];
            string? budgetText = budgets.Match(metricName);
            List<SeriesModel> seriesList = BuildSeries(ordered, budgets);
            int totalChangePoints = seriesList.Sum(s => s.ChangePointIndices.Count);
            MetricHistoryEntry latest = ordered[^1];

            string pageHtml = RenderMetricPage(title, metricName, latest, budgetText, seriesList, ordered);
            WriteAtomic(pagePath, pageHtml);
            metricPagePaths.Add(pagePath);

            overviews.Add(new MetricOverview(
                metricName,
                slug,
                latest.Unit,
                latest.Direction,
                latest.RepresentativeValue,
                ordered.Count,
                seriesList.Select(s => s.Testbed).Distinct(StringComparer.Ordinal).OrderBy(t => t, StringComparer.Ordinal).ToArray(),
                budgetText,
                totalChangePoints,
                RenderSparklineSvg(seriesList.FirstOrDefault()?.Values ?? [])));
        }

        List<TestFlakySummary> testSummaries = BuildTestSummaries(data.Runs);
        List<BootClassSummary> bootSummaries = BuildBootSummaries(data.Runs);

        string indexPath = Path.Combine(fullOutDir, "index.html");
        string indexHtml = RenderIndexPage(title, data, overviews, testSummaries, bootSummaries, compatRows);
        WriteAtomic(indexPath, indexHtml);

        string dataJsonPath = Path.Combine(fullOutDir, "data.json");
        var summaryPayload = new
        {
            schemaVersion = 1,
            title,
            generatedUtc = DateTimeOffset.UtcNow,
            skippedLines = data.SkippedLines,
            metrics = overviews.Select(o => new
            {
                o.Name,
                o.Slug,
                o.Unit,
                o.Direction,
                o.LatestValue,
                o.SampleCount,
                o.Testbeds,
                o.Budget,
                o.ChangePoints,
            }),
            tests = testSummaries,
            bootByClass = bootSummaries,
        };
        WriteAtomic(dataJsonPath, JsonSerializer.Serialize(summaryPayload, s_json) + "\n");

        return new DashboardPaths(fullOutDir, indexPath, dataJsonPath, metricPagePaths);
    }

    /// <summary>Produces a deterministic, filesystem-safe, traversal-free slug for a metric name.</summary>
    public static string SafeSlug(string metricName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(metricName);

        StringBuilder sb = new(Math.Min(metricName.Length, 64));
        bool needsHash = false;
        foreach (char ch in metricName)
        {
            if (ch is (>= 'a' and <= 'z') or (>= '0' and <= '9') or '-' or '_')
            {
                sb.Append(ch);
            }
            else if (ch is >= 'A' and <= 'Z')
            {
                sb.Append(char.ToLowerInvariant(ch));
                needsHash = true;
            }
            else
            {
                sb.Append('_');
                needsHash = true;
            }

            if (sb.Length >= 48)
            {
                needsHash = true;
                break;
            }
        }

        string prefix = sb.ToString().Trim('_');
        if (string.IsNullOrEmpty(prefix))
        {
            prefix = "metric";
            needsHash = true;
        }

        if (!needsHash) return prefix;
        string hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(metricName)))[..8].ToLowerInvariant();
        return $"{prefix}_{hash}";
    }

    private sealed record SeriesModel(
        string Test,
        string Testbed,
        int SeriesVersion,
        IReadOnlyList<MetricHistoryEntry> Entries,
        IReadOnlyList<double> Values,
        IReadOnlyList<int> ChangePointIndices,
        double? BudgetLimitValue);

    private sealed record MetricOverview(
        string Name,
        string Slug,
        string Unit,
        string Direction,
        double LatestValue,
        int SampleCount,
        IReadOnlyList<string> Testbeds,
        string? Budget,
        int ChangePoints,
        string SparklineSvg);

    private sealed record TestFlakySummary(
        string Test,
        int Runs,
        int Passed,
        int Failed,
        int FlakyCount,
        double FlakyRate,
        double? MedianDurationMs);

    private sealed record BootClassSummary(
        string TestClass,
        int Samples,
        double MedianBootMs,
        double MaxBootMs);

    private static List<SeriesModel> BuildSeries(List<MetricHistoryEntry> entries, BudgetPolicy budgets)
    {
        List<SeriesModel> result = [];
        foreach (var group in entries.GroupBy(e => (e.Test, e.Row, e.Testbed, e.SeriesVersion))
            .OrderBy(g => g.Key.Test, StringComparer.Ordinal)
            .ThenBy(g => g.Key.Row, StringComparer.Ordinal)
            .ThenBy(g => g.Key.Testbed, StringComparer.Ordinal)
            .ThenBy(g => g.Key.SeriesVersion))
        {
            List<MetricHistoryEntry> ordered = [.. group.OrderBy(e => e.TimestampUtc)];
            double[] values = [.. ordered.Select(e => e.RepresentativeValue)];
            List<int> changePoints = DetectChangePoints(ordered, values);
            double? budgetLimit = ComputeBudgetLine(ordered[0], values, budgets);
            result.Add(new SeriesModel(ordered[0].SeriesName, group.Key.Testbed, group.Key.SeriesVersion, ordered, values, changePoints, budgetLimit));
        }

        return result;
    }

    private static List<int> DetectChangePoints(List<MetricHistoryEntry> ordered, double[] values)
    {
        List<int> markers = [];
        double best = 1;
        if (values.Length < 2) return markers;

        bool isExact = string.Equals(ordered[0].Clock, "exact", StringComparison.OrdinalIgnoreCase);
        if (isExact)
        {
            for (int i = 1; i < values.Length; i++)
            {
                if (values[i] != values[i - 1])
                {
                    markers.Add(i);
                }
            }
            return markers;
        }

        // Rolling Mann-Whitney change-point detection comparing previous window [i-w..i) against [i..i+w).
        // Five a side: with three the smallest two-sided p-value is 0.1, so nothing could ever be marked.
        const int window = 5;
        if (values.Length < window * 2) return markers;
        for (int i = window; i <= values.Length - window; i++)
        {
            double[] before = values[(i - window)..i];
            double[] after = values[i..(i + window)];
            double beforeMed = RankStatistics.Median(before);
            double afterMed = RankStatistics.Median(after);
            double delta = afterMed - beforeMed;
            bool bigEnough = beforeMed == 0 ? delta != 0 : Math.Abs(delta) / Math.Abs(beforeMed) >= 0.05;
            if (!bigEnough) continue;

            RankTest test = RankStatistics.Compare(before, after, alpha: 0.05, bootstrapSamples: 0);
            if (test.PValue >= 0.05) continue;

            // Neighbouring windows see the same step; keep only the clearest split.
            if (markers.Count > 0 && i - markers[^1] < window)
            {
                if (test.PValue < best) { markers[^1] = i; best = test.PValue; }
                continue;
            }

            markers.Add(i);
            best = test.PValue;
        }

        return markers;
    }

    private static double? ComputeBudgetLine(MetricHistoryEntry sample, double[] values, BudgetPolicy budgets)
    {
        if (values.Length == 0 || budgets.IsEmpty) return null;
        foreach (BudgetRule rule in budgets.Rules)
        {
            if (!rule.Matches(sample.Metric)) continue;
            if (sample.Direction == "neutral") return null;

            double baseline = values[0];
            bool lowerIsBetter = sample.Direction == "lowerIsBetter";
            if (rule.Percent)
            {
                return lowerIsBetter
                    ? baseline * (1.0 + rule.Value)
                    : baseline * (1.0 - rule.Value);
            }

            return lowerIsBetter ? baseline + rule.Value : baseline - rule.Value;
        }

        return null;
    }

    private static List<TestFlakySummary> BuildTestSummaries(IReadOnlyList<RunHistoryEntry> runs) =>
        [.. runs
            .GroupBy(r => r.Test, StringComparer.Ordinal)
            .OrderBy(g => g.Key, StringComparer.Ordinal)
            .Select(g =>
            {
                int total = g.Count();
                int passed = g.Count(r => string.Equals(r.Outcome, "Passed", StringComparison.OrdinalIgnoreCase));
                int failed = g.Count(r => !string.Equals(r.Outcome, "Passed", StringComparison.OrdinalIgnoreCase)
                    && !string.Equals(r.Outcome, "Skipped", StringComparison.OrdinalIgnoreCase));
                int flaky = g.Count(r => r.Flaky);
                double[] durations = [.. g.Where(r => r.DurationMs.HasValue).Select(r => r.DurationMs!.Value)];
                double? medianDuration = durations.Length > 0 ? RankStatistics.Median(durations) : null;
                return new TestFlakySummary(g.Key, total, passed, failed, flaky, total == 0 ? 0 : (double)flaky / total, medianDuration);
            })];

    private static List<BootClassSummary> BuildBootSummaries(IReadOnlyList<RunHistoryEntry> runs) =>
        [.. runs
            .Where(r => r.BootMs.HasValue && !string.IsNullOrWhiteSpace(r.TestClass))
            .GroupBy(r => r.TestClass, StringComparer.Ordinal)
            .OrderBy(g => g.Key, StringComparer.Ordinal)
            .Select(g =>
            {
                double[] boots = [.. g.Select(r => r.BootMs!.Value)];
                return new BootClassSummary(g.Key, boots.Length, RankStatistics.Median(boots), boots.Max());
            })];

    private static string RenderIndexPage(
        string title,
        HistoryReadResult data,
        List<MetricOverview> overviews,
        List<TestFlakySummary> tests,
        List<BootClassSummary> boots,
        IReadOnlyList<IReadOnlyList<string>> compatRows)
    {
        StringBuilder sb = new();
        AppendHtmlHeader(sb, title);
        sb.AppendLine($"<h1>{Enc(title)}</h1>");
        sb.AppendLine("<div class=\"cards\">");
        sb.AppendLine($"  <div class=\"card\"><div class=\"label\">Metrics</div><div class=\"val\">{overviews.Count}</div></div>");
        sb.AppendLine($"  <div class=\"card\"><div class=\"label\">Observations</div><div class=\"val\">{data.Metrics.Count}</div></div>");
        sb.AppendLine($"  <div class=\"card\"><div class=\"label\">Tracked Tests</div><div class=\"val\">{tests.Count}</div></div>");
        sb.AppendLine($"  <div class=\"card\"><div class=\"label\">Change Points</div><div class=\"val\">{overviews.Sum(o => o.ChangePoints)}</div></div>");
        sb.AppendLine("</div>");

        sb.AppendLine("<h2>Metrics</h2>");
        if (overviews.Count == 0)
        {
            sb.AppendLine("<p class=\"muted\">No metric history entries recorded yet.</p>");
        }
        else
        {
            sb.AppendLine("<table><thead><tr><th>Metric</th><th>Trend</th><th>Latest</th><th>Unit</th><th>Testbeds</th><th>Budget</th><th>Changes</th></tr></thead><tbody>");
            foreach (MetricOverview o in overviews)
            {
                sb.AppendLine("<tr>");
                sb.AppendLine($"  <td><a href=\"metrics/{Enc(o.Slug)}.html\">{Enc(o.Name)}</a></td>");
                sb.AppendLine($"  <td>{o.SparklineSvg}</td>");
                sb.AppendLine($"  <td class=\"num\">{Enc(RankStatistics.Format(o.LatestValue))}</td>");
                sb.AppendLine($"  <td>{Enc(o.Unit)}</td>");
                sb.AppendLine($"  <td>{Enc(string.Join(", ", o.Testbeds))}</td>");
                sb.AppendLine($"  <td>{Enc(o.Budget ?? "-")}</td>");
                sb.AppendLine($"  <td class=\"num\">{o.ChangePoints}</td>");
                sb.AppendLine("</tr>");
            }
            sb.AppendLine("</tbody></table>");
        }

        sb.AppendLine("<h2>Tests and Flaky Rates</h2>");
        if (tests.Count == 0)
        {
            sb.AppendLine("<p class=\"muted\">No run history entries recorded yet.</p>");
        }
        else
        {
            sb.AppendLine("<table><thead><tr><th>Test</th><th>Runs</th><th>Passed</th><th>Failed</th><th>Flaky Rate</th><th>Median Duration</th></tr></thead><tbody>");
            foreach (TestFlakySummary t in tests)
            {
                string flakyPct = string.Create(CultureInfo.InvariantCulture, $"{t.FlakyRate * 100:0.#}%");
                string dur = t.MedianDurationMs is { } d ? RankStatistics.Format(d) + " ms" : "-";
                sb.AppendLine($"<tr><td>{Enc(t.Test)}</td><td class=\"num\">{t.Runs}</td><td class=\"num\">{t.Passed}</td><td class=\"num\">{t.Failed}</td><td class=\"num\">{Enc(flakyPct)}</td><td class=\"num\">{Enc(dur)}</td></tr>");
            }
            sb.AppendLine("</tbody></table>");
        }

        sb.AppendLine("<h2>Boot Time per Class</h2>");
        if (boots.Count == 0)
        {
            sb.AppendLine("<p class=\"muted\">No boot time metrics recorded yet.</p>");
        }
        else
        {
            sb.AppendLine("<table><thead><tr><th>Test Class</th><th>Samples</th><th>Median Boot (ms)</th><th>Max Boot (ms)</th></tr></thead><tbody>");
            foreach (BootClassSummary b in boots)
            {
                sb.AppendLine($"<tr><td>{Enc(b.TestClass)}</td><td class=\"num\">{b.Samples}</td><td class=\"num\">{Enc(RankStatistics.Format(b.MedianBootMs))}</td><td class=\"num\">{Enc(RankStatistics.Format(b.MaxBootMs))}</td></tr>");
            }
            sb.AppendLine("</tbody></table>");
        }

        if (compatRows.Count > 0)
        {
            sb.AppendLine("<h2>Compatibility</h2>");
            sb.AppendLine("<table><thead><tr>");
            foreach (string header in compatRows[0])
            {
                sb.Append($"<th>{Enc(header)}</th>");
            }
            sb.AppendLine("</tr></thead><tbody>");
            for (int r = 1; r < compatRows.Count; r++)
            {
                sb.Append("<tr>");
                foreach (string cell in compatRows[r])
                {
                    sb.Append($"<td>{Enc(cell)}</td>");
                }
                sb.AppendLine("</tr>");
            }
            sb.AppendLine("</tbody></table>");
        }

        AppendHtmlFooter(sb);
        return sb.ToString();
    }

    private static string RenderMetricPage(
        string siteTitle,
        string metricName,
        MetricHistoryEntry latest,
        string? budgetText,
        List<SeriesModel> seriesList,
        List<MetricHistoryEntry> allEntries)
    {
        StringBuilder sb = new();
        AppendHtmlHeader(sb, $"{metricName} - {siteTitle}");
        sb.AppendLine("<p><a href=\"../index.html\">&larr; Back to dashboard</a></p>");
        sb.AppendLine($"<h1>{Enc(metricName)}</h1>");
        sb.AppendLine($"<p class=\"muted\">Unit: {Enc(latest.Unit)} | Direction: {Enc(latest.Direction)} | Clock: {Enc(latest.Clock)} | Budget: {Enc(budgetText ?? "none")}</p>");

        sb.AppendLine(RenderTrendChartSvg(metricName, latest.Unit, seriesList));

        sb.AppendLine("<h2>Observations</h2>");
        sb.AppendLine("<table><thead><tr><th>Timestamp (UTC)</th><th>Branch</th><th>Commit</th><th>Testbed</th><th>Version</th><th>Value</th><th>P50</th><th>P95</th></tr></thead><tbody>");
        foreach (MetricHistoryEntry e in allEntries.AsEnumerable().Reverse())
        {
            string shortCommit = e.Commit.Length > 8 ? e.Commit[..8] : e.Commit;
            sb.AppendLine("<tr>");
            sb.AppendLine($"  <td>{Enc(e.TimestampUtc.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture))}</td>");
            sb.AppendLine($"  <td>{Enc(e.Branch)}</td>");
            sb.AppendLine($"  <td><code>{Enc(shortCommit)}</code></td>");
            sb.AppendLine($"  <td>{Enc(e.Testbed)}</td>");
            sb.AppendLine($"  <td class=\"num\">v{e.SeriesVersion}</td>");
            sb.AppendLine($"  <td class=\"num\">{Enc(RankStatistics.Format(e.Value))}</td>");
            sb.AppendLine($"  <td class=\"num\">{Enc(RankStatistics.Format(e.P50))}</td>");
            sb.AppendLine($"  <td class=\"num\">{Enc(RankStatistics.Format(e.P95))}</td>");
            sb.AppendLine("</tr>");
        }
        sb.AppendLine("</tbody></table>");

        AppendHtmlFooter(sb);
        return sb.ToString();
    }

    private static string RenderTrendChartSvg(string metricName, string unit, List<SeriesModel> seriesList)
    {
        const double width = 820;
        const double height = 300;
        const double padLeft = 64;
        const double padRight = 24;
        const double padTop = 24;
        const double padBottom = 48;
        double plotW = width - padLeft - padRight;
        double plotH = height - padTop - padBottom;

        List<double> allValues = [.. seriesList.SelectMany(s => s.Values)];
        foreach (SeriesModel s in seriesList)
        {
            if (s.BudgetLimitValue is { } limit && double.IsFinite(limit))
            {
                allValues.Add(limit);
            }
        }

        double minVal = allValues.Count == 0 ? 0 : allValues.Min();
        double maxVal = allValues.Count == 0 ? 1 : allValues.Max();
        if (Math.Abs(maxVal - minVal) < 1e-9)
        {
            minVal -= 1;
            maxVal += 1;
        }
        else
        {
            double pad = (maxVal - minVal) * 0.1;
            minVal -= pad;
            maxVal += pad;
        }

        // One x position per commit, in the order the commits were first recorded.
        List<string> commits = [.. seriesList.SelectMany(s => s.Entries)
            .OrderBy(e => e.TimestampUtc)
            .Select(CommitKey)
            .Distinct(StringComparer.Ordinal)];
        Dictionary<string, int> commitIndex = commits.Select((key, index) => (key, index))
            .ToDictionary(pair => pair.key, pair => pair.index, StringComparer.Ordinal);
        double MapX(MetricHistoryEntry entry) => commits.Count <= 1
            ? padLeft + plotW / 2
            : padLeft + (plotW * commitIndex[CommitKey(entry)] / (commits.Count - 1));
        double MapY(double v) => padTop + plotH * (1.0 - (v - minVal) / (maxVal - minVal));

        StringBuilder svg = new();
        svg.AppendLine(string.Create(CultureInfo.InvariantCulture,
            $"<svg class=\"chart\" viewBox=\"0 0 {width} {height}\" role=\"img\" aria-label=\"Trend chart for {Enc(metricName)}\">"));
        svg.AppendLine($"  <title>Trend chart for {Enc(metricName)} ({Enc(unit)})</title>");
        svg.AppendLine(string.Create(CultureInfo.InvariantCulture,
            $"  <rect x=\"{padLeft}\" y=\"{padTop}\" width=\"{plotW}\" height=\"{plotH}\" fill=\"#f8fafc\" stroke=\"#cbd5e1\" />"));

        // Y-axis gridlines
        for (int g = 0; g <= 4; g++)
        {
            double val = minVal + (maxVal - minVal) * g / 4.0;
            double y = MapY(val);
            svg.AppendLine(string.Create(CultureInfo.InvariantCulture,
                $"  <line x1=\"{padLeft:0.#}\" y1=\"{y:0.#}\" x2=\"{width - padRight:0.#}\" y2=\"{y:0.#}\" stroke=\"#e2e8f0\" />"));
            svg.AppendLine(string.Create(CultureInfo.InvariantCulture,
                $"  <text x=\"{padLeft - 8:0.#}\" y=\"{y + 4:0.#}\" text-anchor=\"end\" font-size=\"11\" fill=\"#475569\">{Enc(RankStatistics.Format(val))}</text>"));
        }

        for (int sIdx = 0; sIdx < seriesList.Count; sIdx++)
        {
            SeriesModel s = seriesList[sIdx];
            string color = s_palette[sIdx % s_palette.Length];

            if (s.BudgetLimitValue is { } limit && double.IsFinite(limit))
            {
                double by = MapY(limit);
                svg.AppendLine(string.Create(CultureInfo.InvariantCulture,
                    $"  <line x1=\"{padLeft:0.#}\" y1=\"{by:0.#}\" x2=\"{width - padRight:0.#}\" y2=\"{by:0.#}\" stroke=\"#dc2626\" stroke-dasharray=\"6,4\" stroke-width=\"1.5\" />"));
                svg.AppendLine(string.Create(CultureInfo.InvariantCulture,
                    $"  <text x=\"{width - padRight - 4:0.#}\" y=\"{by - 4:0.#}\" text-anchor=\"end\" font-size=\"10\" fill=\"#dc2626\">budget {Enc(RankStatistics.Format(limit))}</text>"));
            }

            if (s.Values.Count > 1)
            {
                StringBuilder pts = new();
                for (int i = 0; i < s.Values.Count; i++)
                {
                    if (i > 0) pts.Append(' ');
                    pts.Append(string.Create(CultureInfo.InvariantCulture, $"{MapX(s.Entries[i]):0.#},{MapY(s.Values[i]):0.#}"));
                }
                svg.AppendLine($"  <polyline fill=\"none\" stroke=\"{color}\" stroke-width=\"2\" points=\"{pts}\" />");
            }

            HashSet<int> changeSet = [.. s.ChangePointIndices];
            for (int i = 0; i < s.Values.Count; i++)
            {
                double cx = MapX(s.Entries[i]);
                double cy = MapY(s.Values[i]);
                bool isChange = changeSet.Contains(i);
                double r = isChange ? 5.5 : 3;
                string fill = isChange ? "#f59e0b" : color;
                string stroke = isChange ? "#92400e" : "none";
                string commit = s.Entries[i].Commit.Length > 8 ? s.Entries[i].Commit[..8] : s.Entries[i].Commit;
                svg.AppendLine(string.Create(CultureInfo.InvariantCulture,
                    $"  <circle cx=\"{cx:0.#}\" cy=\"{cy:0.#}\" r=\"{r:0.#}\" fill=\"{fill}\" stroke=\"{stroke}\" stroke-width=\"1.5\"><title>{Enc(s.Test)} | {Enc(s.Testbed)} v{s.SeriesVersion} | {Enc(commit)}: {Enc(RankStatistics.Format(s.Values[i]))}{(isChange ? " (change point)" : "")}</title></circle>"));
            }
        }

        // X-axis commit labels
        int step = Math.Max(1, commits.Count / 6);
        for (int i = 0; i < commits.Count; i += step)
        {
            double x = commits.Count <= 1 ? padLeft + plotW / 2 : padLeft + (plotW * i / (commits.Count - 1));
            string label = commits[i].Length > 7 ? commits[i][..7] : commits[i];
            svg.AppendLine(string.Create(CultureInfo.InvariantCulture,
                $"  <text x=\"{x:0.#}\" y=\"{height - 16:0.#}\" text-anchor=\"middle\" font-size=\"10\" fill=\"#475569\">{Enc(label)}</text>"));
        }

        svg.AppendLine("</svg>");

        // Legend
        svg.AppendLine("<div class=\"legend\">");
        for (int sIdx = 0; sIdx < seriesList.Count; sIdx++)
        {
            SeriesModel s = seriesList[sIdx];
            string color = s_palette[sIdx % s_palette.Length];
            svg.AppendLine($"  <span class=\"legend-item\"><span class=\"swatch\" style=\"background:{color}\"></span>{Enc(s.Test)} on {Enc(s.Testbed)} (v{s.SeriesVersion})</span>");
        }
        svg.AppendLine("  <span class=\"legend-item\"><span class=\"swatch\" style=\"background:#f59e0b\"></span>Change point</span>");
        svg.AppendLine("</div>");

        return svg.ToString();
    }

    private static string CommitKey(MetricHistoryEntry entry) => string.IsNullOrEmpty(entry.Commit)
        ? entry.TimestampUtc.ToString("MM-dd HH:mm", CultureInfo.InvariantCulture)
        : entry.Commit;

    private static string RenderSparklineSvg(IReadOnlyList<double> values)
    {
        if (values.Count == 0) return "";
        const double w = 100;
        const double h = 24;
        double min = values.Min();
        double max = values.Max();
        double span = Math.Abs(max - min) < 1e-9 ? 1 : max - min;

        StringBuilder pts = new();
        for (int i = 0; i < values.Count; i++)
        {
            if (i > 0) pts.Append(' ');
            double x = values.Count == 1 ? w / 2 : (w - 4) * i / (values.Count - 1) + 2;
            double y = h - 3 - ((values[i] - min) / span) * (h - 6);
            pts.Append(string.Create(CultureInfo.InvariantCulture, $"{x:0.#},{y:0.#}"));
        }

        return $"<svg width=\"{w}\" height=\"{h}\" viewBox=\"0 0 {w} {h}\" role=\"img\" aria-label=\"Sparkline\"><polyline fill=\"none\" stroke=\"#2563eb\" stroke-width=\"1.5\" points=\"{pts}\" /></svg>";
    }

    private static IReadOnlyList<IReadOnlyList<string>> ParseCompatibilityTable(string path)
    {
        string text = File.ReadAllText(path);
        if (path.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
        {
            using JsonDocument doc = JsonDocument.Parse(text);
            if (doc.RootElement.ValueKind == JsonValueKind.Array)
            {
                List<IReadOnlyList<string>> jsonRows = [];
                List<string>? headers = null;
                foreach (JsonElement item in doc.RootElement.EnumerateArray())
                {
                    if (item.ValueKind != JsonValueKind.Object) continue;
                    if (headers == null)
                    {
                        headers = [.. item.EnumerateObject().Select(p => p.Name)];
                        jsonRows.Add(headers);
                    }
                    jsonRows.Add([.. headers.Select(h => item.TryGetProperty(h, out JsonElement val) ? val.ToString() : "")]);
                }
                return jsonRows;
            }
            return [];
        }

        // Parse the first Markdown pipe table.
        List<IReadOnlyList<string>> rows = [];
        bool inTable = false;
        foreach (string rawLine in text.Split('\n'))
        {
            string line = rawLine.Trim();
            if (!line.StartsWith('|') || !line.EndsWith('|'))
            {
                if (inTable) break;
                continue;
            }

            string[] cells = [.. line.Trim('|').Split('|').Select(c => c.Trim())];
            if (cells.All(c => c.All(ch => ch is '-' or ':' or ' ')))
            {
                continue;
            }

            inTable = true;
            rows.Add(cells);
        }

        return rows;
    }

    private static void AppendHtmlHeader(StringBuilder sb, string title)
    {
        sb.AppendLine("<!DOCTYPE html>");
        sb.AppendLine("<html lang=\"en\">");
        sb.AppendLine("<head>");
        sb.AppendLine("  <meta charset=\"utf-8\" />");
        sb.AppendLine("  <meta name=\"viewport\" content=\"width=device-width, initial-scale=1\" />");
        sb.AppendLine("  <meta http-equiv=\"Content-Security-Policy\" content=\"default-src 'none'; style-src 'unsafe-inline'; img-src 'self' data:;\" />");
        sb.AppendLine($"  <title>{Enc(title)}</title>");
        sb.AppendLine("  <style>");
        sb.AppendLine("    body { font-family: system-ui, -apple-system, sans-serif; max-width: 1080px; margin: 24px auto; padding: 0 16px; color: #0f172a; background: #fff; }");
        sb.AppendLine("    h1 { font-size: 1.6rem; margin-bottom: 8px; } h2 { font-size: 1.2rem; margin-top: 28px; }");
        sb.AppendLine("    .muted { color: #475569; font-size: 0.9rem; }");
        sb.AppendLine("    .cards { display: flex; gap: 12px; flex-wrap: wrap; margin: 16px 0; }");
        sb.AppendLine("    .card { border: 1px solid #cbd5e1; border-radius: 6px; padding: 12px 16px; min-width: 140px; }");
        sb.AppendLine("    .card .label { font-size: 0.8rem; color: #475569; } .card .val { font-size: 1.4rem; font-weight: 600; }");
        sb.AppendLine("    table { width: 100%; border-collapse: collapse; margin-top: 8px; font-size: 0.9rem; }");
        sb.AppendLine("    th, td { border-bottom: 1px solid #e2e8f0; padding: 8px 10px; text-align: left; }");
        sb.AppendLine("    th { background: #f8fafc; font-weight: 600; } td.num { text-align: right; font-variant-numeric: tabular-nums; }");
        sb.AppendLine("    a { color: #2563eb; text-decoration: none; } a:hover { text-decoration: underline; }");
        sb.AppendLine("    .chart { width: 100%; height: auto; max-width: 820px; display: block; margin: 12px 0; }");
        sb.AppendLine("    .legend { display: flex; gap: 16px; flex-wrap: wrap; font-size: 0.85rem; margin-bottom: 16px; }");
        sb.AppendLine("    .legend-item { display: inline-flex; align-items: center; gap: 6px; }");
        sb.AppendLine("    .swatch { width: 12px; height: 12px; border-radius: 2px; display: inline-block; }");
        sb.AppendLine("  </style>");
        sb.AppendLine("</head>");
        sb.AppendLine("<body>");
    }

    private static void AppendHtmlFooter(StringBuilder sb)
    {
        sb.AppendLine("</body>");
        sb.AppendLine("</html>");
    }

    private static string Enc(string text) => WebUtility.HtmlEncode(text);

    private static void WriteAtomic(string path, string content)
    {
        string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temp, content, s_utf8NoBom);
            File.Move(temp, path, overwrite: true);
        }
        finally
        {
            if (File.Exists(temp)) File.Delete(temp);
        }
    }
}
