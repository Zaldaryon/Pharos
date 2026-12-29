using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Zaldaryon.Pharos.XUnit;

namespace Zaldaryon.Pharos.Server;

/// <summary>What the server knows about a player's opportunity to be revived.</summary>
/// <param name="IsAlive">Whether the player's entity is alive.</param>
/// <param name="IsDowned">Whether another player can still revive the dead player.</param>
/// <param name="RemainingGameHours">The remaining revival window in in-game hours, or zero outside it.</param>
public sealed record DownedState(bool IsAlive, bool IsDowned, double RemainingGameHours);

/// <summary>Inspects survival encounters using the game's own entity and interaction state.</summary>
public sealed partial class EncounterDriver
{
    private readonly EmbeddedServerHost _host;

    internal EncounterDriver(EmbeddedServerHost host) => _host = host;

    /// <summary>
    /// Reads the player's native revival window without ticking or changing the player.
    /// A dead player whose revival window has expired is not downed.
    /// </summary>
    /// <param name="player">A player joined to this embedded server.</param>
    [TimeDomain(TimeDomain.Calendar)]
    public DownedState Downed(ServerTestPlayer player)
    {
        ArgumentNullException.ThrowIfNull(player);
        return _host.RunOnGameThread(() =>
        {
            EntityPlayer entity = RequirePlayer(player);
            double hoursLeft = !entity.Alive && entity.GetBehavior("playerrevivable") is not null
                ? Math.Max(0, entity.RevivableIngameHoursLeft())
                : 0;
            return new DownedState(entity.Alive, hoursLeft > 0, hoursLeft);
        });
    }

    private EntityPlayer RequirePlayer(ServerTestPlayer player)
    {
        if (!ReferenceEquals(player.RequireBotHost(), _host) || !player.IsConnected || player.Entity is not { } entity)
            throw new InvalidOperationException("Encounter operations require a player joined to this embedded server.");

        return entity;
    }
}
