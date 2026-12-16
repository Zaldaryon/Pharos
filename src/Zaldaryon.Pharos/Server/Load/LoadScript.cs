using System.Diagnostics;
using System.Globalization;
using System.Runtime.ExceptionServices;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.MathTools;
using Vintagestory.Common;
using Zaldaryon.Pharos.Metrics;
using Zaldaryon.Pharos.Scenarios;
using Zaldaryon.Pharos.XUnit;

namespace Zaldaryon.Pharos.Server;

/// <summary>An immutable crowd and herd setup that can be run once or at several player populations.</summary>
public sealed class LoadScript
{
    private readonly LoadDriver _driver;
    private readonly LoadCrowd? _crowd;
    private readonly IReadOnlyList<LoadHerd> _herds;

    internal LoadScript(LoadDriver driver, LoadCrowd? crowd, IReadOnlyList<LoadHerd> herds)
    {
        _driver = driver;
        _crowd = crowd;
        _herds = Array.AsReadOnly(herds.ToArray());
    }

    /// <summary>Adds one crowd. A script may contain only one crowd.</summary>
    public LoadScript Crowd(int players, BotBehaviour behaviour)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(players);
        ArgumentNullException.ThrowIfNull(behaviour);
        if (_crowd is not null) throw new InvalidOperationException("A load script can contain only one crowd.");
        return new LoadScript(_driver, new LoadCrowd(players, behaviour), _herds);
    }

    /// <summary>Adds entities with seeded positions inside <paramref name="area"/>.</summary>
    public LoadScript Herd(string code, int count, LoadArea area, int seed = 0)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(code);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(count);
        ArgumentNullException.ThrowIfNull(area);
        return new LoadScript(_driver, _crowd, [.. _herds, new LoadHerd(code, count, new LoadArea(area.Min, area.Max), seed)]);
    }

    /// <summary>Runs the configured crowd and herds, warms up, measures ticks, and evaluates optional limits.</summary>
    /// <param name="ticks">How many server ticks to measure.</param>
    /// <param name="budget">Optional strict count and timing limits.</param>
    /// <param name="warmupTicks">Unmeasured ticks to run before opening the profiler.</param>
    /// <param name="ct">Cancels the run between server ticks.</param>
    public async Task<LoadReport> RunAsync(int ticks, Action<LoadBudget>? budget = null,
        int warmupTicks = 100, CancellationToken ct = default)
    {
        ValidateTicks(ticks, warmupTicks);
        if (_crowd is null && _herds.Count == 0)
            throw new InvalidOperationException("A load script needs a crowd or at least one herd.");

        LoadBudgetConfiguration limits = ConfigureBudget(budget, ticks);
        using IDisposable run = _driver.Enter();
        int sequence = _driver.NextRunSequence();
        return await RunWithSnapshotAsync(_crowd?.Players ?? 0, _crowd?.Players ?? 0,
            ticks, warmupTicks, limits, sequence, ct).ConfigureAwait(false);
    }

    /// <summary>Runs this same script at increasing player populations and returns the measured curve.</summary>
    /// <param name="players">At least two strictly increasing positive population sizes.</param>
    /// <param name="ticks">How many server ticks to measure at each size.</param>
    /// <param name="budget">Optional strict count and timing limits applied to every size.</param>
    /// <param name="warmupTicks">Unmeasured ticks to run at each size before profiling.</param>
    /// <param name="ct">Cancels between server ticks and population sizes.</param>
    public async Task<ScalingCurve> ScaleAsync(IReadOnlyList<int> players, int ticks,
        Action<LoadBudget>? budget = null, int warmupTicks = 100, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(players);
        int[] populations = players.ToArray();
        if (_crowd is null) throw new InvalidOperationException("Scaling requires a crowd in the load script.");
        ValidateTicks(ticks, warmupTicks);
        ValidatePopulations(populations);
        LoadBudgetConfiguration limits = ConfigureBudget(budget, ticks);

        using IDisposable run = _driver.Enter();
        int sequence = _driver.NextRunSequence();
        EmbeddedServerHost host = _driver.Host;
        using VirtualClock? openedClock = host.VirtualClock is null ? host.UseVirtualClock() : null;
        VirtualClock clock = openedClock ?? host.VirtualClock!;
        ValidateHost(host, clock);
        await PrepareAreasAsync(ct).ConfigureAwait(false);
        WorldSnapshot snapshot = host.TakeSnapshot();
        List<LoadReport> points = [];
        for (int index = 0; index < populations.Length; index++)
        {
            ct.ThrowIfCancellationRequested();
            points.Add(await RunPointAsync(populations[index], populations[^1], ticks, warmupTicks,
                limits, sequence, snapshot, clock, ct).ConfigureAwait(false));
        }

        return new ScalingCurve(points);
    }

    private async Task<LoadReport> RunWithSnapshotAsync(int population, int maxPopulation, int ticks,
        int warmupTicks, LoadBudgetConfiguration limits, int sequence, CancellationToken ct)
    {
        EmbeddedServerHost host = _driver.Host;
        using VirtualClock? openedClock = host.VirtualClock is null ? host.UseVirtualClock() : null;
        VirtualClock clock = openedClock ?? host.VirtualClock!;
        ValidateHost(host, clock);
        await PrepareAreasAsync(ct).ConfigureAwait(false);
        WorldSnapshot snapshot = host.TakeSnapshot();
        return await RunPointAsync(population, maxPopulation, ticks, warmupTicks, limits,
            sequence, snapshot, clock, ct).ConfigureAwait(false);
    }

    private async Task PrepareAreasAsync(CancellationToken ct)
    {
        EmbeddedServerHost host = _driver.Host;
        ValidateAssets(host);
        foreach (LoadArea area in Areas())
        {
            host.CheckedRegion(area.MinValue, area.MaxValue);
        }

        HashSet<string> loaded = new(StringComparer.Ordinal);
        foreach (LoadArea area in Areas())
        {
            string key = string.Create(CultureInfo.InvariantCulture,
                $"{area.MinValue.X},{area.MinValue.Y},{area.MinValue.Z},{area.MaxValue.X},{area.MaxValue.Y},{area.MaxValue.Z}");
            if (!loaded.Add(key)) continue;
            await host.EnsureChunksLoadedAsync(area.MinValue, area.MaxValue, ct: ct).ConfigureAwait(false);
        }
    }

    private void ValidateAssets(EmbeddedServerHost host) => host.RunOnGameThread(() =>
    {
        foreach (LoadHerd herd in _herds)
        {
            if (host.Api.World.GetEntityType(new AssetLocation(herd.Code)) is null)
                throw new InvalidOperationException($"Entity code '{herd.Code}' is not registered on this server.");
        }

        if (_crowd?.Behaviour.Action == LoadBotAction.Build &&
            host.Api.World.GetBlock(new AssetLocation(_crowd.Behaviour.Value!)) is null)
        {
            throw new InvalidOperationException($"Block code '{_crowd.Behaviour.Value}' is not registered on this server.");
        }
    });

    private async Task<LoadReport> RunPointAsync(int population, int maxPopulation, int ticks,
        int warmupTicks, LoadBudgetConfiguration limits, int sequence,
        WorldSnapshot snapshot, VirtualClock clock, CancellationToken ct)
    {
        EmbeddedServerHost host = _driver.Host;
        List<ServerTestPlayer> players = [];
        List<(ServerTestPlayer Player, string Name)> playerNames = [];
        List<Entity> entities = [];
        IDisposable? chunkTracking = null;
        LoadReport? report = null;
        Exception? failure = null;
        List<Exception> cleanupFailures = [];
        try
        {
            chunkTracking = host.RunOnGameThread(() => snapshot.TrackChunksLoadedLater(host));
            players = await JoinCrowdAsync(host, population, maxPopulation, sequence, playerNames, ct).ConfigureAwait(false);
            PrepareCrowd(host, players, maxPopulation);
            int spawnedEntities = await SpawnHerdsAsync(host, entities, ct).ConfigureAwait(false);

            LoadBotState[] bots = CreateBotStates(players);
            int warmupTick = 0;
            for (; warmupTick < warmupTicks; warmupTick++)
            {
                ct.ThrowIfCancellationRequested();
                EnsureClock(host, clock);
                RunBotTick(host, bots, warmupTick, new LoadActionCounts());
            }

            List<SoakSample> samples = [];
            List<LoadBudgetBreach> breaches = [];
            HashSet<string> breachNames = new(StringComparer.Ordinal);
            SoakEvaluator countEvaluator = new(limits.SoakBudgets, TimeSpan.Zero, enforceTiming: false);
            LoadActionCounts actions = new();
            List<long> timings = [];
            List<long>? previousTimings = host.TickTimes;
            host.TickTimes = timings;
            Stopwatch wall = Stopwatch.StartNew();
            ServerProfile profile;
            try
            {
                profile = await host.Profile.MeasureWithAsync(ticks, index =>
                {
                    ct.ThrowIfCancellationRequested();
                    EnsureClock(host, clock);
                    RunBotTick(host, bots, warmupTicks + index, actions);
                    SoakSample sample = new ServerSimulation(host).TakeSampleAsync(
                        index + 1, wall.Elapsed, timings, checkpoint: false, CancellationToken.None)
                        .GetAwaiter().GetResult();
                    samples.Add(sample);
                    foreach (SoakBreach breach in countEvaluator.Evaluate(sample))
                    {
                        if (!breachNames.Add(breach.Budget)) continue;
                        breaches.Add(new LoadBudgetBreach(breach.Budget, breach.Limit, breach.Value,
                            "count", population, checked((int)breach.Tick),
                            $"{breach.Budget} reached {breach.Value} at tick {breach.Tick}, meeting the strict limit of {breach.Limit}."));
                    }
                }, ct).ConfigureAwait(false);
            }
            finally
            {
                wall.Stop();
                host.TickTimes = previousTimings;
            }

            if (profile.Ticks != ticks || profile.TickTimes.Count != ticks)
                throw new InvalidOperationException($"The profiler measured {profile.Ticks} of {ticks} requested load ticks.");
            EvaluateTimingBudgets(profile, limits.Rules, population, breaches);
            report = new LoadReport(population, spawnedEntities, warmupTicks,
                actions.Sent, actions.Skipped, profile, Array.AsReadOnly(samples.ToArray()),
                Array.AsReadOnly(breaches.ToArray()));
            Zaldaryon.Pharos.Metrics.Metrics.Publish(report);
        }
        catch (Exception exception)
        {
            failure = exception;
        }

        Cleanup(host, snapshot, chunkTracking, entities, playerNames, cleanupFailures);
        if (failure is not null)
        {
            if (cleanupFailures.Count > 0)
                throw new AggregateException("The load run failed and cleanup reported additional errors.", [failure, .. cleanupFailures]);
            ExceptionDispatchInfo.Capture(failure).Throw();
        }
        if (cleanupFailures.Count > 0)
            throw new AggregateException("The load run completed, but cleanup did not restore the host cleanly.", cleanupFailures);
        if (report is null) throw new InvalidOperationException("The load run ended without a report.");
        if (!report.Passed) throw new LoadBudgetException(report);
        return report;
    }

    private async Task<List<ServerTestPlayer>> JoinCrowdAsync(EmbeddedServerHost host, int population,
        int maxPopulation, int sequence, List<(ServerTestPlayer Player, string Name)> playerNames, CancellationToken ct)
    {
        List<ServerTestPlayer> players = new(population);
        if (_crowd is null) return players;
        LoadArea area = _crowd.Behaviour.Area;
        for (int index = 0; index < population; index++)
        {
            ct.ThrowIfCancellationRequested();
            string name = _driver.NextPlayerName(sequence, index);
            ServerTestPlayer player = await host.CreateTestPlayerAsync(name, ct: ct).ConfigureAwait(false);
            players.Add(player);
            playerNames.Add((player, name));
            Vec3d position = area.PlayerPosition(index, maxPopulation);
            await player.TeleportToAsync(position.X, position.Y, position.Z).ConfigureAwait(false);
        }

        return players;
    }

    private void PrepareCrowd(EmbeddedServerHost host, IReadOnlyList<ServerTestPlayer> players, int maxPopulation)
    {
        if (_crowd?.Behaviour.Action != LoadBotAction.Build) return;
        string blockCode = _crowd.Behaviour.Value!;
        foreach (ServerTestPlayer player in players)
        {
            host.RunOnGameThread(() => player.Player!.WorldData.CurrentGameMode = EnumGameMode.Creative);
            player.GiveItem(blockCode, Math.Max(1, maxPopulation));
        }
    }

    private async Task<int> SpawnHerdsAsync(EmbeddedServerHost host, List<Entity> entities, CancellationToken ct)
    {
        int spawned = 0;
        foreach (LoadHerd herd in _herds)
        {
            for (int index = 0; index < herd.Count; index++)
            {
                ct.ThrowIfCancellationRequested();
                PropertyRandom random = new(unchecked(herd.Seed + index * 0x1F123BB5));
                int x = random.NextInt32(herd.Area.MinValue.X, herd.Area.MaxValue.X);
                int y = random.NextInt32(herd.Area.MinValue.Y, herd.Area.MaxValue.Y);
                int z = random.NextInt32(herd.Area.MinValue.Z, herd.Area.MaxValue.Z);
                Vec3d position = new(x + 0.5, y + 1, z + 0.5);
                await host.Entities.SpawnAsync(herd.Code, position, entity => entities.Add(entity)).ConfigureAwait(false);
                spawned++;
            }
        }

        return spawned;
    }

    private LoadBotState[] CreateBotStates(IReadOnlyList<ServerTestPlayer> players)
    {
        if (_crowd is null) return [];
        return players.Select((player, index) => new LoadBotState(player, _crowd.Behaviour,
            new PropertyRandom(unchecked(_crowd.Behaviour.Seed + index * 0x1F123BB5)))).ToArray();
    }

    private static void RunBotTick(EmbeddedServerHost host, IReadOnlyList<LoadBotState> bots,
        int tick, LoadActionCounts actions)
    {
        host.LoadTick(() =>
        {
            foreach (LoadBotState bot in bots) bot.Advance(host, tick, actions);
        }).GetAwaiter().GetResult();
    }

    private static void EvaluateTimingBudgets(ServerProfile profile, IReadOnlyList<LoadBudgetRule> rules,
        int population, List<LoadBudgetBreach> breaches)
    {
        foreach (LoadBudgetRule rule in rules)
        {
            if (rule.Metric == LoadBudgetMetric.P99Ms)
            {
                double observed = profile.TickTimes.P99.TotalMilliseconds;
                if (observed >= rule.LimitMs)
                {
                    breaches.Add(new LoadBudgetBreach("server tick p99", rule.LimitMs, observed,
                        "ms/tick", population, profile.Ticks,
                        $"server tick p99 was {observed:0.###} ms at population {population}, meeting the strict limit of {rule.LimitMs:0.###} ms over {profile.Ticks} ticks."));
                }
                continue;
            }

            IReadOnlyDictionary<string, ServerProfileEntry> entries = rule.Kind switch
            {
                LoadAttributionKind.Mod => profile.Mods,
                LoadAttributionKind.System => profile.Systems,
                _ => throw new InvalidOperationException($"Unexpected load attribution kind {rule.Kind}."),
            };
            if (!entries.TryGetValue(rule.Name, out ServerProfileEntry? entry) || entry.Calls <= 0 || entry.Ticks != profile.Ticks)
            {
                string source = rule.Kind == LoadAttributionKind.Mod ? "mod" : "system";
                string top = string.Join(", ", entries.Values.OrderByDescending(value => value.MeanMsPerTick)
                    .Take(5).Select(value => $"{value.Name}={value.MeanMsPerTick:0.####} ms/tick"));
                if (string.IsNullOrEmpty(top)) top = "no attributed entries";
                string diagnostic = $"{source} '{rule.Name}' had no complete attribution in {profile.Ticks} measured ticks at population {population}; missing attribution has no numeric value. " +
                    (rule.Kind == LoadAttributionKind.Mod ? "Mod attribution covers registered listeners and callbacks. " : string.Empty) +
                    $"Top observed {source}s: {top}.";
                breaches.Add(new LoadBudgetBreach($"{source} {rule.Name}", rule.LimitMs, null,
                    "ms/tick", population, profile.Ticks, diagnostic));
                continue;
            }

            double mean = entry.MeanMsPerTick;
            if (mean >= rule.LimitMs)
            {
                breaches.Add(new LoadBudgetBreach($"{rule.Kind.ToString().ToLowerInvariant()} {rule.Name}",
                    rule.LimitMs, mean, "ms/tick", population, profile.Ticks,
                    $"{rule.Kind.ToString().ToLowerInvariant()} '{rule.Name}' mean was {mean:0.####} ms/tick at population {population}, meeting the strict limit of {rule.LimitMs:0.####} ms over {profile.Ticks} ticks."));
            }
        }
    }

    private static void Cleanup(EmbeddedServerHost host, WorldSnapshot snapshot, IDisposable? chunkTracking,
        List<Entity> entities, List<(ServerTestPlayer Player, string Name)> players, List<Exception> failures)
    {
        foreach ((ServerTestPlayer player, string name) in players.AsEnumerable().Reverse())
        {
            try { player.Disconnect(); }
            catch (Exception exception) { failures.Add(exception); }

            try
            {
                host.RunOnGameThread(() =>
                {
                    if (host.Server.GetClientByPlayername(name) is { } client) host.Disconnect(client);
                });
                if (host.RunOnGameThread(() => host.Server.GetClientByPlayername(name) is not null))
                    failures.Add(new InvalidOperationException($"Load bot '{name}' remained connected after cleanup."));
            }
            catch (Exception exception) { failures.Add(exception); }
        }

        foreach (Entity entity in entities.AsEnumerable().Reverse())
        {
            try
            {
                host.RunOnGameThread(() =>
                {
                    lock (host.Server.EntitySpawnSendQueue) host.Server.EntitySpawnSendQueue.Remove(entity);
                    if (entity.EntityId > 0 && ReferenceEquals(host.Api.World.GetEntityById(entity.EntityId), entity))
                        host.Api.World.DespawnEntity(entity, new EntityDespawnData { Reason = EnumDespawnReason.Removed });
                });
            }
            catch (Exception exception) { failures.Add(exception); }
        }

        try
        {
            if (chunkTracking is not null) host.RunOnGameThread(chunkTracking.Dispose);
        }
        catch (Exception exception) { failures.Add(exception); }
        try { host.RestoreSnapshot(snapshot); }
        catch (Exception exception) { failures.Add(exception); }
    }

    private IEnumerable<LoadArea> Areas()
    {
        if (_crowd is not null) yield return _crowd.Behaviour.Area;
        foreach (LoadHerd herd in _herds) yield return herd.Area;
    }

    private static void ValidateHost(EmbeddedServerHost host, VirtualClock clock)
    {
        if (!host.IsRunning) throw new InvalidOperationException("A load scenario needs a running embedded server.");
        if (host.LoopbackClientAttached) throw new NotSupportedException("A load scenario cannot step a loopback client, which reads the server's socket itself.");
        EnsureClock(host, clock);
    }

    private static void EnsureClock(EmbeddedServerHost host, VirtualClock clock)
    {
        if (!clock.IsActive || !ReferenceEquals(host.VirtualClock, clock))
            throw new InvalidOperationException("The virtual clock changed or stopped while the load scenario was running.");
    }

    private static LoadBudgetConfiguration ConfigureBudget(Action<LoadBudget>? configure, int ticks)
    {
        LoadBudget budget = new();
        configure?.Invoke(budget);
        LoadBudgetRule[] rules = [.. budget.Rules];
        if (rules.Any(rule => rule.Metric == LoadBudgetMetric.P99Ms) && ticks < TickTimeBudget.MinimumTicks)
            throw new ArgumentOutOfRangeException(nameof(ticks), ticks,
                $"A server tick p99 budget needs at least {TickTimeBudget.MinimumTicks} measured ticks.");
        return new LoadBudgetConfiguration(rules, [.. budget.SoakBudgets]);
    }

    private static void ValidateTicks(int ticks, int warmupTicks)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(ticks);
        ArgumentOutOfRangeException.ThrowIfNegative(warmupTicks);
    }

    private static void ValidatePopulations(IReadOnlyList<int> players)
    {
        if (players.Count < 2) throw new ArgumentException("A scaling curve needs at least two populations.", nameof(players));
        int previous = 0;
        foreach (int population in players)
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(population);
            if (population <= previous) throw new ArgumentException("Scaling populations must be strictly increasing.", nameof(players));
            previous = population;
        }
    }

    private sealed record LoadBudgetConfiguration(IReadOnlyList<LoadBudgetRule> Rules, IReadOnlyList<SoakBudget> SoakBudgets);
}

internal sealed class LoadActionCounts
{
    public int Sent { get; set; }
    public int Skipped { get; set; }
}
