using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Zaldaryon.Pharos.Server;
using Zaldaryon.Pharos.Tests.Support;
using Zaldaryon.Pharos.XUnit;
using Xunit;
using PharosMetrics = Zaldaryon.Pharos.Metrics.Metrics;

namespace Zaldaryon.Pharos.Tests.Server;

/// <summary>Ecology facades advance and read native Vintage Story systems.</summary>
[Collection("Sequential")]
[ServerWorld(seed: 4242, playStyle: "creativebuilding", worldType: "superflat", Isolation = Isolation.Rollback, WorldConfigurationJson = "{\"processCrops\":true}")]
[Seeded(4242)]
[Trait(PharosTraits.Category, PharosTraits.Live)]
public sealed class EcologyGrowthTests : ServerScenarioBase
{
    [ServerScenario]
    public async Task Hive_ScansFlowersAdvancesItsSeasonAndHarvestsHoneycomb()
    {
        ServerTestPlayer player = await CreateTestPlayerAsync(PlayerNames.Next());
        Server.Calendar.Freeze();
        Server.Random.Seed(4242);
        BlockPos hivePos = player.Entity!.Pos.AsBlockPos.AddCopy(1, 0, 0);
        using ClimateOverride mild = Server.Climate.Override(Around(hivePos), temperature: 20);

        Server.RunOnGameThread(() =>
        {
            player.Player!.WorldData.CurrentGameMode = EnumGameMode.Survival;
            Place("game:soil-medium-normal", hivePos.DownCopy());
            Place("game:skep-reed-populated-east", hivePos);
            for (int x = 1; x <= 4; x++)
            for (int z = 1; z <= 2; z++)
            {
                BlockPos flower = hivePos.AddCopy(x, 0, z);
                Place("game:soil-medium-normal", flower.DownCopy());
                Place("game:flower-lupine-blue-free", flower);
            }
        });

        HiveFacade hive = Server.Ecology.Hive(hivePos);
        HiveReading initial = hive.Read();
        Assert.StartsWith("game:skep-reed-populated-", initial.BlockCode, StringComparison.Ordinal);
        Assert.False(initial.Harvestable);
        await Assert.ThrowsAsync<InvalidOperationException>(() => hive.HarvestAsync(player));

        HiveReading ready = await hive.AdvanceAsync(days: 20);

        Assert.True(ready.NearbyFlowers >= 8, $"Expected at least 8 nearby flowers, found {ready.NearbyFlowers}.");
        Assert.NotEqual("Poor", ready.Population);
        Assert.True(ready.Harvestable, $"The skep is not harvestable at calendar hour {ready.HarvestableAtHours}.");
        int before = CountInventory(player, "game:honeycomb");

        int harvested = await hive.HarvestAsync(player);

        Assert.True(harvested > 0);
        Assert.Equal(harvested, CountInventory(player, "game:honeycomb") - before);
        Zaldaryon.Pharos.Metrics.MetricSeries honey = Assert.Single(PharosMetrics.Current!.Snapshot(), pair => pair.Key == "ecology.honeycomb_per_hive_season").Value;
        Assert.Equal(1, honey.Count);
        Assert.Equal(harvested, honey.Value);
    }

    [ServerScenario]
    public async Task BerryBush_UsesItsNativeCalendarTransitions()
    {
        ServerTestPlayer player = await CreateTestPlayerAsync(PlayerNames.Next());
        Server.Calendar.Freeze();
        Server.Random.Seed(4242);
        BlockPos bushPos = player.Entity!.Pos.AsBlockPos.AddCopy(3, 0, 0);
        using ClimateOverride mild = Server.Climate.Override(Around(bushPos), temperature: 20);
        Server.RunOnGameThread(() =>
        {
            Place("game:soil-medium-normal", bushPos.DownCopy());
            Place("game:smallberrybush-blueberry-empty", bushPos);
        });

        BerryBushFacade bush = Server.Ecology.Bush(bushPos);
        BerryBushReading empty = bush.Read();
        Assert.Equal("empty", empty.State);
        Assert.True(empty.HoursUntilNextStage > 0);

        (BerryBushReading State, double DaysPlayed) flowering = await bush.GrowAsync(maxDays: 90);

        Assert.Equal("flowering", flowering.State.State);
        Assert.InRange(flowering.DaysPlayed, 1, 90);
        Assert.True(flowering.State.HoursUntilNextStage > 0);

        (BerryBushReading State, double DaysPlayed) ripe = await bush.GrowAsync(maxDays: 90);

        Assert.Equal("ripe", ripe.State.State);
        Assert.InRange(ripe.DaysPlayed, 1, 90);
        Assert.Equal("game:smallberrybush-blueberry-ripe", ripe.State.BlockCode);
    }

    [ServerScenario]
    public async Task Sapling_GrowsThroughItsNativeListenerWhenClimateAllowsIt()
    {
        ServerTestPlayer player = await CreateTestPlayerAsync(PlayerNames.Next());
        Server.Calendar.Freeze();
        Server.Random.Seed(4242);
        BlockPos saplingPos = player.Entity!.Pos.AsBlockPos.AddCopy(4, 0, 0);
        using ClimateOverride mild = Server.Climate.Override(Around(saplingPos), temperature: 20);
        bool oldReadFromStaged = Server.RunOnGameThread(() => Server.Api.World.BulkBlockAccessor.ReadFromStagedByDefault);
        try
        {
            Server.RunOnGameThread(() =>
            {
                Place("game:soil-medium-normal", saplingPos.DownCopy());
                Place("game:sapling-oak-free", saplingPos);
            });

            SaplingFacade sapling = Server.Ecology.Sapling(saplingPos);
            SaplingReading initial = sapling.Read();
            Assert.Equal("Sapling", initial.Stage);
            Assert.True(initial.GrowthAtHours > Server.Calendar.TotalHours);

            (string BlockCode, double DaysPlayed) grown = await sapling.GrowAsync(maxDays: 60);

            Assert.StartsWith("game:log-grown-oak-", grown.BlockCode, StringComparison.Ordinal);
            Assert.InRange(grown.DaysPlayed, 1, 60);
        }
        finally
        {
            Server.RunOnGameThread(() => Server.Api.World.BulkBlockAccessor.ReadFromStagedByDefault = oldReadFromStaged);
        }
    }

    [ServerScenario]
    public async Task FruitTree_AdvancesTheNativeSeasonalStateAndHarvestsRipeFruit()
    {
        ServerTestPlayer player = await CreateTestPlayerAsync(PlayerNames.Next());
        Server.Calendar.Freeze();
        Server.Random.Seed(4242);
        BlockPos treePos = player.Entity!.Pos.AsBlockPos.AddCopy(1, 0, 2);
        using ClimateOverride mild = Server.Climate.Override(Around(treePos), temperature: 20);
        Server.RunOnGameThread(() =>
        {
            Place("game:soil-medium-normal", treePos.DownCopy());
            Block branch = Server.Api.World.GetBlock(new AssetLocation("game:fruittree-branch"))
                ?? throw new InvalidOperationException("Vintage Story did not register game:fruittree-branch.");
            ItemStack planted = new(branch);
            planted.Attributes.SetString("type", "orange");
            Server.Api.World.BlockAccessor.SetBlock(branch.BlockId, treePos, planted);
        });

        FruitTreeFacade tree = Server.Ecology.FruitTree(treePos);
        FruitTreeReading initial = tree.Read();
        Assert.Equal(treePos, initial.Root);
        Assert.Equal("orange", initial.TreeType);
        Assert.Equal("Young", initial.State);

        FruitTreeReading flowering = await tree.AdvanceToAsync("Flowering", maxDays: 90);
        Assert.Equal("Flowering", flowering.State);

        FruitTreeReading ripe = await tree.AdvanceToAsync("Ripe", maxDays: 180);
        Assert.Equal("Ripe", ripe.State);
        Assert.Equal("Ripe", ripe.FoliageState);
        Assert.NotEqual("Stem", ripe.PartType);
        BlockPos[] ripeParts = Server.RunOnGameThread(() => Server.Api.WorldManager.AllLoadedChunks.Values
            .SelectMany(chunk => chunk.BlockEntities.Values)
            .Where(part => part.GetType().FullName is
                "Vintagestory.GameContent.BlockEntityFruitTreeBranch"
                or "Vintagestory.GameContent.BlockEntityFruitTreeFoliage")
            .Select(part => (Part: part, RootOffset: (Vec3i)GameMembers.Get(part, "RootOff")!))
            .Where(entry => entry.Part.Pos.AddCopy(entry.RootOffset.X, entry.RootOffset.Y, entry.RootOffset.Z).Equals(treePos))
            .Where(entry => string.Equals(Convert.ToString(GameMembers.Get(entry.Part, "FoliageState"), System.Globalization.CultureInfo.InvariantCulture), "Ripe", StringComparison.Ordinal)
                && !string.Equals(Convert.ToString(GameMembers.Get(entry.Part, "PartType"), System.Globalization.CultureInfo.InvariantCulture), "Stem", StringComparison.Ordinal))
            .Select(entry => entry.Part.Pos.Copy())
            .ToArray());
        Assert.True(ripeParts.Length > 1, $"Expected multiple ripe fruit tree parts, found {ripeParts.Length}.");

        player.Player!.WorldData.CurrentGameMode = EnumGameMode.Survival;
        using (VirtualClock callerClock = Server.UseVirtualClock(tickMs: 20, followCalendar: false))
        {
            int singlePartHarvest = await tree.HarvestAsync(player);

            Assert.True(singlePartHarvest > 0);
            Assert.Same(callerClock, Server.VirtualClock);
        }
        Assert.Null(Server.VirtualClock);

        int before = CountInventory(player, "game:fruit-orange");
        Vec3d currentPosition = player.Position;
        Vec3d originalPosition = new(currentPosition.X, currentPosition.Y, currentPosition.Z);
        int harvested;
        try
        {
            harvested = await tree.HarvestTreeAsync(
                player,
                async (part, ct) =>
                {
                    ct.ThrowIfCancellationRequested();
                    await player.TeleportToAsync(part.X + 0.5, part.Y - 1, part.Z + 1.5);
                },
                maxTicks: 200);
        }
        finally
        {
            await player.TeleportToAsync(originalPosition.X, originalPosition.Y, originalPosition.Z);
        }

        Assert.True(harvested > 0);
        Assert.Null(Server.VirtualClock);
        Assert.Equal(harvested, CountInventory(player, "game:fruit-orange") - before);
        foreach (BlockPos partPos in ripeParts)
            Assert.Equal("Plain", Server.Ecology.FruitTree(partPos).Read().FoliageState);
        FruitTreeReading after = tree.Read();
        Assert.Equal("Ripe", after.State);
        Assert.Equal("Plain", after.FoliageState);
        Zaldaryon.Pharos.Metrics.MetricSeries perTree = Assert.Single(PharosMetrics.Current!.Snapshot(), pair => pair.Key == "ecology.fruit_per_tree").Value;
        Assert.Equal(1, perTree.Count);
        Assert.Equal(harvested, perTree.Value);
        await Assert.ThrowsAsync<InvalidOperationException>(() => tree.HarvestTreeAsync(player));
        Assert.Equal(1, Assert.Single(PharosMetrics.Current!.Snapshot(), pair => pair.Key == "ecology.fruit_per_tree").Value.Count);
    }

    private void Place(string code, BlockPos pos)
    {
        Block block = Server.Api.World.GetBlock(new AssetLocation(code))
            ?? throw new InvalidOperationException($"Vintage Story did not register {code}.");
        Server.Api.World.BlockAccessor.SetBlock(block.BlockId, pos, new ItemStack(block));
    }

    private static Cuboidi Around(BlockPos pos) => new(pos.X - 12, pos.Y - 4, pos.Z - 12, pos.X + 12, pos.Y + 20, pos.Z + 12);

    private int CountInventory(ServerTestPlayer player, string code) => Server.RunOnGameThread(() =>
        player.Player!.InventoryManager.Inventories.Values
            .Where(inventory => inventory.ClassName != GlobalConstants.creativeInvClassName)
            .SelectMany(inventory => inventory)
            .Where(slot => !slot.Empty && slot.Itemstack?.Collectible?.Code.ToString() == code)
            .Sum(slot => slot.Itemstack!.StackSize));
}
