using Zaldaryon.Pharos.Metrics;

namespace Zaldaryon.Pharos.Server;

/// <summary>The measured setup, server profile, samples, and budget results of one load run.</summary>
public sealed class LoadReport : IMetricSource
{
    internal LoadReport(int players, int spawnedEntities, int warmupTicks, int actionsSent, int actionsSkipped,
        ServerProfile profile, IReadOnlyList<SoakSample> samples, IReadOnlyList<LoadBudgetBreach> breaches)
    {
        Players = players;
        SpawnedEntities = spawnedEntities;
        WarmupTicks = warmupTicks;
        ActionsSent = actionsSent;
        ActionsSkipped = actionsSkipped;
        Profile = profile;
        Samples = samples;
        Breaches = breaches;
    }

    /// <summary>How many bots were connected during the measured run.</summary>
    public int Players { get; }

    /// <summary>How many entities the scenario spawned before measurement.</summary>
    public int SpawnedEntities { get; }

    /// <summary>How many unmeasured scenario ticks warmed the workload.</summary>
    public int WarmupTicks { get; }

    /// <summary>How many bot actions were queued during measured ticks.</summary>
    public int ActionsSent { get; }

    /// <summary>How many scheduled bot actions had no valid target or were blocked.</summary>
    public int ActionsSkipped { get; }

    /// <summary>The measured profile.</summary>
    public ServerProfile Profile { get; }

    /// <summary>World and timing samples taken after measured ticks.</summary>
    public IReadOnlyList<SoakSample> Samples { get; }

    /// <summary>Budget limits that were met or exceeded.</summary>
    public IReadOnlyList<LoadBudgetBreach> Breaches { get; }

    /// <summary>Whether every configured load budget passed.</summary>
    public bool Passed => Breaches.Count == 0;

    /// <summary>The ticks actually measured.</summary>
    public int Ticks => Profile.Ticks;

    /// <summary>Population-qualified profile metrics, including per-player tick cost.</summary>
    public IReadOnlyList<MetricReading> Metrics()
    {
        string prefix = $"server.load.population.{Players}";
        List<MetricReading> readings = [];
        foreach (MetricReading reading in Profile.Metrics())
        {
            readings.Add(reading with { Name = $"{prefix}.{reading.Name}" });
        }

        if (Players > 0)
        {
            AddSeries(readings, $"{prefix}.server.tick.per-player.ms",
                Profile.TickTimes.Samples.Select(sample => sample.TotalMilliseconds / Players));
            foreach ((string mod, ServerProfileEntry entry) in Profile.Mods)
            {
                AddSeries(readings, $"{prefix}.mod.{mod}.per-player.ms",
                    entry.PerTickMs.Select(value => value / Players));
            }
        }

        readings.Add(new MetricReading($"{prefix}.players", Players, MetricUnit.Count, MetricDirection.Neutral, MetricClock.Exact));
        readings.Add(new MetricReading($"{prefix}.entities", SpawnedEntities, MetricUnit.Count, MetricDirection.Neutral, MetricClock.Exact));
        readings.Add(new MetricReading($"{prefix}.ticks", Ticks, MetricUnit.Count, MetricDirection.Neutral, MetricClock.Exact));
        readings.Add(new MetricReading($"{prefix}.actions.sent", ActionsSent, MetricUnit.Count, MetricDirection.Neutral, MetricClock.Exact));
        readings.Add(new MetricReading($"{prefix}.actions.skipped", ActionsSkipped, MetricUnit.Count, MetricDirection.Neutral, MetricClock.Exact));
        return readings;
    }

    private static void AddSeries(List<MetricReading> readings, string name, IEnumerable<double> values)
    {
        foreach (double value in values)
        {
            readings.Add(new MetricReading(name, value, MetricUnit.Milliseconds,
                MetricDirection.LowerIsBetter, MetricClock.Tick));
        }
    }
}

/// <summary>A load budget that reached or exceeded its strict limit.</summary>
public sealed class LoadBudgetBreach
{
    internal LoadBudgetBreach(string budget, double? limit, double? observed, string unit,
        int population, int ticks, string diagnostic)
    {
        Budget = budget;
        Limit = limit;
        Observed = observed;
        Unit = unit;
        Population = population;
        Ticks = ticks;
        Diagnostic = diagnostic;
    }

    /// <summary>The count or timing budget that failed.</summary>
    public string Budget { get; }

    /// <summary>The configured limit, or null when the budget had no numeric limit.</summary>
    public double? Limit { get; }

    /// <summary>The observed value, or null when attribution was unavailable.</summary>
    public double? Observed { get; }

    /// <summary>The unit of the limit and observed value.</summary>
    public string Unit { get; }

    /// <summary>The number of players in the failed run.</summary>
    public int Population { get; }

    /// <summary>The measured tick when the budget failed.</summary>
    public int Ticks { get; }

    /// <summary>A diagnostic with the limit, value, population, and available attribution.</summary>
    public string Diagnostic { get; }
}

/// <summary>A load run stopped because one or more configured limits were reached or data was unavailable.</summary>
public sealed class LoadBudgetException : Exception
{
    /// <summary>Creates a load budget exception with the report containing its findings.</summary>
    internal LoadBudgetException(LoadReport report)
        : base(BuildMessage(report)) => Report = report;

    /// <summary>The report produced before the run stopped.</summary>
    public LoadReport Report { get; }

    private static string BuildMessage(LoadReport report)
    {
        ArgumentNullException.ThrowIfNull(report);
        return $"Load budget failed at {report.Players} players after {report.Ticks} measured ticks: " +
               string.Join("; ", report.Breaches.Select(breach => breach.Diagnostic));
    }
}
