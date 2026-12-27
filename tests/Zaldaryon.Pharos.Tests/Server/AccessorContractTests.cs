using Vintagestory.API.MathTools;
using Xunit;
using Zaldaryon.Pharos.Server;

namespace Zaldaryon.Pharos.Tests.Server;

public sealed class AccessorContractTests
{
    [Fact]
    public void Positions_SameNonzeroDimension_PreservesOffsets()
    {
        BlockPos min = new(20, 30, 40, 2);
        BlockPos max = new(21, 30, 41, 2);
        BlockPos[] cells = AccessorContract.Positions(min, max);
        Assert.Equal(4, cells.Length);
        Assert.All(cells, cell => Assert.Equal(2, cell.dimension));
        Assert.Equal(max, cells[^1]);
        Assert.Throws<ArgumentOutOfRangeException>(() => AccessorContract.Positions(min, new BlockPos(max.X, max.Y, max.Z, 1)));
    }

    [Fact]
    public void Diff_SameNameAcrossStorageLocations_SeparatesKindsAndChanges()
    {
        var before = new WorldDataSnapshot(new()
        {
            [(WorldDataKind.Chunk, 1, 2, 3, "x")] = [1],
            [(WorldDataKind.Region, 0, 0, 0, "x")] = [],
            [(WorldDataKind.Save, 0, 0, 0, "y")] = [9],
        });
        var after = new WorldDataSnapshot(new()
        {
            [(WorldDataKind.Chunk, 1, 2, 3, "x")] = [],
            [(WorldDataKind.Save, 0, 0, 0, "y")] = [9],
            [(WorldDataKind.MapChunk, 1, 0, 3, "x")] = [2],
        });
        WorldDataDiff diff = WorldData.Diff(before, after);
        Assert.Equal(WorldDataKind.Chunk, Assert.Single(diff.Changed).Kind);
        Assert.Equal(WorldDataKind.Region, Assert.Single(diff.Removed).Kind);
        Assert.Equal(WorldDataKind.MapChunk, Assert.Single(diff.Added).Kind);
        Assert.Equal("x", Assert.Single(diff.ChangedKeys));
    }
}
