using Xunit;
using Zaldaryon.Pharos.Server;

namespace Zaldaryon.Pharos.Tests.Server;

public sealed class TestPlotGridTests
{
    [Fact]
    public void FindFreeSlot_AlignsPaddingToChunkColumns()
    {
        TestPlotSlot? slot = TestPlotGrid.FindFreeSlot(64, 64, 28, 28, [], new HashSet<(int X, int Z)>());

        Assert.Equal(new TestPlotSlot(0, 0, 32, 32), slot);
    }

    [Fact]
    public void FindFreeSlot_UsesAnEdgeTouchingChunkRangeForTheNextPlot()
    {
        TestPlotSlot occupied = new(0, 0, 32, 32);

        TestPlotSlot? slot = TestPlotGrid.FindFreeSlot(64, 32, 8, 8, [occupied], new HashSet<(int X, int Z)>());

        Assert.Equal(new TestPlotSlot(32, 0, 32, 32), slot);
    }

    [Fact]
    public void FindFreeSlot_SkipsTheConnectedPlayersChunkColumn()
    {
        TestPlotSlot? slot = TestPlotGrid.FindFreeSlot(
            64,
            32,
            8,
            8,
            [],
            new HashSet<(int X, int Z)> { (0, 0) });

        Assert.Equal(new TestPlotSlot(32, 0, 32, 32), slot);
    }

    [Fact]
    public void FindFreeSlot_ReturnsNullWhenEveryChunkColumnIsUnavailable()
    {
        TestPlotSlot? slot = TestPlotGrid.FindFreeSlot(
            32,
            32,
            8,
            8,
            [],
            new HashSet<(int X, int Z)> { (0, 0) });

        Assert.Null(slot);
    }

    [Theory]
    [InlineData(0, 8)]
    [InlineData(8, 0)]
    [InlineData(-1, 8)]
    [InlineData(8, -1)]
    public void FindFreeSlot_RejectsNonPositiveDimensions(int width, int length)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            TestPlotGrid.FindFreeSlot(64, 64, width, length, [], new HashSet<(int X, int Z)>()));
    }

    [Fact]
    public void FindFreeSlot_RejectsAPlotThatCannotFitInsideTheWorld()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            TestPlotGrid.FindFreeSlot(32, 32, 29, 8, [], new HashSet<(int X, int Z)>()));
    }

    [Fact]
    public void FindFreeSlot_RejectsAPlotThatExceedsTheChunkColumnLoadLimit()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            TestPlotGrid.FindFreeSlot(4096, 4096, 2048, 2048, [], new HashSet<(int X, int Z)>()));
    }
}
