using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Zaldaryon.Pharos.XUnit;

namespace Zaldaryon.Pharos.Server;

public sealed partial class EncounterDriver
{
    /// <summary>Revives a downed player through the helper's real held healing-item interaction.</summary>
    /// <remarks>
    /// The helper must be alive, stationary, in reach and holding an item that can revive.
    /// The game decides whether the item succeeds and consumes it; the driver does not set health.
    /// </remarks>
    [TimeDomain(TimeDomain.Ticks | TimeDomain.Calendar | TimeDomain.Random | TimeDomain.Background)]
    public async Task ReviveAsync(ServerTestPlayer downed, ServerTestPlayer helper, int maxTicks = 600, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(downed);
        ArgumentNullException.ThrowIfNull(helper);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxTicks);
        ct.ThrowIfCancellationRequested();
        if (ReferenceEquals(downed, helper)) throw new ArgumentException("A different player must perform the revival.", nameof(helper));
        EntityPlayer target = _host.RunOnGameThread(() =>
        {
            EntityPlayer victim = RequirePlayer(downed);
            EntityPlayer rescuer = RequirePlayer(helper);
            if (!Downed(downed).IsDowned) throw new InvalidOperationException("The target is not in its native revival window.");
            if (!rescuer.Alive) throw new InvalidOperationException("The helper is not alive.");
            if (rescuer.Pos.Dimension != victim.Pos.Dimension) throw new InvalidOperationException("The helper is in another dimension.");
            var controls = rescuer.Controls;
            if (controls.Forward || controls.Backward || controls.Left || controls.Right)
                throw new InvalidOperationException("The helper must not be moving during revival.");
            var item = helper.Player!.InventoryManager.ActiveHotbarSlot.Itemstack;
            if (item is null || !HasRevivalItem(item.Collectible))
                throw new InvalidOperationException("The helper must select a healing item that can revive players.");
            return victim;
        });

        using VirtualClock? clock = _host.VirtualClock is { IsActive: true } ? null : _host.UseVirtualClock();
        bool alreadyPressed = _host.RunOnGameThread(() => RequirePlayer(helper).Controls.CtrlKey);
        try
        {
            if (!alreadyPressed)
            {
                BotResult pressed = await helper.Bot.SetControlAsync(EnumEntityAction.CtrlKey, true, ct: ct).ConfigureAwait(false);
                if (!pressed.Accepted) throw new InvalidOperationException(pressed.Reason ?? "The helper could not press Ctrl.");
            }
            BotResult result = await helper.Bot.HoldItemOnEntityUntilAsync(target, () => target.Alive, maxTicks, ct).ConfigureAwait(false);
            if (!result.Accepted || !Downed(downed).IsAlive)
                throw new InvalidOperationException(result.Reason ?? "The game did not revive the player.");
        }
        finally
        {
            if (!alreadyPressed)
            {
                BotResult released = await helper.Bot.SetControlAsync(EnumEntityAction.CtrlKey, false, ct: CancellationToken.None).ConfigureAwait(false);
                if (!released.Accepted) throw new InvalidOperationException(released.Reason ?? "The helper could not release Ctrl.");
            }
        }
    }

    private static bool HasRevivalItem(CollectibleObject item)
    {
        foreach (CollectibleBehavior behavior in item.CollectibleBehaviors ?? [])
        {
            for (Type? type = behavior.GetType(); type != null; type = type.BaseType)
                if (type.FullName == "Vintagestory.GameContent.CollectibleBehaviorHealingItem")
                    return GameMembers.Get(behavior, "CanRevive") is true;
        }
        return false;
    }
}
