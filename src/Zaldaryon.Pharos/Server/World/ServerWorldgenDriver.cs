using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.Server;

namespace Zaldaryon.Pharos.Server;

/// <summary>
/// Generates or regenerates chunk areas, traces worldgen passes and block-write attribution,
/// searches generated features, hashes columns, and profiles worldgen cost. See
/// <see cref="EmbeddedServerHost.Worldgen"/>.
/// </summary>
/// <remarks>
/// Generation runs the server's own chunk queue, so the game decides how many passes run and
/// which neighbouring columns it needs. Use <see cref="GenerateAsync(int, int, int, int, int, bool, CancellationToken)"/>
/// to delete and regenerate columns on demand, or <see cref="MeasureAsync"/> to profile an
/// unloaded area.
/// </remarks>
public sealed class ServerWorldgenDriver
{
    private const int DefaultMaxTicks = 4000;
    private const int MaxColumnsPerRequest = 64;

    private readonly EmbeddedServerHost _host;
    private readonly object _traceLock = new();
    private bool _traceOpening;
    private PassTrace? _activeTrace;
    private PassTrace? _lastTrace;

    internal ServerWorldgenDriver(EmbeddedServerHost host) => _host = host;

    /// <summary>Builds a normalized inclusive chunk-column rectangle for generation, search, hashing, or golden checks.</summary>
    [TimeDomain(TimeDomain.None)]
    public WorldgenArea Area(int chunkX1, int chunkZ1, int chunkX2, int chunkZ2) =>
        new(chunkX1, chunkZ1, chunkX2, chunkZ2);

    /// <summary>
    /// Deletes and regenerates every chunk column in the inclusive rectangle from <c>(chunkX1, chunkZ1)</c>
    /// to <c>(chunkX2, chunkZ2)</c> and waits until every worldgen pass has completed.
    /// </summary>
    /// <param name="chunkX1">First chunk X, inclusive.</param>
    /// <param name="chunkZ1">First chunk Z, inclusive.</param>
    /// <param name="chunkX2">Last chunk X, inclusive.</param>
    /// <param name="chunkZ2">Last chunk Z, inclusive.</param>
    /// <param name="maxTicks">Maximum server ticks to advance while waiting for generation.</param>
    /// <param name="deleteRegions">When true, also deletes enclosing map regions before regenerating.</param>
    /// <param name="ct">Cancels the wait between ticks.</param>
    /// <exception cref="ArgumentOutOfRangeException">The area leaves the world, covers more than 64 columns, or <paramref name="maxTicks"/> is not positive.</exception>
    /// <exception cref="InvalidOperationException">An online player stands inside one of the columns to be regenerated.</exception>
    /// <exception cref="TimeoutException">The columns did not finish generating within <paramref name="maxTicks"/>.</exception>
    [TimeDomain(TimeDomain.Ticks | TimeDomain.Random | TimeDomain.Background)]
    public Task GenerateAsync(
        int chunkX1,
        int chunkZ1,
        int chunkX2,
        int chunkZ2,
        int maxTicks = DefaultMaxTicks,
        bool deleteRegions = false,
        CancellationToken ct = default) =>
        GenerateAsync(new WorldgenArea(chunkX1, chunkZ1, chunkX2, chunkZ2), maxTicks, deleteRegions, ct);

    /// <summary>
    /// Deletes and regenerates every chunk column in <paramref name="area"/> and waits until every
    /// worldgen pass has completed.
    /// </summary>
    [TimeDomain(TimeDomain.Ticks | TimeDomain.Random | TimeDomain.Background)]
    public async Task GenerateAsync(
        WorldgenArea area,
        int maxTicks = DefaultMaxTicks,
        bool deleteRegions = false,
        CancellationToken ct = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxTicks);
        ct.ThrowIfCancellationRequested();

        int completed = 0;
        _host.RunOnGameThread(() =>
        {
            ServerMain server = _host.Server;
            ICoreServerAPI api = _host.Api;
            ValidateAreaBounds(api, area, checkColumnCap: true);
            EnsureNoPlayerInArea(server, area);

            int regionChunks = Math.Max(1, api.WorldManager.RegionSize / GlobalConstants.ChunkSize);
            HashSet<(int RegionX, int RegionZ)>? regions = deleteRegions ? [] : null;

            foreach ((int cx, int cz) in area.EnumerateColumns())
            {
                long index2d = server.WorldMap.MapChunkIndex2D(cx, cz);
                server.RemoveChunkColumnFromForceLoadedList(index2d);
                api.WorldManager.DeleteChunkColumn(cx, cz);
                regions?.Add((cx / regionChunks, cz / regionChunks));
            }

            if (regions != null)
            {
                foreach ((int rx, int rz) in regions)
                {
                    api.WorldManager.DeleteMapRegion(rx, rz);
                }
            }

            WorldSnapshot.ForgetCachedChunk(server);
            api.WorldManager.LoadChunkColumnPriority(
                area.MinX,
                area.MinZ,
                area.MaxX,
                area.MaxZ,
                new ChunkLoadOptions { OnLoaded = () => Volatile.Write(ref completed, 1) });
        });

        bool finished = await _host.TryTickUntilAsync(
            () => Volatile.Read(ref completed) == 1 && AreAllColumnsLoaded(area),
            maxTicks,
            ct).ConfigureAwait(false);
        if (!finished)
        {
            throw new TimeoutException(
                $"Worldgen for area {area} did not finish in {maxTicks} ticks.");
        }
    }

    /// <summary>
    /// Starts tracing worldgen handler calls per pass and column, and attributes block writes made
    /// through <see cref="IWorldGenBlockAccessor"/> while the returned <see cref="PassTrace"/> is open.
    /// </summary>
    /// <param name="maxAttributions">Upper bound on distinct block positions recorded by the write hook.</param>
    /// <exception cref="InvalidOperationException">A worldgen pass trace is already open on this host.</exception>
    [TimeDomain(TimeDomain.None)]
    public PassTrace TracePasses(int maxAttributions = PassTrace.DefaultMaxAttributions)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxAttributions);
        lock (_traceLock)
        {
            if (_traceOpening || (_activeTrace != null && !_activeTrace.IsDisposed))
            {
                throw new InvalidOperationException("A worldgen pass trace is already open on this host.");
            }

            _traceOpening = true;
        }

        try
        {
            PassTrace trace = _host.RunOnGameThread(() => PassTrace.Open(_host, OnTraceDisposed, maxAttributions));
            lock (_traceLock)
            {
                _activeTrace = trace;
                _lastTrace = trace;
                _traceOpening = false;
            }

            return trace;
        }
        catch
        {
            lock (_traceLock) _traceOpening = false;
            throw;
        }
    }

    /// <summary>
    /// Returns which pass, handler, and mod last wrote <paramref name="pos"/> through
    /// <see cref="IWorldGenBlockAccessor"/> during the active or most recent <see cref="PassTrace"/>,
    /// or <see langword="null"/> if no traced write touched that position.
    /// </summary>
    /// <exception cref="ArgumentNullException"><paramref name="pos"/> is null.</exception>
    [TimeDomain(TimeDomain.None)]
    public BlockAttribution? Attribute(BlockPos pos)
    {
        ArgumentNullException.ThrowIfNull(pos);
        PassTrace? trace;
        lock (_traceLock) trace = _activeTrace ?? _lastTrace;
        return trace?.Attribute(pos);
    }

    /// <summary>
    /// Scans loaded chunks in <paramref name="region"/> and returns positions and counts for blocks
    /// whose code matches <paramref name="codePattern"/> (supporting <c>*</c> and <c>?</c> wildcards).
    /// </summary>
    /// <exception cref="ArgumentException"><paramref name="codePattern"/> is blank.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="region"/> leaves the world or <paramref name="maxPositions"/> is negative.</exception>
    /// <exception cref="InvalidOperationException">One or more columns in <paramref name="region"/> are not loaded.</exception>
    [TimeDomain(TimeDomain.None)]
    public FindResult Find(string codePattern, WorldgenArea region, int maxPositions = int.MaxValue)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(codePattern);
        ArgumentOutOfRangeException.ThrowIfNegative(maxPositions);

        return _host.RunOnGameThread(() => FindOnGameThread(codePattern, region, maxPositions));
    }

    /// <summary>
    /// Computes a deterministic hash of the chunk column at <c>(chunkX, chunkZ)</c>, including
    /// per-subchunk hashes for every 32-block Y slice.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The column leaves the world or <paramref name="layers"/> is zero.</exception>
    /// <exception cref="InvalidOperationException">The column is not loaded.</exception>
    [TimeDomain(TimeDomain.None)]
    public WorldgenColumnHash Hash(int chunkX, int chunkZ, WorldgenHashLayers layers = WorldgenHashLayers.Blocks) =>
        _host.RunOnGameThread(() =>
        {
            ValidateAreaBounds(_host.Api, new WorldgenArea(chunkX, chunkZ, chunkX, chunkZ), checkColumnCap: false);
            return WorldgenHasher.HashColumn(_host.Server, _host.Api, chunkX, chunkZ, layers);
        });

    /// <summary>
    /// Computes deterministic per-column and per-subchunk hashes for every column in <paramref name="area"/>.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="area"/> leaves the world or <paramref name="layers"/> is zero.</exception>
    /// <exception cref="InvalidOperationException">One or more columns in <paramref name="area"/> are not loaded.</exception>
    [TimeDomain(TimeDomain.None)]
    public WorldgenAreaHash Hash(WorldgenArea area, WorldgenHashLayers layers = WorldgenHashLayers.Blocks) =>
        _host.RunOnGameThread(() =>
        {
            ValidateAreaBounds(_host.Api, area, checkColumnCap: false);
            return WorldgenHasher.HashArea(_host.Server, _host.Api, area, layers);
        });

    internal void ReleaseOnDispose()
    {
        PassTrace? trace;
        lock (_traceLock)
        {
            trace = _activeTrace;
            _activeTrace = null;
        }

        trace?.Dispose();
    }

    private void OnTraceDisposed(PassTrace trace)
    {
        lock (_traceLock)
        {
            if (ReferenceEquals(_activeTrace, trace)) _activeTrace = null;
        }
    }

    private bool AreAllColumnsLoaded(WorldgenArea area)
    {
        ServerMain server = _host.Server;
        foreach ((int cx, int cz) in area.EnumerateColumns())
        {
            if (!server.IsChunkColumnFullyLoaded(cx, cz)) return false;
        }

        return true;
    }

    private FindResult FindOnGameThread(string codePattern, WorldgenArea region, int maxPositions)
    {
        ServerMain server = _host.Server;
        ICoreServerAPI api = _host.Api;
        ValidateAreaBounds(api, region, checkColumnCap: false);

        IList<Block> blocks = api.World.Blocks;
        string?[] matchingCodes = new string?[blocks.Count];
        bool anyMatch = false;
        for (int i = 0; i < blocks.Count; i++)
        {
            Block? block = blocks[i];
            if (block?.Code is not { } code) continue;
            string full = code.ToString();
            if (WildcardMatcher.MatchesBlockCode(codePattern, full))
            {
                matchingCodes[i] = full;
                anyMatch = true;
            }
        }

        const int chunkSize = GlobalConstants.ChunkSize;
        int chunkYCount = api.WorldManager.MapSizeY / chunkSize;
        List<BlockPos> positions = [];
        Dictionary<string, int> countsByCode = new(StringComparer.Ordinal);
        int totalCount = 0;

        foreach ((int cx, int cz) in region.EnumerateColumns())
        {
            if (!server.IsChunkColumnFullyLoaded(cx, cz))
            {
                throw new InvalidOperationException(
                    $"Chunk column ({cx},{cz}) is not loaded; generate or load it before searching.");
            }

            if (!anyMatch) continue;

            int baseX = cx * chunkSize;
            int baseZ = cz * chunkSize;
            for (int cy = 0; cy < chunkYCount; cy++)
            {
                IServerChunk? chunk = api.WorldManager.GetChunk(cx, cy, cz);
                if (chunk == null) continue;

                chunk.Unpack_ReadOnly();
                IChunkBlocks data = chunk.Data;
                int baseY = cy * chunkSize;

                for (int ly = 0; ly < chunkSize; ly++)
                {
                    int yOffset = ly * chunkSize * chunkSize;
                    for (int lz = 0; lz < chunkSize; lz++)
                    {
                        int zOffset = yOffset + lz * chunkSize;
                        for (int lx = 0; lx < chunkSize; lx++)
                        {
                            int index3d = zOffset + lx;
                            int solidId = data.GetBlockId(index3d, BlockLayersAccess.Solid);
                            string? solidCode = (uint)solidId < (uint)matchingCodes.Length ? matchingCodes[solidId] : null;
                            if (solidCode != null)
                            {
                                totalCount++;
                                countsByCode[solidCode] = countsByCode.TryGetValue(solidCode, out int c) ? c + 1 : 1;
                                if (positions.Count < maxPositions)
                                {
                                    positions.Add(new BlockPos(baseX + lx, baseY + ly, baseZ + lz, 0));
                                }
                            }

                            int fluidId = data.GetFluid(index3d);
                            if (fluidId != 0 && fluidId != solidId)
                            {
                                string? fluidCode = (uint)fluidId < (uint)matchingCodes.Length ? matchingCodes[fluidId] : null;
                                if (fluidCode != null)
                                {
                                    totalCount++;
                                    countsByCode[fluidCode] = countsByCode.TryGetValue(fluidCode, out int c) ? c + 1 : 1;
                                    if (positions.Count < maxPositions)
                                    {
                                        positions.Add(new BlockPos(baseX + lx, baseY + ly, baseZ + lz, 0));
                                    }
                                }
                            }
                        }
                    }
                }
            }
        }

        return new FindResult(codePattern, region, totalCount, positions, countsByCode);
    }

    private static void ValidateAreaBounds(ICoreServerAPI api, WorldgenArea area, bool checkColumnCap)
    {
        int sizeX = api.WorldManager.MapSizeX / GlobalConstants.ChunkSize;
        int sizeZ = api.WorldManager.MapSizeZ / GlobalConstants.ChunkSize;
        if (area.MinX < 0 || area.MinZ < 0 || area.MaxX >= sizeX || area.MaxZ >= sizeZ)
        {
            throw new ArgumentOutOfRangeException(nameof(area),
                $"The area {area} leaves the {sizeX} by {sizeZ} chunk world.");
        }

        if (checkColumnCap && area.ColumnCount > MaxColumnsPerRequest)
        {
            throw new ArgumentOutOfRangeException(nameof(area),
                $"The area covers {area.ColumnCount} chunk columns; generate at most {MaxColumnsPerRequest} at a time.");
        }
    }

    private static void EnsureNoPlayerInArea(ServerMain server, WorldgenArea area)
    {
        foreach (ConnectedClient client in server.Clients.Values)
        {
            if (client.Position is not { } pos) continue;
            int cx = (int)Math.Floor(pos.X / GlobalConstants.ChunkSize);
            int cz = (int)Math.Floor(pos.Z / GlobalConstants.ChunkSize);
            if (area.ContainsColumn(cx, cz))
            {
                throw new InvalidOperationException(
                    $"A player stands in chunk column ({cx},{cz}); regenerating it would leave the player without its chunk.");
            }
        }
    }

    /// <summary>
    /// Invokes the target block's worldgen placement hook with a position-seeded random.
    /// The call runs on the server game thread; use <see cref="MeasureAsync"/> to exercise the full
    /// chunk-generation queue.
    /// </summary>
    /// <param name="blockCode">The registered block whose hook to call.</param>
    /// <param name="pos">The candidate position.</param>
    /// <param name="onBlockFace">The face the placement attaches to.</param>
    /// <param name="seed">The deterministic random seed.</param>
    /// <param name="attributes">Optional worldgen attributes.</param>
    /// <returns>Whether the block placed itself.</returns>
    /// <exception cref="ArgumentException"><paramref name="blockCode"/> is blank or not registered.</exception>
    /// <exception cref="ArgumentNullException"><paramref name="pos"/> or <paramref name="onBlockFace"/> is null.</exception>
    [TimeDomain(TimeDomain.Ticks | TimeDomain.Random | TimeDomain.Background)]
    public bool TryPlaceBlockForWorldGen(
        string blockCode,
        BlockPos pos,
        BlockFacing onBlockFace,
        long seed = 0,
        BlockPatchAttributes? attributes = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(blockCode);
        ArgumentNullException.ThrowIfNull(pos);
        ArgumentNullException.ThrowIfNull(onBlockFace);

        return _host.RunOnGameThread(() =>
        {
            Block block = _host.Api.World.GetBlock(new AssetLocation(blockCode))
                ?? throw new ArgumentException($"The world has no block '{blockCode}'.", nameof(blockCode));
            BlockPos position = pos.Copy();
            LCGRandom random = new(seed);
            random.InitPositionSeed(position.X, position.Y, position.Z);
            return block.TryPlaceBlockForWorldGen(
                _host.Api.World.BlockAccessor,
                position,
                onBlockFace,
                random,
                attributes);
        });
    }

    /// <summary>
    /// Invokes the target block's underwater worldgen placement hook with a position-seeded random.
    /// The call runs on the server game thread; use <see cref="MeasureAsync"/> to exercise the full
    /// chunk-generation queue.
    /// </summary>
    /// <param name="blockCode">The registered block whose hook to call.</param>
    /// <param name="pos">The candidate position.</param>
    /// <param name="onBlockFace">The face the placement attaches to.</param>
    /// <param name="minWaterDepth">The least water depth accepted by the placement.</param>
    /// <param name="maxWaterDepth">The greatest water depth accepted by the placement.</param>
    /// <param name="seed">The deterministic random seed.</param>
    /// <param name="attributes">Optional worldgen attributes.</param>
    /// <returns>Whether the block placed itself.</returns>
    /// <exception cref="ArgumentException"><paramref name="blockCode"/> is blank or not registered.</exception>
    /// <exception cref="ArgumentNullException"><paramref name="pos"/> or <paramref name="onBlockFace"/> is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">A depth is negative, or the maximum is less than the minimum.</exception>
    [TimeDomain(TimeDomain.Ticks | TimeDomain.Random | TimeDomain.Background)]
    public bool TryPlaceBlockForWorldGenUnderwater(
        string blockCode,
        BlockPos pos,
        BlockFacing onBlockFace,
        int minWaterDepth,
        int maxWaterDepth,
        long seed = 0,
        BlockPatchAttributes? attributes = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(blockCode);
        ArgumentNullException.ThrowIfNull(pos);
        ArgumentNullException.ThrowIfNull(onBlockFace);
        ArgumentOutOfRangeException.ThrowIfNegative(minWaterDepth);
        ArgumentOutOfRangeException.ThrowIfNegative(maxWaterDepth);
        if (maxWaterDepth < minWaterDepth)
        {
            throw new ArgumentOutOfRangeException(nameof(maxWaterDepth), maxWaterDepth,
                "Maximum water depth must be greater than or equal to minimum water depth.");
        }

        return _host.RunOnGameThread(() =>
        {
            Block block = _host.Api.World.GetBlock(new AssetLocation(blockCode))
                ?? throw new ArgumentException($"The world has no block '{blockCode}'.", nameof(blockCode));
            BlockPos position = pos.Copy();
            LCGRandom random = new(seed);
            random.InitPositionSeed(position.X, position.Y, position.Z);
            return block.TryPlaceBlockForWorldGenUnderwater(
                _host.Api.World.BlockAccessor,
                position,
                onBlockFace,
                random,
                minWaterDepth,
                maxWaterDepth,
                attributes);
        });
    }

    /// <summary>Generates the chunk area and returns the profile.</summary>
    /// <param name="chunkX1">The first chunk X, inclusive.</param>
    /// <param name="chunkZ1">The first chunk Z, inclusive.</param>
    /// <param name="chunkX2">The last chunk X, inclusive.</param>
    /// <param name="chunkZ2">The last chunk Z, inclusive.</param>
    /// <param name="maxTicks">How many server ticks to run while waiting for the area; at least one.</param>
    /// <param name="ct">Cancels the wait between ticks.</param>
    /// <exception cref="ArgumentOutOfRangeException">The area leaves the world, covers more than 64 columns, or <paramref name="maxTicks"/> is not positive.</exception>
    /// <exception cref="InvalidOperationException">The area is already loaded, or another worldgen measurement is open.</exception>
    /// <exception cref="TimeoutException">The area did not finish generating within <paramref name="maxTicks"/>.</exception>
    [TimeDomain(TimeDomain.Ticks | TimeDomain.Random | TimeDomain.Background | TimeDomain.WallClockMeasurement, "Returns Stopwatch-based timings for world-generation work while driving server ticks.")]
    public async Task<WorldgenProfile> MeasureAsync(int chunkX1, int chunkZ1, int chunkX2, int chunkZ2,
        int maxTicks = DefaultMaxTicks, CancellationToken ct = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxTicks);
        ct.ThrowIfCancellationRequested();

        WorldgenMeter meter = _host.RunOnGameThread(() => WorldgenMeter.Open(_host, chunkX1, chunkZ1, chunkX2, chunkZ2));
        try
        {
            bool finished = await _host.TryTickUntilAsync(() => meter.Completed, maxTicks, ct).ConfigureAwait(false);
            if (!finished)
            {
                throw new TimeoutException(
                    $"Worldgen for chunks ({chunkX1},{chunkZ1}) to ({chunkX2},{chunkZ2}) did not finish in {maxTicks} ticks.");
            }

            return _host.RunOnGameThread(meter.Close);
        }
        catch
        {
            _host.RunOnGameThread(meter.Abort);
            throw;
        }
    }

    /// <summary>Generates the chunk area on the calling thread and returns the profile.</summary>
    /// <param name="chunkX1">The first chunk X, inclusive.</param>
    /// <param name="chunkZ1">The first chunk Z, inclusive.</param>
    /// <param name="chunkX2">The last chunk X, inclusive.</param>
    /// <param name="chunkZ2">The last chunk Z, inclusive.</param>
    /// <param name="maxTicks">How many server ticks to run while waiting for the area; at least one.</param>
    /// <exception cref="ArgumentOutOfRangeException">The area leaves the world, covers more than 64 columns, or <paramref name="maxTicks"/> is not positive.</exception>
    /// <exception cref="InvalidOperationException">The area is already loaded, or another worldgen measurement is open.</exception>
    /// <exception cref="TimeoutException">The area did not finish generating within <paramref name="maxTicks"/>.</exception>
    [TimeDomain(TimeDomain.Ticks | TimeDomain.Random | TimeDomain.Background | TimeDomain.WallClockMeasurement, "Returns Stopwatch-based timings for world-generation work while driving server ticks.")]
    public WorldgenProfile Measure(int chunkX1, int chunkZ1, int chunkX2, int chunkZ2,
        int maxTicks = DefaultMaxTicks)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxTicks);

        WorldgenMeter meter = _host.RunOnGameThread(() => WorldgenMeter.Open(_host, chunkX1, chunkZ1, chunkX2, chunkZ2));
        try
        {
            for (int i = 0; i < maxTicks && !meter.Completed; i++) _host.Tick();
            if (!meter.Completed)
            {
                throw new TimeoutException(
                    $"Worldgen for chunks ({chunkX1},{chunkZ1}) to ({chunkX2},{chunkZ2}) did not finish in {maxTicks} ticks.");
            }

            return _host.RunOnGameThread(meter.Close);
        }
        catch
        {
            _host.RunOnGameThread(meter.Abort);
            throw;
        }
    }
}
