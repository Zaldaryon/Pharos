using Zaldaryon.Pharos.XUnit.Execution;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using OpenTK.Graphics.OpenGL;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.Client;
using Vintagestory.Client.NoObf;
using Zaldaryon.Pharos.Bootstrap;
using Zaldaryon.Pharos.Core;
using Zaldaryon.Pharos.Platform;

namespace Zaldaryon.Pharos.Timing;

/// <summary>
/// Event arguments delivered when a deterministic frame completes execution.
/// </summary>
public sealed class FrameCompletedEventArgs : EventArgs
{
    public long FrameNumber { get; }
    public float DeltaTime { get; }
    public double TotalElapsedSeconds { get; }

    public FrameCompletedEventArgs(long frameNumber, float deltaTime, double totalElapsedSeconds)
    {
        FrameNumber = frameNumber;
        DeltaTime = deltaTime;
        TotalElapsedSeconds = totalElapsedSeconds;
    }
}

/// <summary>
/// Controls frame stepping and timing deterministically for a headless Vintage Story client.
/// </summary>
public sealed class DeterministicFrameController
{
    private static readonly FieldInfo? s_currentScreenField = typeof(ScreenManager).GetField("CurrentScreen", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
    private static readonly FieldInfo? s_lastTessField = typeof(ClientChunk).GetField("lastTesselationMs", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
    private static readonly FieldInfo? s_quantityDrawnField = typeof(ClientChunk).GetField("quantityDrawn", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
    private static readonly FieldInfo? s_centerPoolField = typeof(ClientChunk).GetField("centerModelPoolLocations", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
    private static readonly FieldInfo? s_dirtyChunksPriorityField = typeof(ClientMain).GetField("dirtyChunksPriority", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
    private static readonly FieldInfo? s_dirtyChunksField = typeof(ClientMain).GetField("dirtyChunks", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
    private static readonly FieldInfo? s_dirtyChunksLastField = typeof(ClientMain).GetField("dirtyChunksLast", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
    private static readonly FieldInfo? s_tesselatedChunksPriorityField = typeof(ClientMain).GetField("tesselatedChunksPriority", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
    private static readonly FieldInfo? s_tesselatedChunksField = typeof(ClientMain).GetField("tesselatedChunks", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
    private static readonly FieldInfo? s_enquedForRedrawField = typeof(ClientChunk).GetField("enquedForRedraw", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);

    // Read on each use, so the controller follows the client into a new game session after a reconnect.
    private readonly Func<ClientMain> _game;
    private readonly Func<GuiScreenRunningGame> _screen;
    private readonly ClientPlatformWindows _platform;
    private readonly ScreenManager _screenManager;
    private readonly HeadlessWindow _window;
    private readonly object _stepLock = new();

    private long _totalFrames;
    private double _totalElapsedSeconds;
    private float _lastDt;
    private bool _isStepping;

    public DeterministicFrameController(
        ClientMain client,
        ClientPlatformWindows platform,
        ScreenManager screenManager,
        GuiScreenRunningGame runningGameScreen,
        HeadlessWindow window)
        : this(Fixed(client ?? throw new ArgumentNullException(nameof(client))), platform, screenManager,
            Fixed(runningGameScreen ?? throw new ArgumentNullException(nameof(runningGameScreen))), window)
    {
    }

    internal DeterministicFrameController(
        Func<ClientMain> game,
        ClientPlatformWindows platform,
        ScreenManager screenManager,
        Func<GuiScreenRunningGame> runningGameScreen,
        HeadlessWindow window)
    {
        _game = game ?? throw new ArgumentNullException(nameof(game));
        _platform = platform ?? throw new ArgumentNullException(nameof(platform));
        _screenManager = screenManager ?? throw new ArgumentNullException(nameof(screenManager));
        _screen = runningGameScreen ?? throw new ArgumentNullException(nameof(runningGameScreen));
        _window = window ?? throw new ArgumentNullException(nameof(window));
    }

    private ClientMain _client => _game();

    private GuiScreenRunningGame _runningGameScreen => _screen();

    private static Func<T> Fixed<T>(T value) => () => value;

    /// <summary>
    /// Total count of frames executed deterministically.
    /// </summary>
    public long TotalFrames => _totalFrames;

    /// <summary>
    /// Accumulated simulated seconds across all executed frames.
    /// </summary>
    public double TotalElapsedSeconds => _totalElapsedSeconds;

    /// <summary>
    /// Delta time of the most recently executed frame.
    /// </summary>
    public float LastDeltaTime => _lastDt;

    /// <summary>
    /// Whether a frame step is currently in progress.
    /// </summary>
    public bool IsStepping => _isStepping;

    /// <summary>Whether this thread is inside a step: a frame that asks for another frame.</summary>
    internal bool IsSteppingOnThisThread => Volatile.Read(ref _isStepping) && (ClientThread == null || ClientThread.IsCurrent) && Monitor.IsEntered(_stepLock);

    /// <summary>
    /// Raised immediately after each deterministic frame completes.
    /// </summary>
    public event EventHandler<FrameCompletedEventArgs>? OnFrameCompleted;

    /// <summary>
    /// Optional ChunkTesselatorManager stepped deterministically with each frame.
    /// </summary>
    public ChunkTesselatorManager? ChunkTesselatorManager { get; set; }

    /// <summary>
    /// How the client was booted. An engine-mode client renders through the vanilla
    /// <c>ScreenManager</c> pipeline once it has joined, and its own worker threads do the
    /// tessellation and network processing a fixture-mode frame has to step by hand.
    /// </summary>
    public ClientBootMode BootMode { get; init; } = ClientBootMode.Fixture;

    /// <summary>
    /// The character class an engine-mode client selects when it joins as a new player, or
    /// <see langword="null"/> to leave the selection to the test.
    /// See <see cref="HeadlessClientOptions.CompleteCharacterSelection"/>.
    /// </summary>
    public string? CharacterClass { get; init; }

    /// <summary>
    /// The dedicated main thread of an engine-mode client. Frames are stepped on it whatever
    /// thread calls <see cref="Step"/>.
    /// </summary>
    internal EngineThread? ClientThread { get; init; }

    /// <summary>
    /// Advances the client by a single deterministic frame.
    /// </summary>
    public void Step(float dt = 1f / 60f)
    {
        ScenarioAbort.ThrowIfAborted();

        if (dt <= 0f || float.IsNaN(dt) || float.IsInfinity(dt))
        {
            throw new ArgumentOutOfRangeException(nameof(dt), "Delta time must be positive and finite.");
        }

        if (ClientThread is { IsCurrent: false } clientThread)
        {
            clientThread.Invoke(() => Step(dt));
            return;
        }

        lock (_stepLock)
        {
            _isStepping = true;
            try
            {
                // 0. Ensure GLFW context is current
                _window.NativeWindow.MakeCurrent();

                // 1. Process pending GLFW window events
                _window.NativeWindow.ProcessEvents(0.0);

                // A measured window times the frame's work from here, on this thread.
                Performance.FrameCollector? measuring = BootMode == ClientBootMode.Engine ? Performance.FrameCollector.Active : null;
                measuring?.BeginFrame();

                // 2. Increment frame counters
                _totalFrames++;
                _totalElapsedSeconds += dt;
                _lastDt = dt;

                // 3. Process main thread tasks queued in ScreenManager (snapshot to avoid deadlocks)
                Action[] pendingTasks;
                lock (ScreenManager.MainThreadTasks)
                {
                    if (ScreenManager.MainThreadTasks.Count > 0)
                    {
                        pendingTasks = ScreenManager.MainThreadTasks.ToArray();
                        ScreenManager.MainThreadTasks.Clear();
                    }
                    else
                    {
                        pendingTasks = Array.Empty<Action>();
                    }
                }

                long tasksStart = measuring != null ? System.Diagnostics.Stopwatch.GetTimestamp() : 0;
                foreach (Action task in pendingTasks)
                {
                    task.Invoke();
                }

                measuring?.MainThreadTasks(System.Diagnostics.Stopwatch.GetTimestamp() - tasksStart);

                if (BootMode == ClientBootMode.Engine)
                {
                    StepEngine(dt);
                    GL.Flush();
                    measuring?.EndFrame();
                    OnFrameCompleted?.Invoke(this, new FrameCompletedEventArgs(_totalFrames, dt, _totalElapsedSeconds));
                    return;
                }

                // 4. Ensure offscreen FBO is bound for rendering
                _window.Framebuffer.Bind();

                // 4.5. Step background chunk tessellation and mesh upload deterministically if active
                if (ChunkTesselatorManager != null)
                {
                    try
                    {
                        ChunkTesselatorManager.OnSeperateThreadGameTick(dt);
                        ChunkTesselatorManager.OnBeforeFrame(dt);
                    }
                    catch (Exception ex)
                    {
                        // The full exception, not just Message: a swallowed stack trace is what
                        // made "Attempted to divide by zero" untraceable back to its frame.
                        _platform.Logger.Warning($"Error stepping ChunkTesselatorManager: {ex}");
                    }
                }

                // 5. Execute screen and game rendering pipeline
                if (_client.Player?.Entity?.Pos != null)
                {
                    _runningGameScreen.RenderToPrimary(dt);
                    _runningGameScreen.RenderAfterPostProcessing(dt);
                    _runningGameScreen.RenderAfterFinalComposition(dt);
                    _runningGameScreen.RenderAfterBlit(dt);
                    _runningGameScreen.RenderToDefaultFramebuffer(dt);
                }
                else
                {
                    _client.ExecuteMainThreadTasks(dt);

                    if (_client.eventManager != null && !_client.IsPaused)
                    {
                        long deterministicElapsedMs = (long)(_totalElapsedSeconds * 1000.0);
                        _client.eventManager.TriggerGameTick(deterministicElapsedMs, _client);
                    }

                    GuiScreen? currentScreen = s_currentScreenField?.GetValue(_screenManager) as GuiScreen;
                    if (currentScreen != null && currentScreen != _runningGameScreen)
                    {
                        currentScreen.RenderToPrimary(dt);
                        currentScreen.RenderToDefaultFramebuffer(dt);
                    }
                }

                // 6. Flush rendering pipeline
                GL.Flush();

                // 7. Fire notification
                OnFrameCompleted?.Invoke(this, new FrameCompletedEventArgs(_totalFrames, dt, _totalElapsedSeconds));
            }
            finally
            {
                _isStepping = false;
            }
        }
    }

    private void StepEngine(float dt)
    {
        // A game that left its world is done: rendering it again would run the game's exit to the
        // main menu, which Pharos never builds. A reconnect starts the next game.
        if (_client.disposed || _client.exitToMainMenu || _client.exitToDisconnectScreen) return;

        // The server pushes its asset packet straight into ClientSystemStartup.instance for every
        // player that connects over an in-memory socket, a headless test player included. Once
        // this client has its assets that push must not reach it again: it would reload the whole
        // client mid-game. The field is used for nothing else, so it is cleared.
        if (_client.AssetsReceived && ClientSystemStartup.instance != null)
        {
            ClientSystemStartup.instance = null;
        }

        // Until the server's blocks are loaded and the own player exists, vanilla shows the
        // connecting screen, which only runs the client's main thread tasks: that is where the
        // network thread hands over every received packet. ClientMain.MainRenderLoop dereferences
        // the player, so it must not run before then.
        if (_client.EntityPlayer?.Pos != null && _client.BlocksReceivedAndLoaded)
        {
            EngineClientStartup.Render(_screenManager, dt);

            if (CharacterClass != null)
            {
                CharacterSelection.Advance(_client, CharacterClass);
            }
        }
        else
        {
            _client.ExecuteMainThreadTasks(dt);
        }
    }

    /// <summary>
    /// Advances the client by multiple deterministic frames synchronously.
    /// </summary>
    public void StepFrames(int count, float dt = 1f / 60f)
    {
        if (count < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(count), "Frame count must be non-negative.");
        }

        for (int i = 0; i < count; i++)
        {
            Step(dt);
        }
    }

    /// <summary>
    /// Asynchronously advances the client by one deterministic frame.
    /// </summary>
    public Task FrameAsync(float dt = 1f / 60f, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        Step(dt);
        return Task.CompletedTask;
    }

    /// <summary>
    /// Asynchronously advances the client by N deterministic frames.
    /// </summary>
    public Task FramesAsync(int count, float dt = 1f / 60f, CancellationToken ct = default)
    {
        if (count < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(count), "Frame count must be non-negative.");
        }

        for (int i = 0; i < count; i++)
        {
            ct.ThrowIfCancellationRequested();
            Step(dt);
        }

        return Task.CompletedTask;
    }

    /// <summary>
    /// Advances the client by a single deterministic frame. Alias for <see cref="Step"/>.
    /// </summary>
    public void Frame(float dt = 1f / 60f) => Step(dt);

    /// <summary>
    /// Advances the client by multiple deterministic frames synchronously. Alias for <see cref="StepFrames"/>.
    /// </summary>
    public void Frames(int count, float dt = 1f / 60f) => StepFrames(count, dt);

    /// <summary>
    /// Advances frames until the specified predicate returns true, or the maximum frame budget is reached.
    /// </summary>
    public Task<bool> FramesUntil(Func<bool> predicate, int maxFrames = 600) => WaitFor(predicate, maxFrames);

    /// <summary>
    /// Advances frames until the specified predicate returns true, or the maximum frame budget is reached.
    /// Returns false if maxFrames was reached without the predicate being satisfied.
    /// </summary>
    public async Task<bool> TryWaitForAsync(Func<bool> predicate, int maxFrames = 600, float dt = 1f / 60f, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(predicate);

        for (int i = 0; i < maxFrames; i++)
        {
            ct.ThrowIfCancellationRequested();

            if (predicate())
            {
                return true;
            }

            await FrameAsync(dt, ct);

            if (predicate())
            {
                return true;
            }
        }

        return predicate();
    }

    /// <summary>
    /// Advances frames until the specified predicate returns true or throws <see cref="PharosTimeoutException"/>.
    /// </summary>
    public async Task WaitForAsync(Func<bool> predicate, int maxFrames = 600, float dt = 1f / 60f, CancellationToken ct = default)
    {
        bool ok = await TryWaitForAsync(predicate, maxFrames, dt, ct).ConfigureAwait(false);
        if (!ok)
        {
            throw new PharosTimeoutException($"Condition was not met within {maxFrames} frames.");
        }
    }

    /// <summary>Legacy frame waiter.</summary>
    [Obsolete("Use TryWaitForAsync or WaitForAsync instead. Removed in Pharos 1.0.", DiagnosticId = "PHAROSOBS042", UrlFormat = "https://zaldaryon.github.io/Pharos/deprecations#{0}")]
    public Task<bool> WaitFor(Func<bool> predicate, int maxFrames = 600, float dt = 1f / 60f, CancellationToken ct = default)
        => TryWaitForAsync(predicate, maxFrames, dt, ct);

    /// <summary>
    /// Determines whether the chunk at the specified position has been meshed or is empty.
    /// </summary>
    public bool IsChunkMeshed(ChunkPos chunkPos)
    {
        if (_client.WorldMap == null)
        {
            return false;
        }

        IWorldChunk? chunk = _client.WorldMap.GetChunk(chunkPos.X, chunkPos.Y, chunkPos.Z);
        if (chunk == null)
        {
            return false;
        }

        if (chunk is ClientChunk clientChunk)
        {
            bool isRedraw = (bool)(s_enquedForRedrawField?.GetValue(clientChunk) ?? false);
            if (isRedraw)
            {
                return false;
            }
        }

        if (chunk.Empty)
        {
            return true;
        }

        if (_client.WorldMap.IsChunkRendered(chunkPos.X, chunkPos.Y, chunkPos.Z))
        {
            return true;
        }

        if (chunk is ClientChunk renderedChunk)
        {
            int quantityDrawn = (int)(s_quantityDrawnField?.GetValue(renderedChunk) ?? 0);
            if (quantityDrawn > 0)
            {
                return true;
            }

            if (s_centerPoolField?.GetValue(renderedChunk) != null)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Checks whether the specified chunk radius around a center coordinate (or player) is loaded and meshed.
    /// Populates unmeshedChunks with remaining chunk coordinates if not ready.
    /// </summary>
    public bool IsWorldReady(int radius, out List<ChunkPos> unmeshedChunks, ChunkPos? center = null)
    {
        if (radius < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(radius), "Radius must be non-negative.");
        }

        unmeshedChunks = new List<ChunkPos>();
        if (_client.WorldMap == null)
        {
            unmeshedChunks.Add(center ?? new ChunkPos(0, 0, 0));
            return false;
        }

        int centerChunkX, centerChunkY, centerChunkZ;
        if (center.HasValue)
        {
            centerChunkX = center.Value.X;
            centerChunkY = center.Value.Y;
            centerChunkZ = center.Value.Z;
        }
        else
        {
            Vec3d pos = _client.EntityPlayer?.Pos?.XYZ ?? _client.MainCamera?.CamSourcePosition ?? new Vec3d(0, 0, 0);
            centerChunkX = (int)Math.Floor(pos.X / 32.0);
            centerChunkY = (int)Math.Floor(pos.Y / 32.0);
            centerChunkZ = (int)Math.Floor(pos.Z / 32.0);
        }

        int minY = Math.Max(0, centerChunkY - radius);
        int maxY = centerChunkY + radius;
        if (_client.WorldMap.MapSizeY > 0)
        {
            int maxMapChunkY = (_client.WorldMap.MapSizeY / 32) - 1;
            if (centerChunkY <= maxMapChunkY)
            {
                maxY = Math.Min(maxMapChunkY, maxY);
            }
        }

        for (int cx = centerChunkX - radius; cx <= centerChunkX + radius; cx++)
        {
            for (int cz = centerChunkZ - radius; cz <= centerChunkZ + radius; cz++)
            {
                for (int cy = minY; cy <= maxY; cy++)
                {
                    ChunkPos pos = new(cx, cy, cz);
                    if (!IsChunkMeshed(pos))
                    {
                        unmeshedChunks.Add(pos);
                    }
                }
            }
        }

        return unmeshedChunks.Count == 0;
    }

    private int GetQueueCount(FieldInfo? field)
    {
        if (field == null) return 0;
        object? queue = field.GetValue(_client);
        if (queue == null) return 0;
        PropertyInfo? countProp = queue.GetType().GetProperty("Count");
        return (int)(countProp?.GetValue(queue) ?? 0);
    }

    public int DirtyChunksPriorityCount => GetQueueCount(s_dirtyChunksPriorityField);
    public int DirtyChunksCount => GetQueueCount(s_dirtyChunksField);
    public int DirtyChunksLastCount => GetQueueCount(s_dirtyChunksLastField);
    public int TesselatedChunksPriorityCount => GetQueueCount(s_tesselatedChunksPriorityField);
    public int TesselatedChunksCount => GetQueueCount(s_tesselatedChunksField);

    /// <summary>
    /// Checks whether all background chunk tessellation, priority, and pooling queues have completed.
    /// </summary>
    public bool AreAllMeshesReady()
    {
        if (_client == null)
        {
            return true;
        }

        int dirtyCount = DirtyChunksPriorityCount + DirtyChunksCount + DirtyChunksLastCount;
        int tessCount = TesselatedChunksPriorityCount + TesselatedChunksCount;
        int awaitingPooling = (ChunkTesselatorManager != null) ? RuntimeStats.chunksAwaitingPooling : 0;

        return dirtyCount == 0 && tessCount == 0 && awaitingPooling == 0;
    }

    /// <summary>
    /// Advances frames until the chunk at the given coordinate is meshed or confirmed empty.
    /// Throws <see cref="PharosTimeoutException"/> if the chunk is not meshed within the specified frame budget.
    /// </summary>
    public async Task WaitForChunkMeshedAsync(ChunkPos chunkPos, int maxFrames = 600, float dt = 1f / 60f, CancellationToken ct = default)
    {
        bool meshed = await TryWaitForChunkMeshedAsync(chunkPos, maxFrames, dt, ct).ConfigureAwait(false);
        if (!meshed)
        {
            IWorldChunk? chunk = _client.WorldMap?.GetChunk(chunkPos.X, chunkPos.Y, chunkPos.Z);
            string status = chunk == null ? "Not loaded / null" : chunk.Empty ? "Empty" : "Loaded, pending tessellation";

            throw new PharosTimeoutException(
                $"Chunk at {chunkPos} was not meshed within {maxFrames} frames (dt={dt:F4}s). " +
                $"Chunk status: {status}. " +
                $"Queues: awaitingTesselation={RuntimeStats.chunksAwaitingTesselation}, awaitingPooling={RuntimeStats.chunksAwaitingPooling}, " +
                $"dirtyPriority={DirtyChunksPriorityCount}, dirtyNormal={DirtyChunksCount}.");
        }
    }

    /// <summary>
    /// Advances frames until the chunk at the given coordinate is meshed or confirmed empty.
    /// Returns false if maxFrames was reached without the chunk being meshed.
    /// </summary>
    public Task<bool> TryWaitForChunkMeshedAsync(ChunkPos chunkPos, int maxFrames = 600, float dt = 1f / 60f, CancellationToken ct = default)
    {
        return TryWaitForAsync(() => IsChunkMeshed(chunkPos), maxFrames, dt, ct);
    }

    public Task WaitForChunkMeshedAsync(int chunkX, int chunkY, int chunkZ, int maxFrames = 600, float dt = 1f / 60f, CancellationToken ct = default)
        => WaitForChunkMeshedAsync(new ChunkPos(chunkX, chunkY, chunkZ), maxFrames, dt, ct);

    public Task<bool> TryWaitForChunkMeshedAsync(int chunkX, int chunkY, int chunkZ, int maxFrames = 600, float dt = 1f / 60f, CancellationToken ct = default)
        => TryWaitForChunkMeshedAsync(new ChunkPos(chunkX, chunkY, chunkZ), maxFrames, dt, ct);

    public Task WaitForChunkMeshedAsync(Vec3i chunkPos, int maxFrames = 600, float dt = 1f / 60f, CancellationToken ct = default)
        => WaitForChunkMeshedAsync(new ChunkPos(chunkPos), maxFrames, dt, ct);

    public Task<bool> TryWaitForChunkMeshedAsync(Vec3i chunkPos, int maxFrames = 600, float dt = 1f / 60f, CancellationToken ct = default)
        => TryWaitForChunkMeshedAsync(new ChunkPos(chunkPos), maxFrames, dt, ct);

    public Task WaitForChunkMeshedAsync(BlockPos blockPos, int maxFrames = 600, float dt = 1f / 60f, CancellationToken ct = default)
        => WaitForChunkMeshedAsync(ChunkPos.FromBlockPos(blockPos), maxFrames, dt, ct);

    public Task<bool> TryWaitForChunkMeshedAsync(BlockPos blockPos, int maxFrames = 600, float dt = 1f / 60f, CancellationToken ct = default)
        => TryWaitForChunkMeshedAsync(ChunkPos.FromBlockPos(blockPos), maxFrames, dt, ct);

    [Obsolete("Use WaitForChunkMeshedAsync instead. Removed in Pharos 1.0.", DiagnosticId = "PHAROSOBS043", UrlFormat = "https://zaldaryon.github.io/Pharos/deprecations#{0}")]
    public async Task<bool> WaitForChunkMeshed(ChunkPos chunkPos, int maxFrames = 600, float dt = 1f / 60f, CancellationToken ct = default)
    {
        await WaitForChunkMeshedAsync(chunkPos, maxFrames, dt, ct).ConfigureAwait(false);
        return true;
    }

    [Obsolete("Use WaitForChunkMeshedAsync instead. Removed in Pharos 1.0.", DiagnosticId = "PHAROSOBS044", UrlFormat = "https://zaldaryon.github.io/Pharos/deprecations#{0}")]
    public Task<bool> WaitForChunkMeshed(int chunkX, int chunkY, int chunkZ, int maxFrames = 600, float dt = 1f / 60f, CancellationToken ct = default)
        => WaitForChunkMeshed(new ChunkPos(chunkX, chunkY, chunkZ), maxFrames, dt, ct);

    [Obsolete("Use WaitForChunkMeshedAsync instead. Removed in Pharos 1.0.", DiagnosticId = "PHAROSOBS045", UrlFormat = "https://zaldaryon.github.io/Pharos/deprecations#{0}")]
    public Task<bool> WaitForChunkMeshed(BlockPos blockPos, int maxFrames = 600, float dt = 1f / 60f, CancellationToken ct = default)
        => WaitForChunkMeshed(ChunkPos.FromBlockPos(blockPos), maxFrames, dt, ct);

    /// <summary>
    /// Advances frames until the specified chunk radius around the player is loaded and meshed.
    /// Throws <see cref="PharosTimeoutException"/> with actionable diagnostics if chunks are not ready within the frame budget.
    /// </summary>
    public async Task WaitForWorldReadyAsync(int radius = 1, int maxFrames = 600, float dt = 1f / 60f, CancellationToken ct = default)
    {
        List<ChunkPos> unmeshed = new();
        bool ready = await TryWaitForAsync(() => IsWorldReady(radius, out unmeshed), maxFrames, dt, ct).ConfigureAwait(false);
        if (!ready)
        {
            Vec3d pos = _client.EntityPlayer?.Pos?.XYZ ?? _client.MainCamera?.CamSourcePosition ?? new Vec3d(0, 0, 0);
            int cx = (int)Math.Floor(pos.X / 32.0);
            int cy = (int)Math.Floor(pos.Y / 32.0);
            int cz = (int)Math.Floor(pos.Z / 32.0);

            string unmeshedSummary = unmeshed.Count <= 10
                ? string.Join(", ", unmeshed)
                : $"{string.Join(", ", unmeshed.Take(10))}... ({unmeshed.Count} total)";

            throw new PharosTimeoutException(
                $"World was not ready within {maxFrames} frames (dt={dt:F4}s). " +
                $"Player chunk: ({cx}, {cy}, {cz}), radius: {radius}. " +
                $"Unmeshed chunks remaining ({unmeshed.Count}): [{unmeshedSummary}]. " +
                $"Queues: awaitingTesselation={RuntimeStats.chunksAwaitingTesselation}, awaitingPooling={RuntimeStats.chunksAwaitingPooling}, " +
                $"dirtyPriority={DirtyChunksPriorityCount}, dirtyNormal={DirtyChunksCount}.");
        }
    }

    /// <summary>
    /// Advances frames until the specified chunk radius around the player is loaded and meshed.
    /// Returns false if not ready within maxFrames without throwing.
    /// </summary>
    public Task<bool> TryWaitForWorldReadyAsync(int radius = 1, int maxFrames = 600, float dt = 1f / 60f, CancellationToken ct = default)
    {
        return TryWaitForAsync(() => IsWorldReady(radius, out _), maxFrames, dt, ct);
    }

    [Obsolete("Use WaitForWorldReadyAsync instead. Removed in Pharos 1.0.", DiagnosticId = "PHAROSOBS046", UrlFormat = "https://zaldaryon.github.io/Pharos/deprecations#{0}")]
    public async Task<bool> WaitForWorldReady(int radius = 1, int maxFrames = 600, float dt = 1f / 60f, CancellationToken ct = default)
    {
        await WaitForWorldReadyAsync(radius, maxFrames, dt, ct).ConfigureAwait(false);
        return true;
    }

    /// <summary>
    /// Advances frames until the specified chunk radius around a center coordinate is loaded and meshed.
    /// </summary>
    public async Task WaitForWorldReadyAsync(ChunkPos center, int radius = 1, int maxFrames = 600, float dt = 1f / 60f, CancellationToken ct = default)
    {
        List<ChunkPos> unmeshed = new();
        bool ready = await TryWaitForAsync(() => IsWorldReady(radius, out unmeshed, center), maxFrames, dt, ct).ConfigureAwait(false);
        if (!ready)
        {
            string unmeshedSummary = unmeshed.Count <= 10
                ? string.Join(", ", unmeshed)
                : $"{string.Join(", ", unmeshed.Take(10))}... ({unmeshed.Count} total)";

            throw new PharosTimeoutException(
                $"World was not ready within {maxFrames} frames (dt={dt:F4}s). " +
                $"Center chunk: {center}, radius: {radius}. " +
                $"Unmeshed chunks remaining ({unmeshed.Count}): [{unmeshedSummary}]. " +
                $"Queues: awaitingTesselation={RuntimeStats.chunksAwaitingTesselation}, awaitingPooling={RuntimeStats.chunksAwaitingPooling}, " +
                $"dirtyPriority={DirtyChunksPriorityCount}, dirtyNormal={DirtyChunksCount}.");
        }
    }

    public Task<bool> TryWaitForWorldReadyAsync(ChunkPos center, int radius = 1, int maxFrames = 600, float dt = 1f / 60f, CancellationToken ct = default)
    {
        return TryWaitForAsync(() => IsWorldReady(radius, out _, center), maxFrames, dt, ct);
    }

    [Obsolete("Use WaitForWorldReadyAsync instead. Removed in Pharos 1.0.", DiagnosticId = "PHAROSOBS047", UrlFormat = "https://zaldaryon.github.io/Pharos/deprecations#{0}")]
    public async Task<bool> WaitForWorldReady(ChunkPos center, int radius = 1, int maxFrames = 600, float dt = 1f / 60f, CancellationToken ct = default)
    {
        await WaitForWorldReadyAsync(center, radius, maxFrames, dt, ct).ConfigureAwait(false);
        return true;
    }

    /// <summary>
    /// Advances frames until the specified chunk radius around a block position is loaded and meshed.
    /// </summary>
    public Task WaitForWorldReadyAsync(BlockPos center, int radius = 1, int maxFrames = 600, float dt = 1f / 60f, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(center);
        return WaitForWorldReadyAsync(ChunkPos.FromBlockPos(center), radius, maxFrames, dt, ct);
    }

    public Task<bool> TryWaitForWorldReadyAsync(BlockPos center, int radius = 1, int maxFrames = 600, float dt = 1f / 60f, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(center);
        return TryWaitForWorldReadyAsync(ChunkPos.FromBlockPos(center), radius, maxFrames, dt, ct);
    }

    [Obsolete("Use WaitForWorldReadyAsync instead. Removed in Pharos 1.0.", DiagnosticId = "PHAROSOBS048", UrlFormat = "https://zaldaryon.github.io/Pharos/deprecations#{0}")]
    public async Task<bool> WaitForWorldReady(BlockPos center, int radius = 1, int maxFrames = 600, float dt = 1f / 60f, CancellationToken ct = default)
    {
        await WaitForWorldReadyAsync(center, radius, maxFrames, dt, ct).ConfigureAwait(false);
        return true;
    }

    /// <summary>
    /// Advances frames until all background chunk tessellation and upload queues have drained.
    /// Throws <see cref="PharosTimeoutException"/> if the queues do not drain within the frame budget.
    /// </summary>
    public async Task WaitForAllMeshesReadyAsync(int maxFrames = 600, float dt = 1f / 60f, CancellationToken ct = default)
    {
        bool ready = await TryWaitForAsync(AreAllMeshesReady, maxFrames, dt, ct).ConfigureAwait(false);
        if (!ready)
        {
            throw new PharosTimeoutException(
                $"Background mesh tessellation queue was not drained within {maxFrames} frames (dt={dt:F4}s). " +
                $"Queues remaining: awaitingTesselation={RuntimeStats.chunksAwaitingTesselation}, awaitingPooling={RuntimeStats.chunksAwaitingPooling}, " +
                $"dirtyPriority={DirtyChunksPriorityCount}, dirtyNormal={DirtyChunksCount}, dirtyLast={DirtyChunksLastCount}, " +
                $"tessPriority={TesselatedChunksPriorityCount}, tessNormal={TesselatedChunksCount}.");
        }
    }

    /// <summary>
    /// Advances frames until all background chunk tessellation and upload queues have drained.
    /// Returns false if not drained within maxFrames without throwing.
    /// </summary>
    public Task<bool> TryWaitForAllMeshesReadyAsync(int maxFrames = 600, float dt = 1f / 60f, CancellationToken ct = default)
    {
        return TryWaitForAsync(AreAllMeshesReady, maxFrames, dt, ct);
    }

    [Obsolete("Use WaitForAllMeshesReadyAsync instead. Removed in Pharos 1.0.", DiagnosticId = "PHAROSOBS049", UrlFormat = "https://zaldaryon.github.io/Pharos/deprecations#{0}")]
    public async Task<bool> WaitForAllMeshesReady(int maxFrames = 600, float dt = 1f / 60f, CancellationToken ct = default)
    {
        await WaitForAllMeshesReadyAsync(maxFrames, dt, ct).ConfigureAwait(false);
        return true;
    }
}
