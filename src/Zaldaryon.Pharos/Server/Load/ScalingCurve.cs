using Zaldaryon.Pharos.Metrics;

namespace Zaldaryon.Pharos.Server;

/// <summary>The load reports at each player population of a scaling run.</summary>
public sealed class ScalingCurve : IMetricSource
{
    internal ScalingCurve(IReadOnlyList<LoadReport> points) => Points = Array.AsReadOnly(points.ToArray());

    /// <summary>Each completed population, in increasing order.</summary>
    public IReadOnlyList<LoadReport> Points { get; }

    /// <summary>Gets the mod's mean tick cost per player at each population.</summary>
    public PlayerCostCurve CostPerPlayer(string modId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(modId);
        List<double> costs = new(Points.Count);
        List<int> populations = new(Points.Count);
        foreach (LoadReport point in Points)
        {
            if (point.Players <= 0)
                throw new InvalidOperationException("A per-player cost needs a crowd in every population.");
            if (!point.Profile.Mods.TryGetValue(modId, out ServerProfileEntry? entry) || entry.Calls <= 0 || entry.Ticks != point.Ticks)
            {
                string top = string.Join(", ", point.Profile.Mods.Values
                    .OrderByDescending(value => value.MeanMsPerTick)
                    .Take(5)
                    .Select(value => $"{value.Name}={value.MeanMsPerTick:0.####} ms/tick"));
                if (string.IsNullOrEmpty(top)) top = "no attributed mods";
                throw new InvalidOperationException(
                    $"Mod '{modId}' has no complete attribution in the {point.Players}-player profile. " +
                    $"Missing attribution has no numeric value. Top observed mods: {top}.");
            }
            populations.Add(point.Players);
            costs.Add(entry.MeanMsPerTick / point.Players);
        }

        return new PlayerCostCurve(modId, populations, costs);
    }

    /// <summary>Publishes all population-qualified metrics for this curve.</summary>
    public IReadOnlyList<MetricReading> Metrics() => Points.SelectMany(point => point.Metrics()).ToArray();
}

/// <summary>The observed mean milliseconds per player for a mod across a scaling curve.</summary>
public sealed class PlayerCostCurve
{
    internal PlayerCostCurve(string modId, IReadOnlyList<int> populations, IReadOnlyList<double> means)
    {
        ModId = modId;
        Populations = Array.AsReadOnly(populations.ToArray());
        MeanMsPerPlayer = Array.AsReadOnly(means.ToArray());
    }

    /// <summary>The profiled mod id.</summary>
    public string ModId { get; }

    /// <summary>Player populations for the measurements.</summary>
    public IReadOnlyList<int> Populations { get; }

    /// <summary>Mean attributed milliseconds per tick divided by the player count at each point.</summary>
    public IReadOnlyList<double> MeanMsPerPlayer { get; }

    /// <summary>Whether every adjacent population used less mean mod time per player than the previous one.</summary>
    public bool IsSublinear => MeanMsPerPlayer.Count >= 2 && MeanMsPerPlayer[0] > 0 &&
        MeanMsPerPlayer.Zip(MeanMsPerPlayer.Skip(1), (before, after) => after < before).All(decreased => decreased);
}
