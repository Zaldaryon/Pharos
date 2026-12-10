using System.Diagnostics;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Xunit;
using Zaldaryon.Pharos.Metrics;
using Zaldaryon.Pharos.Server;

namespace Zaldaryon.Pharos.Tests.Server;

/// <summary>Unit tests for worldgen areas, wildcard matching, hashing models, pass traces, and golden diffs.</summary>
public sealed class WorldgenHarnessTests
{
    [Fact]
    public void WorldgenArea_NormalizesReversedCoordinates_AndEnumeratesRowMajor()
    {
        WorldgenArea area = new(3, 5, 1, 4);

        Assert.Equal(1, area.MinX);
        Assert.Equal(3, area.MaxX);
        Assert.Equal(4, area.MinZ);
        Assert.Equal(5, area.MaxZ);
        Assert.Equal(3, area.Width);
        Assert.Equal(2, area.Depth);
        Assert.Equal(6, area.ColumnCount);
        Assert.True(area.ContainsColumn(2, 4));
        Assert.False(area.ContainsColumn(0, 4));

        Assert.Equal(
            [(1, 4), (1, 5), (2, 4), (2, 5), (3, 4), (3, 5)],
            area.EnumerateColumns().ToArray());
    }

    [Fact]
    public void WorldgenArea_ExtremeCoordinates_DoNotOverflow()
    {
        WorldgenArea area = new(int.MinValue, int.MinValue, int.MaxValue, int.MaxValue);

        Assert.Equal((long)int.MaxValue - int.MinValue + 1, area.Width);
        Assert.Equal((long)int.MaxValue - int.MinValue + 1, area.Depth);
        Assert.Equal(long.MaxValue, area.ColumnCount);
    }

    [Theory]
    [InlineData("mymod:ore-*", "mymod:ore-copper-granite", true)]
    [InlineData("mymod:ore-*", "MYMOD:ORE-TIN", true)]
    [InlineData("ore-*", "game:ore-nativecopper-granite", true)]
    [InlineData("game:rock-?????", "game:rock-shale", true)]
    [InlineData("game:rock-?????", "game:rock-granite", false)]
    [InlineData("mymod:ore-*", "game:ore-copper", false)]
    [InlineData("*", "game:air", true)]
    [InlineData("", "", true)]
    [InlineData("", "game:air", false)]
    public void WildcardMatcher_MatchesAssetCodes(string pattern, string code, bool expected)
    {
        Assert.Equal(expected, WildcardMatcher.MatchesBlockCode(pattern, code));
    }

    [Fact]
    public void WildcardMatcher_AdversarialPattern_CompletesInLinearTime()
    {
        string pattern = "a*a*a*a*a*a*a*a*a*a*a*a*a*a*b";
        string text = new('a', 5000);

        Stopwatch sw = Stopwatch.StartNew();
        bool matched = WildcardMatcher.Match(pattern, text);
        sw.Stop();

        Assert.False(matched);
        // Generous ceiling to catch exponential regex-style blowup without flaking on busy CI runners.
        Assert.True(sw.ElapsedMilliseconds < 5000);
    }

    [Fact]
    public void FindResult_ComputesDensity_AndPublishesSanitizedExactMetrics()
    {
        WorldgenArea area = new(0, 0, 1, 1);
        FindResult result = new(
            "mymod:ore-*",
            area,
            count: 20,
            positions: [new BlockPos(1, 2, 3, 0)],
            countsByCode: new Dictionary<string, int> { ["mymod:ore-copper"] = 20 });

        Assert.Equal(5.0, result.DensityPerColumn, 9);

        IReadOnlyList<MetricReading> readings = result.Metrics();
        Assert.Equal(2, readings.Count);
        Assert.Equal("worldgen.feature.mymod_ore.count", readings[0].Name);
        Assert.Equal(20, readings[0].Value);
        Assert.Equal(MetricClock.Exact, readings[0].Clock);
        Assert.Equal("worldgen.feature.mymod_ore.per_column", readings[1].Name);
        Assert.Equal(5.0, readings[1].Value);
        Assert.Equal(MetricClock.Exact, readings[1].Clock);

        IReadOnlyList<MetricReading> custom = result.Metrics("copper-ores");
        Assert.Equal("worldgen.feature.copper_ores.count", custom[0].Name);
    }

    [Fact]
    public void WorldgenGolden_Compare_ReportsFirstDifferingColumnAndMergedYRanges()
    {
        WorldgenArea area = new(0, 0, 1, 0);
        WorldgenColumnHash col0 = new(0, 0, WorldgenHashLayers.Blocks, 111UL,
        [
            new WorldgenSubchunkHash(0, 1UL),
            new WorldgenSubchunkHash(1, 2UL),
            new WorldgenSubchunkHash(2, 3UL),
            new WorldgenSubchunkHash(3, 4UL),
        ]);
        WorldgenColumnHash col1Expected = new(1, 0, WorldgenHashLayers.Blocks, 222UL,
        [
            new WorldgenSubchunkHash(0, 10UL),
            new WorldgenSubchunkHash(1, 20UL),
            new WorldgenSubchunkHash(2, 30UL),
            new WorldgenSubchunkHash(3, 40UL),
        ]);
        WorldgenColumnHash col1Actual = new(1, 0, WorldgenHashLayers.Blocks, 999UL,
        [
            new WorldgenSubchunkHash(0, 10UL),
            new WorldgenSubchunkHash(1, 21UL),
            new WorldgenSubchunkHash(2, 31UL),
            new WorldgenSubchunkHash(3, 40UL),
        ]);

        WorldgenAreaHash expected = new(area, WorldgenHashLayers.Blocks, [col0, col1Expected]);
        WorldgenAreaHash actual = new(area, WorldgenHashLayers.Blocks, [col0, col1Actual]);

        WorldgenGoldenDiff diff = WorldgenGolden.Compare(expected, actual);

        Assert.False(diff.IsMatch);
        Assert.Single(diff.DifferingColumns);
        Assert.Equal(1, diff.FirstDifference!.ChunkX);
        Assert.Equal(0, diff.FirstDifference.ChunkZ);
        Assert.Equal([(32, 95)], diff.FirstDifference.DifferingYRanges);
        Assert.Equal("Y 32..95", diff.FirstDifference.FormattedYRanges);
    }

    [Fact]
    public void WorldgenGolden_AssertHash_RoundTripsUpdatesAndDetectsMismatches()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "pharos-wg-golden-" + Guid.NewGuid().ToString("N"));
        string goldenPath = Path.Combine(tempDir, "wg-12345.json");
        WorldgenArea area = new(0, 0, 0, 0);
        WorldgenAreaHash original = new(area, WorldgenHashLayers.Blocks,
        [
            new WorldgenColumnHash(0, 0, WorldgenHashLayers.Blocks, 0x123456789ABCDEF0UL,
            [
                new WorldgenSubchunkHash(0, 0x1111UL),
                new WorldgenSubchunkHash(1, 0x2222UL),
            ]),
        ]);
        WorldgenAreaHash changed = new(area, WorldgenHashLayers.Blocks,
        [
            new WorldgenColumnHash(0, 0, WorldgenHashLayers.Blocks, 0x0FEDCBA987654321UL,
            [
                new WorldgenSubchunkHash(0, 0x1111UL),
                new WorldgenSubchunkHash(1, 0x9999UL),
            ]),
        ]);

        try
        {
            WorldgenGolden.UpdateOverride = false;
            InvalidOperationException missing = Assert.Throws<InvalidOperationException>(
                () => WorldgenGolden.AssertHash(original, goldenPath));
            Assert.Contains("does not exist", missing.Message, StringComparison.Ordinal);

            WorldgenGolden.UpdateOverride = true;
            WorldgenGolden.AssertHash(original, goldenPath);
            Assert.True(File.Exists(goldenPath));

            WorldgenGolden.UpdateOverride = false;
            WorldgenGolden.AssertHash(original, goldenPath);

            WorldgenGoldenMismatchException ex = Assert.Throws<WorldgenGoldenMismatchException>(
                () => WorldgenGolden.AssertHash(changed, goldenPath));
            Assert.Contains("column (0,0)", ex.Message, StringComparison.Ordinal);
            Assert.Contains("Y 32..63", ex.Message, StringComparison.Ordinal);
            Assert.Equal([(32, 63)], ex.Diff.FirstDifference!.DifferingYRanges);
        }
        finally
        {
            WorldgenGolden.UpdateOverride = null;
            TryDeleteDirectory(tempDir);
        }
    }

    [Fact]
    public void WorldgenGolden_RejectsPathTraversal_MalformedJson_AndMismatchedMetadata()
    {
        WorldgenArea area = new(0, 0, 0, 0);
        WorldgenAreaHash hash = new(area, WorldgenHashLayers.Blocks,
        [
            new WorldgenColumnHash(0, 0, WorldgenHashLayers.Blocks, 1UL, [new WorldgenSubchunkHash(0, 1UL)]),
        ]);

        ArgumentException traversal = Assert.Throws<ArgumentException>(
            () => WorldgenGolden.AssertHash(hash, "../escape.json"));
        Assert.Contains("traversal", traversal.Message, StringComparison.Ordinal);

        string tempDir = Path.Combine(Path.GetTempPath(), "pharos-wg-bad-" + Guid.NewGuid().ToString("N"));
        string badJsonPath = Path.Combine(tempDir, "bad.json");
        string badVersionPath = Path.Combine(tempDir, "bad-version.json");
        try
        {
            Directory.CreateDirectory(tempDir);
            WorldgenGolden.UpdateOverride = false;

            File.WriteAllText(badJsonPath, "{ not valid json");
            InvalidOperationException malformed = Assert.Throws<InvalidOperationException>(
                () => WorldgenGolden.AssertHash(hash, badJsonPath));
            Assert.Contains("invalid JSON", malformed.Message, StringComparison.Ordinal);

            File.WriteAllText(badVersionPath, "{\"version\": 99, \"layers\": \"Blocks\", \"area\": {\"minX\":0,\"minZ\":0,\"maxX\":0,\"maxZ\":0}, \"columns\": []}");
            InvalidOperationException wrongVersion = Assert.Throws<InvalidOperationException>(
                () => WorldgenGolden.AssertHash(hash, badVersionPath));
            Assert.Contains("schema version 99", wrongVersion.Message, StringComparison.Ordinal);
        }
        finally
        {
            WorldgenGolden.UpdateOverride = null;
            TryDeleteDirectory(tempDir);
        }
    }

    [Fact]
    public void PassTrace_EnforcesAttributionCap_AndDoubleDisposeIsIdempotent()
    {
        int disposeCount = 0;
        PassTrace trace = new(host: null, _ => disposeCount++, maxAttributions: 2);
        PassTrace.ActiveHandlerFrame frame = new(trace, EnumWorldGenPass.Vegetation, "vegetation", "MyMod.OnVeg", "mymod");

        trace.RecordWrite(1, 2, 3, 10, WorldgenHashLayers.Blocks, frame);
        trace.RecordWrite(4, 5, 6, 11, WorldgenHashLayers.Blocks, frame);
        trace.RecordWrite(7, 8, 9, 12, WorldgenHashLayers.Blocks, frame);
        trace.RecordWrite(1, 2, 3, 13, WorldgenHashLayers.Blocks, frame);

        Assert.Equal(2, trace.AttributedPositionCount);
        Assert.True(trace.AttributionCapReached);
        Assert.Equal(13, trace.Attribute(new BlockPos(1, 2, 3, 0))!.BlockId);
        Assert.Null(trace.Attribute(new BlockPos(7, 8, 9, 0)));

        trace.Dispose();
        trace.Dispose();
        Assert.True(trace.IsDisposed);
        Assert.Equal(1, disposeCount);
    }

    private static void TryDeleteDirectory(string path)
    {
        if (!Directory.Exists(path)) return;
        try { Directory.Delete(path, recursive: true); }
        catch (IOException) { }
    }
}
