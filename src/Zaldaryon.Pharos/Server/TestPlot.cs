using System;
using System.Threading;
using System.Threading.Tasks;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Zaldaryon.Pharos.World;

namespace Zaldaryon.Pharos.Server;

/// <summary>A bounded spatial lease in an <see cref="EmbeddedServerHost"/> world.</summary>
/// <remarks>
/// Plots own exclusive, chunk-aligned columns. Disposing a plot restores those columns, including
/// blocks, fluids, block entities and entities, to the state captured when it was allocated.
/// </remarks>
public sealed class TestPlot : IDisposable, IAsyncDisposable
{
    private readonly SemaphoreSlim _operationGate = new(1, 1);
    private readonly TestPlotGrid _grid;
    private readonly EmbeddedServerHost _host;
    private readonly TestPlotSlot _slot;
    private readonly BlockPos _origin;
    private readonly int _worldHeight;
    private readonly WorldSnapshot _baseline;
    private bool _disposed;

    internal TestPlot(TestPlotGrid grid, EmbeddedServerHost host, TestPlotSlot slot, BlockPos origin, int width, int length, int worldHeight, WorldSnapshot baseline)
    {
        _grid = grid;
        _host = host;
        _slot = slot;
        _origin = origin;
        Width = width;
        Length = length;
        _worldHeight = worldHeight;
        _baseline = baseline;
    }

    /// <summary>The plot's world origin. Mutating the returned position does not change the plot.</summary>
    public BlockPos Origin => _origin.Copy();

    /// <summary>The plot's width in blocks.</summary>
    public int Width { get; }

    /// <summary>The plot's length in blocks.</summary>
    public int Length { get; }

    /// <summary>Gets a block using coordinates relative to <see cref="Origin"/>.</summary>
    public Block BlockAt(int x, int y, int z)
    {
        _operationGate.Wait();
        try
        {
            BlockPos pos = PositionAt(x, y, z);
            return _host.RunOnGameThread(() => _host.Api.World.BlockAccessor.GetBlock(pos));
        }
        finally
        {
            _operationGate.Release();
        }
    }

    /// <summary>Sets a block inside the plot using coordinates relative to <see cref="Origin"/>.</summary>
    public void SetBlock(int x, int y, int z, string blockCode)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(blockCode);
        _operationGate.Wait();
        try
        {
            BlockPos pos = PositionAt(x, y, z);
            _host.RunOnGameThread(() => _host.SetBlock(pos, blockCode));
        }
        finally { _operationGate.Release(); }
    }

    /// <summary>Sets a block inside the plot using coordinates relative to <see cref="Origin"/>.</summary>
    public void SetBlock(int x, int y, int z, int blockId)
    {
        _operationGate.Wait();
        try { _host.SetBlock(PositionAt(x, y, z), blockId); }
        finally { _operationGate.Release(); }
    }

    /// <summary>
    /// Places a WorldEdit schematic at an offset from the plot origin. The complete rotated
    /// schematic bounds must fit inside the plot before any blocks are changed.
    /// </summary>
    /// <param name="path">The schematic, relative to the working folder or test assembly's folder.</param>
    /// <param name="offset">The placement anchor relative to <see cref="Origin"/>; <see cref="SchematicOptions.Origin"/> determines its position in the schematic.</param>
    /// <param name="options">How the schematic is placed.</param>
    /// <param name="ct">Cancels waiting for the schematic's chunks to load.</param>
    /// <exception cref="ArgumentOutOfRangeException">The schematic would extend outside this plot.</exception>
    public async Task<SchematicPlacement> PlaceSchematicAsync(string path, BlockPos offset, SchematicOptions? options = null, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(offset);
        await _operationGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            BlockPos origin = PositionAt(offset.X, offset.Y, offset.Z);
            return await _host.PlaceSchematicWithinAsync(path, origin, options, Contains, ct).ConfigureAwait(false);
        }
        finally
        {
            _operationGate.Release();
        }
    }

    /// <summary>Restores the plot's chunk columns to the state captured when it was allocated.</summary>
    /// <returns>The number of changed chunks that were restored.</returns>
    /// <exception cref="InvalidOperationException">The server is stopped.</exception>
    public int Reset()
    {
        _operationGate.Wait();
        try
        {
            ThrowIfDisposed();
            if (!_host.IsRunning) throw new InvalidOperationException("Cannot reset a plot after its server has stopped.");
            return _host.RestoreChunkSnapshot(_baseline);
        }
        finally { _operationGate.Release(); }
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        _operationGate.Wait();
        try
        {
            if (_disposed) return;
            if (_host.IsRunning) _host.RestoreChunkSnapshot(_baseline);
            _disposed = true;
        }
        finally { _operationGate.Release(); }

        _grid.Release(this, _slot);
    }

    /// <inheritdoc/>
    public ValueTask DisposeAsync()
    {
        Dispose();
        return ValueTask.CompletedTask;
    }

    private BlockPos PositionAt(int x, int y, int z)
    {
        ThrowIfDisposed();
        if ((uint)x >= (uint)Width) throw new ArgumentOutOfRangeException(nameof(x), x, $"A plot X coordinate must be in [0, {Width}).");
        if ((uint)z >= (uint)Length) throw new ArgumentOutOfRangeException(nameof(z), z, $"A plot Z coordinate must be in [0, {Length}).");

        int worldY = checked(_origin.Y + y);
        if ((uint)worldY >= (uint)_worldHeight)
            throw new ArgumentOutOfRangeException(nameof(y), y, $"The plot Y coordinate resolves to {worldY}, outside the world height [0, {_worldHeight}).");

        return new BlockPos(checked(_origin.X + x), worldY, checked(_origin.Z + z));
    }

    private bool Contains(BlockPos start, BlockPos end) =>
        start.X >= _origin.X && end.X < _origin.X + Width &&
        start.Z >= _origin.Z && end.Z < _origin.Z + Length &&
        start.Y >= 0 && end.Y < _worldHeight;

    private void ThrowIfDisposed() => ObjectDisposedException.ThrowIf(_disposed, this);
}
