using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Zaldaryon.Pharos.Server;

namespace Zaldaryon.Pharos.Assertions;

public static partial class PharosAssert
{
    /// <summary>Checks that no loaded cell in the inclusive region holds decors without a solid host.</summary>
    public static void NoOrphanDecors(EmbeddedServerHost host, BlockPos min, BlockPos max)
    {
        ArgumentNullException.ThrowIfNull(host);
        BlockPos[] cells = AccessorContract.Positions(min, max);
        host.RunOnGameThread(() =>
        {
            var access = host.Api.World.BlockAccessor;
            foreach (BlockPos cell in cells)
            {
                if (cell.X >= access.MapSizeX || cell.Y >= access.MapSizeY || cell.Z >= access.MapSizeZ ||
                    access.GetChunkAtBlockPos(cell) == null)
                    throw new PharosAssertException($"Cannot inspect decors at {cell}: chunk is not loaded.");
                if (access.GetBlock(cell, BlockLayersAccess.Solid).BlockId == 0 &&
                    access.GetSubDecors(cell) is { Count: > 0 })
                    throw new PharosAssertException($"Orphan decors at {AccessorContract.Coordinate(cell)}.");
            }
        });
    }
}
