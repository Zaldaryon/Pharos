using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Vintagestory.API.Common;
using Vintagestory.API.Server;
using Vintagestory.Common;
using Vintagestory.Server;
using Zaldaryon.Pharos.Mods;
using ServerTimer = Vintagestory.Server.Timer;

namespace Zaldaryon.Pharos.Server;

/// <summary>Routes engine callbacks into the trace belonging to their ServerMain instance.</summary>
internal static class ServerLifecycleObserver
{
    private static readonly object s_gate = new();
    private static readonly Harmony s_harmony = new("zaldaryon.pharos.server-lifecycle");
    private static readonly ConditionalWeakTable<ServerMain, ServerLifecycleTrace> s_servers = new();
    private static readonly ConditionalWeakTable<ModLoadTrace, ServerLifecycleTrace> s_modTraces = new();
    private static readonly Type s_serverEventApiType =
        AccessTools.TypeByName("Vintagestory.Server.ServerEventAPI")
        ?? throw new TypeLoadException("Vintage Story type 'Vintagestory.Server.ServerEventAPI' was not found.");
    private static readonly FieldInfo s_serverEventApiServer =
        AccessTools.Field(s_serverEventApiType, "server")
        ?? throw new MissingFieldException(s_serverEventApiType.FullName, "server");
    private static readonly FieldInfo s_serverEventManagerServer =
        AccessTools.Field(typeof(ServerEventManager), "server")
        ?? throw new MissingFieldException(typeof(ServerEventManager).FullName, "server");
    private static readonly FieldInfo s_worldSaveHandlers =
        AccessTools.Field(typeof(ServerEventManager), "OnGameWorldBeingSaved")
        ?? throw new MissingFieldException(typeof(ServerEventManager).FullName, "OnGameWorldBeingSaved");
    private static readonly (MethodInfo Method, FieldInfo Field, LifecycleEvent Kind, string Name, bool ModEventManager)[] s_apiEvents =
    [
        (AccessTools.Method(typeof(ServerEventManager), "TriggerSaveGameLoaded")!, AccessTools.Field(typeof(ServerEventManager), "OnSaveGameLoaded")!, LifecycleEvent.SaveGameLoaded, "SaveGameLoaded", true),
        (AccessTools.Method(typeof(ServerEventManager), "TriggerSaveGameCreated")!, AccessTools.Field(typeof(ServerEventManager), "OnSaveGameCreated")!, LifecycleEvent.SaveGameCreated, "SaveGameCreated", true),
        (AccessTools.Method(typeof(ServerEventManager), "TriggerWorldgenStartup")!, AccessTools.Field(typeof(ServerEventManager), "OnWorldgenStartup")!, LifecycleEvent.WorldgenStartup, "WorldgenStartup", true),
        (AccessTools.Method(typeof(ServerEventManager), "TriggerPhysicsThreadStart")!, AccessTools.Field(typeof(ServerEventManager), "OnStartPhysicsThread")!, LifecycleEvent.PhysicsThreadStart, "PhysicsThreadStart", false),
        (AccessTools.Method(typeof(ServerEventManager), "TriggerFinalizeAssets")!, AccessTools.Field(typeof(ServerEventManager), "AssetsFinalizer")!, LifecycleEvent.AssetsFinalizers, "AssetsFinalizers", true),
    ];
    private static bool s_installed;

    public static void Install()
    {
        lock (s_gate)
        {
            if (s_installed) return;

            MethodInfo enterRunPhase = AccessTools.Method(typeof(ServerMain), "EnterRunPhase", [typeof(EnumServerRunPhase)])
                ?? throw new MissingMethodException(typeof(ServerMain).FullName, "EnterRunPhase");
            MethodInfo suspend = AccessTools.Method(typeof(ServerMain), "Suspend", [typeof(bool), typeof(int)])
                ?? throw new MissingMethodException(typeof(ServerMain).FullName, "Suspend");
            MethodInfo runPhase = AccessTools.Method(s_serverEventApiType, "ServerRunPhase", [typeof(EnumServerRunPhase), typeof(Action)])
                ?? throw new MissingMethodException(s_serverEventApiType.FullName, "ServerRunPhase");
            MethodInfo timer = AccessTools.Method(s_serverEventApiType, "Timer", [typeof(Action), typeof(double)])
                ?? throw new MissingMethodException(s_serverEventApiType.FullName, "Timer");
            MethodInfo enqueue = AccessTools.Method(s_serverEventApiType, "EnqueueMainThreadTask", [typeof(Action), typeof(string)])
                ?? throw new MissingMethodException(s_serverEventApiType.FullName, "EnqueueMainThreadTask");
            MethodInfo save = AccessTools.Method(typeof(CoreServerEventManager), "TriggerGameWorldBeingSaved")
                ?? throw new MissingMethodException(typeof(CoreServerEventManager).FullName, "TriggerGameWorldBeingSaved");

            foreach (var hook in s_apiEvents)
                s_harmony.Patch(hook.Method, postfix: Patch(nameof(ServerApiEventPostfix)));

            s_harmony.Patch(enterRunPhase, prefix: Patch(nameof(EnterRunPhasePrefix)));
            s_harmony.Patch(suspend,
                prefix: Patch(nameof(SuspendPrefix)),
                postfix: Patch(nameof(SuspendPostfix)));
            s_harmony.Patch(runPhase, prefix: Patch(nameof(ServerRunPhasePrefix)));
            s_harmony.Patch(timer,
                prefix: Patch(nameof(TimerPrefix)),
                postfix: Patch(nameof(TimerPostfix)));
            s_harmony.Patch(enqueue, prefix: Patch(nameof(EnqueueMainThreadTaskPrefix)));
            s_harmony.Patch(save, postfix: Patch(nameof(GameWorldSavePostfix)));

            ModLoadObserver.SystemPhaseCompleted += SystemPhaseCompleted;
            s_installed = true;
        }
    }

    public static ServerLifecycleTrace Begin(ServerMain server)
    {
        Install();
        ServerLifecycleTrace trace = new(server);
        s_servers.Add(server, trace);
        return trace;
    }

    public static void AttachModLoadTrace(ServerMain server, ServerLifecycleTrace trace)
    {
        if (server.Api is not ICoreServerAPI api || ModLoadObserver.TraceOf(api.ModLoader) is not { } modTrace) return;
        if (!s_modTraces.TryGetValue(modTrace, out _)) s_modTraces.Add(modTrace, trace);
    }

    private static HarmonyMethod Patch(string name) => new(typeof(ServerLifecycleObserver), name);

    private static ServerMain? ServerOfEventApi(object api) => s_serverEventApiServer.GetValue(api) as ServerMain;

    private static ServerLifecycleTrace? TraceOfEventApi(object api) =>
        ServerOfEventApi(api) is { } server && s_servers.TryGetValue(server, out ServerLifecycleTrace? trace) ? trace : null;

    private static ServerLifecycleTrace? TraceOfEventManager(ServerEventManager manager) =>
        s_serverEventManagerServer.GetValue(manager) is ServerMain server && s_servers.TryGetValue(server, out ServerLifecycleTrace? trace)
            ? trace
            : null;

    private static void EnterRunPhasePrefix(ServerMain __instance, EnumServerRunPhase __0)
    {
        if (s_servers.TryGetValue(__instance, out ServerLifecycleTrace? trace)) trace.RecordRunPhase(__0);
    }

    private static void SuspendPrefix(ServerMain __instance, bool __0, out SuspendCall __state)
    {
        __state = new SuspendCall(__0, __instance.Suspended);
    }

    private static void SuspendPostfix(ServerMain __instance, bool __0, int __1, bool __result, SuspendCall __state)
    {
        if (s_servers.TryGetValue(__instance, out ServerLifecycleTrace? trace))
            trace.RecordSuspend(__0, __state.WasSuspended, __instance.Suspended, __result, __1);
    }

    private readonly record struct SuspendCall(bool RequestedState, bool WasSuspended);

    private static void ServerRunPhasePrefix(object __instance, EnumServerRunPhase __0, ref Action __1)
    {
        if (__1 == null || TraceOfEventApi(__instance) is not { } trace) return;
        __1 = trace.WrapRunPhaseHandler(__0, __1);
    }

    private static void TimerPrefix(object __instance, ref Action __0, double __1, out ServerLifecycleTrace.TimerRegistration? __state)
    {
        __state = null;
        if (__0 == null || TraceOfEventApi(__instance) is not { } trace) return;
        try
        {
            __state = trace.BeginTimer(__0, __1);
            if (__state.Wrapped is { } wrapped) __0 = wrapped;
        }
        catch (Exception)
        {
            // Observation must not change the game's timer registration behavior.
            __state = null;
        }
    }

    private static void TimerPostfix(object __instance, ServerLifecycleTrace.TimerRegistration? __state)
    {
        if (__state == null) return;
        try
        {
            TraceOfEventApi(__instance)?.CompleteTimer(__state);
        }
        catch (Exception)
        {
            // Observation must not change the game's timer registration behavior.
        }
    }

    private static void EnqueueMainThreadTaskPrefix(object __instance, ref Action __0, string __1)
    {
        if (__0 == null || TraceOfEventApi(__instance) is not { } trace) return;
        __0 = trace.TrackMainThreadTask(__0, __1);
    }

    private static void GameWorldSavePostfix(CoreServerEventManager __instance)
    {
        if (TraceOfEventManager(__instance) is { } trace) trace.RecordGameWorldSave(s_worldSaveHandlers);
    }

    private static void ServerApiEventPostfix(ServerEventManager __instance, MethodBase __originalMethod)
    {
        if (s_serverEventManagerServer.GetValue(__instance) is not ServerMain server ||
            !ReferenceEquals(__instance, server.ModEventManager) ||
            !s_servers.TryGetValue(server, out ServerLifecycleTrace? trace)) return;

        foreach ((MethodInfo method, FieldInfo field, LifecycleEvent kind, string name, bool modEventManager) in s_apiEvents)
        {
            if (!string.Equals(method.Name, __originalMethod.Name, StringComparison.Ordinal)) continue;
            ServerEventManager expectedManager = modEventManager ? server.ModEventManager : server.EventManager;
            if (!ReferenceEquals(__instance, expectedManager)) return;
            trace.RecordServerApiEvent(__instance, field, kind, name);
            return;
        }
    }

    private static void SystemPhaseCompleted(ModLoadTrace modTrace, SystemRunTrace run)
    {
        if (run.Phase != ModRunPhase.Dispose || !s_modTraces.TryGetValue(modTrace, out ServerLifecycleTrace? trace)) return;
        trace.RecordModSystemDispose(run);
    }
}

/// <summary>Per-server lifecycle and task history, populated by the engine observer.</summary>
internal sealed class ServerLifecycleTrace
{
    private readonly object _gate = new();
    private readonly ServerMain _server;
    private readonly List<LifecycleEventRecord> _events = [];
    private readonly List<PhaseBuilder> _phases = [];
    private readonly List<TimerRegistration> _timers = [];
    private readonly List<TrackedMainThreadTask> _tasks = [];
    private long _nextSequence;
    private long _nextTimerId;
    private long _nextTaskId;
    private ICoreServerAPI? _api;
    private PlayerDelegate? _playerLeave;
    private PlayerDelegate? _playerDisconnect;

    internal ServerLifecycleTrace(ServerMain server) => _server = server;

    public void AttachEvents()
    {
        _api = (ICoreServerAPI)_server.Api;
        _playerLeave = player => TryRecord(LifecycleEvent.PlayerLeave, player.PlayerName ?? "PlayerLeave");
        _playerDisconnect = player => TryRecord(LifecycleEvent.PlayerDisconnect, player.PlayerName ?? "PlayerDisconnect");
        _api.Event.PlayerLeave += _playerLeave;
        _api.Event.PlayerDisconnect += _playerDisconnect;
    }

    public void DetachEvents()
    {
        try
        {
            if (_api != null && _playerLeave != null) _api.Event.PlayerLeave -= _playerLeave;
            if (_api != null && _playerDisconnect != null) _api.Event.PlayerDisconnect -= _playerDisconnect;
        }
        catch (Exception)
        {
            // Server.Dispose may already have cleared the event manager's delegates.
        }
    }

    public long LastSequence
    {
        get
        {
            lock (_gate) return _nextSequence;
        }
    }

    public IReadOnlyList<LifecycleEventRecord> EventsAfter(long sequence)
    {
        lock (_gate) return _events.Where(item => item.Sequence >= sequence).ToArray();
    }

    public IReadOnlyList<ServerRunPhaseRecord> Phases
    {
        get
        {
            lock (_gate)
            {
                return _phases.Select(phase => new ServerRunPhaseRecord(
                    phase.Phase,
                    phase.Sequence,
                    phase.ElapsedMilliseconds,
                    phase.Handlers.ToArray())).ToArray();
            }
        }
    }

    public IReadOnlyList<ServerTimerRecord> Timers
    {
        get
        {
            lock (_gate)
            {
                return _timers.Select(timer => new ServerTimerRecord(
                    timer.Id,
                    timer.Interval,
                    timer.Handler,
                    IsRegistered(timer))).ToArray();
            }
        }
    }

    public IReadOnlyList<ServerMainThreadTaskRecord> Tasks
    {
        get
        {
            lock (_gate) return _tasks.Select(task => task.Snapshot()).ToArray();
        }
    }

    public void RecordRunPhase(EnumServerRunPhase phase)
    {
        LifecycleEventRecord record = Add(LifecycleEvent.ServerRunPhase, phase.ToString());
        lock (_gate) _phases.Add(new PhaseBuilder(phase, record.Sequence, record.ElapsedMilliseconds));
    }

    public Action WrapRunPhaseHandler(EnumServerRunPhase phase, Action handler)
    {
        string name = HandlerName(handler.Method);
        return () =>
        {
            try
            {
                handler();
            }
            catch (Exception exception)
            {
                LifecycleEventRecord failed = TryRecord(
                    LifecycleEvent.ServerRunPhaseHandler,
                    phase.ToString(),
                    name,
                    succeeded: false,
                    error: exception.GetType().Name);
                AttachPhaseHandler(phase, failed);
                throw;
            }

            LifecycleEventRecord completed = TryRecord(
                LifecycleEvent.ServerRunPhaseHandler,
                phase.ToString(),
                name,
                succeeded: true);
            AttachPhaseHandler(phase, completed);
        };
    }

    private void AttachPhaseHandler(EnumServerRunPhase phase, LifecycleEventRecord record)
    {
        lock (_gate)
        {
            PhaseBuilder? target = _phases.LastOrDefault(item => item.Phase == phase);
            target?.Handlers.Add(new ServerRunPhaseHandlerRecord(record.Sequence, record.Handler ?? "", record.Succeeded == true, record.Error));
        }
    }

    public void RecordSuspend(bool requested, bool wasSuspended, bool isSuspended, bool succeeded, int timeoutMs)
    {
        if (wasSuspended == isSuspended && requested == wasSuspended) return;
        TryRecord(
            requested ? LifecycleEvent.ServerSuspend : LifecycleEvent.ServerResume,
            requested ? "ServerSuspend" : "ServerResume",
            succeeded: succeeded,
            error: succeeded ? null : $"timeout={timeoutMs}ms");
    }

    public void RecordGameWorldSave(FieldInfo handlersField)
        => RecordServerApiEvent(_server.ModEventManager, handlersField, LifecycleEvent.GameWorldSave, "GameWorldSave");

    public void RecordServerApiEvent(ServerEventManager manager, FieldInfo handlersField, LifecycleEvent kind, string name)
    {
        Delegate[] handlers = [];
        try
        {
            if (handlersField.GetValue(manager) is Delegate registered)
                handlers = registered.GetInvocationList();
        }
        catch (Exception exception)
        {
            TryRecord(kind, name, succeeded: false, error: exception.GetType().Name);
            return;
        }

        TryRecord(kind, name);
        foreach (Delegate handler in handlers)
        {
            TryRecord(kind, name, HandlerName(handler.Method));
        }
    }

    public void RecordModSystemDispose(SystemRunTrace run)
    {
        string modId = run.System.Mod?.Info?.ModID ?? "unknown-mod";
        string handler = $"{modId}:{run.System.GetType().Name}.Dispose";
        TryRecord(LifecycleEvent.ModSystemDispose, "ModSystem.Dispose", handler, succeeded: run.Succeeded,
            error: run.Succeeded ? null : "The mod loader reported a failed Dispose phase.");
    }

    public TimerRegistration BeginTimer(Action action, double interval)
    {
        long id = Interlocked.Increment(ref _nextTimerId);
        HashSet<ServerTimer> before = _server.Timers.Keys.ToHashSet();
        Action wrapped = () =>
        {
            try
            {
                action();
                TryRecord(LifecycleEvent.TimerFired, "Timer", HandlerName(action.Method), id: id, succeeded: true);
            }
            catch (Exception exception)
            {
                TryRecord(LifecycleEvent.TimerFired, "Timer", HandlerName(action.Method), id: id,
                    succeeded: false, error: exception.GetType().Name);
                throw;
            }
        };
        return new TimerRegistration(id, interval, HandlerName(action.Method), before, wrapped);
    }

    public void CompleteTimer(TimerRegistration registration)
    {
        if (registration.Before is not { } before) return;
        KeyValuePair<ServerTimer, ServerTimer.Tick>? added = _server.Timers
            .Where(pair => !before.Contains(pair.Key))
            .Select(pair => (KeyValuePair<ServerTimer, ServerTimer.Tick>?)pair)
            .FirstOrDefault();

        lock (_gate)
        {
            registration.Timer = added?.Key;
            registration.Callback = added?.Value;
            _timers.Add(registration);
        }

        registration.ReleaseProbe();

        TryRecord(LifecycleEvent.TimerRegistered, "Timer", registration.Handler, id: registration.Id,
            succeeded: registration.Timer != null);
    }

    public bool FireTimer(long id)
    {
        TimerRegistration? timer;
        lock (_gate) timer = _timers.FirstOrDefault(item => item.Id == id);
        if (timer?.Timer is not { } engineTimer || timer.Callback is not { } callback) return false;
        if (!_server.Timers.TryGetValue(engineTimer, out ServerTimer.Tick? current) || !ReferenceEquals(current, callback)) return false;
        current();
        return true;
    }

    private bool IsRegistered(TimerRegistration timer) =>
        timer.Timer is { } engineTimer && timer.Callback is { } callback &&
        _server.Timers.TryGetValue(engineTimer, out ServerTimer.Tick? current) && ReferenceEquals(current, callback);

    public Action TrackMainThreadTask(Action action, string code)
    {
        TrackedMainThreadTask task = new(Interlocked.Increment(ref _nextTaskId), code ?? "", HandlerName(action.Method));
        lock (_gate) _tasks.Add(task);
        TryRecord(LifecycleEvent.MainThreadTaskQueued, "MainThreadTask", task.Handler, task.Code, task.Id);
        return () =>
        {
            task.Start();
            TryRecord(LifecycleEvent.MainThreadTaskStarted, "MainThreadTask", task.Handler, task.Code, task.Id);
            try
            {
                action();
                task.Complete();
                TryRecord(LifecycleEvent.MainThreadTaskCompleted, "MainThreadTask", task.Handler, task.Code, task.Id, true);
            }
            catch (Exception exception)
            {
                task.Fail(exception.GetType().Name);
                TryRecord(LifecycleEvent.MainThreadTaskFailed, "MainThreadTask", task.Handler, task.Code, task.Id,
                    false, exception.GetType().Name);
                throw;
            }
        };
    }

    public IReadOnlyList<long> PendingTaskIds() =>
        Tasks.Where(task => task.State is ServerMainThreadTaskState.Queued or ServerMainThreadTaskState.Running)
            .Select(task => task.Id).ToArray();

    public IReadOnlyList<ServerMainThreadTaskRecord> TasksWithIds(IReadOnlySet<long> ids) =>
        Tasks.Where(task => ids.Contains(task.Id)).ToArray();

    public void RecordPlayerLeave(string playerName) => TryRecord(LifecycleEvent.PlayerLeave, playerName);

    private LifecycleEventRecord Add(
        LifecycleEvent kind,
        string name,
        string? handler = null,
        string? code = null,
        long? id = null,
        bool? succeeded = null,
        string? error = null)
    {
        long elapsed = 0;
        try { elapsed = _server.ElapsedMilliseconds; }
        catch (Exception) { /* The server may be partway through disposal. */ }

        lock (_gate)
        {
            LifecycleEventRecord record = new(++_nextSequence, kind, name, handler, code, id, elapsed, succeeded, error);
            _events.Add(record);
            return record;
        }
    }

    private LifecycleEventRecord TryRecord(
        LifecycleEvent kind,
        string name,
        string? handler = null,
        string? code = null,
        long? id = null,
        bool? succeeded = null,
        string? error = null)
    {
        try { return Add(kind, name, handler, code, id, succeeded, error); }
        catch (Exception)
        {
            return new LifecycleEventRecord(0, kind, name, handler, code, id, 0, succeeded, error);
        }
    }

    private static string HandlerName(MethodInfo method) =>
        $"{method.DeclaringType?.FullName ?? "<unknown>"}.{method.Name}";

    private sealed class PhaseBuilder(EnumServerRunPhase phase, long sequence, long elapsedMilliseconds)
    {
        public EnumServerRunPhase Phase { get; } = phase;
        public long Sequence { get; } = sequence;
        public long ElapsedMilliseconds { get; } = elapsedMilliseconds;
        public List<ServerRunPhaseHandlerRecord> Handlers { get; } = [];
    }

    internal sealed class TimerRegistration(
        long id,
        double interval,
        string handler,
        HashSet<ServerTimer> before,
        Action wrapped)
    {
        private HashSet<ServerTimer>? _before = before;
        private Action? _wrapped = wrapped;
        private WeakReference<ServerTimer>? _timer;
        private WeakReference<ServerTimer.Tick>? _callback;

        public long Id { get; } = id;
        public double Interval { get; } = interval;
        public string Handler { get; } = handler;
        public HashSet<ServerTimer>? Before => _before;
        public Action? Wrapped => _wrapped;
        public ServerTimer? Timer
        {
            get => _timer is not null && _timer.TryGetTarget(out ServerTimer? timer) ? timer : null;
            set => _timer = value is null ? null : new WeakReference<ServerTimer>(value);
        }
        public ServerTimer.Tick? Callback
        {
            get => _callback is not null && _callback.TryGetTarget(out ServerTimer.Tick? callback) ? callback : null;
            set => _callback = value is null ? null : new WeakReference<ServerTimer.Tick>(value);
        }

        public void ReleaseProbe()
        {
            _before = null;
            _wrapped = null;
        }
    }

    private sealed class TrackedMainThreadTask(long id, string code, string handler)
    {
        private int _state = (int)ServerMainThreadTaskState.Queued;
        private string? _error;

        public long Id { get; } = id;
        public string Code { get; } = code;
        public string Handler { get; } = handler;

        public void Start() => Interlocked.CompareExchange(ref _state, (int)ServerMainThreadTaskState.Running,
            (int)ServerMainThreadTaskState.Queued);

        public void Complete() => Interlocked.Exchange(ref _state, (int)ServerMainThreadTaskState.Completed);

        public void Fail(string error)
        {
            _error = error;
            Interlocked.Exchange(ref _state, (int)ServerMainThreadTaskState.Failed);
        }

        public ServerMainThreadTaskRecord Snapshot() => new(
            Id, Code, Handler, (ServerMainThreadTaskState)Volatile.Read(ref _state), _error);
    }
}
