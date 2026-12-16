using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;

namespace Zaldaryon.Pharos.Server;

/// <summary>Inspects a beehive kiln's multiblock structure and advances its native heating cycle.</summary>
public sealed class BeehiveKilnFacade
{
    private readonly EmbeddedServerHost _host;
    private readonly BlockPos _pos;

    internal BeehiveKilnFacade(EmbeddedServerHost host, BlockPos pos)
    {
        _host = host;
        _pos = pos.Copy();
    }

    /// <summary>The kiln's horizontal orientation: north, west, south or east.</summary>
    public string Orientation => _host.RunOnGameThread(() =>
        ((BlockFacing)GameMembers.Get(Block(), "Orientation")!).Code);

    /// <summary>The live block walk and the positions whose blocks are missing or incorrect.</summary>
    public StructureCheck Structure => _host.Multiblocks.Check(
        _host.RunOnGameThread(() => (MultiblockStructure)GameMembers.Get(Block(), "structure")!),
        _pos,
        Orientation);

    /// <summary>The native number of game hours of heat the kiln has received.</summary>
    public double TotalHoursHeatReceived => _host.RunOnGameThread(() =>
        (double)GameMembers.Get(Block(), "TotalHoursHeatReceived")!);

    /// <summary>
    /// Advances game time in hourly slices and runs the door's native three-second listener after each slice.
    /// The door, structure and nine fuel piles determine how much heat the game records.
    /// </summary>
    /// <param name="gameTime">The amount of game time to advance.</param>
    /// <param name="ct">Cancellation token, checked before every calendar and listener step.</param>
    /// <returns>The native total of heat hours received after the advance.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="gameTime"/> is zero or negative.</exception>
    /// <exception cref="InvalidOperationException">There is no initialized beehive kiln at this position.</exception>
    [TimeDomain(TimeDomain.Ticks | TimeDomain.Calendar)]
    public async Task<double> HeatAsync(TimeSpan gameTime, CancellationToken ct = default)
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(gameTime, TimeSpan.Zero);
        _ = _host.RunOnGameThread(Block);
        TimeSpan remaining = gameTime;
        while (remaining > TimeSpan.Zero)
        {
            ct.ThrowIfCancellationRequested();
            TimeSpan step = remaining > TimeSpan.FromHours(1) ? TimeSpan.FromHours(1) : remaining;
            _host.Calendar.Advance(step);
            await _host.TickListeners.FastForwardAsync(_pos, TimeSpan.FromSeconds(3), ct: ct).ConfigureAwait(false);
            remaining -= step;
        }

        return TotalHoursHeatReceived;
    }

    private BlockEntity Block() => _host.RunOnGameThread(() =>
    {
        BlockEntity? be = ((ICoreServerAPI)_host.Server.Api).World.BlockAccessor.GetBlockEntity(_pos);
        return be?.GetType().Name == "BlockEntityBeeHiveKiln"
            ? be
            : throw new InvalidOperationException($"There is no beehive kiln door at {_pos}.");
    });
}
