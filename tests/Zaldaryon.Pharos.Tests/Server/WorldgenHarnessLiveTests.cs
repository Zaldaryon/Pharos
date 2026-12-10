using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Xunit;
using Zaldaryon.Pharos.Metrics;
using Zaldaryon.Pharos.Server;
using Zaldaryon.Pharos.XUnit;
using PharosMetrics = Zaldaryon.Pharos.Metrics.Metrics;

namespace Zaldaryon.Pharos.Tests.Server;

/// <summary>Live server tests for Worldgen harness: regeneration, pass tracing, attribution, feature search, hashing, and goldens.</summary>
[Collection("Sequential")]
[Trait(PharosTraits.Category, PharosTraits.Live)]
[ServerWorld(seed: 12345, Isolation = Isolation.Restart)]
[ServerMods("TestMods/pharosworldmod")]
public sealed class WorldgenHarnessLiveTests : ServerScenarioBase
{
    private const string ModId = "pharosworldmod";
    private const string MarkerCode = "pharosworldmod:worldmarker";

    [ServerScenario]
    public async Task Generate_Trace_Attribute_Find_Hash_AndGolden_WorkEndToEnd()
    {
        Assert.NotNull(Server.Api.ModLoader.GetMod(ModId));
        (int cx, int cz) = PickRemoteColumn();
        WorldgenArea area = Server.Worldgen.Area(cx, cz, cx + 1, cz);

        // Trace passes and regenerate columns from scratch.
        using (PassTrace trace = Server.Worldgen.TracePasses())
        {
            await Server.Worldgen.GenerateAsync(area);

            Assert.Contains(trace.Calls, call =>
                call.Mod == ModId && call.Pass == EnumWorldGenPass.Terrain);
            Assert.Contains(trace.Calls, call =>
                call.Mod == ModId && call.Pass == EnumWorldGenPass.Vegetation);

            BlockPos markerPos = new(cx * GlobalConstants.ChunkSize + 5, 2, cz * GlobalConstants.ChunkSize + 5, 0);
            BlockAttribution? fromTrace = trace.Attribute(markerPos);
            Assert.NotNull(fromTrace);
            Assert.Equal(ModId, fromTrace!.Mod);
            Assert.Equal(EnumWorldGenPass.Vegetation, fromTrace.Pass);
            Assert.EndsWith(".OnVegetation", fromTrace.Handler, StringComparison.Ordinal);
            Assert.Equal(WorldgenHashLayers.Blocks, fromTrace.Layer);

            Assert.Equal(fromTrace, Server.Worldgen.Attribute(markerPos));
        }

        // Feature discovery and metrics publishing.
        FindResult markers = Server.Worldgen.Find("pharosworldmod:world*", area);
        Assert.Equal(2, markers.Count);
        Assert.Equal(2, markers.Positions.Count);
        Assert.Equal(2, markers.CountsByCode[MarkerCode]);
        Assert.Equal(1.0, markers.DensityPerColumn, 9);

        markers.Publish("world_markers");
        IReadOnlyDictionary<string, MetricSeries> metrics = PharosMetrics.Current!.Snapshot();
        Assert.Contains("worldgen.feature.world_markers.count", metrics.Keys);
        Assert.Contains("worldgen.feature.world_markers.per_column", metrics.Keys);

        // Column hash determinism across regeneration.
        WorldgenAreaHash firstHash = Server.Worldgen.Hash(area, WorldgenHashLayers.All);
        await Server.Worldgen.GenerateAsync(area);
        WorldgenAreaHash regenHash = Server.Worldgen.Hash(area, WorldgenHashLayers.All);
        Assert.Equal(firstHash.Hash, regenHash.Hash);

        // Golden update, match, and mismatch pinpointing column + Y range.
        string tempDir = Path.Combine(Path.GetTempPath(), "pharos-wg-live-" + Guid.NewGuid().ToString("N"));
        string goldenPath = Path.Combine(tempDir, "wg-12345.json");
        try
        {
            WorldgenGolden.UpdateOverride = true;
            WorldgenGolden.Assert(Server, area, goldenPath);
            Assert.True(File.Exists(goldenPath));

            WorldgenGolden.UpdateOverride = false;
            WorldgenGolden.Assert(Server, area, goldenPath);

            // Mutate a block in subchunk Y=0 (0..31) of the second column and verify mismatch pinpointing.
            Server.RunOnGameThread(() =>
            {
                Block granite = Server.Api.World.GetBlock(new AssetLocation("game:rock-granite"))!;
                Server.Api.World.BlockAccessor.SetBlock(
                    granite.BlockId,
                    new BlockPos((cx + 1) * GlobalConstants.ChunkSize + 1, 10, cz * GlobalConstants.ChunkSize + 1, 0));
            });

            WorldgenGoldenMismatchException mismatch = Assert.Throws<WorldgenGoldenMismatchException>(
                () => WorldgenGolden.Assert(Server, area, goldenPath));
            Assert.Equal(cx + 1, mismatch.Diff.FirstDifference!.ChunkX);
            Assert.Equal(cz, mismatch.Diff.FirstDifference.ChunkZ);
            Assert.Equal([(0, 31)], mismatch.Diff.FirstDifference.DifferingYRanges);
        }
        finally
        {
            WorldgenGolden.UpdateOverride = null;
            if (Directory.Exists(tempDir))
            {
                try { Directory.Delete(tempDir, recursive: true); }
                catch (IOException) { }
            }
        }
    }

    private (int ChunkX, int ChunkZ) PickRemoteColumn() => Server.RunOnGameThread(() =>
    {
        int sizeX = Server.Api.WorldManager.MapSizeX / GlobalConstants.ChunkSize;
        int sizeZ = Server.Api.WorldManager.MapSizeZ / GlobalConstants.ChunkSize;
        int spawnX = (int)Server.Api.World.DefaultSpawnPosition.X / GlobalConstants.ChunkSize;
        int spawnZ = (int)Server.Api.World.DefaultSpawnPosition.Z / GlobalConstants.ChunkSize;

        for (int x = 2; x + 2 < sizeX; x += 2)
        {
            for (int z = 2; z + 2 < sizeZ; z += 2)
            {
                if (Math.Abs(x - spawnX) >= 4 || Math.Abs(z - spawnZ) >= 4)
                {
                    return (x, z);
                }
            }
        }

        return (2, 2);
    });
}
