using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.MathTools;
using Xunit;
using Zaldaryon.Pharos.Metrics;
using Zaldaryon.Pharos.Server;
using Zaldaryon.Pharos.Scenarios;
using Zaldaryon.Pharos.XUnit;

namespace Zaldaryon.Pharos.Tests.Server;

public sealed class BalanceTests
{
    [Fact]
    public void Drops_IncludeZeroRollsAndReportSpread()
    {
        var result = Balance.DropStatistics([
            new Dictionary<string, double> { ["game:rock-granite"] = 2 },
            new Dictionary<string, double>(),
            new Dictionary<string, double> { ["game:rock-granite"] = 4 },
        ]);
        Assert.Equal(2, result["drops.mean.game:rock-granite"]);
        Assert.Equal(2, result["drops.stddev.game:rock-granite"]);
    }

    [Fact]
    public void SeededMetric_PreservesSamplesAndMeanInterval()
    {
        MetricsCollector collector = new();
        foreach (double value in new double[] { 1, 2, 3 })
            collector.Record("balance.crop", value, MetricUnit.ItemsPerPlot, clock: MetricClock.Seeded,
                tags: new Dictionary<string, string> { ["balance.seeds"] = "-3,4,5" });
        MetricSummary summary = collector.Summaries()["balance.crop"];
        Assert.Equal("seeded", summary.Clock);
        Assert.Equal("items/plot", summary.Unit);
        Assert.Equal(new[] { -3, 4, 5 }, summary.SeedIds);
        Assert.Equal(new double[] { 1, 2, 3 }, summary.SeedSamples);
        Assert.Equal(2, summary.Mean);
        Assert.True(summary.MeanConfidenceLow < 1);
        Assert.True(summary.MeanConfidenceHigh > 3);
    }
    [Theory]
    [InlineData("production.items_per_hour.game:bread", MetricUnit.ItemsPerGameHour)]
    [InlineData("crop.items_per_plot.game:carrot", MetricUnit.ItemsPerPlot)]
    [InlineData("crop.days_to_maturity", MetricUnit.GameDays)]
    [InlineData("drops.mean.game:stone", MetricUnit.ItemsPerRoll)]
    [InlineData("spawn.per_day.game:chicken-hen", MetricUnit.SpawnsPerGameDay)]
    [InlineData("damage.per_hit", MetricUnit.HealthPointsPerHit)]
    [InlineData("damage.taken", MetricUnit.HealthPoints)]
    [InlineData("damage.hits_to_kill", MetricUnit.Hits)]
    [InlineData("damage.ticks_to_kill", MetricUnit.Ticks)]
    [InlineData("damage.ms_to_kill", MetricUnit.Milliseconds)]
    [InlineData("boss.damage_taken.present", MetricUnit.HealthPoints)]
    [InlineData("boss.ticks_to_kill", MetricUnit.Ticks)]
    [InlineData("boss.ms_to_kill", MetricUnit.Milliseconds)]
    [InlineData("boss.ticks_to_defeat", MetricUnit.Ticks)]
    [InlineData("boss.ms_to_defeat", MetricUnit.Milliseconds)]
    public void Outcomes_UseNamedGameplayUnits(string key, MetricUnit expected)
    {
        Assert.Equal(expected, Balance.OutcomeUnit(key));
        Assert.True(MetricFormat.TryParseUnit(MetricFormat.Unit(expected), out MetricUnit parsed));
        Assert.Equal(expected, parsed);
    }

}

[Collection("Sequential")]
public sealed class BalanceLiveTests : ServerScenarioBase
{
    [ServerScenario]
    [BalanceScenario]
    public async Task NativeFirepit_ReportsCookedOutputPerCalendarHour()
    {
        var host = Host!;
        ServerTestPlayer player = await CreateTestPlayerAsync("BalanceFire");
        using VirtualClock clock = host.UseVirtualClock();
        host.Random.Seed(43);
        BlockPos pos = player.Entity!.Pos.AsBlockPos.AddCopy(2, 0, 0);
        host.SetBlock(pos, "game:firepit-extinct");
        FirepitFacade firepit = host.Processing.Firepit(pos);
        player.GiveItem("game:torch-basic-lit-up");
        firepit.Fill(FirepitSlot.Fuel, "game:firewood", 3).Fill(FirepitSlot.Input, "game:fish-raw", 1);
        firepit.IgniteWithTorch(player, secondsHeld: 4);
        host.Calendar.Freeze();
        try
        {
            var measured = await Balance.Production(host, 1, async (span, ct) =>
            {
                await firepit.RunAsync(TimeSpan.FromSeconds(80), ct);
                host.Calendar.Advance(span);
                var output = firepit.State.Output;
                return output is { } item ? new Dictionary<string, double> { [item.Code] = item.Quantity } : new Dictionary<string, double>();
            });
            Assert.Equal(1, measured["production.items_per_hour.game:fish-cooked"], 3);
        }
        finally { host.Calendar.Unfreeze(); }
    }

    [ServerScenario]
    [BalanceScenario]
    public async Task ImmaturePlots_AreCensoredRatherThanReportedAsMature()
    {
        var host = Host!;
        ServerTestPlayer player = await CreateTestPlayerAsync("BalanceCrop");
        using VirtualClock clock = host.UseVirtualClock();
        host.Random.Seed(44);
        BlockPos pos = player.Entity!.Pos.AsBlockPos.AddCopy(2, -1, 0);
        host.RunOnGameThread(() => player.Player!.WorldData.CurrentGameMode = EnumGameMode.Creative);
        host.Farming.PlaceField(pos, "game:farmland-moist-medium");
        using var climate = host.Climate.Override(new Cuboidi(pos.X - 2, pos.Y - 2, pos.Z - 2, pos.X + 2, pos.Y + 2, pos.Z + 2), temperature: 20);
        Assert.True(await host.Farming.PlantAsync(player, pos, "game:seeds-carrot"));
        var result = await Balance.CropYield(host, [pos], 1, player.Player);
        Assert.Equal(0, result["crop.mature_fraction"]);
        Assert.False(result.ContainsKey("crop.days_to_maturity"));
    }

    [ServerScenario(TimeoutMs = 240_000)]
    [BalanceScenario]
    public async Task MaturingPlot_ReportsActualCropYieldAndElapsedDays()
    {
        var host = Host!;
        ServerTestPlayer player = await CreateTestPlayerAsync("BalanceRipe");
        using VirtualClock clock = host.UseVirtualClock();
        host.Random.Seed(45);
        BlockPos pos = player.Entity!.Pos.AsBlockPos.AddCopy(2, -1, 0);
        host.RunOnGameThread(() => player.Player!.WorldData.CurrentGameMode = EnumGameMode.Creative);
        host.Farming.PlaceField(pos, "game:farmland-moist-medium");
        using var climate = host.Climate.Override(new Cuboidi(pos.X - 2, pos.Y - 2, pos.Z - 2, pos.X + 2, pos.Y + 2, pos.Z + 2), temperature: 20);
        Assert.True(await host.Farming.PlantAsync(player, pos, "game:seeds-carrot"));
        // Keep the planted field's real growth timer and let the game advance the final stage.
        // Adjacent fresh water sustains the field over the growth interval.
        host.SetBlock(pos.AddCopy(1, 0, 0), "game:water-still-7");
        int finalStage = host.RunOnGameThread(() => host.GetBlock(pos.UpCopy()).CropProps.GrowthStages);
        Assert.True(finalStage > 1);
        host.SetBlock(pos.UpCopy(), $"game:crop-carrot-{finalStage - 1}");
        var result = await Balance.CropYield(host, [pos], 1000, player.Player);
        Assert.Equal(finalStage, host.Farming.Farmland(pos).CropStage);
        Assert.Equal(1, result["crop.mature_fraction"]);
        Assert.InRange(result["crop.days_to_maturity"], 1d / host.Calendar.HoursPerDay, 1000d / host.Calendar.HoursPerDay);
        Assert.Contains(result, entry => entry.Key.StartsWith("crop.items_per_plot.", StringComparison.Ordinal) && entry.Value > 0);
    }

    [ServerScenario]
    [BalanceScenario]
    public async Task NativeLootVessel_ReportsItsLootTable()
    {
        var host = Host!;
        ServerTestPlayer player = await CreateTestPlayerAsync("BalanceVessel");
        using VirtualClock clock = host.UseVirtualClock();
        host.Random.Seed(48);
        BlockPos pos = player.Entity!.Pos.AsBlockPos.AddCopy(2, 0, 0);
        string code = host.RunOnGameThread(() => host.Api.World.Blocks
            .First(block => block?.GetType().Name == "BlockLootVessel").Code.ToString());
        host.SetBlock(pos, code);
        var result = Balance.Drops(host, pos, 50, player.Player);
        Assert.Contains(result, entry => entry.Key.StartsWith("drops.mean.", StringComparison.Ordinal) && entry.Value > 0);
        Assert.Equal(50, result["drops.rolls"]);
    }

    [ServerScenario]
    [BalanceScenario]
    public async Task NativeCorpseDrops_UseHarvestInventoryAndDistinctRolls()
    {
        var host = Host!;
        ServerTestPlayer player = await CreateTestPlayerAsync("BalanceHarvest");
        using VirtualClock clock = host.UseVirtualClock();
        host.Random.Seed(46);
        var result = await Balance.Drops(host, async (roll, _) =>
        {
            Entity hen = await host.Entities.SpawnAsync("game:chicken-hen", player.Entity!.Pos.XYZ.AddCopy(2 + roll, 0, 0));
            host.RunOnGameThread(() => hen.Die(EnumDespawnReason.Death, new DamageSource { Source = EnumDamageSource.Void }));
            Assert.False(hen.Alive);
            return hen;
        }, 3, player.Player!);
        Assert.Equal(3, result["drops.rolls"]);
        Assert.Contains(result, entry => entry.Key.StartsWith("drops.mean.", StringComparison.Ordinal) && entry.Value > 0);
    }

    [ServerScenario(TimeoutMs = 240_000)]
    [BalanceScenario]
    [ServerWorld(playStyle: "surviveandbuild")]
    public async Task NativeSpawner_ExecutesRealCyclesBeforeReportingRate()
    {
        var host = Host!;
        ServerTestPlayer player = await CreateTestPlayerAsync("BalanceSpawn");
        host.RunOnGameThread(() => player.Player!.WorldData.CurrentGameMode = EnumGameMode.Survival);
        await host.WaitForBackgroundWorkAsync();
        using VirtualClock clock = host.UseVirtualClock(tickMs: 250);
        host.Random.Seed(47);
        BlockPos p = player.Entity!.Pos.AsBlockPos;
        int startTick = host.TickCount;
        var result = Balance.SpawnRate(host, "game:chicken-hen",
            new Cuboidi(p.X - 64, p.Y - 32, p.Z - 64, p.X + 64, p.Y + 32, p.Z + 64), 0.05, maxTicks: 3000);
        Assert.InRange(result["spawn.cycles"], 1d, (double)(host.TickCount - startTick));
        Assert.True(double.IsFinite(result["spawn.per_day.game:chicken-hen"]));
        Assert.True(result["spawn.per_day.game:chicken-hen"] >= 0);
    }

    [ServerScenario]
    [BalanceScenario]
    public async Task NativeDropsAndDamage_AreMeasuredWithSeededGameTime()
    {
        var host = Host!;
        ServerTestPlayer player = await CreateTestPlayerAsync("BalanceLive");
        using VirtualClock clock = host.UseVirtualClock();
        host.Random.Seed(42);
        BlockPos pos = player.Entity!.Pos.AsBlockPos.AddCopy(2, 0, 0);
        host.SetBlock(pos, "game:rock-granite");
        var drops = Balance.Drops(host, pos, 3, player.Player);
        Assert.Equal(3, drops["drops.rolls"]);

        Entity hen = await host.Entities.SpawnAsync("game:chicken-hen", player.Entity.Pos.XYZ.AddCopy(2, 0, 0));
        var damage = await Balance.Damage(host, player.Entity, hen, 1, _ =>
        {
            host.RunOnGameThread(() => hen.ReceiveDamage(new DamageSource
            {
                Source = EnumDamageSource.Player,
                Type = EnumDamageType.BluntAttack,
                SourceEntity = player.Entity
            }, 1f));
            host.Tick();
            return Task.CompletedTask;
        });
        Assert.True(damage["damage.per_hit"] > 0);
        Assert.Equal(0, damage["damage.killed"]);
        Assert.False(damage.ContainsKey("damage.hits_to_kill"));
        Assert.False(damage.ContainsKey("damage.ms_to_kill"));

        Entity lethalTarget = await host.Entities.SpawnAsync("game:chicken-hen", player.Entity.Pos.XYZ.AddCopy(3, 0, 0));
        var killed = await Balance.Damage(host, player.Entity, lethalTarget, 1, _ =>
        {
            clock.Advance(TimeSpan.FromMilliseconds(1000));
            host.RunOnGameThread(() => lethalTarget.ReceiveDamage(new DamageSource
            {
                Source = EnumDamageSource.Void,
                Type = EnumDamageType.BluntAttack,
                SourceEntity = player.Entity
            }, 1000f));
            return Task.CompletedTask;
        });
        Assert.False(lethalTarget.Alive);
        Assert.Equal(1, killed["damage.killed"]);
        Assert.Equal(1, killed["damage.hits_to_kill"]);
        Assert.True(killed["damage.ticks_to_kill"] > 0);
        Assert.True(killed["damage.ms_to_kill"] >= 1000);
    }
}

[Collection("Sequential")]
public sealed class BalanceRepeatTests
{
    [ServerScenario(TimeoutMs = 240_000)]
    [BalanceScenario]
    public async Task IndependentSeeds_ReturnEvidenceForEveryTrial()
    {
        Zaldaryon.Pharos.Platform.HeadlessPlatformResolver.Initialize();
        var trials = await Balance.RunAsync("stone", [41, 42], () => EmbeddedServerHost.Boot(new ServerWorldOptions
        {
            Seed = "41",
            WorldName = "PharosBalance",
            PlayStyle = "creativebuilding",
            WorldType = "superflat",
        }),
        host =>
        {
            BlockPos p = host.DefaultSpawnPosition.AsBlockPos;
            return new Cuboidi(p.X, p.Y, p.Z, p.X + 3, p.Y + 3, p.Z + 3);
        },
        async (host, ct) =>
        {
            using ServerTestPlayer player = await host.JoinPlayerAsync("BalanceRepeat");
            BlockPos pos = host.DefaultSpawnPosition.AsBlockPos.AddCopy(2, 0, 0);
            host.SetBlock(pos, "game:rock-granite");
            return Balance.Drops(host, pos, 2, player.Player, ct: ct);
        });
        Assert.Equal(new[] { 41, 42 }, trials.Select(t => t.Seed));
        var metrics = Assert.IsAssignableFrom<IReadOnlyDictionary<string, MetricSummary>>(ScenarioAttemptState.Current?.Metrics);
        Assert.Equal(new[] { 41, 42 }, metrics["balance.stone.drops.rolls"].SeedIds);
        Assert.Equal("count", metrics["balance.stone.drops.rolls"].Unit);
        Assert.Equal(trials[0].Ticks, metrics["balance.stone.evidence.41.ticks"].Value);
        Assert.All(trials, trial =>
        {
            Assert.Equal(2, trial.Values["drops.rolls"]);
            Assert.NotEqual(0UL, trial.State.Blocks);
        });
    }
}
