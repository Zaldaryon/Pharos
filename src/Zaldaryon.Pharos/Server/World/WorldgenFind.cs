using System.Globalization;
using System.Text;
using Vintagestory.API.MathTools;
using Zaldaryon.Pharos.Metrics;

namespace Zaldaryon.Pharos.Server;

/// <summary>
/// Matching blocks discovered by <see cref="ServerWorldgenDriver.Find(string, WorldgenArea, int)"/>.
/// </summary>
public sealed class FindResult : IMetricSource
{
    private readonly string _defaultMetricKey;

    internal FindResult(
        string pattern,
        WorldgenArea area,
        int count,
        IReadOnlyList<BlockPos> positions,
        IReadOnlyDictionary<string, int> countsByCode)
    {
        Pattern = pattern;
        Area = area;
        Count = count;
        Positions = positions;
        CountsByCode = countsByCode;
        _defaultMetricKey = NormalizeMetricKey(pattern);
    }

    /// <summary>The wildcard pattern that was searched.</summary>
    public string Pattern { get; }

    /// <summary>The chunk-column area that was scanned.</summary>
    public WorldgenArea Area { get; }

    /// <summary>Total number of matching blocks found in <see cref="Area"/>.</summary>
    public int Count { get; }

    /// <summary>
    /// Matching block positions in deterministic column and <c>(y, z, x)</c> order,
    /// capped by <c>maxPositions</c> if one was supplied.
    /// </summary>
    public IReadOnlyList<BlockPos> Positions { get; }

    /// <summary>Counts grouped by full block asset code (for example <c>game:ore-nativecopper-granite</c>).</summary>
    public IReadOnlyDictionary<string, int> CountsByCode { get; }

    /// <summary>Mean matching blocks per chunk column in <see cref="Area"/>.</summary>
    public double DensityPerColumn => Area.ColumnCount > 0 ? (double)Count / Area.ColumnCount : 0.0;

    /// <summary>
    /// Exact feature count and per-column density metrics under <c>worldgen.feature.&lt;key&gt;.*</c>,
    /// ready for <c>pharos compare</c>.
    /// </summary>
    public IReadOnlyList<MetricReading> Metrics() => Metrics(null);

    /// <summary>
    /// Exact feature count and per-column density metrics under <c>worldgen.feature.&lt;key&gt;.*</c>.
    /// </summary>
    /// <param name="metricKey">Optional custom metric key segment; defaults to a sanitized form of <see cref="Pattern"/>.</param>
    public IReadOnlyList<MetricReading> Metrics(string? metricKey)
    {
        string key = string.IsNullOrWhiteSpace(metricKey) ? _defaultMetricKey : NormalizeMetricKey(metricKey);
        return
        [
            new MetricReading($"worldgen.feature.{key}.count", Count, MetricUnit.Count,
                MetricDirection.Neutral, MetricClock.Exact),
            new MetricReading($"worldgen.feature.{key}.per_column", DensityPerColumn, MetricUnit.Count,
                MetricDirection.Neutral, MetricClock.Exact),
        ];
    }

    /// <summary>Publishes this result's feature metrics into the current scenario; a no-op outside one.</summary>
    public void Publish(string? metricKey = null) =>
        Zaldaryon.Pharos.Metrics.Metrics.Publish(Metrics(metricKey));

    /// <inheritdoc/>
    public override string ToString() => string.Create(CultureInfo.InvariantCulture,
        $"{Pattern} in {Area}: {Count} blocks ({DensityPerColumn:F2}/column across {CountsByCode.Count} codes)");

    internal static string NormalizeMetricKey(string raw)
    {
        StringBuilder builder = new(raw.Length);
        bool lastSeparator = false;
        foreach (char ch in raw)
        {
            char lower = char.ToLowerInvariant(ch);
            if ((lower >= 'a' && lower <= 'z') || (lower >= '0' && lower <= '9'))
            {
                builder.Append(lower);
                lastSeparator = false;
            }
            else if (lower is ':' or '-' or '_' or '/' or '.')
            {
                if (builder.Length > 0 && !lastSeparator)
                {
                    builder.Append('_');
                    lastSeparator = true;
                }
            }
        }

        while (builder.Length > 0 && builder[^1] == '_') builder.Length--;
        return builder.Length > 0 ? builder.ToString() : "feature";
    }
}

/// <summary>
/// Linear-time, non-backtracking glob matcher supporting <c>*</c> and <c>?</c> without regular expressions.
/// </summary>
internal static class WildcardMatcher
{
    /// <summary>
    /// Matches <paramref name="pattern"/> against a Vintage Story asset code (case-insensitive ordinal).
    /// A pattern without a domain prefix (no <c>:</c>) matches either the full code or the path after <c>:</c>.
    /// </summary>
    internal static bool MatchesBlockCode(string pattern, string fullCode)
    {
        if (Match(pattern, fullCode)) return true;
        if (!pattern.Contains(':', StringComparison.Ordinal))
        {
            int colon = fullCode.IndexOf(':');
            if (colon >= 0 && Match(pattern.AsSpan(), fullCode.AsSpan(colon + 1))) return true;
        }

        return false;
    }

    /// <summary>Iterative O(n*m) worst-case glob match with zero heap allocations.</summary>
    internal static bool Match(string pattern, string text) => Match(pattern.AsSpan(), text.AsSpan());

    internal static bool Match(ReadOnlySpan<char> pattern, ReadOnlySpan<char> text)
    {
        int p = 0;
        int t = 0;
        int starPattern = -1;
        int starText = -1;

        while (t < text.Length)
        {
            if (p < pattern.Length && (pattern[p] == '?' || char.ToLowerInvariant(pattern[p]) == char.ToLowerInvariant(text[t])))
            {
                p++;
                t++;
            }
            else if (p < pattern.Length && pattern[p] == '*')
            {
                starPattern = p++;
                starText = t;
            }
            else if (starPattern >= 0)
            {
                p = starPattern + 1;
                t = ++starText;
            }
            else
            {
                return false;
            }
        }

        while (p < pattern.Length && pattern[p] == '*') p++;
        return p == pattern.Length;
    }
}
