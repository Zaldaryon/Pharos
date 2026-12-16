using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Xunit;
using Zaldaryon.Pharos.Server;
using Zaldaryon.Pharos.Tests.Support;
using Zaldaryon.Pharos.XUnit;
using PharosMetrics = Zaldaryon.Pharos.Metrics.Metrics;

namespace Zaldaryon.Pharos.Tests.Server;

/// <summary>Native fishing, fish-map selection, bait, depletion and cleanup.</summary>
[Collection("Sequential")]
[ServerWorld(seed: 4242, playStyle: "creativebuilding", worldType: "superflat", Isolation = Isolation.Rollback)]
[Seeded(4242)]
[Trait(PharosTraits.Category, PharosTraits.Live)]
public sealed class EcologyFishingTests : ServerScenarioBase
{
    private const string FishingPole = "game:fishingpole-simple-wood";
    private const string Bait = "game:creature-earthworm";
    private const string Chub = "game:fish-freshwater-chub-river-adult";
    private const string TestMapCode = "pharos-test-chub";

    [ServerScenario]
    public async Task Fishing_CatchesANativeFishAndUpdatesLocalDepletion()
    {
        ServerTestPlayer player = await CreateTestPlayerAsync(PlayerNames.Next());
        player.GiveItem("game:stick", 1);
        player.GiveItem(FishingPole, 1);
        player.GiveItem(Bait, 1);
        int poleSlot = SlotOf(player, FishingPole);
        Assert.NotEqual(0, poleSlot);
        BlockPos water = CreatePond(player);
        FishMapFixture fixture = InstallFishMap(water);

        try
        {
            Server.Random.Seed(4242);
            FishingResult result = await Server.Ecology.Fishing.CastAsync(player, poleSlot, water, Bait, maxTicks: 1200);

            Assert.Equal(FishingOutcome.Fish, result.Outcome);
            Assert.Contains(result.Drops, drop => drop.Code.StartsWith("game:fishraw-freshwater-chub-river-", StringComparison.Ordinal) && drop.Quantity > 0);
            Assert.Equal(1, result.DepletionAfter - result.DepletionBefore);
            int landingDistance = Math.Abs(result.LandingPosition.X - water.X)
                + Math.Abs(result.LandingPosition.Y - water.Y)
                + Math.Abs(result.LandingPosition.Z - water.Z);
            Assert.InRange(landingDistance, 0, 16);
            Assert.True(result.TicksWaited > 100);
            Assert.True(result.SimulatedHours > 0);
            Zaldaryon.Pharos.Metrics.MetricSeries fishRate = Assert.Single(PharosMetrics.Current!.Snapshot(), pair => pair.Key == "ecology.fish_per_hour").Value;
            Assert.Equal(1, fishRate.Count);
            Assert.Equal(1d / result.SimulatedHours, fishRate.Value, precision: 8);
            Assert.True(Server.RunOnGameThread(() => Server.Api.World.BlockAccessor.GetBlock(result.LandingPosition, BlockLayersAccess.Fluid).IsLiquid()),
                $"The fish was caught outside the water at {result.LandingPosition}.");

            ItemStack pole = Server.RunOnGameThread(() => player.Player!.InventoryManager.GetHotbarInventory()[poleSlot]!.Itemstack!);
            Assert.Equal(0L, pole.Attributes.GetLong("bobberEntityId"));
            Assert.Null(pole.Attributes.GetItemstack("fishingBait"));
            Assert.Equal("game:stick", Server.RunOnGameThread(() => player.Player!.InventoryManager.ActiveHotbarSlot.Itemstack?.Collectible?.Code.ToString()));
        }
        finally
        {
            fixture.Restore();
        }
    }

    [ServerScenario]
    public async Task Fishing_WithoutFishInTheSpawnMapReturnsBaitAndRestoresThePlayer()
    {
        ServerTestPlayer player = await CreateTestPlayerAsync(PlayerNames.Next());
        player.GiveItem(FishingPole, 1);
        player.GiveItem(Bait, 1);
        int poleSlot = SlotOf(player, FishingPole);
        BlockPos water = CreatePond(player);
        FishMapFixture fixture = InstallEmptyFishMap(water);
        float yaw = player.Entity!.Pos.Yaw;
        float pitch = player.Entity.Pos.Pitch;

        try
        {
            Server.Random.Seed(4242);
            int baitBeforeCancel = CountInventory(player, Bait);
            using (CancellationTokenSource cancelled = new())
            {
                cancelled.Cancel();
                await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                    Server.Ecology.Fishing.CastAsync(player, poleSlot, water, Bait, maxTicks: 10, ct: cancelled.Token));
            }
            Assert.Equal(baitBeforeCancel, CountInventory(player, Bait));
            ItemStack unbaitedPole = Server.RunOnGameThread(() => player.Player!.InventoryManager.GetHotbarInventory()[poleSlot]!.Itemstack!);
            Assert.Equal(0L, unbaitedPole.Attributes.GetLong("bobberEntityId"));
            Assert.Null(unbaitedPole.Attributes.GetItemstack("fishingBait"));

            await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => Server.Ecology.Fishing.CastAsync(player, -1, water, Bait, maxTicks: 10));
            FishingResult result = await Server.Ecology.Fishing.CastAsync(player, poleSlot, water, Bait, maxTicks: 10);

            Assert.Equal(FishingOutcome.NoBite, result.Outcome);
            Assert.Empty(result.Drops);
            Assert.Equal(result.DepletionBefore, result.DepletionAfter);
            Assert.True(result.TicksWaited > 100);
            Zaldaryon.Pharos.Metrics.MetricSeries fishRate = Assert.Single(PharosMetrics.Current!.Snapshot(), pair => pair.Key == "ecology.fish_per_hour").Value;
            Assert.Equal(1, fishRate.Count);
            Assert.Equal(0, fishRate.Value);
            Assert.Equal(0L, Server.RunOnGameThread(() => player.Player!.InventoryManager.GetHotbarInventory()[poleSlot]!.Itemstack!.Attributes.GetLong("bobberEntityId")));
            Assert.Equal(Bait, Server.RunOnGameThread(() => player.Player!.InventoryManager.GetHotbarInventory()[poleSlot]!.Itemstack!.Attributes.GetItemstack("fishingBait")!.Collectible.Code.ToString()));
            Assert.Equal(yaw, player.Entity.Pos.Yaw);
            Assert.Equal(pitch, player.Entity.Pos.Pitch);
            Assert.Equal(FishingPole, Server.RunOnGameThread(() => player.Player!.InventoryManager.ActiveHotbarSlot.Itemstack?.Collectible?.Code.ToString()));
        }
        finally
        {
            fixture.Restore();
        }
    }

    private BlockPos CreatePond(ServerTestPlayer player) => Server.RunOnGameThread(() =>
    {
        BlockPos origin = player.Entity!.Pos.AsBlockPos;
        BlockPos water = origin.AddCopy(0, -1, 5);
        int waterId = Server.Api.World.GetBlock(new AssetLocation("game:water-still-7"))!.BlockId;
        for (int x = -20; x <= 20; x++)
        for (int z = 2; z <= 31; z++)
            Server.Api.World.BlockAccessor.SetBlock(waterId, origin.AddCopy(x, -1, z));
        return water;
    });

    private FishMapFixture InstallFishMap(BlockPos water) => InstallFishMap(water, addChub: true);

    private FishMapFixture InstallEmptyFishMap(BlockPos water) => InstallFishMap(water, addChub: false);

    private FishMapFixture InstallFishMap(BlockPos water, bool addChub) => Server.RunOnGameThread(() =>
    {
        ICoreServerAPI api = (ICoreServerAPI)Server.Api;
        IBlockAccessor blocks = api.World.BlockAccessor;
        EntityProperties fish = api.World.EntityTypes.Single(type => type.Code.ToString() == Chub);
        ClimateSpawnCondition climate = fish.Server.SpawnConditions.Climate;
        string oldMapCode = climate.MapCode;
        int regionSize = blocks.RegionSize;
        int minRegionX = (int)Math.Floor((double)(water.X - 20) / regionSize);
        int maxRegionX = (int)Math.Floor((double)(water.X + 20) / regionSize);
        int minRegionZ = (int)Math.Floor((double)(water.Z - 3) / regionSize);
        int maxRegionZ = (int)Math.Floor((double)(water.Z + 26) / regionSize);
        List<RegionSpawnMap> regions = [];
        for (int regionX = minRegionX; regionX <= maxRegionX; regionX++)
        for (int regionZ = minRegionZ; regionZ <= maxRegionZ; regionZ++)
        {
            IMapRegion region = blocks.GetMapRegion(regionX, regionZ)
                ?? throw new InvalidOperationException($"No map region is loaded for fishing pond {water} at {regionX},{regionZ}.");
            regions.Add(new RegionSpawnMap(region, region.AnimalSpawnMaps));
        }

        BlockPos climatePos = new(water.X, (int)(api.World.SeaLevel * 1.09), water.Z);
        ClimateCondition condition = blocks.GetClimateAt(climatePos, EnumGetClimateMode.WorldGenValues)
            ?? throw new InvalidOperationException($"No worldgen climate is available for the fishing pond at {water}.");
        Assert.True(climate.MatchesClimate(condition), $"The chub does not spawn in the pond climate at {climatePos}.");
        EntityProperties bobber = api.World.GetEntityType(new AssetLocation("game:bobber-normal"))
            ?? throw new InvalidOperationException("Vintage Story did not register game:bobber-normal.");
        JsonObject oldBobberAttributes = bobber.Attributes;

        ByteDataMap2D? map = null;
        if (addChub)
        {
            int size = regionSize / 32 + 1;
            map = new ByteDataMap2D
            {
                Size = size,
                BottomRightPadding = 1,
                Data = Enumerable.Repeat((byte)255, size * size).ToArray(),
            };
        }

        climate.MapCode = TestMapCode;
        foreach (RegionSpawnMap region in regions)
        {
            region.Region.AnimalSpawnMaps = map == null
                ? new Dictionary<string, ByteDataMap2D>(StringComparer.Ordinal)
                : new Dictionary<string, ByteDataMap2D>(StringComparer.Ordinal) { [TestMapCode] = map };
        }

        if (addChub)
        {
            JsonObject deterministicBobberAttributes = oldBobberAttributes.Clone();
            deterministicBobberAttributes.Token!["junkCatchChance"] = 0f;
            bobber.Attributes = deterministicBobberAttributes;
        }

        return new FishMapFixture(Server, regions, climate, oldMapCode, bobber, oldBobberAttributes);
    });

    private int SlotOf(ServerTestPlayer player, string code) => Server.RunOnGameThread(() =>
    {
        IInventory hotbar = player.Player!.InventoryManager.GetHotbarInventory();
        return Enumerable.Range(0, hotbar.Count)
            .First(index => hotbar[index]?.Itemstack?.Collectible?.Code.ToString() == code);
    });

    private int CountInventory(ServerTestPlayer player, string code) => Server.RunOnGameThread(() =>
        player.Player!.InventoryManager.Inventories.Values
            .Where(inventory => inventory.ClassName != GlobalConstants.creativeInvClassName)
            .SelectMany(inventory => inventory)
            .Where(slot => slot.Itemstack?.Collectible?.Code.ToString() == code)
            .Sum(slot => slot.Itemstack!.StackSize));

    private sealed class FishMapFixture(
        EmbeddedServerHost host,
        IReadOnlyList<RegionSpawnMap> regions,
        ClimateSpawnCondition climate,
        string mapCode,
        EntityProperties bobber,
        JsonObject bobberAttributes)
    {
        public void Restore() => host.RunOnGameThread(() =>
        {
            foreach (RegionSpawnMap region in regions)
                region.Region.AnimalSpawnMaps = region.Maps;
            climate.MapCode = mapCode;
            bobber.Attributes = bobberAttributes;
        });
    }

    private sealed record RegionSpawnMap(IMapRegion Region, Dictionary<string, ByteDataMap2D> Maps);
}
