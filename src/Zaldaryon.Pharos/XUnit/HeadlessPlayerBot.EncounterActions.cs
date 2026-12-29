using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.MathTools;
using Vintagestory.Common;

namespace Zaldaryon.Pharos.XUnit;

public sealed partial class HeadlessPlayerBot
{
    // An entity-targeted held item goes through the hand-interaction packet, not packet 17.
    // The server retains the selected entity and calls the collectible's held-use steps itself.
    internal async Task<BotResult> HoldItemOnEntityUntilAsync(Entity target, Func<bool> completed, int maxTicks, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(completed);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxTicks);
        await _interactionGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var host = _owner.RequireBotHost();
            if (_owner.RunBotOnGameThread(() => RequireEntity().Controls.HandUse != EnumHandInteract.None))
                return new(false, null, "The player is already using a block or item.");

            var selection = _owner.RunBotOnGameThread(() =>
                (Slot: RequirePlayer().InventoryManager.ActiveHotbarSlotNumber,
                 Hit: new Vec3d(target.SelectionBox.MidX, target.SelectionBox.MidY, target.SelectionBox.MidZ)));
            int errorsBefore = _owner.Received.IngameErrors.Count;

            void SendUse(EnumHandInteractNw action, bool selectTarget)
            {
                Send(new Packet_Client
                {
                    Id = 25,
                    HandInteraction = new Packet_ClientHandInteraction
                    {
                        SlotId = selection.Slot,
                        UseType = (int)EnumHandInteract.HeldItemInteract,
                        MouseButton = (int)EnumMouseButton.Right,
                        OnEntityId = selectTarget ? target.EntityId : 0,
                        OnBlockFace = BlockFacing.UP.Index,
                        HitX = CollectibleNet.SerializeDoublePrecise(selection.Hit.X),
                        HitY = CollectibleNet.SerializeDoublePrecise(selection.Hit.Y),
                        HitZ = CollectibleNet.SerializeDoublePrecise(selection.Hit.Z),
                        EnumHandInteract = (int)action,
                        FirstEvent = action == EnumHandInteractNw.StartHeldItemUse ? 1 : 0,
                        CancelReason = (int)EnumItemUseCancelReason.ReleasedMouse,
                    },
                });
            }

            try
            {
                SendUse(EnumHandInteractNw.StartHeldItemUse, true);
                BotResult started = await WaitForAsync(
                    () => RequireEntity().Controls.HandUse == EnumHandInteract.HeldItemInteract || completed(),
                    Math.Min(4, maxTicks), errorsBefore, "The server refused the entity-targeted held item.", ct).ConfigureAwait(false);
                if (!started.Accepted) return started;

                // The item can finish naturally on any game tick. Never send a stop packet
                // with fabricated elapsed time, or force the target's revival state.
                for (int tick = 0; tick <= maxTicks; tick++)
                {
                    ct.ThrowIfCancellationRequested();
                    if (FindNewError(errorsBefore) is { } error) return error;
                    if (_owner.RunBotOnGameThread(completed)) return new(true);
                    if (_owner.RunBotOnGameThread(() => RequireEntity().Controls.HandUse == EnumHandInteract.None))
                        return new(false, null, "The held item finished without the requested outcome.");
                    if (tick == maxTicks) break;
                    host.Tick();
                    await Task.Delay(1, ct).ConfigureAwait(false);
                }
                return new(false, null, "The entity-targeted held item did not finish within the tick budget.");
            }
            finally
            {
                if (_owner.RunBotOnGameThread(() => RequireEntity().Controls.HandUse != EnumHandInteract.None))
                {
                    // Cancel without a target: the server can clear the hand even if it has
                    // despawned or moved out of reach. This does not invoke the item's stop.
                    SendUse(EnumHandInteractNw.CancelHeldItemUse, false);
                    BotResult cleanup = await WaitForAsync(
                        () => RequireEntity().Controls.HandUse == EnumHandInteract.None,
                        4, _owner.Received.IngameErrors.Count, "The server did not cancel the held item.", CancellationToken.None).ConfigureAwait(false);
                    if (!cleanup.Accepted) throw new InvalidOperationException(cleanup.Reason ?? "Could not cancel the held item.");
                }
            }
        }
        finally { _interactionGate.Release(); }
    }
}
