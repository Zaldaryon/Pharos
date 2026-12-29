using System.Globalization;
using HarmonyLib;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.MathTools;
using Zaldaryon.Pharos.Events;
using Zaldaryon.Pharos.Metrics;
using Zaldaryon.Pharos.Scenarios;
using Zaldaryon.Pharos.XUnit;
using ScenarioMetrics = Zaldaryon.Pharos.Metrics.Metrics;

namespace Zaldaryon.Pharos.Server;

/// <summary>One seeded outcome and the state of its server at the end of the measurement.</summary>
public sealed class BalanceTrial
{
    internal BalanceTrial(int seed, long ticks, StateHashTick state, IReadOnlyDictionary<string, double> values)
    {
        Seed = seed;
        Ticks = ticks;
        State = state;
        Values = values;
    }

    /// <summary>The seed used by the game.</summary>
    public int Seed { get; }
    /// <summary>Server ticks elapsed during the trial.</summary>
    public long Ticks { get; }
    /// <summary>Final state hash, using the existing server state hash contract.</summary>
    public StateHashTick State { get; }
    /// <summary>Named gameplay measurements.</summary>
    public IReadOnlyDictionary<string, double> Values { get; }
}

/// <summary>Measures gameplay outcomes using a real, seeded server and its virtual clock.</summary>
public static class Balance
{
    /// <summary>Runs a measurement in a fresh server per seed and publishes its results under balance.name.</summary>
    /// <remarks>The factory must boot a new equivalent world each time. Set up inputs inside measure, after seeding. The region is inclusive and must remain loaded. Omitted outcome codes count as zero across trials.</remarks>
    public static async Task<IReadOnlyList<BalanceTrial>> RunAsync(string name, IEnumerable<int> seeds,
        System.Func<EmbeddedServerHost> freshHost, System.Func<EmbeddedServerHost, Cuboidi> region,
        System.Func<EmbeddedServerHost, CancellationToken, Task<IReadOnlyDictionary<string, double>>> measure,
        bool deterministic = false, int tickMs = 50, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(seeds);
        ArgumentNullException.ThrowIfNull(freshHost);
        ArgumentNullException.ThrowIfNull(region);
        ArgumentNullException.ThrowIfNull(measure);
        int[] ordered = seeds.Order().ToArray();
        if (ordered.Length == 0 || ordered.Distinct().Count() != ordered.Length || (!deterministic && ordered.Length < 2))
            throw new ArgumentException("Use distinct seeds, with at least two for a sampled outcome.", nameof(seeds));
        // A standalone balance scenario owns its fresh servers, so it has no
        // ServerScenarioBase to open the normal metrics scope.
        ScenarioMetricsSession? ownedMetrics = ScenarioMetrics.Current == null && ScenarioTestInfo.Current is { } info
            ? ScenarioMetricsSession.Start(info, null, null)
            : null;
        try
        {
            List<BalanceTrial> trials = [];
            foreach (int seed in ordered)
            {
                ct.ThrowIfCancellationRequested();
                await using EmbeddedServerHost host = freshHost();
                using VirtualClock clock = host.UseVirtualClock(tickMs);
                host.Random.Seed(seed);
                // Every trial receives the same warmup duration, past the creature AI's
                // uptime-dependent recently-attacked window.
                for (int warmup = 0; warmup < (30_000 + tickMs - 1) / tickMs; warmup++)
                {
                    ct.ThrowIfCancellationRequested();
                    host.Tick();
                }
                long start = host.TickCount;
                try
                {
                    IReadOnlyDictionary<string, double> values = await measure(host, ct);
                    Cuboidi bounds = region(host);
                    ValidateRegion(bounds);
                    if (host.Random.CurrentSeed != seed || !clock.IsActive)
                        throw new InvalidOperationException("A balance trial must retain its original seeded clock.");
                    StateHashTick state = host.RunOnGameThread(() => StateHashing.Sample(host, bounds, StateHashParts.All, host.TickCount));
                    if (values.Count == 0 || values.Any(x => string.IsNullOrWhiteSpace(x.Key) || !double.IsFinite(x.Value)))
                        throw new InvalidOperationException("A balance trial must return finite named outcomes.");
                    trials.Add(new BalanceTrial(seed, host.TickCount - start, state, new System.Collections.ObjectModel.ReadOnlyDictionary<string, double>(new Dictionary<string, double>(values, StringComparer.Ordinal))));
                }
                finally { host.Random.Restore(); }
            }
            Publish(name, trials, deterministic);
            return trials.AsReadOnly();
        }
        finally { ownedMetrics?.Complete(); }
    }

    private static void Publish(string name, IReadOnlyList<BalanceTrial> trials, bool deterministic)
    {
        string prefix = "balance." + name + ".";
        if (ScenarioMetrics.Current?.Snapshot().Keys.Any(key => key.StartsWith(prefix, StringComparison.Ordinal)) == true)
            throw new InvalidOperationException($"Balance scenario {name} was already published.");
        Dictionary<string, string> seedTags = new(StringComparer.Ordinal)
        {
            ["balance.seeds"] = string.Join(",", trials.Select(t => t.Seed.ToString(CultureInfo.InvariantCulture)))
        };
        foreach (string key in trials.SelectMany(t => t.Values.Keys).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal))
        {
            bool zeroWhenAbsent = key.StartsWith("production.items_per_hour.", StringComparison.Ordinal) ||
                key.StartsWith("crop.items_per_plot.", StringComparison.Ordinal) ||
                key.StartsWith("drops.mean.", StringComparison.Ordinal) ||
                key.StartsWith("drops.stddev.", StringComparison.Ordinal);
            double[] values = trials.Where(t => zeroWhenAbsent || t.Values.ContainsKey(key))
                .Select(t => t.Values.GetValueOrDefault(key)).ToArray();
            if (deterministic && (values.Length != trials.Count || values.Any(v => v != values[0])))
                throw new InvalidOperationException($"Deterministic outcome {key} differed between seeds.");
            if (values.Length != trials.Count)
            {
                foreach (BalanceTrial trial in trials.Where(t => t.Values.ContainsKey(key)))
                    ScenarioMetrics.Record(prefix + "evidence." + trial.Seed.ToString(CultureInfo.InvariantCulture) + "." + key,
                        trial.Values[key], OutcomeUnit(key));
                continue;
            }
            if (deterministic)
                ScenarioMetrics.Record(prefix + key, values[0], OutcomeUnit(key));
            else
                foreach (double value in values)
                    ScenarioMetrics.Record(prefix + key, value, OutcomeUnit(key), clock: MetricClock.Seeded, tags: seedTags);
        }
        foreach (BalanceTrial trial in trials)
        {
            string seed = prefix + "evidence." + trial.Seed.ToString(CultureInfo.InvariantCulture) + ".";
            ScenarioMetrics.Count(seed + "ticks", trial.Ticks);
            Hash(seed + "blocks", trial.State.Blocks);
            Hash(seed + "entities", trial.State.Entities);
            Hash(seed + "players", trial.State.Players);
        }
    }

    internal static MetricUnit OutcomeUnit(string key)
    {
        if (key.StartsWith("production.", StringComparison.Ordinal)) return MetricUnit.ItemsPerGameHour;
        if (key.StartsWith("crop.items_per_plot.", StringComparison.Ordinal)) return MetricUnit.ItemsPerPlot;
        if (key.StartsWith("drops.mean.", StringComparison.Ordinal) || key.StartsWith("drops.stddev.", StringComparison.Ordinal)) return MetricUnit.ItemsPerRoll;
        if (key.StartsWith("spawn.per_day.", StringComparison.Ordinal)) return MetricUnit.SpawnsPerGameDay;
        if (key.StartsWith("boss.damage_taken.", StringComparison.Ordinal)) return MetricUnit.HealthPoints;
        return key switch
        {
            "crop.days_to_maturity" => MetricUnit.GameDays,
            "drops.rolls" or "spawn.cycles" => MetricUnit.Count,
            "damage.per_hit" => MetricUnit.HealthPointsPerHit,
            "damage.taken" => MetricUnit.HealthPoints,
            "damage.hits_to_kill" => MetricUnit.Hits,
            "damage.ticks_to_kill" or "boss.ticks_to_kill" or "boss.ticks_to_defeat" => MetricUnit.Ticks,
            "damage.ms_to_kill" or "boss.ms_to_kill" or "boss.ms_to_defeat" => MetricUnit.Milliseconds,
            _ => MetricUnit.Ratio,
        };
    }

    // Two 32-bit values retain every bit in the double-valued metrics format.
    private static void Hash(string name, ulong value)
    {
        ScenarioMetrics.Count(name + ".high", (long)(value >> 32));
        ScenarioMetrics.Count(name + ".low", (long)(value & uint.MaxValue));
    }

    /// <summary>Advances a prepared processing chain for the requested game hours and measures cumulative terminal outputs.</summary>
    /// <remarks>The callback reads and drains actual terminal outputs per step, so intermediate inventories and pre-existing stock are not counted. It must advance the calendar by the supplied interval using the relevant game drivers.</remarks>
    public static async Task<IReadOnlyDictionary<string, double>> Production(EmbeddedServerHost host, double hours,
        System.Func<TimeSpan, CancellationToken, Task<IReadOnlyDictionary<string, double>>> chain, CancellationToken ct = default)
    {
        RequireSeededClock(host);
        Positive(hours, nameof(hours));
        ArgumentNullException.ThrowIfNull(chain);
        Dictionary<string, double> totals = new(StringComparer.Ordinal);
        double start = host.Calendar.TotalHours;
        double remaining = hours;
        while (remaining > 0)
        {
            ct.ThrowIfCancellationRequested();
            double step = Math.Min(remaining, 1);
            double before = host.Calendar.TotalHours;
            Add(totals, await chain(TimeSpan.FromHours(step), ct));
            if (Math.Abs(host.Calendar.TotalHours - before - step) > 1d / 3600)
                throw new InvalidOperationException("The processing chain did not advance the requested game time.");
            remaining -= step;
        }
        double elapsed = host.Calendar.TotalHours - start;
        Positive(elapsed, nameof(elapsed));
        Dictionary<string, double> result = totals.ToDictionary(p => "production.items_per_hour." + p.Key, p => p.Value / elapsed, StringComparer.Ordinal);
        result["production.total_items_per_hour"] = totals.Values.Sum() / elapsed;
        return result;
    }

    /// <summary>Measures the actual crop drops and time to maturity for prepared plots in their current season and climate.</summary>
    /// <remarks>Prepare the date, climate and planted plots before calling. Non-maturing plots are reported separately and contribute zero yield. Maturity is the last crop stage from the game's crop properties.</remarks>
    public static async Task<IReadOnlyDictionary<string, double>> CropYield(EmbeddedServerHost host,
        IReadOnlyList<BlockPos> plots, double maxHours, IPlayer? player = null, CancellationToken ct = default)
    {
        RequireSeededClock(host);
        Positive(maxHours, nameof(maxHours));
        ArgumentNullException.ThrowIfNull(plots);
        if (plots.Count == 0 || plots.Distinct().Count() != plots.Count) throw new ArgumentException("Supply distinct planted plots.", nameof(plots));
        BlockPos[] fields = plots.Select(p => p.Copy()).ToArray();
        int[] stages = host.RunOnGameThread(() => fields.Select(p =>
        {
            Block block = host.GetBlock(p.UpCopy());
            BlockCropProperties props = block.CropProps ?? throw new ArgumentException("The plot has no crop.", nameof(plots));
            int stageCount = props.GrowthStages;
            if (stageCount <= 0) throw new ArgumentException("The crop has no positive growth stage count.", nameof(plots));
            return stageCount;
        }).ToArray());
        bool[] settled = new bool[fields.Length];
        Dictionary<string, double> harvest = new(StringComparer.Ordinal);
        double elapsed = 0, maturityDays = 0, matured = 0;
        bool frozen = host.Calendar.IsFrozen;
        if (!frozen) host.Calendar.Freeze();
        try
        {
            while (true)
            {
                ct.ThrowIfCancellationRequested();
                for (int i = 0; i < fields.Length; i++)
                {
                    if (settled[i]) continue;
                    FarmlandReading crop = host.Farming.Farmland(fields[i]);
                    if (crop.CropStage >= stages[i])
                    {
                        settled[i] = true;
                        matured++;
                        maturityDays += elapsed / host.Calendar.HoursPerDay;
                        Add(harvest, BlockRoll(host, fields[i].UpCopy(), player, null));
                    }
                    else if (crop.Crop is null) settled[i] = true;
                }
                if (settled.All(v => v) || elapsed >= maxHours) break;
                double step = Math.Min(1, maxHours - elapsed);
                await host.Farming.PlayAsync(fields.Where((_, i) => !settled[i]), TimeSpan.FromHours(step), ct);
                elapsed += step;
            }
        }
        finally { if (!frozen) host.Calendar.Unfreeze(); }
        Dictionary<string, double> result = harvest.ToDictionary(p => "crop.items_per_plot." + p.Key, p => p.Value / fields.Length, StringComparer.Ordinal);
        result["crop.mature_fraction"] = matured / fields.Length;
        if (matured > 0) result["crop.days_to_maturity"] = maturityDays / matured;
        return result;
    }

    /// <summary>Measures a block or loot vessel's native drop table, including zero rolls.</summary>
    public static IReadOnlyDictionary<string, double> Drops(EmbeddedServerHost host, BlockPos pos, int rolls,
        IPlayer? player = null, ItemStack? tool = null, CancellationToken ct = default)
    {
        RequireSeededClock(host);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(rolls);
        List<IReadOnlyDictionary<string, double>> samples = [];
        for (int i = 0; i < rolls; i++)
        {
            ct.ThrowIfCancellationRequested();
            samples.Add(BlockRoll(host, pos, player, tool));
        }
        return DropStatistics(samples);
    }

    /// <summary>Measures the native harvest inventory of a fresh dead entity per roll.</summary>
    public static async Task<IReadOnlyDictionary<string, double>> Drops(EmbeddedServerHost host,
        System.Func<int, CancellationToken, Task<Entity>> corpse, int rolls, IPlayer player, CancellationToken ct = default)
    {
        RequireSeededClock(host);
        ArgumentNullException.ThrowIfNull(corpse);
        ArgumentNullException.ThrowIfNull(player);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(rolls);
        List<IReadOnlyDictionary<string, double>> samples = [];
        HashSet<long> seen = [];
        for (int i = 0; i < rolls; i++)
        {
            ct.ThrowIfCancellationRequested();
            Entity entity = await corpse(i, ct);
            samples.Add(host.RunOnGameThread(() =>
            {
                if (entity.Alive || !seen.Add(entity.EntityId)) throw new InvalidOperationException("Each roll needs a fresh dead entity.");
                return HarvestRoll(entity, player);
            }));
        }
        return DropStatistics(samples);
    }

    private static IReadOnlyDictionary<string, double> HarvestRoll(Entity entity, IPlayer player)
    {
        EntityBehavior harvest = entity.GetBehavior("harvestable") ?? throw new InvalidOperationException("The entity has no harvestable behavior.");
        // Resolve against the declared game type, not the EntityBehavior base type, so
        // the compatibility doctor can validate each required native member explicitly.
        if (AccessTools.Property(AccessTools.TypeByName("Vintagestory.GameContent.EntityBehaviorHarvestable"), "DropsGenerated").GetValue(harvest) is true)
            throw new InvalidOperationException("The corpse was already rolled.");
        AccessTools.Method(AccessTools.TypeByName("Vintagestory.GameContent.EntityBehaviorHarvestable"), "GenerateDrops").Invoke(harvest, [player]);
        InventoryBase inventory = (InventoryBase)(AccessTools.Property(AccessTools.TypeByName("Vintagestory.GameContent.EntityBehaviorHarvestable"), "Inventory")
            .GetValue(harvest) ?? throw new InvalidOperationException("Harvest inventory is missing."));
        Dictionary<string, double> tally = new(StringComparer.Ordinal);
        for (int slot = 0; slot < inventory.Count; slot++)
            if (inventory[slot].Itemstack is { } stack)
            {
                string code = stack.Collectible.Code.ToString();
                tally[code] = tally.GetValueOrDefault(code) + stack.StackSize;
            }
        return tally;
    }

    /// <summary>Counts actual creature spawns inside an area over game days with the native lockstep spawner.</summary>
    /// <remarks>Set up climate, spawn conditions and a joined player before calling. The tick budget is a safety limit, not simulated elapsed time.</remarks>
    public static IReadOnlyDictionary<string, double> SpawnRate(EmbeddedServerHost host, string code, Cuboidi area,
        double days, int maxTicks = 2_000_000, CancellationToken ct = default)
    {
        RequireSeededClock(host);
        ArgumentException.ThrowIfNullOrWhiteSpace(code);
        ArgumentNullException.ThrowIfNull(area);
        Positive(days, nameof(days));
        if (area.X2 < area.X1 || area.Y2 < area.Y1 || area.Z2 < area.Z1)
            throw new ArgumentException("Spawn area must have ordered bounds.", nameof(area));
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxTicks);
        if (!host.VirtualClock!.FollowsCalendar || !host.Calendar.IsRunning) throw new InvalidOperationException("Spawn rate requires a running virtual calendar.");
        using LockstepBackground step = host.UseLockstepBackground(BackgroundSystems.CreatureSpawning);
        if (!step.TakenOver.Contains("CreatureSpawning")) throw new InvalidOperationException("The native spawner could not run in lockstep.");
        using ServerEventLog events = host.Events.Record(ServerEvents.EntitySpawned);
        step.ScheduleCreatureSpawner();
        double start = host.Calendar.TotalDays;
        int ticks = 0;
        while (host.Calendar.TotalDays - start < days)
        {
            ct.ThrowIfCancellationRequested();
            if (ticks++ == maxTicks) throw new TimeoutException("The virtual calendar did not reach the requested number of days.");
            host.Tick();
        }
        if (step.CreatureSpawnerPasses == 0)
            throw new InvalidOperationException("No native creature spawner cycle ran during the measurement.");
        int count = events.EntitySpawned.Count(e => e.Code?.ToString() == code && Contains(area, e.Position));
        return new Dictionary<string, double>
        {
            ["spawn.per_day." + code] = count / (host.Calendar.TotalDays - start),
            ["spawn.cycles"] = step.CreatureSpawnerPasses,
        };
    }

    /// <summary>Measures loss of health through a supplied native attack, including damage suffered by the attacker.</summary>
    /// <remarks>For a player use its equipped weapon and Bot.AttackEntityAsync. For a creature invoke its native attack or target.ReceiveDamage with the game's DamageSource. The hit callback controls spacing and cooldown. The hit limit censors time to kill, rather than substituting it for an observed kill.</remarks>
    public static async Task<IReadOnlyDictionary<string, double>> Damage(EmbeddedServerHost host, Entity attacker,
        Entity target, int hits, System.Func<CancellationToken, Task> attack, CancellationToken ct = default)
    {
        RequireSeededClock(host);
        ArgumentNullException.ThrowIfNull(attacker);
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(attack);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(hits);
        if (ReferenceEquals(attacker, target) || !attacker.Alive || !target.Alive) throw new ArgumentException("Use distinct living combatants.");
        double dealt = 0, taken = 0;
        int attempts = 0;
        long start = host.TickCount;
        long startMs = host.VirtualClock!.ElapsedMilliseconds;
        while (attempts < hits && attacker.Alive && target.Alive)
        {
            ct.ThrowIfCancellationRequested();
            (double a, double t) = host.RunOnGameThread(() => (Health(attacker), Health(target)));
            await attack(ct);
            (double a2, double t2) = host.RunOnGameThread(() => (Health(attacker), Health(target)));
            dealt += Math.Max(0, t - t2);
            taken += Math.Max(0, a - a2);
            attempts++;
        }
        Dictionary<string, double> outcome = new(StringComparer.Ordinal)
        {
            ["damage.per_hit"] = attempts == 0 ? 0 : dealt / attempts,
            ["damage.taken"] = taken,
            ["damage.killed"] = target.Alive ? 0 : 1,
        };
        if (!target.Alive)
        {
            outcome["damage.hits_to_kill"] = attempts;
            outcome["damage.ticks_to_kill"] = host.TickCount - start;
            outcome["damage.ms_to_kill"] = host.VirtualClock!.ElapsedMilliseconds - startMs;
        }
        return outcome;
    }

    /// <summary>Measures a fixed-loadout boss attempt with the seeded virtual clock and native encounter phases.</summary>
    /// <remarks>
    /// Equip the combatant before measuring. The action should use the equipped item and real
    /// bot attack, or another native combat path, and control its spacing. Damage is sampled on
    /// every server tick and after each action; health loss at a phase boundary belongs to the
    /// prior phase. These are net health losses, not raw incoming damage before armour or healing.
    /// An Erel defeat is reported separately from a kill. Unobserved kill/defeat times are omitted.
    /// </remarks>
    [TimeDomain(TimeDomain.Ticks | TimeDomain.Calendar | TimeDomain.Random | TimeDomain.Background)]
    public static async Task<IReadOnlyDictionary<string, double>> BossEncounter(EmbeddedServerHost host, Entity combatant,
        BossView boss, int actions, System.Func<CancellationToken, Task> attack, CancellationToken ct = default)
    {
        RequireSeededClock(host);
        ArgumentNullException.ThrowIfNull(combatant);
        ArgumentNullException.ThrowIfNull(boss);
        ArgumentNullException.ThrowIfNull(attack);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(actions);
        (BossState Phase, double Health) Read() => host.RunOnGameThread(() =>
        {
            if (!ReferenceEquals(host.Api.World.GetEntityById(combatant.EntityId), combatant))
                throw new InvalidOperationException("The combatant is not loaded on the balance server.");
            return (host.Encounters.Boss(boss.Entity).Read(), Health(combatant));
        });
        var previous = Read();
        if (ReferenceEquals(combatant, boss.Entity) || !combatant.Alive ||
            previous.Phase.Phase is BossPhase.Dead or BossPhase.Defeated)
            throw new ArgumentException("Use a living combatant and an undefeated boss.");
        Dictionary<string, double> outcome = new(StringComparer.Ordinal);
        long startTicks = host.TickCount;
        long startMs = host.VirtualClock!.ElapsedMilliseconds;
        long? endTicks = null, endMs = null;
        BossPhase finalPhase = previous.Phase.Phase;
        Exception? samplingError = null;

        string PhaseKey(BossPhase phase) => "boss.damage_taken." + phase.ToString().ToLowerInvariant();
        outcome[PhaseKey(finalPhase)] = 0;

        void Sample()
        {
            if (endTicks.HasValue || samplingError != null) return;
            try
            {
                var current = Read();
                string key = PhaseKey(previous.Phase.Phase);
                outcome[key] = outcome.GetValueOrDefault(key) + Math.Max(0, previous.Health - current.Health);
                finalPhase = current.Phase.Phase;
                previous = current;
                if (finalPhase is BossPhase.Dead or BossPhase.Defeated)
                {
                    endTicks = host.TickCount - startTicks;
                    endMs = host.VirtualClock!.ElapsedMilliseconds - startMs;
                }
                else outcome.TryAdd(PhaseKey(finalPhase), 0);
            }
            catch (Exception ex) { samplingError = ex; }
        }

        host.RunOnGameThread(() => host.TickProcessed += Sample);
        try
        {
            for (int i = 0; i < actions && !endTicks.HasValue && combatant.Alive; i++)
            {
                ct.ThrowIfCancellationRequested();
                int beforeTick = host.TickCount;
                await attack(ct);
                if (host.TickCount == beforeTick) host.Tick();
                host.RunOnGameThread(Sample);
                if (samplingError is not null) throw new InvalidOperationException("Encounter health sampling failed.", samplingError);
            }
        }
        finally { host.RunOnGameThread(() => host.TickProcessed -= Sample); }

        outcome["boss.killed"] = finalPhase == BossPhase.Dead ? 1 : 0;
        outcome["boss.defeated"] = endTicks.HasValue ? 1 : 0;
        if (endTicks.HasValue)
        {
            string result = finalPhase == BossPhase.Dead ? "kill" : "defeat";
            outcome["boss.ticks_to_" + result] = endTicks.Value;
            outcome["boss.ms_to_" + result] = endMs!.Value;
        }
        return outcome;
    }

    private static double Health(Entity entity)
    {
        EntityBehavior health = entity.GetBehavior("health") ?? throw new InvalidOperationException("The entity has no health behavior.");
        return Math.Max(0, Convert.ToDouble(AccessTools.Property(AccessTools.TypeByName("Vintagestory.GameContent.EntityBehaviorHealth"), "Health").GetValue(health), CultureInfo.InvariantCulture));
    }

    private static IReadOnlyDictionary<string, double> BlockRoll(EmbeddedServerHost host, BlockPos pos, IPlayer? player, ItemStack? tool) =>
        host.Blocks.Drops(pos, player, tool, 1).Entries.ToDictionary(e => e.Code, e => e.Amount, StringComparer.Ordinal);

    internal static IReadOnlyDictionary<string, double> DropStatistics(IReadOnlyList<IReadOnlyDictionary<string, double>> samples)
    {
        Dictionary<string, double> result = new(StringComparer.Ordinal) { ["drops.rolls"] = samples.Count };
        foreach (string code in samples.SelectMany(x => x.Keys).Distinct(StringComparer.Ordinal))
        {
            double[] values = samples.Select(x => x.GetValueOrDefault(code)).ToArray();
            double mean = values.Average();
            result["drops.mean." + code] = mean;
            result["drops.stddev." + code] = values.Length == 1 ? 0 : Math.Sqrt(values.Sum(x => (x - mean) * (x - mean)) / (values.Length - 1));
        }
        return result;
    }

    private static void Add(Dictionary<string, double> totals, IReadOnlyDictionary<string, double> values)
    {
        foreach ((string key, double value) in values)
        {
            if (value < 0 || !double.IsFinite(value)) throw new ArgumentOutOfRangeException(nameof(values));
            totals[key] = totals.GetValueOrDefault(key) + value;
        }
    }

    private static void RequireSeededClock(EmbeddedServerHost host)
    {
        ArgumentNullException.ThrowIfNull(host);
        if (host.VirtualClock is not { IsActive: true } || host.Random.CurrentSeed is null)
            throw new InvalidOperationException("Balance measurements require a seeded virtual clock.");
    }

    private static void Positive(double value, string name)
    {
        if (!double.IsFinite(value) || value <= 0) throw new ArgumentOutOfRangeException(name);
    }

    private static void ValidateRegion(Cuboidi region)
    {
        ArgumentNullException.ThrowIfNull(region);
        long x = (long)region.X2 - region.X1 + 1, y = (long)region.Y2 - region.Y1 + 1, z = (long)region.Z2 - region.Z1 + 1;
        if (x <= 0 || y <= 0 || z <= 0 || x > 262_144 || y > 262_144 || z > 262_144 || x * y * z > 262_144)
            throw new ArgumentException("State hash region must hold 1 to 262144 blocks.", nameof(region));
    }

    private static bool Contains(Cuboidi area, Vec3d p) => p.X >= area.X1 && p.X < (double)area.X2 + 1 &&
        p.Y >= area.Y1 && p.Y < (double)area.Y2 + 1 && p.Z >= area.Z1 && p.Z < (double)area.Z2 + 1;
}
