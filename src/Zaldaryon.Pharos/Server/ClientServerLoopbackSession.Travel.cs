using Vintagestory.API.Server;
using Zaldaryon.Pharos.Assertions;

namespace Zaldaryon.Pharos.Server;

public sealed partial class ClientServerLoopbackSession
{
    /// <summary>Changes the connected engine player's dimension and waits for native client chunks.</summary>
    [TimeDomain(TimeDomain.Ticks | TimeDomain.Calendar | TimeDomain.Random | TimeDomain.Background)]
    public async Task ChangeDimensionAsync(int dimension, int maxFrames = 600, CancellationToken ct = default)
    {
        DimensionTravel.Validate(dimension);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxFrames);
        ct.ThrowIfCancellationRequested();
        var host = NativeServer ?? throw new InvalidOperationException("An embedded native server is required.");
        string uid = Client.RunOnClientThread(() => Client.Client.player?.PlayerUID)
            ?? throw new InvalidOperationException("The client has not joined.");
        var pos = host.RunOnGameThread(() =>
        {
            var player = host.Api.World.PlayerByUid(uid) as IServerPlayer ?? throw new InvalidOperationException("Server player is unavailable.");
            if (player.Entity.Pos.Dimension != dimension && host.Api.Network.GetChannel("timeswitch") == null)
                throw new InvalidOperationException("The engine client requires a world with the vanilla Timeswitch channel enabled.");
            var target = DimensionTravel.Prepare(host, player, dimension);
            DimensionTravel.Switch(host, player, target, requireClientChannel: true);
            return target;
        });
        if (!await TryStepUntilAsync(() => ClientServerAssert.SameDimension(this) &&
            Client.RunOnClientThread(() => Client.Client.World.BlockAccessor.GetChunkAtBlockPos(pos) != null),
            maxFrames, ct: ct).ConfigureAwait(false))
            throw new TimeoutException($"The native client did not enter dimension {dimension} and load its destination chunk.");
    }
}
