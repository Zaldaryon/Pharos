using Vintagestory.API.MathTools;
using Zaldaryon.Pharos.Assertions;
using Zaldaryon.Pharos.Server;
using Xunit;

namespace Zaldaryon.Pharos.Tests.Server;

public sealed class VoxelShapeTests
{
    [Fact]
    public void Layers_MapsColumnsToXRowsToZAndLayersToY()
    {
        VoxelShape shape = VoxelShape.Layers(["...", "..#"], ["#"]);

        Assert.Equal(VoxelShape.Of(new Vec3i(2, 0, 1), new Vec3i(0, 1, 0)), shape);
    }

    [Fact]
    public void Layers_RefusesWhatDoesNotFitABlock()
    {
        Assert.Throws<ArgumentException>(() => VoxelShape.Layers([new string('#', 17)]));
        Assert.Throws<ArgumentException>(() => VoxelShape.Layers(["##", "#"]));
        Assert.Throws<ArgumentException>(() => VoxelShape.Layers(["x"]));
        Assert.Throws<ArgumentException>(() => VoxelShape.Layers(Enumerable.Repeat(new[] { "#" }, 17).ToArray()));
        Assert.Throws<ArgumentOutOfRangeException>(() => VoxelShape.Box(0, 0, 0, 16, 0, 0));
    }

    [Fact]
    public void Rotate_TurnsClockwiseSeenFromAboveAndFourTurnsIsTheSameShape()
    {
        VoxelShape east = VoxelShape.Of(new Vec3i(15, 3, 0));

        Assert.Equal(VoxelShape.Of(new Vec3i(15, 3, 15)), VoxelShape.Rotate(east, 1));
        Assert.Equal(VoxelShape.Rotate(east, 3), VoxelShape.Rotate(east, -1));
        Assert.Equal(east, VoxelShape.Rotate(east, 4));
    }

    [Fact]
    public void SameVoxels_ReportsWhereTheShapesDiffer()
    {
        VoxelShape one = VoxelShape.Box(0, 0, 0, 1, 0, 0);

        PharosAssert.SameVoxels(one, one);
        PharosAssertException differs = Assert.Throws<PharosAssertException>(() => PharosAssert.SameVoxels(one, VoxelShape.Box(0, 0, 0, 0, 0, 0)));

        Assert.Contains("(1, 0, 0): expected a voxel, found empty", differs.Message, StringComparison.Ordinal);
    }
}
