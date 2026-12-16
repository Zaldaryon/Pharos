namespace Zaldaryon.Pharos.Server;

/// <summary>Count and timing limits for one load run.</summary>
public sealed class LoadBudget
{
    private readonly List<LoadBudgetRule> _rules = [];
    private readonly List<SoakBudget> _soakBudgets = [];

    internal LoadBudget() { }

    /// <summary>Limits the attributed mean tick time of the named mod.</summary>
    public LoadAttributionBudget Mod(string id)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        return new LoadAttributionBudget(this, LoadAttributionKind.Mod, id);
    }

    /// <summary>Limits the mean tick time of the named server system type.</summary>
    public LoadAttributionBudget System(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        return new LoadAttributionBudget(this, LoadAttributionKind.System, name);
    }

    /// <summary>The whole server tick timing limits.</summary>
    public LoadTickBudget ServerTick => new(this);

    /// <summary>Requires the loaded entity count to stay below <paramref name="count"/>.</summary>
    public LoadBudget EntitiesBelow(int count)
    {
        _soakBudgets.Add(new CeilingBudget("entities", sample => sample.Entities, Positive(count)));
        return this;
    }

    /// <summary>Requires the loaded chunk count to stay below <paramref name="count"/>.</summary>
    public LoadBudget LoadedChunksBelow(int count)
    {
        _soakBudgets.Add(new CeilingBudget("loaded chunks", sample => sample.LoadedChunks, Positive(count)));
        return this;
    }

    /// <summary>Requires the server tick listener count to stay below <paramref name="count"/>.</summary>
    public LoadBudget TickListenersBelow(int count)
    {
        _soakBudgets.Add(new CeilingBudget("tick listeners", sample => sample.TickListeners, Positive(count)));
        return this;
    }

    internal IReadOnlyList<LoadBudgetRule> Rules => _rules;
    internal IReadOnlyList<SoakBudget> SoakBudgets => _soakBudgets;

    internal LoadBudget Add(LoadBudgetRule rule)
    {
        _rules.Add(rule);
        return this;
    }

    private static long Positive(int count) => count > 0
        ? count
        : throw new ArgumentOutOfRangeException(nameof(count), count, "The limit must be positive.");
}

/// <summary>Builds a mean per-tick limit for one profiled source.</summary>
public sealed class LoadAttributionBudget
{
    private readonly LoadBudget _owner;
    private readonly LoadAttributionKind _kind;
    private readonly string _name;

    internal LoadAttributionBudget(LoadBudget owner, LoadAttributionKind kind, string name)
    {
        _owner = owner;
        _kind = kind;
        _name = name;
    }

    /// <summary>The attributed mean milliseconds per measured tick.</summary>
    public LoadMillisecondsLimit MeanMsPerTick => new(_owner, _kind, _name);
}

/// <summary>Sets a limit for an attributed mean tick time.</summary>
public sealed class LoadMillisecondsLimit
{
    private readonly LoadBudget _owner;
    private readonly LoadAttributionKind _kind;
    private readonly string _name;

    internal LoadMillisecondsLimit(LoadBudget owner, LoadAttributionKind kind, string name)
    {
        _owner = owner;
        _kind = kind;
        _name = name;
    }

    /// <summary>Requires the observed mean to be strictly below <paramref name="milliseconds"/>.</summary>
    public LoadBudget Below(double milliseconds)
    {
        if (!double.IsFinite(milliseconds) || milliseconds <= 0)
            throw new ArgumentOutOfRangeException(nameof(milliseconds), milliseconds, "The limit must be finite and positive.");
        return _owner.Add(new LoadBudgetRule(_kind, _name, LoadBudgetMetric.MeanMsPerTick, milliseconds));
    }
}

/// <summary>Builds a whole-server-tick percentile limit.</summary>
public sealed class LoadTickBudget
{
    private readonly LoadBudget _owner;

    internal LoadTickBudget(LoadBudget owner) => _owner = owner;

    /// <summary>The 99th percentile of the whole server tick.</summary>
    public LoadTickPercentileBudget P99 => new(_owner);
}

/// <summary>Sets a whole-server-tick percentile limit.</summary>
public sealed class LoadTickPercentileBudget
{
    private readonly LoadBudget _owner;

    internal LoadTickPercentileBudget(LoadBudget owner) => _owner = owner;

    /// <summary>Requires the measured percentile to be strictly below <paramref name="milliseconds"/>.</summary>
    public LoadBudget Below(double milliseconds)
    {
        if (!double.IsFinite(milliseconds) || milliseconds <= 0)
            throw new ArgumentOutOfRangeException(nameof(milliseconds), milliseconds, "The limit must be finite and positive.");
        return _owner.Add(new LoadBudgetRule(LoadAttributionKind.Server, "server tick", LoadBudgetMetric.P99Ms, milliseconds));
    }
}

internal enum LoadAttributionKind
{
    Mod,
    System,
    Server,
}

internal enum LoadBudgetMetric
{
    MeanMsPerTick,
    P99Ms,
}

internal sealed record LoadBudgetRule(LoadAttributionKind Kind, string Name, LoadBudgetMetric Metric, double LimitMs);
