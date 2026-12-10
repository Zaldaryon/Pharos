using System.Globalization;
using Zaldaryon.Pharos.Metrics;
using Zaldaryon.Pharos.Statistics;

namespace Zaldaryon.Pharos.Variants;

/// <summary>
/// A regression threshold for comparing a metric between two variants, expressed either as a
/// relative percentage or as an absolute amount in the metric's own unit.
/// </summary>
public readonly record struct MetricBudget
{
    private MetricBudget(double value, bool isPercent)
    {
        if (!double.IsFinite(value) || value < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(value), value, "A metric budget must be a finite non-negative number.");
        }

        Value = value;
        IsPercent = isPercent;
    }

    /// <summary>Zero tolerance for regression (+0%).</summary>
    public static MetricBudget Zero => new(0, isPercent: true);

    /// <summary>The allowed worsening: a fraction when <see cref="IsPercent"/> is true, or an absolute value.</summary>
    public double Value { get; }

    /// <summary>Whether the threshold is relative to the baseline value.</summary>
    public bool IsPercent { get; }

    /// <summary>Creates a relative percentage budget, such as <c>MetricBudget.Percent(5)</c> for +5%.</summary>
    public static MetricBudget Percent(double percent) => new(percent / 100.0, isPercent: true);

    /// <summary>Creates an absolute budget in the metric's unit.</summary>
    public static MetricBudget Absolute(double amount) => new(amount, isPercent: false);

    /// <summary>Whether moving from <paramref name="baseline"/> to <paramref name="candidate"/> exceeds this budget.</summary>
    public bool IsExceeded(double baseline, double candidate, MetricDirection direction)
    {
        if (direction == MetricDirection.Neutral) return false;
        double worsening = direction == MetricDirection.LowerIsBetter ? candidate - baseline : baseline - candidate;
        if (IsPercent)
        {
            if (baseline == 0) return worsening > 0;
            return worsening / Math.Abs(baseline) > Value;
        }

        return worsening > Value;
    }

    /// <summary>Formats the budget for reports, such as <c>+5%</c>.</summary>
    public override string ToString() => IsPercent
        ? "+" + (Value * 100.0).ToString("0.##", CultureInfo.InvariantCulture) + "%"
        : RankStatistics.Format(Value);
}

/// <summary>Fluent helpers for constructing <see cref="MetricBudget"/> values.</summary>
public static class MetricBudgetExtensions
{
    /// <summary>Creates a relative percentage budget, e.g. <c>5.Percent()</c>.</summary>
    public static MetricBudget Percent(this int percent) => MetricBudget.Percent(percent);

    /// <summary>Creates a relative percentage budget, e.g. <c>2.5.Percent()</c>.</summary>
    public static MetricBudget Percent(this double percent) => MetricBudget.Percent(percent);
}
