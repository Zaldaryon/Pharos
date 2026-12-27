using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Xunit;
using Zaldaryon.Pharos.Assertions;
using Zaldaryon.Pharos.Bootstrap;
using Zaldaryon.Pharos.Core;
using Zaldaryon.Pharos.Server;
using Zaldaryon.Pharos.Tests.Support;
using Zaldaryon.Pharos.XUnit;

namespace Zaldaryon.Pharos.Tests.Server;

[Collection("Sequential")]
[Trait(PharosTraits.Category, PharosTraits.Live)]
public sealed class LiveAccessorContractTests : ServerScenarioBase
{
    [ServerScenario]
    public async Task RunAsync_AllKinds_ObservesNativeDifferencesAndRestoresWorld()
    {
        var player = await CreateTestPlayerAsync(PlayerNames.Next());
        BlockPos pos = player.Entity!.Pos.AsBlockPos.AddCopy(2, 1, 0);
        Server.SetBlock(pos, 0);
        int id = Server.Api.World.GetBlock(new AssetLocation("game:rock-granite")).BlockId;

        AccessorReport report = await AccessorContract.RunAsync(Server, pos, pos, access => access.SetBlock(id, pos));
        Assert.Equal(7, report.Outcomes.Count);
        Assert.Contains(report.Outcomes, item => item.Kind == AccessorKind.Bulk && item.Staged == 1 && item.BeforeCommitCalls == 1);
        Assert.Contains(report.Outcomes, item => item.Kind == AccessorKind.Revertable && item.HistoryEntries == 1);
        Assert.Contains(report.Outcomes, item => item.Kind == AccessorKind.Worldgen);
        Assert.Contains(report.Differences, difference => difference.Contains("BulkMinimal: OnBlockPlaced missing", StringComparison.Ordinal));
        Assert.Equal(0, Server.GetBlock(pos).BlockId);
        Assert.All(report.Outcomes, item => Assert.Null(item.ClientSynced));
    }

    [ServerScenario]
    public async Task WorldData_AllLayers_CompareCopiesAndTrackDeletes()
    {
        var player = await CreateTestPlayerAsync(PlayerNames.Next());
        BlockPos pos = player.Entity!.Pos.AsBlockPos;
        string key = "pharos:accessorcontract";
        var data = Server.WorldData;
        WorldDataLayer[] layers = [data.Chunk(pos), data.MapChunk(pos), data.Region(pos), data.Save];
        try
        {
            foreach (var layer in layers) layer.Remove(key);
            WorldDataSnapshot before = data.Snapshot(pos, pos);
            byte[] bytes = [1, 2, 3];
            foreach (var layer in layers) layer.SetBytes(key, bytes);
            bytes[0] = 99;
            foreach (var layer in layers)
            {
                byte[] read = Assert.IsType<byte[]>(layer.GetBytes(key));
                Assert.Equal(new byte[] { 1, 2, 3 }, read);
                read[0] = 77;
                Assert.Equal((byte)1, layer.GetBytes(key)![0]);
            }

            WorldDataSnapshot added = data.Snapshot(pos, pos);
            WorldDataDiff changes = WorldData.Diff(before, added);
            Assert.Equal(4, changes.Added.Count(change => change.Key == key));
            Assert.Equal(4, changes.Added.Where(change => change.Key == key).Select(change => change.Kind).Distinct().Count());

            data.Chunk(pos).SetBytes(key, []);
            data.MapChunk(pos).Remove(key);
            data.Region(pos).Set(key, 42);
            Assert.Equal(42, data.Region(pos).Get<int>(key));
            WorldDataDiff diff = WorldData.Diff(added, data.Snapshot(pos, pos));
            Assert.Contains(diff.Changed, change => change.Kind == WorldDataKind.Chunk && change.Key == key);
            Assert.Contains(diff.Changed, change => change.Kind == WorldDataKind.Region && change.Key == key);
            Assert.Contains(diff.Removed, change => change.Kind == WorldDataKind.MapChunk && change.Key == key);
            Assert.Equal(new byte[] { 1, 2, 3 }, data.Save.GetBytes(key));
        }
        finally
        {
            foreach (var layer in layers) layer.Remove(key);
        }
    }

    [ServerScenario]
    public async Task History_UndoRedo_RestoresBlocks()
    {
        var player = await CreateTestPlayerAsync(PlayerNames.Next());
        BlockPos pos = player.Entity!.Pos.AsBlockPos.AddCopy(2, 1, 0);
        Server.SetBlock(pos, 0);
        int id = Server.Api.World.GetBlock(new AssetLocation("game:rock-granite")).BlockId;
        var history = Server.History;
        history.Edit(access => access.SetBlock(id, pos));
        Assert.Equal(id, Server.GetBlock(pos).BlockId);
        Assert.Equal(1, history.Available);
        history.Undo();
        Assert.Equal(0, Server.GetBlock(pos).BlockId);
        Assert.Equal(1, history.Current);
        history.Redo();
        Assert.Equal(id, Server.GetBlock(pos).BlockId);
        Assert.Equal(0, history.Current);
        Assert.Throws<InvalidOperationException>(() => history.Redo());
    }

    [ServerScenario]
    public async Task History_UndoRedo_PreservesBlockEntityContents()
    {
        var player = await CreateTestPlayerAsync(PlayerNames.Next());
        BlockPos pos = player.Entity!.Pos.AsBlockPos.AddCopy(2, 1, 0);
        Server.SetBlock(pos, "game:chest-east");
        Assert.True(Server.Inventories.At(pos).Fill(0, "game:ingot-copper", 7));
        var history = Server.History;
        history.Edit(access => access.SetBlock(0, pos));
        Assert.Null(Server.GetBlockEntity(pos));
        history.Undo();
        Assert.Equal(7, Server.Inventories.At(pos).Count("game:ingot-copper"));
        history.Redo();
        Assert.Null(Server.GetBlockEntity(pos));
    }

    [ServerScenario]
    public async Task Decors_AirHost_IsDetected()
    {
        var player = await CreateTestPlayerAsync(PlayerNames.Next());
        BlockPos pos = player.Entity!.Pos.AsBlockPos.AddCopy(2, 1, 0);
        Server.SetBlock(pos, 0);
        Server.RunOnGameThread(() =>
        {
            IBlockAccessor access = Server.Api.World.BlockAccessor;
            Block decor = access.GetBlock(new AssetLocation("game:rock-granite"));
            Assert.True(access.SetDecor(decor, pos, BlockFacing.UP));
        });
        Assert.NotEmpty(Server.Blocks.Decors(pos));
        Assert.Throws<PharosAssertException>(() => PharosAssert.NoOrphanDecors(Server, pos, pos));
        Assert.True(Server.Blocks.BreakDecor(pos));
        PharosAssert.NoOrphanDecors(Server, pos, pos);
    }
}


[Collection("Sequential")]
public sealed class LiveAccessorContractSyncTests : ClientServerScenarioBase
{
    protected override HeadlessClientOptions ClientOptions => new()
    {
        BootMode = ClientBootMode.Engine,
        Width = 640,
        Height = 360,
    };

    [ClientServerScenario]
    public async Task RunAsync_PlainAndBulk_ObserveRealClientSynchronization()
    {
        await Session!.StepFramesAsync(30);
        var spawn = Client!.Client.EntityPlayer.Pos;
        BlockPos pos = new((int)spawn.X + 2, (int)spawn.Y + 1, (int)spawn.Z, 0);
        var host = ServerHost!;
        host.SetBlock(pos, 0);
        int granite = host.Api.World.GetBlock(new AssetLocation("game:rock-granite")).BlockId;
        var report = await AccessorContract.RunAsync(host, pos, pos,
            access => access.SetBlock(granite, pos), AccessorKind.Bulk, Session);
        Assert.Equal(2, report.Outcomes.Count);
        Assert.All(report.Outcomes, outcome => Assert.True(outcome.ClientSynced == true));
        Assert.Equal(0, host.GetBlock(pos).BlockId);
    }
}
