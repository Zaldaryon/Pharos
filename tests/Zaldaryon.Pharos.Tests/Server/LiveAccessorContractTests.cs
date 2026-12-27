using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Xunit;
using Zaldaryon.Pharos.Assertions;
using Zaldaryon.Pharos.Bootstrap;
using Zaldaryon.Pharos.Core;
using Zaldaryon.Pharos.Server;
using Zaldaryon.Pharos.Tests.Support;
using Zaldaryon.Pharos.Timing;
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
        var revertable = Assert.Single(report.Outcomes, item => item.Kind == AccessorKind.Revertable);
        Assert.Equal(1, revertable.HistoryEntries);
        Assert.Equal(1, revertable.HistoryStoreCalls);
        Assert.Equal(2, revertable.HistoryRestoreCalls);
        var bulk = Assert.Single(report.Outcomes, item => item.Kind == AccessorKind.Bulk);
        Assert.Equal(id, Assert.Single(bulk.StagedBlockIds).Value);
        Assert.Equal(1, bulk.CommittedUpdates);
        Assert.Equal(0, Assert.Single(report.Outcomes, item => item.Kind == AccessorKind.BulkMinimal).BeforeCommitCalls);
        Assert.Contains(report.Outcomes, item => item.Kind == AccessorKind.Worldgen);
        Assert.Contains(report.Differences, difference => difference.Contains("Worldgen: OnBlockPlaced missing", StringComparison.Ordinal));
        Assert.Equal(0, Server.GetBlock(pos).BlockId);
        Assert.All(report.Outcomes, item => Assert.Null(item.ClientSynced));
        var offset = pos.Copy();
        offset.SetDimension(1);
        await Assert.ThrowsAsync<ArgumentException>(() => AccessorContract.RunAsync(
            Server, offset, offset, _ => { }, AccessorKind.Worldgen));
    }

    [ServerScenario]
    public async Task RunAsync_AgainstLightAndFluid_RestoresLoadedColumn()
    {
        var player = await CreateTestPlayerAsync(PlayerNames.Next());
        BlockPos pos = player.Entity!.Pos.AsBlockPos.AddCopy(2, 1, 0);
        BlockPos fluid = pos.AddCopy(1, 0, 0);
        Server.SetBlock(pos, 0);
        Server.SetBlock(fluid, 0);
        int light = Server.Api.World.GetBlock(new AssetLocation("game:fire")).BlockId;
        int water = Server.Api.World.GetBlock(new AssetLocation("game:water-still-7")).BlockId;
        Assert.NotEqual(0, light);
        Assert.NotEqual(0, water);
        var report = await AccessorContract.RunAsync(Server, pos, fluid, accessor =>
        {
            accessor.SetBlock(light, pos);
            accessor.SetBlock(water, fluid, BlockLayersAccess.Fluid);
        }, AccessorKind.Bulk | AccessorKind.Worldgen);
        var worldgen = Assert.Single(report.Outcomes, item => item.Kind == AccessorKind.Worldgen);
        Assert.DoesNotContain(worldgen.Differences, item => item.Contains("fluid block expected", StringComparison.Ordinal));
        Assert.DoesNotContain(worldgen.Differences, item => item.Contains("solid block expected", StringComparison.Ordinal));
        // The loaded-column native worldgen path differs from runtime lighting and BE callbacks.
        // The contract reports the actual discrepancy rather than normalizing it away.
        Assert.Contains(worldgen.Differences, item => item.Contains("light expected", StringComparison.Ordinal));
        Assert.Equal(0, Server.GetBlock(pos).BlockId);
        Assert.Equal(0, Server.RunOnGameThread(() => Server.Api.World.BlockAccessor.GetBlock(fluid, BlockLayersAccess.Fluid).BlockId));
    }

    [ServerScenario]
    public async Task RunAsync_RejectsReentryAndRestoresAfterCallbackFailure()
    {
        var player = await CreateTestPlayerAsync(PlayerNames.Next());
        BlockPos pos = player.Entity!.Pos.AsBlockPos.AddCopy(2, 1, 0);
        Server.SetBlock(pos, 0);
        int granite = Server.Api.World.GetBlock(new AssetLocation("game:rock-granite")).BlockId;
        var layer = Server.WorldData.MapChunk(pos);
        string key = "pharos:accessor-rollback";
        layer.Set(key, 42);
        try
        {
            await Assert.ThrowsAsync<InvalidOperationException>(() => AccessorContract.RunAsync(Server, pos, pos, access =>
            {
                access.SetBlock(granite, pos);
                layer.Set(key, 99);
                AccessorContract.RunAsync(Server, pos, pos, _ => { }, AccessorKind.Plain).GetAwaiter().GetResult();
            }, AccessorKind.Plain));
            Assert.Equal(0, Server.GetBlock(pos).BlockId);
            Assert.Equal(42, layer.Get<int>(key));
            var report = await AccessorContract.RunAsync(Server, pos, pos, _ => Assert.Equal(42, layer.Get<int>(key)), AccessorKind.Bulk);
            Assert.Equal(2, report.Outcomes.Count);
        }
        finally { layer.Remove(key); }
    }

    [ServerScenario]
    public async Task WorldData_MapChunkRollback_RespectsFilterAndStateHash()
    {
        var player = await CreateTestPlayerAsync(PlayerNames.Next());
        var pos = player.Entity!.Pos.AsBlockPos;
        var layer = Server.WorldData.MapChunk(pos);
        const string restored = "pharos:mapchunk-restore";
        const string retained = "pharos:mapchunk-retain";
        const string added = "pharos:mapchunk-added";
        try
        {
            layer.Set(restored, 7);
            layer.Set(retained, 11);
            layer.Remove(added);
            var snapshot = Server.TakeSnapshot();
            layer.Set(restored, 42);
            layer.Set(retained, 99);
            layer.Set(added, 1);
            var result = Server.RestoreSnapshot(snapshot,
                new WorldRestoreFilter(ModData: key => key != retained) { VerifyStateHash = true });
            Assert.Equal(7, layer.Get<int>(restored));
            Assert.Equal(99, layer.Get<int>(retained));
            Assert.Null(layer.GetBytes(added));
            var mapHash = Assert.Single(result.Participants, p => p.Name == "world/map-chunks");
            Assert.Equal("restored", mapHash.Status);
            Assert.Equal(mapHash.BeforeHash, mapHash.AfterHash);
            Server.RestoreSnapshot(snapshot);
            Assert.Equal(11, layer.Get<int>(retained));
        }
        finally
        {
            layer.Remove(restored);
            layer.Remove(retained);
            layer.Remove(added);
        }
    }

    [ServerScenario]
    public async Task RunAsync_RepeatedPlainPlacement_ReportsCallbackMultiplicity()
    {
        var player = await CreateTestPlayerAsync(PlayerNames.Next());
        BlockPos pos = player.Entity!.Pos.AsBlockPos.AddCopy(2, 1, 0);
        Server.SetBlock(pos, 0);
        int granite = Server.Api.World.GetBlock(new AssetLocation("game:rock-granite")).BlockId;
        var report = await AccessorContract.RunAsync(Server, pos, pos, access =>
        {
            access.SetBlock(granite, pos);
            access.SetBlock(0, pos);
            access.SetBlock(granite, pos);
        }, AccessorKind.Bulk);
        var bulk = Assert.Single(report.Outcomes, o => o.Kind == AccessorKind.Bulk);
        Assert.Contains(bulk.Differences,
            d => d.Contains("OnBlockPlaced missing", StringComparison.Ordinal) && d.Contains("got 1", StringComparison.Ordinal));
        Assert.Equal(0, Server.GetBlock(pos).BlockId);
    }

    [ServerScenario]
    public async Task WorldData_AllLayers_CompareCopiesAndTrackDeletes()
    {
        var player = await CreateTestPlayerAsync(PlayerNames.Next());
        BlockPos pos = player.Entity!.Pos.AsBlockPos;
        string key = "pharos:accessorcontract";
        var data = Server.WorldData;
        WorldDataLayer[] layers = [data.Chunk(pos), data.MapChunk(pos), data.Region(pos), data.Save];
        const string nullKey = "pharos:accessor-null";
        try
        {
            foreach (var layer in layers) layer.Remove(key);
            WorldDataSnapshot before = data.Snapshot(pos, pos);
            Server.RunOnGameThread(() => data.MapChunk(pos).Storage().Data[nullKey] = null!);
            Assert.Null(data.MapChunk(pos).GetBytes(nullKey));
            Assert.DoesNotContain(nullKey, data.MapChunk(pos).Keys());
            Assert.DoesNotContain(WorldData.Diff(before, data.Snapshot(pos, pos)).Added, change => change.Key == nullKey);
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

            Assert.Throws<InvalidOperationException>(() => data.Snapshot(pos, pos, maxBytes: 1, maxKeys: 100_000));
            Assert.Throws<InvalidOperationException>(() => data.Snapshot(pos, pos, maxBytes: 64L * 1024 * 1024, maxKeys: 1));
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
            data.MapChunk(pos).Remove(nullKey);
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
    public async Task History_PostCommitFailure_RemainsUndoable()
    {
        var player = await CreateTestPlayerAsync(PlayerNames.Next());
        var pos = player.Entity!.Pos.AsBlockPos.AddCopy(2, 1, 0);
        Server.SetBlock(pos, 0);
        int id = Server.Api.World.GetBlock(new AssetLocation("game:rock-granite")).BlockId;
        var history = Server.History;
        Assert.Throws<InvalidOperationException>(() => history.Edit(access => access.SetBlock(id, pos),
            _ => throw new InvalidOperationException("post-commit failure")));
        Assert.Equal(id, Server.GetBlock(pos).BlockId);
        history.Undo();
        Assert.Equal(0, Server.GetBlock(pos).BlockId);
        history.Redo();
        Assert.Equal(id, Server.GetBlock(pos).BlockId);
    }

    [ServerScenario]
    public async Task RunAsync_BulkFluidRemoval_ObservesNativeCommit()
    {
        var player = await CreateTestPlayerAsync(PlayerNames.Next());
        var pos = player.Entity!.Pos.AsBlockPos.AddCopy(2, 1, 0);
        int water = Server.Api.World.GetBlock(new AssetLocation("game:water-still-7")).BlockId;
        Server.RunOnGameThread(() => Server.Api.World.BlockAccessor.SetBlock(water, pos, BlockLayersAccess.Fluid));
        var report = await AccessorContract.RunAsync(Server, pos, pos,
            access => access.SetBlock(0, pos, BlockLayersAccess.Fluid), AccessorKind.Bulk);
        Assert.Equal(1, Assert.Single(report.Outcomes, o => o.Kind == AccessorKind.Bulk).CommittedUpdates);
        Assert.DoesNotContain(report.Differences, d => d.Contains("fluid block expected", StringComparison.Ordinal));
        Assert.Equal(water, Server.RunOnGameThread(() => Server.Api.World.BlockAccessor.GetBlock(pos, BlockLayersAccess.Fluid).BlockId));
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
        // The independent observer below expects an otherwise empty cell.
        host.RunOnGameThread(() =>
        {
            var blocks = host.Api.World.BlockAccessor;
            Assert.Equal(0, blocks.GetBlock(pos, BlockLayersAccess.Solid).BlockId);
            Assert.Equal(0, blocks.GetBlock(pos, BlockLayersAccess.Fluid).BlockId);
            Assert.Null(blocks.GetBlockEntity(pos));
            Assert.Empty(blocks.GetSubDecors(pos) ?? []);
        });
        const int maxFrames = 120;
        int lane = -1;
        int[] frames = new int[2];
        bool[] observed = new bool[2];

        // Read the actual client on its own thread during the same native edits.
        // A second native run is not an oracle: queued bulk broadcasts can arrive
        // at different frames. A failed lane consumes its entire frame budget;
        // frames used for subsequent baseline restoration cannot turn it into a pass.
        void Observe(object? _, FrameCompletedEventArgs args)
        {
            int current = Volatile.Read(ref lane);
            if (current < 0 || frames[current] >= maxFrames) return;
            frames[current]++;
            var blocks = Client.Client.World.BlockAccessor;
            observed[current] |= blocks.GetChunkAtBlockPos(pos) != null &&
                blocks.GetBlock(pos, BlockLayersAccess.Solid).BlockId == granite &&
                blocks.GetBlock(pos, BlockLayersAccess.Fluid).BlockId == 0 &&
                blocks.GetBlockEntity(pos) == null &&
                (blocks.GetSubDecors(pos)?.Count ?? 0) == 0;
        }

        AccessorReport report;
        Client.FrameController.OnFrameCompleted += Observe;
        try
        {
            report = await AccessorContract.RunAsync(host, pos, pos, access =>
            {
                Interlocked.Increment(ref lane);
                access.SetBlock(granite, pos);
            }, AccessorKind.Bulk, Session, maxFrames);
        }
        finally { Client.FrameController.OnFrameCompleted -= Observe; }
        Assert.Equal(2, report.Outcomes.Count);
        var plain = Assert.Single(report.Outcomes, o => o.Kind == AccessorKind.Plain);
        var bulk = Assert.Single(report.Outcomes, o => o.Kind == AccessorKind.Bulk);
        Assert.True(plain.ClientSynced == true);
        Assert.NotNull(bulk.ClientSynced);
        Assert.DoesNotContain(bulk.Differences, d => d.Contains("solid block expected", StringComparison.Ordinal));
        Assert.Equal(bulk.ClientSynced == false,
            bulk.Differences.Any(d => d.Contains("client did not synchronize", StringComparison.Ordinal)));
        Assert.Equal(0, host.GetBlock(pos).BlockId);
        Assert.Equal(1, lane);
        Assert.True(observed[0]);
        Assert.Equal(observed[1], bulk.ClientSynced);
        if (bulk.ClientSynced == false) Assert.Equal(maxFrames, frames[1]);
        Assert.Equal(0, Client.RunOnClientThread(() =>
            Client.Client.World.BlockAccessor.GetBlock(pos, BlockLayersAccess.Solid).BlockId));
    }
}
