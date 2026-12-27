using OpenTK.Graphics.OpenGL;
using Vintagestory.API.Client;
using Xunit;
using Zaldaryon.Pharos.Assertions;
using Zaldaryon.Pharos.Bootstrap;
using Zaldaryon.Pharos.Core;
using Zaldaryon.Pharos.Graphics;
using Zaldaryon.Pharos.Inspection;
using Zaldaryon.Pharos.Memory;
using Zaldaryon.Pharos.Metrics;
using Zaldaryon.Pharos.Performance;
using Zaldaryon.Pharos.XUnit;

namespace Zaldaryon.Pharos.Tests.Performance;

public sealed class ClientBudgetTests
{
    private const string Testbed = "linux-x64-mesa-llvmpipe";

    [Fact]
    public void StorageBytes_AccountsForDimensionsChannelsAndSamples()
    {
        Assert.Equal(16 * 8 * 4, GlMemoryTracker.StorageBytes(16, 8, 1, 32, 1));
        Assert.Equal(16 * 8 * 6 * 4, GlMemoryTracker.StorageBytes(16, 8, 6, 32, 1));
        Assert.Equal(16 * 8 * 4 * 4, GlMemoryTracker.StorageBytes(16, 8, 1, 32, 4));
        Assert.Throws<OverflowException>(() => GlMemoryTracker.StorageBytes(int.MaxValue, int.MaxValue, 4, 32, 4));
    }

    [Fact]
    public void BudgetLimits_CheckAllMeasurementsAndRejectMissingGpuOrIncompleteVram()
    {
        TimingStats zero = TimingStats.From([TimeSpan.Zero]);
        TimingStats gpu = TimingStats.From([TimeSpan.FromMilliseconds(2)]);
        AtlasPageSnapshot page = new(1, 32, 32, 256);
        AtlasClassSnapshot blocks = new([page], new() { ["game"] = 1024 }, new());
        AtlasClassSnapshot empty = new([], new(), new());
        AtlasSnapshot atlases = new(Testbed, blocks, empty, empty, 0);
        FrameMeasurement measurement = new(zero, 0, 0, 0, 0, 0, [], [], zero, zero, null)
        {
            Atlases = atlases,
            Gpu = new GpuFrameTiming(Testbed, gpu, [], []),
        };
        VramSnapshot vram = new(Testbed, new() { [GlResourceKind.Texture] = 1048576 }, new(), 0);
        ClientBudget allowed = new() { AtlasPages = 1, AtlasFill = 0.25, VramMb = 1, GpuMsP95 = 2 };
        Assert.All(allowed.Check(measurement, vram), result => Assert.True(result.Passed));
        ClientBudget rejected = new() { AtlasPages = 0, AtlasFill = 0.24, VramMb = 0.9, GpuMsP95 = 1.9 };
        Assert.All(rejected.Check(measurement, vram), result => Assert.False(result.Passed));
        Assert.Throws<PharosAssertException>(() => PharosAssert.WithinBudget(measurement, vram, rejected));
        FrameMeasurement cpuOnly = new(zero, 0, 0, 0, 0, 0, [], [], zero, zero, null);
        Assert.Throws<InvalidOperationException>(() => allowed.Check(cpuOnly, vram, atlases));
        Assert.Throws<InvalidOperationException>(() => allowed.Check(measurement, new VramSnapshot(Testbed, new(), new(), 1)));
        Assert.Throws<InvalidOperationException>(() => allowed.Check(measurement, new VramSnapshot("other", new(), new(), 0)));
        Assert.Throws<ArgumentOutOfRangeException>(() => new ClientBudget { AtlasFill = double.NaN }.Check(measurement, vram));
    }

    [Fact]
    public void BudgetFile_SelectsExactTestbedAndRejectsTypos()
    {
        string file = Path.GetTempFileName();
        try
        {
            File.WriteAllText(file, """{"clientBudgets":{"linux-x64-mesa-llvmpipe":{"pack":{"atlasPages":3,"gpuMsP95":12}},"windows-x64-mesa-llvmpipe":{"pack":{"atlasPages":4}}}}""");
            Assert.Equal(3, ClientBudget.Load(file, Testbed, "pack").AtlasPages);
            Assert.Equal(4, ClientBudget.Load(file, "windows-x64-mesa-llvmpipe", "pack").AtlasPages);
            Assert.Throws<InvalidOperationException>(() => ClientBudget.Load(file, "other", "pack"));
            File.WriteAllText(file, """{"clientBudgets":{"linux-x64-mesa-llvmpipe":{"pack":{"atlasPage":3}}}}""");
            Assert.Throws<System.Text.Json.JsonException>(() => ClientBudget.Load(file, Testbed, "pack"));
        }
        finally { File.Delete(file); }
    }
}

[Collection("Sequential")]
[Trait(PharosTraits.Category, PharosTraits.Live)]
[ServerMods("TestMods/pharosrendermod")]
public sealed class LiveClientBudgetTests : ClientServerScenarioBase
{
    protected override HeadlessClientOptions ClientOptions => new()
    {
        BootMode = ClientBootMode.Engine,
        Width = 640,
        Height = 360,
    };

    [ClientServerScenario]
    public void Vram_TracksAllocationResizeAndDeletionWithoutChangingBindings()
    {
        Client!.RunOnClientThread(() =>
        {
            VramSnapshot before = Client.Memory.Vram();
            Assert.True(before.TotalBytes > 0);
            GL.GetInteger(GetPName.ArrayBufferBinding, out int oldBuffer);
            GL.GetInteger(GetPName.TextureBinding2D, out int oldTexture);
            GL.GetInteger(GetPName.RenderbufferBinding, out int oldRenderbuffer);
            int buffer = GL.GenBuffer(), texture = GL.GenTexture(), renderbuffer = GL.GenRenderbuffer();
            try
            {
                GL.BindBuffer(BufferTarget.ArrayBuffer, buffer);
                GL.BufferData(BufferTarget.ArrayBuffer, 4096, IntPtr.Zero, BufferUsageHint.StaticDraw);
                GL.BindTexture(TextureTarget.Texture2D, texture);
                GL.TexImage2D(TextureTarget.Texture2D, 0, PixelInternalFormat.Rgba8, 16, 16, 0, PixelFormat.Rgba, PixelType.UnsignedByte, IntPtr.Zero);
                GL.BindRenderbuffer(RenderbufferTarget.Renderbuffer, renderbuffer);
                GL.RenderbufferStorage(RenderbufferTarget.Renderbuffer, RenderbufferStorage.Rgba8, 16, 16);

                VramSnapshot after = Client.Memory.Vram();
                Assert.Equal(4096, after.BytesByKind[GlResourceKind.Buffer] - before.BytesByKind[GlResourceKind.Buffer]);
                Assert.Equal(1024, after.BytesByKind[GlResourceKind.Texture] - before.BytesByKind[GlResourceKind.Texture]);
                Assert.Equal(1024, after.BytesByKind[GlResourceKind.Renderbuffer] - before.BytesByKind[GlResourceKind.Renderbuffer]);
                Assert.Equal(before.UnmeasuredObjects, after.UnmeasuredObjects);
                GL.GetInteger(GetPName.ArrayBufferBinding, out int boundBuffer);
                GL.GetInteger(GetPName.TextureBinding2D, out int boundTexture);
                GL.GetInteger(GetPName.RenderbufferBinding, out int boundRenderbuffer);
                Assert.Equal((buffer, texture, renderbuffer), (boundBuffer, boundTexture, boundRenderbuffer));

                GL.BufferData(BufferTarget.ArrayBuffer, 8192, IntPtr.Zero, BufferUsageHint.StaticDraw);
                Assert.Equal(8192, Client.Memory.Vram().BytesByKind[GlResourceKind.Buffer] - before.BytesByKind[GlResourceKind.Buffer]);
            }
            finally
            {
                GL.BindBuffer(BufferTarget.ArrayBuffer, oldBuffer);
                GL.BindTexture(TextureTarget.Texture2D, oldTexture);
                GL.BindRenderbuffer(RenderbufferTarget.Renderbuffer, oldRenderbuffer);
                GL.DeleteBuffer(buffer);
                GL.DeleteTexture(texture);
                GL.DeleteRenderbuffer(renderbuffer);
            }
            VramSnapshot cleaned = Client.Memory.Vram();
            Assert.Equal(before.TotalBytes, cleaned.TotalBytes);
        });
    }

    [ClientServerScenario]
    public async Task Vram_AttributesARealModTextureToItsOwner()
    {
        const string mod = "pharosrendermod";
        const long expectedBytes = 64 * 64 * 4;
        VramSnapshot before = Client!.Memory.Vram();
        long baseline = before.BytesByMod.GetValueOrDefault(mod);
        try
        {
            await Client.Commands.ExecuteSuccessAsync(".pharosfx gpualloc");
            VramSnapshot after = Client.Memory.Vram();
            long ownedDelta = after.BytesByMod.GetValueOrDefault(mod) - baseline;
            long textureDelta = after.BytesByKind[GlResourceKind.Texture] - before.BytesByKind[GlResourceKind.Texture];
            string ownerDeltas = string.Join(", ", after.BytesByMod.Select(pair =>
                $"{pair.Key}={pair.Value - before.BytesByMod.GetValueOrDefault(pair.Key)}"));
            Assert.True(ownedDelta >= expectedBytes,
                $"Expected at least {expectedBytes} bytes attributed to {mod}; actual delta {ownedDelta}; " +
                $"texture delta {textureDelta}; unmeasured objects {before.UnmeasuredObjects}->{after.UnmeasuredObjects}; " +
                $"owner deltas: {ownerDeltas}");
        }
        finally { await Client.Commands.ExecuteSuccessAsync(".pharosfx gpufree"); }
        Assert.Equal(baseline, Client.Memory.Vram().BytesByMod.GetValueOrDefault(mod));
    }

    [ClientServerScenario]
    public void Atlases_ReportNativePagesAndRuntimeGrowth()
    {
        Client!.RunOnClientThread(() =>
        {
            AtlasSnapshot before = Client.Atlases.Snapshot();
            Assert.True(before.Blocks.Pages > 0);
            Assert.True(before.Items.Pages > 0);
            Assert.True(before.Entities.Pages > 0);
            Assert.True(before.Blocks.BytesByDomain.GetValueOrDefault("game") > 0);
            Assert.All(new[] { before.Blocks, before.Items, before.Entities }, atlas =>
                Assert.All(atlas.PageDetails, page => Assert.InRange(page.FillRatio, 0, 1)));

            ITextureAtlasAPI atlas = Client.Client.BlockAtlasManager;
            List<int> subIds = [];
            try
            {
                // Two rectangles this large cannot share a page. At most the original page count
                // allocations can fit without a new page, even if the original atlas were empty.
                for (int i = 0; i <= before.Blocks.Pages && atlas.AtlasTextures.Count <= before.Blocks.Pages; i++)
                {
                    Assert.True(atlas.AllocateTextureSpace(atlas.Size.Width * 3 / 4, atlas.Size.Height * 3 / 4, out int id, out _));
                    subIds.Add(id);
                }
                AtlasSnapshot after = Client.Atlases.Snapshot();
                Assert.True(after.Blocks.Pages > before.Blocks.Pages);
                Assert.True(after.RuntimeAtlasesCreated > before.RuntimeAtlasesCreated);
                Assert.True(after.Blocks.PageDetails.Sum(page => page.FilledPixels) > before.Blocks.PageDetails.Sum(page => page.FilledPixels));
            }
            finally
            {
                foreach (int id in subIds) atlas.FreeTextureSpace(id);
            }
        });
    }

    [ClientServerScenario]
    [CollectMetrics(Metric.Gl)]
    public async Task GpuMeasurements_IncludeRealStagesRenderersAndScenarioMetrics()
    {
        await Session!.StepFramesAsync(10);
        FrameMeasurement measurement = await Session.MeasureFramesAsync(8, gpu: true);
        // The GL 4.3 live CI testbed provides ARB_timer_query. Do not silently skip this proof.
        GpuFrameTiming gpu = Assert.IsType<GpuFrameTiming>(measurement.Gpu);
        Assert.Equal(8, gpu.Work.Count);
        Assert.True(gpu.Work.Total > TimeSpan.Zero);
        Assert.Contains(gpu.Stages, stage => stage.Stage == EnumRenderStage.Opaque && stage.PerFrame.Count == 8);
        Assert.Contains(gpu.Renderers, renderer => renderer.Renderer.Mod == "pharosrendermod" && renderer.PerFrame.Count == 8);
        Assert.Contains(gpu.Metrics(), metric => metric.Name == "gl.gpu.frame.ms");
        Assert.NotNull(measurement.Atlases);
        Assert.Null((await Session.MeasureFramesAsync(2)).Gpu);
        // A second window proves the previous query pool was released.
        Assert.NotNull((await Client!.MeasureFramesAsync(2, gpu: true)).Gpu);
    }
}
