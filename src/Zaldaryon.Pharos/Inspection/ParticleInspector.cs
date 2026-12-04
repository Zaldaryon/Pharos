using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.Client.NoObf;
using Zaldaryon.Pharos.Core;
using Zaldaryon.Pharos.World;

namespace Zaldaryon.Pharos.Inspection;

/// <summary>Particles the client spawned, as they were when the engine created them.</summary>
/// <param name="ProviderType">The type of the particle properties, such as <c>SimpleParticleProperties</c>.</param>
/// <param name="Model">Quads or cubes.</param>
/// <param name="Spawned">How many particles the pool accepted.</param>
/// <param name="Position">The configured minimum position for simple properties, when available.</param>
/// <param name="Quantity">The configured minimum quantity for simple properties, when available.</param>
/// <param name="Color">The configured color for simple properties, when available.</param>
/// <param name="LifeLength">The configured minimum life for simple properties, when available.</param>
/// <param name="Size">The configured minimum size for simple properties, when available.</param>
/// <param name="OffThread">Whether the engine spawned the particles on its particle thread.</param>
/// <param name="Async">Whether the provider requested asynchronous spawning.</param>
public sealed record SpawnedParticles(
    string ProviderType,
    EnumParticleModel Model,
    int Spawned,
    Vec3d? Position,
    float? Quantity,
    int? Color,
    float? LifeLength,
    float? Size,
    bool OffThread,
    bool Async)
{
    /// <summary>The mod that requested this spawn, or the provider's owning mod when known.</summary>
    public string? Mod { get; init; }

    /// <summary>The client frame when an async request was queued during capture, or when the pool accepted it.</summary>
    public long Frame { get; init; }

    /// <summary>The actual ranges assigned to the particles accepted by this call.</summary>
    public ParticlePropertiesSnapshot? Properties { get; init; }
}

/// <summary>Current asynchronous particle usage and requests rejected by the particle pool.</summary>
/// <param name="Alive">Particles alive in off-thread pools.</param>
/// <param name="Capacity">The nominal admission threshold from the game's particle setting; a large request can exceed it in one burst.</param>
/// <param name="DroppedRequests">Off-thread spawn calls for which the pool accepted no particles.</param>
public sealed record AsyncParticleSnapshot(int Alive, int Capacity, long DroppedRequests);

/// <summary>The particles a client spawned while a capture is open. Dispose it to stop.</summary>
public sealed class ParticleCapture : IDisposable
{
    private static long s_nextId;
    private readonly object _lock = new();
    private readonly List<SpawnedParticles> _spawned = [];
    private readonly Dictionary<long, int> _spawnedByFrame = [];
    private readonly int _limit;
    private readonly WeakReference<ClientMain>? _game;
    private readonly WeakReference<HeadlessClient>? _client;
    private readonly ModOwners? _owners;
    private int _disposed;
    private bool _truncated;
    private int _peakAlive;
    private int _maxSpawnedPerFrame;
    private int _frameSamples;

    internal ParticleCapture(int limit)
    {
        _limit = limit;
        Id = Interlocked.Increment(ref s_nextId);
    }

    internal ParticleCapture(HeadlessClient client, ClientMain game, ModOwners owners, bool includeOffThread, int limit, int? seed)
        : this(limit)
    {
        _client = new WeakReference<HeadlessClient>(client);
        _game = new WeakReference<ClientMain>(game);
        _owners = owners;
        IncludeOffThread = includeOffThread;
        Seed = seed;
        Seeded = seed.HasValue;
        client.FrameController.OnFrameCompleted += SampleFrame;
    }

    /// <summary>Whether particles spawned on the engine's particle thread are recorded.</summary>
    internal bool IncludeOffThread { get; }

    internal long Id { get; }

    /// <summary>Whether this capture was opened inside a Pharos seeded scenario.</summary>
    public bool Seeded { get; }

    /// <summary>The Pharos scenario seed, or null when this is not a seeded scenario.</summary>
    public int? Seed { get; }

    /// <summary>What was spawned so far, oldest first.</summary>
    public IReadOnlyList<SpawnedParticles> Spawned
    {
        get
        {
            lock (_lock) return [.. _spawned];
        }
    }

    /// <summary>Alias for <see cref="Spawned"/>.</summary>
    public IReadOnlyList<SpawnedParticles> Spawns => Spawned;

    /// <summary>Whether the capture or its per-frame budget data exceeded its limit.</summary>
    public bool Truncated
    {
        get
        {
            lock (_lock) return _truncated;
        }
    }

    /// <summary>The highest combined alive count sampled while the capture was open.</summary>
    public int PeakAlive
    {
        get
        {
            lock (_lock) return _peakAlive;
        }
    }

    /// <summary>The most particles accepted in any one observed frame.</summary>
    public int MaxSpawnedPerFrame
    {
        get
        {
            lock (_lock) return _maxSpawnedPerFrame;
        }
    }

    internal int FrameSamples
    {
        get
        {
            lock (_lock) return _frameSamples;
        }
    }

    internal bool IsOf(ClientMain game) => _game?.TryGetTarget(out ClientMain? own) == true && ReferenceEquals(own, game);

    internal string? ModOf(Type providerType) => _owners?.OfType(providerType);

    internal long CurrentFrame => _client?.TryGetTarget(out HeadlessClient? client) == true
        ? client.FrameController.TotalFrames
        : 0;

    internal void Add(SpawnedParticles spawned, long frame)
    {
        lock (_lock)
        {
            if (_spawned.Count >= _limit)
            {
                _truncated = true;
            }
            else
            {
                _spawned.Add(spawned with { Frame = frame });
            }

            if (!_spawnedByFrame.TryGetValue(frame, out int count) && _spawnedByFrame.Count >= _limit)
            {
                _truncated = true;
            }
            else
            {
                count += spawned.Spawned;
                _spawnedByFrame[frame] = count;
                _maxSpawnedPerFrame = Math.Max(_maxSpawnedPerFrame, count);
            }

        }
    }

    internal void ObserveFrameAlive(int alive)
    {
        lock (_lock)
        {
            _peakAlive = Math.Max(_peakAlive, alive);
            _frameSamples++;
        }
    }

    private void SampleFrame(object? sender, Timing.FrameCompletedEventArgs e)
    {
        if (_client?.TryGetTarget(out HeadlessClient? client) != true || client.IsDisposed) return;
        try
        {
            ObserveFrameAlive(client.Particles.Alive());
        }
        catch (Exception)
        {
            // An inspection sample must not change the game's frame outcome.
        }
    }

    internal void StopFor(ClientMain game)
    {
        if (!IsOf(game)) return;
        Dispose();
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        if (_client?.TryGetTarget(out HeadlessClient? client) == true)
        {
            client.FrameController.OnFrameCompleted -= SampleFrame;
        }

        ParticleInspector.Stop(this);
    }
}

/// <summary>
/// How many particles a client has alive, and what it spawns: a mod's own, server-sent ones, block
/// breaking, entities' and the weather's.
/// </summary>
public sealed class ParticleInspector
{
    private sealed class AsyncCounters
    {
        public long DroppedRequests;
    }

    private sealed class ProviderAttribution
    {
        public ConcurrentQueue<SpawnOrigin> AsyncOrigins { get; } = new();
    }

    private readonly record struct SpawnOrigin(Type? CallerType, long Frame, long[]? CaptureIds);

    internal readonly record struct SpawnStart(ParticleBase? FirstAlive, Type? CallerType, long Frame, long[]? CaptureIds);

    internal readonly record struct ManagerSpawnScope(Type? CallerType, bool WasInsideManager);

    private static readonly object s_lock = new();
    private static readonly ConditionalWeakTable<ClientMain, AsyncCounters> s_asyncCounters = new();
    private static readonly ConditionalWeakTable<object, ProviderAttribution> s_providerAttribution = new();
    private static readonly EnumParticleModel[] s_models = Enum.GetValues<EnumParticleModel>();
    private static ParticleCapture[] s_captures = [];

    [ThreadStatic]
    private static Type? s_currentCaller;

    [ThreadStatic]
    private static bool s_drainingAsyncParticleQueue;

    [ThreadStatic]
    private static bool s_insideParticleManagerSpawn;

    private readonly HeadlessClient _client;

    internal ParticleInspector(HeadlessClient client)
    {
        _client = client;
    }

    /// <summary>
    /// How many particles of <paramref name="model"/> are alive, on the main thread and the
    /// particle thread together.
    /// </summary>
    public int Alive(EnumParticleModel model) => _client.RunOnClientThread(() =>
    {
        SystemRenderParticles system = System();
        int alive = 0;
        if (Internals.MainThreadPools(system) is { } main && (int)model < main.Length)
        {
            alive += AliveIn(main[(int)model]);
        }

        if (Internals.OffThreadPools(system) is { } off && (int)model < off.Length) alive += AliveIn(off[(int)model]);
        return alive;
    });

    private static int AliveIn(IParticlePool pool) => pool is ParticlePoolQuads quads ? quads.ParticlesPool.AliveCount : pool.QuantityAlive;

    /// <summary>How many particles are alive, of every model.</summary>
    public int Alive() => _client.RunOnClientThread(() =>
    {
        SystemRenderParticles system = System();
        int alive = 0;
        IParticlePool[]? main = Internals.MainThreadPools(system);
        IParticlePool[]? offThread = Internals.OffThreadPools(system);
        foreach (EnumParticleModel model in s_models)
        {
            int index = (int)model;
            if (main != null && index < main.Length) alive += AliveIn(main[index]);
            if (offThread != null && index < offThread.Length) alive += AliveIn(offThread[index]);
        }

        return alive;
    });

    /// <summary>Current usage, effective capacity, and fully rejected calls in the async pools.</summary>
    public AsyncParticleSnapshot Async => _client.RunOnClientThread(() =>
    {
        ClientMain game = ClientGame.Require(_client);
        SystemRenderParticles system = System();
        int alive = 0;
        int capacity = 0;
        foreach (IParticlePool pool in Internals.OffThreadPools(system) ?? [])
        {
            alive += AliveIn(pool);
            if (pool is ParticlePoolQuads quads)
            {
                capacity += (int)Math.Ceiling(quads.ParticlesPool.PoolSize * (Internals.ParticleLevel(game) / 100f));
            }
        }

        long dropped = s_asyncCounters.TryGetValue(game, out AsyncCounters? counters)
            ? Interlocked.Read(ref counters.DroppedRequests)
            : 0;
        return new AsyncParticleSnapshot(alive, capacity, dropped);
    });

    /// <summary>Records particle spawn calls until the capture is disposed.</summary>
    /// <param name="includeOffThread">Whether to record particles spawned on the particle thread too.</param>
    /// <param name="limit">How many spawn calls and distinct spawn frames to keep.</param>
    public ParticleCapture Capture(bool includeOffThread = true, int limit = 10_000) =>
        CaptureCore(includeOffThread, limit, seeded: false);

    /// <summary>Records particle spawns and, when requested, the active Pharos scenario seed.</summary>
    /// <param name="seeded">True to require and record the active Pharos scenario seed; null is invalid.</param>
    /// <exception cref="ArgumentNullException"><paramref name="seeded"/> is null.</exception>
    /// <exception cref="InvalidOperationException">The seed was requested outside an active seeded Pharos scenario.</exception>
    public ParticleCapture Capture(bool? seeded)
    {
        if (seeded is null) throw new ArgumentNullException(nameof(seeded));
        return CaptureCore(includeOffThread: true, limit: 10_000, seeded.Value);
    }

    private ParticleCapture CaptureCore(bool includeOffThread, int limit, bool seeded)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(limit);
        ClientMain game = ClientGame.Require(_client);
        int? seed = RandomSeeding.ActiveClientSeed;
        if (seeded && seed is null)
        {
            throw new InvalidOperationException("Capture(seeded: true) requires an active Pharos seeded scenario.");
        }

        ModOwners owners = _client.RunOnClientThread(() => ModOwners.Of(game.api));
        ParticleCapture capture = new(_client, game, owners, includeOffThread, limit, seeded ? seed : null);
        lock (s_lock) s_captures = [.. s_captures, capture];
        return capture;
    }

    internal static void Stop(ParticleCapture capture)
    {
        lock (s_lock) s_captures = s_captures.Where(c => !ReferenceEquals(c, capture)).ToArray();
    }

    internal static void StopFor(ClientMain game)
    {
        ParticleCapture[] captures = s_captures;
        foreach (ParticleCapture capture in captures) capture.StopFor(game);
    }

    private SystemRenderParticles System() =>
        Internals.ParticleSystem(Internals.Manager(ClientGame.Require(_client)))
        ?? throw new InvalidOperationException("The client has no particle system yet: it has not started a game.");

    // API providers such as SimpleParticleProperties are shared across mods, so their assembly
    // does not identify who requested a spawn. Resolve the callsite while it is still available.
    internal static void BeforeManagerSpawn(
        ParticleManager __instance,
        IParticlePropertiesProvider properties,
        out ManagerSpawnScope __state)
    {
        __state = new ManagerSpawnScope(s_currentCaller, s_insideParticleManagerSpawn);
        s_insideParticleManagerSpawn = true;
        try
        {
            (ParticleCapture[] captures, Type? callerType) = Callsite(__instance);
            s_currentCaller = callerType;
            // ParticleManager routes Async providers through its queue only from the main
            // thread. Calls made from a worker go straight to the off-thread pool, so keeping
            // an origin for those calls would poison attribution if the provider is reused.
            if (!ShouldQueueAsyncOrigin(properties.Async, Environment.CurrentManagedThreadId, RuntimeEnv.MainThreadId)) return;

            ProviderAttribution? attribution = null;
            bool hasQueuedOrigins = s_providerAttribution.TryGetValue(properties, out attribution) && !attribution.AsyncOrigins.IsEmpty;
            if (captures.Length == 0 && !hasQueuedOrigins) return;

            attribution ??= s_providerAttribution.GetValue(properties, static _ => new ProviderAttribution());
            long frame = captures.Length == 0 ? 0 : captures[0].CurrentFrame;
            long[]? captureIds = captures.Length == 0 ? null : captures.Select(capture => capture.Id).ToArray();
            attribution.AsyncOrigins.Enqueue(new SpawnOrigin(callerType, frame, captureIds));
        }
        catch (Exception)
        {
            // Attribution is best-effort and must not change a game's particle-spawn outcome.
            s_currentCaller = __state.CallerType;
        }
    }

    internal static bool ShouldQueueAsyncOrigin(bool isAsync, int currentThreadId, int mainThreadId) =>
        isAsync && currentThreadId == mainThreadId;

    internal static void BeforeManagerSpawnOffThread(
        ParticleManager __instance,
        IParticlePropertiesProvider particleProperties,
        out ManagerSpawnScope __state)
    {
        __state = new ManagerSpawnScope(s_currentCaller, s_insideParticleManagerSpawn);
        s_insideParticleManagerSpawn = true;
        try
        {
            (_, s_currentCaller) = Callsite(__instance);
        }
        catch (Exception)
        {
            s_currentCaller = null;
        }
    }

    internal static void BeforeManagerSpawnSimple(ParticleManager __instance, out ManagerSpawnScope __state)
    {
        __state = new ManagerSpawnScope(s_currentCaller, s_insideParticleManagerSpawn);
        s_insideParticleManagerSpawn = true;
        try
        {
            (_, s_currentCaller) = Callsite(__instance);
        }
        catch (Exception)
        {
            s_currentCaller = null;
        }
    }

    internal static Exception? AfterManagerSpawn(Exception? __exception, ManagerSpawnScope __state)
    {
        s_currentCaller = __state.CallerType;
        s_insideParticleManagerSpawn = __state.WasInsideManager;
        return __exception;
    }

    internal static void BeforeAsyncParticleTick(out bool __state)
    {
        __state = s_drainingAsyncParticleQueue;
        s_drainingAsyncParticleQueue = true;
    }

    internal static Exception? AfterAsyncParticleTick(Exception? __exception, bool __state)
    {
        s_drainingAsyncParticleQueue = __state;
        return __exception;
    }

    private static (ParticleCapture[] Captures, Type? CallerType) Callsite(ParticleManager manager)
    {
        ClientMain game = Internals.Game(Internals.ParticleSystem(manager));
        ParticleCapture[] captures = [.. s_captures.Where(capture => capture.IsOf(game))];
        Type? callerType = null;
        if (captures.Length > 0)
        {
            foreach (StackFrame frame in new StackTrace(skipFrames: 1, fNeedFileInfo: false).GetFrames() ?? [])
            {
                Type? candidate = frame.GetMethod()?.DeclaringType;
                if (candidate == null || !captures.Any(c => c.ModOf(candidate) != null)) continue;
                callerType = candidate;
                break;
            }
        }

        return (captures, callerType);
    }

    // Capture only instances the engine added during this call; never re-read provider getters,
    // since properties such as Pos and Quantity can draw random values.
    internal static void BeforeSpawn(
        ParticlePoolQuads __instance,
        IParticlePropertiesProvider particleProperties,
        out SpawnStart __state)
    {
        try
        {
            ParticleBase? firstAlive = s_captures.Length == 0 ? null : __instance.ParticlesPool.FirstAlive;
            Type? callerType = s_currentCaller;
            long frame = 0;
            long[]? captureIds = null;
            if (Internals.OffThread(__instance) && s_drainingAsyncParticleQueue && !s_insideParticleManagerSpawn &&
                s_providerAttribution.TryGetValue(particleProperties, out ProviderAttribution? attribution) &&
                attribution.AsyncOrigins.TryDequeue(out SpawnOrigin origin))
            {
                callerType = origin.CallerType;
                frame = origin.Frame;
                captureIds = origin.CaptureIds;
            }

            __state = new SpawnStart(firstAlive, callerType, frame, captureIds);
        }
        catch (Exception)
        {
            __state = default;
        }
    }

    // Records what the pool accepted. Installed by ClientInspectionPatches; runs on the spawning thread.
    internal static void AfterSpawn(ParticlePoolQuads __instance, IParticlePropertiesProvider particleProperties, int __result, SpawnStart __state)
    {
        ClientMain game;
        bool offThread;
        try
        {
            game = Internals.Game(__instance);
            offThread = Internals.OffThread(__instance);
        }
        catch (Exception)
        {
            return;
        }

        if (offThread && __result == 0)
        {
            AsyncCounters counters = s_asyncCounters.GetValue(game, static _ => new AsyncCounters());
            Interlocked.Increment(ref counters.DroppedRequests);
        }

        ParticleCapture[] captures = s_captures;
        if (captures.Length == 0) return;

        // Inspection never breaks the game: whatever goes wrong here stays here.
        try
        {
            ParticleCapture[] matching = [.. captures.Where(c => c.IsOf(game) && (!offThread || c.IncludeOffThread))];
            if (matching.Length == 0) return;

            List<ParticleGeneric> particles = NewlySpawned(__instance.ParticlesPool, __state.FirstAlive, __result);
            ParticlePropertiesSnapshot? properties = particles.Count == 0 ? null : ParticlePropertiesSnapshot.From(particles);
            SpawnedParticles spawned = Snapshot(particleProperties, __result, offThread, properties);
            Type providerType = __state.CallerType ?? particleProperties.GetType();
            foreach (ParticleCapture capture in matching)
            {
                long frame = __state.CaptureIds?.Contains(capture.Id) == true ? __state.Frame : capture.CurrentFrame;
                capture.Add(spawned with { Mod = capture.ModOf(providerType) }, frame);
            }
        }
        catch (Exception)
        {
        }
    }

    private static List<ParticleGeneric> NewlySpawned(FastParticlePool pool, ParticleBase? previousHead, int count)
    {
        List<ParticleGeneric> particles = new(Math.Max(0, count));
        ParticleBase? current = pool.FirstAlive;
        while (current != null && !ReferenceEquals(current, previousHead) && particles.Count < count)
        {
            if (current is ParticleGeneric particle) particles.Add(particle);
            current = current.Next;
        }

        return particles;
    }

    private static SpawnedParticles Snapshot(
        IParticlePropertiesProvider properties,
        int spawned,
        bool offThread,
        ParticlePropertiesSnapshot? actual)
    {
        if (properties is SimpleParticleProperties simple)
        {
            return new SpawnedParticles(simple.GetType().Name, simple.ParticleModel, spawned, simple.MinPos?.Clone(), simple.MinQuantity,
                simple.Color, simple.LifeLength, simple.MinSize, offThread, simple.Async)
            {
                Properties = actual,
            };
        }

        // Do not invoke arbitrary provider getters here: the game already evaluated them per particle.
        return new SpawnedParticles(properties.GetType().Name, properties.ParticleModel, spawned, null, null, null, null, null,
            offThread, properties.Async)
        {
            Properties = actual,
        };
    }

    private static class Internals
    {
        [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "particleManager")]
        public static extern ref ParticleManager Manager(ClientMain game);

        [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "particleSystem")]
        public static extern ref SystemRenderParticles ParticleSystem(ParticleManager manager);

        [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "mainthreadpools")]
        public static extern ref IParticlePool[] MainThreadPools(SystemRenderParticles system);

        [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "offthreadpools")]
        public static extern ref IParticlePool[] OffThreadPools(SystemRenderParticles system);

        [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "game")]
        public static extern ref ClientMain Game(ParticlePoolQuads pool);

        [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "game")]
        public static extern ref ClientMain Game(ClientSystem system);

        [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "offthread")]
        public static extern ref bool OffThread(ParticlePoolQuads pool);

        [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "particleLevel")]
        public static extern ref int ParticleLevel(ClientMain game);
    }
}
