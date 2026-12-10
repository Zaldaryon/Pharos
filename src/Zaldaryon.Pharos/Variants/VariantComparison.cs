using System.Diagnostics;
using System.Globalization;
using System.Text;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Zaldaryon.Pharos.Core;
using Zaldaryon.Pharos.Events;
using Zaldaryon.Pharos.Metrics;
using Zaldaryon.Pharos.Network;
using Zaldaryon.Pharos.Performance;
using Zaldaryon.Pharos.Server;
using Zaldaryon.Pharos.Statistics;

namespace Zaldaryon.Pharos.Variants;

/// <summary>The statistical or exact verdict for a single metric across two variants.</summary>
public enum VariantVerdict
{
    /// <summary>Significant improvement.</summary>
    Improved,
    /// <summary>Significant regression.</summary>
    Regressed,
    /// <summary>A neutral metric moved.</summary>
    Changed,
    /// <summary>No significant change, or smaller than minimum effect size.</summary>
    Unchanged,
    /// <summary>Too few samples or confidence interval too wide.</summary>
    Inconclusive,
    /// <summary>Metric exists only in variant B.</summary>
    Added,
    /// <summary>Metric exists only in variant A.</summary>
    Removed,
}

/// <summary>Per-metric comparison verdict between two variants.</summary>
public sealed record VariantMetricVerdict(
    string Name,
    MetricUnit Unit,
    MetricClock Clock,
    MetricDirection Direction,
    double? Baseline,
    double? Candidate,
    double? Delta,
    double? Ratio,
    VariantVerdict Verdict,
    double? PValue,
    double? ConfidenceLow,
    double? ConfidenceHigh,
    int BaselineSamples,
    int CandidateSamples)
{
    /// <summary>
    /// Returns true when the metric did not regress past <paramref name="budget"/>.
    /// Exact metrics are checked directly against <paramref name="budget"/>; sampled metrics fail
    /// when statistically regressed and beyond <paramref name="budget"/> (or when moving worse
    /// beyond <paramref name="budget"/> for single-sample exact/neutral checks).
    /// </summary>
    public bool NotRegressed(MetricBudget budget)
    {
        if (Direction == MetricDirection.Neutral) return true;
        if (Verdict is VariantVerdict.Added or VariantVerdict.Removed or VariantVerdict.Improved or VariantVerdict.Unchanged)
        {
            return true;
        }

        if (Baseline is not { } baseline || Candidate is not { } candidate)
        {
            return true;
        }

        if (Clock == MetricClock.Exact)
        {
            return !budget.IsExceeded(baseline, candidate, Direction);
        }

        // For sampled metrics, only flag a regression when the rank test calls it regressed AND
        // the magnitude exceeds the budget.
        return Verdict != VariantVerdict.Regressed || !budget.IsExceeded(baseline, candidate, Direction);
    }
}

/// <summary>Configuration for <see cref="VariantComparison.CompareAsync(Func{Task}, Func{Task}, int, VariantCompareOptions?, CancellationToken)"/>.</summary>
public sealed record VariantCompareOptions
{
    /// <summary>Display label for variant A (baseline).</summary>
    public string LabelA { get; init; } = "a";

    /// <summary>Display label for variant B (candidate).</summary>
    public string LabelB { get; init; } = "b";

    /// <summary>Whether to interleave runs in balanced pairs (A, B, B, A, ...).</summary>
    public bool Interleave { get; init; } = true;

    /// <summary>Automatic metric collectors to run during each variant invocation.</summary>
    public Metric CollectMetrics { get; init; } = Metric.Tick | Metric.World | Metric.Memory | Metric.Network;

    /// <summary>Whether to capture server state hashes during each run when a server is present.</summary>
    public bool CaptureStateHash { get; init; } = true;

    /// <summary>Optional block region for state hashing. When null, only entities and players are hashed.</summary>
    public Cuboidi? StateHashRegion { get; init; }

    /// <summary>State hash parts to record. Defaults to Entities | Players unless <see cref="StateHashRegion"/> is set.</summary>
    public StateHashParts? StateHashParts { get; init; }

    /// <summary>Whether to record game events during each run when a server or client is present.</summary>
    public bool CaptureEvents { get; init; } = true;

    /// <summary>Whether to snapshot loaded entity counts by code at the end of each run.</summary>
    public bool CaptureEntities { get; init; } = true;

    /// <summary>Whether to snapshot mod network channel packet/byte counts on the client.</summary>
    public bool CaptureNetwork { get; init; } = true;

    /// <summary>Optional callback to capture a framebuffer snapshot at the end of each run.</summary>
    public Func<CancellationToken, Task<FramebufferSnapshot?>>? CaptureFrameAsync { get; init; }

    /// <summary>Visual comparison tolerance when <see cref="CaptureFrameAsync"/> is set.</summary>
    public float FrameTolerance { get; init; } = 0.01f;

    /// <summary>Optional rollback callback invoked between runs.</summary>
    public Func<CancellationToken, Task>? RollbackAsync { get; init; }

    /// <summary>Optional server host for automatic collectors, state hash, events, and entity counts.</summary>
    public EmbeddedServerHost? Server { get; init; }

    /// <summary>Optional client host for automatic collectors, events, and network capture.</summary>
    public HeadlessClient? Client { get; init; }

    /// <summary>Significance level for Mann-Whitney U tests.</summary>
    public double Alpha { get; init; } = 0.05;

    /// <summary>Minimum relative change required to report a sampled metric change.</summary>
    public double MinEffect { get; init; } = 0.01;

    /// <summary>Bootstrap resamples for median-difference confidence intervals; 0 disables intervals.</summary>
    public int BootstrapSamples { get; init; } = RankStatistics.DefaultBootstrapSamples;

    /// <summary>Deterministic bootstrap seed.</summary>
    public int Seed { get; init; } = RankStatistics.DefaultSeed;
}

/// <summary>The complete metric and behavioural result of an in-run variant comparison.</summary>
public sealed class VariantComparisonResult
{
    private readonly Dictionary<string, VariantMetricVerdict> _byName;

    internal VariantComparisonResult(
        string labelA,
        string labelB,
        int repeats,
        IReadOnlyList<VariantMetricVerdict> metrics,
        StateHashDivergence? firstDifferingTick,
        EventDiff events,
        EntityDiff entities,
        NetworkDiff network,
        FrameDiff? frame)
    {
        LabelA = labelA;
        LabelB = labelB;
        Repeats = repeats;
        Metrics = metrics;
        _byName = metrics.ToDictionary(m => m.Name, StringComparer.Ordinal);
        FirstDifferingTick = firstDifferingTick;
        Events = events;
        Entities = entities;
        Network = network;
        Frame = frame;
    }

    /// <summary>Label of variant A (baseline).</summary>
    public string LabelA { get; }

    /// <summary>Label of variant B (candidate).</summary>
    public string LabelB { get; }

    /// <summary>Number of repeats run per variant.</summary>
    public int Repeats { get; }

    /// <summary>All compared metrics, sorted by name.</summary>
    public IReadOnlyList<VariantMetricVerdict> Metrics { get; }

    /// <summary>Metrics present only in variant B.</summary>
    public IReadOnlyList<VariantMetricVerdict> AddedMetrics => [.. Metrics.Where(m => m.Verdict == VariantVerdict.Added)];

    /// <summary>Metrics present only in variant A.</summary>
    public IReadOnlyList<VariantMetricVerdict> RemovedMetrics => [.. Metrics.Where(m => m.Verdict == VariantVerdict.Removed)];

    /// <summary>Metrics that statistically regressed.</summary>
    public IReadOnlyList<VariantMetricVerdict> RegressedMetrics => [.. Metrics.Where(m => m.Verdict == VariantVerdict.Regressed)];

    /// <summary>Metrics that statistically improved.</summary>
    public IReadOnlyList<VariantMetricVerdict> ImprovedMetrics => [.. Metrics.Where(m => m.Verdict == VariantVerdict.Improved)];

    /// <summary>First tick where server state hashes diverged between A and B, or null when identical or not captured.</summary>
    public StateHashDivergence? FirstDifferingTick { get; }

    /// <summary>Recorded event differences between A and B.</summary>
    public EventDiff Events { get; }

    /// <summary>Entity population differences between A and B.</summary>
    public EntityDiff Entities { get; }

    /// <summary>Mod network channel and packet differences between A and B.</summary>
    public NetworkDiff Network { get; }

    /// <summary>Visual frame diff when frame capture was enabled, or null otherwise.</summary>
    public FrameDiff? Frame { get; }

    /// <summary>Whether any behavioural difference (state hash, events, entities, network, or frame) was observed.</summary>
    public bool HasBehaviouralDiff =>
        FirstDifferingTick != null
        || !Events.IsEmpty
        || !Entities.IsEmpty
        || !Network.IsEmpty
        || (Frame is { IsSimilar: false });

    /// <summary>Returns all metrics matching an exact name or glob pattern (<c>*</c>, <c>?</c>).</summary>
    public IReadOnlyList<VariantMetricVerdict> MetricsMatching(string nameOrPattern)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(nameOrPattern);
        if (_byName.TryGetValue(nameOrPattern, out VariantMetricVerdict? exact))
        {
            return [exact];
        }

        return [.. Metrics.Where(m => VariantGlob.IsMatch(nameOrPattern, m.Name, StringComparison.Ordinal))];
    }

    /// <summary>Tries to look up a metric by exact name or glob pattern.</summary>
    public bool TryGetMetric(string nameOrPattern, out VariantMetricVerdict? verdict)
    {
        IReadOnlyList<VariantMetricVerdict> matches = MetricsMatching(nameOrPattern);
        if (matches.Count == 0)
        {
            verdict = null;
            return false;
        }

        verdict = matches.Count == 1 ? matches[0] : SelectMostSevere(matches);
        return true;
    }

    /// <summary>
    /// Looks up a metric by exact name or glob pattern (such as <c>tick.modsystem.mymod:*</c>).
    /// When a pattern matches multiple metrics, returns the most regressed verdict among them.
    /// </summary>
    /// <exception cref="KeyNotFoundException">No metric matched <paramref name="nameOrPattern"/>.</exception>
    public VariantMetricVerdict Metric(string nameOrPattern)
    {
        if (TryGetMetric(nameOrPattern, out VariantMetricVerdict? verdict) && verdict != null)
        {
            return verdict;
        }

        string available = Metrics.Count == 0 ? "(none)" : string.Join(", ", Metrics.Select(m => m.Name));
        throw new KeyNotFoundException($"No metric matched '{nameOrPattern}'. Recorded metrics: {available}.");
    }

    /// <summary>Renders a Markdown report of metrics and behavioural diffs, suitable for assertion messages.</summary>
    public string ToMarkdown()
    {
        StringBuilder sb = new();
        sb.AppendLine($"### Variant Comparison: {LabelA} vs {LabelB} ({Repeats} repeat(s))");
        sb.AppendLine();
        if (Metrics.Count == 0)
        {
            sb.AppendLine("No metrics were recorded.");
        }
        else
        {
            sb.AppendLine($"| Metric | {LabelA} | {LabelB} | Delta | 95% CI | Verdict |");
            sb.AppendLine("|---|---|---|---|---|---|");
            foreach (VariantMetricVerdict m in Metrics)
            {
                string baseText = m.Baseline is { } b ? RankStatistics.Format(b) : "-";
                string candText = m.Candidate is { } c ? RankStatistics.Format(c) : "-";
                string deltaText = FormatDelta(m);
                string ciText = m.Clock == MetricClock.Exact
                    ? "exact"
                    : m.ConfidenceLow is { } low && m.ConfidenceHigh is { } high
                        ? $"[{RankStatistics.Format(low)}, {RankStatistics.Format(high)}]"
                        : "";
                string verdictText = m.Verdict.ToString().ToLowerInvariant();
                if (m.PValue is { } p) verdictText += $" (p={RankStatistics.Format(p)})";
                sb.AppendLine($"| {m.Name} | {baseText} | {candText} | {deltaText} | {ciText} | {verdictText} |");
            }
        }

        if (HasBehaviouralDiff)
        {
            sb.AppendLine();
            sb.AppendLine("**Behavioural diffs:**");
            if (FirstDifferingTick is { } div)
            {
                sb.AppendLine($"- State hash: {div.Kind} at sample {div.Index} (tick {div.Tick}, parts: {(div.Parts.Count == 0 ? "length" : string.Join(", ", div.Parts))})");
            }
            if (!Events.IsEmpty) sb.AppendLine($"- Events: {Events.Summary(LabelA, LabelB)}");
            if (!Entities.IsEmpty) sb.AppendLine($"- Entities: {Entities.Summary(LabelA, LabelB)}");
            if (!Network.IsEmpty) sb.AppendLine($"- Network: {Network.Summary(LabelA, LabelB)}");
            if (Frame is { IsSimilar: false }) sb.AppendLine($"- Frame: {Frame.Summary()}");
        }

        return sb.ToString();
    }

    private static VariantMetricVerdict SelectMostSevere(IReadOnlyList<VariantMetricVerdict> matches) =>
        matches
            .OrderByDescending(m => m.Verdict switch
            {
                VariantVerdict.Regressed => 5,
                VariantVerdict.Changed => 4,
                VariantVerdict.Inconclusive => 3,
                VariantVerdict.Removed => 2,
                VariantVerdict.Added => 2,
                VariantVerdict.Unchanged => 1,
                VariantVerdict.Improved => 0,
                _ => 0,
            })
            .ThenByDescending(m => Math.Abs(m.Ratio ?? m.Delta ?? 0))
            .First();

    private static string FormatDelta(VariantMetricVerdict metric)
    {
        if (metric.Delta is not { } delta) return "";
        if (delta == 0) return metric.Ratio is null ? "0" : "0%";
        if (metric.Ratio is not { } ratio) return (delta > 0 ? "+" : "") + RankStatistics.Format(delta);
        return (delta > 0 ? "+" : "") + (ratio * 100.0).ToString("0.#", CultureInfo.InvariantCulture) + "%";
    }
}

/// <summary>
/// Runs in-process A/B comparisons between two delegates or <see cref="IVariant"/> instances with
/// interleaving, rollback, per-metric rank statistics, and behavioural diffs.
/// </summary>
public static class VariantComparison
{
    /// <summary>Runs <paramref name="a"/> and <paramref name="b"/> <paramref name="repeat"/> times each and compares metrics and behaviour.</summary>
    public static Task<VariantComparisonResult> CompareAsync(
        Action a,
        Action b,
        int repeat = 5,
        VariantCompareOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(a);
        ArgumentNullException.ThrowIfNull(b);
        return CompareAsync(() => { a(); return Task.CompletedTask; }, () => { b(); return Task.CompletedTask; }, repeat, options, cancellationToken);
    }

    /// <summary>Runs <paramref name="a"/> and <paramref name="b"/> <paramref name="repeat"/> times each and compares metrics and behaviour.</summary>
    public static async Task<VariantComparisonResult> CompareAsync(
        Func<Task> a,
        Func<Task> b,
        int repeat = 5,
        VariantCompareOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(a);
        ArgumentNullException.ThrowIfNull(b);
        ArgumentOutOfRangeException.ThrowIfLessThan(repeat, 1);

        VariantCompareOptions opts = options ?? new VariantCompareOptions();
        IReadOnlyList<(string Variant, int RepeatIndex)> schedule = VariantSchedule.Build([opts.LabelA, opts.LabelB], repeat, opts.Interleave);

        List<RunCapture> capturesA = new(repeat);
        List<RunCapture> capturesB = new(repeat);

        for (int i = 0; i < schedule.Count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (i > 0 && opts.RollbackAsync != null)
            {
                await opts.RollbackAsync(cancellationToken).ConfigureAwait(false);
            }

            (string side, _) = schedule[i];
            bool isA = string.Equals(side, opts.LabelA, StringComparison.Ordinal);
            RunCapture capture = await ExecuteSingleRunAsync(side, isA ? a : b, opts, cancellationToken).ConfigureAwait(false);
            if (isA) capturesA.Add(capture);
            else capturesB.Add(capture);
        }

        return Analyze(opts, repeat, capturesA, capturesB);
    }

    /// <summary>Runs <paramref name="body"/> under <paramref name="variantA"/> and <paramref name="variantB"/> with rollback between runs.</summary>
    public static Task<VariantComparisonResult> CompareAsync(
        IVariant variantA,
        IVariant variantB,
        Func<Task> body,
        int repeat = 5,
        VariantCompareOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(variantA);
        ArgumentNullException.ThrowIfNull(variantB);
        ArgumentNullException.ThrowIfNull(body);

        VariantCompareOptions opts = options ?? new VariantCompareOptions();
        return CompareAsync(
            a: () => RunWithVariantAsync(opts.LabelA, variantA, body, opts, cancellationToken),
            b: () => RunWithVariantAsync(opts.LabelB, variantB, body, opts, cancellationToken),
            repeat: repeat,
            options: opts,
            cancellationToken: cancellationToken);
    }

    private static async Task RunWithVariantAsync(
        string name,
        IVariant variant,
        Func<Task> body,
        VariantCompareOptions opts,
        CancellationToken ct)
    {
        VariantContext ctx = new(name, opts.Server, opts.Client);
        await variant.ApplyAsync(ctx, ct).ConfigureAwait(false);
        try
        {
            await body().ConfigureAwait(false);
        }
        finally
        {
            await variant.RevertAsync(ctx, ct).ConfigureAwait(false);
        }
    }

    private static async Task<RunCapture> ExecuteSingleRunAsync(
        string label,
        Func<Task> body,
        VariantCompareOptions opts,
        CancellationToken ct)
    {
        MetricsCollector collector = new();
        using IDisposable metricScope = Metrics.Metrics.BeginScope(collector);

        EmbeddedServerHost? server = opts.Server is { IsRunning: true } runningServer ? runningServer : null;
        HeadlessClient? client = opts.Client;

        long allocatedStart = opts.CollectMetrics.HasFlag(Metric.Memory) ? GC.GetTotalAllocatedBytes(precise: true) : 0;
        long modNetMark = client is { IsEngineMode: true } ? client.ModNetwork.Mark() : 0;

        ServerTickCollector? tickCollector = null;
        bool tickStarted = false;
        if (opts.CollectMetrics.HasFlag(Metric.Tick) && server != null)
        {
            try
            {
                server.RunOnGameThread(() =>
                {
                    tickCollector = new ServerTickCollector(1024);
                    tickCollector.Open();
                    tickStarted = true;
                });
            }
            catch (InvalidOperationException)
            {
                // Another collector owns the tick hooks.
            }
        }

        StateHashRecording? stateHashes = null;
        if (opts.CaptureStateHash && server != null)
        {
            StateHashParts parts = opts.StateHashParts ?? (opts.StateHashRegion != null
                ? StateHashParts.All
                : StateHashParts.Entities | StateHashParts.Players);
            if (parts != StateHashParts.None)
            {
                stateHashes = server.StateHash.Record(opts.StateHashRegion, new StateHashOptions { Parts = parts });
            }
        }

        ServerEventLog? serverEvents = opts.CaptureEvents && server != null ? server.Events.Record() : null;
        long baseStep = server?.TickCount ?? 0;

        Stopwatch wall = Stopwatch.StartNew();
        try
        {
            await body().ConfigureAwait(false);
        }
        finally
        {
            wall.Stop();

            if (tickStarted && server is { IsRunning: true })
            {
                try
                {
                    (TimingStats ticks, IReadOnlyDictionary<string, IReadOnlyList<double>> systems, IReadOnlyDictionary<string, IReadOnlyList<double>> listeners)? measured =
                        server.RunOnGameThread(() =>
                        {
                            if (tickCollector == null) return ((TimingStats, IReadOnlyDictionary<string, IReadOnlyList<double>>, IReadOnlyDictionary<string, IReadOnlyList<double>>)?)null;
                            var result = (tickCollector.Ticks(), tickCollector.SystemTimes(), tickCollector.ListenerTimes());
                            ServerTickCollector.Close();
                            tickStarted = false;
                            return result;
                        });
                    if (measured is { } m)
                    {
                        foreach (TimeSpan tick in m.ticks.Samples)
                        {
                            collector.Record("server.tick.ms", tick.TotalMilliseconds, MetricUnit.Milliseconds, MetricDirection.LowerIsBetter, MetricClock.Tick);
                        }
                        collector.Count("server.ticks", m.ticks.Count);
                        foreach ((string name, IReadOnlyList<double> samples) in m.systems)
                        {
                            foreach (double ms in samples)
                            {
                                collector.Record($"tick.system.{name}.ms", ms, MetricUnit.Milliseconds, MetricDirection.LowerIsBetter, MetricClock.Tick);
                            }
                        }
                        foreach ((string name, IReadOnlyList<double> samples) in m.listeners)
                        {
                            foreach (double ms in samples)
                            {
                                collector.Record($"tick.listener.{name}.ms", ms, MetricUnit.Milliseconds, MetricDirection.LowerIsBetter, MetricClock.Tick);
                            }
                        }
                    }
                }
                catch
                {
                    if (tickStarted)
                    {
                        try { server.RunOnGameThread(ServerTickCollector.Close); } catch { /* best effort */ }
                    }
                }
            }

            stateHashes?.Dispose();
            serverEvents?.Dispose();
        }

        if (opts.CollectMetrics.HasFlag(Metric.Memory))
        {
            long allocated = GC.GetTotalAllocatedBytes(precise: true) - allocatedStart;
            collector.Bytes("memory.allocated.bytes", allocated, MetricDirection.LowerIsBetter);
        }

        Dictionary<string, int> entities = new(StringComparer.Ordinal);
        if (opts.CaptureEntities && server is { IsRunning: true })
        {
            entities = server.RunOnGameThread(() =>
            {
                Dictionary<string, int> byCode = new(StringComparer.Ordinal);
                ICoreServerAPI api = server.Api;
                foreach (Entity entity in api.World.LoadedEntities.Values)
                {
                    string code = entity.Code?.ToString() ?? "unknown";
                    byCode[code] = byCode.TryGetValue(code, out int seen) ? seen + 1 : 1;
                }

                return byCode;
            });

            if (opts.CollectMetrics.HasFlag(Metric.World))
            {
                collector.Count("world.entities", entities.Values.Sum());
                foreach ((string code, int count) in entities)
                {
                    collector.Count($"world.entity.{code}", count);
                }
            }
        }

        Dictionary<string, (int Packets, long Bytes)> channels = new(StringComparer.Ordinal);
        if ((opts.CaptureNetwork || opts.CollectMetrics.HasFlag(Metric.Network)) && client is { IsEngineMode: true })
        {
            IReadOnlyList<ModMessage> messages = [.. client.ModNetwork.Messages().Where(m => m.Sequence > modNetMark)];
            foreach (IGrouping<string, ModMessage> group in messages.GroupBy(m => m.Channel, StringComparer.Ordinal))
            {
                int packets = group.Count();
                long bytes = group.Sum(m => m.Data.LongLength);
                channels[group.Key] = (packets, bytes);
                if (opts.CollectMetrics.HasFlag(Metric.Network))
                {
                    collector.Count($"net.channel.{group.Key}.packets", packets, MetricDirection.LowerIsBetter);
                    collector.Bytes($"net.channel.{group.Key}.bytes", bytes, MetricDirection.LowerIsBetter);
                }
            }
        }

        FramebufferSnapshot? frame = opts.CaptureFrameAsync != null
            ? await opts.CaptureFrameAsync(ct).ConfigureAwait(false)
            : null;

        IReadOnlyList<RecordedEventSummary> events = serverEvents != null
            ? [.. serverEvents.All.Select(record => RecordedEventSummary.From(record, baseStep))]
            : [];

        StateHashFile? hashFile = stateHashes != null ? StateHashFile.Parse(stateHashes.ToJson()) : null;

        return new RunCapture(label, collector.Snapshot(), hashFile, events, entities, channels, frame);
    }

    internal static VariantComparisonResult Analyze(
        VariantCompareOptions opts,
        int repeat,
        IReadOnlyList<RunCapture> capturesA,
        IReadOnlyList<RunCapture> capturesB)
    {
        Dictionary<string, SideMetricSeries> sideA = AggregateMetrics(capturesA);
        Dictionary<string, SideMetricSeries> sideB = AggregateMetrics(capturesB);

        List<VariantMetricVerdict> verdicts = [];
        foreach (string name in sideA.Keys.Concat(sideB.Keys).Distinct(StringComparer.Ordinal).OrderBy(n => n, StringComparer.Ordinal))
        {
            bool inA = sideA.TryGetValue(name, out SideMetricSeries? left);
            bool inB = sideB.TryGetValue(name, out SideMetricSeries? right);
            if (!inA)
            {
                verdicts.Add(MissingMetric(name, right!, VariantVerdict.Added));
            }
            else if (!inB)
            {
                verdicts.Add(MissingMetric(name, left!, VariantVerdict.Removed));
            }
            else
            {
                verdicts.Add(CompareMetric(name, left!, right!, opts));
            }
        }

        StateHashDivergence? stateDiff = null;
        if (capturesA.Count > 0 && capturesB.Count > 0 && capturesA[0].StateHashes is { } hashA && capturesB[0].StateHashes is { } hashB)
        {
            // Normalize start ticks by comparing sample-by-sample with aligned tick offsets.
            StateHashFile normalizedA = NormalizeTicks(hashA);
            StateHashFile normalizedB = NormalizeTicks(hashB);
            stateDiff = StateHashFile.Compare(normalizedA, normalizedB);
        }

        EventDiff eventDiff = capturesA.Count > 0 && capturesB.Count > 0
            ? EventDiff.Compute(capturesA[0].Events, capturesB[0].Events)
            : EventDiff.None;

        EntityDiff entityDiff = capturesA.Count > 0 && capturesB.Count > 0
            ? EntityDiff.Compute(capturesA[0].Entities, capturesB[0].Entities)
            : EntityDiff.None;

        NetworkDiff networkDiff = capturesA.Count > 0 && capturesB.Count > 0
            ? NetworkDiff.Compute(capturesA[0].Channels, capturesB[0].Channels)
            : NetworkDiff.None;

        FrameDiff? frameDiff = capturesA.Count > 0 && capturesB.Count > 0
            && capturesA[0].Frame is { } frameA && capturesB[0].Frame is { } frameB
            ? FrameDiff.From(frameA, frameB, opts.FrameTolerance)
            : null;

        return new VariantComparisonResult(opts.LabelA, opts.LabelB, repeat, verdicts, stateDiff, eventDiff, entityDiff, networkDiff, frameDiff);
    }

    private static StateHashFile NormalizeTicks(StateHashFile file) =>
        file with
        {
            StartTick = 0,
            Ticks = [.. file.Ticks.Select(t => t with { Tick = t.Tick - file.StartTick })],
        };

    private static Dictionary<string, SideMetricSeries> AggregateMetrics(IReadOnlyList<RunCapture> captures)
    {
        Dictionary<string, (MetricUnit Unit, MetricClock Clock, MetricDirection Direction, List<double> Values)> map = new(StringComparer.Ordinal);
        foreach (RunCapture capture in captures)
        {
            foreach ((string name, MetricSeries series) in capture.Metrics)
            {
                if (!map.TryGetValue(name, out var entry))
                {
                    entry = (series.Unit, series.Clock, series.Direction, []);
                }

                entry.Values.Add(series.Clock == MetricClock.Exact ? series.Value : series.P50);
                map[name] = entry;
            }
        }

        return map.ToDictionary(
            kv => kv.Key,
            kv => new SideMetricSeries(kv.Value.Unit, kv.Value.Clock, kv.Value.Direction, kv.Value.Values),
            StringComparer.Ordinal);
    }

    private static VariantMetricVerdict CompareMetric(
        string name,
        SideMetricSeries baseline,
        SideMetricSeries candidate,
        VariantCompareOptions opts)
    {
        bool exact = candidate.Clock == MetricClock.Exact;
        double baseVal = RankStatistics.Median(baseline.Values);
        double candVal = RankStatistics.Median(candidate.Values);
        double delta = candVal - baseVal;
        double? ratio = baseVal == 0 ? null : delta / baseVal;

        VariantVerdict verdict;
        double? pValue = null;
        double? low = null;
        double? high = null;
        if (exact)
        {
            verdict = VerdictFor(delta, candidate.Direction);
        }
        else
        {
            RankTest test = RankStatistics.Compare(baseline.Values, candidate.Values, opts.Alpha, opts.BootstrapSamples, opts.Seed);
            pValue = test.PValue;
            if (!double.IsNaN(test.ConfidenceLow))
            {
                low = test.ConfidenceLow;
                high = test.ConfidenceHigh;
            }

            bool tooFew = baseline.Values.Count < 2 || candidate.Values.Count < 2;
            bool tooWide = low is { } l && high is { } h && Math.Abs(h - l) > Math.Max(Math.Abs(baseVal), double.Epsilon);
            bool significant = test.PValue < opts.Alpha;
            bool bigEnough = baseVal == 0 ? delta != 0 : Math.Abs(delta) / Math.Abs(baseVal) >= opts.MinEffect;
            verdict = tooFew || (significant && tooWide)
                ? VariantVerdict.Inconclusive
                : significant && bigEnough ? VerdictFor(delta, candidate.Direction) : VariantVerdict.Unchanged;
        }

        return new VariantMetricVerdict(
            name, candidate.Unit, candidate.Clock, candidate.Direction,
            baseVal, candVal, delta, ratio, verdict,
            pValue, low, high, baseline.Values.Count, candidate.Values.Count);
    }

    private static VariantMetricVerdict MissingMetric(string name, SideMetricSeries side, VariantVerdict verdict)
    {
        double value = RankStatistics.Median(side.Values);
        return new VariantMetricVerdict(
            name, side.Unit, side.Clock, side.Direction,
            verdict == VariantVerdict.Removed ? value : null,
            verdict == VariantVerdict.Added ? value : null,
            null, null, verdict, null, null, null,
            verdict == VariantVerdict.Removed ? side.Values.Count : 0,
            verdict == VariantVerdict.Added ? side.Values.Count : 0);
    }

    private static VariantVerdict VerdictFor(double delta, MetricDirection direction)
    {
        if (delta == 0) return VariantVerdict.Unchanged;
        if (direction == MetricDirection.Neutral) return VariantVerdict.Changed;
        bool worse = direction == MetricDirection.LowerIsBetter ? delta > 0 : delta < 0;
        return worse ? VariantVerdict.Regressed : VariantVerdict.Improved;
    }

    internal sealed record SideMetricSeries(MetricUnit Unit, MetricClock Clock, MetricDirection Direction, IReadOnlyList<double> Values);

    internal sealed record RunCapture(
        string Label,
        IReadOnlyDictionary<string, MetricSeries> Metrics,
        StateHashFile? StateHashes,
        IReadOnlyList<RecordedEventSummary> Events,
        IReadOnlyDictionary<string, int> Entities,
        IReadOnlyDictionary<string, (int Packets, long Bytes)> Channels,
        FramebufferSnapshot? Frame);
}
