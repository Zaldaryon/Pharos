using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.Client;
using Vintagestory.Client.Network;
using Vintagestory.Client.NoObf;
using Vintagestory.Common;
using Zaldaryon.Pharos.Audio;
using Zaldaryon.Pharos.Bootstrap;
using Zaldaryon.Pharos.Culling;
using Zaldaryon.Pharos.Fixtures;
using Zaldaryon.Pharos.Graphics;
using Zaldaryon.Pharos.Inspection;
using Zaldaryon.Pharos.Memory;
using Zaldaryon.Pharos.Mods;
using Zaldaryon.Pharos.Platform;
using Zaldaryon.Pharos.Player;
using Zaldaryon.Pharos.Reporting;
using Zaldaryon.Pharos.Server;
using Zaldaryon.Pharos.Input;
using Zaldaryon.Pharos.Timing;
using Zaldaryon.Pharos.Network;
using Zaldaryon.Pharos.UI;
using Zaldaryon.Pharos.World;
using Zaldaryon.Pharos.XUnit.Execution;
using Zaldaryon.Pharos.Visual;
using Zaldaryon.Pharos.Scenarios;

namespace Zaldaryon.Pharos.Core;

/// <summary>
/// Headless Vintage Story client instance running offscreen in-process.
/// </summary>
public sealed class HeadlessClient : IDisposable
{
    private bool _disposed;
    private int _sessionActivityRegistered;
    private readonly string? _tempDataPath;
    private bool _retainDataPath;
    private readonly Dictionary<string, HotReloadModSource> _hotReloadMods = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _frameSequenceGate = new();
    private readonly List<FrameSequenceRecorder> _frameSequences = [];

    // A reconnect swaps in the next game session's objects; the window, platform and drivers stay.
    private volatile ClientMain _game;
    private volatile GuiScreenRunningGame _screen;

    /// <summary>The client's current game session. A reconnect replaces it with a new one.</summary>
    public ClientMain Client => _game;
    public ClientPlatformWindows Platform { get; }
    public ScreenManager ScreenManager { get; }

    /// <summary>The running-game screen of the current game session.</summary>
    public GuiScreenRunningGame RunningGameScreen => _screen;

    /// <summary>
    /// Which game session the client is in: 1 from its first join, one more after each
    /// reconnect. See <see cref="ClientServerLoopbackSession.ReconnectAsync"/>.
    /// </summary>
    public int SessionNumber { get; private set; } = 1;

    /// <summary>
    /// Makes <paramref name="game"/> the client's game session: the drivers follow it from here
    /// on, and its mod messages go on in the same log. Runs on the client thread, between frames.
    /// </summary>
    internal void BeginGameSession(ClientMain game, GuiScreenRunningGame screen)
    {
        ClientMain previous = _game;
        Inspection.ParticleInspector.StopFor(previous);
        Inspection.TessellationCapture.StopFor(previous);
        Network.ModNetworkLog.Carry(previous, game);
        UI.HudCapture.Register(game, () => FrameController.TotalFrames);
        _events?.MoveTo(game);
        _game = game;
        _screen = screen;
        SessionNumber++;
    }
    public HeadlessWindow Window { get; }

    /// <summary>What the client has logged since it booted. See <see cref="LogCapture"/>.</summary>
    public LogCapture Logs { get; internal init; } = new(EnumAppSide.Client);
    public HeadlessFramebuffer Framebuffer => Window.Framebuffer;
    public GlRendererInfo? RendererInfo => Window.RendererInfo;
    public HeadlessClientOptions Options { get; }
    public DeterministicFrameController FrameController { get; }
    public IClientTestPlayer TestPlayer { get; }
    public ClientWorldMapAccessor WorldMap => _worldMapAccessor ??= new(this);
    public ClientMain ClientMain => Client;
    public ChunkTesselatorManager? ChunkTesselatorManager { get; private set; }
    public bool IsDisposed => _disposed;

    /// <summary>
    /// Records every <paramref name="every"/>th completed frame, up to <paramref name="max"/>.
    /// Captures are opt-in and stop at a bounded 128 MiB pixel budget.
    /// </summary>
    public FrameSequenceRecorder RecordFrames(int every = 1, int max = 300)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(every);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(max);
        ObjectDisposedException.ThrowIf(_disposed, this);
        FrameSequenceRecorder recorder = new(this, every, max);
        lock (_frameSequenceGate) _frameSequences.Add(recorder);
        return recorder;
    }

    /// <summary>Reads the current frame directly while the client's render context is current.</summary>
    internal FramebufferSnapshot CaptureFrameOnCurrentClientThread()
    {
        if (_clientThread is { IsCurrent: false })
            throw new InvalidOperationException("A frame callback must capture pixels on the client's GL thread.");
        if (_clientThread == null)
        {
            Window.NativeWindow.MakeCurrent();
            return Framebuffer.Capture();
        }
        return HeadlessFramebuffer.CaptureDefault(Platform.WindowSize.Width, Platform.WindowSize.Height);
    }

    /// <summary>Writes every recording captured during a failing scenario.</summary>
    internal IReadOnlyList<string> WriteFailureFrameArtifacts(string directory, List<string> problems)
    {
        FrameSequenceRecorder[] recorders = DrainFrameSequences();
        List<string> files = [];
        for (int i = 0; i < recorders.Length; i++)
        {
            recorders[i].Dispose();
            IReadOnlyList<string> written = [];
            IReadOnlyList<string> errors = [];
            if (FailureArtifactWriter.TryStep($"frame recording {i + 1}", problems,
                () => written = recorders[i].WriteArtifacts(directory, i + 1, out errors)))
            {
                files.AddRange(written);
                problems.AddRange(errors);
            }
        }
        return files;
    }

    /// <summary>Writes recordings marked with <see cref="FrameSequenceRecorder.Keep"/> after a pass.</summary>
    internal Exception? WriteKeptFrameArtifacts()
    {
        try
        {
            FrameSequenceRecorder[] recorders = DrainFrameSequences();
            FrameSequenceRecorder[] kept = recorders.Where(recorder => recorder.IsKept).ToArray();
            foreach (FrameSequenceRecorder recorder in recorders) recorder.Dispose();
            if (kept.Length == 0) return null;

            string directory = ScenarioTestInfo.Current is { } test
                ? FailureArtifactWriter.CreateResultDirectory(test)
                : Path.Combine(FailureArtifactWriter.Root, "kept-frame-recordings", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            ScenarioAttemptState.Current?.AddArtifactDirectory(directory);
            List<string> problems = [];
            for (int i = 0; i < kept.Length; i++)
            {
                IReadOnlyList<string> errors = [];
                if (FailureArtifactWriter.TryStep($"kept frame recording {i + 1}", problems,
                    () => _ = kept[i].WriteArtifacts(directory, i + 1, out errors)))
                {
                    problems.AddRange(errors);
                }
            }
            if (problems.Count > 0)
                return new InvalidOperationException("Pharos could not save kept frame recordings: " + string.Join("; ", problems));
            return null;
        }
        catch (Exception ex) { return ex; }
    }

    private FrameSequenceRecorder[] DrainFrameSequences()
    {
        lock (_frameSequenceGate)
        {
            FrameSequenceRecorder[] recorders = [.. _frameSequences];
            _frameSequences.Clear();
            return recorders;
        }
    }

    private ClientWorldMapAccessor? _worldMapAccessor;

    /// <summary>
    /// The client's random generators and the process-wide static ones: seeds them so a test's
    /// draws can be replayed. See <see cref="World.GameRandom"/> and <see cref="XUnit.SeededAttribute"/>.
    /// </summary>
    public World.GameRandom Random => _random ??= new World.GameRandom(new World.ClientRandomSide(this));

    private World.GameRandom? _random;

    private readonly EngineThread? _clientThread;

    /// <summary>
    /// How much of the vanilla startup this client ran. See <see cref="ClientBootMode"/>.
    /// </summary>
    public ClientBootMode BootMode { get; }

    /// <summary>
    /// Whether this client was booted with <see cref="ClientBootMode.Engine"/>.
    /// </summary>
    public bool IsEngineMode => BootMode == ClientBootMode.Engine;

    /// <summary>
    /// Whether the client has joined a server: its own player entity was spawned, every block, item
    /// and entity type the server sent has been loaded, and the client told the server it is ready
    /// to play, which is what makes the server start sending chunks. Only an engine-mode client
    /// gets here.
    /// </summary>
    public bool IsJoined
    {
        get
        {
            ClientMain game = Client;
            bool joined = !game.disposed && game.EntityPlayer?.Pos != null && game.BlocksReceivedAndLoaded && game.clientPlayingFired;

            // An engine-mode client's mods start during the join: its boot ends once it is in.
            if (joined) Logs.CompleteBoot();
            return joined;
        }
    }

    /// <summary>
    /// The warnings, errors and fatal errors the client logged while it booted: until it joined a
    /// server for an engine-mode client, whose mods start during the join, and until it booted for
    /// a fixture-mode one. See <c>docs/boot-diagnostics.md</c>.
    /// </summary>
    public BootDiagnostics BootDiagnostics => Logs.BootDiagnostics;

    /// <summary>
    /// Reads back the last rendered frame.
    /// </summary>
    /// <remarks>
    /// A fixture-mode client draws into <see cref="Framebuffer"/>. An engine-mode client renders
    /// through the vanilla pipeline, which ends by blitting to the window's back buffer, so that is
    /// what is read here.
    /// </remarks>
    public FramebufferSnapshot CaptureFrame()
    {
        if (_clientThread == null)
        {
            Window.NativeWindow.MakeCurrent();
            return Framebuffer.Capture();
        }

        return _clientThread.Invoke(() => HeadlessFramebuffer.CaptureDefault(Platform.WindowSize.Width, Platform.WindowSize.Height));
    }

    /// <summary>
    /// Runs <paramref name="action"/> on the client's main thread and waits for it. An engine-mode
    /// client has a dedicated main thread, which owns its GL context; anything that touches GL or
    /// queues engine main-thread work belongs there. A fixture-mode client runs it inline.
    /// </summary>
    public void RunOnClientThread(Action action)
    {
        ArgumentNullException.ThrowIfNull(action);
        ScenarioAbort.ThrowIfAborted();
        if (_clientThread == null) action();
        else _clientThread.Invoke(action);
    }

    /// <summary>Runs required state restoration on the client thread even after a scenario body is aborted.</summary>
    internal void RunOnClientThreadForCleanup(Action action)
    {
        ArgumentNullException.ThrowIfNull(action);
        AbortScope? previous = ScenarioAbort.Current;
        ScenarioAbort.Enter(null);
        try
        {
            if (_clientThread == null) action();
            else _clientThread.Invoke(action);
        }
        finally
        {
            ScenarioAbort.Enter(previous);
        }
    }

    /// <summary>
    /// Runs <paramref name="func"/> on the client's main thread and returns its result. See
    /// <see cref="RunOnClientThread(Action)"/>.
    /// </summary>
    public T RunOnClientThread<T>(Func<T> func)
    {
        ArgumentNullException.ThrowIfNull(func);
        ScenarioAbort.ThrowIfAborted();
        return _clientThread == null ? func() : _clientThread.Invoke(func);
    }

    /// <summary>
    /// OpenGL command proxy for recording draw and buffer operations per frame.
    /// Recording is disabled by default. Call <see cref="GlCommandProxy.Enable"/> before a frame
    /// and <see cref="GlCommandProxy.Snapshot"/> after to capture counts.
    /// </summary>
    public GlCommandProxy GL { get; } = new();

    /// <summary>
    /// Frustum and culling state inspector. Call <see cref="CullingInspector.Snapshot"/> after a
    /// frame step to capture which chunks were visible, culled, or occlusion-culled.
    /// </summary>
    public CullingInspector Culling { get; }

    /// <summary>
    /// Mesh pool and allocation metrics inspector. <see cref="MemoryInspector.PoolSnapshot"/> is
    /// always available. Call <see cref="MemoryInspector.Enable"/> to activate hit/miss and
    /// per-type allocation tracking. Use <see cref="MemoryInspector.MeasureAllocations"/> for
    /// inline heap measurement without patching.
    /// </summary>
    public MemoryInspector Memory { get; } = new();

    /// <summary>
    /// Shader program state inspector. Captures the active program, uniform values, bound textures,
    /// and redundant upload counts per frame. Recording is disabled by default; call
    /// <see cref="ShaderInspector.Enable"/> before a frame and <see cref="ShaderInspector.Snapshot"/>
    /// after to capture shader state.
    /// </summary>
    public ShaderInspector Shaders { get; } = new();

    /// <summary>
    /// Indirect draw inspector for GPU multi-draw verification. Captures indirect dispatch counts,
    /// command totals, buffer bindings, and direct draw fallback calls per frame. Recording is
    /// disabled by default; call <see cref="IndirectDrawInspector.Enable"/> before a frame and
    /// <see cref="IndirectDrawInspector.Snapshot"/> after to capture indirect draw statistics.
    /// </summary>
    public IndirectDrawInspector IndirectDraw { get; } = new();
    /// <summary>
    /// Holds and releases player actions (walk, jump, sneak, sprint, attack, use) through the keys
    /// and buttons they are bound to. Only an engine-mode client acts on them.
    /// </summary>
    public PlayerControls Controls => _controls ??= new PlayerControls(this);

    /// <summary>
    /// Every sound this client created and started: footsteps, interactions, entities, ambience,
    /// music and sounds the server told it to play. See <see cref="SoundRecorder"/>.
    /// </summary>
    public SoundRecorder Sounds { get; } = new();

    /// <summary>
    /// The client's music engine: current track, candidates, cooldowns, and selection logic.
    /// See <see cref="Audio.MusicDriver"/>.
    /// </summary>
    public Audio.MusicDriver Music => _music ??= new Audio.MusicDriver(this);

    private Audio.MusicDriver? _music;

    /// <summary>
    /// The client's ambient sounds: water, wind, fire, and other sounds from nearby blocks.
    /// See <see cref="Audio.AmbientSoundDriver"/>.
    /// </summary>
    public Audio.AmbientSoundDriver AmbientSounds => _ambientSounds ??= new Audio.AmbientSoundDriver(this);

    private Audio.AmbientSoundDriver? _ambientSounds;

    /// <summary>
    /// The client's audio level settings: master, sound, entity, ambient, weather, and music.
    /// See <see cref="Audio.AudioLevelsDriver"/>.
    /// </summary>
    public Audio.AudioLevelsDriver AudioLevels { get; } = new();

    /// <summary>
    /// Runs the client's chat commands, the ones that start with a dot, and returns their result.
    /// See <see cref="ClientCommandDriver"/>.
    /// </summary>
    public ClientCommandDriver Commands => _commands ??= new ClientCommandDriver(this);

    /// <summary>The item in the client's hand: the holds, and what the hooks did.</summary>
    public ClientHeldDriver Held => _held ??= new ClientHeldDriver(this);

    private ClientHeldDriver? _held;

    /// <summary>Whether the tests run on an Optimum build. See <see cref="Optimum"/>.</summary>
    public bool HasOptimum => OptimumDiagnostics.Loaded != null;

    /// <summary>
    /// Optimum's counters and its <c>.optimum</c> command, on an Optimum build. See
    /// <see cref="OptimumDriver"/> and <c>docs/optimum.md</c>.
    /// </summary>
    /// <exception cref="InvalidOperationException">The tests run on vanilla Vintage Story.</exception>
    public OptimumDriver Optimum => _optimum ??= OptimumDiagnostics.Loaded is { } diagnostics
        ? new OptimumDriver(this, diagnostics, OptimumInstall.Loaded!)
        : throw new InvalidOperationException(OptimumDriver.NotOptimum(Environment.GetEnvironmentVariable("VINTAGE_STORY")));

    private OptimumDriver? _optimum;

    private ClientCommandDriver? _commands;

    /// <summary>
    /// The client's translations: the lookups that found no entry, and switching the language for a
    /// test. Engine mode only. See <see cref="Translations.LanguageDriver"/>.
    /// </summary>
    /// <exception cref="InvalidOperationException">The client was not booted in engine mode.</exception>
    public Translations.LanguageDriver Lang => _lang ?? throw new InvalidOperationException("Translations are tracked on an engine-mode client only.");

    private Translations.LanguageDriver? _lang;

    /// <summary>
    /// Reloads one kind of asset as the game's <c>.reload</c> command does, then runs a frame, so
    /// what follows sees the frame after the reload:
    /// <list type="bullet">
    /// <item><c>shaders</c>: the engine's and the mods' shaders are compiled again;</item>
    /// <item><c>shapes</c>: the shapes are read again and re-tessellated;</item>
    /// <item><c>textures</c>: the textures are loaded again;</item>
    /// <item><c>lang</c>: the translations are read again;</item>
    /// <item>any other category: its assets are read again.</item>
    /// </list>
    /// Engine mode only; sounds and music are not supported.
    /// </summary>
    /// <param name="category">The category, such as <see cref="AssetCategory.shaders"/>.</param>
    /// <param name="allowErrors">Whether a reload that reported errors returns its result instead of throwing.</param>
    /// <param name="ct">Cancels the frame after the reload.</param>
    /// <exception cref="InvalidOperationException">The client is not in engine mode, or the reload reported errors.</exception>
    /// <exception cref="NotSupportedException">The category is sounds or music.</exception>
    public async Task<ReloadResult> ReloadAsync(AssetCategory category, bool allowErrors = false, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(category);
        if (!IsEngineMode) throw new InvalidOperationException("Assets are reloaded on an engine-mode client only.");

        ReloadResult result = RunOnClientThread(() => AssetReloader.Reload(Client, category, _lang));
        await FrameAsync(ct: ct).ConfigureAwait(false);
        if (!result.Succeeded && !allowErrors)
        {
            throw new InvalidOperationException($"Reloading {category.Code} reported errors; see the client log.");
        }

        return result;
    }

    /// <summary>
    /// Reloads the asset category with the code <paramref name="categoryCode"/>, such as one a mod
    /// registers. See <see cref="ReloadAsync(AssetCategory, bool, CancellationToken)"/>.
    /// </summary>
    /// <exception cref="ArgumentException">The game has no such category.</exception>
    public Task<ReloadResult> ReloadAsync(string categoryCode, bool allowErrors = false, CancellationToken ct = default) =>
        ReloadAsync(AssetReloader.Resolve(categoryCode), allowErrors, ct);

    /// <summary>
    /// Reloads translations, shapes, textures and shaders, in that order, as the separate
    /// <c>.reload</c> commands would, then runs a frame.
    /// </summary>
    /// <exception cref="InvalidOperationException">The client is not in engine mode, or a reload reported errors.</exception>
    public async Task<IReadOnlyList<ReloadResult>> ReloadAllAsync(bool allowErrors = false, CancellationToken ct = default)
    {
        if (!IsEngineMode) throw new InvalidOperationException("Assets are reloaded on an engine-mode client only.");
        ReloadResult[] results = RunOnClientThread(() =>
            AssetReloader.All.Select(category => AssetReloader.Reload(Client, category, _lang)).ToArray());
        await FrameAsync(ct: ct).ConfigureAwait(false);
        if (!allowErrors && results.FirstOrDefault(r => !r.Succeeded) is { } failed)
        {
            throw new InvalidOperationException($"Reloading {failed.Category.Code} reported errors; see the client log.");
        }

        return results;
    }

    /// <summary>
    /// Copies the current files under the mod project's root <c>assets/</c> directory for a
    /// project-backed <c>[ServerMods(HotReload = true)]</c> declaration into the running client, then reloads the engine's
    /// language, shape, texture and shader assets, following the vanilla <c>.reload</c> path.
    /// Assets found only in the project's build output remain staged but are not refreshed. The mod
    /// assembly is not unloaded or replaced, and no <c>ModSystem</c> lifecycle phase is rerun.
    /// </summary>
    /// <param name="modId">The mod's <c>modid</c> from its <c>modinfo.json</c>.</param>
    /// <param name="allowErrors">Whether a reload that reported errors returns its results instead of throwing.</param>
    /// <param name="ct">Cancels the file sync or the frame after the reload.</param>
    /// <exception cref="ArgumentException"><paramref name="modId"/> is empty.</exception>
    /// <exception cref="InvalidOperationException">The client is not joined, is not in engine mode, or the mod was not declared with <c>HotReload = true</c>.</exception>
    public async Task<IReadOnlyList<ReloadResult>> ReloadModAsync(string modId, bool allowErrors = false, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(modId);
        ct.ThrowIfCancellationRequested();
        if (!IsEngineMode) throw new InvalidOperationException("Mod assets are reloaded on an engine-mode client only.");
        if (!RunOnClientThread(() => IsJoined)) throw new InvalidOperationException("Mod assets can only be reloaded after the client has joined the server.");
        if (!_hotReloadMods.TryGetValue(modId, out HotReloadModSource? source))
        {
            throw new InvalidOperationException($"Mod '{modId}' was not declared with [ServerMods(FromProject = ..., HotReload = true)] for this client.");
        }

        ReloadResult[] results = RunOnClientThread(() =>
        {
            HotReloadModAssets.Sync(source, ct);
            return AssetReloader.All.Select(category => AssetReloader.Reload(Client, category, _lang)).ToArray();
        });
        await FrameAsync(ct: ct).ConfigureAwait(false);
        if (!allowErrors && results.FirstOrDefault(result => !result.Succeeded) is { } failed)
        {
            throw new InvalidOperationException($"Reloading assets for mod '{modId}' reported errors in {failed.Category.Code}; see the client log.");
        }

        return results;
    }

    /// <summary>Registers project-backed mods that this scenario allows <see cref="ReloadModAsync"/> to refresh.</summary>
    internal void ConfigureHotReloadMods(IEnumerable<HotReloadModSource> sources)
    {
        _hotReloadMods.Clear();
        foreach (HotReloadModSource source in sources)
        {
            if (!_hotReloadMods.TryAdd(source.ModId, source))
            {
                throw new InvalidOperationException($"More than one hot-reload project was registered for mod id '{source.ModId}'.");
            }
        }
    }

    /// <summary>
    /// The client's items: stacks by code, their tooltips and their GUI icons. Engine mode only.
    /// See <see cref="ItemDriver"/>.
    /// </summary>
    public ItemDriver Items => _items ??= new ItemDriver(this);

    private ItemDriver? _items;

    /// <summary>The client's blended ambient state: fog, ambient colour, clouds and scene brightness, plus every active modifier. See <see cref="AmbientDriver"/>.</summary>
    public AmbientDriver Ambient => _ambient ??= new AmbientDriver(this);

    private AmbientDriver? _ambient;

    /// <summary>The client's weather render state: precipitation, wind, particles and lightning. See <see cref="WeatherDriver"/>.</summary>
    public ClientWeatherDriver Weather => _weather ??= new ClientWeatherDriver(this);

    private ClientWeatherDriver? _weather;

    /// <summary>The client's sky render state: sun, moon and sky colour. See <see cref="SkyDriver"/>.</summary>
    public SkyDriver Sky => _sky ??= new SkyDriver(this);

    private SkyDriver? _sky;

    /// <summary>The client's camera: mode, FOV, position and projection. See <see cref="CameraDriver"/>.</summary>
    public CameraDriver Camera => _camera ??= new CameraDriver(this);

    private CameraDriver? _camera;

    /// <summary>The client's render pipeline: framebuffers and stages. See <see cref="PipelineDriver"/>.</summary>
    public PipelineDriver Pipeline => _pipeline ??= new PipelineDriver(this);

    private PipelineDriver? _pipeline;

    /// <summary>
    /// Steps the engine via the full platform loop (<c>ClientPlatformWindows.window_RenderFrame</c>)
    /// instead of just <c>ScreenManager.Render</c>, exercising frame pacing, background FPS limits,
    /// and any OptiTime patches on platform-loop paths. Engine mode only.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The default <see cref="FrameController"/> steps via <c>ScreenManager.Render</c>, which is
    /// deterministic and fast but bypasses the platform's frame timing logic. This stepper invokes
    /// the same callback the vanilla game window uses, so the full frame timing path runs.
    /// </para>
    /// <para>
    /// Check <see cref="PlatformLoopStepper.IsSupported"/> before use. When not supported, stepping
    /// returns <see cref="PlatformStepResult"/> with <c>Supported = false</c> and a machine-readable
    /// reason.
    /// </para>
    /// </remarks>
    /// <exception cref="InvalidOperationException">The client is not in engine mode.</exception>
    public PlatformLoopStepper PlatformLoop => _platformLoop ??= IsEngineMode
        ? new PlatformLoopStepper(Platform, ScreenManager, Window)
        : throw new InvalidOperationException("Platform loop stepping requires engine mode.");

    private PlatformLoopStepper? _platformLoop;

    /// <summary>The client's registered shader programs. See <see cref="ShaderDriver"/>.</summary>
    public ShaderDriver RegisteredShaders => _registeredShaders ??= new ShaderDriver(this);

    private ShaderDriver? _registeredShaders;

    /// <summary>The client's entity render inspection. See <see cref="EntityDriver"/>.</summary>
    /// <summary>The client's entity render inspection. See <see cref="EntityDriver"/>.</summary>
    public EntityDriver Entities => _entities ??= new EntityDriver(this);

    private EntityDriver? _entities;

    /// <summary>
    /// The client's hotkeys, its own and its mods': what they are bound to, and firing them by code.
    /// See <see cref="HotkeyDriver"/>.
    /// </summary>
    public HotkeyDriver Hotkeys => _hotkeys ??= new HotkeyDriver(this);

    /// <summary>Runs and replays seeded real input against this engine-mode client.</summary>
    public ClientInputMonkey Monkey => _monkey ??= new ClientInputMonkey(this);

    private ClientInputMonkey? _monkey;

    /// <summary>The game's F12 screenshot system, including mod hooks.</summary>
    public ScreenshotDriver Screenshots => _screenshots ??= new ScreenshotDriver(this);
    private ScreenshotDriver? _screenshots;

    /// <summary>The game's video recorder with a scoped in-memory AVI encoder.</summary>
    public VideoRecorderDriver VideoRecorder => _videoRecorder ??= new VideoRecorderDriver(this);
    private VideoRecorderDriver? _videoRecorder;

    /// <summary>Loads and deterministically plays the game's cinematic camera paths.</summary>
    public CameraPathDriver CameraPath => _cameraPath ??= new CameraPathDriver(this);
    private CameraPathDriver? _cameraPath;

    private HotkeyDriver? _hotkeys;

    /// <summary>
    /// How the client's game loaded the mods it staged: their states, systems, phases, patches and
    /// compatibility assets. Engine mode only, after the client joins. See
    /// <see cref="ModLoadReport"/> and <c>docs/mod-loading.md</c>.
    /// </summary>
    public ModLoadReport Mods
    {
        get
        {
            if (_mods != null) return _mods;
            ModLoadReport profile = RunOnClientThread(() => ModLoadReport.Capture(Client.api));
            if (profile.Loaded.Count > 0) _mods = profile;
            return profile;
        }
    }

    private ModLoadReport? _mods;

    /// <summary>Which mod supplied an asset, and whether a patch changed it. Engine mode only.</summary>
    public AssetInspector Assets => _assets ??= RunOnClientThread(() => new AssetInspector(Client.api, Mods));

    private AssetInspector? _assets;

    /// <summary>
    /// The renderers the client calls each frame, stage by stage, with their mod, and how often
    /// they are called. Engine mode only. See <see cref="Inspection.RendererInspector"/>.
    /// </summary>
    public Inspection.RendererInspector Renderers => _renderers ??= new Inspection.RendererInspector(this);

    private Inspection.RendererInspector? _renderers;

    /// <summary>Native block, item and entity texture atlas budgets. Engine mode only.</summary>
    public AtlasInspector Atlases => _atlases ??= new AtlasInspector(this);

    private AtlasInspector? _atlases;

    /// <summary>
    /// Steps <paramref name="frames"/> frames and measures them: each frame's work, its render
    /// stages and renderers, and what it allocated. Inside a client-server session the session is
    /// stepped, but its server ticks are measured only by
    /// <see cref="Server.ClientServerLoopbackSession.MeasureFramesAsync"/>. Engine mode only.
    /// </summary>
    public Task<Performance.FrameMeasurement> MeasureFramesAsync(int frames, CancellationToken ct = default) =>
        Performance.FrameMeasurer.MeasureAsync(this, null, frames, 1, StepAsync, ct);

    /// <summary>Measures frames with optional GPU timestamps and a final atlas snapshot.</summary>
    public Task<Performance.FrameMeasurement> MeasureFramesAsync(int frames, bool gpu, CancellationToken ct = default) =>
        Performance.FrameMeasurer.MeasureAsync(this, null, frames, 1, StepAsync, ct, gpu);

    /// <summary>
    /// The client's game tick listeners and callbacks, with their mod, and how often listeners are
    /// called. Engine mode only. See <see cref="Inspection.TickListenerInspector"/>.
    /// </summary>
    public Inspection.TickListenerInspector TickListeners => _tickListeners ??= new Inspection.TickListenerInspector(this);

    private Inspection.TickListenerInspector? _tickListeners;

    /// <summary>
    /// Records the client's game events, such as entities spawning and despawning, to assert on.
    /// Engine mode, in a game. See <see cref="Zaldaryon.Pharos.Events.ClientEventRecorder"/>.
    /// </summary>
    public global::Zaldaryon.Pharos.Events.ClientEventRecorder Events => _events ??= new global::Zaldaryon.Pharos.Events.ClientEventRecorder(this);

    private global::Zaldaryon.Pharos.Events.ClientEventRecorder? _events;

    /// <summary>
    /// How many particles the client has alive, and what it spawns. Engine mode only. See
    /// <see cref="Inspection.ParticleInspector"/>.
    /// </summary>
    public Inspection.ParticleInspector Particles => _particles ??= new Inspection.ParticleInspector(this);

    private Inspection.ParticleInspector? _particles;

    /// <summary>The active block-breaking decals the engine renders.</summary>
    public Inspection.DecalInspector Decals => _decals ??= new Inspection.DecalInspector(this);

    private Inspection.DecalInspector? _decals;

    /// <summary>Native chunk tessellation and resolved shape inspection. Engine mode only.</summary>
    public Inspection.TessellationInspector Tessellation => _tessellation ??= new Inspection.TessellationInspector(this);

    private Inspection.TessellationInspector? _tessellation;

    /// <summary>
    /// The blocks the client highlights in <paramref name="slot"/>, or null when nothing has
    /// highlighted in it yet. A cleared slot has no positions. Engine mode only.
    /// </summary>
    public Inspection.ClientHighlight? Highlights(int slot) => Inspection.HighlightInspector.Of(this, slot);

    /// <summary>The slots the client has highlighted in, cleared ones included. Engine mode only.</summary>
    public IReadOnlyList<int> HighlightSlots() => Inspection.HighlightInspector.SlotsOf(this);

    /// <summary>
    /// The messages the client's mods send and receive on their network channels, decoded, and
    /// messages delivered to its handlers as if the server had sent them. Engine mode only. See
    /// <see cref="Network.ModNetworkDriver"/>.
    /// </summary>
    public Network.ModNetworkDriver ModNetwork => _modNetwork ??= new Network.ModNetworkDriver(this);

    private Network.ModNetworkDriver? _modNetwork;

    /// <summary>
    /// Steps one frame for a driver that waits on the game: the whole session's when the client is
    /// in a <see cref="ClientServerLoopbackSession"/>, so the server keeps ticking, and the
    /// client's own frame otherwise.
    /// </summary>
    internal System.Func<CancellationToken, Task>? SessionStepper { get; set; }

    internal Task StepAsync(CancellationToken ct) => SessionStepper?.Invoke(ct) ?? FrameAsync(ct: ct);

    /// <summary>
    /// The client's settings, read and changed live as the settings menu does. See
    /// <see cref="ClientSettingsDriver"/>.
    /// </summary>
    public ClientSettingsDriver Settings => _settings ??= new ClientSettingsDriver(this);

    private ClientSettingsDriver? _settings;

    /// <summary>
    /// The live GUI of an engine-mode client: open dialogs, their elements with text and bounds,
    /// and real clicks and typing aimed at an element. Null for a fixture-mode client.
    /// </summary>
    public GuiDriver? Ui { get; }

    private PlayerControls? _controls;

    /// <summary>
    /// Virtual input controller for deterministic mouse and keyboard simulation.
    /// Supports synthetic input injection, state queries, and thread-safe snapshots.
    /// </summary>
    public VirtualInputController Input { get; } = new();
    /// <summary>
    /// GUI inspector for headless dialog and widget inspection.
    /// Supports enumerating open dialogs, HUD elements, and simulating button clicks.
    /// </summary>
    public GuiInspector Gui { get; }

    /// <summary>
    /// Inventory automation controller for slot operations, drag-and-drop, and crafting grid manipulation.
    /// Supports deterministic inventory interactions without a live server using mock state.
    /// </summary>
    public InventoryAutomation Inventory { get; }

    /// <summary>
    /// Block interaction simulator for deterministic placement, breaking, and tool usage.
    /// Supports mock mode for pure-logic testing without a live server.
    /// </summary>
    public BlockInteractionSimulator BlockInteraction { get; } = new();

    /// <summary>
    /// Packet recorder for capturing network packets during live or loopback sessions.
    /// Supports deterministic recording, JSON serialization, and offline replay.
    /// </summary>
    public PacketRecorder PacketRecorder { get; } = new();

    /// <summary>
    /// Network degradation simulator for testing client behavior under adverse network conditions.
    /// Supports configurable latency, packet drop, jitter, and corruption with deterministic seeding.
    /// </summary>
    public NetworkDegradationSimulator NetworkDegradation { get; } = new();

    /// <summary>
    /// Disconnect simulator for testing client resilience to server disconnects and crashes.
    /// Supports various disconnect reasons, reconnect attempt tracking, and crash containment.
    /// </summary>
    public DisconnectSimulator DisconnectSimulator { get; } = new();

    /// <summary>
    /// Managed object leak tracker for detecting unreturned mesh parts and unrecycled MeshData.
    /// Call <see cref="ManagedLeakTracker.StartBaseline"/> before a scenario and
    /// <see cref="ManagedLeakTracker.GetLeakReport"/> after to detect leaks.
    /// </summary>
    public ManagedLeakTracker ManagedLeaks { get; } = new();

    /// <summary>Whether <see cref="RetainDataPath"/> was called.</summary>
    internal bool IsDataPathRetained => _retainDataPath;

    /// <summary>The client's data path: the one given in the options, or its temporary one.</summary>
    internal string? DataPath => Options.DataPath ?? _tempDataPath;

    /// <summary>
    /// Keeps a temporary data path when the client is disposed, so it can be inspected after a
    /// failure. Returns the path kept, or null when the client has no temporary data path.
    /// </summary>
    internal string? RetainDataPath()
    {
        _retainDataPath = true;
        return _tempDataPath;
    }

    internal HeadlessClient(
        ClientMain client,
        ClientPlatformWindows platform,
        ScreenManager screenManager,
        GuiScreenRunningGame runningGameScreen,
        HeadlessWindow window,
        HeadlessClientOptions options,
        string? tempDataPath,
        ClientBootMode bootMode = ClientBootMode.Fixture,
        EngineThread? clientThread = null)
    {
        BootMode = bootMode;
        _clientThread = clientThread;
        _game = client;
        Platform = platform;
        ScreenManager = screenManager;
        _screen = runningGameScreen;
        Window = window;
        window.Owner = this;
        Input.AttachOwner(this);
        Options = options;
        _tempDataPath = tempDataPath;
        FrameController = new DeterministicFrameController(() => Client, platform, screenManager, () => RunningGameScreen, window)
        {
            BootMode = bootMode,
            ClientThread = clientThread,
            CharacterClass = options.CompleteCharacterSelection ? options.CharacterClass : null,
        };
        // Mod messages are recorded from before the client connects.
        if (bootMode == ClientBootMode.Engine)
        {
            Network.ModNetworkLog.Register(client, () => FrameController.TotalFrames);
            UI.HudCapture.Register(client, () => FrameController.TotalFrames);
        }
        Gui = new GuiInspector(screenManager);
        Memory.Owner = this;
        TestPlayer = new ClientTestPlayer(() => Client);
        Culling = new CullingInspector(() => Client);
        Inventory = new InventoryAutomation(TestPlayer.Inventory);
        Sounds.Activate();

        if (bootMode == ClientBootMode.Engine)
        {
            Input.Sink = new EngineInputSink(this);
            ((ClientTestPlayer)TestPlayer).UseEngineCamera();
            Ui = new GuiDriver(this);
            ((ClientTestPlayer)TestPlayer).UseGuiDriver(() => Ui);
            Gui.Driver = Ui;
            Inventory.Live = new LiveInventory(this, Ui);
            _lang = new Translations.LanguageDriver(this, () => clientThread?.IsCurrent ?? false);
        }

        // Before the client joins or steps: what the game makes from here on can be seeded.
        Random.HookAtBoot();
        GameSessionActivity.Started();
        _sessionActivityRegistered = 1;
    }

    /// <summary>
    /// Advances the client by one deterministic frame.
    /// </summary>
    public Task FrameAsync(float dt = 1f / 60f, CancellationToken ct = default)
    {
        return FrameController.FrameAsync(dt, ct);
    }

    [Obsolete("Use FrameAsync instead. Removed in Pharos 1.0.", DiagnosticId = "PHAROSOBS001", UrlFormat = "https://zaldaryon.github.io/Pharos/deprecations#{0}")]
    public Task Frame(float dt = 1f / 60f, CancellationToken ct = default)
    {
        return FrameAsync(dt, ct);
    }

    /// <summary>
    /// Advances the client by N deterministic frames.
    /// </summary>
    public Task FramesAsync(int count, float dt = 1f / 60f, CancellationToken ct = default)
    {
        return FrameController.FramesAsync(count, dt, ct);
    }

    [Obsolete("Use FramesAsync instead. Removed in Pharos 1.0.", DiagnosticId = "PHAROSOBS002", UrlFormat = "https://zaldaryon.github.io/Pharos/deprecations#{0}")]
    public Task Frames(int count, float dt = 1f / 60f, CancellationToken ct = default)
    {
        return FramesAsync(count, dt, ct);
    }

    /// <summary>
    /// Advances frames until the specified predicate returns true.
    /// Throws <see cref="PharosTimeoutException"/> if the condition is not met within maxFrames.
    /// </summary>
    public Task WaitForAsync(Func<bool> predicate, int maxFrames = 600, float dt = 1f / 60f, CancellationToken ct = default)
    {
        return FrameController.WaitForAsync(predicate, maxFrames, dt, ct);
    }

    /// <summary>
    /// Advances frames until the specified predicate returns true or maximum frames reached.
    /// Returns false if maxFrames was reached without the predicate returning true.
    /// </summary>
    public Task<bool> TryWaitForAsync(Func<bool> predicate, int maxFrames = 600, float dt = 1f / 60f, CancellationToken ct = default)
    {
        return FrameController.TryWaitForAsync(predicate, maxFrames, dt, ct);
    }

    [Obsolete("Use WaitForAsync or TryWaitForAsync instead. Removed in Pharos 1.0.", DiagnosticId = "PHAROSOBS003", UrlFormat = "https://zaldaryon.github.io/Pharos/deprecations#{0}")]
    public Task<bool> WaitFor(Func<bool> predicate, int maxFrames = 600, float dt = 1f / 60f, CancellationToken ct = default)
    {
        return TryWaitForAsync(predicate, maxFrames, dt, ct);
    }

    /// <summary>
    /// Advances frames until the specified chunk is meshed or confirmed empty.
    /// Throws <see cref="PharosTimeoutException"/> if the chunk is not meshed within maxFrames.
    /// </summary>
    public Task WaitForChunkMeshedAsync(ChunkPos chunkPos, int maxFrames = 600, float dt = 1f / 60f, CancellationToken ct = default)
    {
        return FrameController.WaitForChunkMeshedAsync(chunkPos, maxFrames, dt, ct);
    }

    public Task<bool> TryWaitForChunkMeshedAsync(ChunkPos chunkPos, int maxFrames = 600, float dt = 1f / 60f, CancellationToken ct = default)
    {
        return FrameController.TryWaitForChunkMeshedAsync(chunkPos, maxFrames, dt, ct);
    }

    public Task WaitForChunkMeshedAsync(int chunkX, int chunkY, int chunkZ, int maxFrames = 600, float dt = 1f / 60f, CancellationToken ct = default)
    {
        return FrameController.WaitForChunkMeshedAsync(chunkX, chunkY, chunkZ, maxFrames, dt, ct);
    }

    public Task<bool> TryWaitForChunkMeshedAsync(int chunkX, int chunkY, int chunkZ, int maxFrames = 600, float dt = 1f / 60f, CancellationToken ct = default)
    {
        return FrameController.TryWaitForChunkMeshedAsync(chunkX, chunkY, chunkZ, maxFrames, dt, ct);
    }

    public Task WaitForChunkMeshedAsync(Vec3i chunkPos, int maxFrames = 600, float dt = 1f / 60f, CancellationToken ct = default)
    {
        return FrameController.WaitForChunkMeshedAsync(chunkPos, maxFrames, dt, ct);
    }

    public Task<bool> TryWaitForChunkMeshedAsync(Vec3i chunkPos, int maxFrames = 600, float dt = 1f / 60f, CancellationToken ct = default)
    {
        return FrameController.TryWaitForChunkMeshedAsync(chunkPos, maxFrames, dt, ct);
    }

    public Task WaitForChunkMeshedAsync(BlockPos blockPos, int maxFrames = 600, float dt = 1f / 60f, CancellationToken ct = default)
    {
        return FrameController.WaitForChunkMeshedAsync(blockPos, maxFrames, dt, ct);
    }

    public Task<bool> TryWaitForChunkMeshedAsync(BlockPos blockPos, int maxFrames = 600, float dt = 1f / 60f, CancellationToken ct = default)
    {
        return FrameController.TryWaitForChunkMeshedAsync(blockPos, maxFrames, dt, ct);
    }

    [Obsolete("Use WaitForChunkMeshedAsync instead. Removed in Pharos 1.0.", DiagnosticId = "PHAROSOBS004", UrlFormat = "https://zaldaryon.github.io/Pharos/deprecations#{0}")]
    public async Task<bool> WaitForChunkMeshed(ChunkPos chunkPos, int maxFrames = 600, float dt = 1f / 60f, CancellationToken ct = default)
    {
        await WaitForChunkMeshedAsync(chunkPos, maxFrames, dt, ct).ConfigureAwait(false);
        return true;
    }

    [Obsolete("Use WaitForChunkMeshedAsync instead. Removed in Pharos 1.0.", DiagnosticId = "PHAROSOBS005", UrlFormat = "https://zaldaryon.github.io/Pharos/deprecations#{0}")]
    public async Task<bool> WaitForChunkMeshed(int chunkX, int chunkY, int chunkZ, int maxFrames = 600, float dt = 1f / 60f, CancellationToken ct = default)
    {
        await WaitForChunkMeshedAsync(chunkX, chunkY, chunkZ, maxFrames, dt, ct).ConfigureAwait(false);
        return true;
    }

    [Obsolete("Use WaitForChunkMeshedAsync instead. Removed in Pharos 1.0.", DiagnosticId = "PHAROSOBS006", UrlFormat = "https://zaldaryon.github.io/Pharos/deprecations#{0}")]
    public async Task<bool> WaitForChunkMeshed(Vec3i chunkPos, int maxFrames = 600, float dt = 1f / 60f, CancellationToken ct = default)
    {
        await WaitForChunkMeshedAsync(chunkPos, maxFrames, dt, ct).ConfigureAwait(false);
        return true;
    }

    [Obsolete("Use WaitForChunkMeshedAsync instead. Removed in Pharos 1.0.", DiagnosticId = "PHAROSOBS007", UrlFormat = "https://zaldaryon.github.io/Pharos/deprecations#{0}")]
    public async Task<bool> WaitForChunkMeshed(BlockPos blockPos, int maxFrames = 600, float dt = 1f / 60f, CancellationToken ct = default)
    {
        await WaitForChunkMeshedAsync(blockPos, maxFrames, dt, ct).ConfigureAwait(false);
        return true;
    }

    /// <summary>
    /// Advances frames until the specified chunk radius around the player is loaded and meshed.
    /// Throws <see cref="PharosTimeoutException"/> if chunks are not ready within maxFrames.
    /// </summary>
    public Task WaitForWorldReadyAsync(int radius = 1, int maxFrames = 600, float dt = 1f / 60f, CancellationToken ct = default)
    {
        return FrameController.WaitForWorldReadyAsync(radius, maxFrames, dt, ct);
    }

    public Task<bool> TryWaitForWorldReadyAsync(int radius = 1, int maxFrames = 600, float dt = 1f / 60f, CancellationToken ct = default)
    {
        return FrameController.TryWaitForWorldReadyAsync(radius, maxFrames, dt, ct);
    }

    public Task WaitForWorldReadyAsync(ChunkPos center, int radius = 1, int maxFrames = 600, float dt = 1f / 60f, CancellationToken ct = default)
    {
        return FrameController.WaitForWorldReadyAsync(center, radius, maxFrames, dt, ct);
    }

    public Task<bool> TryWaitForWorldReadyAsync(ChunkPos center, int radius = 1, int maxFrames = 600, float dt = 1f / 60f, CancellationToken ct = default)
    {
        return FrameController.TryWaitForWorldReadyAsync(center, radius, maxFrames, dt, ct);
    }

    public Task WaitForWorldReadyAsync(BlockPos center, int radius = 1, int maxFrames = 600, float dt = 1f / 60f, CancellationToken ct = default)
    {
        return FrameController.WaitForWorldReadyAsync(center, radius, maxFrames, dt, ct);
    }

    public Task<bool> TryWaitForWorldReadyAsync(BlockPos center, int radius = 1, int maxFrames = 600, float dt = 1f / 60f, CancellationToken ct = default)
    {
        return FrameController.TryWaitForWorldReadyAsync(center, radius, maxFrames, dt, ct);
    }

    [Obsolete("Use WaitForWorldReadyAsync instead. Removed in Pharos 1.0.", DiagnosticId = "PHAROSOBS008", UrlFormat = "https://zaldaryon.github.io/Pharos/deprecations#{0}")]
    public async Task<bool> WaitForWorldReady(int radius = 1, int maxFrames = 600, float dt = 1f / 60f, CancellationToken ct = default)
    {
        await WaitForWorldReadyAsync(radius, maxFrames, dt, ct).ConfigureAwait(false);
        return true;
    }

    [Obsolete("Use WaitForWorldReadyAsync instead. Removed in Pharos 1.0.", DiagnosticId = "PHAROSOBS009", UrlFormat = "https://zaldaryon.github.io/Pharos/deprecations#{0}")]
    public async Task<bool> WaitForWorldReady(ChunkPos center, int radius = 1, int maxFrames = 600, float dt = 1f / 60f, CancellationToken ct = default)
    {
        await WaitForWorldReadyAsync(center, radius, maxFrames, dt, ct).ConfigureAwait(false);
        return true;
    }

    [Obsolete("Use WaitForWorldReadyAsync instead. Removed in Pharos 1.0.", DiagnosticId = "PHAROSOBS010", UrlFormat = "https://zaldaryon.github.io/Pharos/deprecations#{0}")]
    public async Task<bool> WaitForWorldReady(BlockPos center, int radius = 1, int maxFrames = 600, float dt = 1f / 60f, CancellationToken ct = default)
    {
        await WaitForWorldReadyAsync(center, radius, maxFrames, dt, ct).ConfigureAwait(false);
        return true;
    }

    /// <summary>
    /// Advances frames until all background chunk tessellation and upload queues have drained.
    /// Throws <see cref="PharosTimeoutException"/> if queues do not drain within maxFrames.
    /// </summary>
    public Task WaitForAllMeshesReadyAsync(int maxFrames = 600, float dt = 1f / 60f, CancellationToken ct = default)
    {
        return FrameController.WaitForAllMeshesReadyAsync(maxFrames, dt, ct);
    }

    public Task<bool> TryWaitForAllMeshesReadyAsync(int maxFrames = 600, float dt = 1f / 60f, CancellationToken ct = default)
    {
        return FrameController.TryWaitForAllMeshesReadyAsync(maxFrames, dt, ct);
    }

    [Obsolete("Use WaitForAllMeshesReadyAsync instead. Removed in Pharos 1.0.", DiagnosticId = "PHAROSOBS011", UrlFormat = "https://zaldaryon.github.io/Pharos/deprecations#{0}")]
    public async Task<bool> WaitForAllMeshesReady(int maxFrames = 600, float dt = 1f / 60f, CancellationToken ct = default)
    {
        await WaitForAllMeshesReadyAsync(maxFrames, dt, ct).ConfigureAwait(false);
        return true;
    }

    /// <summary>
    /// Advances the client by one deterministic frame synchronously.
    /// </summary>
    public void Step(float dt = 1f / 60f)
    {
        FrameController.Step(dt);
    }

    /// <summary>
    /// Advances the client by N deterministic frames synchronously.
    /// </summary>
    public void StepFrames(int count, float dt = 1f / 60f)
    {
        FrameController.StepFrames(count, dt);
    }

    /// <summary>
    /// Prepares the engine startup state the vanilla render pass needs, so that
    /// <c>GuiScreenRunningGame.RenderToPrimary</c> can run in this fixture-mode client.
    /// </summary>
    /// <remarks>
    /// Opt-in. The default boot path leaves this state unset so chunk fixtures keep
    /// running unchanged. See <see cref="ClientEngineStartup"/> for what is filled in and
    /// what is still missing.
    /// </remarks>
    public string? PrepareRenderPass(Vec3d? playerPosition = null)
    {
        return ClientEngineStartup.Prepare(this, playerPosition);
    }

    /// <summary>
    /// Whether the vanilla render pass would get past its player null check right now.
    /// </summary>
    public bool IsRenderGateOpen => ClientEngineStartup.IsRenderGateOpen(this);

    /// <summary>
    /// Connects the headless client to an in-process embedded Atlas server instance using engine singleplayer loopback.
    /// </summary>
    /// <remarks>
    /// This overload uses the legacy <see cref="AtlasServerHost"/>. For new code, use
    /// <see cref="ConnectLoopback(EmbeddedServerHost, string)"/> instead.
    /// </remarks>
    [Obsolete("Use ConnectLoopback(EmbeddedServerHost, string) instead. AtlasServerHost Removed in Pharos 1.0.", DiagnosticId = "PHAROSOBS012", UrlFormat = "https://zaldaryon.github.io/Pharos/deprecations#{0}")]
    public ClientServerLoopbackSession ConnectLoopback(AtlasServerHost server, string playerName = "PharosTest")
    {
        ArgumentNullException.ThrowIfNull(server);

        ClientSettings.PlayerName = playerName;
        ClientSettings.PlayerUID = "pharos-" + playerName.ToLowerInvariant();

        Client.IsSingleplayer = true;
        Client.Connectdata = new ServerConnectData
        {
            Host = "localhost",
            Port = 42424
        };

        FieldInfo? serverInfoField = typeof(ClientMain).GetField("ServerInfo", BindingFlags.NonPublic | BindingFlags.Instance);
        if (serverInfoField != null)
        {
            object? serverInfo = serverInfoField.GetValue(Client);
            if (serverInfo == null)
            {
                serverInfo = Activator.CreateInstance(serverInfoField.FieldType);
                serverInfoField.SetValue(Client, serverInfo);
            }
            serverInfo?.GetType().GetField("connectdata")?.SetValue(serverInfo, Client.Connectdata);
        }

        Platform.singlePlayerServerDummyNetwork = new DummyNetwork[2]
        {
            server.TcpNetwork,
            server.UdpNetwork
        };

        DummyTcpNetClient dummyTcp = new();
        dummyTcp.SetNetwork(server.TcpNetwork);
        Client.MainNetClient = dummyTcp;

        DummyUdpNetClient dummyUdp = new();
        dummyUdp.SetNetwork(server.UdpNetwork);
        Client.UdpNetClient = dummyUdp;

        Client.Connect();

#pragma warning disable CS0618 // Internal use of obsolete constructor
        return new ClientServerLoopbackSession(this, server);
#pragma warning restore CS0618
    }

    /// <summary>
    /// Connects the headless client to an in-process embedded server instance using native loopback networking.
    /// </summary>
    /// <param name="server">The embedded server host to connect to.</param>
    /// <param name="playerName">The player name for this client connection.</param>
    /// <returns>A loopback session for coordinating client-server interaction.</returns>
    /// <remarks>
    /// <para>
    /// This method sets up loopback networking between the client and server using the engine's
    /// singleplayer dummy network transport. The handshake follows the correct two-step sequence:
    /// </para>
    /// <list type="number">
    /// <item>Packet 33 (LoginTokenQuery) - Client requests a login token</item>
    /// <item>Packet 1 (ClientIdentification) - Client sends identification with the received token</item>
    /// </list>
    /// <para>
    /// Socket slot 0 is reserved by the engine; this connection uses slot 1+.
    /// </para>
    /// </remarks>
    public ClientServerLoopbackSession ConnectLoopback(EmbeddedServerHost server, string playerName = "PharosTest")
    {
        ArgumentNullException.ThrowIfNull(server);

        server.MarkLoopbackClientAttached();

        if (IsEngineMode)
        {
            return ConnectEngineLoopback(server, playerName);
        }

        ClientSettings.PlayerName = playerName;
        ClientSettings.PlayerUID = "pharos-" + playerName.ToLowerInvariant();

        Client.IsSingleplayer = true;
        Client.Connectdata = new ServerConnectData
        {
            Host = "localhost",
            Port = 42424
        };

        FieldInfo? serverInfoField = typeof(ClientMain).GetField("ServerInfo", BindingFlags.NonPublic | BindingFlags.Instance);
        if (serverInfoField != null)
        {
            object? serverInfo = serverInfoField.GetValue(Client);
            if (serverInfo == null)
            {
                serverInfo = Activator.CreateInstance(serverInfoField.FieldType);
                serverInfoField.SetValue(Client, serverInfo);
            }
            serverInfo?.GetType().GetField("connectdata")?.SetValue(serverInfo, Client.Connectdata);
        }

        Platform.singlePlayerServerDummyNetwork = new DummyNetwork[2]
        {
            server.TcpNetwork,
            server.UdpNetwork
        };

        DummyTcpNetClient dummyTcp = new();
        dummyTcp.SetNetwork(server.TcpNetwork);
        Client.MainNetClient = dummyTcp;

        DummyUdpNetClient dummyUdp = new();
        dummyUdp.SetNetwork(server.UdpNetwork);
        Client.UdpNetClient = dummyUdp;

        Client.Connect();

        return new ClientServerLoopbackSession(this, server);
    }

    /// <summary>
    /// Connects to an embedded server over its real network sockets, as a player on the same
    /// machine would. The server must listen on the network; see
    /// <see cref="ServerWorldOptions.ListenPort"/>. The session ticks the server in lockstep, as
    /// an in-memory session does, but the packets travel over TCP and UDP.
    /// </summary>
    /// <param name="server">The embedded server.</param>
    /// <param name="auth">Who the client joins as; see <see cref="ClientAuth"/>.</param>
    /// <exception cref="InvalidOperationException">
    /// The client is not in engine mode, or the server does not listen on the network.
    /// </exception>
    public ClientServerLoopbackSession ConnectTcp(EmbeddedServerHost server, ClientAuth auth)
    {
        ArgumentNullException.ThrowIfNull(server);
        int port = server.Port ?? throw new InvalidOperationException(
            "The server does not listen on the network. Boot it with ServerWorldOptions.ListenPort set.");

        ConnectOverNetwork(server.Options.ListenAddress, port, auth);
        return new ClientServerLoopbackSession(this, server);
    }

    /// <summary>
    /// Connects to a server this process does not run, such as a dedicated server, over the
    /// network.
    /// </summary>
    /// <param name="host">The server's host name or address.</param>
    /// <param name="port">The server's port.</param>
    /// <param name="auth">Who the client joins as. A server with player verification on accepts
    /// only <see cref="ClientAuth.Online"/> clients.</param>
    /// <exception cref="InvalidOperationException">The client is not in engine mode.</exception>
    public RemoteServerSession ConnectRemote(string host, int port, ClientAuth auth)
    {
        ArgumentException.ThrowIfNullOrEmpty(host);
        ConnectOverNetwork(host, port, auth);
        // The remote server runs on its own: waiting drivers step only this client.
        SessionStepper = null;
        return new RemoteServerSession(this, host, port);
    }

    private void ConnectOverNetwork(string host, int port, ClientAuth auth)
    {
        ArgumentNullException.ThrowIfNull(auth);
        if (!IsEngineMode)
        {
            throw new InvalidOperationException("Only an engine-mode client can join a server over the network.");
        }

        _sessionCredentialsSet |= auth.IsOnline;

        RunOnClientThread(() =>
        {
            ClientSettings.PlayerName = auth.PlayerName;
            ClientSettings.PlayerUID = auth.PlayerUid;
            ClientSettings.Sessionkey = auth.SessionKey ?? "";
            ClientSettings.SessionSignature = auth.SessionSignature ?? "";
            ClientSettings.MpToken = null;

            // Offline, the client answers the server's login token itself. Online, it asks the
            // auth server for a multiplayer token, which the server validates.
            ScreenManager.ClientIsOffline = !auth.IsOnline;

            Client.IsSingleplayer = false;
            Client.Connectdata = new ServerConnectData { Host = host, Port = port };
            Client.MainNetClient = new OrderedTcpNetClient();
            Client.UdpNetClient = new UdpNetClient();
            Client.Connect();
        });
    }

    // Whether an online session's key reached the process-wide settings, to clear it on dispose.
    private bool _sessionCredentialsSet;

    private ClientServerLoopbackSession ConnectEngineLoopback(EmbeddedServerHost server, string playerName)
    {
        ClientSettings.PlayerName = playerName;
        ClientSettings.PlayerUID = "pharos-" + playerName.ToLowerInvariant();

        // The engine-mode client joins through the multiplayer handshake, over the same in-memory
        // dummy sockets singleplayer uses. Singleplayer proper expects the server to push its
        // assets straight into ClientSystemStartup while the server boots, which only works when
        // the client already exists at that moment; an embedded server is booted first, so that
        // push finds nobody and the client later gets ServerReady before any assets. The
        // multiplayer path asks for everything after identifying instead. It needs no auth server:
        // the client was started offline, so it answers the login token itself, and the server
        // treats any dummy-socket connection as local and skips player verification.
        Client.IsSingleplayer = false;
        Client.Connectdata = new ServerConnectData
        {
            Host = "localhost",
            Port = 42424
        };

        ForgetLocalAssetPush(server);

        (LoopbackLink link, LinkedTcpNetClient tcp, LinkedUdpNetClient udp) = RunOnClientThread(() => WireEngineLoopback(server.TcpNetwork, server.UdpNetwork));

        RunOnClientThread(Client.Connect);

        return new ClientServerLoopbackSession(this, server, link, tcp, udp, playerName);
    }

    // The name of the mod channel a packet's channel id belongs to on the client, or null when none does.
    private string? ChannelName(int channelId, bool udp)
    {
        ClientMain? game = Client;
        if (game?.api?.Network is not NetworkAPI api) return null;
        NetworkChannel? channel = ModChannels.ForSentId(api, channelId, udp);
        return channel is null ? null : ModChannels.Name(channel);
    }

    /// <summary>
    /// Gives the game sockets on <paramref name="tcpNetwork"/> and <paramref name="udpNetwork"/>
    /// that pass every packet through a new link, which records and degrades it. Runs on the
    /// client thread.
    /// </summary>
    internal (LoopbackLink Link, LinkedTcpNetClient Tcp, LinkedUdpNetClient Udp) WireEngineLoopback(DummyNetwork tcpNetwork, DummyNetwork udpNetwork)
    {
        LoopbackLink link = new(PacketRecorder, NetworkDegradation, ChannelName, () => FrameController.TotalFrames);

        LinkedTcpNetClient tcp = new(link);
        tcp.SetNetwork(tcpNetwork);
        Client.MainNetClient = tcp;

        LinkedUdpNetClient udp = new(link);
        udp.SetNetwork(udpNetwork);
        Client.UdpNetClient = udp;

        EngineLink = link;
        EngineUdp = udp;
        return (link, tcp, udp);
    }

    /// <summary>The link the engine's sockets pass through, or null in fixture mode, where no network processing runs.</summary>
    internal LoopbackLink? EngineLink { get; private set; }

    /// <summary>The datagram socket the engine reads, for a replay to hand datagrams to.</summary>
    internal LinkedUdpNetClient? EngineUdp { get; private set; }

    private ClientReplay? _replay;

    /// <summary>Replays recorded server traffic into the engine-mode client.</summary>
    public ClientReplay Replay => _replay ??= new ClientReplay(this);

    private static readonly FieldInfo? s_serverAssetsSentLocallyField =
        typeof(Vintagestory.Server.ServerMain).GetField("serverAssetsSentLocally", BindingFlags.Instance | BindingFlags.NonPublic);

    private static readonly FieldInfo? s_worldMetaDataSentLocallyField =
        typeof(Vintagestory.Server.ServerMain).GetField("worldMetaDataPacketAlreadySentToSinglePlayer", BindingFlags.Instance | BindingFlags.NonPublic);

    internal static void ForgetLocalAssetPush(EmbeddedServerHost server)
    {
        // When the server finishes building its asset packet it pushes its identification, assets
        // and world metadata straight into whatever ClientSystemStartup.instance is at that
        // moment, a static that outlives its client. It then remembers having done so and skips
        // sending the identification over the socket to every dummy-socket client. That push can
        // land on a client from an earlier test, or on this client before it connected, and
        // either way the handshake below would wait for an identification that never comes.
        // Clearing the flags makes the server send everything over the socket, in order.
        s_serverAssetsSentLocallyField?.SetValue(server.Server, false);
        s_worldMetaDataSentLocallyField?.SetValue(server.Server, false);
    }

    /// <summary>
    /// Initializes a standalone mock world within ClientWorldMap without running an embedded or remote server.
    /// Configures world dimensions, lighting models, chunk data pools, and initializes terrain mesher state.
    /// </summary>
    public void InitializeMockWorld(Vec3i? mapSize = null, int defaultSunlight = 31)
    {
        // Vanilla defaults for the values Packet_LevelInitialize would have carried.
        const int DefaultChunkSize = 32;
        const int DefaultRegionSize = 512;
        const int DefaultMaxViewDistance = 8;

        Vec3i size = mapSize ?? new Vec3i(1024, 256, 1024);
        Client.WorldMap.OnMapSizeReceived(size, new Vec3i(32, 256, 32));

        // OnMapSizeReceived only fills mapsize, chunks, chunkMapSizeY, the index multipliers and
        // the region counts. The chunk and region SIZES arrive separately in
        // Packet_LevelInitialize, which ClientSystemStartup.HandleLevelInitialize applies, and a
        // mock world never sees a server. Left at 0 they make
        // ClientWorldMap.MapRegionSizeInChunks (RegionSize / ServerChunkSize) zero, and
        // ChunkTesselator.BeginProcessChunk divides by it through
        // LoadOrCreateLerpedClimateMapOffthread the moment a chunk has any visible face, which is
        // why tessellation only survived on builds where the fixture tesselated to nothing.
        // ClientEngineStartup fills these too, but that is the opt-in render path; tessellation
        // reaches them without it. Only fill what is unset so a real login still wins.
        if (Client.WorldMap.ClientChunkSize <= 0) Client.WorldMap.ClientChunkSize = DefaultChunkSize;
        if (Client.WorldMap.ServerChunkSize <= 0) Client.WorldMap.ServerChunkSize = DefaultChunkSize;
        if (Client.WorldMap.MapChunkSize <= 0) Client.WorldMap.MapChunkSize = DefaultChunkSize;
        if (Client.WorldMap.regionSize <= 0) Client.WorldMap.regionSize = DefaultRegionSize;
        if (Client.WorldMap.MaxViewDistance <= 0) Client.WorldMap.MaxViewDistance = DefaultMaxViewDistance;

        Client.WorldMap.SunBrightness = Math.Clamp(defaultSunlight, 0, 31);
        Client.WorldMap.BlockLightLevels = new float[32];
        Client.WorldMap.SunLightLevels = new float[32];
        Client.WorldMap.BlockLightLevelsByte = new byte[32];
        Client.WorldMap.SunLightLevelsByte = new byte[32];
        Client.WorldMap.hueLevels = new byte[32];
        Client.WorldMap.satLevels = new byte[32];
        for (int i = 0; i < 32; i++)
        {
            float lvl = i / 31f;
            Client.WorldMap.BlockLightLevels[i] = lvl;
            Client.WorldMap.SunLightLevels[i] = lvl;
            Client.WorldMap.BlockLightLevelsByte[i] = (byte)(255 * lvl);
            Client.WorldMap.SunLightLevelsByte[i] = (byte)(255 * lvl);
        }

        Client.WorldMap.OnBlocksAndLightLevelsReceived();

        // Ensure frustum culler is initialized for distance and culling checks
        FieldInfo? frustumField = typeof(ClientMain).GetField("frustumCuller", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
        if (frustumField?.GetValue(Client) == null)
        {
            FrustumCulling culler = new();
            culler.UpdateViewDistance(ClientSettings.ViewDistance);
            frustumField?.SetValue(Client, culler);
        }

        // Enable terrain tessellation and initialize ChunkTesselator
        Client.ShouldTesselateTerrain = true;

        if (ChunkTesselatorManager == null)
        {
            ChunkTesselatorManager = new ChunkTesselatorManager(Client);
            FrameController.ChunkTesselatorManager = ChunkTesselatorManager;
        }

        // Optimum's manager owns its tesselator pool and gates its frame pass on
        // PrimaryTesselator.started, so configure and start that instance when the
        // build exposes it. Otherwise fall back to a standalone tesselator.
        ChunkTesselator? primary = ChunkTesselatorManager
            .GetType()
            .GetProperty("PrimaryTesselator", BindingFlags.Instance | BindingFlags.Public)
            ?.GetValue(ChunkTesselatorManager) as ChunkTesselator;

        if (primary != null)
        {
            Client.TerrainChunkTesselator = primary;
        }
        else if (Client.TerrainChunkTesselator == null)
        {
            Client.TerrainChunkTesselator = new ChunkTesselator(Client);
        }

        ChunkTesselator tct = Client.TerrainChunkTesselator;
        FieldInfo? lightsGoField = typeof(ChunkTesselator).GetField("lightsGo", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
        FieldInfo? texturesGoField = typeof(ChunkTesselator).GetField("blockTexturesGo", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
        lightsGoField?.SetValue(tct, true);
        texturesGoField?.SetValue(tct, true);

        try
        {
            tct.Start();
        }
        catch
        {
            FieldInfo? startedField = typeof(ChunkTesselator).GetField("started", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
            startedField?.SetValue(tct, true);
        }

        // Ensure chunk renderer is wired if atlas textures are available
        FieldInfo? rendererField = typeof(ClientMain).GetField("chunkRenderer", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
        if (rendererField?.GetValue(Client) == null)
        {
            int[] textureIds = (Client.BlockAtlasManager?.AtlasTextures != null && Client.BlockAtlasManager.AtlasTextures.Count > 0)
                ? Client.BlockAtlasManager.AtlasTextures.Select(t => t.TextureId).ToArray()
                : new int[] { 1 };
            ChunkRenderer renderer = new(textureIds, Client);
            rendererField?.SetValue(Client, renderer);
        }
    }

    /// <summary>
    /// Injects a synthetic ChunkFixture directly into ClientWorldMap chunk cache.
    /// </summary>
    public ClientChunk InjectChunk(ChunkFixture fixture, bool triggerTesselation = true)
    {
        ArgumentNullException.ThrowIfNull(fixture);

        if (Client.WorldMap.MapSizeY <= 0)
        {
            InitializeMockWorld();
        }

        FieldInfo? poolField = typeof(ClientWorldMap).GetField("chunkDataPool", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
        ClientChunkDataPool pool = (ClientChunkDataPool)poolField?.GetValue(Client.WorldMap)!
            ?? new ClientChunkDataPool(32, Client);

        ClientChunk clientChunk = ClientChunk.CreateNew(pool);

        // Mark loaded from server so ChunkTesselatorManager does not requeue indefinitely
        FieldInfo? loadedField = typeof(ClientChunk).GetField("loadedFromServer", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
        loadedField?.SetValue(clientChunk, true);

        ushort sun = (ushort)Math.Clamp(fixture.DefaultSunlight, (byte)0, (byte)31);
        clientChunk.Lighting.FillWithSunlight(sun);

        bool hasNonAirBlocks = false;

        foreach (var (index3d, blockCode) in fixture.BlockCodes)
        {
            int blockId = ResolveBlockId(blockCode);
            clientChunk.Data[index3d] = blockId;
            if (blockId != 0) hasNonAirBlocks = true;
        }

        foreach (var (index3d, blockId) in fixture.BlockIds)
        {
            clientChunk.Data[index3d] = blockId;
            if (blockId != 0) hasNonAirBlocks = true;
        }

        // Placeholder blocks from BlockList.getNoBlock draw as Empty, which makes
        // ChunkTesselator.TesselateBlock return before emitting any geometry. Register the ids
        // this fixture uses as drawable cubes so the chunk actually meshes into the render pool.
        if (hasNonAirBlocks)
        {
            List<int> usedIds = [.. fixture.BlockCodes.Values.Select(code => ResolveBlockId(code)),
                                 .. fixture.BlockIds.Values];
            FixtureBlockRegistry.EnsureDrawableBlocks(Client, usedIds);
        }

        foreach (var (index3d, sunLevel) in fixture.CustomSunlight)
        {
            clientChunk.Lighting.SetSunlight(index3d, sunLevel);
        }

        foreach (var (index3d, blockLight) in fixture.CustomBlocklight)
        {
            clientChunk.Lighting.SetBlocklight(index3d, blockLight);
        }

        foreach (Entity entity in fixture.Entities)
        {
            clientChunk.AddEntity(entity);
        }

        foreach (var (pos, blockEntity) in fixture.BlockEntities)
        {
            clientChunk.BlockEntities[pos] = blockEntity;
        }

        clientChunk.LightPositions = new HashSet<int>();
        clientChunk.Empty = !hasNonAirBlocks;

        // Insert into ClientWorldMap.chunks dictionary
        FieldInfo? chunksField = typeof(ClientWorldMap).GetField("chunks", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
        FieldInfo? lockField = typeof(ClientWorldMap).GetField("chunksLock", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
        object chunksLock = lockField?.GetValue(Client.WorldMap) ?? new object();
        var chunksDict = (Dictionary<long, ClientChunk>)chunksField?.GetValue(Client.WorldMap)!;

        long key = MapUtil.Index3dL(fixture.Position.X, fixture.Position.Y, fixture.Position.Z, Client.WorldMap.index3dMulX, Client.WorldMap.index3dMulZ);
        lock (chunksLock)
        {
            if (chunksDict.TryGetValue(key, out ClientChunk? existingChunk) && existingChunk != null)
            {
                FieldInfo? rendererField = typeof(ClientMain).GetField("chunkRenderer", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
                if (rendererField?.GetValue(Client) is object renderer)
                {
                    MethodInfo? removeMethod = typeof(ClientChunk).GetMethod("RemoveDataPoolLocations", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
                    removeMethod?.Invoke(existingChunk, new object[] { renderer });
                }
            }
            chunksDict[key] = clientChunk;
        }

        if (triggerTesselation && !clientChunk.Empty)
        {
            FieldInfo? redrawField = typeof(ClientChunk).GetField("enquedForRedraw", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
            redrawField?.SetValue(clientChunk, true);

            FieldInfo? dirtyPriorityField = typeof(ClientMain).GetField("dirtyChunksPriority", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
            FieldInfo? dirtyPriorityLockField = typeof(ClientMain).GetField("dirtyChunksPriorityLock", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
            object lockObj = dirtyPriorityLockField?.GetValue(Client) ?? new object();
            object? queueObj = dirtyPriorityField?.GetValue(Client);

            if (queueObj != null)
            {
                lock (lockObj)
                {
                    MethodInfo? enqueueMethod = queueObj.GetType().GetMethod("Enqueue", new[] { typeof(long) });
                    enqueueMethod?.Invoke(queueObj, new object[] { key });

                    // Edge-dirty adjacent chunks if loaded
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        for (int dy = -1; dy <= 1; dy++)
                        {
                            for (int dz = -1; dz <= 1; dz++)
                            {
                                if (dx == 0 && dy == 0 && dz == 0) continue;
                                long neighborKey = MapUtil.Index3dL(
                                    fixture.Position.X + dx,
                                    fixture.Position.Y + dy,
                                    fixture.Position.Z + dz,
                                    Client.WorldMap.index3dMulX,
                                    Client.WorldMap.index3dMulZ);

                                lock (chunksLock)
                                {
                                    if (chunksDict.TryGetValue(neighborKey, out ClientChunk? neighbor) && neighbor != null && !neighbor.Empty)
                                    {
                                        enqueueMethod?.Invoke(queueObj, new object[] { neighborKey | long.MinValue });
                                    }
                                }
                            }
                        }
                    }
                }
            }
        }

        return clientChunk;
    }

    /// <summary>
    /// Injects multiple chunk fixtures into ClientWorldMap.
    /// </summary>
    public List<ClientChunk> InjectChunks(IEnumerable<ChunkFixture> fixtures, bool triggerTesselation = true)
    {
        ArgumentNullException.ThrowIfNull(fixtures);
        List<ClientChunk> injected = new();
        foreach (ChunkFixture fixture in fixtures)
        {
            injected.Add(InjectChunk(fixture, triggerTesselation));
        }
        return injected;
    }

    private int ResolveBlockId(string blockCode)
    {
        if (string.Equals(blockCode, "air", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(blockCode, "game:air", StringComparison.OrdinalIgnoreCase))
        {
            return 0;
        }

        if (int.TryParse(blockCode, out int numericId))
        {
            return numericId;
        }

        if (Client.BlocksByCode != null && Client.BlocksByCode.TryGetValue(new AssetLocation(blockCode), out Block? block))
        {
            return block.BlockId;
        }

        return 1;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Inspection.ParticleInspector.StopFor(_game);
        Inspection.TessellationCapture.StopFor(_game);

        try
        {
            _random?.ReleaseOnDispose();
            _lang?.Dispose();
            if (_clientThread != null)
            {
                // Engine teardown deletes GL objects and joins engine threads; it runs where the
                // context and the engine's main thread are.
                try
                {
                    _clientThread.Invoke(DisposeCore);
                }
                finally
                {
                    _clientThread.Dispose();
                }
            }
            else
            {
                DisposeCore();
            }
        }
        finally
        {
            try
            {
                // The settings watchers this client added would otherwise run against it when a later
                // client changes a setting.
                if (SettingsWatchersAtBoot != null) ClientSettingsWatchers.RemoveAddedSince(SettingsWatchersAtBoot);
            }
            finally
            {
                try { NativeHeap.Trim(); }
                finally { ReleaseSessionActivity(); }
            }
        }
    }

    private void ReleaseSessionActivity()
    {
        GameSessionActivity.Release(ref _sessionActivityRegistered);
    }

    /// <summary>
    /// The process-wide settings watchers registered before this client booted. The ones it
    /// added are removed when it is disposed.
    /// </summary>
    internal HashSet<object>? SettingsWatchersAtBoot { get; set; }

    private void DisposeCore()
    {
        try
        {
            Input.DisposeOnClientThread();
        }
        catch
        {
            // Input callbacks can call mod code during teardown; always continue client shutdown.
        }

        try
        {
            GL.Disable();
        }
        catch
        {
            // Ignore GL proxy teardown errors
        }

        try
        {
            Memory.Disable();
        }
        catch
        {
            // Ignore memory inspector teardown errors
        }

        try
        {
            Shaders.Disable();
        }
        catch
        {
            // Ignore shader inspector teardown errors
        }

        try
        {
            IndirectDraw.Disable();
        }
        catch
        {
            // Ignore indirect draw inspector teardown errors
        }

        try
        {
            ManagedLeaks.Dispose();
        }
        catch
        {
            // Ignore managed leak tracker teardown errors
        }

        try
        {
            StopClientThreads();
        }
        catch
        {
            // Ignore thread shutdown errors
        }

        try
        {
            // A session that left its world has already disposed the game.
            if (!Client.disposed) Client.Dispose();
        }
        catch
        {
            // Ignore client shutdown errors
        }

        try
        {
            if (Platform.Logger is IDisposable disposableLogger)
            {
                disposableLogger.Dispose();
            }
        }
        catch
        {
            // Ignore logger disposal errors
        }

        try
        {
            Window.Dispose();
            if (IsEngineMode) GlMemoryTracker.Stop();
        }
        catch
        {
            // Ignore teardown errors during test shutdown
        }

        try
        {
            lock (ScreenManager.MainThreadTasks)
            {
                ScreenManager.MainThreadTasks.Clear();
            }
        }
        catch
        {
            // Ignore queue clearing errors
        }

        if (_sessionCredentialsSet)
        {
            // Settings are process-wide and saved to disk: the session key must not outlive the client.
            ClientSettings.Sessionkey = "";
            ClientSettings.SessionSignature = "";
            ClientSettings.MpToken = null;
        }

        if (!_retainDataPath && !string.IsNullOrEmpty(_tempDataPath) && Directory.Exists(_tempDataPath))
        {
            try
            {
                Directory.Delete(_tempDataPath, recursive: true);
            }
            catch
            {
                // Best effort temporary cleanup
            }
        }
    }

    /// <summary>
    /// Stops the game's background threads (tessellation, relighting, network processing and the
    /// rest) and waits for them to exit.
    /// </summary>
    /// <remarks>
    /// <see cref="ClientMain.Dispose"/> does not stop them: the game relies on its session teardown
    /// to do it. Left running, each one keeps its client, with its world and assets, in memory for
    /// the rest of the test run.
    /// </remarks>
    private void StopClientThreads() => StopClientThreads(Client);

    /// <summary>
    /// Stops a game's worker threads and waits for them. A game that destroyed its session has
    /// already cancelled and disposed their token, so only the flag and the join remain.
    /// </summary>
    /// <exception cref="InvalidOperationException">A thread was still running after the wait.</exception>
    internal static void StopClientThreads(ClientMain game)
    {
        game.threadsShouldExit = true;

        FieldInfo? ctsField = typeof(ClientMain).GetField("_clientThreadsCts", BindingFlags.Instance | BindingFlags.NonPublic);
        try
        {
            (ctsField?.GetValue(game) as CancellationTokenSource)?.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // Cancelled and disposed when the game destroyed its session.
        }

        FieldInfo? threadsField = typeof(ClientMain).GetField("clientThreads", BindingFlags.Instance | BindingFlags.NonPublic);
        if (threadsField?.GetValue(game) is List<Thread> threads)
        {
            List<string> running = [];
            foreach (Thread thread in threads)
            {
                if (!thread.Join(TimeSpan.FromSeconds(5))) running.Add(thread.Name ?? "unnamed");
            }

            if (running.Count > 0)
            {
                throw new InvalidOperationException($"The game's threads did not stop: {string.Join(", ", running)}.");
            }
        }
    }
}

/// <summary>
/// Provides query access to client world map state.
/// </summary>
public sealed class ClientWorldMapAccessor
{
    private readonly HeadlessClient _client;

    internal ClientWorldMapAccessor(HeadlessClient client) => _client = client;

    /// <summary>
    /// Gets the number of loaded chunks on the client.
    /// </summary>
    public int LoadedChunks => _client.RunOnClientThread(() =>
    {
        if (_client.Client?.WorldMap is { } map && Chunks(map) is { } chunks)
        {
            return chunks.Count;
        }
        return 0;
    });

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "chunks")]
    private static extern ref Dictionary<long, ClientChunk>? Chunks(ClientWorldMap map);
}
