using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Xunit;
using Zaldaryon.Pharos.Scenarios;
using Zaldaryon.Pharos.Server;
using Zaldaryon.Pharos.XUnit;

namespace Zaldaryon.Pharos.Tests.Server;

public sealed class LoadScenarioUnitTests
{
    [Fact]
    public void LoadArea_CopiesMutableBoundsAndChecksTheirOrder()
    {
        BlockPos min = new(1, 2, 3);
        BlockPos max = new(4, 5, 6);
        LoadArea area = new(min, max);
        min.X = 20;
        BlockPos returned = area.Min;
        returned.Y = 20;

        Assert.Equal(1, area.Min.X);
        Assert.Equal(2, area.Min.Y);
        Assert.Throws<ArgumentException>(() => new LoadArea(new BlockPos(2, 0, 0), new BlockPos(1, 1, 1)));
        Assert.Throws<ArgumentException>(() => new LoadArea(new BlockPos(0, 0, 0, 0), new BlockPos(1, 1, 1, 1)));
        Assert.Throws<ArgumentOutOfRangeException>(() => new LoadArea(new BlockPos(0, 0, 0, 1), new BlockPos(1, 1, 1, 1)));
    }

    [Fact]
    public void LoadBudget_UsesStrictFiniteLimitsAndRequiresEnoughP99Samples()
    {
        LoadBudget budget = new();
        budget.Mod("example").MeanMsPerTick.Below(2);
        budget.System("ServerSystem").MeanMsPerTick.Below(3);
        budget.ServerTick.P99.Below(40);

        Assert.Equal(3, budget.Rules.Count);
        Assert.Equal(LoadBudgetMetric.MeanMsPerTick, budget.Rules[0].Metric);
        Assert.Equal(LoadBudgetMetric.P99Ms, budget.Rules[2].Metric);
        Assert.Throws<ArgumentOutOfRangeException>(() => budget.Mod("example").MeanMsPerTick.Below(double.NaN));
        Assert.Throws<ArgumentOutOfRangeException>(() => budget.ServerTick.P99.Below(0));
    }

    [Theory]
    [InlineData(new double[] { 2, 1.5, 1 }, true)]
    [InlineData(new double[] { 2, 1.5, 1.5 }, false)]
    [InlineData(new double[] { 0, 0, 0 }, false)]
    public void PlayerCostCurve_RequiresStrictPerPlayerCostDecrease(double[] costs, bool expected)
    {
        PlayerCostCurve curve = new("example", [1, 2, 4], costs);

        Assert.Equal(expected, curve.IsSublinear);
    }
}

[Collection("Sequential")]
[Trait(PharosTraits.Category, PharosTraits.Live)]
[ServerWorld(seed: 352, Isolation = Isolation.Restart)]
public sealed class LoadScenarioTests : ServerScenarioBase
{
    [ServerScenario]
    public async Task RunAsync_MovesAConcurrentCrowdProfilesItAndCleansUp()
    {
        LoadArea area = AroundSpawn();
        LoadReport report = await Server.Load.Crowd(3, BotBehaviour.Wander(area, seed: 41))
            .RunAsync(ticks: 12, warmupTicks: 2,
                budget: budget => budget.System("ServerSystemEntitySimulation").MeanMsPerTick.Below(1_000));

        Assert.Equal(3, report.Players);
        Assert.Equal(12, report.Ticks);
        Assert.Equal(12, report.Samples.Count);
        Assert.True(report.ActionsSent > 0);
        Assert.NotEmpty(report.Profile.Systems);
        Assert.DoesNotContain(Server.TestPlayers, IsLoadPlayer);
    }

    [ServerScenario]
    public async Task BotBehaviours_UseTheirLiveInteractionPackets()
    {
        BlockPos spawn = Server.RunOnGameThread(() => Api!.World.DefaultSpawnPosition.AsBlockPos);
        LoadArea area = new(spawn.AddCopy(-2, -1, -2), spawn.AddCopy(2, 3, 2));
        int graniteId = Server.RunOnGameThread(() => Api!.World.GetBlock(new AssetLocation("game:rock-granite"))!.BlockId);
        int chestId = Server.RunOnGameThread(() => Api!.World.GetBlock(new AssetLocation("game:chest-east"))!.BlockId);
        Server.RunOnGameThread(() =>
        {
            for (int x = spawn.X - 2; x <= spawn.X + 2; x++)
            for (int z = spawn.Z - 2; z <= spawn.Z + 2; z++)
            {
                Api!.World.BlockAccessor.SetBlock(graniteId, new BlockPos(x, spawn.Y - 1, z));
                if (Math.Abs(x - spawn.X) > 1 || Math.Abs(z - spawn.Z) > 1)
                    Api.World.BlockAccessor.SetBlock(chestId, new BlockPos(x, spawn.Y + 1, z));
            }
        });
        using VirtualClock clock = Server.UseVirtualClock(tickMs: 50);

        using ChatLog chat = Server.Chat.Record();
        const string message = "load scenario chat packet";
        LoadReport chatted = await Server.Load.Crowd(1, BotBehaviour.Chat(area, message, seed: 2))
            .RunAsync(ticks: 30, warmupTicks: 0);
        Assert.True(chatted.ActionsSent > 0);
        Assert.Contains(chat.Messages, entry =>
            entry.PlayerName.StartsWith("PharosLoad", StringComparison.Ordinal) &&
            entry.OriginalPlainText == $"{entry.PlayerName}: {message}");

        LoadReport mined = await Server.Load.Crowd(1, BotBehaviour.Miners(area, seed: 3))
            .RunAsync(ticks: 30, warmupTicks: 0);
        Assert.True(mined.ActionsSent > 0);
        Assert.True(ReceivedPackets(mined, packetId: 3) > 0, "The miner did not send a block-break packet.");

        LoadReport built = await Server.Load.Crowd(1, BotBehaviour.Builders(area, seed: 4))
            .RunAsync(ticks: 30, warmupTicks: 0);
        Assert.True(built.ActionsSent > 0);
        Assert.True(ReceivedPackets(built, packetId: 3) > 0, "The builder did not send a block-place packet.");

        LoadReport opened = await Server.Load.Crowd(1, BotBehaviour.OpenContainers(area, seed: 5))
            .RunAsync(ticks: 30, warmupTicks: 0);
        Assert.True(opened.ActionsSent > 0);
        Assert.True(ReceivedPackets(opened, packetId: 25) > 0, "The container bot did not send a block-use packet.");

        LoadArea herdArea = new(spawn.AddCopy(-1, -1, -1), spawn.AddCopy(1, -1, 1));
        LoadReport attacked = await Server.Load.Crowd(1, BotBehaviour.AttackMobs(area, seed: 6))
            .Herd("game:chicken-hen", count: 3, herdArea, seed: 7)
            .RunAsync(ticks: 30, warmupTicks: 0);
        Assert.Equal(3, attacked.SpawnedEntities);
        Assert.True(attacked.ActionsSent > 0);
        Assert.True(ReceivedPackets(attacked, packetId: 17) > 0, "The attack bot did not send an entity-interaction packet.");

        Assert.DoesNotContain(Server.TestPlayers, IsLoadPlayer);
    }

    [ServerScenario]
    public async Task ScaleAsync_RestoresWorldBetweenPopulationsAndKeepsCallerClock()
    {
        using VirtualClock clock = Server.UseVirtualClock(tickMs: 50);
        LoadArea area = AroundSpawn();
        List<int> populations = [1, 2];
        ScalingCurve curve = await Server.Load.Crowd(1, BotBehaviour.Wander(area, seed: 71))
            .ScaleAsync(populations, ticks: 6, warmupTicks: 2, budget: _ => populations.Clear());

        Assert.Empty(populations);
        Assert.Equal([1, 2], curve.Points.Select(point => point.Players));
        Assert.All(curve.Points, point => Assert.Equal(6, point.Samples.Count));
        Assert.Same(clock, Server.VirtualClock);
        Assert.True(clock.IsActive);
        Assert.DoesNotContain(Server.TestPlayers, IsLoadPlayer);

        InvalidOperationException missing = Assert.Throws<InvalidOperationException>(() => curve.CostPerPlayer("missing-load-mod"));
        Assert.Contains("missing attribution has no numeric value", missing.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Top observed mods:", missing.Message, StringComparison.Ordinal);
    }

    [ServerScenario]
    public async Task HerdOnlyRun_OmitsPerPlayerMetrics()
    {
        LoadReport report = await Server.Load.Herd("game:chicken-hen", count: 2, AroundSpawn(), seed: 7)
            .RunAsync(ticks: 5, warmupTicks: 0);

        Assert.Equal(0, report.Players);
        Assert.Equal(2, report.SpawnedEntities);
        Assert.DoesNotContain(report.Metrics(), reading => reading.Name.EndsWith(".per-player.ms", StringComparison.Ordinal));
        Assert.All(report.Metrics(), reading => Assert.True(double.IsFinite(reading.Value), reading.Name));
    }

    [ServerScenario]
    public async Task RunAsync_CancelledAfterJoin_DisconnectsEveryLoadPlayer()
    {
        using CancellationTokenSource cancellation = new();
        LoadArea area = AroundSpawn();
        long listener = Server.RunOnGameThread(() => Api!.Event.RegisterGameTickListener(_ =>
        {
            if (Server.TestPlayers.Count(IsLoadPlayer) >= 2)
                cancellation.Cancel();
        }, 0));

        try
        {
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Server.Load.Crowd(2, BotBehaviour.Wander(area, seed: 9))
                .RunAsync(ticks: 1000, warmupTicks: 100, ct: cancellation.Token));
        }
        finally
        {
            Server.RunOnGameThread(() => Api!.Event.UnregisterGameTickListener(listener));
        }

        Assert.True(cancellation.IsCancellationRequested);
        Assert.DoesNotContain(Server.TestPlayers, IsLoadPlayer);
    }

    [ServerScenario]
    public async Task RunAsync_UsesStrictCountAndMissingAttributionBudgets()
    {
        LoadBudgetException failure;
        try
        {
            await Server.Load.Crowd(1, BotBehaviour.Wander(AroundSpawn(), seed: 4))
                .RunAsync(ticks: 5, warmupTicks: 0, budget: budget => budget
                    .EntitiesBelow(1)
                    .Mod("missing-load-mod").MeanMsPerTick.Below(10));
            throw new Xunit.Sdk.XunitException("Expected a load budget failure.");
        }
        catch (LoadBudgetException exception)
        {
            failure = exception;
        }

        Assert.Equal(5, failure.Report.Ticks);
        Assert.Contains(failure.Report.Breaches, breach => breach.Budget == "entities" && breach.Observed >= breach.Limit);
        LoadBudgetBreach missing = Assert.Single(failure.Report.Breaches, breach => breach.Budget == "mod missing-load-mod");
        Assert.Null(missing.Observed);
        Assert.Contains("missing attribution has no numeric value", missing.Diagnostic, StringComparison.Ordinal);
        Assert.DoesNotContain(Server.TestPlayers, IsLoadPlayer);
    }

    [ServerScenario]
    public async Task RunAsync_RejectsShortP99SampleBeforeJoiningPlayers()
    {
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => Server.Load
            .Crowd(1, BotBehaviour.Wander(AroundSpawn()))
            .RunAsync(ticks: 99, warmupTicks: 0, budget: budget => budget.ServerTick.P99.Below(50)));

        Assert.DoesNotContain(Server.TestPlayers, IsLoadPlayer);
    }

    private LoadArea AroundSpawn()
    {
        BlockPos spawn = Server.RunOnGameThread(() => Api!.World.DefaultSpawnPosition.AsBlockPos);
        return new LoadArea(spawn.AddCopy(-12, -1, -12), spawn.AddCopy(12, 4, 12));
    }

    private static long ReceivedPackets(LoadReport report, int packetId) => report.Profile.Bandwidth.Players.Values
        .Sum(player => player.PacketsReceivedById.TryGetValue(packetId, out long count) ? count : 0);

    private static bool IsLoadPlayer(ServerTestPlayer player) =>
        player.PlayerName?.StartsWith("PharosLoad", StringComparison.Ordinal) == true;
}
