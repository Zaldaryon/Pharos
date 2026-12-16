using Vintagestory.API.MathTools;

namespace Zaldaryon.Pharos.Server;

/// <summary>Builds and runs pottery kilns, beehive kilns and charcoal pits.</summary>
public sealed class FiringDriver
{
    private readonly EmbeddedServerHost _host;

    internal FiringDriver(EmbeddedServerHost host) => _host = host;

    /// <summary>Inspects and operates the pit kiln at a position.</summary>
    /// <param name="pos">The pit kiln or ground-storage position.</param>
    [TimeDomain(TimeDomain.None)]
    public PitKilnFacade PitKiln(BlockPos pos)
    {
        ArgumentNullException.ThrowIfNull(pos);
        return new PitKilnFacade(_host, pos);
    }

    /// <summary>Checks and heats the beehive kiln at a position.</summary>
    /// <param name="pos">The beehive kiln's door position.</param>
    [TimeDomain(TimeDomain.None)]
    public BeehiveKilnFacade BeehiveKiln(BlockPos pos)
    {
        ArgumentNullException.ThrowIfNull(pos);
        return new BeehiveKilnFacade(_host, pos);
    }

    /// <summary>Inspects and operates the charcoal pit at a position.</summary>
    /// <param name="pos">The charcoal pit's control position.</param>
    [TimeDomain(TimeDomain.None)]
    public CharcoalPitFacade CharcoalPit(BlockPos pos)
    {
        ArgumentNullException.ThrowIfNull(pos);
        return new CharcoalPitFacade(_host, pos);
    }
}
