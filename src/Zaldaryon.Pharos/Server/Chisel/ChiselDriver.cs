using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Zaldaryon.Pharos;
using Zaldaryon.Pharos.XUnit;

namespace Zaldaryon.Pharos.Server;

/// <summary>A material of a chiseled block.</summary>
/// <param name="Code">The block code of the material.</param>
/// <param name="Available">The most voxels the block may have of it, or null when the block keeps no count.</param>
/// <param name="Used">The voxels the block has of it now.</param>
public sealed record ChiselMaterial(string Code, int? Available, int Used);

/// <summary>The state of a chiseled block.</summary>
/// <param name="Voxels">The voxels, each with its material.</param>
/// <param name="Materials">The block's materials, in the order the block lists them.</param>
/// <param name="Name">The name given to the block, or an empty string.</param>
public sealed record ChiselState(VoxelShape Voxels, IReadOnlyList<ChiselMaterial> Materials, string Name);

/// <summary>
/// Chiseled blocks: converts a block, carves and adds voxels with the packets a player's chisel sends, so the server
/// checks access, tool mode and material quantities. Pharos checks picking range before sending edits. Rotation uses
/// the game's schematic transform.
/// </summary>
public sealed class ChiselDriver
{
    private const int EditPacket = 1010;
    private const int MaxEditsPerBatch = 32;
    private const int MaxTicksPerBatch = 10;

    private readonly EmbeddedServerHost _host;

    internal ChiselDriver(EmbeddedServerHost host) => _host = host;

    /// <summary>
    /// Places a block and turns it into a chiseled block the way a chisel does: the game must allow chiseling the
    /// material, and the block gets all of its voxels. No player is involved, so claims and the off-hand hammer are not
    /// checked. A block the game refuses stays placed.
    /// </summary>
    /// <param name="pos">The position, in a loaded chunk.</param>
    /// <param name="fromBlock">The block to chisel, such as <c>game:rock-granite</c>.</param>
    /// <exception cref="InvalidOperationException">The game has no such block, refuses to chisel it, or the chunk is not loaded.</exception>
    [TimeDomain(TimeDomain.None)]
    public ChiselState Make(BlockPos pos, string fromBlock)
    {
        ArgumentNullException.ThrowIfNull(pos);
        ArgumentException.ThrowIfNullOrWhiteSpace(fromBlock);
        BlockPos at = pos.Copy();
        string code = Qualify(fromBlock);
        _host.RunOnGameThread(() =>
        {
            ICoreServerAPI api = Api;
            Block source = api.World.GetBlock(new AssetLocation(code))
                ?? throw new InvalidOperationException($"The game has no block named {code}.");
            Item chisel = api.World.Items.FirstOrDefault(item => item?.Code is not null && IsChisel(item))
                ?? throw new InvalidOperationException("The game has no chisel, so the survival mod is not loaded.");
            // A chisel converts anything but a microblock: it carves a chiseled block and leaves the others alone.
            if (IsA(source, "BlockMicroBlock")) throw new InvalidOperationException($"{code} is a microblock already.");
            api.World.BlockAccessor.SetBlock(source.BlockId, at);
            if (!(bool)GameMembers.Call(chisel, "IsValidChiselingMaterial", api, at, source, null)! || source.Resistance > 100f)
                throw new InvalidOperationException($"The game does not allow chiseling {code}.");

            Block chiseled = api.World.GetBlock(new AssetLocation("game:chiseledblock"))
                ?? throw new InvalidOperationException("The game has no chiseled block.");
            api.World.BlockAccessor.SetBlock(chiseled.BlockId, at);
            BlockEntity entity = Entity(api.World, at);
            GameMembers.Call(entity, "WasPlaced", source, null);
            entity.MarkDirty(true);
        });
        return Read(at);
    }

    /// <summary>Reads the voxels, materials and quantities of the chiseled block at a position.</summary>
    /// <param name="pos">The chiseled block's position.</param>
    /// <exception cref="InvalidOperationException">There is no chiseled block there.</exception>
    [TimeDomain(TimeDomain.None)]
    public ChiselState Read(BlockPos pos)
    {
        ArgumentNullException.ThrowIfNull(pos);
        return _host.RunOnGameThread(() => ReadOnGameThread(Api.World, pos));
    }

    /// <summary>
    /// Removes voxels with the player's chisel, one packet per cube of the tool mode, as a player does with the attack
    /// button. Voxels already empty are skipped. Removing the last voxel removes the block, and the returned state is
    /// empty.
    /// </summary>
    /// <param name="player">The joined player, with a chisel in the active hotbar slot, a hammer in the off hand outside
    /// creative mode, an empty cursor, and the block within reach.</param>
    /// <param name="pos">The chiseled block's position.</param>
    /// <param name="shape">The voxels to remove.</param>
    /// <param name="size">The chisel's tool mode: cubes of 1, 2, 4 or 8 voxels. The shape must be made of whole cubes
    /// aligned to that size.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>The state after the last edit.</returns>
    /// <exception cref="InvalidOperationException">The player cannot chisel, the chisel broke, or the server refused an edit.</exception>
    [TimeDomain(TimeDomain.Ticks | TimeDomain.Random)]
    public Task<ChiselState> CarveAsync(ServerTestPlayer player, BlockPos pos, VoxelShape shape, int size = 1, CancellationToken ct = default) =>
        EditAsync(player, pos, shape, null, size, ct);

    /// <summary>
    /// Adds voxels of one material with the player's chisel, one packet per cube of the tool mode. Voxels that already
    /// have the material are skipped, and voxels of another material are replaced. The material must be one of the
    /// block's; <see cref="AddMaterialAsync"/> adds one.
    /// </summary>
    /// <param name="player">The joined player, as for <see cref="CarveAsync"/>.</param>
    /// <param name="pos">The chiseled block's position.</param>
    /// <param name="shape">The voxels to add.</param>
    /// <param name="material">The block code of the material.</param>
    /// <param name="size">The chisel's tool mode, as for <see cref="CarveAsync"/>.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>The state after the last edit.</returns>
    /// <exception cref="InvalidOperationException">
    /// The block does not have the material or enough of it left, the player cannot chisel, or the server refused an edit.
    /// </exception>
    [TimeDomain(TimeDomain.Ticks | TimeDomain.Random)]
    public Task<ChiselState> AddAsync(ServerTestPlayer player, BlockPos pos, VoxelShape shape, string material, int size = 1, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(material);
        return EditAsync(player, pos, shape, Qualify(material), size, ct);
    }

    /// <summary>
    /// Adds a material to a chiseled block the way a player does: takes one block of it from the hotbar onto the cursor
    /// and picks it in the chisel's tool mode dialog. The server checks that it can be chiseled, and takes the block
    /// outside creative mode, except when the chiseled block is already full of it. A block of a material the
    /// chiseled block already has raises its quantity.
    /// </summary>
    /// <param name="player">The joined player, with a chisel in the active hotbar slot, the material in the hotbar and an
    /// empty cursor.</param>
    /// <param name="pos">The chiseled block's position.</param>
    /// <param name="material">The block code of the material.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>The state with the material.</returns>
    /// <exception cref="InvalidOperationException">The player lacks the chisel or the block, or the server refused the material.</exception>
    [TimeDomain(TimeDomain.Ticks)]
    public async Task<ChiselState> AddMaterialAsync(ServerTestPlayer player, BlockPos pos, string material, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(pos);
        ArgumentException.ThrowIfNullOrWhiteSpace(material);
        BlockPos at = pos.Copy();
        string code = Qualify(material);
        (ChiselState before, string hotbar, int slot, string cursor, int mode) = _host.RunOnGameThread(() =>
        {
            IServerPlayer byPlayer = RequirePlayer(player);
            ItemSlot chisel = RequireChisel(byPlayer);
            RequirePickingRange(byPlayer, at);
            IInventory inventory = byPlayer.InventoryManager.GetHotbarInventory();
            int found = -1;
            for (int i = 0; i < inventory.Count; i++)
            {
                if (inventory[i]?.Itemstack is { Class: EnumItemClass.Block } stack && stack.Collectible.Code.ToString() == code) { found = i; break; }
            }
            if (found < 0) throw new InvalidOperationException($"The player has no {code} in the hotbar.");
            return (ReadOnGameThread(Api.World, at), inventory.InventoryID, found, byPlayer.InventoryManager.MouseItemSlot.Inventory.InventoryID,
                chisel.Itemstack!.Attributes.GetInt("toolMode"));
        });

        BotResult taken = await player.Bot.MoveSlotAsync(hotbar, slot, cursor, 0, quantity: 1, ct: ct).ConfigureAwait(false);
        if (!taken.Accepted) throw new InvalidOperationException($"The server did not move {code} to the cursor: {taken.Reason ?? taken.Error?.Message}");
        ChiselState state = before;
        try
        {
            _host.RunOnGameThread(() => RequirePickingRange(RequirePlayer(player), at));
            player.Bot.SendToolMode(mode, at);
            for (int tick = 0; tick < MaxTicksPerBatch; tick++)
            {
                ct.ThrowIfCancellationRequested();
                _host.Tick();
                await Task.Delay(1, ct).ConfigureAwait(false);
                state = Read(at);
                if (!state.Materials.SequenceEqual(before.Materials)) return state;
            }
        }
        finally
        {
            // Creative mode keeps the block, and a refused material is never taken: it goes back where it came from.
            int left = _host.RunOnGameThread(() => RequirePlayer(player).InventoryManager.MouseItemSlot.StackSize);
            if (left > 0) await player.Bot.MoveSlotAsync(cursor, 0, hotbar, slot, left, ct: CancellationToken.None).ConfigureAwait(false);
        }
        throw new InvalidOperationException(
            $"The server did not add {code} to the chiseled block at {at}: the game does not allow chiseling it, or the player may not edit the block.");
    }

    /// <summary>
    /// Rotates a chiseled block around its vertical axis through the game's <c>OnTransformed</c>, as a rotated schematic
    /// does, including the materials that have rotated variants. <see cref="VoxelShape.Rotate"/> gives the voxels to
    /// expect. This is a world edit: no player and no claim check is involved.
    /// </summary>
    /// <param name="pos">The chiseled block's position.</param>
    /// <param name="quarterTurns">How many quarter turns, clockwise seen from above; negative turns the other way.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>The rotated state.</returns>
    [TimeDomain(TimeDomain.Ticks)]
    public Task<ChiselState> RotateAsync(BlockPos pos, int quarterTurns, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(pos);
        ct.ThrowIfCancellationRequested();
        BlockPos at = pos.Copy();
        int degrees = ((quarterTurns % 4) + 4) % 4 * 90;
        if (degrees == 0) return Task.FromResult(Read(at));
        _host.RunOnGameThread(() =>
        {
            ICoreServerAPI api = Api;
            BlockEntity live = Entity(api.World, at);
            var tree = new TreeAttribute();
            live.ToTreeAttributes(tree);
            var blockCodes = new Dictionary<int, AssetLocation>();
            foreach (int id in (tree["materials"] as IntArrayAttribute)?.value ?? [])
                blockCodes[id] = api.World.GetBlock(id).Code;

            // A schematic transforms a fresh entity of the block's class, not the one in the world.
            Block block = api.World.BlockAccessor.GetBlock(at);
            BlockEntity scratch = api.ClassRegistry.CreateBlockEntity(block.EntityClass);
            scratch.Pos = at.Copy();
            scratch.CreateBehaviors(block, api.World);
            ((IRotatable)scratch).OnTransformed(api.World, tree, degrees, blockCodes, new Dictionary<int, AssetLocation>(), null);
            live.FromTreeAttributes(tree, api.World);
            live.MarkDirty(true);
        });
        _host.Tick();
        return Task.FromResult(Read(at));
    }

    private async Task<ChiselState> EditAsync(ServerTestPlayer player, BlockPos pos, VoxelShape shape, string? material, int size, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(pos);
        ArgumentNullException.ThrowIfNull(shape);
        BlockPos at = pos.Copy();
        IReadOnlyList<Vec3i> cubes = Cubes(shape, size);

        (ChiselState state, int mode) = _host.RunOnGameThread(() =>
        {
            IServerPlayer byPlayer = RequirePlayer(player);
            ItemSlot chisel = RequireChisel(byPlayer);
            RequirePickingRange(byPlayer, at);
            return (ReadOnGameThread(Api.World, at), ToolMode(chisel, size));
        });

        int materialIndex = 0;
        if (material is not null)
        {
            while (materialIndex < state.Materials.Count && state.Materials[materialIndex].Code != material) materialIndex++;
            if (materialIndex == state.Materials.Count)
                throw new InvalidOperationException(
                    $"The chiseled block at {at} has no {material}; it has {string.Join(", ", state.Materials.Select(m => m.Code))}. Add it with AddMaterialAsync first.");
        }

        List<Vec3i> pending = cubes.Where(cube => Changes(state.Voxels, cube, size, material)).ToList();
        // A mod may lift the game's quantity limit.
        if (material is not null && _host.RunOnGameThread(() => (bool)GameMembers.Get(Entity(Api.World, at), "ConstrainToAvailableMaterialQuantity")!))
            RequireQuantity(state, state.Materials[materialIndex], pending, size);
        if (pending.Count == 0) return state;

        BotResult selected = await player.Bot.SetToolModeAsync(mode, at, ct: ct).ConfigureAwait(false);
        if (!selected.Accepted) throw new InvalidOperationException(selected.Reason ?? selected.Error?.Message ?? "The server did not set the chisel's tool mode.");

        VoxelShape expected = state.Voxels;
        for (int sent = 0; sent < pending.Count;)
        {
            ct.ThrowIfCancellationRequested();
            // The server accepts the packet with any item in hand, so Pharos stops where a player's chisel would.
            // A batch never outlasts the chisel: each edit wears it by one at most.
            int batch = Math.Min(Math.Min(MaxEditsPerBatch, pending.Count - sent), _host.RunOnGameThread(() =>
            {
                IServerPlayer byPlayer = RequirePlayer(player);
                ItemSlot chisel = RequireChisel(byPlayer);
                RequirePickingRange(byPlayer, at);
                if (byPlayer.WorldData.CurrentGameMode == EnumGameMode.Creative) return MaxEditsPerBatch;
                int durability = chisel.Itemstack!.Collectible.GetRemainingDurability(chisel.Itemstack);
                return durability > 0 ? durability : MaxEditsPerBatch;
            }));

            foreach (Vec3i cube in pending.GetRange(sent, batch))
            {
                player.Bot.SendBlockEntityPacket(at, EditPacket, Edit(cube, size, material is null, materialIndex));
                expected = Apply(expected, cube, size, material);
            }
            sent += batch;
            state = await WaitForVoxelsAsync(at, expected, ct).ConfigureAwait(false);
        }
        return state;
    }

    private async Task<ChiselState> WaitForVoxelsAsync(BlockPos pos, VoxelShape expected, CancellationToken ct)
    {
        ChiselState state = null!;
        for (int tick = 0; tick < MaxTicksPerBatch; tick++)
        {
            ct.ThrowIfCancellationRequested();
            _host.Tick();
            await Task.Delay(1, ct).ConfigureAwait(false);
            state = _host.RunOnGameThread(() =>
                Api.World.BlockAccessor.GetBlock(pos).Id == 0 ? new ChiselState(VoxelShape.Empty, [], "") : ReadOnGameThread(Api.World, pos));
            if (state.Voxels.Equals(expected)) return state;
        }
        throw new InvalidOperationException(
            $"The server did not make the edit at {pos}: its {state.Voxels.Count} voxels are not the {expected.Count} expected. " +
            "The player must be within reach of the block and allowed to use it.");
    }

    private static ChiselState ReadOnGameThread(IWorldAccessor world, BlockPos pos)
    {
        BlockEntity entity = Entity(world, pos);
        var tree = new TreeAttribute();
        entity.ToTreeAttributes(tree);
        int[] ids = (tree["materials"] as IntArrayAttribute)?.value ?? [];
        int[]? available = (tree["availMaterialQuantities"] as IntArrayAttribute)?.value;
        uint[] cuboids = (tree["cuboids"] as IntArrayAttribute)?.AsUint ?? [];
        string[] codes = ids.Select(id => world.GetBlock(id).Code.ToString()).ToArray();

        // Each cuboid packs its bounds in six nibbles, the high bounds less one, and its material index above them.
        var materials = new int[VoxelShape.Size, VoxelShape.Size, VoxelShape.Size];
        var used = new int[ids.Length];
        foreach (uint cuboid in cuboids)
        {
            int material = (int)(cuboid >> 24);
            for (int x = (int)(cuboid & 15); x <= (int)((cuboid >> 12) & 15); x++)
                for (int y = (int)((cuboid >> 4) & 15); y <= (int)((cuboid >> 16) & 15); y++)
                    for (int z = (int)((cuboid >> 8) & 15); z <= (int)((cuboid >> 20) & 15); z++)
                    {
                        materials[x, y, z] = material + 1;
                        used[material]++;
                    }
        }

        return new ChiselState(
            VoxelShape.Create((x, y, z) => materials[x, y, z] == 0 ? null : codes[materials[x, y, z] - 1]),
            codes.Select((code, i) => new ChiselMaterial(code, available is not null && i < available.Length ? available[i] : null, used[i])).ToArray(),
            tree.GetString("blockName") ?? "");
    }

    private static BlockEntity Entity(IWorldAccessor world, BlockPos pos)
    {
        BlockEntity? entity = world.BlockAccessor.GetBlockEntity(pos);
        if (entity is not null && IsA(entity, "BlockEntityChisel")) return entity;
        throw new InvalidOperationException(
            $"There is no chiseled block at {pos}: it holds {world.BlockAccessor.GetBlock(pos).Code}. Is the chunk loaded?");
    }

    private ICoreServerAPI Api => (ICoreServerAPI)_host.Server.Api;

    private static bool IsChisel(CollectibleObject collectible) => IsA(collectible, "ItemChisel");

    // By name, so a mod's subclass counts: Pharos does not build against the survival mod.
    private static bool IsA(object instance, string typeName)
    {
        for (Type? type = instance.GetType(); type is not null; type = type.BaseType)
        {
            if (type.Name == typeName) return true;
        }
        return false;
    }

    private static IServerPlayer RequirePlayer(ServerTestPlayer player) =>
        player.Player ?? throw new InvalidOperationException($"{player.PlayerUID} has not joined the server.");

    // Vintage Story 1.22.0 accepts chisel edits even when no part of the block is within reach.
    // Leave precise hit validation to the server; reject a block whose nearest point is too far away.
    private static void RequirePickingRange(IServerPlayer player, BlockPos position)
    {
        var entity = player.Entity;
        double eyeX = entity.Pos.X + entity.LocalEyePos.X;
        double eyeY = entity.Pos.Y + entity.LocalEyePos.Y;
        double eyeZ = entity.Pos.Z + entity.LocalEyePos.Z;
        double dx = eyeX - Math.Clamp(eyeX, position.X, position.X + 1.0);
        double dy = eyeY - Math.Clamp(eyeY, position.Y, position.Y + 1.0);
        double dz = eyeZ - Math.Clamp(eyeZ, position.Z, position.Z + 1.0);
        double range = player.WorldData.PickingRange;
        if (entity.Pos.Dimension != position.dimension || !double.IsFinite(range) || range < 0 ||
            !(dx * dx + dy * dy + dz * dz <= range * range))
            throw new InvalidOperationException($"The chiseled block at {position} is outside the player's picking range.");
    }

    // What the client checks before it sends a chisel packet: the server's packet handler does not.
    private static ItemSlot RequireChisel(IServerPlayer player)
    {
        ItemSlot slot = player.InventoryManager.ActiveHotbarSlot;
        if (slot.Itemstack is not { } stack || !IsChisel(stack.Collectible))
            throw new InvalidOperationException("The player holds no chisel in the active hotbar slot; a broken chisel leaves it empty.");
        if (player.WorldData.CurrentGameMode != EnumGameMode.Creative && player.InventoryManager.OffhandTool != EnumTool.Hammer)
            throw new InvalidOperationException("Chiseling outside creative mode requires a hammer in the off hand.");
        if (!player.InventoryManager.MouseItemSlot.Empty)
            throw new InvalidOperationException("The player's cursor holds an item; with the cursor full, a tool mode change adds a material instead.");
        return slot;
    }

    private static int ToolMode(ItemSlot chisel, int size)
    {
        var modes = (SkillItem[])GameMembers.Get(chisel.Itemstack!.Collectible, "ToolModes")!;
        for (int mode = 0; mode < modes.Length; mode++)
        {
            // The size modes are the first four; rotate, flip and rename share size 1 and come after them.
            if (modes[mode].Data is { } data && (int)GameMembers.Get(data, "ChiselSize")! == size) return mode;
        }
        throw new InvalidOperationException($"The chisel has no tool mode of size {size}.");
    }

    internal static IReadOnlyList<Vec3i> Cubes(VoxelShape shape, int size)
    {
        if (size is not (1 or 2 or 4 or 8)) throw new ArgumentOutOfRangeException(nameof(size), size, "A chisel cube has 1, 2, 4 or 8 voxels on a side.");
        var cubes = new List<Vec3i>();
        for (int y = 0; y < VoxelShape.Size; y += size)
            for (int z = 0; z < VoxelShape.Size; z += size)
                for (int x = 0; x < VoxelShape.Size; x += size)
                {
                    int inside = 0;
                    for (int dx = 0; dx < size; dx++)
                        for (int dy = 0; dy < size; dy++)
                            for (int dz = 0; dz < size; dz++)
                                if (shape.Contains(x + dx, y + dy, z + dz)) inside++;
                    if (inside == 0) continue;
                    if (inside != size * size * size)
                        throw new ArgumentException($"The shape fills only part of the {size}-voxel cube at ({x}, {y}, {z}). Use a smaller size or whole aligned cubes.", nameof(shape));
                    cubes.Add(new Vec3i(x, y, z));
                }
        return cubes;
    }

    private static bool Changes(VoxelShape voxels, Vec3i cube, int size, string? material)
    {
        for (int x = cube.X; x < cube.X + size; x++)
            for (int y = cube.Y; y < cube.Y + size; y++)
                for (int z = cube.Z; z < cube.Z + size; z++)
                    if (material is null ? voxels.Contains(x, y, z) : voxels.MaterialAt(x, y, z) != material) return true;
        return false;
    }

    private static VoxelShape Apply(VoxelShape voxels, Vec3i cube, int size, string? material) =>
        VoxelShape.Create((x, y, z) =>
            x >= cube.X && x < cube.X + size && y >= cube.Y && y < cube.Y + size && z >= cube.Z && z < cube.Z + size
                ? material
                : voxels.MaterialAt(x, y, z));

    // The server refuses an add that could pass the quantity without a word, so the whole edit is checked up front.
    private static void RequireQuantity(ChiselState state, ChiselMaterial material, IReadOnlyList<Vec3i> cubes, int size)
    {
        if (material.Available is not { } available) return;
        int used = material.Used;
        foreach (Vec3i cube in cubes)
        {
            if (used + size * size * size > available)
                throw new InvalidOperationException(
                    $"The chiseled block has not enough {material.Code}: {material.Used} of {available} voxels are used. Carve some or add material first.");
            for (int x = cube.X; x < cube.X + size; x++)
                for (int y = cube.Y; y < cube.Y + size; y++)
                    for (int z = cube.Z; z < cube.Z + size; z++)
                        if (state.Voxels.MaterialAt(x, y, z) != material.Code) used++;
        }
    }

    // The payload of BlockEntityChisel's use-over packet. An add lands one cube beyond the sent position, along the face.
    private static byte[] Edit(Vec3i cube, int size, bool isBreak, int materialIndex)
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        writer.Write(cube.X);
        writer.Write(isBreak ? cube.Y : cube.Y - size);
        writer.Write(cube.Z);
        writer.Write(isBreak);
        writer.Write((ushort)BlockFacing.UP.Index);
        writer.Write((byte)materialIndex);
        writer.Flush();
        return stream.ToArray();
    }

    private static string Qualify(string code) => code.Contains(':', StringComparison.Ordinal) ? code : "game:" + code;
}
