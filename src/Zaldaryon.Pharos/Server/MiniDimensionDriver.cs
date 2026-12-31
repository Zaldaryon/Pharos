using System.Collections;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.Common;
using Vintagestory.Common.Database;

namespace Zaldaryon.Pharos.Server;

/// <summary>A block in a mini dimension, using offsets relative to its origin.</summary>
public sealed record MiniDimensionBlock(int X, int Y, int Z, string Code);

/// <summary>Native movable blocks and their server-side transform.</summary>
public sealed record MiniDimensionState(int SubId, Vec3d Origin, IReadOnlyList<MiniDimensionBlock> Blocks);

/// <summary>Manipulates the game's movable block accessor and its native chunk registration.</summary>
public sealed class MiniDimensionDriver
{
    private const int OriginOffset = 8192;
    private readonly EmbeddedServerHost _host;
    internal MiniDimensionDriver(EmbeddedServerHost host) => _host = host;

    /// <summary>Creates a native mini dimension from non-air block codes and local offsets.</summary>
    [TimeDomain(TimeDomain.None)]
    public int Create(IEnumerable<MiniDimensionBlock> blocks, Vec3d origin)
    {
        ArgumentNullException.ThrowIfNull(blocks);
        ValidateOrigin(origin);
        var input = blocks.ToArray();
        if (input.Length == 0) throw new ArgumentException("Supply at least one block.", nameof(blocks));
        if (input.Select(b => (b.X, b.Y, b.Z)).Distinct().Count() != input.Length)
            throw new ArgumentException("Duplicate local positions are not supported.", nameof(blocks));
        foreach (var block in input) ValidateOffset(block.X, block.Y, block.Z);
        return _host.RunOnGameThread(() =>
        {
            var world = _host.Api.World;
            var resolved = input.Select(b => (Block: b, Native: world.GetBlock(new AssetLocation(b.Code))
                ?? throw new ArgumentException($"Unknown block '{b.Code}'.", nameof(blocks)))).ToArray();
            if (resolved.Any(b => b.Native.BlockId == 0))
                throw new ArgumentException("Air does not create a movable block.", nameof(blocks));
            return CreateNative(origin, dimension =>
            {
                foreach (var (block, native) in resolved)
                    dimension.SetBlock(native.BlockId, Storage(block.X, block.Y, block.Z));
            });
        });
    }

    /// <summary>Copies the non-air blocks of a loaded region; the minimum corner is the local origin.</summary>
    /// <remarks>Copies blocks (not entities or block entity inventory). The source region is unchanged.</remarks>
    [TimeDomain(TimeDomain.None)]
    public int Create((BlockPos Min, BlockPos Max) region, Vec3d origin)
    {
        ValidateOrigin(origin);
        ArgumentNullException.ThrowIfNull(region.Min);
        ArgumentNullException.ThrowIfNull(region.Max);
        BlockPos min = region.Min.Copy(), max = region.Max.Copy();
        if (min.dimension != max.dimension || min.X > max.X || min.Y > max.Y || min.Z > max.Z)
            throw new ArgumentException("Region must be ordered within one dimension.", nameof(region));
        ValidateOffset(checked(max.X - min.X), checked(max.Y - min.Y), checked(max.Z - min.Z));
        return _host.RunOnGameThread(() =>
        {
            var accessor = _host.Api.World.BlockAccessor;
            List<MiniDimensionBlock> blocks = [];
            for (int y = min.Y; y <= max.Y; y++)
            for (int z = min.Z; z <= max.Z; z++)
            for (int x = min.X; x <= max.X; x++)
            {
                BlockPos pos = new(x, y, z, min.dimension);
                if (accessor.GetChunkAtBlockPos(pos) == null)
                    throw new InvalidOperationException($"Source chunk not loaded at {pos}.");
                Block solid = accessor.GetBlock(pos, BlockLayersAccess.Solid);
                Block fluid = accessor.GetBlock(pos, BlockLayersAccess.Fluid);
                Block block = solid.BlockId != 0 ? solid : fluid;
                if (solid.BlockId != 0 && fluid.BlockId != 0)
                    throw new NotSupportedException("A mixed solid/fluid cell requires a schematic to preserve both layers.");
                if (block.BlockId != 0) blocks.Add(new(x - min.X, y - min.Y, z - min.Z, block.Code.ToString()));
            }
            return Create(blocks, origin);
        });
    }

    /// <summary>Places a native schematic in a new movable dimension using the game's mini-dimension paste operation.</summary>
    [TimeDomain(TimeDomain.None)]
    public int Create(BlockSchematic schematic, Vec3d origin)
    {
        ArgumentNullException.ThrowIfNull(schematic);
        ValidateOrigin(origin);
        if (schematic.SizeX <= 0 || schematic.SizeY <= 0 || schematic.SizeZ <= 0)
            throw new ArgumentException("The schematic must have a positive size.", nameof(schematic));
        ValidateOffset(schematic.SizeX - 1, schematic.SizeY - 1, schematic.SizeZ - 1);
        return _host.RunOnGameThread(() => CreateNative(origin, dimension =>
            schematic.PasteToMiniDimension(_host.Api, _host.Api.World.BlockAccessor, dimension, Storage(0, 0, 0), false)));
    }

    /// <summary>Moves the native transform by the given relative offset without rewriting its chunks.</summary>
    [TimeDomain(TimeDomain.None)]
    public void Move(int subId, Vec3d offset)
    {
        ValidateOrigin(offset);
        _host.RunOnGameThread(() =>
        {
            IMiniDimension dimension = Require(subId);
            Vec3d next = dimension.CurrentPos.XYZ.Add(offset);
            ValidateOrigin(next);
            dimension.CurrentPos.SetPos(next);
            dimension.Dirty = true;
        });
    }

    /// <summary>Reads live block data and position from the native accessor, not from a driver-owned copy.</summary>
    [TimeDomain(TimeDomain.None)]
    public MiniDimensionState Read(int subId) => _host.RunOnGameThread(() => ReadNative(Require(subId), _host.Api.World, _host.Server.WorldMap));

    /// <summary>Whether the native server currently has this subdimension registered.</summary>
    [TimeDomain(TimeDomain.None)]
    public bool Exists(int subId) => _host.RunOnGameThread(() => _host.Api.Server.GetMiniDimension(subId) != null);

    internal IMiniDimension Require(int subId) => _host.Api.Server.GetMiniDimension(subId)
        ?? throw new InvalidOperationException($"Mini dimension {subId} is not loaded.");

    internal static MiniDimensionState ReadNative(IMiniDimension dimension, IWorldAccessor world, WorldMap map)
    {
        // Read the native chunk map so that edits made by mods after creation are included.
        var chunks = (IDictionary)GameMembers.Get(dimension, "chunks")!;
        List<MiniDimensionBlock> blocks = [];
        foreach (DictionaryEntry entry in chunks)
        {
            ChunkPos pos = map.ChunkPosFromChunkIndex3D((long)entry.Key);
            IWorldChunk chunk = (IWorldChunk)entry.Value!;
            chunk.Unpack_ReadOnly();
            var data = chunk.Data;
            for (int index = 0; index < 32 * 32 * 32; index++)
            {
                int solid = data.GetBlockId(index, BlockLayersAccess.Solid), fluid = data.GetBlockId(index, BlockLayersAccess.Fluid);
                int x = (pos.X * 32) % 16384 - OriginOffset + index % 32;
                int y = (pos.Y * 32) % 16384 - OriginOffset + index / 1024;
                int z = (pos.Z * 32) % 16384 - OriginOffset + index / 32 % 32;
                if (solid != 0) blocks.Add(new(x, y, z, world.GetBlock(solid).Code.ToString()));
                if (fluid != 0) blocks.Add(new(x, y, z, world.GetBlock(fluid).Code.ToString()));
            }
        }
        return new(dimension.subDimensionId, dimension.CurrentPos.XYZ.Clone(),
            blocks.OrderBy(b => b.X).ThenBy(b => b.Y).ThenBy(b => b.Z).ThenBy(b => b.Code, StringComparer.Ordinal).ToArray());
    }

    private int CreateNative(Vec3d origin, Action<IMiniDimension> populate)
    {
        var save = (SaveGame)_host.Api.WorldManager.SaveGame;
        int previous = save.MiniDimensionsCreated;
        if (previous >= 16777215 || _host.Api.Server.GetMiniDimension(previous + 1) != null)
            throw new InvalidOperationException("The next native mini-dimension ID is unavailable.");
        IMiniDimension dimension = _host.Api.World.BlockAccessor.CreateMiniDimension(origin.Clone());
        int id = _host.Api.Server.LoadMiniDimension(dimension);
        // The API allocates the ID; the movable accessor must also be assigned it.
        if (id <= 0 || id >= 16777216) throw new InvalidOperationException("No native mini-dimension ID is available.");
        dimension.SetSubDimensionId(id);
        try
        {
            populate(dimension);
            dimension.Dirty = true;
            dimension.CollectChunksForSending(_host.Api.World.AllOnlinePlayers);
            return id;
        }
        catch
        {
            RollbackRuntimeState.DiscardCreatedMiniDimension(_host.Server, id);
            save.MiniDimensionsCreated = previous;
            throw;
        }
    }

    private static BlockPos Storage(int x, int y, int z) => new(x + OriginOffset, y + OriginOffset, z + OriginOffset, Dimensions.MiniDimensions);

    private static void ValidateOffset(int x, int y, int z)
    {
        if (x < -OriginOffset || x >= OriginOffset || y < -OriginOffset || y >= OriginOffset || z < -OriginOffset || z >= OriginOffset)
            throw new ArgumentOutOfRangeException(nameof(x), "Local block coordinates must fit within one native mini dimension.");
    }

    private static void ValidateOrigin(Vec3d origin)
    {
        ArgumentNullException.ThrowIfNull(origin);
        if (!double.IsFinite(origin.X) || !double.IsFinite(origin.Y) || !double.IsFinite(origin.Z))
            throw new ArgumentException("Coordinates must be finite.", nameof(origin));
    }
}
