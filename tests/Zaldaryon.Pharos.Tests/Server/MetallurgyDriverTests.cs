using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.MathTools;
using Zaldaryon.Pharos.Assertions;
using Zaldaryon.Pharos.Server;
using Zaldaryon.Pharos.Tests.Support;
using Zaldaryon.Pharos.XUnit;
using Xunit;

namespace Zaldaryon.Pharos.Tests.Server;

public sealed class MetallurgyDriverTests : ServerScenarioBase
{
    [ServerScenario]
    public async Task Anvil_SmithsACopperAxeHeadStrokeByStrokeFromTheSolversPlan()
    {
        ServerTestPlayer player = await CreateTestPlayerAsync(PlayerNames.Next());
        BlockPos pos = PlaceBlock(player, "game:anvil-iron");
        AnvilFacade anvil = Host!.Metallurgy.Anvil(pos);
        Hold(player, 0, "game:ingot-copper", 1, hot: true);
        Hold(player, 1, "game:hammer-iron", 1);

        await anvil.PutWorkItemAsync(player);
        Assert.Equal("game:workitem-copper", anvil.State.WorkItem);
        Assert.Equal(SmithingSolver.IngotVoxels, anvil.State.MetalVoxels);
        Assert.Contains(anvil.MatchingRecipes, recipe => recipe.Output == "game:axehead-copper");

        await anvil.SelectRecipeAsync(player, "game:axehead-copper");
        SmithingResult result = await anvil.SmithAsync(player);

        // Every stroke landed as planned, and the anvil handed the finished head to the player.
        Assert.True(result.Solution.Solved, result.Solution.Describe());
        Assert.Equal(result.Solution.Hits, result.Strokes);
        Assert.Contains(result.Solution.Steps, step => step.Operation == SmithingOperation.Upset);
        Assert.Contains(("game:axehead-copper", 1), result.Received);
        Assert.Null(anvil.State.WorkItem);
        Assert.Equal(result.Strokes, result.HammerDurabilityUsed);
    }

    [ServerScenario]
    public async Task Anvil_PutsASecondIngotOnWhenTheRecipeNeedsMoreMetal()
    {
        ServerTestPlayer player = await CreateTestPlayerAsync(PlayerNames.Next());
        BlockPos pos = PlaceBlock(player, "game:anvil-iron");
        AnvilFacade anvil = Host!.Metallurgy.Anvil(pos);
        Hold(player, 0, "game:ingot-copper", 2, hot: true);
        Hold(player, 1, "game:hammer-iron", 1);

        await anvil.PutWorkItemAsync(player);
        await anvil.SelectRecipeAsync(player, "game:metalplate-copper");
        SmithingResult result = await anvil.SmithAsync(player);

        Assert.Equal(1, result.IngotsAdded);
        Assert.Contains(("game:metalplate-copper", 1), result.Received);
        Assert.False(player.HasItem("game:ingot-copper"), "The second ingot did not go onto the work.");
    }

    [ServerScenario]
    public async Task Anvil_RefusesARecipeTheWorkDoesNotMatch()
    {
        ServerTestPlayer player = await CreateTestPlayerAsync(PlayerNames.Next());
        BlockPos pos = PlaceBlock(player, "game:anvil-iron");
        AnvilFacade anvil = Host!.Metallurgy.Anvil(pos);
        Hold(player, 0, "game:ingot-copper", 1, hot: true);

        await anvil.PutWorkItemAsync(player);
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => anvil.SelectRecipeAsync(player, "game:ingot-steel"));
        Assert.Contains("axehead-copper", error.Message, StringComparison.Ordinal);
    }

    [ServerScenario]
    public void SmithingRecipes_AreAllSolvableFromTheirOwnIngredients()
    {
        SmithingSolvabilityReport report = PharosAssert.SmithingRecipesSolvable(Host!, "game", seed: 309);

        Assert.NotEmpty(report.Recipes);
        Assert.Empty(report.Unreachable);
        Assert.Empty(report.NotFound);
        Assert.Contains(report.Recipes, recipe => recipe.Output == "game:ingot-steel" && recipe.Start.Contains("blister", StringComparison.Ordinal));
        Assert.Contains(report.Recipes, recipe => recipe.Output == "game:ingot-iron" && recipe.Start.Contains("bloom", StringComparison.Ordinal));
    }

    [ServerScenario]
    public async Task Bloomery_SmeltsHematiteIntoABloomUnderAChimney()
    {
        ServerTestPlayer player = await CreateTestPlayerAsync(PlayerNames.Next());
        BlockPos pos = PlaceBlock(player, "game:bloomerybase-north");
        BloomeryFacade bloomery = Host!.Metallurgy.Bloomery(pos);
        bloomery.Put("game:nugget-hematite", 20).Put("game:charcoal", 4);

        // Without a chimney the bloomery does not light.
        var error = Assert.Throws<InvalidOperationException>(() => bloomery.Ignite());
        Assert.Contains("chimney", error.Message, StringComparison.Ordinal);

        SetBlock(pos.UpCopy(), "game:bloomerychimney");
        bloomery.Ignite();
        Assert.True(bloomery.State.Burning);

        (string Code, int Quantity)? bloom = await bloomery.RunAsync();
        Assert.Equal(("game:ironbloom", 1), bloom);
        Assert.False(bloomery.State.Burning);
    }

    [ServerScenario]
    public async Task Crucible_SmeltsCopperThatIsPouredIntoAnAxeMoldAndTakenOut()
    {
        ServerTestPlayer player = await CreateTestPlayerAsync(PlayerNames.Next());
        BlockPos firepitPos = PlaceBlock(player, "game:firepit-extinct");
        CrucibleFacade crucible = Host!.Metallurgy.Crucible(firepitPos);
        crucible.Firepit.Fill(FirepitSlot.Input, "game:crucible-blue-fired").Fill(FirepitSlot.Fuel, "game:charcoal", 8);
        crucible.Put("game:nugget-nativecopper", 20);

        Assert.True(crucible.CanSmelt);
        Assert.Equal(1084, crucible.MeltingPoint);
        Assert.True(crucible.MeltingDuration > 0);

        player.GiveItem("game:torch-basic-lit-up");
        crucible.Firepit.IgniteWithTorch(player, secondsHeld: 4);
        SmeltedMetal metal = await crucible.SmeltAsync(TimeSpan.FromMinutes(10));
        Assert.Equal("game:ingot-copper", metal.Metal);
        Assert.Equal(100, metal.Units);

        BlockPos moldPos = firepitPos.AddCopy(0, 0, 2);
        SetBlock(moldPos, "game:toolmold-blue-fired-axe");
        Clear(player, 0);
        await player.Bot.SelectSlotAsync(0);
        crucible.TakeOutput(player);
        PourResult poured = await Host.Metallurgy.PourAsync(player, moldPos);
        Assert.Equal(100, poured.UnitsPoured);
        Assert.True(poured.Mold.Sides[0].IsFull);

        MoldFacade mold = Host.Metallurgy.Mold(moldPos);
        mold.Cool(TimeSpan.FromHours(6));
        Assert.True(mold.State.Sides[0].IsHardened);

        Clear(player, 0);
        IReadOnlyList<(string Code, int Quantity)> taken = await mold.TakeAsync(player);
        Assert.Contains(("game:axehead-copper", 1), taken);
    }

    [ServerScenario]
    public async Task Crucible_ReportsTheAlloyAndItsIngredientShares()
    {
        ServerTestPlayer player = await CreateTestPlayerAsync(PlayerNames.Next());
        BlockPos pos = PlaceBlock(player, "game:firepit-extinct");
        CrucibleFacade crucible = Host!.Metallurgy.Crucible(pos);
        crucible.Firepit.Fill(FirepitSlot.Input, "game:crucible-blue-fired");
        crucible.Put("game:nugget-nativecopper", 18).Put("game:nugget-cassiterite", 2);

        AlloyMatch? alloy = crucible.MatchingAlloy;
        Assert.NotNull(alloy);
        Assert.Equal("game:ingot-tinbronze", alloy.Output);
        Assert.Equal(100, alloy.Units);
        Assert.Contains(alloy.Ingredients, ingredient => ingredient.Code.EndsWith("ingot-copper", StringComparison.Ordinal) && ingredient.MinRatio > 0.8f);
    }

    [ServerScenario]
    public async Task Forge_HeatsACopperIngotOnCharcoal()
    {
        ServerTestPlayer player = await CreateTestPlayerAsync(PlayerNames.Next());
        BlockPos pos = PlaceBlock(player, "game:forge");
        ForgeFacade forge = Host!.Metallurgy.Forge(pos);
        forge.AddFuel("game:charcoal", 4).PutWorkItem("game:ingot-copper").Ignite();
        Assert.True(forge.State.Burning);

        float temperature = await forge.HeatAsync(600, TimeSpan.FromHours(2));
        Assert.True(temperature >= 600, $"The ingot reached only {temperature} °C.");
        Assert.Throws<InvalidOperationException>(() => forge.AddFuel("game:firewood"));
    }

    private BlockPos PlaceBlock(ServerTestPlayer player, string blockCode)
    {
        Entity entity = player.Entity!;
        BlockPos pos = new((int)Math.Floor(entity.Pos.X) + 2, (int)Math.Floor(entity.Pos.Y), (int)Math.Floor(entity.Pos.Z));
        SetBlock(pos, blockCode);
        return pos;
    }

    private void SetBlock(BlockPos pos, string blockCode) => Host!.RunOnGameThread(() =>
    {
        Block block = Api!.World.GetBlock(new AssetLocation(blockCode))
            ?? throw new InvalidOperationException($"The game has no block named {blockCode}.");
        Api.World.BlockAccessor.SetBlock(block.BlockId, pos);
    });

    /// <summary>Puts a stack straight into a hotbar slot; a hot stack is at three quarters of its melting point, as out of a forge.</summary>
    private void Hold(ServerTestPlayer player, int slot, string code, int quantity, bool hot = false) => Host!.RunOnGameThread(() =>
    {
        var location = new AssetLocation(code);
        CollectibleObject collectible = (CollectibleObject?)Api!.World.GetItem(location) ?? Api.World.GetBlock(location);
        var stack = new ItemStack(collectible, quantity);
        if (hot)
        {
            float melting = collectible.GetMeltingPoint(Api.World, null, new DummySlot(stack));
            collectible.SetTemperature(Api.World, stack, melting * 0.75f, false);
        }
        ItemSlot target = player.Player!.InventoryManager.GetHotbarInventory()[slot];
        target.Itemstack = stack;
        target.MarkDirty();
    });

    private void Clear(ServerTestPlayer player, int slot) => Host!.RunOnGameThread(() =>
    {
        ItemSlot target = player.Player!.InventoryManager.GetHotbarInventory()[slot];
        target.Itemstack = null;
        target.MarkDirty();
    });
}
