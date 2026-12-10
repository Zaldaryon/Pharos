using System.Globalization;
using System.Text;
using Zaldaryon.Pharos.Core;
using Zaldaryon.Pharos.Events;

namespace Zaldaryon.Pharos.Variants;

/// <summary>A value-comparable summary of one recorded game or custom event.</summary>
/// <param name="Name">The event kind or code, such as <c>EntitySpawned:game:wolf-male</c> or <c>mymod:slag-spawned</c>.</param>
/// <param name="RelativeStep">The tick or frame offset from the start of the variant run.</param>
/// <param name="Detail">Optional human-readable detail.</param>
public sealed record RecordedEventSummary(string Name, long RelativeStep = 0, string? Detail = null)
{
    /// <summary>Builds a value summary from a <see cref="GameEventRecord"/>.</summary>
    public static RecordedEventSummary From(GameEventRecord record, long baseStep = 0)
    {
        ArgumentNullException.ThrowIfNull(record);
        string kind = record.GetType().Name;
        string name = record switch
        {
            EntityEventRecord entity when entity.Code != null => $"{kind}:{entity.Code}",
            EntitySpawnAttempted attempt when attempt.Code != null => $"{kind}:{attempt.Code}",
            BlockPlaced placed when placed.Stack?.Collectible?.Code != null => $"{kind}:{placed.Stack.Collectible.Code}",
            _ => kind,
        };
        return new RecordedEventSummary(name, record.Step - baseStep, record.ToString());
    }
}

/// <summary>The first point at which two event streams diverged.</summary>
/// <param name="Index">Zero-based index in the compared event sequence.</param>
/// <param name="EventA">The event in variant A, or null if A ended first.</param>
/// <param name="EventB">The event in variant B, or null if B ended first.</param>
public sealed record EventDiffEntry(int Index, RecordedEventSummary? EventA, RecordedEventSummary? EventB);

/// <summary>Count difference for one event name between variants A and B.</summary>
/// <param name="EventName">The event name.</param>
/// <param name="CountA">Occurrences in variant A.</param>
/// <param name="CountB">Occurrences in variant B.</param>
public sealed record EventCountDelta(string EventName, int CountA, int CountB)
{
    /// <summary>Net change from A to B.</summary>
    public int Delta => CountB - CountA;
}

/// <summary>
/// Behavioural difference between the event streams recorded during two variants.
/// Supports value equality with <see cref="None"/> and filtering expected differences with
/// <see cref="Except(string[])"/>.
/// </summary>
public sealed class EventDiff : IEquatable<EventDiff>
{
    private readonly IReadOnlyList<RecordedEventSummary> _eventsA;
    private readonly IReadOnlyList<RecordedEventSummary> _eventsB;

    /// <summary>An empty event diff (no differences between variants).</summary>
    public static EventDiff None { get; } = new([], []);

    private EventDiff(IReadOnlyList<RecordedEventSummary> eventsA, IReadOnlyList<RecordedEventSummary> eventsB)
    {
        _eventsA = eventsA;
        _eventsB = eventsB;

        Dictionary<string, int> countsA = CountByName(eventsA);
        Dictionary<string, int> countsB = CountByName(eventsB);

        List<string> onlyInA = [];
        List<string> onlyInB = [];
        List<EventCountDelta> deltas = [];
        foreach (string name in countsA.Keys.Concat(countsB.Keys).Distinct(StringComparer.Ordinal).OrderBy(n => n, StringComparer.Ordinal))
        {
            int countA = countsA.GetValueOrDefault(name);
            int countB = countsB.GetValueOrDefault(name);
            if (countA > 0 && countB == 0) onlyInA.Add(name);
            else if (countB > 0 && countA == 0) onlyInB.Add(name);
            if (countA != countB) deltas.Add(new EventCountDelta(name, countA, countB));
        }

        OnlyInA = onlyInA;
        OnlyInB = onlyInB;
        CountDeltas = deltas;
        FirstDifferingEvent = FindFirstDifference(eventsA, eventsB);
    }

    /// <summary>Computes the behavioural event diff between two recorded event streams.</summary>
    public static EventDiff Compute(IReadOnlyList<RecordedEventSummary> eventsA, IReadOnlyList<RecordedEventSummary> eventsB)
    {
        ArgumentNullException.ThrowIfNull(eventsA);
        ArgumentNullException.ThrowIfNull(eventsB);
        return new EventDiff([.. eventsA], [.. eventsB]);
    }

    /// <summary>The first differing event in sequence order, or null when sequences match.</summary>
    public EventDiffEntry? FirstDifferingEvent { get; }

    /// <summary>Event names present only in variant A.</summary>
    public IReadOnlyList<string> OnlyInA { get; }

    /// <summary>Event names present only in variant B.</summary>
    public IReadOnlyList<string> OnlyInB { get; }

    /// <summary>Event names whose occurrence count differs between A and B.</summary>
    public IReadOnlyList<EventCountDelta> CountDeltas { get; }

    /// <summary>Whether the two event streams have no differences.</summary>
    public bool IsEmpty => FirstDifferingEvent is null && CountDeltas.Count == 0;

    /// <summary>
    /// Returns a new <see cref="EventDiff"/> excluding events whose name matches any of the
    /// provided exact names or glob patterns (<c>*</c>, <c>?</c>).
    /// </summary>
    public EventDiff Except(params string[] eventNamesOrPatterns)
    {
        ArgumentNullException.ThrowIfNull(eventNamesOrPatterns);
        if (eventNamesOrPatterns.Length == 0 || IsEmpty) return this;

        List<RecordedEventSummary> filteredA = [.. _eventsA.Where(e => !MatchesAny(e, eventNamesOrPatterns))];
        List<RecordedEventSummary> filteredB = [.. _eventsB.Where(e => !MatchesAny(e, eventNamesOrPatterns))];
        return new EventDiff(filteredA, filteredB);
    }

    /// <summary>A concise human-readable summary of event differences.</summary>
    public string Summary(string labelA = "a", string labelB = "b")
    {
        if (IsEmpty) return "No event differences.";
        StringBuilder sb = new();
        if (FirstDifferingEvent is { } first)
        {
            sb.Append(CultureInfo.InvariantCulture,
                $"First differing event at index {first.Index}: {labelA}={first.EventA?.Name ?? "(none)"} vs {labelB}={first.EventB?.Name ?? "(none)"}.");
        }

        if (CountDeltas.Count > 0)
        {
            if (sb.Length > 0) sb.Append(' ');
            sb.Append(string.Join("; ", CountDeltas.Select(d => $"{d.EventName}: {labelA}={d.CountA}, {labelB}={d.CountB}")));
        }

        return sb.ToString();
    }

    /// <inheritdoc />
    public bool Equals(EventDiff? other)
    {
        if (ReferenceEquals(this, other)) return true;
        if (other is null) return false;
        if (IsEmpty && other.IsEmpty) return true;
        return Equals(FirstDifferingEvent, other.FirstDifferingEvent)
            && CountDeltas.SequenceEqual(other.CountDeltas);
    }

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is EventDiff other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode()
    {
        if (IsEmpty) return 0;
        HashCode hash = new();
        hash.Add(FirstDifferingEvent);
        foreach (EventCountDelta delta in CountDeltas) hash.Add(delta);
        return hash.ToHashCode();
    }

    /// <inheritdoc />
    public override string ToString() => Summary();

    private static bool MatchesAny(RecordedEventSummary summary, string[] patterns)
    {
        foreach (string pattern in patterns)
        {
            if (string.IsNullOrEmpty(pattern)) continue;
            if (VariantGlob.IsMatch(pattern, summary.Name, StringComparison.Ordinal)) return true;
            // Also match the suffix after "EventKind:" so "mymod:slag" matches "EntitySpawned:mymod:slag".
            int colon = summary.Name.IndexOf(':');
            if (colon > 0 && VariantGlob.IsMatch(pattern, summary.Name[(colon + 1)..], StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    private static Dictionary<string, int> CountByName(IReadOnlyList<RecordedEventSummary> events)
    {
        Dictionary<string, int> counts = new(StringComparer.Ordinal);
        foreach (RecordedEventSummary entry in events)
        {
            counts[entry.Name] = counts.TryGetValue(entry.Name, out int seen) ? seen + 1 : 1;
        }

        return counts;
    }

    private static EventDiffEntry? FindFirstDifference(IReadOnlyList<RecordedEventSummary> a, IReadOnlyList<RecordedEventSummary> b)
    {
        int common = Math.Min(a.Count, b.Count);
        for (int i = 0; i < common; i++)
        {
            if (!string.Equals(a[i].Name, b[i].Name, StringComparison.Ordinal))
            {
                return new EventDiffEntry(i, a[i], b[i]);
            }
        }

        if (a.Count == b.Count) return null;
        return a.Count > b.Count
            ? new EventDiffEntry(common, a[common], null)
            : new EventDiffEntry(common, null, b[common]);
    }
}

/// <summary>Difference in entity counts by code between two variants.</summary>
/// <param name="EntityCode">The entity asset code, such as <c>mymod:slag</c>.</param>
/// <param name="CountA">Count in variant A.</param>
/// <param name="CountB">Count in variant B.</param>
public sealed record EntityCountDelta(string EntityCode, int CountA, int CountB)
{
    /// <summary>Net change from A to B.</summary>
    public int Delta => CountB - CountA;
}

/// <summary>Comparison of loaded entity populations at the end of two variant runs.</summary>
public sealed class EntityDiff
{
    /// <summary>An empty entity diff.</summary>
    public static EntityDiff None { get; } = new(
        new Dictionary<string, int>(StringComparer.Ordinal),
        new Dictionary<string, int>(StringComparer.Ordinal),
        []);

    private EntityDiff(
        IReadOnlyDictionary<string, int> onlyInA,
        IReadOnlyDictionary<string, int> onlyInB,
        IReadOnlyList<EntityCountDelta> deltas)
    {
        OnlyInA = onlyInA;
        OnlyInB = onlyInB;
        Deltas = deltas;
    }

    /// <summary>Entity codes present only in variant A and their counts.</summary>
    public IReadOnlyDictionary<string, int> OnlyInA { get; }

    /// <summary>Entity codes present only in variant B and their counts.</summary>
    public IReadOnlyDictionary<string, int> OnlyInB { get; }

    /// <summary>All entity codes whose count differs between A and B.</summary>
    public IReadOnlyList<EntityCountDelta> Deltas { get; }

    /// <summary>Whether entity populations are identical.</summary>
    public bool IsEmpty => Deltas.Count == 0;

    /// <summary>Computes the entity diff from per-code counts.</summary>
    public static EntityDiff Compute(IReadOnlyDictionary<string, int> countsA, IReadOnlyDictionary<string, int> countsB)
    {
        ArgumentNullException.ThrowIfNull(countsA);
        ArgumentNullException.ThrowIfNull(countsB);

        Dictionary<string, int> onlyInA = new(StringComparer.Ordinal);
        Dictionary<string, int> onlyInB = new(StringComparer.Ordinal);
        List<EntityCountDelta> deltas = [];

        foreach (string code in countsA.Keys.Concat(countsB.Keys).Distinct(StringComparer.Ordinal).OrderBy(c => c, StringComparer.Ordinal))
        {
            int a = countsA.GetValueOrDefault(code);
            int b = countsB.GetValueOrDefault(code);
            if (a == b) continue;
            if (a > 0 && b == 0) onlyInA[code] = a;
            else if (b > 0 && a == 0) onlyInB[code] = b;
            deltas.Add(new EntityCountDelta(code, a, b));
        }

        return deltas.Count == 0 ? None : new EntityDiff(onlyInA, onlyInB, deltas);
    }

    /// <summary>Formats entity differences for reports.</summary>
    public string Summary(string labelA = "a", string labelB = "b")
    {
        if (IsEmpty) return "No entity differences.";
        return string.Join("; ", Deltas.Select(d =>
            d.CountA == 0
                ? $"{labelB} spawned {d.CountB} {d.EntityCode} ({labelA} had none)"
                : d.CountB == 0
                    ? $"{labelA} spawned {d.CountA} {d.EntityCode} ({labelB} had none)"
                    : $"{d.EntityCode}: {labelA}={d.CountA}, {labelB}={d.CountB}"));
    }
}

/// <summary>Packet and byte difference for one network channel.</summary>
public sealed record ChannelPacketDelta(string Channel, int PacketsA, int PacketsB, long BytesA, long BytesB)
{
    /// <summary>Net packet delta from A to B.</summary>
    public int PacketDelta => PacketsB - PacketsA;

    /// <summary>Net byte delta from A to B.</summary>
    public long ByteDelta => BytesB - BytesA;
}

/// <summary>Comparison of mod network channels and packet totals between two variants.</summary>
public sealed class NetworkDiff
{
    /// <summary>An empty network diff.</summary>
    public static NetworkDiff None { get; } = new([], [], []);

    private NetworkDiff(
        IReadOnlyList<string> channelsOnlyInA,
        IReadOnlyList<string> channelsOnlyInB,
        IReadOnlyList<ChannelPacketDelta> deltas)
    {
        ChannelsOnlyInA = channelsOnlyInA;
        ChannelsOnlyInB = channelsOnlyInB;
        Deltas = deltas;
    }

    /// <summary>Channels observed only in variant A.</summary>
    public IReadOnlyList<string> ChannelsOnlyInA { get; }

    /// <summary>Channels observed only in variant B.</summary>
    public IReadOnlyList<string> ChannelsOnlyInB { get; }

    /// <summary>Channels whose packet or byte counts differ between A and B.</summary>
    public IReadOnlyList<ChannelPacketDelta> Deltas { get; }

    /// <summary>Whether network traffic is identical across channels.</summary>
    public bool IsEmpty => Deltas.Count == 0;

    /// <summary>Computes the network diff from per-channel packet and byte totals.</summary>
    public static NetworkDiff Compute(
        IReadOnlyDictionary<string, (int Packets, long Bytes)> channelsA,
        IReadOnlyDictionary<string, (int Packets, long Bytes)> channelsB)
    {
        ArgumentNullException.ThrowIfNull(channelsA);
        ArgumentNullException.ThrowIfNull(channelsB);

        List<string> onlyA = [];
        List<string> onlyB = [];
        List<ChannelPacketDelta> deltas = [];

        foreach (string channel in channelsA.Keys.Concat(channelsB.Keys).Distinct(StringComparer.Ordinal).OrderBy(c => c, StringComparer.Ordinal))
        {
            bool inA = channelsA.TryGetValue(channel, out var a);
            bool inB = channelsB.TryGetValue(channel, out var b);
            if (inA && !inB) onlyA.Add(channel);
            else if (inB && !inA) onlyB.Add(channel);
            if (a.Packets != b.Packets || a.Bytes != b.Bytes)
            {
                deltas.Add(new ChannelPacketDelta(channel, a.Packets, b.Packets, a.Bytes, b.Bytes));
            }
        }

        return deltas.Count == 0 ? None : new NetworkDiff(onlyA, onlyB, deltas);
    }

    /// <summary>Formats network differences for reports.</summary>
    public string Summary(string labelA = "a", string labelB = "b")
    {
        if (IsEmpty) return "No network channel differences.";
        return string.Join("; ", Deltas.Select(d =>
            $"{d.Channel}: {labelA}={d.PacketsA}p/{d.BytesA}B, {labelB}={d.PacketsB}p/{d.BytesB}B"));
    }
}

/// <summary>Pixel-level visual diff between golden frames captured for two variants.</summary>
public sealed record FrameDiff(
    bool IsSimilar,
    float MeanDiff,
    float MaxDiff,
    int DifferingPixels,
    int TotalPixels,
    float Tolerance)
{
    /// <summary>Whether the two frames are bit-for-bit identical.</summary>
    public bool Identical => DifferingPixels == 0 && MaxDiff == 0f;

    /// <summary>Computes a <see cref="FrameDiff"/> from two framebuffer snapshots.</summary>
    public static FrameDiff From(FramebufferSnapshot frameA, FramebufferSnapshot frameB, float tolerance = 0.01f)
    {
        ArgumentNullException.ThrowIfNull(frameA);
        ArgumentNullException.ThrowIfNull(frameB);
        FramebufferComparisonResult result = frameA.Compare(frameB, tolerance);
        return new FrameDiff(result.IsSimilar, result.MeanDiff, result.MaxDiff, result.DiffPixelCount, result.TotalPixels, result.Tolerance);
    }

    /// <summary>Formats the visual diff for reports.</summary>
    public string Summary() => Identical
        ? "Frames are identical."
        : FormattableString.Invariant($"Frames differ: {DifferingPixels}/{TotalPixels} pixels, meanDiff={MeanDiff:F4}, maxDiff={MaxDiff:F4} (tolerance={Tolerance:F4}).");
}
