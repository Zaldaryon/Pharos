using System.Threading.Tasks;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Xunit;
using Zaldaryon.Pharos.Server;
using Zaldaryon.Pharos.World;
using Zaldaryon.Pharos.XUnit;

namespace Zaldaryon.Pharos.Tests.World;

[Collection("Sequential")]
[ServerWorld(seed: 4242)]
public sealed class TestPlotLiveTests : ServerScenarioBase
{
    [ServerScenario]
    public async Task AllocatePlot_ConcurrentLeasesAreIsolated_AndResetPreservesOtherChunks()
    {
        TestPlot[] plots = await Task.WhenAll(Server.Plots.AllocateAsync(8, 8), Server.Plots.AllocateAsync(8, 8));
        using TestPlot first = plots[0];
        using TestPlot second = plots[1];

        BlockPos firstOrigin = first.Origin;
        BlockPos secondOrigin = second.Origin;
        Assert.NotEqual(firstOrigin.X / 32, secondOrigin.X / 32);

        int clayId = Server.RunOnGameThread(() => Api.World.GetBlock(new AssetLocation("game:rawclay-blue-none"))!.BlockId);
        int graniteId = Server.RunOnGameThread(() => Api.World.GetBlock(new AssetLocation("game:rock-granite"))!.BlockId);
        BlockPos spawn = Server.RunOnGameThread(() => Server.Server.DefaultSpawnPosition.AsBlockPos.Copy());
        int spawnSentinelId = Server.RunOnGameThread(() =>
        {
            int current = Api.World.BlockAccessor.GetBlock(spawn.AddCopy(1, 2, 1)).BlockId;
            return current == graniteId ? clayId : graniteId;
        });
        string firstBaseline = first.BlockAt(1, 2, 1).Code.ToString();

        first.SetBlock(1, 2, 1, "game:rawclay-blue-none");
        second.SetBlock(1, 2, 1, graniteId);
        Server.SetBlock(spawn.AddCopy(1, 2, 1), spawnSentinelId);

        SchematicPlacement[] placements = await Task.WhenAll(
            first.PlaceSchematicAsync(SchematicTests.Room, new BlockPos(0, 0, 0)),
            second.PlaceSchematicAsync(SchematicTests.Room, new BlockPos(0, 0, 0)));
        Assert.Equal(2, placements.Length);
        Assert.Equal("game:chest-east", first.BlockAt(1, 1, 1).Code.ToString());
        Assert.Equal("game:chest-east", second.BlockAt(1, 1, 1).Code.ToString());

        first.Reset();

        Assert.Equal(firstBaseline, first.BlockAt(1, 2, 1).Code.ToString());
        Assert.Equal("game:rock-granite", second.BlockAt(0, 0, 0).Code.ToString());
        Assert.NotNull(Server.RunOnGameThread(() => Api.World.BlockAccessor.GetBlockEntity(secondOrigin.AddCopy(1, 1, 1))));
        Assert.Equal(spawnSentinelId, Server.RunOnGameThread(() => Api.World.BlockAccessor.GetBlock(spawn.AddCopy(1, 2, 1)).BlockId));

        first.SetBlock(1, 2, 1, clayId);
        first.Dispose();
        Assert.Throws<ObjectDisposedException>(() => first.BlockAt(1, 2, 1));

        using TestPlot replacement = await Server.Plots.AllocateAsync(8, 8);
        Assert.Equal(firstOrigin, replacement.Origin);
    }

    [ServerScenario]
    public async Task PlaceSchematic_RejectsBoundsBeforeChangingThePlot_AndRestoresBlockEntities()
    {
        using TestPlot plot = await Server.Plots.AllocateAsync(8, 8);
        BlockPos origin = plot.Origin;
        string baseline = plot.BlockAt(7, 1, 7).Code.ToString();
        string chestBaseline = plot.BlockAt(2, 1, 2).Code.ToString();

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            plot.PlaceSchematicAsync(SchematicTests.Room, new BlockPos(5, 0, 5)));
        Assert.Equal(baseline, plot.BlockAt(7, 1, 7).Code.ToString());

        SchematicPlacement placement = await plot.PlaceSchematicAsync(SchematicTests.Room, new BlockPos(1, 0, 1));
        Assert.Equal(origin.AddCopy(1, 0, 1), placement.Start);
        Assert.Equal("game:chest-east", plot.BlockAt(2, 1, 2).Code.ToString());
        Assert.NotNull(Server.RunOnGameThread(() => Api.World.BlockAccessor.GetBlockEntity(origin.AddCopy(2, 1, 2))));

        plot.Reset();
        Assert.Equal(baseline, plot.BlockAt(7, 1, 7).Code.ToString());
        Assert.Equal(chestBaseline, plot.BlockAt(2, 1, 2).Code.ToString());
        Assert.Null(Server.RunOnGameThread(() => Api.World.BlockAccessor.GetBlockEntity(origin.AddCopy(2, 1, 2))));

        await plot.PlaceSchematicAsync(SchematicTests.Room, new BlockPos(1, 0, 1));
        await new ScenarioContext(Server, client: null, session: null).DisposeAsync(System.Threading.CancellationToken.None);

        Assert.Throws<ObjectDisposedException>(() => plot.BlockAt(2, 1, 2));
        Assert.Equal(chestBaseline, Server.RunOnGameThread(() => Api.World.BlockAccessor.GetBlock(origin.AddCopy(2, 1, 2)).Code.ToString()));
        Assert.Null(Server.RunOnGameThread(() => Api.World.BlockAccessor.GetBlockEntity(origin.AddCopy(2, 1, 2))));

        using TestPlot replacement = await Server.Plots.AllocateAsync(8, 8);
        Assert.Equal(origin, replacement.Origin);
    }
}
