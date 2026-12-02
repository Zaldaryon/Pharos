using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.Server;
using Zaldaryon.Pharos.Timing;
using Zaldaryon.Pharos.World;

namespace Zaldaryon.Pharos.Server;

/// <summary>Allocates isolated, reusable structure-test plots in one embedded server world.</summary>
public sealed class TestPlotGrid
{
    internal const int Padding = 2;

    private readonly EmbeddedServerHost _host;
    private readonly SemaphoreSlim _allocationGate = new(1, 1);
    private readonly object _sync = new();
    private readonly HashSet<TestPlotSlot> _reservations = [];
    private readonly HashSet<TestPlot> _plots = [];

    internal TestPlotGrid(EmbeddedServerHost host) => _host = host;

    /// <summary>
    /// Reserves a fresh plot in this host's world. The plot keeps exclusive ownership of its
    /// chunk columns until it is disposed, then restores those columns to their captured state.
    /// </summary>
    /// <param name="width">The plot's width in blocks.</param>
    /// <param name="length">The plot's length in blocks.</param>
    /// <param name="ct">Cancels waiting for the plot's chunks to load.</param>
    /// <exception cref="ArgumentOutOfRangeException">A dimension is non-positive, too large for the world, or would exceed the chunk-load limit.</exception>
    /// <exception cref="InvalidOperationException">The server is stopped, no free plot fits around the current players, or a connected player enters the selected plot while its chunks load. Retry if a player moves into it.</exception>
    /// <exception cref="TimeoutException">The plot's chunks did not load in time.</exception>
    public async Task<TestPlot> AllocateAsync(int width, int length, CancellationToken ct = default)
    {
        if (width <= 0) throw new ArgumentOutOfRangeException(nameof(width), width, "A plot width must be positive.");
        if (length <= 0) throw new ArgumentOutOfRangeException(nameof(length), length, "A plot length must be positive.");
        if (!_host.IsRunning) throw new InvalidOperationException("Cannot allocate a plot in a stopped server.");

        await _allocationGate.WaitAsync(ct).ConfigureAwait(false);
        TestPlotSlot? reserved = null;
        try
        {
            WorldState state = _host.RunOnGameThread(ReadWorldState);
            TestPlotSlot slot;
            lock (_sync)
            {
                slot = FindFreeSlot(state.MapSizeX, state.MapSizeZ, width, length, _reservations, state.OccupiedColumns)
                    ?? throw new InvalidOperationException(
                        $"No free {width}x{length} test plot fits in the {state.MapSizeX}x{state.MapSizeZ} world without overlapping another plot or a connected player.");
                _reservations.Add(slot);
                reserved = slot;
            }

            BlockPos min = new(slot.X, 0, slot.Z);
            BlockPos max = new(slot.X + slot.Width - 1, state.MapSizeY - 1, slot.Z + slot.Length - 1);
            IReadOnlyList<ChunkPos> chunks = await _host.EnsureChunksLoadedAsync(min, max, ct: ct).ConfigureAwait(false);
            WorldSnapshot baseline = _host.TakeChunkSnapshot(chunks, () =>
            {
                WorldState current = ReadWorldState();
                if (OverlapsOccupiedColumn(slot, current.OccupiedColumns, GlobalConstants.ChunkSize))
                {
                    throw new InvalidOperationException("A connected player entered the selected test plot while its chunks were loading. Retry the allocation.");
                }
            });
            BlockPos origin = new(slot.X + Padding, state.Spawn.Y, slot.Z + Padding);
            TestPlot plot = new(this, _host, slot, origin, width, length, state.MapSizeY, baseline);
            lock (_sync) _plots.Add(plot);
            return plot;
        }
        catch
        {
            if (reserved is { } slot)
            {
                lock (_sync) _reservations.Remove(slot);
            }

            throw;
        }
        finally
        {
            _allocationGate.Release();
        }
    }

    internal async Task ResetOutstandingAsync(CancellationToken ct)
    {
        await _allocationGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            TestPlot[] plots;
            lock (_sync) plots = [.. _plots];

            List<Exception>? failures = null;
            foreach (TestPlot plot in plots)
            {
                try
                {
                    plot.Dispose();
                }
                catch (Exception ex)
                {
                    (failures ??= []).Add(ex);
                }
            }

            if (failures is { Count: 1 }) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failures[0]).Throw();
            if (failures is { Count: > 1 }) throw new AggregateException("Some active test plots could not be restored.", failures);
        }
        finally
        {
            _allocationGate.Release();
        }
    }

    internal void Release(TestPlot plot, TestPlotSlot slot)
    {
        lock (_sync)
        {
            _plots.Remove(plot);
            _reservations.Remove(slot);
        }
    }

    internal static TestPlotSlot? FindFreeSlot(
        int mapSizeX,
        int mapSizeZ,
        int width,
        int length,
        IReadOnlyCollection<TestPlotSlot> reserved,
        IReadOnlySet<(int X, int Z)> occupiedColumns)
    {
        const int chunkSize = GlobalConstants.ChunkSize;
        if (width <= 0) throw new ArgumentOutOfRangeException(nameof(width));
        if (length <= 0) throw new ArgumentOutOfRangeException(nameof(length));
        if (width > mapSizeX - Padding * 2) throw new ArgumentOutOfRangeException(nameof(width), "The plot and its padding exceed the world width.");
        if (length > mapSizeZ - Padding * 2) throw new ArgumentOutOfRangeException(nameof(length), "The plot and its padding exceed the world length.");

        int slotWidth = AlignToChunk(width + Padding * 2, chunkSize);
        int slotLength = AlignToChunk(length + Padding * 2, chunkSize);
        long chunkColumns = (long)(slotWidth / chunkSize) * (slotLength / chunkSize);
        if (chunkColumns > ChunkRegion.MaxColumns)
        {
            throw new ArgumentOutOfRangeException(nameof(width), $"A plot needs {chunkColumns} chunk columns; at most {ChunkRegion.MaxColumns} can be loaded.");
        }

        for (int z = 0; z <= mapSizeZ - slotLength; z += chunkSize)
        {
            for (int x = 0; x <= mapSizeX - slotWidth; x += chunkSize)
            {
                TestPlotSlot candidate = new(x, z, slotWidth, slotLength);
                if (reserved.Any(candidate.Intersects)) continue;
                if (OverlapsOccupiedColumn(candidate, occupiedColumns, chunkSize)) continue;
                return candidate;
            }
        }

        return null;
    }

    private WorldState ReadWorldState()
    {
        if (!_host.IsRunning) throw new InvalidOperationException("Cannot allocate a plot in a stopped server.");

        int mapSizeX = _host.Server.WorldMap.MapSizeX;
        int mapSizeY = _host.Server.WorldMap.MapSizeY;
        int mapSizeZ = _host.Server.WorldMap.MapSizeZ;
        BlockPos spawn = _host.Server.DefaultSpawnPosition.AsBlockPos.Copy();
        HashSet<(int X, int Z)> occupied = [(spawn.X / GlobalConstants.ChunkSize, spawn.Z / GlobalConstants.ChunkSize)];
        foreach (ConnectedClient client in _host.Server.Clients.Values)
        {
            if (client.Position is not { } position) continue;
            int x = (int)Math.Floor(position.X / GlobalConstants.ChunkSize);
            int z = (int)Math.Floor(position.Z / GlobalConstants.ChunkSize);
            occupied.Add((x, z));
        }

        return new WorldState(mapSizeX, mapSizeY, mapSizeZ, spawn, occupied);
    }

    private static bool OverlapsOccupiedColumn(TestPlotSlot slot, IReadOnlySet<(int X, int Z)> occupiedColumns, int chunkSize)
    {
        int minChunkX = slot.X / chunkSize;
        int maxChunkX = (slot.X + slot.Width - 1) / chunkSize;
        int minChunkZ = slot.Z / chunkSize;
        int maxChunkZ = (slot.Z + slot.Length - 1) / chunkSize;
        for (int chunkZ = minChunkZ; chunkZ <= maxChunkZ; chunkZ++)
        for (int chunkX = minChunkX; chunkX <= maxChunkX; chunkX++)
        {
            if (occupiedColumns.Contains((chunkX, chunkZ))) return true;
        }

        return false;
    }

    private static int AlignToChunk(int size, int chunkSize) => checked((size + chunkSize - 1) / chunkSize * chunkSize);

    private sealed record WorldState(int MapSizeX, int MapSizeY, int MapSizeZ, BlockPos Spawn, IReadOnlySet<(int X, int Z)> OccupiedColumns);
}

internal readonly record struct TestPlotSlot(int X, int Z, int Width, int Length)
{
    public bool Intersects(TestPlotSlot other) =>
        X < other.X + other.Width && X + Width > other.X &&
        Z < other.Z + other.Length && Z + Length > other.Z;
}
