using Vintagestory.API.Config;
using Vintagestory.API.MathTools;

namespace Zaldaryon.Pharos.Server;

/// <summary>
/// Which block layers <see cref="ServerWorldgenDriver.Hash(int, int, WorldgenHashLayers)"/>
/// includes when hashing a chunk column.
/// </summary>
[Flags]
public enum WorldgenHashLayers
{
    /// <summary>Solid blocks in each chunk.</summary>
    Blocks = 1,

    /// <summary>Fluid blocks in each chunk.</summary>
    Fluids = 2,

    /// <summary>Decor blocks attached to block faces in each chunk.</summary>
    Decors = 4,

    /// <summary>All block, fluid, and decor layers.</summary>
    All = Blocks | Fluids | Decors,
}

/// <summary>
/// An inclusive rectangle of chunk columns used by <see cref="ServerWorldgenDriver"/> for
/// generation, feature search, hashing, and golden comparison.
/// </summary>
public readonly record struct WorldgenArea
{
    /// <summary>Creates a normalized chunk-column rectangle with <see cref="MinX"/> &lt;= <see cref="MaxX"/> and <see cref="MinZ"/> &lt;= <see cref="MaxZ"/>.</summary>
    public WorldgenArea(int chunkX1, int chunkZ1, int chunkX2, int chunkZ2)
    {
        if (chunkX1 <= chunkX2)
        {
            MinX = chunkX1;
            MaxX = chunkX2;
        }
        else
        {
            MinX = chunkX2;
            MaxX = chunkX1;
        }

        if (chunkZ1 <= chunkZ2)
        {
            MinZ = chunkZ1;
            MaxZ = chunkZ2;
        }
        else
        {
            MinZ = chunkZ2;
            MaxZ = chunkZ1;
        }
    }

    /// <summary>Lowest chunk X coordinate, inclusive.</summary>
    public int MinX { get; }

    /// <summary>Lowest chunk Z coordinate, inclusive.</summary>
    public int MinZ { get; }

    /// <summary>Highest chunk X coordinate, inclusive.</summary>
    public int MaxX { get; }

    /// <summary>Highest chunk Z coordinate, inclusive.</summary>
    public int MaxZ { get; }

    /// <summary>Number of columns along the X axis, computed in 64-bit arithmetic to avoid overflow.</summary>
    public long Width => (long)MaxX - MinX + 1;

    /// <summary>Number of columns along the Z axis, computed in 64-bit arithmetic to avoid overflow.</summary>
    public long Depth => (long)MaxZ - MinZ + 1;

    /// <summary>Total number of chunk columns in the area, or <see cref="long.MaxValue"/> if the product overflows.</summary>
    public long ColumnCount
    {
        get
        {
            long width = Width;
            long depth = Depth;
            if (width > 0 && depth > long.MaxValue / width) return long.MaxValue;
            return width * depth;
        }
    }

    /// <summary>Lowest block coordinate in the area (at Y = 0), when coordinates fit in 32-bit block space.</summary>
    public BlockPos BlockMin => new(
        checked(MinX * GlobalConstants.ChunkSize),
        0,
        checked(MinZ * GlobalConstants.ChunkSize),
        0);

    /// <summary>Highest horizontal block coordinate in the area (at Y = 0), inclusive.</summary>
    public BlockPos BlockMax => new(
        checked((MaxX + 1) * GlobalConstants.ChunkSize - 1),
        0,
        checked((MaxZ + 1) * GlobalConstants.ChunkSize - 1),
        0);

    /// <summary>Whether <paramref name="chunkX"/> and <paramref name="chunkZ"/> lie inside this area.</summary>
    public bool ContainsColumn(int chunkX, int chunkZ) =>
        chunkX >= MinX && chunkX <= MaxX && chunkZ >= MinZ && chunkZ <= MaxZ;

    /// <summary>Enumerates every <c>(ChunkX, ChunkZ)</c> column in deterministic row-major order (X outer, Z inner).</summary>
    public IEnumerable<(int ChunkX, int ChunkZ)> EnumerateColumns()
    {
        for (long cx = MinX; cx <= MaxX; cx++)
        {
            for (long cz = MinZ; cz <= MaxZ; cz++)
            {
                yield return ((int)cx, (int)cz);
            }
        }
    }

    /// <inheritdoc/>
    public override string ToString() => $"({MinX},{MinZ})..({MaxX},{MaxZ})";
}
