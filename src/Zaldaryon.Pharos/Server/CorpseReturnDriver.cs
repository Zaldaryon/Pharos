using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.MathTools;
using Zaldaryon.Pharos.XUnit;

namespace Zaldaryon.Pharos.Server;

/// <summary>Uses the game's corpse-return teleporter and observes its actual destination.</summary>
public sealed class CorpseReturnDriver
{
    private const string Teleporter = "Vintagestory.GameContent.BlockEntityCorpseReturnTeleporter";
    private readonly EmbeddedServerHost _host;

    internal CorpseReturnDriver(EmbeddedServerHost host) => _host = host;

    /// <summary>
    /// Fuels the device with the player's selected item if needed, then waits for the native
    /// collision and warmup to teleport the player to the recorded death position.
    /// </summary>
    /// <remarks>The caller must place a real corpse-return teleporter and stand on its pad.
    /// The player's last death must have occurred at a different location. For a headless player the driver delivers the native collision hook while its feet touch the pad. No destination is set
    /// by this driver, and no teleport is issued by it.</remarks>
    [TimeDomain(TimeDomain.Ticks | TimeDomain.Calendar | TimeDomain.Random | TimeDomain.Background)]
    public async Task<Vec3d> UseAsync(ServerTestPlayer player, BlockPos pos, int maxTicks = 600, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(pos);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxTicks);
        ct.ThrowIfCancellationRequested();
        BlockPos pad = pos.Copy();
        var setup = _host.RunOnGameThread(() =>
        {
            if (!ReferenceEquals(player.RequireBotHost(), _host) || !player.IsConnected || player.Entity is not { Alive: true } entity)
                throw new InvalidOperationException("Corpse return requires a living player joined to this server.");
            BlockEntity be = _host.Api.World.BlockAccessor.GetBlockEntity(pad)
                ?? throw new InvalidOperationException("There is no block entity at the corpse return pad.");
            if (be.GetType().FullName != Teleporter)
                throw new InvalidOperationException("The block is not a native corpse return teleporter.");
            Vec3d target = (GameMembers.Call(be, "GetTarget", entity) as Vec3d)?.Clone()
                ?? throw new InvalidOperationException("The game has not recorded a last death location for the player.");
            if (entity.Pos.XYZ.DistanceTo(target) < 1.5)
                throw new InvalidOperationException("The player must start away from the recorded death location.");
            if (entity.Pos.Dimension != pad.dimension || Math.Abs(entity.Pos.X - (pad.X + 0.5)) > 0.5
                || Math.Abs(entity.Pos.Z - (pad.Z + 0.5)) > 0.5 || Math.Abs(entity.Pos.Y - pad.Y) > 2)
                throw new InvalidOperationException("The player must stand on the teleporter pad.");
            return (Entity: entity, Device: be, Target: target, Fueled: Fueled(be));
        });

        using VirtualClock? clock = _host.VirtualClock is { IsActive: true } ? null : _host.UseVirtualClock();
        if (!setup.Fueled)
        {
            if (!_host.RunOnGameThread(() => player.Player!.InventoryManager.ActiveHotbarSlot.Itemstack?.ItemAttributes?.IsTrue("corpseReturnFuel") == true))
                throw new InvalidOperationException("Select a native corpse-return fuel item before using the device.");
            BotResult result = await player.Bot.UseBlockAsync(pad, ct: ct).ConfigureAwait(false);
            if (!result.Accepted || !_host.RunOnGameThread(() => Fueled(setup.Device)))
            {
                // A native teleporter can take fuel without keeping the hand in BlockInteract.
                if (!_host.RunOnGameThread(() => Fueled(setup.Device)))
                    throw new InvalidOperationException(result.Reason ?? "The teleporter refused its fuel.");
            }
        }

        bool Arrived() => _host.RunOnGameThread(() => !setup.Entity.Teleporting &&
            setup.Entity.Pos.XYZ.DistanceTo(setup.Target) <= 1.0 && !Fueled(setup.Device));
        for (int tick = 0; tick <= maxTicks; tick++)
        {
            ct.ThrowIfCancellationRequested();
            if (Arrived()) return _host.RunOnGameThread(() => setup.Entity.Pos.XYZ.Clone());
            if (tick == maxTicks) break;
            _host.RunOnGameThread(() =>
            {
                EntityPlayer entity = setup.Entity;
                var world = _host.Api.World;
                Block block = world.BlockAccessor.GetBlock(pad);
                if (entity.Teleporting || !Fueled(setup.Device) ||
                    !ReferenceEquals(world.BlockAccessor.GetBlockEntity(pad), setup.Device)) return;

                // Headless players do not run the client's collision physics. Deliver the
                // native top-contact hook only while their feet actually touch this pad.
                // The block's own timer, fuel check and destination still run on server ticks.
                if (entity.Pos.Dimension == pad.dimension &&
                    Math.Abs(entity.Pos.X - (pad.X + 0.5)) < 0.5 &&
                    Math.Abs(entity.Pos.Z - (pad.Z + 0.5)) < 0.5 &&
                    Math.Abs(entity.Pos.Y - (pad.Y + 0.125)) < 0.04)
                    block.OnEntityCollide(world, entity, pad, BlockFacing.UP, entity.Pos.Motion.Clone(), false);
            });
            _host.Tick();
        }
        Vec3d actual = _host.RunOnGameThread(() => setup.Entity.Pos.XYZ.Clone());
        throw new TimeoutException($"The native corpse return teleporter did not deliver the player from {actual} to {setup.Target} within {maxTicks} ticks.");
    }

    private static bool Fueled(BlockEntity be) => GameMembers.Get(be, "HasFuel") is true;
}
