using System.Globalization;
using Zaldaryon.Pharos.Metrics;
using Zaldaryon.Pharos.Metrics.History;
using Zaldaryon.Pharos.Statistics;

namespace Zaldaryon.Pharos.Performance;

/// <summary>Verdict of a <see cref="PerfBudget"/> evaluation.</summary>
public enum PerfBudgetVerdict
{
    /// <summary>The measurement is within the absolute or historical budget.</summary>
    Passed,

    /// <summary>The measurement regressed significantly beyond the allowed effect size or limit.</summary>
    Regressed,

    /// <summary>The measurement improved significantly relative to history.</summary>
    Improved,

    /// <summary>No statistically significant change, or smaller than the minimum effect size.</summary>
    Unchanged,

    /// <summary>Insufficient history or candidate samples to make a statistical call.</summary>
    Inconclusive,
}

/// <summary>Outcome of evaluating a metric against metric history or an absolute limit.</summary>
public sealed record PerfBudgetResult(
    string MetricName,
    PerfBudgetVerdict Verdict,
    bool Passed,
    double CandidateMedian,
    double? BaselineMedian,
    double? Delta,
    double? Ratio,
    double? PValue,
    double? ConfidenceLow,
    double? ConfidenceHigh,
    int HistorySamples,
    int CandidateSamples,
    string? Testbed,
    int SeriesVersion,
    string Reason)
{
    /// <inheritdoc/>
    public override string ToString()
    {
        string text = $"{MetricName} [{Verdict}]: candidate={RankStatistics.Format(CandidateMedian)}";
        if (BaselineMedian is { } baseline) text += $", baseline={RankStatistics.Format(baseline)}";
        if (Ratio is { } ratio) text += $", delta={(ratio >= 0 ? "+" : "")}{(ratio * 100).ToString("0.#", CultureInfo.InvariantCulture)}%";
        if (PValue is { } p) text += $", p={RankStatistics.Format(p)}";
        return $"{text} ({Reason})";
    }
}

/// <summary>Thrown when a <see cref="PerfBudget"/> assertion detects a regression or exceeded limit.</summary>
public sealed class PerfBudgetExceededException(PerfBudgetResult result) : Exception(result.ToString())
{
    /// <summary>The budget evaluation that failed.</summary>
    public PerfBudgetResult Result { get; } = result;
}

/// <summary>
/// Evaluates performance metrics against recent metric history using Mann-Whitney rank statistics
/// and minimum effect sizes, or against absolute limits.
/// </summary>
public static class PerfBudget
{
    /// <summary>Default significance level for history-backed Mann-Whitney checks.</summary>
    public const double DefaultAlpha = 0.05;

    /// <summary>Default minimum relative effect size (5%) required to flag a historical regression.</summary>
    public const double DefaultMinEffect = 0.05;

    /// <summary>
    /// Compares <paramref name="candidateSamples"/> against recent observations in <paramref name="against"/>
    /// for <paramref name="metricName"/>.
    /// </summary>
    public static PerfBudgetResult CheckNoRegression(
        string metricName,
        IReadOnlyList<double> candidateSamples,
        HistoryWindow against,
        MetricDirection direction = MetricDirection.LowerIsBetter,
        MetricClock clock = MetricClock.Stopwatch,
        double alpha = DefaultAlpha,
        double minEffect = DefaultMinEffect,
        int bootstrapSamples = RankStatistics.DefaultBootstrapSamples,
        int seed = RankStatistics.DefaultSeed)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(metricName);
        ArgumentNullException.ThrowIfNull(candidateSamples);
        ArgumentNullException.ThrowIfNull(against);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(alpha, 0);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(alpha, 1);
        if (!double.IsFinite(minEffect) || minEffect < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(minEffect), minEffect, "minEffect must be finite and non-negative.");
        }
        ArgumentOutOfRangeException.ThrowIfNegative(bootstrapSamples);

        for (int i = 0; i < candidateSamples.Count; i++)
        {
            if (!double.IsFinite(candidateSamples[i]))
            {
                throw new ArgumentException($"Candidate sample at index {i} is not finite.", nameof(candidateSamples));
            }
        }

        IReadOnlyList<MetricHistoryEntry> historyEntries = against.Load(metricName);
        double[] historyValues = [.. historyEntries.Select(entry => entry.RepresentativeValue)];
        // An exact metric is stored as its per-test total, so the candidate is read the same way.
        double candidateMedian = clock == MetricClock.Exact ? candidateSamples.Sum() : RankStatistics.Median(candidateSamples);

        if (candidateSamples.Count == 0)
        {
            return new PerfBudgetResult(metricName, PerfBudgetVerdict.Inconclusive, Passed: true,
                0, historyValues.Length > 0 ? RankStatistics.Median(historyValues) : null,
                null, null, null, null, null, historyValues.Length, 0, against.Testbed, against.SeriesVersion,
                "no candidate samples were provided");
        }

        if (historyValues.Length == 0)
        {
            return new PerfBudgetResult(metricName, PerfBudgetVerdict.Inconclusive, Passed: true,
                candidateMedian, null, null, null, null, null, null, 0, candidateSamples.Count,
                against.Testbed, against.SeriesVersion,
                "no prior history entries exist for this metric/testbed/version");
        }

        // Different testbeds, tests or theory rows are different series; pooling them would compare nothing.
        if (historyEntries.Select(entry => (entry.Testbed, entry.Test, entry.Row)).Distinct().Count() > 1)
        {
            return new PerfBudgetResult(metricName, PerfBudgetVerdict.Inconclusive, Passed: true,
                candidateMedian, null, null, null, null, null, null, historyValues.Length, candidateSamples.Count,
                against.Testbed, against.SeriesVersion,
                "history mixes testbeds, tests or theory rows; set testbed, test and row on the window");
        }

        double historyMedian = RankStatistics.Median(historyValues);
        double delta = candidateMedian - historyMedian;
        double? ratio = historyMedian == 0 ? null : delta / Math.Abs(historyMedian);

        if (direction == MetricDirection.Neutral)
        {
            return new PerfBudgetResult(metricName, PerfBudgetVerdict.Unchanged, Passed: true,
                candidateMedian, historyMedian, delta, ratio, null, null, null,
                historyValues.Length, candidateSamples.Count, against.Testbed, against.SeriesVersion,
                "neutral direction has no regression criterion");
        }

        bool worse = direction == MetricDirection.LowerIsBetter ? delta > 0 : delta < 0;
        bool bigEnough = historyMedian == 0
            ? delta != 0
            : Math.Abs(delta) / Math.Abs(historyMedian) >= minEffect;

        if (clock == MetricClock.Exact)
        {
            // Exact metrics are compared directly: any change counts, whatever the minimum effect.
            if (delta == 0)
            {
                return new PerfBudgetResult(metricName, PerfBudgetVerdict.Unchanged, Passed: true,
                    candidateMedian, historyMedian, delta, ratio, null, null, null,
                    historyValues.Length, candidateSamples.Count, against.Testbed, against.SeriesVersion,
                    "exact match against history median");
            }

            PerfBudgetVerdict exactVerdict = worse ? PerfBudgetVerdict.Regressed : PerfBudgetVerdict.Improved;
            return new PerfBudgetResult(metricName, exactVerdict, Passed: !worse,
                candidateMedian, historyMedian, delta, ratio, null, null, null,
                historyValues.Length, candidateSamples.Count, against.Testbed, against.SeriesVersion,
                worse ? "exact metric regressed" : "exact metric improved");
        }

        if (historyValues.Length < 2 || candidateSamples.Count < 2)
        {
            return new PerfBudgetResult(metricName, PerfBudgetVerdict.Inconclusive, Passed: true,
                candidateMedian, historyMedian, delta, ratio, null, null, null,
                historyValues.Length, candidateSamples.Count, against.Testbed, against.SeriesVersion,
                $"need at least 2 history and 2 candidate samples for Mann-Whitney (had {historyValues.Length} and {candidateSamples.Count})");
        }

        if (delta == 0 && historyValues.All(v => v == candidateMedian) && candidateSamples.All(v => v == candidateMedian))
        {
            return new PerfBudgetResult(metricName, PerfBudgetVerdict.Unchanged, Passed: true,
                candidateMedian, historyMedian, 0, 0, 1.0, 0, 0,
                historyValues.Length, candidateSamples.Count, against.Testbed, against.SeriesVersion,
                "all history and candidate samples are identical");
        }

        RankTest rank = RankStatistics.Compare(historyValues, candidateSamples, alpha, bootstrapSamples, seed);
        double? low = double.IsNaN(rank.ConfidenceLow) ? null : rank.ConfidenceLow;
        double? high = double.IsNaN(rank.ConfidenceHigh) ? null : rank.ConfidenceHigh;
        bool significant = rank.PValue < alpha;

        if (!significant || !bigEnough)
        {
            return new PerfBudgetResult(metricName, PerfBudgetVerdict.Unchanged, Passed: true,
                candidateMedian, historyMedian, delta, ratio, rank.PValue, low, high,
                historyValues.Length, candidateSamples.Count, against.Testbed, against.SeriesVersion,
                !significant
                    ? string.Create(CultureInfo.InvariantCulture, $"not statistically significant (p={RankStatistics.Format(rank.PValue)} >= {alpha})")
                    : string.Create(CultureInfo.InvariantCulture, $"effect below minimum threshold ({minEffect * 100:0.#}%)"));
        }

        PerfBudgetVerdict verdict = worse ? PerfBudgetVerdict.Regressed : PerfBudgetVerdict.Improved;
        return new PerfBudgetResult(metricName, verdict, Passed: !worse,
            candidateMedian, historyMedian, delta, ratio, rank.PValue, low, high,
            historyValues.Length, candidateSamples.Count, against.Testbed, against.SeriesVersion,
            worse ? "statistically significant regression beyond minimum effect" : "statistically significant improvement");
    }

    /// <summary>Compares a recorded <see cref="MetricSeries"/> against recent observations in <paramref name="against"/>.</summary>
    public static PerfBudgetResult CheckNoRegression(MetricSeries series, HistoryWindow against) =>
        CheckNoRegression(series, against, DefaultAlpha, DefaultMinEffect);

    /// <summary>
    /// As <see cref="CheckNoRegression(MetricSeries, HistoryWindow)"/>, with the significance level
    /// and the minimum relative effect that count as a regression.
    /// </summary>
    public static PerfBudgetResult CheckNoRegression(MetricSeries series, HistoryWindow against, double alpha, double minEffect)
    {
        ArgumentNullException.ThrowIfNull(series);
        return CheckNoRegression(series.Name, series.Samples, against, series.Direction, series.Clock, alpha, minEffect);
    }

    /// <summary>As <see cref="CheckNoRegression(string, IReadOnlyList{double}, HistoryWindow, MetricDirection, MetricClock, double, double, int, int)"/>, throwing when a regression is detected.</summary>
    public static PerfBudgetResult AssertNoRegression(
        string metricName,
        IReadOnlyList<double> candidateSamples,
        HistoryWindow against,
        MetricDirection direction = MetricDirection.LowerIsBetter,
        MetricClock clock = MetricClock.Stopwatch,
        double alpha = DefaultAlpha,
        double minEffect = DefaultMinEffect,
        int bootstrapSamples = RankStatistics.DefaultBootstrapSamples,
        int seed = RankStatistics.DefaultSeed)
    {
        PerfBudgetResult result = CheckNoRegression(metricName, candidateSamples, against, direction, clock,
            alpha, minEffect, bootstrapSamples, seed);
        return result.Passed ? result : throw new PerfBudgetExceededException(result);
    }

    /// <summary>As <see cref="CheckNoRegression(MetricSeries, HistoryWindow)"/>, throwing when a regression is detected.</summary>
    public static PerfBudgetResult AssertNoRegression(MetricSeries series, HistoryWindow against) =>
        AssertNoRegression(series, against, DefaultAlpha, DefaultMinEffect);

    /// <summary>As <see cref="CheckNoRegression(MetricSeries, HistoryWindow, double, double)"/>, throwing when a regression is detected.</summary>
    public static PerfBudgetResult AssertNoRegression(MetricSeries series, HistoryWindow against, double alpha, double minEffect)
    {
        PerfBudgetResult result = CheckNoRegression(series, against, alpha, minEffect);
        return result.Passed ? result : throw new PerfBudgetExceededException(result);
    }

    /// <summary>Checks a single measured value against an absolute budget limit.</summary>
    public static PerfBudgetResult CheckAbsolute(
        string metricName,
        double measured,
        double limit,
        MetricDirection direction = MetricDirection.LowerIsBetter)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(metricName);
        if (!double.IsFinite(measured)) throw new ArgumentOutOfRangeException(nameof(measured), measured, "Measured value must be finite.");
        if (!double.IsFinite(limit)) throw new ArgumentOutOfRangeException(nameof(limit), limit, "Limit must be finite.");

        bool passed = direction switch
        {
            MetricDirection.LowerIsBetter => measured <= limit,
            MetricDirection.HigherIsBetter => measured >= limit,
            MetricDirection.Neutral => true,
            _ => throw new ArgumentOutOfRangeException(nameof(direction), direction, null),
        };

        double delta = measured - limit;
        double? ratio = limit == 0 ? null : delta / Math.Abs(limit);
        return new PerfBudgetResult(
            metricName,
            passed ? PerfBudgetVerdict.Passed : PerfBudgetVerdict.Regressed,
            passed,
            measured,
            limit,
            delta,
            ratio,
            PValue: null,
            ConfidenceLow: null,
            ConfidenceHigh: null,
            HistorySamples: 0,
            CandidateSamples: 1,
            Testbed: null,
            SeriesVersion: 1,
            passed
                ? string.Create(CultureInfo.InvariantCulture, $"within absolute limit {RankStatistics.Format(limit)}")
                : string.Create(CultureInfo.InvariantCulture, $"exceeded absolute limit {RankStatistics.Format(limit)}"));
    }

    /// <summary>As <see cref="CheckAbsolute"/>, throwing when the value exceeds the limit.</summary>
    public static PerfBudgetResult AssertAbsolute(
        string metricName,
        double measured,
        double limit,
        MetricDirection direction = MetricDirection.LowerIsBetter)
    {
        PerfBudgetResult result = CheckAbsolute(metricName, measured, limit, direction);
        return result.Passed ? result : throw new PerfBudgetExceededException(result);
    }
}
