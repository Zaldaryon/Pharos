using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.MathTools;
using Zaldaryon.Pharos.Assertions;
using Zaldaryon.Pharos.Server;
using Zaldaryon.Pharos.Tests.Support;
using Zaldaryon.Pharos.XUnit;
using Xunit;

namespace Zaldaryon.Pharos.Tests.Server;

public sealed class ChiselDriverTests : ServerScenarioBase
{
    private const string Granite = "game:rock-granite";
    private const string Basalt = "game:rock-basalt";

    [ServerScenario]
    public async Task Make_ConvertsABlockIntoAFullChiseledBlockOfItsMaterial()
    {
        ServerTestPlayer player = await CreateTestPlayerAsync(PlayerNames.Next());
        BlockPos pos = Near(player);

        ChiselState state = Server.Chisel.Make(pos, Granite);

        Assert.Equal("game:chiseledblock", Server.GetBlock(pos).Code.ToString());
        Assert.Equal(4096, state.Voxels.Count);
        Assert.Equal(new ChiselMaterial(Granite, 4096, 4096), Assert.Single(state.Materials));
        Assert.Equal(Granite, state.Voxels.MaterialAt(15, 15, 15));
    }

    [ServerScenario]
    public async Task Make_RefusesABlockTheGameDoesNotLetAChiselCut()
    {
        ServerTestPlayer player = await CreateTestPlayerAsync(PlayerNames.Next());
        BlockPos pos = Near(player);

        InvalidOperationException refused = Assert.Throws<InvalidOperationException>(() => Server.Chisel.Make(pos, "game:water-still-7"));

        Assert.Contains("does not allow chiseling", refused.Message, StringComparison.Ordinal);
        Assert.Throws<InvalidOperationException>(() => Server.Chisel.Make(pos, "game:chiseledblock"));
    }

    [ServerScenario]
    public async Task CarveAsync_RemovesExactlyTheShapeAndLeavesTheRest()
    {
        ServerTestPlayer player = await Chiseler();
        BlockPos pos = Near(player);
        Server.Chisel.Make(pos, Granite);
        VoxelShape trench = VoxelShape.Layers(
            ["################", "#..............#", "################"]);

        ChiselState state = await Server.Chisel.CarveAsync(player, pos, trench);

        PharosAssert.SameVoxels(VoxelShape.Full.Except(trench), state.Voxels);
        PharosAssert.SameVoxels(state.Voxels, Server.Chisel.Read(pos).Voxels);
        Assert.Equal(4096 - trench.Count, Assert.Single(state.Materials).Used);
    }

    [ServerScenario]
    public async Task CarveAsync_UsesTheLargerToolModesAndRefusesPartOfACube()
    {
        ServerTestPlayer player = await Chiseler();
        BlockPos pos = Near(player);
        Server.Chisel.Make(pos, Granite);
        VoxelShape corner = VoxelShape.Box(8, 8, 8, 15, 15, 15);

        ChiselState state = await Server.Chisel.CarveAsync(player, pos, corner, size: 4);

        PharosAssert.SameVoxels(VoxelShape.Full.Except(corner), state.Voxels);
        await Assert.ThrowsAsync<ArgumentException>(() => Server.Chisel.CarveAsync(player, pos, VoxelShape.Box(0, 0, 0, 0, 0, 0), size: 2));
    }

    [ServerScenario]
    public async Task CarveAsync_RemovingTheLastVoxelRemovesTheBlock()
    {
        ServerTestPlayer player = await Chiseler();
        BlockPos pos = Near(player);
        Server.Chisel.Make(pos, Granite);

        ChiselState state = await Server.Chisel.CarveAsync(player, pos, VoxelShape.Full, size: 8);

        Assert.Equal(0, state.Voxels.Count);
        Assert.Equal(0, Server.GetBlock(pos).Id);
    }

    [ServerScenario]
    public async Task CarveAsync_RefusesAPlayerWithoutAChiselOrOffHandHammer()
    {
        ServerTestPlayer player = await Chiseler();
        BlockPos pos = Near(player);
        Server.Chisel.Make(pos, Granite);

        Put(player, p => p.Entity.LeftHandItemSlot, null);
        InvalidOperationException noHammer = await Assert.ThrowsAsync<InvalidOperationException>(
            () => Server.Chisel.CarveAsync(player, pos, VoxelShape.Box(0, 0, 0, 0, 0, 0)));
        Put(player, p => p.InventoryManager.ActiveHotbarSlot, null);
        InvalidOperationException noChisel = await Assert.ThrowsAsync<InvalidOperationException>(
            () => Server.Chisel.CarveAsync(player, pos, VoxelShape.Box(0, 0, 0, 0, 0, 0)));

        Assert.Contains("hammer", noHammer.Message, StringComparison.Ordinal);
        Assert.Contains("no chisel", noChisel.Message, StringComparison.Ordinal);
        Assert.Equal(4096, Server.Chisel.Read(pos).Voxels.Count);
    }

    [ServerScenario]
    public async Task CarveAsync_RefusesAnOutOfReachBlock()
    {
        ServerTestPlayer player = await Chiseler();
        BlockPos pos = Near(player).AddCopy(12, 0, 0);
        Server.Chisel.Make(pos, Granite);

        InvalidOperationException refused = await Assert.ThrowsAsync<InvalidOperationException>(
            () => Server.Chisel.CarveAsync(player, pos, VoxelShape.Box(0, 0, 0, 0, 0, 0)));

        Assert.Contains("outside the player's picking range", refused.Message, StringComparison.Ordinal);
        Assert.Equal(4096, Server.Chisel.Read(pos).Voxels.Count);
    }

    [ServerScenario]
    public async Task AddMaterialAsync_RefusesAnOutOfReachBlockWithoutTakingTheMaterial()
    {
        ServerTestPlayer player = await Chiseler();
        BlockPos pos = Near(player).AddCopy(12, 0, 0);
        Server.Chisel.Make(pos, Granite);
        Put(player, p => p.InventoryManager.GetHotbarInventory()[1]!, Basalt, 2);

        InvalidOperationException refused = await Assert.ThrowsAsync<InvalidOperationException>(
            () => Server.Chisel.AddMaterialAsync(player, pos, Basalt));

        Assert.Contains("outside the player's picking range", refused.Message, StringComparison.Ordinal);
        Assert.Single(Server.Chisel.Read(pos).Materials);
        Assert.Equal(2, Server.RunOnGameThread(() => player.Player!.InventoryManager.GetHotbarInventory()[1]!.StackSize));
        Assert.True(Server.RunOnGameThread(() => player.Player!.InventoryManager.MouseItemSlot.Empty));
    }

    [ServerScenario]
    public async Task CarveAsync_StopsWhenTheChiselBreaks()
    {
        ServerTestPlayer player = await Chiseler();
        BlockPos pos = Near(player);
        Server.Chisel.Make(pos, Granite);
        Server.RunOnGameThread(() =>
        {
            ItemSlot slot = player.Player!.InventoryManager.ActiveHotbarSlot;
            slot.Itemstack!.Attributes.SetInt("durability", 1);
            slot.MarkDirty();
        });

        // Each edit wears the chisel one time in three, so a layer of 256 outlasts one point of durability.
        InvalidOperationException broke = await Assert.ThrowsAsync<InvalidOperationException>(
            () => Server.Chisel.CarveAsync(player, pos, VoxelShape.Box(0, 15, 0, 15, 15, 15)));

        Assert.Contains("broken chisel", broke.Message, StringComparison.Ordinal);
        Assert.InRange(Server.Chisel.Read(pos).Voxels.Count, 4096 - 255, 4095);
    }

    [ServerScenario]
    public async Task AddAsync_PutsBackCarvedVoxelsUpToTheMaterialsQuantity()
    {
        ServerTestPlayer player = await Chiseler();
        BlockPos pos = Near(player);
        Server.Chisel.Make(pos, Granite);
        VoxelShape floorCorner = VoxelShape.Box(0, 0, 0, 1, 1, 1);
        await Server.Chisel.CarveAsync(player, pos, floorCorner, size: 2);

        // The bottom layer: its add packet names a position below the block, as a player adding onto the face under it.
        ChiselState state = await Server.Chisel.AddAsync(player, pos, floorCorner, Granite);

        Assert.Equal(VoxelShape.Full.Count, state.Voxels.Count);
        Assert.Equal(Granite, state.Voxels.MaterialAt(0, 0, 0));
    }

    [ServerScenario]
    public async Task AddMaterialAsync_TakesABlockFromTheHotbarAndItsVoxelsCanBeAdded()
    {
        ServerTestPlayer player = await Chiseler();
        BlockPos pos = Near(player);
        Server.Chisel.Make(pos, Granite);
        Put(player, p => p.InventoryManager.GetHotbarInventory()[1]!, Basalt, 3);
        VoxelShape patch = VoxelShape.Box(0, 15, 0, 3, 15, 3);

        ChiselState withBasalt = await Server.Chisel.AddMaterialAsync(player, pos, Basalt);
        ChiselState state = await Server.Chisel.AddAsync(player, pos, patch, Basalt);

        Assert.Equal([Granite, Basalt], withBasalt.Materials.Select(material => material.Code));
        Assert.Equal(new ChiselMaterial(Basalt, 4096, patch.Count), state.Materials[1]);
        Assert.Equal(Basalt, state.Voxels.MaterialAt(3, 15, 3));
        Assert.Equal(Granite, state.Voxels.MaterialAt(4, 15, 3));
        Assert.Equal(2, Server.RunOnGameThread(() => player.Player!.InventoryManager.GetHotbarInventory()[1]!.StackSize));
        Assert.True(Server.RunOnGameThread(() => player.Player!.InventoryManager.MouseItemSlot.Empty));
    }

    [ServerScenario]
    public async Task AddAsync_RefusesAMaterialTheBlockDoesNotHaveOrHasRunOutOf()
    {
        ServerTestPlayer player = await Chiseler();
        BlockPos pos = Near(player);
        Server.Chisel.Make(pos, Granite);
        await Server.Chisel.CarveAsync(player, pos, VoxelShape.Box(0, 15, 0, 1, 15, 1));

        InvalidOperationException unknown = await Assert.ThrowsAsync<InvalidOperationException>(
            () => Server.Chisel.AddAsync(player, pos, VoxelShape.Box(0, 15, 0, 0, 15, 0), Basalt));
        // A whole 2-voxel cube needs 8 spare voxels; only the 4 carved ones are left.
        InvalidOperationException spent = await Assert.ThrowsAsync<InvalidOperationException>(
            () => Server.Chisel.AddAsync(player, pos, VoxelShape.Box(0, 14, 0, 1, 15, 1), Granite, size: 2));

        Assert.Contains("AddMaterialAsync", unknown.Message, StringComparison.Ordinal);
        Assert.Contains("not enough", spent.Message, StringComparison.Ordinal);
        Assert.Equal(4092, Server.Chisel.Read(pos).Voxels.Count);
    }

    [ServerScenario]
    public async Task AddMaterialAsync_ReturnsTheBlockWhenTheGameRefusesTheMaterial()
    {
        ServerTestPlayer player = await Chiseler();
        BlockPos pos = Near(player);
        Server.Chisel.Make(pos, Granite);
        Put(player, p => p.InventoryManager.GetHotbarInventory()[1]!, "game:torch-basic-extinct-up", 2);

        await Assert.ThrowsAsync<InvalidOperationException>(() => Server.Chisel.AddMaterialAsync(player, pos, "game:torch-basic-extinct-up"));

        Assert.Single(Server.Chisel.Read(pos).Materials);
        Assert.Equal(2, Server.RunOnGameThread(() => player.Player!.InventoryManager.GetHotbarInventory()[1]!.StackSize));
        Assert.True(Server.RunOnGameThread(() => player.Player!.InventoryManager.MouseItemSlot.Empty));
    }

    [ServerScenario]
    public async Task RotateAsync_TurnsTheVoxelsAsVoxelShapeRotateDoes()
    {
        ServerTestPlayer player = await Chiseler();
        BlockPos pos = Near(player);
        Server.Chisel.Make(pos, Granite);
        // An L on one corner has no rotational symmetry, so a wrong direction cannot pass.
        VoxelShape cut = VoxelShape.Box(0, 12, 0, 7, 15, 3).Union(VoxelShape.Box(0, 12, 4, 3, 15, 7));
        ChiselState carved = await Server.Chisel.CarveAsync(player, pos, cut, size: 4);

        VoxelShape current = carved.Voxels;
        foreach (int turns in new[] { 1, 2, -1 })
        {
            ChiselState rotated = await Server.Chisel.RotateAsync(pos, turns);
            current = VoxelShape.Rotate(current, turns);
            PharosAssert.SameVoxels(current, rotated.Voxels);
            Assert.Equal(carved.Materials, rotated.Materials);
        }
    }

    [ServerScenario]
    public async Task ChiseledBlock_KeepsItsVoxelsAndMaterialsAcrossAChunkReload()
    {
        ServerTestPlayer player = await Chiseler();
        BlockPos pos = Near(player);
        Server.Chisel.Make(pos, Granite);
        Put(player, p => p.InventoryManager.GetHotbarInventory()[1]!, Basalt, 1);
        await Server.Chisel.CarveAsync(player, pos, VoxelShape.Box(0, 8, 0, 7, 15, 7), size: 8);
        await Server.Chisel.AddMaterialAsync(player, pos, Basalt);
        ChiselState before = await Server.Chisel.AddAsync(player, pos, VoxelShape.Box(0, 8, 0, 1, 9, 1), Basalt, size: 2);

        // The server keeps a player's chunk column loaded, so the player leaves first.
        player.Dispose();
        await Server.World.UnloadChunksAsync(pos, pos);
        await Server.World.ReloadChunksAsync(pos, pos);
        ChiselState after = Server.Chisel.Read(pos);

        Assert.Equal(before.Voxels, after.Voxels);
        Assert.Equal(before.Materials, after.Materials);
    }

    private async Task<ServerTestPlayer> Chiseler()
    {
        ServerTestPlayer player = await CreateTestPlayerAsync(PlayerNames.Next());
        Put(player, p => p.InventoryManager.GetHotbarInventory()[0]!, "game:chisel-iron", 1);
        Put(player, p => p.Entity.LeftHandItemSlot, "game:hammer-iron", 1);
        // The scenario world is creative, where the game asks for no hammer and takes no material.
        Server.RunOnGameThread(() =>
        {
            player.Player!.WorldData.CurrentGameMode = EnumGameMode.Survival;
            player.Player.WorldData.PickingRange = Vintagestory.API.Config.GlobalConstants.DefaultPickingRange;
        });
        await player.Bot.SelectSlotAsync(0);
        return player;
    }

    private static BlockPos Near(ServerTestPlayer player)
    {
        Entity entity = player.Entity!;
        return new BlockPos((int)Math.Floor(entity.Pos.X) + 2, (int)Math.Floor(entity.Pos.Y), (int)Math.Floor(entity.Pos.Z));
    }

    private void Put(ServerTestPlayer player, System.Func<Vintagestory.API.Server.IServerPlayer, ItemSlot> slot, string? code, int quantity = 1) =>
        Server.RunOnGameThread(() =>
        {
            ItemSlot target = slot(player.Player!);
            target.Itemstack = null;
            if (code is not null)
            {
                var location = new AssetLocation(code);
                CollectibleObject collectible = (CollectibleObject?)Api!.World.GetItem(location) ?? Api.World.GetBlock(location)
                    ?? throw new InvalidOperationException($"The game has no item or block named {code}.");
                target.Itemstack = new ItemStack(collectible, quantity);
            }
            target.MarkDirty();
        });
}
