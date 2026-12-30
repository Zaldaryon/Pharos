using Vintagestory.API.MathTools;
using Zaldaryon.Pharos.Server;

namespace Zaldaryon.Pharos.XUnit;

public sealed partial class HeadlessPlayerBot
{
    /// <summary>Walks onto the native pad and waits for the game to deliver the player to its destination.</summary>
    /// <remarks>The straight path must be clear. Headless movement packets lack client collision physics;
    /// only while the player's feet touch the pad is the native block collision hook delivered.</remarks>
    [TimeDomain(TimeDomain.Ticks | TimeDomain.Calendar | TimeDomain.Random | TimeDomain.Background)]
    public async Task<BotResult> WalkIntoAsync(BlockPos position, int maxTicks = 200, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(position);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxTicks);
        ct.ThrowIfCancellationRequested();
        var host = _owner.RequireBotHost();
        BlockPos pos = position.Copy();
        var (pad, target) = host.Teleport.GetContact(_owner, pos);
        using VirtualClock? clock = host.VirtualClock is { IsActive: true } ? null : host.UseVirtualClock();
        long start = host.TickCount;
        BotResult walked = await WalkCoreAsync(pad, maxTicks, 3, 0.02, ct).ConfigureAwait(false);
        if (!walked.Accepted) return walked;
        while (host.TickCount - start <= maxTicks)
        {
            ct.ThrowIfCancellationRequested();
            if (host.Teleport.ContactOrArrived(_owner, pos, pad, target)) return new(true);
            if (host.TickCount - start == maxTicks) break;
            host.Tick();
        }
        return new(false, null, $"The native travel pad did not deliver the player to {target} in {maxTicks} ticks.");
    }
}
