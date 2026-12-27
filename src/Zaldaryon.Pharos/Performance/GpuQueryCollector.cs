using OpenTK.Graphics.OpenGL;
using Vintagestory.API.Client;

namespace Zaldaryon.Pharos.Performance;

/// <summary>
/// Timestamp pairs, rather than nested TIME_ELAPSED queries, allow inclusive stages and individual
/// renderer intervals. Queries are allocated before the measurement and read after its last frame.
/// </summary>
internal sealed class GpuQueryCollector : IDisposable
{
    private const int MaxQueries = 250_000;
    private readonly int[] _queries;
    private readonly SpanSample[] _spans;
    private readonly bool[] _ended;
    private int _used;
    private bool _disposed;

    private readonly record struct SpanSample(int Frame, EnumRenderStage Stage, IRenderer? Renderer, bool IsFrame);
    internal sealed record Result(TimingStats Work,
        IReadOnlyList<StageTiming> Stages,
        IReadOnlyDictionary<(IRenderer Renderer, EnumRenderStage Stage), TimingStats> Renderers);

    private GpuQueryCollector(int frames, int rendererCount)
    {
        long pairs = (long)frames * (1 + Enum.GetValues<EnumRenderStage>().Length * 2 + rendererCount * 2 + 16);
        if (pairs * 2 > MaxQueries)
            throw new ArgumentOutOfRangeException(nameof(frames), "GPU timing window exceeds the query budget; measure a smaller window.");
        _spans = new SpanSample[(int)pairs];
        _ended = new bool[(int)pairs];
        _queries = new int[checked((int)pairs * 2)];
        try
        {
            GL.GenQueries(_queries.Length, _queries);
            if (_queries.Any(id => id == 0))
                throw new InvalidOperationException("OpenGL did not allocate all GPU timing queries.");
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    internal static GpuQueryCollector? TryCreate(int frames, int rendererCount)
    {
        // ARB_timer_query is core in GL 3.3. A zero counter width is an explicit unsupported result.
        GL.GetQuery(QueryTarget.Timestamp, GetQueryParam.QueryCounterBits, out int bits);
        return bits > 0 ? new GpuQueryCollector(frames, rendererCount) : null;
    }

    internal int Begin(int frame, EnumRenderStage stage = default, IRenderer? renderer = null, bool isFrame = false)
    {
        if (_used >= _spans.Length)
            throw new InvalidOperationException("GPU timer query capacity exceeded; measure a smaller window or reduce renderers registered during measurement.");
        int token = _used++;
        _spans[token] = new SpanSample(frame, stage, renderer, isFrame);
        GL.QueryCounter(_queries[token * 2], QueryCounterTarget.Timestamp);
        return token;
    }

    internal void End(int token)
    {
        if (token < 0) return;
        GL.QueryCounter(_queries[token * 2 + 1], QueryCounterTarget.Timestamp);
        _ended[token] = true;
    }

    internal Result Read(int frames)
    {
        long[] work = new long[frames];
        Dictionary<EnumRenderStage, long[]> stages = [];
        Dictionary<EnumRenderStage, int> stageCalls = [];
        Dictionary<EnumRenderStage, HashSet<int>> stageFrames = [];
        Dictionary<(IRenderer, EnumRenderStage), long[]> renderers = new(new RendererReferenceComparer());
        for (int index = 0; index < _used; index++)
        {
            SpanSample span = _spans[index];
            if (span.Frame >= frames) continue;
            if (!_ended[index]) throw new InvalidOperationException("A GPU timing interval never completed.");
            // GL_QUERY_RESULT waits for the GPU. This is outside the CPU measurement window.
            GL.GetQueryObject(_queries[index * 2], GetQueryObjectParam.QueryResult, out long begin);
            GL.GetQueryObject(_queries[index * 2 + 1], GetQueryObjectParam.QueryResult, out long end);
            long elapsed = end - begin;
            if (elapsed < 0) throw new InvalidOperationException("GPU timestamp counter wrapped or returned an invalid result.");
            if (span.IsFrame) work[span.Frame] = checked(work[span.Frame] + elapsed);
            else if (span.Renderer is { } renderer)
            {
                if (!renderers.TryGetValue((renderer, span.Stage), out long[]? values))
                    renderers.Add((renderer, span.Stage), values = new long[frames]);
                values[span.Frame] = checked(values[span.Frame] + elapsed);
            }
            else
            {
                if (!stages.TryGetValue(span.Stage, out long[]? values))
                {
                    stages.Add(span.Stage, values = new long[frames]);
                    stageFrames.Add(span.Stage, []);
                }
                values[span.Frame] = checked(values[span.Frame] + elapsed);
                stageCalls[span.Stage] = stageCalls.GetValueOrDefault(span.Stage) + 1;
                stageFrames[span.Stage].Add(span.Frame);
            }
        }

        return new Result(Stats(work),
            stages.OrderBy(pair => pair.Key).Select(pair => new StageTiming(pair.Key, Stats(pair.Value), stageFrames[pair.Key].Count, stageCalls[pair.Key])).ToArray(),
            renderers.ToDictionary(pair => pair.Key, pair => Stats(pair.Value), new RendererReferenceComparer()));
    }

    private static TimingStats Stats(long[] nanoseconds) =>
        TimingStats.From(nanoseconds.Select(value => TimeSpan.FromTicks(value / 100)));

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        GL.DeleteQueries(_queries.Length, _queries);
    }

    private sealed class RendererReferenceComparer : IEqualityComparer<(IRenderer, EnumRenderStage)>
    {
        public bool Equals((IRenderer, EnumRenderStage) x, (IRenderer, EnumRenderStage) y) =>
            ReferenceEquals(x.Item1, y.Item1) && x.Item2 == y.Item2;
        public int GetHashCode((IRenderer, EnumRenderStage) key) =>
            HashCode.Combine(System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(key.Item1), key.Item2);
    }
}
