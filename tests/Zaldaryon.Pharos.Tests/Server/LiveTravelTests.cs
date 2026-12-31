using Zaldaryon.Pharos.Bootstrap;
using Zaldaryon.Pharos.Core;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Xunit;
using Zaldaryon.Pharos.Assertions;
using Zaldaryon.Pharos.Server;
using Zaldaryon.Pharos.XUnit;

namespace Zaldaryon.Pharos.Tests.Server;

[Collection("Sequential")]
[Trait(PharosTraits.Category, PharosTraits.Live)]
public sealed class LiveTravelTests : ServerScenarioBase
{
    [ServerScenario]
    public async Task Teleporters_LinkWalkAndArriveThroughNativeWarmup()
    {
        var player = await CreateTestPlayerAsync("TravelPad");
        using VirtualClock clock = Server.UseVirtualClock(tickMs: 50);
        BlockPos a = player.Entity!.Pos.AsBlockPos.AddCopy(4, 2, 0);
        BlockPos b = a.AddCopy(7, 0, 0);
        Server.SetBlock(a, "game:teleporterbase");
        Server.SetBlock(b, "game:teleporterbase");
        Server.SetBlock(a.AddCopy(-1, 0, 0), "game:rock-granite");
        Server.Teleport.Link(a, b);
        Assert.Equal(b, Server.Teleport.Target(a));
        Assert.Equal(a, Server.Teleport.Target(b));
        await player.TeleportToAsync(a.X - 0.5, a.Y + 1.01, a.Z + 0.5);
        Assert.True(await Server.TryTickUntilAsync(() => player.Entity!.Pos.X < a.X, maxTicks: 100));
        var result = await player.Bot.WalkIntoAsync(a, maxTicks: 300);
        Assert.True(result.Accepted, result.Reason);
        Assert.InRange(player.Entity!.Pos.XYZ.DistanceTo(b.ToVec3d().Add(-0.3, 1, -0.3)), 0, 0.9);
        Server.Teleport.Unlink(a);
        Assert.Null(Server.Teleport.Target(a));
    }

    [ServerScenario]
    public async Task TeleporterLinks_AreRestoredInTheNativeManager()
    {
        var player = await CreateTestPlayerAsync("LinkRollback");
        BlockPos a = player.Entity!.Pos.AsBlockPos.AddCopy(2, 2, 0), b = a.AddCopy(3, 0, 0);
        Server.SetBlock(a, "game:teleporterbase");
        Server.SetBlock(b, "game:teleporterbase");
        Server.Teleport.Link(a, b);
        await PharosAssert.RollsBackCleanly(Server, host =>
        {
            host.Teleport.Unlink(a);
            Assert.Null(host.Teleport.Target(a));
        });
        Assert.Equal(b, Server.Teleport.Target(a));
        Assert.Equal(a, Server.Teleport.Target(b));
    }

    [ServerScenario]
    public async Task Translocator_ConsumesPartsAndGearsThenTravels()
    {
        var player = await CreateTestPlayerAsync("TLRepair");
        using VirtualClock clock = Server.UseVirtualClock(tickMs: 50);
        BlockPos pad = player.Entity!.Pos.AsBlockPos.AddCopy(2, 1, 0);
        BlockPos target = pad.AddCopy(8, 0, 0);
        Server.SetBlock(pad, "game:statictranslocator-broken-north");
        Server.SetBlock(pad.DownCopy(), "game:rock-granite");
        Server.SetBlock(pad.AddCopy(-1, -1, 0), "game:rock-granite");
        Server.SetBlock(target, "game:rock-granite");
        await player.TeleportToAsync(pad.X - 0.5, pad.Y + 0.135, pad.Z + 0.5);
        Assert.True(await Server.TryTickUntilAsync(() => player.Entity!.Pos.X < pad.X, maxTicks: 100));
        var translocator = Server.Teleport.Translocator(pad);
        Assert.Equal(0, translocator.Read().RepairState);
        void Hold(string code, int count) => Server.RunOnGameThread(() =>
        {
            var collectible = (CollectibleObject?)Server.Api.World.GetItem(new AssetLocation(code))
                ?? Server.Api.World.GetBlock(new AssetLocation(code));
            var slot = player.Player!.InventoryManager.ActiveHotbarSlot;
            slot.Itemstack = new ItemStack(collectible, count);
            slot.MarkDirty();
        });
        Hold("game:metal-parts", 3);
        Assert.Equal(1, (await translocator.RepairAsync(player)).RepairState);
        Assert.Equal(1, player.Player!.InventoryManager.ActiveHotbarSlot.StackSize);
        Hold("game:gear-temporal", 12);
        for (int i = 0; !translocator.Read().FullyRepaired && i < 12; i++)
            await translocator.RepairAsync(player);
        Assert.True(translocator.Read().FullyRepaired);
        Assert.True(player.Player!.InventoryManager.ActiveHotbarSlot.StackSize < 12);
        translocator.Activate(target);
        Assert.True(translocator.Read().Ready);
        Assert.Equal(target, translocator.Read().Target);
        var result = await player.Bot.WalkIntoAsync(pad, maxTicks: 300);
        Assert.True(result.Accepted, result.Reason);
        Assert.InRange(player.Entity!.Pos.XYZ.DistanceTo(target.ToVec3d().Add(-0.3, 1, -0.3)), 0, 0.9);
    }

    [ServerScenario]
    public async Task NewMiniDimension_AndMovement_RollBack()
    {
        var origin = new Vec3d(4, 10, 6);
        MiniDimensionBlock[] blocks = [new(0, 0, 0, "game:rock-granite"), new(-1, 0, 1, "game:rock-basalt")];
        int baseline = Server.MiniDimensions.Create(blocks, origin);
        var initial = Server.MiniDimensions.Read(baseline);
        Assert.Equal(blocks.OrderBy(b => b.X), initial.Blocks);
        int added = -1;
        await PharosAssert.RollsBackCleanly(Server, host =>
        {
            host.MiniDimensions.Move(baseline, new Vec3d(0, 0, 10));
            Assert.Equal(origin.Z + 10, host.MiniDimensions.Read(baseline).Origin.Z);
            added = host.MiniDimensions.Create(blocks, origin);
            Assert.True(host.MiniDimensions.Exists(added));
        });
        Assert.False(Server.MiniDimensions.Exists(added));
        Assert.Equal(initial.Origin, Server.MiniDimensions.Read(baseline).Origin);
        Assert.Equal(initial.Blocks, Server.MiniDimensions.Read(baseline).Blocks);
        Assert.Equal(added, Server.MiniDimensions.Create(blocks, origin));
    }

    [ServerScenario]
    public async Task MiniDimensions_CopyRegionAndNativeSchematic()
    {
        var player = await CreateTestPlayerAsync("MiniRegion");
        BlockPos a = player.Entity!.Pos.AsBlockPos.AddCopy(2, 2, 0), b = a.AddCopy(1, 0, 0);
        Server.SetBlock(a, "game:rock-granite");
        Server.SetBlock(b, "game:rock-basalt");
        var origin = a.ToVec3d();
        int region = Server.MiniDimensions.Create((a, b), origin);
        Assert.Equal(new MiniDimensionBlock[] { new(0, 0, 0, "game:rock-granite"), new(1, 0, 0, "game:rock-basalt") },
            Server.MiniDimensions.Read(region).Blocks);
        BlockSchematic schematic = Server.RunOnGameThread(() => new BlockSchematic((Vintagestory.API.Server.IServerWorldAccessor)Server.Api.World,
            a, b.AddCopy(1, 1, 1), notLiquids: true));
        int pasted = Server.MiniDimensions.Create(schematic, origin);
        Assert.Equal(Server.MiniDimensions.Read(region).Blocks, Server.MiniDimensions.Read(pasted).Blocks);
        Assert.Equal("game:rock-granite", Server.GetBlock(a).Code.ToString());
    }

    [ServerScenario]
    public async Task ExistingAlternateChunk_IsRestoredWithoutOverwritingTheNormalWorld()
    {
        var player = await CreateTestPlayerAsync("AltRollback");
        BlockPos normal = player.Entity!.Pos.AsBlockPos.AddCopy(2, 2, 0);
        var alt = normal.Copy();
        alt.SetDimension(Dimensions.AltWorld);
        Server.Teleport.CreateDimensionColumn(alt.X / 32, alt.Z / 32, alt.dimension);
        Server.SetBlock(alt, "game:rock-granite");
        string normalBefore = Server.GetBlock(normal).Code.ToString();
        await Server.Teleport.LoadDimensionColumnAsync(alt.X / 32, alt.Z / 32, alt.dimension);
        Server.Teleport.CreateDimensionColumn(alt.X / 32, alt.Z / 32, alt.dimension);
        Assert.Equal("game:rock-granite", Server.GetBlock(alt).Code.ToString());
        await PharosAssert.RollsBackCleanly(Server, host => host.SetBlock(alt, "game:rock-basalt"));
        Assert.Equal("game:rock-granite", Server.GetBlock(alt).Code.ToString());
        Assert.Equal(normalBefore, Server.GetBlock(normal).Code.ToString());
    }

    [Fact]
    public async Task SavedAlternateColumn_LoadsFromTheNativeWorldDatabase()
    {
        using ServerSandbox sandbox = new();
        using EmbeddedServerHost first = EmbeddedServerHost.Boot(sandbox, new ServerWorldOptions
        {
            WorldName = "pharos-travel-save",
            WorldType = "superflat",
            PlayStyle = "creativebuilding",
            Seed = "4242",
        });
        BlockPos normal = new(5, 60, 5);
        BlockPos alternate = normal.Copy();
        alternate.SetDimension(Dimensions.AltWorld);
        await first.EnsureChunksLoadedAsync(normal, normal);
        first.Teleport.CreateDimensionColumn(0, 0, Dimensions.AltWorld);
        first.SetBlock(alternate, "game:rock-granite");
        await first.SaveWorldAsync();

        using EmbeddedServerHost second = await first.RestartAsync(RestartMode.Crash);
        await second.EnsureChunksLoadedAsync(normal, normal);
        Assert.Null(second.RunOnGameThread(() => second.Api.World.BlockAccessor.GetChunkAtBlockPos(alternate)));
        await second.Teleport.LoadDimensionColumnAsync(0, 0, Dimensions.AltWorld);
        Assert.Equal("game:rock-granite", second.GetBlock(alternate).Code.ToString());
    }

    [ServerScenario]
    public async Task HeadlessDimensionSwitch_ReceivesChunkAndRollsBack()
    {
        var player = await CreateTestPlayerAsync("DimTraveler");
        BlockPos normal = player.Entity!.Pos.AsBlockPos;
        var alt = normal.Copy();
        alt.SetDimension(Dimensions.AltWorld);
        int events = 0;
        void Changed(IPlayer p) { if (p.PlayerUID == player.Player!.PlayerUID) events++; }
        Server.RunOnGameThread(() => Server.Api.Event.PlayerDimensionChanged += Changed);
        try
        {
            await PharosAssert.RollsBackCleanly(Server, async host =>
            {
                await player.ChangeDimensionAsync(Dimensions.AltWorld, 300);
                Assert.Equal(Dimensions.AltWorld, player.Entity!.Pos.Dimension);
                Assert.True(events > 0);
                host.SetBlock(alt, "game:rock-granite");
                Assert.Equal("game:rock-granite", host.GetBlock(alt).Code.ToString());
            });
            Assert.Equal(Dimensions.NormalWorld, player.Entity!.Pos.Dimension);
            Assert.Null(Server.RunOnGameThread(() => Server.Api.World.BlockAccessor.GetChunkAtBlockPos(alt)));
        }
        finally { Server.RunOnGameThread(() => Server.Api.Event.PlayerDimensionChanged -= Changed); }
    }
}

[Collection("Sequential")]
[Trait(PharosTraits.Category, PharosTraits.Live)]
[ServerWorld(playStyle: "surviveandbuild", WorldConfigurationJson = "{\"loreContent\": true, \"allowTimeswitch\": true}")]
public sealed class LiveTravelSyncTests : ClientServerScenarioBase
{
    protected override HeadlessClientOptions ClientOptions => new() { BootMode = ClientBootMode.Engine, Width = 640, Height = 360 };

    [ClientServerScenario]
    public async Task MiniChunksAndDimension_ArriveAtRealEngineClient()
    {
        var session = Session!;
        var host = ServerHost!;
        await session.StepFramesAsync(30);
        Vec3d origin = Client!.RunOnClientThread(() => Client.Client.player.Entity.Pos.XYZ);
        int subId = host.MiniDimensions.Create([new MiniDimensionBlock(0, 0, 0, "game:rock-granite")], origin);
        Assert.True(await session.TryStepUntilAsync(() => ClientServerAssert.MiniDimensionSynced(session, subId), maxFrames: 600));
        await session.ChangeDimensionAsync(Dimensions.AltWorld);
        Assert.True(ClientServerAssert.SameDimension(session));
        Assert.Equal(Dimensions.AltWorld, Client.RunOnClientThread(() => Client.Client.player.Entity.Pos.Dimension));
        await session.ChangeDimensionAsync(Dimensions.NormalWorld);
        Assert.True(ClientServerAssert.SameDimension(session));
    }
}
