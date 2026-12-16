using System.Globalization;
using System.Runtime.ExceptionServices;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Zaldaryon.Pharos.Metrics;
using Zaldaryon.Pharos.XUnit;

namespace Zaldaryon.Pharos.Server;

/// <summary>The outcome observed when the game reels in a fishing line.</summary>
public enum FishingOutcome
{
    /// <summary>No fish or junk reached the bobber before the tick limit.</summary>
    NoBite,
    /// <summary>The game returned a fish after a non-entity catch.</summary>
    Fish,
    /// <summary>The game returned an item from its junk catch table.</summary>
    Junk,
    /// <summary>A living fish reached the bobber and the game returned its drops.</summary>
    LivingFish,
}

/// <summary>An item delta observed in the player's inventory after reeling.</summary>
/// <param name="Code">The item's full code.</param>
/// <param name="Quantity">The number of items added.</param>
public readonly record struct FishingDrop(string Code, int Quantity);

/// <summary>The native result of one bounded fishing attempt.</summary>
/// <param name="Outcome">The bite or catch outcome.</param>
/// <param name="Drops">New items delivered to the player's inventory.</param>
/// <param name="LandingPosition">The bobber's block position when reeled in.</param>
/// <param name="TicksWaited">Server ticks spent casting, waiting and reeling.</param>
/// <param name="SimulatedHours">Ticks converted at 20 server ticks per second.</param>
/// <param name="DepletionBefore">Fish depletion before the cast.</param>
/// <param name="DepletionAfter">Fish depletion after the cast.</param>
public sealed record FishingResult(
    FishingOutcome Outcome,
    IReadOnlyList<FishingDrop> Drops,
    BlockPos LandingPosition,
    int TicksWaited,
    double SimulatedHours,
    float DepletionBefore,
    float DepletionAfter);

/// <summary>Runs fishing through the game's pole, bobber, bite and reel paths.</summary>
public sealed class EcologyFishingDriver
{
    private const string FishingPoleType = "Vintagestory.GameContent.ItemFishingPole";
    private const string BobberType = "Vintagestory.GameContent.EntityBobber";
    private const int CastTicks = 100;
    private readonly EmbeddedServerHost _host;

    internal EcologyFishingDriver(EmbeddedServerHost host) => _host = host;

    /// <summary>Reads the game's depletion amount at a loaded water position.</summary>
    /// <param name="pos">A block position within the pond.</param>
    [TimeDomain(TimeDomain.Ticks | TimeDomain.Calendar | TimeDomain.Random)]
    public float Depletion(BlockPos pos)
    {
        ArgumentNullException.ThrowIfNull(pos);
        return _host.RunOnGameThread(() =>
        {
            ICoreServerAPI api = (ICoreServerAPI)_host.Server.Api;
            if (!api.World.IsFullyLoadedChunk(pos)) throw new InvalidOperationException($"The chunk containing pond position {pos} is not fully loaded.");
            object system = EcologySystems.FindSystem(_host, EcologySystems.FishDepletion);
            return Convert.ToSingle(GameMembers.Call(system, "GetHarvestAmount", pos), CultureInfo.InvariantCulture);
        });
    }

    /// <summary>
    /// Loads one bait item into a fishing pole, casts toward water, observes native bobber state and reels through
    /// the server's held-item packets. The wait is bounded in server ticks and includes unsuccessful attempts.
    /// </summary>
    /// <param name="player">A connected server test player.</param>
    /// <param name="poleSlot">The fishing pole's hotbar slot.</param>
    /// <param name="water">A loaded liquid block the player can target.</param>
    /// <param name="baitCode">A fish bait item code supported by local fish.</param>
    /// <param name="maxTicks">Maximum ticks to wait after casting, from 1 through 72,000.</param>
    /// <param name="ct">Cancels the wait. The native reel path still runs during cleanup.</param>
    /// <exception cref="ArgumentException">The item is not a fishing pole or bait, the target is not liquid, or the bait tag is missing.</exception>
    /// <exception cref="InvalidOperationException">The player, pole or target is unavailable, or the server failed to spawn the bobber.</exception>
    [TimeDomain(TimeDomain.Ticks | TimeDomain.Calendar | TimeDomain.Random | TimeDomain.Background)]
    public async Task<FishingResult> CastAsync(
        ServerTestPlayer player,
        int poleSlot,
        BlockPos water,
        string baitCode,
        int maxTicks = 3600,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(water);
        ArgumentException.ThrowIfNullOrWhiteSpace(baitCode);
        ArgumentOutOfRangeException.ThrowIfNegative(poleSlot);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxTicks);
        if (maxTicks > 72_000) throw new ArgumentOutOfRangeException(nameof(maxTicks), "A fishing wait cannot exceed 72,000 server ticks.");

        ct.ThrowIfCancellationRequested();
        (ItemStack Pole, ItemSlot Slot, EntityPlayer Entity, int PreviousSlot, float Yaw, float Pitch) setup = Prepare(player, poleSlot, water, baitCode, ct);
        ItemStack pole = setup.Pole;
        EntityPlayer entity = setup.Entity;
        int startTick = 0;
        int completionTick = 0;
        bool castStarted = false;
        Dictionary<string, int> before = Inventory(player);
        float depletionBefore = 0;
        BlockPos depletionPosition = EcologyDriver.Copy(water);
        string? finalState = null;
        bool biteObserved = false;
        bool livingFish = false;
        long caughtFishId = 0;
        Exception? operationError = null;
        List<Exception> cleanupErrors = [];

        try
        {
            BotResult selected = await player.Bot.SelectSlotAsync(poleSlot, ct: ct).ConfigureAwait(false);
            if (!selected.Accepted) throw new InvalidOperationException(selected.Reason ?? selected.Error?.Code ?? $"Hotbar slot {poleSlot} could not be selected.");

            startTick = _host.TickCount;
            completionTick = startTick;
            castStarted = true;
            AimAt(entity, water);
            BotResult cast = await player.Bot.UseHeldAsync(CastTicks, water, ct: ct).ConfigureAwait(false);
            if (!cast.Accepted) throw new InvalidOperationException(cast.Reason ?? cast.Error?.Code ?? "The fishing pole rejected the cast.");

            long bobberId = _host.RunOnGameThread(() => pole.Attributes.GetLong("bobberEntityId"));
            if (bobberId <= 0) throw new InvalidOperationException("The server did not create a fishing bobber after the pole's throw animation.");

            for (int tick = 0; tick <= maxTicks; tick++)
            {
                ct.ThrowIfCancellationRequested();
                (EntityBobberReading State, bool Alive) observation = Observe(bobberId);
                if (!observation.Alive) throw new InvalidOperationException($"Fishing bobber {bobberId} disappeared before it was reeled in.");
                depletionPosition = observation.State.Position;
                finalState = observation.State.State;
                livingFish = observation.State.LivingFish;
                if (livingFish || finalState is "NoEntityFishCatch" or "JunkCatch")
                {
                    biteObserved = true;
                    caughtFishId = observation.State.CaughtFishId;
                    break;
                }

                if (tick == maxTicks) break;
                _host.Tick();
                await Task.Yield();
            }

            depletionBefore = Depletion(depletionPosition);
            if (biteObserved)
            {
                // The bobber's bite window is 0.7 simulated seconds. A single native tick reels it before expiry.
                await ReelAsync(player, water, ct).ConfigureAwait(false);
                if (ActiveBobberId(pole) != 0)
                    throw new InvalidOperationException("The native reel interaction left a bobber attached to the fishing pole.");
                completionTick = _host.TickCount;
                castStarted = false;
            }
        }
        catch (Exception error)
        {
            operationError = error;
        }
        finally
        {
            if (castStarted)
            {
                if (ActiveBobberId(pole) != 0)
                {
                    try
                    {
                        await ReelAsync(player, water, CancellationToken.None).ConfigureAwait(false);
                    }
                    catch (Exception error)
                    {
                        cleanupErrors.Add(error);
                        try
                        {
                            ForceNativeCleanup(setup.Slot, pole, entity);
                        }
                        catch (Exception forceError)
                        {
                            cleanupErrors.Add(forceError);
                        }
                    }
                }
                else
                {
                    try
                    {
                        CancelNativeCast(setup.Slot, pole, entity);
                    }
                    catch (Exception error)
                    {
                        cleanupErrors.Add(error);
                    }
                }

                completionTick = _host.TickCount;
            }

            try
            {
                _host.RunOnGameThread(() =>
                {
                    if (player.IsConnected && ReferenceEquals(player.Entity, entity))
                    {
                        entity.Pos.Yaw = setup.Yaw;
                        entity.Pos.Pitch = setup.Pitch;
                    }
                });
                BotResult restored = await player.Bot.SelectSlotAsync(setup.PreviousSlot, ct: CancellationToken.None).ConfigureAwait(false);
                if (!restored.Accepted) throw new InvalidOperationException(restored.Reason ?? restored.Error?.Code ?? "The previous hotbar slot could not be restored after fishing.");
            }
            catch (Exception error)
            {
                cleanupErrors.Add(error);
            }
        }

        if (operationError != null && cleanupErrors.Count > 0)
            throw new AggregateException("The fishing attempt failed and one or more cleanup steps also failed.", [operationError, .. cleanupErrors]);
        if (operationError != null) ExceptionDispatchInfo.Capture(operationError).Throw();
        if (cleanupErrors.Count > 0)
            throw new AggregateException("The fishing attempt completed but one or more cleanup steps failed.", cleanupErrors);

        Dictionary<string, int> after = Inventory(player);
        IReadOnlyList<FishingDrop> drops = after
            .Select(entry => new FishingDrop(entry.Key, Math.Max(0, entry.Value - before.GetValueOrDefault(entry.Key))))
            .Where(drop => drop.Quantity > 0)
            .ToArray();
        float depletionAfter = Depletion(depletionPosition);
        bool caughtLivingFish = livingFish && caughtFishId > 0 && !IsEntityAlive(caughtFishId);
        bool caughtNonEntityFish = finalState == "NoEntityFishCatch" && depletionAfter > depletionBefore;
        FishingOutcome outcome = (finalState, livingFish) switch
        {
            (_, true) when caughtLivingFish => FishingOutcome.LivingFish,
            ("NoEntityFishCatch", _) when caughtNonEntityFish => FishingOutcome.Fish,
            ("JunkCatch", _) when drops.Count > 0 => FishingOutcome.Junk,
            _ => FishingOutcome.NoBite,
        };
        int waited = Math.Max(0, completionTick - startTick);
        double simulatedHours = waited * (_host.VirtualClock?.TickMs ?? 50) / 1000d / 3600d;
        if (simulatedHours > 0)
        {
            int catches = outcome is FishingOutcome.Fish or FishingOutcome.LivingFish ? 1 : 0;
            if (catches > 0) global::Zaldaryon.Pharos.Metrics.Metrics.Count("ecology.fishing.catches", catches);
            global::Zaldaryon.Pharos.Metrics.Metrics.Record("ecology.fish_per_hour", catches / simulatedHours, MetricUnit.Ratio);
        }

        return new FishingResult(outcome, drops, EcologyDriver.Copy(depletionPosition), waited, simulatedHours, depletionBefore, depletionAfter);
    }

    private (ItemStack Pole, ItemSlot Slot, EntityPlayer Entity, int PreviousSlot, float Yaw, float Pitch)
        Prepare(ServerTestPlayer player, int poleSlot, BlockPos water, string baitCode, CancellationToken ct)
    {
        return _host.RunOnGameThread(() =>
        {
            ct.ThrowIfCancellationRequested();
            ICoreServerAPI api = (ICoreServerAPI)_host.Server.Api;
            EntityPlayer entity = player.Entity ?? throw new InvalidOperationException($"Player {player.PlayerName} has no live entity.");
            if (player.Player is null || !player.IsConnected) throw new InvalidOperationException($"Player {player.PlayerName} is not connected.");
            if (!api.World.IsFullyLoadedChunk(water)) throw new InvalidOperationException($"The chunk containing fishing target {water} is not fully loaded.");
            if (!api.World.BlockAccessor.GetBlock(water, BlockLayersAccess.Fluid).IsLiquid()) throw new ArgumentException($"Fishing target {water} is not a liquid block.", nameof(water));

            IInventory hotbar = player.Player.InventoryManager.GetHotbarInventory();
            ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(poleSlot, hotbar.Count);
            ItemSlot poleSlotValue = hotbar[poleSlot] ?? throw new ArgumentException($"Hotbar slot {poleSlot} is empty.", nameof(poleSlot));
            ItemStack pole = poleSlotValue.Itemstack ?? throw new ArgumentException($"Hotbar slot {poleSlot} is empty.", nameof(poleSlot));
            if (pole.Collectible.GetType().FullName != FishingPoleType) throw new ArgumentException($"Hotbar slot {poleSlot} contains {pole.Collectible.Code}, not a fishing pole.", nameof(poleSlot));
            if (pole.Attributes.GetLong("bobberEntityId") != 0) throw new InvalidOperationException("The selected fishing pole already has an active bobber.");
            bool hasOutputSpace = player.Player.InventoryManager.Inventories.Values
                .Where(inventory => inventory.ClassName != GlobalConstants.creativeInvClassName)
                .SelectMany(inventory => inventory)
                .Any(slot => slot.Empty);
            if (!hasOutputSpace) throw new InvalidOperationException("The player needs at least one empty inventory slot to receive a fishing catch.");

            Item baitItem = api.World.GetItem(new AssetLocation(baitCode))
                ?? throw new ArgumentException($"The game has no bait item named '{baitCode}'.", nameof(baitCode));
            string? baitTag = baitItem.Attributes?["baitTag"].AsString();
            if (string.IsNullOrWhiteSpace(baitTag) || !baitItem.Attributes!["isFishBait"].AsBool())
                throw new ArgumentException($"Item '{baitCode}' is not fish bait with a baitTag.", nameof(baitCode));
            if (pole.Attributes.GetItemstack("fishingBait") is { } existing)
            {
                if (!string.Equals(existing.Collectible?.Code.ToString(), baitCode, StringComparison.Ordinal))
                    throw new InvalidOperationException($"The selected pole already contains bait '{existing.Collectible?.Code}', not '{baitCode}'.");
            }
            else
            {
                ct.ThrowIfCancellationRequested();
                ItemSlot baitSlot = player.Player.InventoryManager.Inventories.Values
                    .Where(inventory => inventory.ClassName != GlobalConstants.creativeInvClassName)
                    .SelectMany(inventory => inventory)
                    .FirstOrDefault(slot => slot.Itemstack?.Collectible?.Code.ToString() == baitCode)
                    ?? throw new InvalidOperationException($"Player {player.PlayerName} has no '{baitCode}' to load into the fishing pole.");
                ItemStack bait = baitSlot.TakeOut(1)
                    ?? throw new InvalidOperationException($"Bait '{baitCode}' disappeared from the player's inventory.");
                pole.Attributes.SetItemstack("fishingBait", bait);
                baitSlot.MarkDirty();
                poleSlotValue.MarkDirty();
            }

            int previous = Enumerable.Range(0, hotbar.Count).FirstOrDefault(index => ReferenceEquals(hotbar[index], player.Player.InventoryManager.ActiveHotbarSlot));
            return (pole, poleSlotValue, entity, previous, entity.Pos.Yaw, entity.Pos.Pitch);
        });
    }

    private void AimAt(EntityPlayer entity, BlockPos target)
    {
        _host.RunOnGameThread(() =>
        {
            double dx = target.X + 0.5 - entity.Pos.X;
            double dz = target.Z + 0.5 - entity.Pos.Z;
            double dy = target.Y + 0.5 - (entity.Pos.Y + entity.LocalEyePos.Y);
            double horizontal = Math.Sqrt(dx * dx + dz * dz);
            entity.Pos.Yaw = (float)Math.Atan2(-dx, -dz);
            entity.Pos.Pitch = (float)Math.Atan2(dy, Math.Max(0.001, horizontal));
        });
    }

    private (EntityBobberReading State, bool Alive) Observe(long id) => _host.RunOnGameThread(() =>
    {
        Entity? entity = ((ICoreServerAPI)_host.Server.Api).World.GetEntityById(id);
        if (entity == null || !EcologyDriver.TypeMatches(entity, BobberType))
        {
            return (new EntityBobberReading(new BlockPos(0), string.Empty, false, 0), false);
        }
        string state = Convert.ToString(GameMembers.TryGet(entity, "bobberState"), CultureInfo.InvariantCulture) ?? string.Empty;
        Entity? caughtFish = GameMembers.TryGet(entity, "caughtFish") as Entity;
        bool living = caughtFish is { Alive: true };
        BlockPos position = entity.Pos.AsBlockPos;
        return (new EntityBobberReading(position, state, living, caughtFish?.EntityId ?? 0), entity.Alive);
    });

    private async Task ReelAsync(ServerTestPlayer player, BlockPos water, CancellationToken ct)
    {
        BotResult reel = await player.Bot.UseHeldAsync(1, water, ct: ct).ConfigureAwait(false);
        if (!reel.Accepted) throw new InvalidOperationException(reel.Reason ?? reel.Error?.Code ?? "The fishing pole could not reel in its bobber.");
    }

    private void ForceNativeCleanup(ItemSlot slot, ItemStack pole, EntityPlayer entity)
    {
        _host.RunOnGameThread(() =>
        {
            if (pole.Attributes.GetLong("bobberEntityId") == 0) return;
            GameMembers.Call(pole.Collectible, "StopFishing", pole, entity);
            slot.MarkDirty();
        });
    }

    private long ActiveBobberId(ItemStack pole) => _host.RunOnGameThread(() => pole.Attributes.GetLong("bobberEntityId"));

    private bool IsEntityAlive(long id) => _host.RunOnGameThread(() =>
        ((ICoreServerAPI)_host.Server.Api).World.GetEntityById(id) is { Alive: true });

    private void CancelNativeCast(ItemSlot slot, ItemStack pole, EntityPlayer entity)
    {
        _host.RunOnGameThread(() =>
        {
            string animation = pole.Collectible.Attributes?["aimAnimation"].AsString("bowaimlong") ?? "bowaimlong";
            entity.AnimManager.StopAnimation(animation);
            pole.Attributes.RemoveAttribute("fishingEntityId");
            pole.Attributes.SetBool("fishing", false);
            slot.MarkDirty();
        });
    }

    private Dictionary<string, int> Inventory(ServerTestPlayer player) => _host.RunOnGameThread(() =>
        player.Player!.InventoryManager.Inventories.Values
            .Where(inventory => inventory.ClassName != GlobalConstants.creativeInvClassName)
            .SelectMany(inventory => inventory)
            .Where(slot => !slot.Empty && slot.Itemstack?.Collectible != null)
            .GroupBy(slot => slot.Itemstack!.Collectible.Code.ToString(), StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.Sum(slot => slot.Itemstack!.StackSize), StringComparer.Ordinal));

    private readonly record struct EntityBobberReading(BlockPos Position, string State, bool LivingFish, long CaughtFishId);
}
