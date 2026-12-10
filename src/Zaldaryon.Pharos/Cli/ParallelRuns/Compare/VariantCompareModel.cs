using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Zaldaryon.Pharos.Metrics;

namespace Zaldaryon.Pharos.Cli.ParallelRuns.Compare;

/// <summary>Result of comparing all variants recorded in one run against a baseline variant.</summary>
internal sealed record VariantSuiteComparison(
    string BaselineVariant,
    IReadOnlyList<ComparisonResult> Comparisons)
{
    public IReadOnlyList<MetricComparison> OverBudget =>
        [.. Comparisons.SelectMany(c => c.OverBudget)];
}

/// <summary>
/// Groups variant-tagged rows from a single <see cref="ScenarioRunManifest"/> and compares every
/// candidate variant against the baseline variant using <see cref="ComparisonModel"/>.
/// </summary>
internal static class VariantCompareModel
{
    public static VariantSuiteComparison Build(
        ScenarioRunManifest manifest,
        CompareAnalysisOptions options,
        string? baselineVariant = null)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        ArgumentNullException.ThrowIfNull(options);

        List<(string Variant, ScenarioRunTest Test)> tagged = [];
        List<string> orderedVariants = [];
        HashSet<string> seen = new(StringComparer.Ordinal);

        foreach (ScenarioRunTest test in manifest.Tests)
        {
            if (test.Configuration == null || !test.Configuration.TryGetValue("variant", out string? variant) || string.IsNullOrWhiteSpace(variant))
            {
                continue;
            }

            tagged.Add((variant, test));
            if (seen.Add(variant))
            {
                orderedVariants.Add(variant);
            }
        }

        if (orderedVariants.Count == 0)
        {
            throw new InvalidOperationException(
                "No variant rows were found in the run manifest. Mark scenarios with [Variants(...)] and run them before calling 'pharos compare --variants'.");
        }

        if (orderedVariants.Count < 2)
        {
            throw new InvalidOperationException(
                $"Only one variant ('{orderedVariants[0]}') was found in the run manifest. At least two variants are required for comparison.");
        }

        string baseline = baselineVariant ?? orderedVariants[0];
        if (!seen.Contains(baseline))
        {
            throw new ArgumentException(
                $"Baseline variant '{baseline}' was not found in the run manifest. Available variants: {string.Join(", ", orderedVariants)}.",
                nameof(baselineVariant));
        }

        IReadOnlyList<ScenarioRunManifest> baselineManifests = ExpandVariantManifests(manifest, tagged.Where(t => t.Variant == baseline).Select(t => t.Test));
        List<ComparisonResult> comparisons = [];
        foreach (string candidate in orderedVariants)
        {
            if (string.Equals(candidate, baseline, StringComparison.Ordinal)) continue;
            IReadOnlyList<ScenarioRunManifest> candidateManifests = ExpandVariantManifests(manifest, tagged.Where(t => t.Variant == candidate).Select(t => t.Test));
            comparisons.Add(ComparisonModel.Build(baselineManifests, candidateManifests, $"variant:{baseline}", $"variant:{candidate}", options));
        }

        return new VariantSuiteComparison(baseline, comparisons);
    }

    public static void WriteConsole(VariantSuiteComparison suite, CompareAnalysisOptions options, TextWriter output)
    {
        output.WriteLine($"Variant comparison (baseline: {suite.BaselineVariant}, {suite.Comparisons.Count} candidate variant(s))");
        for (int i = 0; i < suite.Comparisons.Count; i++)
        {
            if (i > 0) output.WriteLine();
            output.WriteLine(new string('-', 60));
            ComparisonReport.WriteConsole(suite.Comparisons[i], options, output);
        }
    }

    public static string Markdown(VariantSuiteComparison suite)
    {
        StringBuilder sb = new();
        sb.AppendLine($"## Variant Comparison (baseline: `{suite.BaselineVariant}`)");
        foreach (ComparisonResult comparison in suite.Comparisons)
        {
            sb.AppendLine();
            sb.AppendLine($"### `{comparison.BaselineLabel}` vs `{comparison.CandidateLabel}`");
            sb.AppendLine();
            sb.AppendLine(ComparisonReport.Markdown(comparison));
        }

        return sb.ToString();
    }

    public static string Json(VariantSuiteComparison suite, CompareAnalysisOptions options, int exitCode)
    {
        var payload = new
        {
            schemaVersion = 1,
            mode = "variants",
            baselineVariant = suite.BaselineVariant,
            alpha = options.Alpha,
            minEffect = options.MinEffect,
            exitCode,
            overBudget = suite.OverBudget,
            comparisons = suite.Comparisons.Select(c => new
            {
                baseline = c.BaselineLabel,
                candidate = c.CandidateLabel,
                baselineRuns = c.BaselineRuns,
                candidateRuns = c.CandidateRuns,
                metrics = c.Metrics,
                overBudget = c.OverBudget,
                newFailures = c.Behaviour.NewFailures,
                fixedTests = c.Behaviour.Fixed,
                stillFailing = c.Behaviour.StillFailing,
            }),
        };

        return JsonSerializer.Serialize(payload, s_json);
    }

    private static IReadOnlyList<ScenarioRunManifest> ExpandVariantManifests(
        ScenarioRunManifest source,
        IEnumerable<ScenarioRunTest> variantTests)
    {
        // Group by base test FQN so each repeat ordinal becomes one synthetic run manifest for ComparisonModel.
        Dictionary<string, List<ScenarioRunTest>> perTestRuns = new(StringComparer.Ordinal);
        int maxRuns = 0;
        foreach (ScenarioRunTest test in variantTests)
        {
            if (!perTestRuns.TryGetValue(test.FullyQualifiedName, out List<ScenarioRunTest>? list))
            {
                list = [];
                perTestRuns[test.FullyQualifiedName] = list;
            }

            if (test.VariantSamples is { Count: > 0 } samples)
            {
                foreach (IReadOnlyDictionary<string, MetricSummary> sampleMetrics in samples)
                {
                    list.Add(test with
                    {
                        DisplayName = test.FullyQualifiedName,
                        Metrics = sampleMetrics,
                        VariantSamples = null,
                    });
                }
            }
            else
            {
                list.Add(test with
                {
                    DisplayName = test.FullyQualifiedName,
                    VariantSamples = null,
                });
            }

            if (list.Count > maxRuns) maxRuns = list.Count;
        }

        List<ScenarioRunManifest> manifests = new(Math.Max(1, maxRuns));
        for (int runIndex = 0; runIndex < maxRuns; runIndex++)
        {
            List<ScenarioRunTest> testsInRun = [];
            foreach (List<ScenarioRunTest> list in perTestRuns.Values)
            {
                if (runIndex < list.Count)
                {
                    testsInRun.Add(list[runIndex]);
                }
            }

            manifests.Add(source with { Tests = testsInRun });
        }

        return manifests;
    }

    private static readonly JsonSerializerOptions s_json = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };
}
