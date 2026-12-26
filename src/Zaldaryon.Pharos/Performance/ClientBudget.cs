using System.Text.Json;
using Zaldaryon.Pharos.Inspection;
using Zaldaryon.Pharos.Memory;

namespace Zaldaryon.Pharos.Performance;

/// <summary>Absolute graphics limits for one named scenario and one testbed. Omitted limits are not checked.</summary>
public sealed class ClientBudget
{
    /// <summary>Maximum total block, item and entity atlas pages.</summary>
    public int? AtlasPages { get; init; }
    /// <summary>Maximum occupied fraction of any atlas page, between zero and one.</summary>
    public double? AtlasFill { get; init; }
    /// <summary>Maximum logical GL storage, in MiB (1048576 bytes).</summary>
    public double? VramMb { get; init; }
    /// <summary>Maximum measured GPU frame time, 95th percentile, in milliseconds.</summary>
    public double? GpuMsP95 { get; init; }

    /// <summary>Loads clientBudgets[testbed][name] from a pharos-baselines.json file without cross-testbed fallback.</summary>
    public static ClientBudget Load(string path, string testbed, string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentException.ThrowIfNullOrWhiteSpace(testbed);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        using JsonDocument json = JsonDocument.Parse(File.ReadAllText(path));
        if (!json.RootElement.TryGetProperty("clientBudgets", out JsonElement budgets)
            || !budgets.TryGetProperty(testbed, out JsonElement entries)
            || !entries.TryGetProperty(name, out JsonElement entry))
            throw new InvalidOperationException($"No client budget named '{name}' for testbed '{testbed}' in {path}.");
        ClientBudget budget = entry.Deserialize<ClientBudget>(new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            UnmappedMemberHandling = System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow,
        }) ?? throw new InvalidOperationException($"Empty client budget '{name}'.");
        budget.Validate();
        return budget;
    }

    internal void Validate()
    {
        if (AtlasPages is < 0 || AtlasFill is { } fill && (!double.IsFinite(fill) || fill < 0 || fill > 1)
            || VramMb is { } vram && (!double.IsFinite(vram) || vram < 0)
            || GpuMsP95 is { } gpu && (!double.IsFinite(gpu) || gpu < 0))
            throw new ArgumentOutOfRangeException(nameof(ClientBudget), "Client budget limits must be finite and non-negative; atlas fill is a fraction.");
        if (AtlasPages == null && AtlasFill == null && VramMb == null && GpuMsP95 == null)
            throw new ArgumentException("A client budget must specify at least one limit.");
    }

    /// <summary>Checks only configured limits, rejecting absent measurements and different testbeds.</summary>
    public IReadOnlyList<PerfBudgetResult> Check(FrameMeasurement measurement, VramSnapshot vram, AtlasSnapshot? atlases = null)
    {
        ArgumentNullException.ThrowIfNull(measurement);
        ArgumentNullException.ThrowIfNull(vram);
        Validate();
        atlases ??= measurement.Atlases;
        List<PerfBudgetResult> results = [];
        if (AtlasPages != null || AtlasFill != null)
        {
            if (atlases == null) throw new InvalidOperationException("An atlas snapshot is required by the client budget.");
            if (atlases.Testbed != vram.Testbed) throw new InvalidOperationException("Atlas and VRAM measurements are from different testbeds.");
            AtlasClassSnapshot[] types = [atlases.Blocks, atlases.Items, atlases.Entities];
            if (AtlasPages is int pages)
                results.Add(PerfBudget.CheckAbsolute("gl.atlas.pages", types.Sum(atlas => atlas.Pages), pages));
            if (AtlasFill is double fill)
                results.Add(PerfBudget.CheckAbsolute("gl.atlas.fill", types.SelectMany(atlas => atlas.PageDetails).MaxBy(page => page.FillRatio)?.FillRatio ?? 0, fill));
        }
        if (VramMb is double vramMb)
        {
            if (vram.UnmeasuredObjects != 0) throw new InvalidOperationException($"Cannot enforce the VRAM budget: {vram.UnmeasuredObjects} live objects have unknown storage.");
            results.Add(PerfBudget.CheckAbsolute("gl.vram.mib", vram.TotalBytes / 1048576d, vramMb));
        }
        if (GpuMsP95 is double gpuMs)
        {
            GpuFrameTiming gpu = measurement.Gpu ?? throw new InvalidOperationException("GPU timestamps are required by the client budget but unavailable. Request gpu: true and use a driver with timer queries.");
            if (gpu.Testbed != vram.Testbed || gpu.Work.Count == 0) throw new InvalidOperationException("GPU samples are missing or from a different testbed.");
            results.Add(PerfBudget.CheckAbsolute("gl.gpu.frame.p95.ms", gpu.Work.P95.TotalMilliseconds, gpuMs));
        }
        return results.AsReadOnly();
    }
}
