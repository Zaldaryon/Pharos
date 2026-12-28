using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Zaldaryon.Pharos.Assertions;
using Zaldaryon.Pharos.Bootstrap;
using Zaldaryon.Pharos.Core;
using Zaldaryon.Pharos.Inspection;
using Zaldaryon.Pharos.XUnit;

namespace Zaldaryon.Pharos.Tests.Inspection;

public sealed class TessellationTests
{
    [Theory]
    [InlineData(0, 1024, false)]
    [InlineData(0, 1023, true)]
    [InlineData(1, 10000, false)]
    [InlineData(1, 9999, true)]
    [InlineData(2, 6400, true)]
    [InlineData(3, 6400, false)]
    [InlineData(3, 6401, true)]
    public void LodPools_UseDistinctNativeRangeBoundaries(int pool, double distanceSquared, bool visible)
    {
        // Near bias 0.1 yields 100; the nearby pool includes the additional chunk radius.
        // A nonzero tiny near bias tests the strict comparison at its exact boundary.
        float near = pool == 0 ? float.Epsilon : 100;
        Assert.Equal(visible, TessellationInspector.LodPoolAtDistance(pool, distanceSquared, 10000, near, 6400));
    }

    [Fact]
    public void MissingAtlasAsset_CanComeFromAnotherDomain()
    {
        var assets = new HashSet<string> { "other:block/failing" };
        Assert.True(ShapeSweep.RefersToMissingTexture("Texture asset 'other:textures/block/failing.png' not found (defined in other).", assets));
        Assert.False(ShapeSweep.RefersToMissingTexture("Texture asset 'other:textures/block/failing2.png' not found (defined in other).", assets));
    }

    [Fact]
    public void LodBias_GeneratesRowsAndRejectsInvalidNumbers()
    {
        var method = typeof(TessellationTests).GetMethod(nameof(LodBias_GeneratesRowsAndRejectsInvalidNumbers))!;
        Assert.Equal([0.2f, 1f], new LodBiasAttribute(0.2f, 1f).GetData(method).Select(row => Assert.IsType<float>(Assert.Single(row))));
        Assert.Throws<ArgumentException>(() => new LodBiasAttribute(float.NaN).GetData(method).ToArray());
    }
}

[Collection("Sequential")]
[ServerMods(FromProject = "../../../TestMods/pharoshookmod/PharosHookMod.csproj")]
#if DEBUG
[ClientMods("../../../TestMods/pharoshookmod/bin/Debug/net10.0")]
#else
[ClientMods("../../../TestMods/pharoshookmod/bin/Release/net10.0")]
#endif
public sealed class LiveTessellationTests : ClientServerScenarioBase
{
    private const string HookBlock = "pharoshookmod:hookblock";
    protected override HeadlessClientOptions ClientOptions => new()
    {
        BootMode = ClientBootMode.Engine, Width = 640, Height = 360
    };

    [ClientServerScenario]
    public async Task MeshAt_CapturesNativeGeometryCallbacksAndFreshReplacement()
    {
        BlockPos position = Client!.RunOnClientThread(() => Client.Client.EntityPlayer.Pos.AsBlockPos.AddCopy(2, 3, 0));
        SetBlock(position, HookBlock);
        await WaitStepUntilAsync(() => Client.RunOnClientThread(() =>
            Client.Client.api.World.BlockAccessor.GetBlockEntity(position) != null), maxFrames: 600);
        await Client.Tessellation.WaitForRetessellationAsync(position);
        var mesh = Client.Tessellation.MeshAt(position);
        Assert.Equal(position, mesh.Position);
        Assert.True(mesh.VertexCount > 0);
        Assert.True(mesh.IndexCount > 0);
        Assert.Equal(EnumChunkRenderPass.Opaque, mesh.RenderPass);
        Assert.Same(mesh.Calls, mesh.Probe.Calls);
        Assert.All(mesh.Parts, part =>
        {
            Assert.Equal(HookBlock, part.BlockCode);
            Assert.Equal(part.Vertices.Count, part.Uv.Count);
            Assert.Equal(part.Vertices.Count, part.ColorMapData.Count);
            Assert.All(part.Indices, index => Assert.InRange(index, 0, part.Vertices.Count - 1));
        });
        Assert.Contains(mesh.Textures, texture => texture.Contains("granite1", StringComparison.Ordinal));
        Assert.Contains(mesh.Calls, call => call.DeclaringType.EndsWith("PharosHookBlockEntity", StringComparison.Ordinal) && call.OffThread);
        Assert.Contains(mesh.Calls, call => call.DeclaringType.EndsWith("PharosHookBehavior", StringComparison.Ordinal) && call.OffThread);
        Assert.All(mesh.Calls, call => Assert.Null(call.Exception));

        Client.RunOnClientThread(() =>
        {
            BlockEntity entity = Client.Client.api.World.BlockAccessor.GetBlockEntity(position)!;
            entity.GetType().GetField("UseCustomTessellation")!.SetValue(entity, true);
        });
        await Client.Tessellation.WaitForRetessellationAsync(position);
        BlockTessellationSnapshot custom = Client.Tessellation.MeshAt(position);
        Assert.True(custom.Version > mesh.Version);
        Assert.NotEmpty(custom.Parts);
        Assert.All(custom.Parts, part => Assert.Equal(EnumLodPool.FarDistanceOnly, part.LodPool));
        Assert.Contains(custom.Calls, call => call.DeclaringType.EndsWith("PharosHookBlockEntity", StringComparison.Ordinal) && call.Handled == true);
        Assert.Contains(custom.Parts.SelectMany(part => part.ColorMapData),
            packed => new ColorMapData(packed).ClimateMapIndex == 2 && new ColorMapData(packed).SeasonMapIndex == 3);

        Client.RunOnClientThread(() =>
        {
            BlockEntity entity = Client.Client.api.World.BlockAccessor.GetBlockEntity(position)!;
            entity.GetType().GetField("ThrowOnTessellation")!.SetValue(entity, true);
        });
        await Client.Tessellation.WaitForRetessellationAsync(position);
        BlockTessellationSnapshot throwing = Client.Tessellation.MeshAt(position);
        Assert.True(throwing.Version > custom.Version);
        Assert.Contains(throwing.Calls, call => call.Exception?.Contains("pharos test tessellation marker", StringComparison.Ordinal) == true);
        Assert.True(throwing.VertexCount > 0, "The native fallback mesh should survive the callback exception.");

        SetBlock(position, 0);
        await WaitStepUntilAsync(() => Client.RunOnClientThread(() =>
            Client.Client.api.World.BlockAccessor.GetBlock(position).Id == 0), maxFrames: 600);
        await Client.Tessellation.WaitForRetessellationAsync(position);
        var empty = Client.Tessellation.MeshAt(position);
        Assert.True(empty.Version > throwing.Version);
        Assert.Empty(empty.Parts);
        Assert.Empty(empty.Calls);
        Assert.True(mesh.VertexCount > 0, "The old immutable snapshot must not alias the reused mesh buffers.");

        // Cancel before a request, then prove a separate capture can still run at a chunk edge.
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            Client.Tessellation.WaitForRetessellationAsync(position, ct: cancelled.Token));
        BlockPos edge = position.Copy();
        edge.X = (edge.X & ~31) + 31;
        SetBlock(edge, HookBlock);
        await WaitStepUntilAsync(() => Client.RunOnClientThread(() =>
            Client.Client.api.World.BlockAccessor.GetBlockEntity(edge) != null), maxFrames: 600);
        await Client.Tessellation.WaitForRetessellationAsync(edge);
        var edgeMesh = Client.Tessellation.MeshAt(edge);
        Assert.True(edgeMesh.Version > empty.Version);
        Assert.Equal(edge, edgeMesh.Position);
        Assert.NotEmpty(edgeMesh.Parts);
    }

    [ClientServerScenario]
    public async Task ShapeReport_UsesRegisteredModelsAndNativeAtlas()
    {
        ShapeReport report = await Client!.Tessellation.ShapeReportAsync("pharoshookmod");
        Assert.Contains(report.Models, model => model.Collectible == HookBlock && model.VertexCount > 0 && model.Elements.Count > 0);
        Assert.Contains(report.Models.SelectMany(model => model.Faces), face => face.Texture.AssetCodes.Any(code =>
            code.Contains("granite1", StringComparison.Ordinal)));
        Assert.Contains(report.Models, model => model.Collectible == "pharoshookmod:tessshape" &&
            model.Role.Contains("alternate", StringComparison.Ordinal) && model.Shape == "pharoshookmod:item/tessshapealt" && model.VertexCount > 0);
        Assert.Contains(report.Models, model => model.Collectible == "pharoshookmod:tessshape" &&
            model.Role.Contains("overlay", StringComparison.Ordinal) && model.Shape == "pharoshookmod:item/tessshapeoverlay" && model.VertexCount > 0);
        Assert.Contains(report.Models, model => model.Collectible == "pharoshookmod:tessvoxel" && model.VertexCount > 0);
        PharosAssert.NoMissingShapes(report);
        PharosAssert.NoMissingTextures(report);

        // A registered item can refer to an absent cache entry after a mod's runtime change.
        // The report must not silently accept the fallback mesh or the item as shapeless.
        Item item = Client.RunOnClientThread(() => Client.Client.api.World.GetItem(new AssetLocation("pharoshookmod:tessshape")));
        CompositeShape old = Client.RunOnClientThread(() => item.Shape);
        try
        {
            Client.RunOnClientThread(() => item.Shape = new CompositeShape { Base = new AssetLocation("pharoshookmod:item/does-not-exist") });
            ShapeReport missing = await Client.Tessellation.ShapeReportAsync("pharoshookmod");
            Assert.Contains(missing.MissingShapes, model => model.Collectible == item.Code.ToString() && model.MissingShape);
            Assert.Throws<PharosAssertException>(() => PharosAssert.NoMissingShapes(missing));
        }
        finally { Client.RunOnClientThread(() => item.Shape = old); }

        CompositeTexture original = Client.RunOnClientThread(() => item.Textures["body"]);
        try
        {
            // Force the actual baked lookup to the atlas unknown slot without changing shared texture objects.
            Client.RunOnClientThread(() => item.Textures.Remove("body"));
            ShapeReport missingTexture = await Client.Tessellation.ShapeReportAsync("pharoshookmod");
            Assert.Contains(missingTexture.MissingTextures, model => model.Collectible == item.Code.ToString());
            Assert.Throws<PharosAssertException>(() => PharosAssert.NoMissingTextures(missingTexture));
        }
        finally { Client.RunOnClientThread(() => item.Textures["body"] = original); }
    }

    [ClientServerTheory]
    [LodBias(0.2f, 1f)]
    public async Task MeshAtDistance_SelectsNativeLodPools(float bias)
    {
        using IDisposable restore = Client!.Settings.Apply(ClientSettingsProfile.Of("lod",
            ("viewDistance", 128), ("lodBias", bias), ("lodBiasFar", bias)));
        BlockPos position = Client.RunOnClientThread(() => Client.Client.EntityPlayer.Pos.AsBlockPos.AddCopy(3, 3, 0));
        SetBlock(position, HookBlock);
        await WaitStepUntilAsync(() => Client.RunOnClientThread(() =>
            Client.Client.api.World.BlockAccessor.GetBlockEntity(position) != null), maxFrames: 600);
        await Client.Tessellation.WaitForRetessellationAsync(position);
        var full = Client.Tessellation.MeshAt(position);
        Assert.NotEmpty(full.Parts);
        var near = Client.Tessellation.MeshAt(position, 0);
        Assert.Equal(full.Version, near.Version);
        Assert.NotEmpty(near.Parts);
        Assert.DoesNotContain(near.Parts, part => part.LodPool == EnumLodPool.FarDistanceOnly);
        Assert.Empty(Client.Tessellation.MeshAt(position, 10000).Parts.Where(part => part.LodPool != EnumLodPool.EverywhereExceptFar));
        var thresholds = Client.RunOnClientThread(() =>
        {
            var culler = Client.Client.frustumCuller;
            return (Near: culler.lod0BiasSq, Far: culler.lod2BiasSq, View: culler.ViewDistanceSq);
        });
        Assert.Equal(Math.Pow(128 * bias, 2), thresholds.Near, 2);
        Assert.Equal(Math.Pow(128 * bias, 2), thresholds.Far, 2);
        Client.RunOnClientThread(() =>
        {
            BlockEntity entity = Client.Client.api.World.BlockAccessor.GetBlockEntity(position)!;
            entity.GetType().GetField("UseCustomTessellation")!.SetValue(entity, true);
        });
        await Client.Tessellation.WaitForRetessellationAsync(position);
        Assert.Equal([EnumLodPool.FarDistanceOnly], Client.Tessellation.MeshAt(position).LodPools);
        Assert.Empty(Client.Tessellation.MeshAt(position, 0).Parts);
        double distance = (Math.Sqrt(thresholds.Far) + Math.Sqrt(thresholds.View)) / 2;
        if (thresholds.Far < thresholds.View)
            Assert.Equal([EnumLodPool.FarDistanceOnly], Client.Tessellation.MeshAt(position, distance).LodPools);
        else
            Assert.Empty(Client.Tessellation.MeshAt(position, distance).Parts);
    }
}
