using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Zaldaryon.Pharos.XUnit;

namespace Zaldaryon.Pharos.Server;

/// <summary>Native creature recovery state.</summary>
public enum CreatureWoundPhase
{
    /// <summary>Not wounded.</summary>
    Normal,
    /// <summary>Recovering following rescue.</summary>
    Recovering,
    /// <summary>Mortally wounded, but not yet dead.</summary>
    MortallyWounded,
    /// <summary>Dead.</summary>
    Dead
}

/// <summary>The native glider equipment and controls at one instant.</summary>
public sealed record GlidingState(bool HasGlider, bool IsGliding, bool IsFlying, bool OnGround, double VerticalMotion);

public sealed partial class EncounterDriver
{
    private CorpseReturnDriver? _corpseReturn;

    /// <summary>Drives the corpse return teleporter.</summary>
    public CorpseReturnDriver CorpseReturn => _corpseReturn ??= new CorpseReturnDriver(_host);

    /// <summary>Reads a creature's actual mortally-woundable behavior, or null when it has none.</summary>
    [TimeDomain(TimeDomain.None)]
    public CreatureWoundPhase? WoundPhase(Entity creature)
    {
        ArgumentNullException.ThrowIfNull(creature);
        return _host.RunOnGameThread(() =>
        {
            RequireEntity(creature);
            if (creature.GetBehavior("mortallywoundable") is null) return (CreatureWoundPhase?)null;
            int state = creature.WatchedAttributes.GetInt("healthState");
            if (!Enum.IsDefined((CreatureWoundPhase)state))
                throw new InvalidOperationException($"Unknown native creature health state {state}.");
            return (CreatureWoundPhase)state;
        });
    }

    /// <summary>Reads the number of game hours left before a dead creature's native automatic revival, if configured.</summary>
    [TimeDomain(TimeDomain.Calendar)]
    public double? HoursUntilRevival(Entity creature)
    {
        ArgumentNullException.ThrowIfNull(creature);
        return _host.RunOnGameThread(() =>
        {
            RequireEntity(creature);
            if (creature.Alive || GameMembers.FindBehavior(creature, "EntityBehaviorReviveOnDeath") is null)
                return (double?)null;
            return Math.Max(0, creature.Attributes.GetDouble("diedTotalHours") +
                creature.Attributes.GetDouble("reviveWaitHours") - _host.Calendar.TotalHours);
        });
    }

    /// <summary>Asks a bot to repair a creature with the native simple-revival interaction while holding Shift.</summary>
    /// <remarks>The helper must hold the configured revive stack. The game validates and consumes it.</remarks>
    [TimeDomain(TimeDomain.Ticks | TimeDomain.Calendar | TimeDomain.Random | TimeDomain.Background)]
    public async Task ReviveSimpleAsync(Entity creature, ServerTestPlayer helper, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(creature);
        ArgumentNullException.ThrowIfNull(helper);
        ct.ThrowIfCancellationRequested();
        var prior = _host.RunOnGameThread(() =>
        {
            RequireEntity(creature);
            var rescuer = RequirePlayer(helper);
            if (!rescuer.Alive || rescuer.Pos.Dimension != creature.Pos.Dimension)
                throw new InvalidOperationException("A living helper in the creature's dimension is required.");
            if (creature.GetBehavior("revivablesimple") is null)
                throw new InvalidOperationException("The creature has no simple revival behavior.");
            EntityBehavior health = creature.GetBehavior("health")
                ?? throw new InvalidOperationException("The creature has no health behavior.");
            float current = (float)GameMembers.Get(health, "Health")!;
            if (current >= (float)GameMembers.Get(health, "MaxHealth")!)
                throw new InvalidOperationException("The creature is already at full health.");
            return (Pressed: rescuer.Controls.ShiftKey, Health: current, StackSize: helper.Player!.InventoryManager.ActiveHotbarSlot.StackSize);
        });
        using VirtualClock? clock = _host.VirtualClock is { IsActive: true } ? null : _host.UseVirtualClock();
        try
        {
            if (!prior.Pressed)
            {
                BotResult result = await helper.Bot.SetControlAsync(EnumEntityAction.ShiftKey, true, ct: ct).ConfigureAwait(false);
                if (!result.Accepted) throw new InvalidOperationException(result.Reason ?? "The helper could not press Shift.");
            }
            BotResult used = await helper.Bot.UseEntityAsync(creature, ct: ct).ConfigureAwait(false);
            if (!used.Accepted || !_host.RunOnGameThread(() =>
                (float)GameMembers.Get(creature.GetBehavior("health")!, "Health")! > prior.Health &&
                helper.Player!.InventoryManager.ActiveHotbarSlot.StackSize < prior.StackSize))
                throw new InvalidOperationException(used.Reason ?? "The game did not repair the creature or consume the revival item.");
        }
        finally
        {
            if (!prior.Pressed)
            {
                BotResult released = await helper.Bot.SetControlAsync(EnumEntityAction.ShiftKey, false, ct: CancellationToken.None).ConfigureAwait(false);
                if (!released.Accepted) throw new InvalidOperationException(released.Reason ?? "The helper could not release Shift.");
            }
        }
    }

    /// <summary>Reads whether a player has a glider equipped in a real backpack slot and the native movement controls.</summary>
    /// <remarks>Glider deployment is a client action. Use the real client's Jump control in a
    /// client-server scenario to deploy one, rather than writing the server's gliding flag.</remarks>
    [TimeDomain(TimeDomain.None)]
    public GlidingState Gliding(ServerTestPlayer player)
    {
        ArgumentNullException.ThrowIfNull(player);
        return _host.RunOnGameThread(() =>
        {
            EntityPlayer entity = RequirePlayer(player);
            var inventory = player.Player!.InventoryManager.GetOwnInventory(GlobalConstants.backpackInvClassName);
            bool equipped = inventory is not null && inventory.Any(slot => slot is ItemSlotBackpack &&
                IsGlider(slot.Itemstack?.Collectible));
            return new GlidingState(equipped, entity.Controls.Gliding, entity.Controls.IsFlying, entity.OnGround, entity.Pos.Motion.Y);
        });
    }

    private static bool IsGlider(CollectibleObject? collectible)
    {
        for (Type? type = collectible?.GetType(); type is not null; type = type.BaseType)
            if (type.FullName == "Vintagestory.GameContent.ItemGlider") return true;
        return false;
    }
}
