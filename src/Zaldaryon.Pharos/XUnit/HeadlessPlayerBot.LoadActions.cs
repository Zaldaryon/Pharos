using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.MathTools;
using Vintagestory.Common;
using Vintagestory.Server;

namespace Zaldaryon.Pharos.XUnit;

public sealed partial class HeadlessPlayerBot
{
    internal bool QueueWalkStep(Vec3d destination, double speed, out Vec3d? nextPosition)
    {
        ArgumentNullException.ThrowIfNull(destination);
        if (!double.IsFinite(destination.X) || !double.IsFinite(destination.Y) || !double.IsFinite(destination.Z))
            throw new ArgumentOutOfRangeException(nameof(destination), "Destination coordinates must be finite.");
        if (!double.IsFinite(speed) || speed <= 0 || speed > MaxWalkSpeed)
            throw new ArgumentOutOfRangeException(nameof(speed), speed, $"Speed must be positive and no greater than {MaxWalkSpeed} blocks per second.");

        (Packet_Client? packet, Vec3d? next) = _owner.RunBotOnGameThread(() =>
        {
            EntityPlayer entity = RequireEntity();
            Vec3d current = new(entity.Pos.X, entity.Pos.Y, entity.Pos.Z);
            Vec3d? target = FindNextPosition(entity, current, destination, speed / TicksPerSecond);
            if (target is null) return ((Packet_Client?)null, (Vec3d?)null);

            Packet_EntityPosition position = CreatePositionPacket(entity, current, target, entity.Pos.Yaw);
            return ((Packet_Client?)new Packet_Client
            {
                Id = 35,
                UdpPacket = new Packet_UdpPacket { Id = 2, EntityPosition = position },
            }, target);
        });

        nextPosition = next;
        if (packet is null) return false;
        _owner.RequireBotConnection().SendClientPacket(packet);
        return true;
    }

    internal bool QueueBreakBlockForLoad(BlockPos position)
    {
        ArgumentNullException.ThrowIfNull(position);
        int oldBlockId = _owner.RunBotOnGameThread(() => RequirePlayer().Entity.World.BlockAccessor.GetBlock(position).BlockId);
        if (oldBlockId == 0) return false;

        _owner.RequireBotConnection().SendClientPacket(new Packet_Client
        {
            Id = 3,
            BlockPlaceOrBreak = new Packet_ClientBlockPlaceOrBreak
            {
                X = position.X,
                Y = position.Y,
                Z = position.Z,
                Mode = 0,
                BlockType = oldBlockId,
                OnBlockFace = BlockFacing.UP.Index,
                HitX = CollectibleNet.SerializeDouble(0.5),
                HitY = CollectibleNet.SerializeDouble(0.5),
                HitZ = CollectibleNet.SerializeDouble(0.5),
            },
        });
        return true;
    }

    internal bool QueuePlaceBlockForLoad(BlockPos position)
    {
        ArgumentNullException.ThrowIfNull(position);
        int itemId = _owner.RunBotOnGameThread(() =>
        {
            ItemStack? held = RequirePlayer().InventoryManager.ActiveHotbarSlot?.Itemstack;
            return held?.Class == EnumItemClass.Block ? held.Id : 0;
        });
        if (itemId == 0) return false;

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
                OnBlockFace = BlockFacing.UP.Index,
                HitX = CollectibleNet.SerializeDouble(0.5),
                HitY = CollectibleNet.SerializeDouble(0.5),
                HitZ = CollectibleNet.SerializeDouble(0.5),
            },
        });
        return true;
    }

    internal void QueueChatForLoad(string message) => _owner.RequireBotConnection().Chat(message);

    internal void QueueBlockUseForLoad(BlockPos position, EnumHandInteractNw interaction)
    {
        ArgumentNullException.ThrowIfNull(position);
        _owner.RequireBotConnection().SendClientPacket(new Packet_Client
        {
            Id = 25,
            HandInteraction = new Packet_ClientHandInteraction
            {
                UseType = (int)EnumHandInteract.BlockInteract,
                MouseButton = (int)EnumMouseButton.Right,
                X = position.X,
                Y = position.Y,
                Z = position.Z,
                OnBlockFace = BlockFacing.UP.Index,
                HitX = CollectibleNet.SerializeDoublePrecise(0.5),
                HitY = CollectibleNet.SerializeDoublePrecise(0.5),
                HitZ = CollectibleNet.SerializeDoublePrecise(0.5),
                EnumHandInteract = (int)interaction,
                SelectionBoxIndex = 0,
                FirstEvent = interaction == EnumHandInteractNw.StartBlockUse ? 1 : 0,
            },
        });
    }

    internal void QueueAttackForLoad(Entity entity)
    {
        ArgumentNullException.ThrowIfNull(entity);
        Vec3d hit = new(entity.SelectionBox.MidX, entity.SelectionBox.MidY, entity.SelectionBox.MidZ);
        ConnectedClient client = _owner.RequireBotHost().Server.GetClientByPlayername(_owner.PlayerName)
            ?? throw new InvalidOperationException("The bot player is no longer connected.");
        client.Entityplayer.EntitySelection = null;

        _owner.RequireBotConnection().SendClientPacket(new Packet_Client
        {
            Id = 17,
            EntityInteraction = new Packet_EntityInteraction
            {
                MouseButton = (int)EnumInteractMode.Attack,
                EntityId = entity.EntityId,
                OnBlockFace = BlockFacing.UP.Index,
                HitX = CollectibleNet.SerializeDouble(hit.X),
                HitY = CollectibleNet.SerializeDouble(hit.Y),
                HitZ = CollectibleNet.SerializeDouble(hit.Z),
                SelectionBoxIndex = 0,
            },
        });
    }
}
