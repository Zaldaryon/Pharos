using System.Reflection;
using Vintagestory.API.Common;
using Vintagestory.API.Server;
using Vintagestory.Server;
using Zaldaryon.Pharos.XUnit;

namespace Zaldaryon.Pharos.Server;

/// <summary>An observable server lifecycle or task event.</summary>
public enum LifecycleEvent
{
    /// <summary>The engine entered a server run phase.</summary>
    ServerRunPhase,
    /// <summary>A mod callback registered with ServerRunPhase ran.</summary>
    ServerRunPhaseHandler,
    /// <summary>The server accepted a suspend request.</summary>
    ServerSuspend,
    /// <summary>The server resumed after being suspended.</summary>
    ServerResume,
    /// <summary>The world save event ran.</summary>
    GameWorldSave,
    /// <summary>A player left the server.</summary>
    PlayerLeave,
    /// <summary>A mod system's Dispose phase ran.</summary>
    ModSystemDispose,
    /// <summary>A main-thread task was queued through IServerEventAPI.</summary>
    MainThreadTaskQueued,
    /// <summary>A tracked main-thread task started.</summary>
    MainThreadTaskStarted,
    /// <summary>A tracked main-thread task completed.</summary>
    MainThreadTaskCompleted,
    /// <summary>A tracked main-thread task threw.</summary>
    MainThreadTaskFailed,
    /// <summary>A timer was registered through IServerEventAPI.</summary>
    TimerRegistered,
    /// <summary>A tracked timer callback ran, either on a tick or when fired explicitly.</summary>
    TimerFired,
    /// <summary>The save game was loaded.</summary>
    SaveGameLoaded,
    /// <summary>A new save game was created.</summary>
    SaveGameCreated,
    /// <summary>World generation startup ran.</summary>
    WorldgenStartup,
    /// <summary>The physics thread started.</summary>
    PhysicsThreadStart,
    /// <summary>Asset finalizer handlers ran.</summary>
    AssetsFinalizers,
    /// <summary>A player disconnected, including when the server is shutting down.</summary>
    PlayerDisconnect,
}

/// <summary>One entry in a server lifecycle log.</summary>
public sealed record LifecycleEventRecord(
    long Sequence,
    LifecycleEvent Kind,
    string Name,
    string? Handler,
    string? Code,
    long? Id,
    long ElapsedMilliseconds,
    bool? Succeeded,
    string? Error);

/// <summary>A server phase and the callbacks registered for it that ran.</summary>
public sealed record ServerRunPhaseRecord(
    EnumServerRunPhase Phase,
    long Sequence,
    long ElapsedMilliseconds,
    IReadOnlyList<ServerRunPhaseHandlerRecord> Handlers);

/// <summary>One callback registered with IServerEventAPI.ServerRunPhase.</summary>
public sealed record ServerRunPhaseHandlerRecord(long Sequence, string Handler, bool Succeeded, string? Error);

/// <summary>A snapshot of a server thread registered with the game.</summary>
public sealed record ServerThreadRecord(string Name, bool IsAlive, bool IsPaused);

/// <summary>The execution state of a queued server main-thread task.</summary>
public enum ServerMainThreadTaskState
{
    /// <summary>The task is queued and has not started.</summary>
    Queued,
    /// <summary>The task is currently running.</summary>
    Running,
    /// <summary>The task returned successfully.</summary>
    Completed,
    /// <summary>The task threw an exception.</summary>
    Failed,
}

/// <summary>A task queued through IServerEventAPI.EnqueueMainThreadTask.</summary>
public sealed record ServerMainThreadTaskRecord(
    long Id,
    string Code,
    string Handler,
    ServerMainThreadTaskState State,
    string? Error);

/// <summary>A server timer registered through IServerEventAPI.Timer.</summary>
public sealed record ServerTimerRecord(long Id, double IntervalSeconds, string Handler, bool IsRegistered);

/// <summary>A bounded summary of the tasks that were pending when DrainAsync began.</summary>
public sealed record MainThreadTaskDrainReport(int Ticks, IReadOnlyList<ServerMainThreadTaskRecord> Tasks);

/// <summary>The recorded lifecycle events from an orderly server shutdown.</summary>
public sealed record ShutdownReport(IReadOnlyList<LifecycleEventRecord> Events)
{
    /// <summary>The ordered player-leave or disconnect, shutdown save and mod-disposal names.</summary>
    public IReadOnlyList<string> Order
    {
        get
        {
            long shutdownSequence = Events.FirstOrDefault(item =>
                item.Kind == LifecycleEvent.ServerRunPhase && item.Name == nameof(EnumServerRunPhase.Shutdown))?.Sequence ?? long.MinValue;
            return Events
                .Where(item => item.Kind is LifecycleEvent.PlayerLeave or LifecycleEvent.PlayerDisconnect or LifecycleEvent.GameWorldSave or LifecycleEvent.ModSystemDispose)
                .Where(item => item.Kind != LifecycleEvent.GameWorldSave || shutdownSequence == long.MinValue || item.Sequence >= shutdownSequence)
                .Select(item => item.Kind switch
                {
                    LifecycleEvent.PlayerLeave or LifecycleEvent.PlayerDisconnect => "PlayerLeave",
                    LifecycleEvent.GameWorldSave => item.Handler ?? "GameWorldSave",
                    LifecycleEvent.ModSystemDispose => item.Handler ?? "ModSystem.Dispose",
                    _ => item.Name,
                })
                .ToArray();
        }
    }
}

/// <summary>Options for a graceful server shutdown.</summary>
public sealed record GracefulOptions
{
    /// <summary>Save the world before stopping the server. Defaults to true.</summary>
    public bool SaveBeforeShutdown { get; init; } = true;
}

/// <summary>A view of the lifecycle events recorded since Record was called.</summary>
public sealed class LifecycleLog : IDisposable
{
    private readonly ServerLifecycleTrace _trace;
    private readonly long _firstSequence;
    private IReadOnlyList<LifecycleEventRecord>? _snapshot;

    internal LifecycleLog(ServerLifecycleTrace trace, long firstSequence)
    {
        _trace = trace;
        _firstSequence = firstSequence;
    }

    /// <summary>The ordered events recorded after this log was created.</summary>
    public IReadOnlyList<LifecycleEventRecord> Events =>
        Volatile.Read(ref _snapshot) ?? _trace.EventsAfter(_firstSequence);

    /// <summary>Disposing a log stops this view from including later entries.</summary>
    public void Dispose() => Interlocked.CompareExchange(ref _snapshot, _trace.EventsAfter(_firstSequence), null);
}

/// <summary>Server startup phases, save, suspend/resume and shutdown operations.</summary>
public sealed class ServerLifecycleDriver
{
    private readonly EmbeddedServerHost _host;
    private readonly ServerLifecycleTrace _trace;
    private readonly SemaphoreSlim _operationGate = new(1, 1);

    internal ServerLifecycleDriver(EmbeddedServerHost host, ServerLifecycleTrace? trace)
    {
        _host = host;
        _trace = trace ?? throw new InvalidOperationException("Lifecycle recording was not installed before this server booted.");
    }

    /// <summary>The run phases observed from server construction through shutdown.</summary>
    public IReadOnlyList<ServerRunPhaseRecord> Phases => _trace.Phases;

    /// <summary>All lifecycle events observed since the server began booting.</summary>
    public IReadOnlyList<LifecycleEventRecord> History => _trace.EventsAfter(1);

    /// <summary>The engine's current server run phase.</summary>
    public EnumServerRunPhase CurrentRunPhase => _host.RunOnGameThread(() => _host.Api.Server.CurrentRunPhase);

    /// <summary>Whether the server is currently suspended.</summary>
    public bool IsSuspended => _host.RunOnGameThread(() => _host.Server.Suspended);

    /// <summary>Whether the server has been asked to shut down.</summary>
    public bool IsShuttingDown => _host.RunOnGameThread(() => _host.Api.Server.IsShuttingDown);

    /// <summary>Starts a log view for lifecycle events recorded from this point onward.</summary>
    [TimeDomain(TimeDomain.None)]
    public LifecycleLog Record() => new(_trace, _trace.LastSequence + 1);

    /// <summary>Suspends the server and waits up to <paramref name="maxWaitMilliseconds"/> for its threads.</summary>
    [TimeDomain(TimeDomain.Background | TimeDomain.WallClockMeasurement, "The game blocks until its server threads suspend or the supplied timeout expires.")]
    public async Task<bool> SuspendAsync(int maxWaitMilliseconds = 10_000, CancellationToken ct = default)
    {
        EnsureOutsideGameThread();
        if (maxWaitMilliseconds < 100) throw new ArgumentOutOfRangeException(nameof(maxWaitMilliseconds), "The game requires at least 100 milliseconds.");
        await _operationGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            return await Task.Run(() => _host.RunOnGameThread(() => _host.Server.Suspend(true, maxWaitMilliseconds)), ct).ConfigureAwait(false);
        }
        finally
        {
            _operationGate.Release();
        }
    }

    /// <summary>Resumes a suspended server.</summary>
    [TimeDomain(TimeDomain.Background)]
    public async Task ResumeAsync(CancellationToken ct = default)
    {
        EnsureOutsideGameThread();
        await _operationGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            await Task.Run(() => _host.RunOnGameThread(() => _host.Server.Suspend(false)), ct).ConfigureAwait(false);
        }
        finally
        {
            _operationGate.Release();
        }
    }

    /// <summary>Runs the game's autosave command and waits until its world-save handlers finish.</summary>
    /// <exception cref="InvalidOperationException">The game declined the autosave or did not run its save event.</exception>
    [TimeDomain(TimeDomain.Ticks | TimeDomain.Background)]
    public async Task AutosaveNowAsync(CancellationToken ct = default)
    {
        EnsureOutsideGameThread();
        await _operationGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            long before = _trace.LastSequence;
            CommandResult result = await _host.Commands.ExecuteAsync("autosavenow", CommandDriver.ConsoleCaller(), ct).ConfigureAwait(false);
            if (result.Status != EnumCommandStatus.Success)
            {
                throw new InvalidOperationException($"The game did not autosave the world: {result.StatusMessage ?? result.Status.ToString()}.");
            }

            if (!_trace.EventsAfter(before + 1).Any(item => item.Kind == LifecycleEvent.GameWorldSave))
                throw new InvalidOperationException("The autosave command returned without running GameWorldSave handlers.");
        }
        finally
        {
            _operationGate.Release();
        }
    }

    /// <summary>Saves (by default), stops and disposes the server, then returns the events observed in order.</summary>
    /// <remarks>
    /// A save failure leaves the host running and propagates the exception. The owning scenario pool
    /// will create a fresh host on its next acquisition; direct callers can use <see cref="EmbeddedServerHost.RestartAsync"/>
    /// when they need a replacement server on the same sandbox.
    /// </remarks>
    [TimeDomain(TimeDomain.Ticks | TimeDomain.Background | TimeDomain.WallClockMeasurement, "A graceful save and server-thread teardown can wait on game work and bounded thread shutdown.")]
    public async Task<ShutdownReport> ShutdownAsync(GracefulOptions? options = null, CancellationToken ct = default)
    {
        EnsureOutsideGameThread();
        options ??= new GracefulOptions();
        await _operationGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            long first = _trace.LastSequence + 1;
            if (options.SaveBeforeShutdown) await _host.SaveWorldAsync(ct).ConfigureAwait(false);
            await _host.DisposeAsync().ConfigureAwait(false);
            return new ShutdownReport(_trace.EventsAfter(first));
        }
        finally
        {
            _operationGate.Release();
        }
    }

    private void EnsureOutsideGameThread()
    {
        if (_host.IsOnGameThread)
            throw new InvalidOperationException("This asynchronous lifecycle operation cannot be started from the server game thread.");
        if (!_host.IsRunning)
            throw new InvalidOperationException("The server is not running.");
    }
}

/// <summary>Inspects, pauses and resumes server threads registered by the game and its mods.</summary>
public sealed class ServerThreadDriver
{
    private readonly EmbeddedServerHost _host;

    internal ServerThreadDriver(EmbeddedServerHost host) => _host = host;

    /// <summary>A snapshot of the server's active and paused threads.</summary>
    public IReadOnlyList<ServerThreadRecord> All => _host.RunOnGameThread(ReadCore);

    /// <summary>Pauses a named server thread, returning false when it did not pause before the timeout.</summary>
    [TimeDomain(TimeDomain.Background | TimeDomain.WallClockMeasurement, "The game waits for the named background thread to reach a paused state.")]
    public async Task<bool> PauseAsync(string name, int timeoutMilliseconds = 1000, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        if (timeoutMilliseconds <= 0) throw new ArgumentOutOfRangeException(nameof(timeoutMilliseconds));
        EnsureCanStartAsyncOperation();
        ct.ThrowIfCancellationRequested();
        if (!All.Any(thread => thread.Name == name)) throw new ArgumentException($"No server thread is named '{name}'.", nameof(name));
        return await Task.Run(() => _host.RunOnGameThread(() => _host.Api.Server.PauseThread(name, timeoutMilliseconds)), ct).ConfigureAwait(false);
    }

    /// <summary>Resumes a named server thread.</summary>
    [TimeDomain(TimeDomain.Background)]
    public async Task ResumeAsync(string name, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        EnsureCanStartAsyncOperation();
        ct.ThrowIfCancellationRequested();
        if (!All.Any(thread => thread.Name == name)) throw new ArgumentException($"No server thread is named '{name}'.", nameof(name));
        await Task.Run(() => _host.RunOnGameThread(() => _host.Api.Server.ResumeThread(name)), ct).ConfigureAwait(false);
    }

    private void EnsureCanStartAsyncOperation()
    {
        if (_host.IsOnGameThread)
            throw new InvalidOperationException("This asynchronous thread operation cannot be started from the server game thread.");
        if (!_host.IsRunning)
            throw new InvalidOperationException("The server is not running.");
    }

    private IReadOnlyList<ServerThreadRecord> ReadCore()
    {
        const BindingFlags Flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        FieldInfo loopsField = typeof(ServerMain).GetField("ServerThreadLoops", Flags)
            ?? throw new InvalidOperationException("The installed game does not expose ServerMain.ServerThreadLoops.");
        FieldInfo nameField = typeof(ServerThread).GetField("threadName", Flags)
            ?? throw new InvalidOperationException("The installed game does not expose ServerThread.threadName.");
        FieldInfo pausedField = typeof(ServerThread).GetField("paused", Flags)
            ?? throw new InvalidOperationException("The installed game does not expose ServerThread.paused.");
        PropertyInfo aliveProperty = typeof(ServerThread).GetProperty("Alive", Flags)
            ?? throw new InvalidOperationException("The installed game does not expose ServerThread.Alive.");

        if (loopsField.GetValue(_host.Server) is not System.Collections.IEnumerable threads) return [];
        List<ServerThreadRecord> result = [];
        foreach (object? thread in threads)
        {
            if (thread is null) continue;
            result.Add(new ServerThreadRecord(
                nameField.GetValue(thread) as string ?? "<unnamed>",
                aliveProperty.GetValue(thread) is true,
                pausedField.GetValue(thread) is true));
        }

        return result;
    }
}

/// <summary>Lists and drains tasks queued through IServerEventAPI.EnqueueMainThreadTask.</summary>
public sealed class ServerMainThreadTaskDriver
{
    private readonly EmbeddedServerHost _host;
    private readonly ServerLifecycleTrace _trace;

    internal ServerMainThreadTaskDriver(EmbeddedServerHost host, ServerLifecycleTrace? trace)
    {
        _host = host;
        _trace = trace ?? throw new InvalidOperationException("Main-thread task recording was not installed before this server booted.");
    }

    /// <summary>A snapshot of all observed tasks and their execution state.</summary>
    public IReadOnlyList<ServerMainThreadTaskRecord> All => _trace.Tasks;

    /// <summary>
    /// Advances the server by at most <paramref name="maxTicks"/> ticks until the tasks pending at
    /// entry have completed. Tasks they enqueue are visible in <see cref="All"/> and can be drained
    /// by another call.
    /// </summary>
    [TimeDomain(TimeDomain.Ticks | TimeDomain.Background)]
    public Task<MainThreadTaskDrainReport> DrainAsync(int maxTicks = 600, CancellationToken ct = default)
    {
        if (maxTicks <= 0) throw new ArgumentOutOfRangeException(nameof(maxTicks));
        if (_host.IsOnGameThread) throw new InvalidOperationException("DrainAsync cannot advance the server from inside its game thread.");
        if (!_host.IsRunning) throw new InvalidOperationException("Cannot drain tasks from a stopped server.");
        return Task.Run(() => DrainCore(maxTicks, ct), ct);
    }

    private MainThreadTaskDrainReport DrainCore(int maxTicks, CancellationToken ct)
    {
        HashSet<long> targetIds = _trace.PendingTaskIds().ToHashSet();
        int ticks = 0;
        while (ticks < maxTicks && _trace.TasksWithIds(targetIds).Any(task => task.State is ServerMainThreadTaskState.Queued or ServerMainThreadTaskState.Running))
        {
            ct.ThrowIfCancellationRequested();
            if (!_host.IsRunning) throw new InvalidOperationException("Cannot drain tasks from a stopped server.");
            _host.Tick();
            ticks++;
        }

        ServerMainThreadTaskRecord[] tasks = _trace.TasksWithIds(targetIds).ToArray();
        if (tasks.Any(task => task.State is ServerMainThreadTaskState.Queued or ServerMainThreadTaskState.Running))
        {
            string pending = string.Join(", ", tasks.Where(task => task.State is ServerMainThreadTaskState.Queued or ServerMainThreadTaskState.Running)
                .Select(task => $"{task.Code}#{task.Id}"));
            throw new TimeoutException($"Server main-thread tasks did not drain within {maxTicks} ticks: {pending}.");
        }

        return new MainThreadTaskDrainReport(ticks, tasks);
    }
}

/// <summary>Inspects server timers and fires a selected registered callback on the game thread.</summary>
public sealed class ServerTimerDriver
{
    private readonly EmbeddedServerHost _host;
    private readonly ServerLifecycleTrace _trace;

    internal ServerTimerDriver(EmbeddedServerHost host, ServerLifecycleTrace? trace)
    {
        _host = host;
        _trace = trace ?? throw new InvalidOperationException("Timer recording was not installed before this server booted.");
    }

    /// <summary>Timers registered through IServerEventAPI.Timer.</summary>
    public IReadOnlyList<ServerTimerRecord> All => _host.RunOnGameThread(() => _trace.Timers);

    /// <summary>Fires a timer once now. Returns false if the game has removed the timer.</summary>
    [TimeDomain(TimeDomain.Ticks | TimeDomain.Background)]
    public Task<bool> FireAsync(long id, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        if (_host.IsOnGameThread) throw new InvalidOperationException("FireAsync cannot run from inside a server callback.");
        return Task.Run(() => _host.RunOnGameThread(() => _trace.FireTimer(id)), ct);
    }
}
