using Vintagestory.API.Client;
using Zaldaryon.Pharos.Metrics;

namespace Zaldaryon.Pharos.Performance;

/// <summary>Elapsed GPU timestamp intervals matching the CPU frame, stage and renderer samples.</summary>
public sealed class GpuFrameTiming : IMetricSource
{
    internal GpuFrameTiming(string testbed, TimingStats work, IReadOnlyList<StageTiming> stages, IReadOnlyList<RendererTiming> renderers)
    {
        Testbed = testbed;
        Work = work;
        Stages = stages;
        Renderers = renderers;
    }

    /// <summary>The testbed on which the GPU timestamps were sampled.</summary>
    public string Testbed { get; }
    /// <summary>GPU elapsed time for the measured frame intervals.</summary>
    public TimingStats Work { get; }
    /// <summary>GPU intervals of each render stage. Inclusive of its renderers.</summary>
    public IReadOnlyList<StageTiming> Stages { get; }
    /// <summary>GPU intervals of each renderer and stage, identified like their CPU counterparts.</summary>
    public IReadOnlyList<RendererTiming> Renderers { get; }

    /// <summary>Returns per-frame GPU readings; these timings are noisy and compared within a testbed.</summary>
    public IReadOnlyList<MetricReading> Metrics()
    {
        List<MetricReading> readings = [];
        void Record(string name, TimingStats stats)
        {
            foreach (TimeSpan sample in stats.Samples)
                readings.Add(new(name, sample.TotalMilliseconds, MetricUnit.Milliseconds, MetricDirection.LowerIsBetter, MetricClock.Stopwatch));
        }

        Record("gl.gpu.frame.ms", Work);
        foreach (StageTiming stage in Stages) Record($"gl.gpu.stage.{stage.Stage}.ms", stage.PerFrame);
        foreach (RendererTiming renderer in Renderers)
            Record($"gl.gpu.renderer.{renderer.Renderer.Stage}.{renderer.Renderer.Mod ?? "engine"}.{renderer.Renderer.Index}.{renderer.Renderer.TypeName}.ms", renderer.PerFrame);
        return readings;
    }
}
