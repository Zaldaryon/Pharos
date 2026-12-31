using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Zaldaryon.Pharos.Server;

namespace Zaldaryon.Pharos.Tests.Server;

public sealed class StructureHarnessTests
{
    [Theory]
    [InlineData("mod:watchtower.json/mod:region/tower", "mod:region/tower")]
    [InlineData("mod:watchtower.json/region/tower", "mod:region/tower")]
    [InlineData("refinery/shaft", "refinery/shaft")]
    [InlineData("/settlement", "settlement")]
    public void RecordsKeepNativeCodeAndCopyBounds(string nativeCode, string code)
    {
        var original = new GeneratedStructure { Code = nativeCode, Group = "fixture", Location = new Cuboidi(1, 2, 3, 4, 5, 6) };
        var record = new StructureRecord(original, false);
        Assert.Equal(nativeCode, record.NativeCode);
        Assert.Equal(code, record.Code);
        original.Location.X1 = 50;
        record.Bounds.X1 = 60;
        Assert.Equal(1, record.Bounds.X1);
    }

    [Fact]
    public void DistributionCountsQuantitiesAndOccurrencesSeparately()
    {
        var item = new Item { Code = new AssetLocation("fixture:coin") };
        int roll = 0;
        LootDistribution result = StructureLootDriver.Sample(3, () => roll++ switch
        {
            0 => [new ItemStack(item, 2), new ItemStack(item, 4)],
            1 => [],
            _ => [new ItemStack(item, 1)]
        }, stack => stack.StackSize * 2);
        LootCount count = Assert.Single(result.Counts);
        Assert.Equal("fixture:coin", count.Code);
        Assert.Equal(7L, count.Quantity);
        Assert.Equal(2, count.Occurrences);
        Assert.Equal(1, result.EmptyRolls);
        Assert.Equal(14d, result.TotalValue);
    }
}
