using Zaldaryon.Pharos.Metrics;
using Zaldaryon.Pharos.Statistics;

namespace Zaldaryon.Pharos.Cli.ParallelRuns.Compare;

/// <summary>What happened to one metric between the baseline and the candidate.</summary>
internal enum MetricVerdict
{
    /// <summary>The change is significant and in the better direction.</summary>
    Improved,

    /// <summary>The change is significant and in the worse direction.</summary>
    Regressed,

    /// <summary>A metric with no preferred direction that moved.</summary>
    Changed,

    /// <summary>No significant change, or one smaller than the minimum effect size.</summary>
    Unchanged,

    /// <summary>Too few samples, or an interval too wide to call.</summary>
    Inconclusive,

    /// <summary>Only the candidate has this metric.</summary>
    Added,

    /// <summary>Only the baseline has this metric.</summary>
    Removed,
}

/// <summary>One metric compared across the baseline and the candidate.</summary>
/// <param name="Name">The metric's name.</param>
/// <param name="Unit">Its unit as written by <see cref="MetricSummary.Unit"/>.</param>
/// <param name="Clock">Its clock, which decides whether a test is used.</param>
/// <param name="Direction">Which way is better.</param>
/// <param name="Baseline">The baseline value: the median of the per-run values for a sampled metric, the median total for an exact one.</param>
/// <param name="Candidate">The candidate's value, read the same way.</param>
/// <param name="Delta">The candidate value minus the baseline value.</param>
/// <param name="Ratio">The delta as a fraction of the baseline value; null when the baseline is zero.</param>
/// <param name="Verdict">What the comparison concluded.</param>
/// <param name="PValue">The two-sided p-value for a sampled metric; null for an exact one.</param>
/// <param name="ConfidenceLow">The low end of the bootstrap interval for the median difference; null when no interval was asked for.</param>
/// <param name="ConfidenceHigh">The high end of that interval.</param>
/// <param name="BaselineSamples">How many baseline values were collected.</param>
/// <param name="CandidateSamples">How many candidate values were collected.</param>
/// <param name="Budget">The matching budget, such as <c>+5%</c>, or null when none matched.</param>
/// <param name="OverBudget">Whether the change is worse than the budget allows.</param>
internal sealed record MetricComparison(
    string Name,
    string Unit,
    string Clock,
    string Direction,
    double? Baseline,
    double? Candidate,
    double? Delta,
    double? Ratio,
    MetricVerdict Verdict,
    double? PValue,
    double? ConfidenceLow,
    double? ConfidenceHigh,
    int BaselineSamples,
    int CandidateSamples,
    string? Budget,
    bool OverBudget);

/// <summary>How a comparison decides significance and what the budgets allow.</summary>
/// <param name="Alpha">The significance level: a p-value at or above it is unchanged.</param>
/// <param name="MinEffect">The smallest relative change worth reporting; below it a significant change is unchanged.</param>
/// <param name="BootstrapSamples">Resamples behind the confidence interval; 0 skips the interval.</param>
/// <param name="Seed">The bootstrap seed.</param>
/// <param name="Budgets">The budgets to apply, if any.</param>
internal sealed record CompareAnalysisOptions(
    double Alpha = 0.05,
    double MinEffect = 0.01,
    int BootstrapSamples = RankStatistics.DefaultBootstrapSamples,
    int Seed = RankStatistics.DefaultSeed,
    BudgetPolicy? Budgets = null);

/// <summary>The whole comparison: metrics, behaviour, and the tests that only exist on one side.</summary>
/// <param name="BaselineLabel">What the baseline was, for the report.</param>
/// <param name="CandidateLabel">What the candidate was.</param>
/// <param name="BaselineRuns">How many baseline runs were read.</param>
/// <param name="CandidateRuns">How many candidate runs were read.</param>
/// <param name="Metrics">Every metric name seen on either side, ordered by name.</param>
/// <param name="Behaviour">What changed in the test outcomes.</param>
internal sealed record ComparisonResult(
    string BaselineLabel,
    string CandidateLabel,
    int BaselineRuns,
    int CandidateRuns,
    IReadOnlyList<MetricComparison> Metrics,
    RunDiff Behaviour)
{
    /// <summary>The metrics that moved in the worse direction beyond their budget.</summary>
    public IReadOnlyList<MetricComparison> OverBudget => [.. Metrics.Where(metric => metric.OverBudget)];

    /// <summary>Whether any test changed outcome at all.</summary>
    public bool BehaviourChanged =>
        Behaviour.NewFailures.Count + Behaviour.Fixed.Count + Behaviour.Added.Count + Behaviour.Vanished.Count > 0;

    /// <summary>Whether every metric is unchanged or added, so nothing needs a second look.</summary>
    public bool Clean => !BehaviourChanged
        && Metrics.All(metric => metric.Verdict is MetricVerdict.Unchanged or MetricVerdict.Added or MetricVerdict.Removed);
}

/// <summary>
/// Builds the per-metric comparison and the behaviour change from the manifests of one or more runs
/// per side.
/// </summary>
/// <remarks>
/// A metric is aggregated by name across the tests and repeats of a side. An exact metric (a count, a
/// byte total, a tick count) adds up, so the side's value is the median of the per-run totals; a
/// sampled metric takes each run's median across the tests that recorded it, giving one value per
/// run for the rank test.
/// </remarks>
internal static class ComparisonModel
{
    /// <summary>Compares two sides.</summary>
    /// <param name="baseline">The baseline side's manifests, oldest run first.</param>
    /// <param name="candidate">The candidate side's manifests.</param>
    /// <param name="baselineLabel">What the baseline was.</param>
    /// <param name="candidateLabel">What the candidate was.</param>
    /// <param name="options">Significance, effect size and budgets.</param>
    public static ComparisonResult Build(IReadOnlyList<ScenarioRunManifest> baseline, IReadOnlyList<ScenarioRunManifest> candidate,
        string baselineLabel, string candidateLabel, CompareAnalysisOptions options)
    {
        ArgumentNullException.ThrowIfNull(baseline);
        ArgumentNullException.ThrowIfNull(candidate);
        ArgumentNullException.ThrowIfNull(options);

        Dictionary<string, SideSeries> first = Aggregate(baseline);
        Dictionary<string, SideSeries> second = Aggregate(candidate);

        List<MetricComparison> metrics = [];
        foreach (string name in first.Keys.Concat(second.Keys).Distinct(StringComparer.Ordinal).OrderBy(name => name, StringComparer.Ordinal))
        {
            bool inBaseline = first.TryGetValue(name, out SideSeries? left);
            bool inCandidate = second.TryGetValue(name, out SideSeries? right);
            if (!inBaseline) metrics.Add(Missing(name, right!, MetricVerdict.Added, options));
            else if (!inCandidate) metrics.Add(Missing(name, left!, MetricVerdict.Removed, options));
            else metrics.Add(Compare(name, left!, right!, options));
        }

        RunDiff behaviour = DiffCommand.Compare(Results(baseline), Results(candidate));
        return new ComparisonResult(baselineLabel, candidateLabel, baseline.Count, candidate.Count, metrics, behaviour);
    }

    /// <summary>The manifests' test results, for the outcome comparison.</summary>
    internal static IReadOnlyList<TrxResult> Results(IReadOnlyList<ScenarioRunManifest> manifests)
    {
        ScenarioRunManifest merged = ScenarioRunManifestWriter.Merge(manifests);
        return [.. merged.Tests.Select(test => new TrxResult(
            test.FullyQualifiedName,
            test.DisplayName,
            test.FinalOutcome ?? test.RawOutcome,
            TimeSpan.Zero,
            test.FailurePhase != null ? $"Failed in phase {test.FailurePhase}" : null,
            null)
        {
            Flaky = test.Flaky,
        })];
    }

    // One value per run, plus the shape of the metric.
    private sealed record SideSeries(string Unit, string Clock, string Direction, IReadOnlyList<double> Values, IReadOnlyList<int>? SeedIds);

    private static Dictionary<string, SideSeries> Aggregate(IReadOnlyList<ScenarioRunManifest> manifests)
    {
        Dictionary<string, (string Unit, string Clock, string Direction, List<double> Values)> collected = new(StringComparer.Ordinal);
        // Each balance scenario uses the same ordered set of seeds on every repeat.
        // Collapse repeated observations of a given seed, rather than treating repeated
        // executions of identical random streams as independent samples.
        Dictionary<string, List<double[]>> seeded = new(StringComparer.Ordinal);
        Dictionary<string, IReadOnlyList<int>?> seedIds = new(StringComparer.Ordinal);
        foreach (ScenarioRunManifest manifest in manifests)
        {
            Dictionary<string, (string Unit, string Clock, string Direction, List<double> Samples, double Total)> perRun = new(StringComparer.Ordinal);
            HashSet<string> seededInRun = new(StringComparer.Ordinal);
            foreach (ScenarioRunTest test in manifest.Tests)
            {
                if (test.Metrics == null) continue;
                foreach ((string name, MetricSummary summary) in test.Metrics)
                {
                    if (summary.Clock == "seeded")
                    {
                        if (summary.SeedSamples is not { Count: > 0 })
                            throw new InvalidDataException($"Seeded metric {name} has no samples.");
                        if (!seededInRun.Add(name))
                            throw new InvalidDataException($"Seeded metric {name} is published by multiple tests in one run.");
                        if (summary.SeedIds is { } ids && (ids.Count != summary.SeedSamples.Count || ids.Distinct().Count() != ids.Count))
                            throw new InvalidDataException($"Seeded metric {name} has invalid seed ids.");
                        if (seedIds.TryGetValue(name, out var previousIds))
                        {
                            if (!SameSeeds(previousIds, summary.SeedIds))
                                throw new InvalidDataException($"Seeded metric {name} changed its seed list across repeats.");
                        }
                        else seedIds[name] = summary.SeedIds;
                        if (!seeded.TryGetValue(name, out List<double[]>? runs))
                            seeded[name] = runs = [];
                        runs.Add(summary.SeedSamples.ToArray());
                        if (!collected.TryGetValue(name, out var definition))
                            collected[name] = (summary.Unit, summary.Clock, summary.Direction, []);
                        else if (definition.Unit != summary.Unit || definition.Clock != summary.Clock || definition.Direction != summary.Direction)
                            throw new InvalidDataException($"Seeded metric {name} changed its definition across repeats.");
                        continue;
                    }
                    if (!perRun.TryGetValue(name, out var run))
                    {
                        run = (summary.Unit, summary.Clock, summary.Direction, [], 0);
                    }
                    run.Samples.Add(summary.P50);
                    run.Total += summary.Value;
                    perRun[name] = run;
                }
            }

            foreach ((string name, var run) in perRun)
            {
                if (!collected.TryGetValue(name, out var series))
                {
                    series = (run.Unit, run.Clock, run.Direction, []);
                }
                series.Values.Add(run.Clock == "exact" ? run.Total : RankStatistics.Median(run.Samples));
                collected[name] = series;
            }
        }

        foreach ((string name, List<double[]> runs) in seeded)
        {
            if (runs.Any(run => run.Length != runs[0].Length))
                throw new InvalidDataException($"Seeded metric {name} changed its sample count across repeats.");
            for (int i = 0; i < runs[0].Length; i++)
                collected[name].Values.Add(runs.Average(run => run[i]));
        }
        return collected.ToDictionary(entry => entry.Key, entry => new SideSeries(
            entry.Value.Unit, entry.Value.Clock, entry.Value.Direction, entry.Value.Values, seedIds.GetValueOrDefault(entry.Key)), StringComparer.Ordinal);
    }

    private static MetricComparison Compare(string name, SideSeries baseline, SideSeries candidate, CompareAnalysisOptions options)
    {
        string clock = candidate.Clock;
        string unit = candidate.Unit;
        string direction = candidate.Direction;
        bool exact = clock == "exact";
        double baselineValue = clock == "seeded" ? baseline.Values.Average() : RankStatistics.Median(baseline.Values);
        double candidateValue = clock == "seeded" ? candidate.Values.Average() : RankStatistics.Median(candidate.Values);
        double delta = candidateValue - baselineValue;
        double? ratio = baselineValue == 0 ? null : delta / baselineValue;

        MetricVerdict verdict;
        double? pValue = null;
        double? low = null, high = null;
        if (exact)
        {
            verdict = VerdictFor(delta, direction);
        }
        else if (clock == "seeded")
        {
            // A contrast of matching seeds removes the between-seed variation rather than
            // pretending the repeated executions or the two sides are independent.
            if (baseline.SeedIds == null || candidate.SeedIds == null ||
                !SameSeeds(baseline.SeedIds, candidate.SeedIds) || baseline.Values.Count < 2 ||
                baseline.Unit != candidate.Unit || baseline.Clock != candidate.Clock)
            {
                verdict = MetricVerdict.Inconclusive;
            }
            else
            {
                double[] differences = baseline.Values.Zip(candidate.Values, (b, c) => c - b).ToArray();
                // Average the paired differences directly to avoid cancellation when the
                // per-seed outcomes are large relative to the change.
                delta = differences.Average();
                ratio = baselineValue == 0 ? null : delta / baselineValue;
                (pValue, low, high) = PairedMean(differences, options);
                bool significant = pValue < options.Alpha;
                bool bigEnough = baselineValue == 0 ? delta != 0 : Math.Abs(delta) / Math.Abs(baselineValue) >= options.MinEffect;
                bool intervalCrossesZero = low is { } l && high is { } h && l <= 0 && h >= 0;
                verdict = significant && bigEnough
                    ? intervalCrossesZero ? MetricVerdict.Inconclusive : VerdictFor(delta, direction)
                    : MetricVerdict.Unchanged;
            }
        }
        else
        {
            RankTest test = RankStatistics.Compare(baseline.Values, candidate.Values, options.Alpha, options.BootstrapSamples, options.Seed);
            pValue = test.PValue;
            if (!double.IsNaN(test.ConfidenceLow))
            {
                low = test.ConfidenceLow;
                high = test.ConfidenceHigh;
            }
            bool tooFew = baseline.Values.Count < 2 || candidate.Values.Count < 2;
            bool tooWide = low is { } l && high is { } h && Math.Abs(h - l) > Math.Max(Math.Abs(baselineValue), double.Epsilon);
            bool significant = test.PValue < options.Alpha;
            bool bigEnough = baselineValue == 0 ? delta != 0 : Math.Abs(delta) / Math.Abs(baselineValue) >= options.MinEffect;
            verdict = tooFew || (significant && tooWide)
                ? MetricVerdict.Inconclusive
                : significant && bigEnough ? VerdictFor(delta, direction) : MetricVerdict.Unchanged;
        }

        (string? budget, bool over) = options.Budgets?.Evaluate(name, baselineValue, candidateValue, direction) ?? (null, false);
        return new MetricComparison(name, unit, clock, direction, baselineValue, candidateValue, delta, ratio, verdict,
            pValue, low, high, baseline.Values.Count, candidate.Values.Count, budget, over);
    }

    private static bool SameSeeds(IReadOnlyList<int>? a, IReadOnlyList<int>? b) =>
        a == null ? b == null : b != null && a.SequenceEqual(b);

    // Paired randomization test of the mean difference and a paired percentile
    // bootstrap interval. Exact sign enumeration for small samples, deterministic
    // Monte Carlo with plus-one correction for larger samples.
    private static (double P, double? Low, double? High) PairedMean(double[] differences, CompareAnalysisOptions options)
    {
        double observed = Math.Abs(differences.Sum());
        bool exact = differences.Length <= 16;
        int draws = exact ? 1 << differences.Length : 10_000;
        Random random = new(options.Seed);
        int extreme = 0;
        for (int draw = 0; draw < draws; draw++)
        {
            double sum = 0;
            for (int i = 0; i < differences.Length; i++)
            {
                bool positive = exact ? (draw & (1 << i)) != 0 : random.Next(2) == 1;
                sum += positive ? differences[i] : -differences[i];
            }
            if (Math.Abs(sum) >= observed) extreme++;
        }
        double p = exact ? extreme / (double)draws : (extreme + 1d) / (draws + 1d);
        if (options.BootstrapSamples == 0) return (p, null, null);
        random = new(options.Seed);
        double[] bootstrap = new double[options.BootstrapSamples];
        for (int draw = 0; draw < bootstrap.Length; draw++)
        {
            double total = 0;
            for (int i = 0; i < differences.Length; i++) total += differences[random.Next(differences.Length)];
            bootstrap[draw] = total / differences.Length;
        }
        Array.Sort(bootstrap);
        int lo = Math.Clamp((int)Math.Ceiling(bootstrap.Length * options.Alpha / 2) - 1, 0, bootstrap.Length - 1);
        int hi = Math.Clamp((int)Math.Ceiling(bootstrap.Length * (1 - options.Alpha / 2)) - 1, 0, bootstrap.Length - 1);
        return (p, bootstrap[lo], bootstrap[hi]);
    }

    private static MetricComparison Missing(string name, SideSeries side, MetricVerdict verdict, CompareAnalysisOptions options)
    {
        double value = side.Clock == "seeded" ? side.Values.Average() : RankStatistics.Median(side.Values);
        return new MetricComparison(name, side.Unit, side.Clock, side.Direction,
            verdict == MetricVerdict.Removed ? value : null,
            verdict == MetricVerdict.Added ? value : null,
            null, null, verdict, null, null, null,
            verdict == MetricVerdict.Removed ? side.Values.Count : 0,
            verdict == MetricVerdict.Added ? side.Values.Count : 0,
            options.Budgets?.Match(name), false);
    }

    private static MetricVerdict VerdictFor(double delta, string direction)
    {
        if (delta == 0 || direction == "neutral") return delta == 0 ? MetricVerdict.Unchanged : MetricVerdict.Changed;
        bool worse = direction == "lowerIsBetter" ? delta > 0 : delta < 0;
        return worse ? MetricVerdict.Regressed : MetricVerdict.Improved;
    }
}
