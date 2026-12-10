using Vintagestory.API.MathTools;
using Xunit;
using Zaldaryon.Pharos.Metrics;
using PharosMetrics = Zaldaryon.Pharos.Metrics.Metrics;
using Zaldaryon.Pharos.Scenarios;
using Zaldaryon.Pharos.Variants;
using Zaldaryon.Pharos.XUnit;

namespace Zaldaryon.Pharos.Tests.Variants;

[ServerWorld(Isolation = Isolation.Rollback)]
public sealed class VariantsLiveTests : ServerScenarioBase
{
    private sealed class WorldOptionVariants : VariantSet
    {
        public WorldOptionVariants()
        {
            Add("passive", new WorldConfigVariant("creatureHostility", "passive"));
            Add("off", new WorldConfigVariant("creatureHostility", "off"));
        }
    }

    [ServerTheory]
    [CollectMetrics(Metric.World)]
    [Variants("old", "new", Repeat = 2, Interleave = true)]
    public Task InlineVariants_TagMetricsAndReusePooledServer(string variant)
    {
        Assert.True(variant is "old" or "new");
        PharosMetrics.Count("variant.work", variant == "old" ? 1 : 2, MetricDirection.LowerIsBetter);

        MetricsCollector? current = PharosMetrics.Current;
        Assert.NotNull(current);
        MetricSeries series = current!.Snapshot()["variant.work"];
        Assert.Equal(variant, series.Tags["variant"]);
        Assert.Equal(variant, ScenarioTestInfo.Current?.Configuration?["variant"]);
        return Task.CompletedTask;
    }

    [ServerTheory]
    [Variants(typeof(WorldOptionVariants))]
    public Task WorldConfigVariant_AppliesConfiguredValue(string variant)
    {
        string configured = Server.Api.World.Config.GetString("creatureHostility");
        Assert.Equal(variant, configured);
        return Task.CompletedTask;
    }

    [ServerScenario]
    public async Task ScenarioCompareAsync_DetectsEntityAndEventBehaviouralDiffs()
    {
        BlockPos origin = Server.Api.World.DefaultSpawnPosition.AsBlockPos.Copy();

        VariantComparisonResult result = await Scenario.CompareAsync(
            a: () =>
            {
                PharosMetrics.Count("custom.spawns", 0, MetricDirection.LowerIsBetter);
                Server.Ticks(2);
            },
            b: () =>
            {
                Server.SpawnEntity("game:chicken-hen", origin.UpCopy(1));
                PharosMetrics.Count("custom.spawns", 1, MetricDirection.LowerIsBetter);
                Server.Ticks(2);
            },
            repeat: 2,
            options: new VariantCompareOptions
            {
                LabelA = "baseline",
                LabelB = "spawns-hen",
                CollectMetrics = Metric.World,
                CaptureStateHash = true,
                CaptureEvents = true,
                CaptureEntities = true,
            });

        Assert.Equal(VariantVerdict.Regressed, result.Metric("custom.spawns").Verdict);
        Assert.False(result.Metric("custom.spawns").NotRegressed(MetricBudget.Zero));
        Assert.True(result.HasBehaviouralDiff);
        Assert.NotNull(result.FirstDifferingTick);
        Assert.Equal(1, result.Entities.OnlyInB["game:chicken-hen"]);
        Assert.Equal(EventDiff.None, result.Events.Except("game:chicken-hen"));
    }
}
