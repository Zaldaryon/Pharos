using System.Globalization;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Server;
using Vintagestory.Common;
using Vintagestory.Server;
using Zaldaryon.Pharos.Core;

namespace Zaldaryon.Pharos.Server;

/// <summary>
/// Deterministic hash of one 32-block-tall vertical subchunk inside a column.
/// </summary>
public sealed record WorldgenSubchunkHash(int ChunkY, ulong Hash)
{
    /// <summary>Lowest Y block coordinate in this subchunk, inclusive.</summary>
    public int MinY => ChunkY * GlobalConstants.ChunkSize;

    /// <summary>Highest Y block coordinate in this subchunk, inclusive.</summary>
    public int MaxY => (ChunkY + 1) * GlobalConstants.ChunkSize - 1;

    /// <summary>Lowercase 16-character hexadecimal representation of <see cref="Hash"/>.</summary>
    public string Hex => Hash.ToString("x16", CultureInfo.InvariantCulture);

    /// <inheritdoc/>
    public override string ToString() => $"Y {MinY}..{MaxY}: {Hex}";
}

/// <summary>
/// Deterministic hash of a single chunk column, broken down by 32-block vertical subchunks
/// so golden comparisons can pinpoint the exact differing Y range.
/// </summary>
public sealed class WorldgenColumnHash
{
    /// <summary>Creates a column hash from its coordinates, layers, combined hash, and per-subchunk hashes.</summary>
    public WorldgenColumnHash(
        int chunkX,
        int chunkZ,
        WorldgenHashLayers layers,
        ulong hash,
        IReadOnlyList<WorldgenSubchunkHash> subchunks)
    {
        ArgumentNullException.ThrowIfNull(subchunks);
        ChunkX = chunkX;
        ChunkZ = chunkZ;
        Layers = layers;
        Hash = hash;
        Subchunks = subchunks;
    }

    /// <summary>Chunk X coordinate.</summary>
    public int ChunkX { get; }

    /// <summary>Chunk Z coordinate.</summary>
    public int ChunkZ { get; }

    /// <summary>The layers included in this hash.</summary>
    public WorldgenHashLayers Layers { get; }

    /// <summary>Combined 64-bit deterministic hash across all vertical subchunks.</summary>
    public ulong Hash { get; }

    /// <summary>Lowercase 16-character hexadecimal representation of <see cref="Hash"/>.</summary>
    public string Hex => Hash.ToString("x16", CultureInfo.InvariantCulture);

    /// <summary>Per-subchunk hashes ordered from <c>ChunkY = 0</c> upwards.</summary>
    public IReadOnlyList<WorldgenSubchunkHash> Subchunks { get; }

    /// <inheritdoc/>
    public override string ToString() => $"({ChunkX},{ChunkZ}) [{Layers}]: {Hex}";
}

/// <summary>
/// Deterministic per-column hashes for a <see cref="WorldgenArea"/>.
/// </summary>
public sealed class WorldgenAreaHash
{
    /// <summary>Creates an area hash from its area, layers, and ordered column hashes.</summary>
    public WorldgenAreaHash(
        WorldgenArea area,
        WorldgenHashLayers layers,
        IReadOnlyList<WorldgenColumnHash> columns)
    {
        ArgumentNullException.ThrowIfNull(columns);
        Area = area;
        Layers = layers;
        Columns = columns;

        ulong combined = StableHash.Seed;
        combined = StableHash.AddLong(combined, (long)layers);
        foreach (WorldgenColumnHash column in columns)
        {
            combined = StableHash.AddLong(combined, column.ChunkX);
            combined = StableHash.AddLong(combined, column.ChunkZ);
            combined = StableHash.Add(combined, column.Hash);
        }

        Hash = StableHash.Finish(combined);
    }

    /// <summary>The hashed chunk-column rectangle.</summary>
    public WorldgenArea Area { get; }

    /// <summary>The hashed block layers.</summary>
    public WorldgenHashLayers Layers { get; }

    /// <summary>Column hashes in deterministic row-major order (X outer, Z inner).</summary>
    public IReadOnlyList<WorldgenColumnHash> Columns { get; }

    /// <summary>Combined 64-bit deterministic hash across every column in <see cref="Area"/>.</summary>
    public ulong Hash { get; }

    /// <summary>Lowercase 16-character hexadecimal representation of <see cref="Hash"/>.</summary>
    public string Hex => Hash.ToString("x16", CultureInfo.InvariantCulture);

    /// <inheritdoc/>
    public override string ToString() => $"{Area} [{Layers}]: {Hex} ({Columns.Count} columns)";
}

internal static class WorldgenHasher
{
    private const int ChunkSize = GlobalConstants.ChunkSize;
    private const int BlocksPerChunk = ChunkSize * ChunkSize * ChunkSize;
    private const long MaxColumnsPerAreaHash = 4096;
    private static readonly ulong s_airHash = StableHash.Of("game:air");

    internal static ulong[] BuildBlockCodeHashes(IList<Block> blocks)
    {
        ulong[] hashes = new ulong[blocks.Count];
        for (int i = 0; i < blocks.Count; i++)
        {
            Block? block = blocks[i];
            hashes[i] = block?.Code is { } code ? StableHash.Of(code.ToString()) : s_airHash;
        }

        return hashes;
    }

    internal static WorldgenColumnHash HashColumn(
        ServerMain server,
        ICoreServerAPI api,
        int chunkX,
        int chunkZ,
        WorldgenHashLayers layers,
        ulong[]? blockCodeHashes = null)
    {
        if (layers == 0)
        {
            throw new ArgumentOutOfRangeException(nameof(layers), layers, "At least one hash layer must be selected.");
        }

        int chunkYCount = api.WorldManager.MapSizeY / ChunkSize;
        if (!server.IsChunkColumnFullyLoaded(chunkX, chunkZ))
        {
            throw new InvalidOperationException(
                $"Chunk column ({chunkX},{chunkZ}) is not loaded; generate or load it before hashing.");
        }

        ulong[] codeHashes = blockCodeHashes ?? BuildBlockCodeHashes(api.World.Blocks);
        WorldgenSubchunkHash[] subchunks = new WorldgenSubchunkHash[chunkYCount];
        ulong columnHash = StableHash.Seed;
        columnHash = StableHash.AddLong(columnHash, (long)layers);

        for (int cy = 0; cy < chunkYCount; cy++)
        {
            IServerChunk? chunk = api.WorldManager.GetChunk(chunkX, cy, chunkZ);
            ulong subHash = HashSubchunk(chunk, layers, codeHashes);
            subchunks[cy] = new WorldgenSubchunkHash(cy, subHash);
            columnHash = StableHash.AddLong(columnHash, cy);
            columnHash = StableHash.Add(columnHash, subHash);
        }

        return new WorldgenColumnHash(chunkX, chunkZ, layers, StableHash.Finish(columnHash), subchunks);
    }

    internal static WorldgenAreaHash HashArea(
        ServerMain server,
        ICoreServerAPI api,
        WorldgenArea area,
        WorldgenHashLayers layers)
    {
        if (layers == 0)
        {
            throw new ArgumentOutOfRangeException(nameof(layers), layers, "At least one hash layer must be selected.");
        }

        if (area.ColumnCount > MaxColumnsPerAreaHash)
        {
            throw new ArgumentOutOfRangeException(nameof(area),
                $"The area {area} covers {area.ColumnCount} columns; hash at most {MaxColumnsPerAreaHash} columns at a time.");
        }

        ulong[] codeHashes = BuildBlockCodeHashes(api.World.Blocks);
        List<WorldgenColumnHash> columns = new((int)Math.Min(area.ColumnCount, 256));
        foreach ((int cx, int cz) in area.EnumerateColumns())
        {
            columns.Add(HashColumn(server, api, cx, cz, layers, codeHashes));
        }

        return new WorldgenAreaHash(area, layers, columns);
    }

    private static ulong HashSubchunk(IServerChunk? chunk, WorldgenHashLayers layers, ulong[] codeHashes)
    {
        ulong hash = StableHash.Seed;
        if (chunk == null)
        {
            hash = StableHash.Add(hash, 0UL);
            return StableHash.Finish(hash);
        }

        chunk.Unpack_ReadOnly();
        IChunkBlocks data = chunk.Data;

        if (layers.HasFlag(WorldgenHashLayers.Blocks))
        {
            hash = StableHash.Add(hash, 1UL);
            for (int i = 0; i < BlocksPerChunk; i++)
            {
                int blockId = data.GetBlockId(i, BlockLayersAccess.Solid);
                ulong blockHash = (uint)blockId < (uint)codeHashes.Length ? codeHashes[blockId] : s_airHash;
                hash = StableHash.Add(hash, blockHash);
            }
        }

        if (layers.HasFlag(WorldgenHashLayers.Fluids))
        {
            hash = StableHash.Add(hash, 2UL);
            for (int i = 0; i < BlocksPerChunk; i++)
            {
                int fluidId = data.GetFluid(i);
                ulong fluidHash = (uint)fluidId < (uint)codeHashes.Length ? codeHashes[fluidId] : s_airHash;
                hash = StableHash.Add(hash, fluidHash);
            }
        }

        if (layers.HasFlag(WorldgenHashLayers.Decors))
        {
            hash = StableHash.Add(hash, 4UL);
            if (chunk is WorldChunk worldChunk && worldChunk.Decors is { Count: > 0 } decors)
            {
                KeyValuePair<int, Block>[] entries;
                lock (decors)
                {
                    entries = [.. decors];
                }

                Array.Sort(entries, static (a, b) => a.Key.CompareTo(b.Key));
                hash = StableHash.AddLong(hash, entries.Length);
                foreach (KeyValuePair<int, Block> entry in entries)
                {
                    hash = StableHash.AddLong(hash, entry.Key);
                    int blockId = entry.Value?.Id ?? 0;
                    ulong decorHash = (uint)blockId < (uint)codeHashes.Length ? codeHashes[blockId] : s_airHash;
                    hash = StableHash.Add(hash, decorHash);
                }
            }
            else
            {
                hash = StableHash.AddLong(hash, 0);
            }
        }

        return StableHash.Finish(hash);
    }
}
