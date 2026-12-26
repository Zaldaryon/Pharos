using System.Collections;
using System.Collections.Concurrent;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.ExceptionServices;
using HarmonyLib;
using Vintagestory.API.Common;
using Vintagestory.Common;
using Vintagestory.Server;
using Zaldaryon.Pharos.World;
using Zaldaryon.Pharos.XUnit.Execution;

namespace Zaldaryon.Pharos.Server;

/// <summary>Background systems the virtual clock can take over.</summary>
[Flags]
public enum BackgroundSystems
{
    /// <summary>No background systems.</summary>
    None = 0,
    /// <summary>Lighting work queued by block changes.</summary>
    Lighting = 1 << 0,
    /// <summary>Random block tick selection.</summary>
    RandomTicks = 1 << 1,
    /// <summary>Creature spawn searches.</summary>
    CreatureSpawning = 1 << 2,
    /// <summary>Chunk loading, generation and saving.</summary>
    Chunks = 1 << 3,
    /// <summary>Asynchronous pathfinding requests.</summary>
    Pathfinding = 1 << 4,
    /// <summary>Every background system Pharos can take over.</summary>
    All = Lighting | RandomTicks | CreatureSpawning | Chunks | Pathfinding,
}

/// <summary>Runs selected server background systems at fixed points in each virtual-clock tick.</summary>
/// <remarks>
/// Use with a seeded server and an active <see cref="VirtualClock"/>. It slows the server because
/// work that normally overlaps the game thread now runs in sequence. Systems Pharos cannot safely
/// take over are listed in <see cref="Skipped"/>; check that list when the test needs every system.
/// </remarks>
public sealed class LockstepBackground : IDisposable
{
    private const int PauseTimeoutMs = 15000;
    private const int StableSpawnerMs = 600;

    private static readonly FieldInfo? s_threadName = AccessTools.Field(typeof(ServerThread), "threadName");
    private static readonly FieldInfo? s_threadPaused = AccessTools.Field(typeof(ServerThread), "paused");
    private static readonly FieldInfo? s_systems = AccessTools.Field(typeof(ServerMain), "Systems");
    private static readonly FieldInfo? s_chunkThread = AccessTools.Field(typeof(ServerMain), "chunkThread");
    private static readonly Type? s_supplyChunksType = AccessTools.TypeByName("Vintagestory.Server.ServerSystemSupplyChunks");
    private static readonly Type? s_loadSaveType = AccessTools.TypeByName("Vintagestory.Server.ServerSystemLoadAndSaveGame");
    private static readonly Type? s_unloadChunksType = AccessTools.TypeByName("Vintagestory.Server.ServerSystemUnloadChunks");
    private static readonly Type? s_pathfindingType = AccessTools.TypeByName("Vintagestory.Essentials.PathfindingAsync");
    private static readonly FieldInfo? s_entitySimPhysicsManager = AccessTools.Field(typeof(ServerSystemEntitySimulation), "physicsManager");
    private static readonly FieldInfo? s_physicsTickAccum = AccessTools.Field(typeof(PhysicsManager), "physicsTickAccum");
    private static readonly FieldInfo? s_physicsAttrUpdateAccum = AccessTools.Field(typeof(PhysicsManager), "attrUpdateAccum");

    private readonly EmbeddedServerHost _host;
    private readonly ServerMain _server;
    private readonly int _seed;
    private readonly int _tickMs;
    private readonly List<IDisposable> _threadHolds = [];
    private readonly List<string> _takenOver = [];
    private readonly List<string> _skipped = [];
    private readonly ReadOnlyCollection<string> _takenOverView;
    private readonly ReadOnlyCollection<string> _skippedView;
    private readonly ServerSystemRelight? _relight;
    private readonly ServerSystemBlockSimulation? _blockSimulation;
    private readonly ServerSystemEntitySpawner? _spawner;
    private readonly object? _chunkThread;
    private readonly object? _supplyChunks;
    private readonly object? _loadSave;
    private readonly object? _unloadChunks;
    private readonly object? _pathfinder;
    private readonly MethodInfo? _pathProcessQueue;
    private readonly FieldInfo? _pathQueue;
    private readonly object? _pathAstar;
    private readonly FieldInfo? _blockRandom;
    private readonly FieldInfo? _spawnerRandom;
    private readonly FieldInfo? _spawnerMultithreaded;
    private readonly FieldInfo? _spawnerPaused;
    private readonly FieldInfo? _chunkAdditionalThreads;
    private readonly FieldInfo? _serverRequestedChunks;
    private readonly FieldInfo? _fastChunkQueue;
    private readonly FieldInfo? _simpleLoadRequests;
    private readonly FieldInfo? _peekChunkQueue;
    private readonly FieldInfo? _testChunkQueue;
    private readonly object? _originalBlockRandom;
    private readonly object? _originalSpawnerRandom;
    private long _spawnerOriginalFlags;
    private readonly int _spawnerThreadId;
    private long _randomTickRemainderMs;
    private int _randomTickPass;
    private int _pathRequestsAtTickStart;
    private long _ticks;
    private bool _disposed;
    private bool _lightingEnabled;
    private bool _randomTicksEnabled;
    private bool _chunksEnabled;
    private bool _pathfindingEnabled;
    private bool _spawnerStateOwned;
    private bool _spawnerGateInstalled;
    private SpawnerGate? _spawnerGate;
    private bool _scheduleCreatureSpawner;
    private long _spawnerLastPassMs;
    private bool _registered;

    internal LockstepBackground(EmbeddedServerHost host, BackgroundSystems systems)
    {
        ArgumentNullException.ThrowIfNull(host);
        if ((systems & ~BackgroundSystems.All) != 0) throw new ArgumentOutOfRangeException(nameof(systems), systems, "The selection contains unknown background systems.");
        if (!host.IsRunning) throw new InvalidOperationException("The server is not running.");
        if (host.VirtualClock is not { IsActive: true }) throw new InvalidOperationException("Lockstep background work needs an active virtual clock.");
        _seed = host.Random.CurrentSeed ?? throw new InvalidOperationException("Lockstep background work needs a seeded server. Apply [Seeded] or call Host.Random.Seed first.");
        _tickMs = host.VirtualClock.TickMs;
        if (host.Server.Suspended) throw new InvalidOperationException("Lockstep background work cannot start while the server is suspended.");

        _host = host;
        _server = host.Server;
        _spawnerThreadId = Environment.CurrentManagedThreadId;
        _takenOverView = _takenOver.AsReadOnly();
        _skippedView = _skipped.AsReadOnly();

        ServerSystem[] serverSystems = s_systems?.GetValue(_server) as ServerSystem[] ?? [];
        _relight = serverSystems.OfType<ServerSystemRelight>().FirstOrDefault();
        _blockSimulation = serverSystems.OfType<ServerSystemBlockSimulation>().FirstOrDefault();
        _spawner = serverSystems.OfType<ServerSystemEntitySpawner>().FirstOrDefault();
        _chunkThread = s_chunkThread?.GetValue(_server);
        if (_chunkThread != null)
        {
            ServerSystem[] chunkSystems = AccessTools.Field(_chunkThread.GetType(), "serversystems")?.GetValue(_chunkThread) as ServerSystem[] ?? [];
            _supplyChunks = chunkSystems.FirstOrDefault(s => s_supplyChunksType?.IsInstanceOfType(s) == true);
            _loadSave = chunkSystems.FirstOrDefault(s => s_loadSaveType?.IsInstanceOfType(s) == true);
            _unloadChunks = chunkSystems.FirstOrDefault(s => s_unloadChunksType?.IsInstanceOfType(s) == true);
            _chunkAdditionalThreads = AccessTools.Field(_chunkThread.GetType(), "additionalWorldGenThreadsCount");
        }

        if (_blockSimulation != null)
        {
            _blockRandom = AccessTools.Field(typeof(ServerSystemBlockSimulation), "rand");
            _originalBlockRandom = _blockRandom?.GetValue(_blockSimulation);
        }
        if (_spawner != null)
        {
            _spawnerRandom = AccessTools.Field(typeof(ServerSystemEntitySpawner), "rand");
            _originalSpawnerRandom = _spawnerRandom?.GetValue(_spawner);
            _spawnerMultithreaded = AccessTools.Field(typeof(ServerSystemEntitySpawner), "multithreaded");
            _spawnerPaused = AccessTools.Field(typeof(ServerSystemEntitySpawner), "paused");
        }

        _serverRequestedChunks = AccessTools.Field(typeof(ServerMain), "requestedChunkColumns");
        _fastChunkQueue = AccessTools.Field(typeof(ServerMain), "fastChunkQueue");
        _simpleLoadRequests = AccessTools.Field(typeof(ServerMain), "simpleLoadRequests");
        _peekChunkQueue = AccessTools.Field(typeof(ServerMain), "peekChunkColumnQueue");
        _testChunkQueue = AccessTools.Field(typeof(ServerMain), "testChunkExistsQueue");

        if (s_pathfindingType != null)
        {
            _pathfinder = _server.Api.ModLoader.Systems.FirstOrDefault(s => s.GetType() == s_pathfindingType);
            if (_pathfinder != null)
            {
                _pathProcessQueue = AccessTools.Method(s_pathfindingType, "ProcessQueue");
                _pathQueue = AccessTools.Field(s_pathfindingType, "PathfinderTasks");
                _pathAstar = AccessTools.Field(s_pathfindingType, "astar_offthread")?.GetValue(_pathfinder);
            }
        }

        try
        {
            TakeOver(systems);
            AlignTickPhase(serverSystems);
        }
        catch
        {
            ReleaseCore();
            throw;
        }
    }

    private void AlignTickPhase(ServerSystem[] serverSystems)
    {
        // Rebase server systems, tick listeners and physics sub-step accumulators to the virtual clock's
        // starting timestamp so wall-clock boot/wait jitter cannot phase-shift deterministic replays.
        long now = _host.ServerNowMs;
        foreach (ServerSystem system in serverSystems)
        {
            system.millisecondsSinceStart = now;
        }

        if (_server.EventManager is { } events)
        {
            foreach (GameTickListener listener in ListenerWatermark.Internals.LiveEntityListeners(events))
            {
                if (listener != null) listener.LastUpdateMilliseconds = now;
            }

            foreach (GameTickListenerBlock listener in ListenerWatermark.Internals.LiveBlockListeners(events))
            {
                if (listener != null) listener.LastUpdateMilliseconds = now;
            }
        }

        ServerSystemEntitySimulation? entitySim = serverSystems.OfType<ServerSystemEntitySimulation>().FirstOrDefault();
        if (entitySim != null && s_entitySimPhysicsManager?.GetValue(entitySim) is PhysicsManager physics)
        {
            s_physicsTickAccum?.SetValue(physics, 0f);
            s_physicsAttrUpdateAccum?.SetValue(physics, 0f);
        }
    }

    /// <summary>Systems the host successfully took over.</summary>
    public IReadOnlyList<string> TakenOver => _takenOverView;

    /// <summary>Requested systems Pharos could not take over, with the reason.</summary>
    public IReadOnlyList<string> Skipped => _skippedView;

    /// <summary>How many virtual ticks ran while this scope was active.</summary>
    public long Ticks => Interlocked.Read(ref _ticks);

    internal int CreatureSpawnerPasses => _spawnerGate?.Passes ?? 0;

    internal LockstepBackgroundInfo Info =>
        new("lockstep", _tickMs, _seed, [.. _takenOver], [.. _skipped], Ticks);

    internal void MarkRegistered() => _registered = true;

    private void TakeOver(BackgroundSystems systems)
    {
        if (systems.HasFlag(BackgroundSystems.Lighting))
            TakeOverThreaded("lighting", _relight, "Relight", "Lighting");

        if (systems.HasFlag(BackgroundSystems.RandomTicks))
            TakeOverThreaded("random ticks", _blockSimulation, "ServerBlockTicks", "RandomTicks");

        if (systems.HasFlag(BackgroundSystems.CreatureSpawning)) TakeOverSpawner();
        if (systems.HasFlag(BackgroundSystems.Chunks)) TakeOverChunks();
        if (systems.HasFlag(BackgroundSystems.Pathfinding)) TakeOverPathfinding();
    }

    private void TakeOverThreaded(string name, ServerSystem? system, string threadName, string displayName)
    {
        if (system == null)
        {
            Skip(name, "the server does not expose this system");
            return;
        }

        ServerThread? thread = FindThread(threadName);
        if (thread == null)
        {
            Skip(name, $"the {threadName} thread is unavailable");
            return;
        }

        IDisposable? hold = TryPause(thread, out string? reason);
        if (hold == null)
        {
            Skip(name, reason ?? "the background thread could not be paused");
            return;
        }

        _threadHolds.Add(hold);
        _takenOver.Add(displayName);
        if (displayName == "Lighting") _lightingEnabled = true;
        if (displayName == "RandomTicks") _randomTicksEnabled = true;
    }

    private void TakeOverSpawner()
    {
        if (_spawner == null || _spawnerRandom == null || _spawnerMultithreaded == null || _spawnerPaused == null)
        {
            Skip("creature spawning", "the server does not expose the spawner controls");
            return;
        }

        bool multithreaded = (bool)(_spawnerMultithreaded.GetValue(_spawner) ?? false);
        bool paused = (bool)(_spawnerPaused.GetValue(_spawner) ?? false);
        if (paused)
        {
            Skip("creature spawning", "the spawner was already paused");
            return;
        }

        _spawnerOriginalFlags = (multithreaded ? 1L : 0L) | (paused ? 2L : 0L);
        _spawnerPaused.SetValue(_spawner, true);
        _spawnerStateOwned = true;
        if (multithreaded && !WaitForSpawnerIdle())
        {
            _spawnerPaused.SetValue(_spawner, paused);
            _spawnerStateOwned = false;
            Skip("creature spawning", "an in-flight spawn search did not finish");
            return;
        }

        SpawnerGate gate = new(_host, _spawner, _spawnerRandom, _seed, _spawnerThreadId);
        if (!LockstepBackgroundHooks.AttachSpawner(_spawner, gate))
        {
            _spawnerPaused.SetValue(_spawner, paused);
            _spawnerStateOwned = false;
            Skip("creature spawning", "the spawner pass could not be gated");
            return;
        }

        _spawnerGateInstalled = true;
        _spawnerGate = gate;
        gate.Pause();
        _spawnerMultithreaded.SetValue(_spawner, false);

        _takenOver.Add("CreatureSpawning");
    }

    private bool WaitForSpawnerIdle()
    {
        Stopwatch wait = Stopwatch.StartNew();
        long lastStarted = BackgroundWork.Started(BackgroundWork.Kind.Spawner);
        long stableSince = wait.ElapsedMilliseconds;
        while (wait.ElapsedMilliseconds < PauseTimeoutMs)
        {
            long started = BackgroundWork.Started(BackgroundWork.Kind.Spawner);
            long finished = BackgroundWork.Finished(BackgroundWork.Kind.Spawner);
            if (started == finished)
            {
                if (started != lastStarted)
                {
                    lastStarted = started;
                    stableSince = wait.ElapsedMilliseconds;
                }
                else if (wait.ElapsedMilliseconds - stableSince >= StableSpawnerMs)
                {
                    return true;
                }
            }
            else
            {
                lastStarted = started;
                stableSince = wait.ElapsedMilliseconds;
            }

            Thread.Sleep(5);
        }

        return false;
    }

    private void TakeOverChunks()
    {
        if (_chunkThread == null || _supplyChunks == null || _loadSave == null || _unloadChunks == null || _chunkAdditionalThreads == null)
        {
            Skip("chunks", "the chunk loading pipeline is unavailable");
            return;
        }

        if (PendingChunkRequests() != 0)
        {
            Skip("chunks", "chunk requests are already in flight; let them settle before enabling lockstep");
            return;
        }

        int additionalThreads = (int)(_chunkAdditionalThreads.GetValue(_chunkThread) ?? 0);
        if (additionalThreads != 0)
        {
            Skip("chunks", "the server uses parallel world-generation workers that Pharos cannot schedule deterministically");
            return;
        }

        ServerThread? thread = FindThread("chunkdbthread");
        if (thread == null)
        {
            Skip("chunks", "the chunkdbthread is unavailable");
            return;
        }

        IDisposable? hold = TryPause(thread, out string? reason);
        if (hold == null)
        {
            Skip("chunks", reason ?? "the chunk thread could not be paused");
            return;
        }

        _threadHolds.Add(hold);
        // With no helper workers, chunkdbthread's pause leaves its internal pause counter set.
        // Clear it so the same chunk pipeline can run synchronously on the game thread.
        Invoke(_supplyChunks, "ResumeAllWorldgenThreads");

        _chunksEnabled = true;
        _takenOver.Add("Chunks");
    }

    private void TakeOverPathfinding()
    {
        if (_pathfinder == null || _pathProcessQueue == null || _pathAstar == null || _pathQueue == null)
        {
            Skip("pathfinding", "VSEssentials is not loaded or its async pathfinder API is unavailable");
            return;
        }

        ServerThread? thread = FindThread("ai-pathfinding");
        if (thread == null)
        {
            Skip("pathfinding", "the ai-pathfinding thread is unavailable");
            return;
        }

        IDisposable? hold = TryPause(thread, out string? reason);
        if (hold == null)
        {
            Skip("pathfinding", reason ?? "the pathfinding thread could not be paused");
            return;
        }

        _threadHolds.Add(hold);
        if (!LockstepBackgroundHooks.AttachPathfinder(_pathfinder))
        {
            _threadHolds.Remove(hold);
            hold.Dispose();
            Skip("pathfinding", "the game-thread pathfinder callback could not be gated");
            return;
        }

        _pathfindingEnabled = true;
        _takenOver.Add("Pathfinding");
    }

    // Balance measurements need actual native searches, not merely exclusion of
    // off-thread work. Keep the native main-thread queue consumer active and
    // admit searches solely through the virtual-clock scheduler.
    internal void ScheduleCreatureSpawner()
    {
        _host.RunOnGameThread(() =>
        {
            if (_disposed || _spawnerGate == null)
                throw new InvalidOperationException("The native spawner is not owned by this scope.");
            _spawnerGate.EnableManual();
            _spawnerMultithreaded!.SetValue(_spawner, true);
            _spawnerPaused!.SetValue(_spawner, false);
            _spawnerLastPassMs = _host.VirtualClock!.ElapsedMilliseconds;
            _scheduleCreatureSpawner = true;
        });
    }

    private void AdvanceCreatureSpawner()
    {
        long now = _host.VirtualClock!.ElapsedMilliseconds;
        long elapsed = now - _spawnerLastPassMs;
        int interval = Math.Max(0, _spawner!.GetUpdateInterval());
        if (elapsed <= 0 || elapsed < interval) return;
        _spawnerGate!.RunManual(() => LockstepBackgroundHooks.RunSpawnerPass(_spawner!, elapsed / 1000f));
        _spawnerLastPassMs = now;
    }

    internal void BeforeTick()
    {
        if (_disposed) return;
        _pathRequestsAtTickStart = _pathfindingEnabled ? CountOf(_pathQueue?.GetValue(_pathfinder)) : 0;
    }

    internal void AfterTick()
    {
        if (_disposed) return;
        long tick = Interlocked.Increment(ref _ticks);
        if (_scheduleCreatureSpawner) AdvanceCreatureSpawner();
        if (_lightingEnabled) _relight!.ProcessLightingQueue();
        if (_randomTicksEnabled) AdvanceRandomTicks(tick);
        if (_chunksEnabled) DrainChunkWork();
        if (_pathfindingEnabled) RunPathfindingPass(_pathRequestsAtTickStart);
    }

    private void AdvanceRandomTicks(long tick)
    {
        int interval = _blockSimulation!.GetUpdateInterval();
        if (interval <= 0) interval = _host.VirtualClock?.TickMs ?? 50;
        _randomTickRemainderMs += _host.VirtualClock?.TickMs ?? 0;
        while (_randomTickRemainderMs >= interval)
        {
            _randomTickRemainderMs -= interval;
            int pass = _randomTickPass++;
            _blockRandom!.SetValue(_blockSimulation, new Random(RandomStreams.Mix(_seed, $"lockstep:block-ticks:{tick}:{pass}")));
            _blockSimulation.OnSeparateThreadTick();
        }
    }

    private void DrainChunkWork()
    {
        // The game-thread callbacks queued by these passes commit completed columns after this
        // hook returns. The next virtual tick can then advance the next generation stage.
        Invoke(_supplyChunks!, "OnSeparateThreadTick");
        Invoke(_loadSave!, "OnSeparateThreadTick");
        Invoke(_unloadChunks!, "OnSeparateThreadTick");
    }

    private int PendingChunkRequests() =>
        CountOf(_serverRequestedChunks?.GetValue(_server)) +
        CountOf(_chunkThread == null ? null : AccessTools.Field(_chunkThread.GetType(), "requestedChunkColumns")?.GetValue(_chunkThread)) +
        CountOf(_fastChunkQueue?.GetValue(_server)) +
        CountOf(_simpleLoadRequests?.GetValue(_server)) +
        CountOf(_peekChunkQueue?.GetValue(_server)) +
        CountOf(_testChunkQueue?.GetValue(_server));

    private void RunPathfindingPass(int count)
    {
        if (count > 0) _pathProcessQueue!.Invoke(_pathfinder, [_pathAstar, count]);
    }

    private void Skip(string name, string reason) => _skipped.Add($"{name}: {reason}");

    private ServerThread? FindThread(string name)
    {
        if (AccessTools.Field(typeof(ServerMain), "ServerThreadLoops")?.GetValue(_server) is not IEnumerable threads) return null;
        foreach (object? item in threads)
        {
            if (item is ServerThread thread && Equals(s_threadName?.GetValue(thread), name)) return thread;
        }

        return null;
    }

    private static IDisposable? TryPause(ServerThread thread, out string? reason)
    {
        reason = null;
        if (!thread.Alive)
        {
            reason = "the background thread has stopped";
            return null;
        }
        if (thread.ShouldPause || s_threadPaused?.GetValue(thread) is true)
        {
            reason = "the background thread was already paused";
            return null;
        }

        thread.ShouldPause = true;
        Stopwatch wait = Stopwatch.StartNew();
        while (s_threadPaused?.GetValue(thread) is not true)
        {
            if (!thread.Alive || wait.ElapsedMilliseconds >= PauseTimeoutMs)
            {
                thread.ShouldPause = false;
                reason = !thread.Alive ? "the background thread stopped while pausing" : "the background thread did not pause in time";
                return null;
            }

            Thread.Sleep(1);
        }

        return new ThreadHold(thread);
    }

    private static int CountOf(object? collection) => collection switch
    {
        null => 0,
        ICollection c => c.Count,
        _ => AccessTools.Property(collection.GetType(), "Count")?.GetValue(collection) is int count ? count : 0,
    };

    private static void Invoke(object target, string methodName)
    {
        MethodInfo method = AccessTools.Method(target.GetType(), methodName)
            ?? throw new MissingMethodException(target.GetType().FullName, methodName);
        try
        {
            method.Invoke(target, null);
        }
        catch (TargetInvocationException ex) when (ex.InnerException != null)
        {
            ExceptionDispatchInfo.Capture(ex.InnerException).Throw();
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed) return;
        _host.RunOnGameThread(ReleaseCore);
    }

    internal void DisposeOnGameThread() => ReleaseCore();

    private void ReleaseCore()
    {
        if (_disposed) return;
        _disposed = true;
        if (_spawnerStateOwned && _spawner != null)
        {
            bool multithreaded = (_spawnerOriginalFlags & 1) != 0;
            bool paused = (_spawnerOriginalFlags & 2) != 0;
            _spawnerPaused?.SetValue(_spawner, true);
            if (_spawnerGateInstalled) LockstepBackgroundHooks.DetachSpawner(_spawner);
            if (_originalSpawnerRandom != null) _spawnerRandom?.SetValue(_spawner, _originalSpawnerRandom);
            _spawnerMultithreaded?.SetValue(_spawner, multithreaded);
            _spawnerPaused?.SetValue(_spawner, paused);
            _spawnerStateOwned = false;
            _spawnerGateInstalled = false;
        }

        if (_randomTicksEnabled && _blockSimulation != null && _originalBlockRandom != null)
            _blockRandom?.SetValue(_blockSimulation, _originalBlockRandom);
        if (_pathfindingEnabled && _pathfinder != null) LockstepBackgroundHooks.DetachPathfinder(_pathfinder);
        for (int i = _threadHolds.Count - 1; i >= 0; i--) _threadHolds[i].Dispose();
        _threadHolds.Clear();
        if (_registered) _host.EndLockstepBackground(this, Info);
    }

    private sealed class ThreadHold(ServerThread thread) : IDisposable
    {
        public void Dispose() => thread.ShouldPause = false;
    }

    internal sealed class SpawnerGate(EmbeddedServerHost host, ServerSystemEntitySpawner spawner, FieldInfo randomField, int seed, int gameThreadId)
    {
        private readonly object _sync = new();
        private bool _paused;
        private bool _manualOnly;
        private bool _manualPass;
        private int _active;
        private int _pass;

        public int Active { get { lock (_sync) return _active; } }
        internal int Passes { get { lock (_sync) return _pass; } }

        public void Pause()
        {
            lock (_sync)
            {
                _paused = true;
                while (_active > 0) Monitor.Wait(_sync, 10);
            }
        }

        internal void EnableManual()
        {
            lock (_sync) _manualOnly = true;
        }

        internal void RunManual(System.Action action)
        {
            if (Environment.CurrentManagedThreadId != gameThreadId)
                throw new InvalidOperationException("A manual spawn search must run on the game thread.");
            lock (_sync) _manualPass = true;
            try { action(); }
            finally { lock (_sync) _manualPass = false; }
        }

        public bool TryEnter()
        {
            lock (_sync)
            {
                bool isGameThread = Environment.CurrentManagedThreadId == gameThreadId;
                if ((_paused && !isGameThread) || (_manualOnly && (!isGameThread || !_manualPass))) return false;
                _active++;
                if (isGameThread)
                {
                    try
                    {
                        int tick = checked(host.TickCount + 1);
                        int pass = _pass++;
                        randomField.SetValue(spawner, new Random(RandomStreams.Mix(seed, $"lockstep:creature-spawner:{tick}:{pass}")));
                    }
                    catch
                    {
                        _active--;
                        Monitor.PulseAll(_sync);
                        throw;
                    }
                }
                return true;
            }
        }

        public void Exit()
        {
            lock (_sync)
            {
                _active--;
                Monitor.PulseAll(_sync);
            }
        }
    }
}

internal sealed record LockstepBackgroundInfo(string Mode, int TickMs, int Seed, string[] TakenOver, string[] Skipped, long Ticks);

internal static class LockstepBackgroundHooks
{
    private const string HarmonyId = "zaldaryon.pharos.lockstep-background";
    private static readonly object s_lock = new();
    private static readonly Harmony s_harmony = new(HarmonyId);
    private static readonly ConcurrentDictionary<object, LockstepBackground.SpawnerGate> s_spawners = new();
    private static readonly ConcurrentDictionary<object, byte> s_pathfinders = new();
    private static bool s_spawnerPatchInstalled;
    private static MethodInfo? s_spawnerPass;
    private static bool s_pathfinderPatchInstalled;

    public static bool AttachSpawner(ServerSystemEntitySpawner spawner, LockstepBackground.SpawnerGate gate)
    {
        lock (s_lock)
        {
            if (!s_spawnerPatchInstalled)
            {
                MethodInfo? method = AccessTools.Method(typeof(ServerSystemEntitySpawner), "FindMobSpawnPositions_offthread");
                if (method == null) return false;
                s_harmony.Patch(method,
                    prefix: new HarmonyMethod(typeof(LockstepBackgroundHooks), nameof(SpawnerPrefix)),
                    finalizer: new HarmonyMethod(typeof(LockstepBackgroundHooks), nameof(SpawnerFinalizer)));
                s_spawnerPass = method;
                s_spawnerPatchInstalled = true;
            }
            return s_spawners.TryAdd(spawner, gate);
        }
    }

    internal static void RunSpawnerPass(ServerSystemEntitySpawner spawner, float dt)
    {
        MethodInfo method = s_spawnerPass ?? throw new InvalidOperationException("The native spawn search is unavailable.");
        try { method.Invoke(spawner, [dt]); }
        catch (TargetInvocationException ex) when (ex.InnerException != null)
        {
            ExceptionDispatchInfo.Capture(ex.InnerException).Throw();
        }
    }

    public static void DetachSpawner(ServerSystemEntitySpawner spawner) => s_spawners.TryRemove(spawner, out _);

    public static bool AttachPathfinder(object pathfinder)
    {
        lock (s_lock)
        {
            if (!s_pathfinderPatchInstalled)
            {
                MethodInfo? method = AccessTools.Method(pathfinder.GetType(), "OnMainThreadTick");
                if (method == null) return false;
                s_harmony.Patch(method, prefix: new HarmonyMethod(typeof(LockstepBackgroundHooks), nameof(PathfinderMainThreadPrefix)));
                s_pathfinderPatchInstalled = true;
            }
            return s_pathfinders.TryAdd(pathfinder, 0);
        }
    }

    public static void DetachPathfinder(object pathfinder) => s_pathfinders.TryRemove(pathfinder, out _);

    private static bool SpawnerPrefix(ServerSystemEntitySpawner __instance, out LockstepBackground.SpawnerGate? __state)
    {
        __state = null;
        if (!s_spawners.TryGetValue(__instance, out LockstepBackground.SpawnerGate? gate)) return true;
        if (!gate.TryEnter()) return false;
        __state = gate;
        return true;
    }

    private static Exception? SpawnerFinalizer(Exception? __exception, LockstepBackground.SpawnerGate? __state)
    {
        __state?.Exit();
        return __exception;
    }

    private static bool PathfinderMainThreadPrefix(object __instance) => !s_pathfinders.ContainsKey(__instance);

}
