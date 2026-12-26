using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.MathTools;
using Xunit;
using Zaldaryon.Pharos.Metrics;
using Zaldaryon.Pharos.Server;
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
            collector.Record("balance.crop", value, MetricUnit.Ratio, clock: MetricClock.Seeded);
        MetricSummary summary = collector.Summaries()["balance.crop"];
        Assert.Equal("seeded", summary.Clock);
        Assert.Equal(new double[] { 1, 2, 3 }, summary.SeedSamples);
        Assert.Equal(2, summary.Mean);
        Assert.True(summary.MeanConfidenceLow < 1);
        Assert.True(summary.MeanConfidenceHigh > 3);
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
        Assert.All(trials, trial =>
        {
            Assert.Equal(2, trial.Values["drops.rolls"]);
            Assert.NotEqual(0UL, trial.State.Blocks);
        });
    }
}
