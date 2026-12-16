namespace Zaldaryon.Pharos.Server;

/// <summary>Builds and runs seeded crowds and entity herds on an embedded server.</summary>
public sealed class LoadDriver
{
    private readonly EmbeddedServerHost _host;
    private int _running;
    private int _runSequence;

    internal LoadDriver(EmbeddedServerHost host) => _host = host;

    /// <summary>Starts a crowd script with one deterministic behavior for every bot.</summary>
    [TimeDomain(TimeDomain.None)]
    public LoadScript Crowd(int players, BotBehaviour behaviour)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(players);
        ArgumentNullException.ThrowIfNull(behaviour);
        return new LoadScript(this, new LoadCrowd(players, behaviour), []);
    }

    /// <summary>Starts an entity-only script with one herd.</summary>
    [TimeDomain(TimeDomain.None)]
    public LoadScript Herd(string code, int count, LoadArea area, int seed = 0)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(code);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(count);
        ArgumentNullException.ThrowIfNull(area);
        return new LoadScript(this, null, [new LoadHerd(code, count, area, seed)]);
    }

    internal EmbeddedServerHost Host => _host;

    internal IDisposable Enter()
    {
        if (Interlocked.CompareExchange(ref _running, 1, 0) != 0)
            throw new InvalidOperationException("A load scenario is already running on this server.");
        return new RunLease(this);
    }

    internal int NextRunSequence() => Interlocked.Increment(ref _runSequence);

    internal string NextPlayerName(int run, int index)
    {
        string name = $"PharosLoad{run}-{index}";
        while (_host.RunOnGameThread(() => _host.TestPlayers.Any(player =>
                   string.Equals(player.PlayerName, name, StringComparison.OrdinalIgnoreCase))))
        {
            run = NextRunSequence();
            name = $"PharosLoad{run}-{index}";
        }

        return name;
    }

    private sealed class RunLease(LoadDriver driver) : IDisposable
    {
        private int _disposed;

        void IDisposable.Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 0) Volatile.Write(ref driver._running, 0);
        }
    }
}

internal sealed record LoadCrowd(int Players, BotBehaviour Behaviour);

internal sealed record LoadHerd(string Code, int Count, LoadArea Area, int Seed);
