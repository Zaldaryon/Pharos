using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.MathTools;
using Zaldaryon.Pharos.XUnit;

namespace Zaldaryon.Pharos.Server;

/// <summary>A snapshot of a native static translocator's repair and destination state.</summary>
public sealed record TranslocatorState(int RepairState, int RequiredRepairs, bool Ready, BlockPos? Target, bool Relative)
{
    /// <summary>Whether the necessary repairs have been completed.</summary>
    public bool FullyRepaired => RepairState >= RequiredRepairs;
}

/// <summary>Controls native teleport pads without replacing their collision, warmup or teleport logic.</summary>
public sealed class TeleportDriver
{
    private const string TeleporterType = "Vintagestory.GameContent.BlockEntityTeleporter";
    private const string TranslocatorType = "Vintagestory.GameContent.BlockEntityStaticTranslocator";
    private readonly EmbeddedServerHost _host;

    internal TeleportDriver(EmbeddedServerHost host) => _host = host;

    /// <summary>Creates an empty alternate-world column where the normal-world map chunk is loaded.</summary>
    /// <remarks>Does not overwrite a loaded column. For persisted terrain, use LoadDimensionColumnAsync first.</remarks>
    [TimeDomain(TimeDomain.None)]
    public void CreateDimensionColumn(int chunkX, int chunkZ, int dimension)
    {
        DimensionTravel.Validate(dimension);
        if (dimension == 0) throw new ArgumentException("Use normal-world chunk loading for dimension zero.", nameof(dimension));
        _host.RunOnGameThread(() => DimensionTravel.CreateColumn(_host, chunkX, chunkZ, dimension));
    }

    /// <summary>Loads an existing dimension column with the native dimension-specific loading API.</summary>
    [TimeDomain(TimeDomain.Ticks | TimeDomain.Calendar | TimeDomain.Random | TimeDomain.Background)]
    public async Task LoadDimensionColumnAsync(int chunkX, int chunkZ, int dimension, int maxTicks = 600, CancellationToken ct = default)
    {
        DimensionTravel.Validate(dimension);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxTicks);
        ct.ThrowIfCancellationRequested();
        _host.RunOnGameThread(() =>
        {
            DimensionTravel.ValidateColumn(_host, chunkX, chunkZ);
            if (!DimensionTravel.ColumnLoaded(_host, chunkX, chunkZ, dimension))
                _host.Api.WorldManager.LoadChunkColumnForDimension(chunkX, chunkZ, dimension);
        });
        if (!await _host.TryTickUntilAsync(() => _host.RunOnGameThread(() =>
            DimensionTravel.ColumnLoaded(_host, chunkX, chunkZ, dimension)), maxTicks, ct: ct).ConfigureAwait(false))
            throw new TimeoutException($"Dimension {dimension} column ({chunkX}, {chunkZ}) did not load within {maxTicks} ticks.");
    }

    /// <summary>Links two existing native teleporters bidirectionally in the normal world.</summary>
    [TimeDomain(TimeDomain.None)]
    public void Link(BlockPos a, BlockPos b)
    {
        ArgumentNullException.ThrowIfNull(a);
        ArgumentNullException.ThrowIfNull(b);
        if (a.Equals(b) || a.dimension != 0 || b.dimension != 0)
            throw new ArgumentException("Link requires two distinct pads in the normal world.");
        BlockPos first = a.Copy(), second = b.Copy();
        _host.RunOnGameThread(() =>
        {
            BlockEntity left = Require(first, TeleporterType);
            BlockEntity right = Require(second, TeleporterType);
            object locA = Location(left), locB = Location(right);
            Assign(left, locA, second, GameMembers.Get(locB, "SourceName"));
            Assign(right, locB, first, GameMembers.Get(locA, "SourceName"));
        });
    }

    /// <summary>Reads the linked target, or null if the native teleporter is unlinked.</summary>
    [TimeDomain(TimeDomain.None)]
    public BlockPos? Target(BlockPos pad)
    {
        ArgumentNullException.ThrowIfNull(pad);
        return _host.RunOnGameThread(() => (GameMembers.Get(Location(Require(pad, TeleporterType)), "TargetPos") as BlockPos)?.Copy());
    }

    /// <summary>Clears one pad's destination without removing the native block.</summary>
    [TimeDomain(TimeDomain.None)]
    public void Unlink(BlockPos pad)
    {
        ArgumentNullException.ThrowIfNull(pad);
        _host.RunOnGameThread(() =>
        {
            BlockEntity be = Require(pad, TeleporterType);
            Assign(be, Location(be), null, null);
        });
    }

    /// <summary>Returns a handle to a placed native translocator, including its broken variant.</summary>
    [TimeDomain(TimeDomain.None)]
    public TranslocatorView Translocator(BlockPos pos)
    {
        ArgumentNullException.ThrowIfNull(pos);
        BlockPos copy = pos.Copy();
        _host.RunOnGameThread(() => ReadTranslocator(copy));
        return new(this, copy);
    }

    internal TranslocatorState ReadTranslocator(BlockPos pos)
    {
        var world = _host.Api.World;
        Block block = world.BlockAccessor.GetBlock(pos);
        if (block.GetType().FullName != "Vintagestory.GameContent.BlockStaticTranslocator")
            throw new InvalidOperationException($"No native translocator at {pos}.");
        if (block.Variant["state"] == "broken") return new(0, 4, false, null, false);
        BlockEntity be = Require(pos, TranslocatorType);
        return new((int)GameMembers.Get(be, "repairState")!, (int)GameMembers.Get(be, "RepairInteractionsRequired")!,
            GameMembers.Get(be, "canTeleport") is true, (GameMembers.Get(be, "TargetLocation") as BlockPos)?.Copy(),
            GameMembers.Get(be, "tpLocationIsOffset") is true);
    }

    internal TranslocatorState Read(BlockPos pos) => _host.RunOnGameThread(() => ReadTranslocator(pos));

    internal async Task<TranslocatorState> RepairAsync(BlockPos pos, ServerTestPlayer player, CancellationToken ct)
    {
        CheckPlayer(player);
        var before = Read(pos);
        if (before.FullyRepaired) throw new InvalidOperationException("The translocator is already repaired.");
        BotResult result = await player.Bot.UseBlockAsync(pos, ct: ct).ConfigureAwait(false);
        var after = Read(pos);
        if (after.RepairState <= before.RepairState)
            throw new InvalidOperationException(result.Reason ?? "The native translocator refused the selected repair item.");
        return after;
    }

    internal void Activate(BlockPos pos, BlockPos target, bool relative)
    {
        ArgumentNullException.ThrowIfNull(target);
        if (pos.dimension != 0 || target.dimension != 0)
            throw new ArgumentException("Vanilla translocator destinations use normal-world coordinates.");
        _host.RunOnGameThread(() =>
        {
            BlockEntity be = Require(pos, TranslocatorType);
            if (!ReadTranslocator(pos).FullyRepaired) throw new InvalidOperationException("Repair the translocator before activating it.");
            GameMembers.Set(be, "findNextChunk", false);
            GameMembers.Set(be, "tpLocation", target.Copy());
            GameMembers.Set(be, "tpLocationIsOffset", relative);
            GameMembers.Call(be, "DoActivate");
        });
    }

    internal (Vec3d Pad, Vec3d Target) GetContact(ServerTestPlayer player, BlockPos pos)
    {
        CheckPlayer(player);
        return _host.RunOnGameThread(() =>
        {
            EntityPlayer entity = player.Entity!;
            if (entity.Pos.Dimension != pos.dimension || pos.dimension != 0)
                throw new InvalidOperationException("The player and the native travel pad must be in the normal world.");
            BlockEntity be = _host.Api.World.BlockAccessor.GetBlockEntity(pos) ?? throw new InvalidOperationException("No travel pad is placed here.");
            if (be.GetType().FullName == TranslocatorType && ReadTranslocator(pos) is not { Ready: true, Target: not null })
                throw new InvalidOperationException("The translocator is not ready.");
            if (be.GetType().FullName != TranslocatorType && be.GetType().FullName != TeleporterType)
                throw new InvalidOperationException("The block is not a native teleporter or translocator.");
            Vec3d target = (GameMembers.Call(be, "GetTarget", entity) as Vec3d)?.Clone()
                ?? throw new InvalidOperationException("The travel pad has no destination.");
            if (GameMembers.Get(be, "tpLocationIsOffset") is true) target.Add(pos.X, pos.Y, pos.Z);
            if (target.DistanceTo(new Vec3d(pos.X + 0.5, pos.Y, pos.Z + 0.5)) < 1.5)
                throw new InvalidOperationException("The destination must be away from the source pad.");
            var boxes = be.Block.GetCollisionBoxes(_host.Api.World.BlockAccessor, pos);
            float height = boxes.Where(b => b.MinX <= 0.5 && b.MaxX >= 0.5 && b.MinZ <= 0.5 && b.MaxZ >= 0.5)
                .Select(b => b.MaxY).DefaultIfEmpty(0).Max();
            if (height <= 0) throw new InvalidOperationException("The native pad has no center collision surface.");
            return (new Vec3d(pos.X + 0.5, pos.Y + height + 0.01, pos.Z + 0.5), target);
        });
    }

    internal bool ContactOrArrived(ServerTestPlayer player, BlockPos pos, Vec3d pad, Vec3d target)
    {
        return _host.RunOnGameThread(() =>
        {
            EntityPlayer entity = player.Entity!;
            if (!entity.Teleporting && entity.Pos.XYZ.DistanceTo(target) <= 0.9) return true;
            if (entity.Teleporting || entity.Pos.Dimension != pos.dimension || entity.Pos.XYZ.DistanceTo(pad) > 0.045) return false;
            var world = _host.Api.World;
            var block = world.BlockAccessor.GetBlock(pos);
            if (block.GetType().FullName is "Vintagestory.GameContent.BlockTeleporter" or "Vintagestory.GameContent.BlockStaticTranslocator")
                block.OnEntityCollide(world, entity, pos, BlockFacing.UP, entity.Pos.Motion.Clone(), false);
            return false;
        });
    }

    private void CheckPlayer(ServerTestPlayer player)
    {
        ArgumentNullException.ThrowIfNull(player);
        if (!ReferenceEquals(player.RequireBotHost(), _host) || !player.IsConnected || player.Entity is not { Alive: true })
            throw new InvalidOperationException("A living player joined to this server is required.");
    }

    private BlockEntity Require(BlockPos pos, string type)
    {
        BlockEntity? be = _host.Api.World.BlockAccessor.GetBlockEntity(pos);
        if (be?.GetType().FullName != type) throw new InvalidOperationException($"No {type} at {pos}.");
        return be;
    }

    private static object Location(BlockEntity be) => GameMembers.Get(be, "tpLocation")
        ?? throw new InvalidOperationException("The native teleporter manager has no location for this pad.");

    private static void Assign(BlockEntity be, object location, BlockPos? target, object? name)
    {
        GameMembers.Set(location, "TargetPos", target?.Copy());
        GameMembers.Set(location, "TargetName", name);
        be.MarkDirty(true);
    }
}

/// <summary>A live handle for a native translocator; repairs consume the player's held vanilla items.</summary>
public sealed class TranslocatorView
{
    private readonly TeleportDriver _driver;
    private readonly BlockPos _position;
    internal TranslocatorView(TeleportDriver driver, BlockPos position) => (_driver, _position) = (driver, position);

    /// <summary>Samples the current repair count, required count and native destination.</summary>
    [TimeDomain(TimeDomain.None)]
    public TranslocatorState Read() => _driver.Read(_position);

    /// <summary>Performs one native repair interaction using the selected hotbar stack.</summary>
    [TimeDomain(TimeDomain.Ticks | TimeDomain.Random | TimeDomain.Calendar | TimeDomain.Background)]
    public Task<TranslocatorState> RepairAsync(ServerTestPlayer player, CancellationToken ct = default) => _driver.RepairAsync(_position, player, ct);

    /// <summary>Sets an explicit destination and activates a fully repaired translocator.</summary>
    [TimeDomain(TimeDomain.None)]
    public void Activate(BlockPos target, bool relative = false) => _driver.Activate(_position, target, relative);
}
