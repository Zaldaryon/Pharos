using System.Globalization;
using System.Text;
using Zaldaryon.Pharos.Cli.ParallelRuns.History;
using Zaldaryon.Pharos.Statistics;

namespace Zaldaryon.Pharos.Cli.ParallelRuns.Compare;

/// <summary>
/// Renders the short pull request comment for a comparison: the verdict counts, behaviour changes,
/// the metrics that moved, and links. Names come from the pull request under test, so every one is
/// written as inline code, where Markdown, HTML and <c>@mentions</c> are inert.
/// </summary>
internal static class ComparisonComment
{
    private const int MaxLines = 25;
    private const int MaxName = 200;

    /// <summary>The comment body.</summary>
    /// <param name="report">The comparison, as <c>--json</c> writes it.</param>
    /// <param name="testbed">The testbed key, or null.</param>
    /// <param name="reportUrl">A link to the full report, or null.</param>
    /// <param name="dashboardUrl">The root of a <c>pharos dashboard</c> site, or null.</param>
    public static string Render(CompareReport report, string? testbed, string? reportUrl, string? dashboardUrl)
    {
        ArgumentNullException.ThrowIfNull(report);
        string? report1 = WebUrl(reportUrl);
        string? dashboard = WebUrl(dashboardUrl)?.TrimEnd('/');

        StringBuilder text = new();
        text.Append("### Pharos A/B vs ").Append(Code(report.Baseline))
            .Append(" (").Append(report.CandidateRuns.ToString(CultureInfo.InvariantCulture)).Append(" run(s) per side");
        if (!string.IsNullOrWhiteSpace(testbed)) text.Append(", ").Append(Code(testbed));
        text.Append(")\n\n");

        int Count(params MetricVerdict[] verdicts) => report.Metrics.Count(metric => verdicts.Contains(metric.Verdict));
        text.Append(CultureInfo.InvariantCulture,
            $"{Count(MetricVerdict.Regressed)} regressed, {Count(MetricVerdict.Improved)} improved, {Count(MetricVerdict.Unchanged)} unchanged, ");
        text.Append(CultureInfo.InvariantCulture,
            $"{Count(MetricVerdict.Added)} added, {Count(MetricVerdict.Removed)} removed, {Count(MetricVerdict.Changed)} changed, {Count(MetricVerdict.Inconclusive)} inconclusive.");
        if (report.OverBudget.Count > 0)
        {
            text.Append(CultureInfo.InvariantCulture, $" **{report.OverBudget.Count} over budget.**");
        }

        text.Append('\n');
        List<string> behaviour =
        [
            .. report.NewFailures.Select(change => $"new failure: {Code(change.Test)}"),
            .. report.Fixed.Select(change => $"fixed: {Code(change.Test)}"),
            .. report.Added.Select(change => $"test added: {Code(change.Test)}"),
            .. report.Vanished.Select(change => $"test removed: {Code(change.Test)}"),
        ];
        text.Append(behaviour.Count == 0 ? "Behaviour: no test outcome changed.\n" : "\n**Behaviour**\n\n");
        Lines(text, behaviour);

        Section(text, "Regressed", report.Metrics.Where(metric => metric.Verdict == MetricVerdict.Regressed || metric.OverBudget), dashboard);
        Section(text, "Improved", report.Metrics.Where(metric => metric.Verdict == MetricVerdict.Improved && !metric.OverBudget), dashboard);
        Section(text, "Changed", report.Metrics.Where(metric => metric.Verdict == MetricVerdict.Changed), dashboard);
        Section(text, "Added", report.Metrics.Where(metric => metric.Verdict == MetricVerdict.Added), null);
        Section(text, "Removed", report.Metrics.Where(metric => metric.Verdict == MetricVerdict.Removed), null);

        List<string> links = [];
        if (report1 != null) links.Add($"[Full report]({report1})");
        if (dashboard != null) links.Add($"[Dashboard]({dashboard}/index.html)");
        if (links.Count > 0) text.Append('\n').Append(string.Join(" | ", links)).Append('\n');
        return text.ToString();
    }

    private static void Section(StringBuilder text, string title, IEnumerable<MetricComparison> metrics, string? dashboard)
    {
        List<string> lines = [.. metrics.Select(metric => Line(metric, dashboard))];
        if (lines.Count == 0) return;
        text.Append("\n**").Append(title).Append("**\n\n");
        Lines(text, lines);
    }

    private static void Lines(StringBuilder text, List<string> lines)
    {
        foreach (string line in lines.Take(MaxLines)) text.Append("- ").Append(line).Append('\n');
        if (lines.Count > MaxLines)
        {
            text.Append(CultureInfo.InvariantCulture, $"- and {lines.Count - MaxLines} more in the full report\n");
        }
    }

    private static string Line(MetricComparison metric, string? dashboard)
    {
        StringBuilder line = new(Code(metric.Name));
        if (metric.Ratio is { } ratio)
        {
            line.Append(' ').Append(ratio > 0 ? "+" : "").Append((ratio * 100).ToString("0.#", CultureInfo.InvariantCulture)).Append('%');
        }
        else if (metric.Baseline is { } before && metric.Candidate is { } after)
        {
            line.Append(' ').Append(RankStatistics.Format(before)).Append(" to ").Append(RankStatistics.Format(after));
        }

        if (metric.Clock == "exact") line.Append(" (exact)");
        else if (metric.ConfidenceLow is { } low && metric.ConfidenceHigh is { } high)
        {
            line.Append(" [").Append(RankStatistics.Format(low)).Append(", ").Append(RankStatistics.Format(high)).Append(']');
        }

        if (metric.Budget != null) line.Append(", budget ").Append(metric.Budget).Append(metric.OverBudget ? " exceeded" : "");
        if (dashboard != null) line.Append(" ([trend](").Append(dashboard).Append("/metrics/").Append(DashboardCommand.SafeSlug(metric.Name)).Append(".html))");
        return line.ToString();
    }

    private static string Code(string value)
    {
        string flat = new([.. value.Select(character => char.IsControl(character) ? ' ' : character == '`' ? '\'' : character)]);
        if (flat.Length > MaxName) flat = flat[..MaxName] + "...";
        return "`" + flat + "`";
    }

    // Only an absolute web address, escaped, so it cannot end the Markdown link early.
    private static string? WebUrl(string? url) =>
        Uri.TryCreate(url, UriKind.Absolute, out Uri? parsed) && parsed.Scheme is "https" or "http"
            ? parsed.AbsoluteUri.Replace("(", "%28", StringComparison.Ordinal).Replace(")", "%29", StringComparison.Ordinal)
            : null;
}
