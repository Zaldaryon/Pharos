using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.Common;

namespace Zaldaryon.Pharos.XUnit;

public sealed partial class HeadlessPlayerBot
{
    /// <summary>Queues a real block placement packet without waiting or ticking the server.</summary>
    /// <remarks>Use inside <see cref="Zaldaryon.Pharos.Server.EmbeddedServerHost.SameTick"/> or tick the host yourself.</remarks>
    /// <param name="position">Where the block is requested.</param>
    /// <param name="face">The face the block is placed against. The top face by default.</param>
    /// <exception cref="ArgumentNullException"><paramref name="position"/> is null.</exception>
    /// <exception cref="InvalidOperationException">The active hotbar slot does not contain a block.</exception>
    public void QueuePlaceBlock(BlockPos position, BlockFacing? face = null)
    {
        ArgumentNullException.ThrowIfNull(position);
        BlockFacing hitFace = face ?? BlockFacing.UP;
        int itemId = _owner.RunBotOnGameThread(() =>
        {
            ItemStack? held = RequirePlayer().InventoryManager.ActiveHotbarSlot?.Itemstack;
            return held?.Class == EnumItemClass.Block ? held.Id : 0;
        });
        if (itemId == 0) throw new InvalidOperationException("The active hotbar slot does not contain a block.");

        _owner.RequireBotConnection().SendClientPacket(new Packet_Client
        {
            Id = 3,
            BlockPlaceOrBreak = new Packet_ClientBlockPlaceOrBreak
            {
                X = position.X,
                Y = position.Y,
                Z = position.Z,
                Mode = 1,
                BlockType = itemId,
                OnBlockFace = hitFace.Index,
                HitX = CollectibleNet.SerializeDouble(0.5),
                HitY = CollectibleNet.SerializeDouble(0.5),
                HitZ = CollectibleNet.SerializeDouble(0.5),
            },
        });
    }
}
