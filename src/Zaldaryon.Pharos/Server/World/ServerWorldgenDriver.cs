using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

namespace Zaldaryon.Pharos.Server;

/// <summary>
/// Generates a fresh chunk area and reports what each world generator cost. See
/// <see cref="EmbeddedServerHost.Worldgen"/>.
/// </summary>
/// <remarks>
/// The measurement runs the server's own chunk queue, so the game decides how many passes run and
/// which neighbouring columns it needs. The area stays loaded afterwards, like any chunk a player
/// visits; measure an area the world has not generated, or the measurement refuses to start.
/// </remarks>
public sealed class ServerWorldgenDriver
{
    private const int DefaultMaxTicks = 4000;

    private readonly EmbeddedServerHost _host;

    internal ServerWorldgenDriver(EmbeddedServerHost host) => _host = host;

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
