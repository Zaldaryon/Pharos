using System.Collections.ObjectModel;
using Zaldaryon.Pharos.Metrics;

namespace Zaldaryon.Pharos.Memory;

/// <summary>Logical storage allocated in live OpenGL objects, not physical residency or driver overhead.</summary>
public sealed class VramSnapshot : IMetricSource
{
    internal VramSnapshot(string testbed, Dictionary<GlResourceKind, long> kinds, Dictionary<string, long> mods, int unmeasured)
    {
        Testbed = testbed;
        BytesByKind = new ReadOnlyDictionary<GlResourceKind, long>(kinds);
        BytesByMod = new ReadOnlyDictionary<string, long>(mods);
        UnmeasuredObjects = unmeasured;
    }

    /// <summary>Testbed of the client whose context was sampled.</summary>
    public string Testbed { get; }

    /// <summary>Allocated bytes of buffers, textures and renderbuffers, counted once per GL name.</summary>
    public IReadOnlyDictionary<GlResourceKind, long> BytesByKind { get; }

    /// <summary>Allocated bytes by the first loaded mod in the creation stack; otherwise "unattributed".</summary>
    public IReadOnlyDictionary<string, long> BytesByMod { get; }

    /// <summary>Sum of the measured storage.</summary>
    public long TotalBytes => BytesByKind.Values.Sum();

    /// <summary>Live objects known to the tracker whose storage could not be identified.</summary>
    public int UnmeasuredObjects { get; }

    /// <summary>Readings for result.json and run.json, including any incomplete coverage.</summary>
    public IReadOnlyList<MetricReading> Metrics()
    {
        List<MetricReading> readings = [
            new("gl.vram.bytes", TotalBytes, MetricUnit.Bytes, MetricDirection.LowerIsBetter),
            new("gl.vram.unmeasured", UnmeasuredObjects, MetricUnit.Count, MetricDirection.LowerIsBetter),
        ];
        foreach ((GlResourceKind kind, long bytes) in BytesByKind)
            readings.Add(new($"gl.vram.{kind.ToString().ToLowerInvariant()}.bytes", bytes, MetricUnit.Bytes, MetricDirection.LowerIsBetter));
        foreach ((string mod, long bytes) in BytesByMod)
            readings.Add(new($"gl.vram.mod.{mod}.bytes", bytes, MetricUnit.Bytes, MetricDirection.LowerIsBetter));
        return readings;
    }
}
