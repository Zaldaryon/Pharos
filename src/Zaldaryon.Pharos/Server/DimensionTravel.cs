using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;

namespace Zaldaryon.Pharos.Server;

internal static class DimensionTravel
{
    internal static void Validate(int dimension)
    {
        if (dimension < 0 || dimension == Dimensions.MiniDimensions || dimension > short.MaxValue)
            throw new ArgumentOutOfRangeException(nameof(dimension), "Use an ordinary world dimension, not the movable-block storage dimension.");
    }

    internal static void ValidateColumn(EmbeddedServerHost host, int cx, int cz)
    {
        var map = host.Server.WorldMap;
        if (cx < 0 || cz < 0 || cx >= map.MapSizeX / 32 || cz >= map.MapSizeZ / 32)
            throw new ArgumentOutOfRangeException(nameof(cx), "Chunk column is outside the configured world.");
    }

    internal static bool ColumnLoaded(EmbeddedServerHost host, int cx, int cz, int dimension)
    {
        var map = host.Server.WorldMap;
        for (int cy = 0; cy < map.MapSizeY / 32; cy++)
            if (host.Server.GetLoadedChunk(map.ChunkIndex3D(cx, cy, cz, dimension)) == null) return false;
        return true;
    }

    internal static void CreateColumn(EmbeddedServerHost host, int cx, int cz, int dimension)
    {
        ValidateColumn(host, cx, cz);
        var map = host.Server.WorldMap;
        if (map.GetMapChunk(cx, cz) == null)
            throw new InvalidOperationException("The ordinary-world map chunk must be loaded before creating the alternate column.");
        if (ColumnLoaded(host, cx, cz, dimension)) return;
        for (int cy = 0; cy < map.MapSizeY / 32; cy++)
            if (host.Server.GetLoadedChunk(map.ChunkIndex3D(cx, cy, cz, dimension)) != null)
                throw new InvalidOperationException("The column is partially loaded; load it rather than replacing existing chunks.");
        host.Api.WorldManager.CreateChunkColumnForDimension(cx, cz, dimension);
    }

    internal static BlockPos Prepare(EmbeddedServerHost host, IServerPlayer player, int dimension)
    {
        Validate(dimension);
        var pos = player.Entity.Pos.AsBlockPos;
        pos.SetDimension(dimension);
        int cx = pos.X / 32, cz = pos.Z / 32;
        if (host.Api.World.BlockAccessor.GetChunkAtBlockPos(pos) == null)
        {
            if (dimension == Dimensions.NormalWorld)
                throw new InvalidOperationException("The normal-world destination chunk must be loaded first.");
            CreateColumn(host, cx, cz, dimension);
        }
        return pos;
    }

    internal static void Switch(EmbeddedServerHost host, IServerPlayer player, BlockPos pos, bool requireClientChannel = false)
    {
        SwitchEntity(host.Api, player, pos.dimension, requireClientChannel);
        host.Api.WorldManager.ForceSendChunkColumn(player, pos.X / 32, pos.Z / 32, pos.dimension);
    }

    internal static void SwitchEntity(ICoreServerAPI api, IServerPlayer player, int dimension, bool requireClientChannel = false)
    {
        EntityPlayer entity = player.Entity;
        if (entity.Pos.Dimension == dimension) return;
        // The native Timeswitch system is loaded in creative worlds too, but its network
        // channel is only registered when loreContent or allowTimeswitch is enabled at boot.
        object? system = api.Network.GetChannel("timeswitch") != null
            ? api.ModLoader.GetModSystem("Vintagestory.GameContent.Timeswitch") : null;
        if (requireClientChannel && system == null)
            throw new InvalidOperationException("Enable allowTimeswitch (or loreContent) in world configuration before booting the engine client.");
        entity.ChangeDimension(dimension);
        if (system != null) GameMembers.Call(system, "ChangeEntityDimensionOnClient", entity, dimension);
    }
}
