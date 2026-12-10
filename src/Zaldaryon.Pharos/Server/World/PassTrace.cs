using System.Collections.Concurrent;
using System.Diagnostics;
using System.Reflection;
using HarmonyLib;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.Common;
using Vintagestory.Server;
using Zaldaryon.Pharos.Inspection;

namespace Zaldaryon.Pharos.Server;

/// <summary>
/// One recorded invocation of a worldgen handler during a <see cref="PassTrace"/>.
/// </summary>
public sealed record PassTraceCall(
    EnumWorldGenPass Pass,
    string Stage,
    string Handler,
    string? Mod,
    int ChunkX,
    int ChunkZ,
    double DurationMs)
{
    /// <summary>The mod id that registered the handler, or <c>game</c> for vanilla generators.</summary>
    public string Owner => Mod ?? "game";

    /// <summary>Whether this call ran for a chunk-column pass rather than a map region or map chunk generator.</summary>
    public bool IsPass => Stage is not ("region" or "mapchunk");
}

/// <summary>
/// Records which worldgen pass, handler, and mod last wrote a block position through the worldgen block accessor.
/// </summary>
public sealed record BlockAttribution(
    EnumWorldGenPass Pass,
    string Stage,
    string Handler,
    string? Mod,
    int BlockId,
    WorldgenHashLayers Layer)
{
    /// <summary>The mod id that registered the handler, or <c>game</c> for vanilla generators.</summary>
    public string Owner => Mod ?? "game";
}

/// <summary>
/// Traces worldgen handler calls per pass and column and attributes block writes made through
/// <see cref="IWorldGenBlockAccessor"/> while the trace is open. Dispose the trace to restore
/// the server's original handler delegates.
/// </summary>
public sealed class PassTrace : IDisposable
{
    internal const int DefaultMaxAttributions = 2_000_000;

    private readonly EmbeddedServerHost? _host;
    private readonly Action<PassTrace>? _onDisposed;
    private readonly List<Action> _restores = [];
    private readonly ConcurrentQueue<PassTraceCall> _calls = new();
    private readonly ConcurrentDictionary<(int X, int Y, int Z), BlockAttribution> _attributions;
    private readonly int _maxAttributions;
    private int _attributionCount;
    private int _disposed;

    internal PassTrace(
        EmbeddedServerHost? host,
        Action<PassTrace>? onDisposed,
        int maxAttributions = DefaultMaxAttributions)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxAttributions);
        _host = host;
        _onDisposed = onDisposed;
        _maxAttributions = maxAttributions;
        _attributions = new ConcurrentDictionary<(int X, int Y, int Z), BlockAttribution>(
            concurrencyLevel: Math.Max(2, Environment.ProcessorCount),
            capacity: 4096);
    }

    /// <summary>Whether this trace has been disposed.</summary>
    public bool IsDisposed => Volatile.Read(ref _disposed) != 0;

    /// <summary>Whether attribution reached its configured entry cap and stopped inserting new positions.</summary>
    public bool AttributionCapReached => Volatile.Read(ref _attributionCount) >= _maxAttributions;

    /// <summary>All handler calls recorded so far, in the order they completed.</summary>
    public IReadOnlyList<PassTraceCall> Calls => [.. _calls];

    /// <summary>Number of distinct block positions attributed so far.</summary>
    public int AttributedPositionCount => _attributions.Count;

    /// <summary>
    /// Returns the pass, handler, and mod that last wrote <paramref name="pos"/> through
    /// <see cref="IWorldGenBlockAccessor"/> while this trace was active, or <see langword="null"/>
    /// if no traced worldgen write touched that position.
    /// </summary>
    /// <exception cref="ArgumentNullException"><paramref name="pos"/> is null.</exception>
    public BlockAttribution? Attribute(BlockPos pos)
    {
        ArgumentNullException.ThrowIfNull(pos);
        return Attribute(pos.X, pos.Y, pos.Z);
    }

    /// <summary>
    /// Returns the pass, handler, and mod that last wrote <c>(x, y, z)</c> through
    /// <see cref="IWorldGenBlockAccessor"/> while this trace was active, or <see langword="null"/>.
    /// </summary>
    public BlockAttribution? Attribute(int x, int y, int z) =>
        _attributions.TryGetValue((x, y, z), out BlockAttribution? attribution) ? attribution : null;

    /// <summary>Opens a live trace on <paramref name="host"/>; must be called on the server game thread.</summary>
    internal static PassTrace Open(
        EmbeddedServerHost host,
        Action<PassTrace> onDisposed,
        int maxAttributions = DefaultMaxAttributions)
    {
        ICoreServerAPI api = host.Api;
        IWorldGenHandler handlers = api.Event.GetRegisteredWorldGenHandlers(api.WorldManager.SaveGame.WorldType)
            ?? throw new InvalidOperationException(
                $"The world type '{api.WorldManager.SaveGame.WorldType}' has no worldgen handlers.");
        ModOwners owners = ModOwners.Of(api);

        WorldgenWriteHooks.EnsureInstalled();
        PassTrace trace = new(host, onDisposed, maxAttributions);
        WorldgenWriteHooks.IncrementActiveTraces();
        try
        {
            trace.WrapHandlers(handlers, owners);
        }
        catch
        {
            trace.Dispose();
            throw;
        }

        return trace;
    }

    internal void RecordCall(PassTraceCall call) => _calls.Enqueue(call);

    internal void RecordWrite(int x, int y, int z, int blockId, WorldgenHashLayers layer, ActiveHandlerFrame frame)
    {
        if (IsDisposed) return;

        var key = (x, y, z);
        var attribution = new BlockAttribution(frame.Pass, frame.Stage, frame.Handler, frame.Mod, blockId, layer);
        if (_attributions.TryGetValue(key, out _))
        {
            _attributions[key] = attribution;
            return;
        }

        if (Interlocked.Increment(ref _attributionCount) <= _maxAttributions)
        {
            if (!_attributions.TryAdd(key, attribution))
            {
                Interlocked.Decrement(ref _attributionCount);
                _attributions[key] = attribution;
            }
        }
        else
        {
            Interlocked.Decrement(ref _attributionCount);
        }
    }

    /// <summary>Restores the server's original worldgen handlers and stops recording writes.</summary>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;

        WorldgenWriteHooks.DecrementActiveTraces();
        try
        {
            if (_host != null && _host.IsRunning)
            {
                _host.RunOnGameThread(RestoreHandlers);
            }
            else
            {
                RestoreHandlers();
            }
        }
        catch (ObjectDisposedException)
        {
            // The host already shut down; nothing left to restore.
        }
        catch (InvalidOperationException)
        {
            // The host is no longer accepting game-thread work.
        }
        finally
        {
            _onDisposed?.Invoke(this);
        }
    }

    private void RestoreHandlers()
    {
        foreach (Action restore in _restores) restore();
        _restores.Clear();
    }

    private void WrapHandlers(IWorldGenHandler handlers, ModOwners owners)
    {
        for (int pass = (int)EnumWorldGenPass.Terrain; pass < handlers.OnChunkColumnGen.Length; pass++)
        {
            List<ChunkColumnGenerationDelegate>? list = handlers.OnChunkColumnGen[pass];
            if (list == null) continue;

            EnumWorldGenPass passEnum = (EnumWorldGenPass)pass;
            string stage = StageName(passEnum);
            for (int i = 0; i < list.Count; i++)
            {
                ChunkColumnGenerationDelegate original = list[i];
                ActiveHandlerFrame frame = new(this, passEnum, stage, ModOwners.Describe(original), owners.OfDelegate(original));
                ChunkColumnGenerationDelegate wrapped = request =>
                    InvokeWithFrame(frame, request.ChunkX, request.ChunkZ, () => original(request));
                Replace(list, i, original, wrapped);
            }
        }

        List<MapRegionGeneratorDelegate> regions = handlers.OnMapRegionGen;
        for (int i = 0; i < regions.Count; i++)
        {
            MapRegionGeneratorDelegate original = regions[i];
            ActiveHandlerFrame frame = new(this, EnumWorldGenPass.None, "region", ModOwners.Describe(original), owners.OfDelegate(original));
            MapRegionGeneratorDelegate wrapped = (region, regionX, regionZ, parameters) =>
                InvokeWithFrame(frame, regionX, regionZ, () => original(region, regionX, regionZ, parameters));
            Replace(regions, i, original, wrapped);
        }

        List<MapChunkGeneratorDelegate> mapChunks = handlers.OnMapChunkGen;
        for (int i = 0; i < mapChunks.Count; i++)
        {
            MapChunkGeneratorDelegate original = mapChunks[i];
            ActiveHandlerFrame frame = new(this, EnumWorldGenPass.None, "mapchunk", ModOwners.Describe(original), owners.OfDelegate(original));
            MapChunkGeneratorDelegate wrapped = (mapChunk, chunkX, chunkZ) =>
                InvokeWithFrame(frame, chunkX, chunkZ, () => original(mapChunk, chunkX, chunkZ));
            Replace(mapChunks, i, original, wrapped);
        }
    }

    private void Replace<T>(List<T> list, int index, T original, T wrapped) where T : Delegate
    {
        list[index] = wrapped;
        _restores.Add(() =>
        {
            if (index < list.Count && ReferenceEquals(list[index], wrapped)) list[index] = original;
        });
    }

    private void InvokeWithFrame(ActiveHandlerFrame frame, int chunkX, int chunkZ, Action body)
    {
        if (IsDisposed)
        {
            body();
            return;
        }

        ActiveHandlerFrame? previous = WorldgenWriteHooks.PushFrame(frame);
        long start = Stopwatch.GetTimestamp();
        try
        {
            body();
        }
        finally
        {
            WorldgenWriteHooks.PopFrame(previous);
            double ms = (Stopwatch.GetTimestamp() - start) * 1000.0 / Stopwatch.Frequency;
            RecordCall(new PassTraceCall(frame.Pass, frame.Stage, frame.Handler, frame.Mod, chunkX, chunkZ, ms));
        }
    }

    internal static string StageName(EnumWorldGenPass pass) => pass switch
    {
        EnumWorldGenPass.Terrain => "terrain",
        EnumWorldGenPass.TerrainFeatures => "terrain_features",
        EnumWorldGenPass.Vegetation => "vegetation",
        EnumWorldGenPass.NeighbourSunLightFlood => "sunlight_flood",
        EnumWorldGenPass.Done => "done",
        _ => "none",
    };

    internal sealed record ActiveHandlerFrame(
        PassTrace Trace,
        EnumWorldGenPass Pass,
        string Stage,
        string Handler,
        string? Mod);
}

/// <summary>
/// Process-wide Harmony postfixes on <see cref="BlockAccessorWorldGen"/> and
/// <see cref="BlockAccessorBase.SetDecor(Block, BlockPos, int)"/> that attribute block writes
/// whenever a <see cref="PassTrace"/> is open on the current thread's call stack.
/// </summary>
internal static class WorldgenWriteHooks
{
    private const string HarmonyId = "zaldaryon.pharos.worldgen-trace";
    private static readonly object s_installLock = new();
    private static bool s_installed;
    private static int s_activeTraceCount;

    [ThreadStatic]
    private static PassTrace.ActiveHandlerFrame? s_currentFrame;

    internal static void IncrementActiveTraces() => Interlocked.Increment(ref s_activeTraceCount);

    internal static void DecrementActiveTraces()
    {
        while (true)
        {
            int current = Volatile.Read(ref s_activeTraceCount);
            if (current <= 0) return;
            if (Interlocked.CompareExchange(ref s_activeTraceCount, current - 1, current) == current) return;
        }
    }

    internal static PassTrace.ActiveHandlerFrame? PushFrame(PassTrace.ActiveHandlerFrame frame)
    {
        PassTrace.ActiveHandlerFrame? previous = s_currentFrame;
        s_currentFrame = frame;
        return previous;
    }

    internal static void PopFrame(PassTrace.ActiveHandlerFrame? previous) => s_currentFrame = previous;

    internal static void EnsureInstalled()
    {
        if (Volatile.Read(ref s_installed)) return;

        lock (s_installLock)
        {
            if (s_installed) return;

            Harmony harmony = new(HarmonyId);

            MethodInfo? setSolid = AccessTools.Method(
                typeof(BlockAccessorWorldGen),
                "SetSolidBlock",
                [typeof(ServerChunk), typeof(BlockPos), typeof(Block), typeof(int)]);
            if (setSolid != null)
            {
                harmony.Patch(
                    setSolid,
                    postfix: new HarmonyMethod(typeof(WorldgenWriteHooks), nameof(PostfixSetSolidBlock)));
            }

            MethodInfo? setFluid = AccessTools.Method(
                typeof(BlockAccessorWorldGen),
                nameof(BlockAccessorWorldGen.SetFluidBlock),
                [typeof(int), typeof(BlockPos)]);
            if (setFluid != null)
            {
                harmony.Patch(
                    setFluid,
                    postfix: new HarmonyMethod(typeof(WorldgenWriteHooks), nameof(PostfixSetFluidBlock)));
            }

            MethodInfo? setDecor = AccessTools.Method(
                typeof(BlockAccessorBase),
                nameof(BlockAccessorBase.SetDecor),
                [typeof(Block), typeof(BlockPos), typeof(int)]);
            if (setDecor != null)
            {
                harmony.Patch(
                    setDecor,
                    postfix: new HarmonyMethod(typeof(WorldgenWriteHooks), nameof(PostfixSetDecor)));
            }

            Volatile.Write(ref s_installed, true);
        }
    }

    private static void PostfixSetSolidBlock(BlockPos pos, int blockId)
    {
        if (Volatile.Read(ref s_activeTraceCount) == 0 || pos is null) return;
        PassTrace.ActiveHandlerFrame? frame = s_currentFrame;
        frame?.Trace.RecordWrite(pos.X, pos.Y, pos.Z, blockId, WorldgenHashLayers.Blocks, frame);
    }

    private static void PostfixSetFluidBlock(int blockId, BlockPos pos)
    {
        if (Volatile.Read(ref s_activeTraceCount) == 0 || pos is null) return;
        PassTrace.ActiveHandlerFrame? frame = s_currentFrame;
        frame?.Trace.RecordWrite(pos.X, pos.Y, pos.Z, blockId, WorldgenHashLayers.Fluids, frame);
    }

    private static void PostfixSetDecor(object __instance, Block block, BlockPos pos, bool __result)
    {
        if (!__result || Volatile.Read(ref s_activeTraceCount) == 0 || pos is null || block is null) return;
        if (__instance is not IWorldGenBlockAccessor) return;
        PassTrace.ActiveHandlerFrame? frame = s_currentFrame;
        frame?.Trace.RecordWrite(pos.X, pos.Y, pos.Z, block.Id, WorldgenHashLayers.Decors, frame);
    }
}
