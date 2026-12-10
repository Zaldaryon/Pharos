using System.Diagnostics;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.Server;
using Zaldaryon.Pharos.Bootstrap;
using Zaldaryon.Pharos.Core;
using Zaldaryon.Pharos.Metrics;
using Zaldaryon.Pharos.Network;
using Zaldaryon.Pharos.Platform;
using Zaldaryon.Pharos.Player;
using Zaldaryon.Pharos.Reporting;
using Zaldaryon.Pharos.Scenarios;
using Zaldaryon.Pharos.Server;
using Zaldaryon.Pharos.Timing;
using Zaldaryon.Pharos.XUnit.Execution;

namespace Zaldaryon.Pharos.XUnit;

/// <summary>
/// Abstract base class for client-server scenario tests.
/// Provides cooperative lifecycle management for a headless client and embedded server.
/// </summary>
/// <remarks>
/// <para>
/// Test classes inheriting from this should be marked with <see cref="ClientServerScenarioAttribute"/>
/// and use <see cref="IScenarioLifecycle"/> for setup and teardown.
/// </para>
/// <para>
/// The lifecycle sequence:
/// <list type="number">
/// <item>Server boots in a sandbox with loopback networking</item>
/// <item>Headless client initializes and connects over loopback</item>
/// <item>Session waits for player to join (configurable)</item>
/// <item>Test executes with full client-server synchronization</item>
/// <item>Clean teardown: client disconnects, server stops, sandbox cleaned</item>
/// </list>
/// </para>
/// <para>
/// Under <see cref="WorldIsolation.Rollback"/>, the default, the server, the client and its
/// connection stay up between the tests of a class. After each test the world is put back in
/// place as it was when the client joined (see <see cref="WorldSnapshot"/>), the client is sent the
/// restored chunks, its controls are released, its dialogs closed and its recorders cleared. A
/// test that disconnects the client, or a rollback that fails, leaves the next test a freshly
/// booted pair. <see cref="WorldIsolation.Restart"/> boots a new pair for every test.
/// </para>
/// <para>
/// Uses separate platform lock acquisition sequences to prevent deadlocks when both
/// client and server compete for shared resources.
/// </para>
/// </remarks>
public abstract class ClientServerScenarioBase : IScenarioLifecycle, IAsyncDisposable
{
    private readonly ScenarioRun _run = new();
    // Set when InitializeAsync starts. NUnit and TUnit build their own instance of a scenario class,
    // which the scenario engine never starts, and dispose it after the test: that instance has no
    // host, pooled or otherwise, and nothing to tear down.
    private bool _started;
    private ScenarioMetricsSession? _metrics;
    private ServerSandbox? _sandbox;
    private EmbeddedServerHost? _serverHost;
    private HeadlessClient? _client;
    private ClientServerLoopbackSession? _session;
    private ScenarioContext? _environmentContext;
    private Variants.ResolvedVariant? _activeVariant;

    /// <summary>The active scenario context, providing cleanup hooks and <see cref="ScenarioContext.CompareAsync(Func{Task}, Func{Task}, int, Variants.VariantCompareOptions?, CancellationToken)"/>.</summary>
    protected ScenarioContext Scenario => _environmentContext
        ?? throw new InvalidOperationException("Scenario context is available once the scenario body begins.");
    private IDisposable? _classSettings;
    private bool _disposed;
    private IDisposable? _gate;
    private string? _clientModsDirectory;
    private WorldSnapshot? _baseline;
    private IDisposable? _baselineTracking;
    private ListenerWatermark? _serverListeners;
    private ListenerWatermark? _clientListeners;
    private RollbackParticipantCheckpoint? _serverParticipants;
    private RollbackParticipantCheckpoint? _clientParticipants;
    private bool _setupFailed;
    private DataFileSet _files = DataFileSet.Empty;
    private DataFileBaseline? _serverFiles;
    private DataFileBaseline? _clientFiles;
    private LandClaimDriver.LandClaimBaseline? _landClaims;
    private ScenarioConfiguration _configuration = ScenarioConfiguration.Empty;
    private ServerWorldOptions? _bootWorld;
    private ClientServerPoolKey? _poolKey;
    private readonly List<ServerTestPlayer> _testPlayers = [];
    private ServerTestPlayer? _serverPlayer;

    /// <summary>The active mod sandbox and its recorded events for this scenario attempt.</summary>
    protected Sandbox Sandbox => ScenarioTestInfo.Current?.Sandbox
        ?? throw new InvalidOperationException("Sandbox is not available outside a running scenario.");

    /// <summary>
    /// Gets the headless client instance.
    /// </summary>
    /// <exception cref="InvalidOperationException">The client is accessed before scenario initialization.</exception>
    protected HeadlessClient Client => _client
        ?? throw new InvalidOperationException("Client is not initialized. It is available after scenario boot.");

    /// <summary>
    /// Gets the embedded server host managing the test server instance.
    /// </summary>
    /// <exception cref="InvalidOperationException">The server is accessed before scenario initialization.</exception>
    protected EmbeddedServerHost Server => _serverHost
        ?? throw new InvalidOperationException("Server is not initialized. It is available after scenario boot.");

    /// <summary>
    /// Gets the embedded server host managing the test server instance.
    /// </summary>
    [Obsolete("Use Server instead. Removed in Pharos 1.0.", DiagnosticId = "PHAROSOBS054", UrlFormat = "https://zaldaryon.github.io/Pharos/deprecations#{0}")]
    protected EmbeddedServerHost ServerHost => Server;

    /// <summary>
    /// Gets the embedded server host managing the test server instance.
    /// </summary>
    protected EmbeddedServerHost Host => Server;

    /// <summary>
    /// Gets the loopback session coordinating client and server.
    /// </summary>
    /// <exception cref="InvalidOperationException">The session is accessed before scenario initialization.</exception>
    protected ClientServerLoopbackSession Session => _session
        ?? throw new InvalidOperationException("Session is not initialized. It is available after scenario boot.");

    /// <summary>
    /// Gets the client's test player interface.
    /// </summary>
    /// <exception cref="InvalidOperationException">The player is accessed before the client is connected.</exception>
    protected IClientTestPlayer Player => Client.TestPlayer;

    /// <summary>
    /// Frame controller for deterministic frame stepping on the client.
    /// </summary>
    protected DeterministicFrameController FrameController => Client.FrameController;

    /// <summary>
    /// Gets the server-side API for game interactions.
    /// </summary>
    /// <exception cref="InvalidOperationException">The server API is accessed before scenario initialization.</exception>
    protected ICoreServerAPI Api => (ICoreServerAPI)Server.Server.Api;

    /// <summary>Starts another engine-mode renderer in a child process and joins this scenario's TCP server.</summary>
    protected Task<RemoteClient> JoinRemoteClientAsync(string playerName) =>
        JoinRemoteClientAsync(ClientAuth.Offline(playerName), new RemoteClientOptions(), CancellationToken.None);

    /// <summary>Starts another engine-mode renderer with explicit remote-client options.</summary>
    protected Task<RemoteClient> JoinRemoteClientAsync(string playerName, RemoteClientOptions options) =>
        JoinRemoteClientAsync(ClientAuth.Offline(playerName), options, CancellationToken.None);

    /// <summary>Starts another engine-mode renderer with options and cancellation.</summary>
    protected Task<RemoteClient> JoinRemoteClientAsync(string playerName, RemoteClientOptions? options, CancellationToken ct) =>
        JoinRemoteClientAsync(ClientAuth.Offline(playerName), options, ct);

    /// <summary>Starts another engine-mode renderer with the supplied identity and scenario client mods/files.</summary>
    protected Task<RemoteClient> JoinRemoteClientAsync(ClientAuth auth) =>
        JoinRemoteClientAsync(auth, new RemoteClientOptions(), CancellationToken.None);

    /// <summary>Starts another engine-mode renderer with explicit remote-client options.</summary>
    protected Task<RemoteClient> JoinRemoteClientAsync(ClientAuth auth, RemoteClientOptions options) =>
        JoinRemoteClientAsync(auth, options, CancellationToken.None);

    /// <summary>Starts another engine-mode renderer with the supplied identity and scenario client mods/files.</summary>
    protected Task<RemoteClient> JoinRemoteClientAsync(
        ClientAuth auth,
        RemoteClientOptions? options,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(auth);
        string modDirectory = _clientModsDirectory
            ?? throw new InvalidOperationException("The scenario has not initialized its client mods yet.");
        HeadlessClientOptions requested = options?.Client ?? ClientOptions;
        if (options?.Client.DataPath is { Length: > 0 } && _files.HasFilesFor(EnumAppSide.Client))
        {
            throw new ArgumentException("Scenario client files require an isolated remote data folder; leave RemoteClientOptions.Client.DataPath unset.", nameof(options));
        }

        HeadlessClientOptions client = new()
        {
            Width = requested.Width,
            Height = requested.Height,
            GameInstallPath = requested.GameInstallPath ?? ClientOptions.GameInstallPath,
            DataPath = options == null ? null : requested.DataPath,
            AssetsPath = requested.AssetsPath ?? ClientOptions.AssetsPath,
            DisableAudio = requested.DisableAudio,
            UseNullAudioDevice = requested.UseNullAudioDevice,
            ConfigureMesaEnvironment = requested.ConfigureMesaEnvironment,
            ForceSoftwareRendering = requested.ForceSoftwareRendering,
            MesaGlVersionOverride = requested.MesaGlVersionOverride,
            MesaGlslVersionOverride = requested.MesaGlslVersionOverride,
            LinuxDisplay = requested.LinuxDisplay,
            BootMode = ClientBootMode.Engine,
            CompleteCharacterSelection = requested.CompleteCharacterSelection,
            CharacterClass = requested.CharacterClass,
            ModPaths = [.. requested.ModPaths, modDirectory],
            LoadBridge = requested.LoadBridge,
        };

        RemoteClientOptions remoteOptions = (options ?? new RemoteClientOptions()) with
        {
            Client = client,
            Settings = options?.Settings ?? ScenarioAttributes.ClientSettings(GetType()),
            PrepareDataPath = _files.HasFilesFor(EnumAppSide.Client)
                ? path => _files.WriteTo(path, EnumAppSide.Client)
                : null,
        };
        return RemoteClient.JoinAsync(Server, auth, remoteOptions, ct);
    }

    /// <summary>Sets a block at the specified position by block code.</summary>
    protected void SetBlock(BlockPos pos, string blockCode) => Server.SetBlock(pos, blockCode);

    /// <summary>Sets a block at the specified position by numeric ID.</summary>
    protected void SetBlock(BlockPos pos, int blockId) => Server.SetBlock(pos, blockId);

    /// <summary>Gets the block at the specified position.</summary>
    protected Block GetBlock(BlockPos pos) => Server.GetBlock(pos);

    /// <summary>Gets the block entity at the specified position, or null if none exists.</summary>
    protected BlockEntity? GetBlockEntity(BlockPos pos) => Server.GetBlockEntity(pos);

    /// <summary>Gets the block entity of type <typeparamref name="T"/> at the specified position.</summary>
    protected T? GetBlockEntity<T>(BlockPos pos) where T : BlockEntity => Server.GetBlockEntity<T>(pos);

    /// <summary>Spawns an entity at the specified position.</summary>
    protected Entity SpawnEntity(string entityCode, BlockPos pos) => Server.SpawnEntity(entityCode, pos);

    /// <summary>Spawns an entity at the specified position.</summary>
    protected Entity SpawnEntity(string entityCode, Vec3d pos) => Server.SpawnEntity(entityCode, pos);

    /// <summary>
    /// Executes a console command on the server.
    /// </summary>
    public Task<CommandResult> ExecuteCommandAsync(string command) => ExecuteCommandCore(command, caller: null);

    /// <summary>
    /// Executes a console command on the server.
    /// </summary>
    [Obsolete("Use ExecuteCommandAsync instead. Removed in Pharos 1.0.", DiagnosticId = "PHAROSOBS055", UrlFormat = "https://zaldaryon.github.io/Pharos/deprecations#{0}")]
    public Task<CommandResult> ExecuteCommand(string command) => ExecuteCommandAsync(command);

    /// <summary>
    /// Executes a command as if issued by the specified test player.
    /// </summary>
    public Task<CommandResult> ExecuteCommandAsPlayerAsync(IServerTestPlayer player, string command)
    {
        ArgumentNullException.ThrowIfNull(player);
        if (player.Player is null)
        {
            throw new InvalidOperationException("Player is not connected to the server.");
        }

        Caller caller = new()
        {
            Type = EnumCallerType.Player,
            Player = player.Player
        };

        return ExecuteCommandCore(command, caller);
    }

    /// <summary>
    /// Executes a command as if issued by the specified test player.
    /// </summary>
    [Obsolete("Use ExecuteCommandAsPlayerAsync instead. Removed in Pharos 1.0.", DiagnosticId = "PHAROSOBS056", UrlFormat = "https://zaldaryon.github.io/Pharos/deprecations#{0}")]
    public Task<CommandResult> ExecuteCommandAsPlayer(IServerTestPlayer player, string command) => ExecuteCommandAsPlayerAsync(player, command);

    /// <summary>
    /// Executes a command and asserts that it succeeds.
    /// </summary>
    public async Task ExecuteSuccessAsync(string command)
    {
        CommandResult result = await ExecuteCommandAsync(command).ConfigureAwait(false);
        if (!result.Ok)
        {
            throw new CommandExecutionException(
                $"Command '{command}' failed with status {result.Status}: {result.StatusMessage ?? "(no message)"}",
                result);
        }
    }

    /// <summary>
    /// Executes a command and asserts that it succeeds.
    /// </summary>
    [Obsolete("Use ExecuteSuccessAsync instead. Removed in Pharos 1.0.", DiagnosticId = "PHAROSOBS057", UrlFormat = "https://zaldaryon.github.io/Pharos/deprecations#{0}")]
    public Task ExecuteSuccess(string command) => ExecuteSuccessAsync(command);

    /// <summary>
    /// Executes a command as a player and asserts that it succeeds.
    /// </summary>
    public async Task ExecuteSuccessAsPlayerAsync(IServerTestPlayer player, string command)
    {
        CommandResult result = await ExecuteCommandAsPlayerAsync(player, command).ConfigureAwait(false);
        if (!result.Ok)
        {
            throw new CommandExecutionException(
                $"Command '{command}' as player '{player.PlayerUID}' failed with status {result.Status}: {result.StatusMessage ?? "(no message)"}",
                result);
        }
    }

    /// <summary>
    /// Executes a command as a player and asserts that it succeeds.
    /// </summary>
    [Obsolete("Use ExecuteSuccessAsPlayerAsync instead. Removed in Pharos 1.0.", DiagnosticId = "PHAROSOBS058", UrlFormat = "https://zaldaryon.github.io/Pharos/deprecations#{0}")]
    public Task ExecuteSuccessAsPlayer(IServerTestPlayer player, string command) => ExecuteSuccessAsPlayerAsync(player, command);

    private Task<CommandResult> ExecuteCommandCore(string command, Caller? caller) =>
        Server.Commands.ExecuteAsync(command, caller ?? ServerScenarioBase.ConsoleCaller());

    /// <summary>Polls an assertion once per deterministic client and server frame.</summary>
    protected Task SucceedWhenAsync(Action assertion, int maxFrames = 600, CancellationToken ct = default, int? maxTicks = null)
    {
        if (_session is null) throw new InvalidOperationException("Session is not initialized. Call InitializeAsync first.");
        return ScenarioTickWait.SucceedWhenAsync(assertion, maxTicks ?? maxFrames, (count, token) =>
        {
            token.ThrowIfCancellationRequested();
            _session.StepFrames(count);
            return Task.CompletedTask;
        }, ct);
    }

    /// <summary>Creates a sequence that advances the client and server by deterministic frames.</summary>
    protected ScenarioSequence Sequence()
    {
        if (_session is null) throw new InvalidOperationException("Session is not initialized. Call InitializeAsync first.");
        return new ScenarioSequence((count, token) =>
        {
            token.ThrowIfCancellationRequested();
            _session.StepFrames(count);
            return Task.CompletedTask;
        });
    }

    /// <summary>
    /// Saves the world, stops the server and boots it again on its save, and joins the client to the new server. The save's
    /// errors are reported once the new server is up. See <see cref="RestartServerAsync"/>.
    /// </summary>
    /// <param name="ct">Cancellation token.</param>
    /// <exception cref="InvalidOperationException">The session is not running.</exception>
    protected async Task ReloadWorldAsync(CancellationToken ct = default)
    {
        EmbeddedServerHost old = _serverHost ?? throw new InvalidOperationException("The server is not running, so its world cannot be reloaded.");
        await RestartServerAsync(RestartMode.Graceful, ct).ConfigureAwait(false);

        // The save's errors are logged while the old server stops, so they are checked once it has.
        LoggedErrorGate.ThrowIfAny(LoggedErrorGate.Collect(FailOnLoggedErrors, AllowedLoggedErrors, old.Logs));
    }

    /// <summary>
    /// Restarts the server the client is joined to, on its save, and joins the client to the new server as the same player. The new server
    /// becomes <see cref="ServerHost"/>, and the scenario disposes it at the end.
    /// </summary>
    /// <param name="mode">How the server stops. A crash loses the changes that were not saved.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <exception cref="InvalidOperationException">The session is not running.</exception>
    protected async Task RestartServerAsync(RestartMode mode = RestartMode.Graceful, CancellationToken ct = default)
    {
        ClientServerLoopbackSession session = _session ?? throw new InvalidOperationException("The session is not running.");
        await session.RestartServerAsync(mode, ct: ct).ConfigureAwait(false);
        _serverHost = session.NativeServer;
    }


    /// <summary>
    /// Gets whether the client has connected to the server.
    /// </summary>
    protected bool IsConnected => _session?.IsConnected ?? false;

    /// <summary>
    /// Gets the world isolation mode used for tests in this class. Defaults to the
    /// <see cref="ServerWorldAttribute.Isolation"/> of the class, or <see cref="Isolation.Rollback"/>.
    /// </summary>
    protected virtual Isolation Isolation =>
        ScenarioAttributes.ServerWorld(GetType())?.Isolation ?? Isolation.Rollback;

    /// <summary>Legacy world isolation mode.</summary>
    [Obsolete("Use Isolation instead. Removed in Pharos 1.0.", DiagnosticId = "PHAROSOBS059", UrlFormat = "https://zaldaryon.github.io/Pharos/deprecations#{0}")]
    protected virtual WorldIsolation WorldIsolation => (WorldIsolation)(int)Isolation;

    private Isolation EffectiveIsolation =>
        (WorldIsolation)(int)Isolation != WorldIsolation.Rollback && WorldIsolation != WorldIsolation.Rollback
            ? (Isolation)(int)WorldIsolation
            : Isolation;

    /// <summary>
    /// Whether a test whose world cannot be rolled back fails, under <see cref="Isolation.Rollback"/>.
    /// Defaults to <see cref="ServerWorldAttribute.StrictIsolation"/>.
    /// </summary>
    protected virtual bool StrictIsolation => ScenarioAttributes.ServerWorld(GetType())?.StrictIsolation ?? false;

    /// <summary>
    /// How this test's server and client were made ready: booted, or kept from the previous test
    /// with its world rolled back, with what it cost and why they were booted again when a
    /// rollback was expected. Null until <see cref="InitializeAsync"/> completes.
    /// </summary>
    protected IsolationReport? IsolationReport { get; private set; }

    /// <summary>
    /// Called once the world has been captured for rollbacks, after
    /// <see cref="RollbackEvents.Captured"/> has fired on the server and on the client.
    /// </summary>
    protected virtual void OnRollbackCaptured()
    {
    }

    /// <summary>
    /// Called once the world has been rolled back after this test and the client has it again,
    /// after <see cref="RollbackEvents.Restored"/> has fired on the server and on the client, so
    /// the class can reload state of its own before the next test. What it throws fails the
    /// rollback.
    /// </summary>
    protected virtual void OnRollbackRestored()
    {
    }

    /// <summary>
    /// Whether a tick listener, delayed callback or event-bus listener added during a test, on the
    /// server or the client, is the test's own, and so removed by a rollback. By default, a handler
    /// compiled into this class's assembly or a base class's, other than Pharos's.
    /// </summary>
    protected virtual bool IsTestListener(Delegate handler) => ListenerWatermark.DeclaredIn(handler, IsolationLog.TestAssemblies(GetType()));

    /// <summary>
    /// Whether a rollback puts back the mod data stored under <paramref name="key"/>: in the save
    /// game (<c>SaveGame.StoreData</c>), in a map region, or in the joined player's data
    /// (<c>IServerPlayer.SetModdata</c>). A refused key keeps its value from test to test. By
    /// default, every key. Runs on the server's game thread; what it throws fails the rollback.
    /// </summary>
    protected virtual bool RestoreModData(string key) => true;

    /// <summary>
    /// Whether a rollback puts back the top-level <paramref name="key"/> of the joined player's
    /// entity <c>WatchedAttributes</c> or <c>Attributes</c>, such as <c>health</c>, <c>hunger</c>,
    /// <c>stats</c> or a mod's own key. A refused key keeps its value from test to test. By default,
    /// every key. Runs on the server's game thread; what it throws fails the rollback.
    /// </summary>
    protected virtual bool RestorePlayerAttribute(string key) => true;

    /// <summary>
    /// Gets the world configuration options for this scenario. Defaults to the class-level
    /// <see cref="ServerWorldAttribute"/> when there is one, and to the
    /// <see cref="ServerWorldOptions"/> defaults otherwise. Override to customize world settings
    /// like seed, play style, or world type.
    /// </summary>
    protected virtual ServerWorldOptions WorldOptions =>
        ScenarioAttributes.ServerWorld(GetType()) != null ? ScenarioAttributes.WorldOptions(GetType()) : new();

    /// <summary>
    /// Gets the client configuration options for this scenario. An engine-mode client by default,
    /// which is the only kind that can join the server.
    /// Override to customize headless client settings.
    /// </summary>
    protected virtual HeadlessClientOptions ClientOptions => new() { BootMode = ClientBootMode.Engine };

    /// <summary>
    /// Gets the timeout for waiting for the player to join. Default is 60 seconds, scaled by
    /// <c>PHAROS_TIMEOUT_SCALE</c>: a client composing its texture atlases in software on a busy
    /// runner can take most of a minute.
    /// </summary>
    protected virtual TimeSpan PlayerJoinTimeout => TimeSpan.FromSeconds(60 * ScenarioTimeouts.Scale);

    /// <summary>
    /// Gets whether to wait for the player to fully join during initialization.
    /// Default is true. Override to false for tests that need to control the join sequence.
    /// </summary>
    protected virtual bool WaitForPlayerJoinOnInit => true;

    /// <summary>
    /// Gets the player name used for the loopback connection.
    /// Default is "PharosTest".
    /// </summary>
    protected virtual string PlayerName => "PharosTest";

    /// <summary>
    /// Gets how long a test waits for another scenario to release the host before it fails.
    /// </summary>
    protected virtual TimeSpan HostWaitTimeout => (Debugger.IsAttached || string.Equals(Environment.GetEnvironmentVariable("PHAROS_DEBUG"), "1", StringComparison.Ordinal)) ? Timeout.InfiniteTimeSpan : TimeSpan.FromMinutes(10);

    /// <summary>
    /// Whether the test fails when the client or the server logged an error during it that
    /// <see cref="AllowedLoggedErrors"/> does not allow. Off by default. The errors are taken when
    /// the test body ends, so what the game logs while it shuts down does not count.
    /// </summary>
    protected virtual bool FailOnLoggedErrors => false;

    /// <summary>
    /// Fragments of logged errors that <see cref="FailOnLoggedErrors"/> lets pass, compared
    /// without regard to case.
    /// </summary>
    protected virtual IEnumerable<string> AllowedLoggedErrors => [];

    /// <summary>
    /// Mods staged into the server. When no explicit <see cref="ClientModsAttribute"/> is
    /// declared, these are also staged into the client for backwards compatibility.
    /// </summary>
    protected virtual IReadOnlyList<string> ServerModPaths => ScenarioAttributes.ServerMods(GetType());

    /// <summary>
    /// Client-specific mods. Defaults to <see cref="ClientModsAttribute"/> when declared, or to
    /// legacy <see cref="PharosModsAttribute"/> paths when no explicit client set is declared.
    /// </summary>
    protected virtual IReadOnlyList<string> ClientModPaths => ScenarioAttributes.ClientMods(GetType());

    /// <summary>
    /// Whether a fresh boot fails on boot diagnostics <see cref="BootAllowances"/> does not allow.
    /// Defaults to <see cref="StrictBootAttribute"/> on the class, its base classes or its assembly.
    /// See <c>docs/boot-diagnostics.md</c>.
    /// </summary>
    protected virtual bool StrictBoot => BootCheck.IsStrict(GetType());

    /// <summary>
    /// The boot diagnostics the class allows. Defaults to every <see cref="AllowBootDiagnosticAttribute"/>
    /// on the class, its base classes and its assembly.
    /// </summary>
    protected virtual IEnumerable<AllowBootDiagnosticAttribute> BootAllowances => BootCheck.Allowances(GetType());

    /// <summary>
    /// What the test saves when it fails or times out; see <see cref="Reporting.FailureArtifacts"/>
    /// and <c>docs/failure-artifacts.md</c>.
    /// </summary>
    protected virtual FailureArtifacts Artifacts => FailureArtifacts.Default;

    /// <summary>
    /// Called when the test fails, while the client and the server are still up, to add files of
    /// the test's own to <paramref name="directory"/>, the folder of its failure artifacts.
    /// </summary>
    protected virtual void OnFailure(string directory)
    {
    }

    /// <summary>
    /// Initializes the client-server scenario: boots server, connects client, waits for player join.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The initialization sequence prevents platform lock deadlocks by:
    /// <list type="bullet">
    /// <item>Booting the server first with its own sandbox</item>
    /// <item>Initializing the client separately</item>
    /// <item>Connecting via loopback after both are ready</item>
    /// </list>
    /// </para>
    /// </remarks>
    public virtual async Task InitializeAsync()
    {
        _started = true;
        BootCheck.ThrowIfFailedBefore(GetType(), BootAllowances);
        _gate = await ScenarioHostPool.EnterAsync(HostWaitTimeout).ConfigureAwait(false);

        try
        {
            bool rollback = EffectiveIsolation == Isolation.Rollback && WaitForPlayerJoinOnInit;
            _activeVariant = Variants.VariantResolver.ResolveActive(ScenarioTestInfo.Current);
            _configuration = ScenarioAttributes.Configuration(GetType());
            _bootWorld = _configuration.ApplyWorldValues(WorldPresetCache.Resolve(WorldOptions));
            _files = ScenarioAttributes.DataFiles(GetType(), _configuration, EnumAppSide.Server, EnumAppSide.Client);
            ScenarioAttributes.RecordConfiguration(_configuration, _bootWorld, _files);
            _poolKey = rollback ? PoolKey(_bootWorld) : null;

            if (_poolKey != null && ScenarioHostPool.Take<PooledClientServer>(GetType(), _poolKey) is { } pooled)
            {
                Adopt(pooled);
                AddSandboxAllowedRoots();
                _client?.Window.RestoreBootSize();
                ApplyClassSettings();
                IsolationReport = IsolationLog.Prepared(GetType(), reused: true, recycled: false, TimeSpan.Zero);
                return;
            }

            ScenarioHostPool.Clear();
            long bootStart = System.Diagnostics.Stopwatch.GetTimestamp();
            using (IDisposable modSystemScope = _activeVariant != null
                ? Variants.ModSystemVariantHooks.Activate(_activeVariant.BootContext.DisabledModSystems)
                : Variants.ModSystemVariantHooks.Activate([]))
            {
                await StartAsync().ConfigureAwait(false);
            }
            AddSandboxAllowedRoots();

            // Checked before the pair is snapshotted or pooled: a pair that fails it is torn down.
            if (BootCheck.Enforce(GetType(), StrictBoot, BootAllowances, _serverHost!.BootDiagnostics, _client!.BootDiagnostics))
            {
                _serverHost.Logs.Clear();
                _client.Logs.Clear();
            }

            if (_poolKey != null)
            {
                _baseline = _serverHost!.TakeSnapshot();
                _baselineTracking = _serverHost.RunOnGameThread(() => _baseline.TrackChunksLoadedLater(_serverHost));

                string? test = ScenarioTestInfo.Current?.DisplayName;
                RollbackParticipants.Push(_serverHost, RollbackEvents.Captured, test, chunks: null);
                RollbackParticipants.Push(_client!, RollbackEvents.Captured, test, chunks: null);
                OnRollbackCaptured();

                // After the hook: what the class sets up there lives as long as the pair.
                _serverListeners = RollbackParticipants.Capture(_serverHost);
                _clientListeners = RollbackParticipants.Capture(_client!);
                _serverParticipants = _serverHost.RunOnGameThread(() => RollbackStateParticipants.Capture((ICoreAPI)_serverHost.Server.Api));
                _clientParticipants = _client!.RunOnClientThread(() => RollbackStateParticipants.Capture(_client.Client.api));
                _serverFiles = _serverHost.RunOnGameThread(() => DataFileBaseline.Capture(_sandbox!.RootPath, _files, EnumAppSide.Server, includeModConfig: true, includeServerConfig: true));
                _clientFiles = _client!.RunOnClientThread(() => DataFileBaseline.Capture(_client.DataPath!, _files, EnumAppSide.Client, includeModConfig: true));
                _landClaims = _serverHost.LandClaims.Capture();
            }

            IsolationReport = IsolationLog.Prepared(GetType(), reused: false, recycled: false, System.Diagnostics.Stopwatch.GetElapsedTime(bootStart));
        }
        catch (Exception ex)
        {
            // Saved before the teardown below takes the client and the server down.
            Exception failure = ScenarioRun.SetupFailed(ex, (error, test) => Describe(test, error, timedOut: false));

            // xUnit does not always reach DisposeAsync after a failed InitializeAsync, and the
            // gate must be released either way or every later scenario waits for it. Nothing it
            // throws may replace the setup's own failure.
            _run.SetupFailing();
            _setupFailed = true;
            try
            {
                await DisposeAsync().ConfigureAwait(false);
            }
            catch (Exception teardown)
            {
                ServerMain.Logger?.Warning("Pharos could not tear down a scenario that failed to start: {0}", teardown);
            }

            if (ReferenceEquals(failure, ex)) throw;
            throw failure;
        }
    }

    /// <summary>
    /// The server's and the client's boot diagnostics judged against the class's
    /// <see cref="AllowBootDiagnosticAttribute"/>s, whether or not the class is
    /// <see cref="StrictBootAttribute"/>. See <c>docs/boot-diagnostics.md</c>.
    /// </summary>
    protected BootDiagnosticsResult UnexpectedBootDiagnostics => BootCheck.Evaluate(BootAllowances, _serverHost?.BootDiagnostics, _client?.BootDiagnostics);

    void IScenarioLifecycle.BeforeBody()
    {
        // Each test sees its own missing translations, in the language the client booted with.
        if (_client is { IsEngineMode: true } langClient)
        {
            langClient.Lang.RestoreBootLanguage();
            langClient.Lang.Reset();
        }

        _run.BodyStarting(_session?.FrameCount, _session?.ServerTickCount);
        if (Artifacts.HasFlag(FailureArtifacts.Packets) && _client is { PacketRecorder.IsRecording: false } client)
        {
            client.PacketRecorder.Start();
        }

        ScenarioRun.SeedRandom(this, _serverHost?.Random, _client?.Random);
        _metrics = ScenarioMetricsSession.Start(
            ScenarioTestInfo.Current ?? throw new InvalidOperationException("Scenario test information is not available."),
            client: _client, server: _serverHost, isolation: IsolationReport);
    }

    void IScenarioLifecycle.ReleaseHostOnSetupFailure()
    {
        _run.SetupFailing();
        _setupFailed = true;
        try
        {
            DisposeAsync().GetAwaiter().GetResult();
        }
        catch (Exception ex)
        {
            ServerMain.Logger?.Warning("Pharos could not tear down a scenario that failed to start: {0}", ex);
        }
    }

    Task IScenarioLifecycle.ApplyEnvironmentsAsync(CancellationToken cancellationToken) =>
        ApplyEnvironmentsInternalAsync(cancellationToken);

    private async Task ApplyEnvironmentsInternalAsync(CancellationToken cancellationToken)
    {
        ScenarioTestInfo test = ScenarioTestInfo.Current ?? throw new InvalidOperationException("Scenario test information is not available.");
        _environmentContext = new ScenarioContext(_serverHost, _client, _session);
        await ScenarioEnvironments.ApplyAsync(test.TestClass, test.Method, _environmentContext, cancellationToken).ConfigureAwait(false);

        if (_activeVariant is { } resolved)
        {
            Variants.VariantContext variantContext = new(resolved.Name, _serverHost, _client, _session, _serverHost?.DataPath, _client?.DataPath);
            await resolved.Variant.ApplyAsync(variantContext, cancellationToken).ConfigureAwait(false);
            _environmentContext.OnCleanup(ct => resolved.Variant.RevertAsync(variantContext, ct));
        }
    }

    Task IScenarioLifecycle.CleanupEnvironmentsAsync(CancellationToken cancellationToken) => CleanupEnvironmentsAsync(cancellationToken);

    private async Task CleanupEnvironmentsAsync(CancellationToken cancellationToken)
    {
        _metrics?.Complete();
        _metrics = null;

        ScenarioContext? context = _environmentContext;
        if (context != null)
        {
            await context.DisposeAsync(cancellationToken);
            if (ReferenceEquals(_environmentContext, context)) _environmentContext = null;
        }
    }

    /// <summary>
    /// Seeds the server's and the client's random generators, and the process-wide static ones,
    /// with <paramref name="seed"/>, undoing an earlier seeding first. <c>ServerHost.Random.Seed</c>
    /// and <c>Client.Random.Seed</c> seed one side each, with the statics. See <see cref="SeededAttribute"/>.
    /// </summary>
    /// <exception cref="InvalidOperationException">The session is not running.</exception>
    protected void SeedRandom(int seed)
    {
        if (_serverHost == null || _client == null) throw new InvalidOperationException("The session is not running.");
        World.RandomSeeding.SeedScenario(this, seed, $"SeedRandom({seed})", _serverHost.Random, _client.Random);
        World.RandomSeeding.Notes?.AddLine($"SeedRandom({seed}) re-seeded the random generators.");
    }

    void IScenarioLifecycle.CheckLoggedErrors() =>
        LoggedErrorGate.ThrowIfAny(LoggedErrorGate.Collect(FailOnLoggedErrors, AllowedLoggedErrors, _client?.Logs, _serverHost?.Logs));

    void IScenarioLifecycle.BodyTimedOut(bool stillRunning) => _run.BodyTimedOut(stillRunning);

    EmbeddedServerHost? IScenarioLifecycle.FixtureServer => _serverHost;

    /// <summary>
    /// Stamps a WorldEdit schematic into the server's world and steps the session until the client
    /// has it, meshed; see <see cref="ClientServerLoopbackSession.PlaceSchematicAsync"/>.
    /// </summary>
    /// <exception cref="InvalidOperationException">The session is not running.</exception>
    protected Task<World.SchematicPlacement> PlaceSchematicAsync(string path, Vintagestory.API.MathTools.BlockPos origin, World.SchematicOptions? options = null, int maxFrames = 600, CancellationToken ct = default) =>
        (Session ?? throw new InvalidOperationException("The session is not running.")).PlaceSchematicAsync(path, origin, options, maxFrames, ct);

    string? IScenarioLifecycle.CaptureFailure(ScenarioTestInfo test, Exception exception, bool timedOut)
    {
        ScenarioFailure failure = Describe(test, exception, timedOut);
        _metrics?.Complete(timedOut, FailureArtifactWriter.CreateDirectory(failure));
        _metrics = null;
        return FailureArtifactWriter.Write(failure).Summary();
    }

    private ScenarioFailure Describe(ScenarioTestInfo test, Exception exception, bool timedOut) => new()
    {
        DisplayName = test.DisplayName,
        TestClass = test.TestClass,
        MethodName = test.MethodName,
        TimedOut = timedOut,
        Exception = exception,
        Client = _client,
        RemoteClients = test.RemoteClients,
        ClientReachable = !_run.Abandoned,
        Server = _serverHost,
        ServerDataPath = _sandbox?.RootPath,
        Sandbox = _sandbox,
        World = WorldOptions,
        Configuration = test.Configuration,
        Isolation = EffectiveIsolation.ToString(),
        IsolationReport = IsolationReport,
        RandomSeed = _serverHost?.Random.CurrentSeed ?? _client?.Random.CurrentSeed,
        RandomSeedSource = _serverHost?.Random.CurrentSource ?? _client?.Random.CurrentSource,
        Frames = ScenarioRun.Since(_run.FramesAtStart, _session?.FrameCount),
        ServerTicks = ScenarioRun.Since(_run.TicksAtStart, _session?.ServerTickCount),
        Artifacts = Artifacts,
        AddFiles = OnFailure,
    };

    private async Task StartAsync()
    {

        // Create sandbox for isolated server storage
        _sandbox = new ServerSandbox();

        // Preserve the historic server-to-client mirror unless the scenario declares an exact
        // client set. ClientModsAttribute can intentionally leave server mods off the client.
        IReadOnlyList<string> serverMods = ServerModPaths;
        ScenarioAttributes.StageServerMods(GetType(), serverMods, _sandbox.ModsPath);
        _clientModsDirectory = Path.Combine(_sandbox.RootPath, "ClientMods");
        IReadOnlyList<HotReloadModSource> hotReloadMods = ScenarioAttributes.StageServerMods(
            GetType(), StagedClientModPaths, _clientModsDirectory);
        _files.WriteTo(_sandbox.RootPath, EnumAppSide.Server);
        _configuration.WriteServerConfig(_sandbox.RootPath);
        if (_files.HasFilesFor(EnumAppSide.Client) && ClientOptions.DataPath != null)
        {
            throw new NotSupportedException(
                "Client data files need the client's own temporary data folder: they would overwrite files in ClientOptions.DataPath for good. Leave DataPath unset.");
        }

        // Boot embedded server in sandbox
        _serverHost = EmbeddedServerHost.Boot(_sandbox, _bootWorld ?? WorldPresetCache.Resolve(WorldOptions));

        // Initialize headless client (separate platform init)
        HeadlessClientOptions clientOptions = ClientOptions;
        _client = HeadlessClientBootstrap.Boot(new HeadlessClientOptions
        {
            Width = clientOptions.Width,
            Height = clientOptions.Height,
            GameInstallPath = clientOptions.GameInstallPath,
            DataPath = clientOptions.DataPath,
            AssetsPath = clientOptions.AssetsPath,
            DisableAudio = clientOptions.DisableAudio,
            UseNullAudioDevice = clientOptions.UseNullAudioDevice,
            ConfigureMesaEnvironment = clientOptions.ConfigureMesaEnvironment,
            ForceSoftwareRendering = clientOptions.ForceSoftwareRendering,
            MesaGlVersionOverride = clientOptions.MesaGlVersionOverride,
            MesaGlslVersionOverride = clientOptions.MesaGlslVersionOverride,
            LinuxDisplay = clientOptions.LinuxDisplay,
            BootMode = clientOptions.BootMode,
            CompleteCharacterSelection = clientOptions.CompleteCharacterSelection,
            CharacterClass = clientOptions.CharacterClass,
            LoadBridge = clientOptions.LoadBridge,
            ModPaths = [.. clientOptions.ModPaths, _clientModsDirectory],
        });
        _client.ConfigureHotReloadMods(hotReloadMods);

        // The client's mods start when it joins: its files go in before.
        _files.WriteTo(_client.DataPath!, EnumAppSide.Client);

        // Create loopback session connecting client to server
        _session = _client.ConnectLoopback(_serverHost, PlayerName);

        // Optionally wait for player to fully join
        if (WaitForPlayerJoinOnInit)
        {
            bool joined = await _session.WaitForPlayerJoinedAsync(PlayerJoinTimeout).ConfigureAwait(false);
            if (!joined)
            {
                throw new TimeoutException(
                    $"Player did not join within {PlayerJoinTimeout.TotalSeconds} seconds. " +
                    "Override WaitForPlayerJoinOnInit to false for manual join control.");
            }
        }

        ApplyClassSettings();
    }

    private void ApplyClassSettings()
    {
        if (ScenarioAttributes.ClientSettings(GetType()) is { } settings)
        {
            _classSettings = _client!.Settings.Apply(settings);
        }
    }

    private ClientServerPoolKey PoolKey(ServerWorldOptions world)
    {
        HeadlessClientOptions client = ClientOptions;
        return new ClientServerPoolKey(
            world,
            ScenarioAttributes.ServerModsKey(GetType(), ServerModPaths),
            string.Join("|", [.. StagedClientModPaths, .. client.ModPaths]),
            PlayerName,
            client.BootMode,
            client.Width,
            client.Height,
            _files.Key,
            _activeVariant?.PoolKey is { } variantKey ? _configuration.Key + "|" + variantKey : _configuration.Key);
    }

    private IReadOnlyList<string> StagedClientModPaths => ScenarioAttributes.HasExplicitClientMods(GetType())
        ? ClientModPaths
        : ServerModPaths.Concat(ClientModPaths).Distinct(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal).ToArray();

    /// <summary>
    /// The port a <c>{{pharos:port:NAME}}</c> placeholder got in this test's data files, the same
    /// on the server and the client. See <see cref="DataFilesAttribute"/>.
    /// </summary>
    /// <exception cref="ArgumentException">No data file of the test has that placeholder.</exception>
    /// <summary>Port-placeholder names and their assigned ports, for snapshot scrubbing.</summary>
    protected IReadOnlyDictionary<string, int> DataFilePorts => _files.Ports;

    protected int DataFilePort(string name) => _files.Port(name);

    /// <summary>
    /// Tears down the client-server scenario: disconnects client, stops server, cleans sandbox.
    /// </summary>
    public virtual async Task DisposeAsync()
    {
        if (!_started) return;
        if (_disposed) return;
        _disposed = true;
        if (!_run.Abandoned && _client is { IsEngineMode: true } langClient) langClient.Lang.RestoreBootLanguage();


        IReadOnlyList<LogEntry> loggedErrors = _run.PipelineChecksLoggedErrors
            ? []
            : LoggedErrorGate.Collect(FailOnLoggedErrors, AllowedLoggedErrors, _client?.Logs, _serverHost?.Logs);

        if (_run.Abandoned)
        {
            AbandonRunningScenario();
            return;
        }

        Exception? keptFrameFailure = _client?.WriteKeptFrameArtifacts();

        Exception? environmentFailure = null;
        if (_environmentContext is { } environmentContext)
        {
            try
            {
                await environmentContext.DisposeAsync(ScenarioTimeouts.Grace).ConfigureAwait(false);
                if (ReferenceEquals(_environmentContext, environmentContext)) _environmentContext = null;
            }
            catch (Exception ex) { environmentFailure = ex; }
        }
        if (environmentFailure is TimeoutException)
        {
            _run.BodyTimedOut(stillRunning: true);
            AbandonRunningScenario();
            throw new TimeoutException("Scenario environment cleanup did not stop; the client and server were abandoned to avoid reusing them in a dirty state.", environmentFailure);
        }

        Exception? teardownFailure = environmentFailure == null ? keptFrameFailure
            : keptFrameFailure == null ? environmentFailure
            : new AggregateException(environmentFailure, keptFrameFailure);

        // Settings are process-wide: the next scenario's client must not inherit them.
        try
        {
            _classSettings?.Dispose();
        }
        catch
        {
            // Ignore settings restore errors during teardown
        }
        _classSettings = null;

        // A virtual clock the test left in use ends before the world is rolled back.
        try
        {
            _serverHost?.ResetVirtualClock();
        }
        catch
        {
            // Ignore clock teardown errors
        }

        Events.LeftOpenLogs.Close(_serverHost, _client);
        foreach (ServerTestPlayer player in _testPlayers)
        {
            try
            {
                player.Dispose();
            }
            catch
            {
                // Ignore player teardown errors
            }
        }

        _testPlayers.Clear();
        _serverHost?.ReleaseRecipePlayer();

        // The generators go back before anything else: the hosts are pooled or disposed next, and
        // the static ones belong to the whole process.
        string? random = RollbackParticipants.Try("Restoring the random generators", () =>
            World.RandomSeeding.EndScenario(_serverHost is { IsRunning: true } server ? server.Random : null, _client is { IsDisposed: false } client ? client.Random : null));

        string? fallback = _setupFailed ? "the test failed to start"
            : _run.TimedOut ? "the test timed out"
            : _sandbox is { IsRetained: true } || _client is { IsDataPathRetained: true } ? "the sandbox was kept for inspection"
            : ScenarioHostPool.CanReuseAfterEnvironmentCleanup(environmentFailure) ? random : "a test environment cleanup failed";
        bool strict = fallback == null && StrictIsolation;
        IsolationReport? rolledBack = null;
        if (_poolKey != null && fallback == null)
        {
            (rolledBack, fallback) = await TryRollbackAsync().ConfigureAwait(false);
        }

        IsolationLog.Left(GetType(), rolledBack, _poolKey != null ? fallback : null, kept: rolledBack != null);
        IsolationException? isolationFailure = _poolKey != null && fallback != null && strict
            ? new IsolationException($"The world could not be rolled back after this test: {fallback}.")
            : null;

        if (rolledBack != null && !TryRestoreBootWindow())
        {
            rolledBack = null;
        }

        if (rolledBack != null)
        {
            ScenarioHostPool.Return(GetType(), _poolKey!, Detach());
            _gate?.Dispose();
            _gate = null;
            Exception? isolationTeardownFailure = isolationFailure != null && teardownFailure != null
                ? new AggregateException(isolationFailure, teardownFailure)
                : isolationFailure ?? teardownFailure;
            ScenarioFailures.ThrowAll(isolationTeardownFailure, () => LoggedErrorGate.ThrowIfAny(loggedErrors));
            return;
        }

        if (_poolKey != null && fallback != null)
        {
            ServerMain.Logger?.Warning("Pharos could not roll the world back, the next test boots a fresh server and client: {0}", fallback);
        }

        _baselineTracking?.Dispose();
        _baselineTracking = null;

        // Disconnect and dispose session
        try
        {
            _session?.Dispose();
        }
        catch
        {
            // Ignore session dispose errors during teardown
        }
        _session = null;

        // Dispose client
        try
        {
            _client?.Dispose();
        }
        catch
        {
            // Ignore client dispose errors during teardown
        }
        _client = null;

        // Dispose server host
        try
        {
            if (_serverHost is not null)
            {
                await _serverHost.DisposeAsync().ConfigureAwait(false);
            }
        }
        catch
        {
            // Ignore server dispose errors during teardown
        }
        _serverHost = null;

        // Cleanup sandbox
        try
        {
            _sandbox?.Dispose();
        }
        catch
        {
            // Ignore sandbox cleanup errors during teardown
        }
        _sandbox = null;

        ScenarioHostPool.HostDisposed();
        _gate?.Dispose();
        _gate = null;

        Exception? finalFailure = isolationFailure != null && teardownFailure != null
            ? new AggregateException(isolationFailure, teardownFailure)
            : isolationFailure ?? teardownFailure;
        ScenarioFailures.ThrowAll(finalFailure, () => LoggedErrorGate.ThrowIfAny(loggedErrors));
    }

    ValueTask IAsyncDisposable.DisposeAsync() => new(DisposeAsync());

    private void AbandonRunningScenario()
    {
        World.RandomSeeding.Abandon();
        IsolationLog.Left(GetType(), null, "the previous test timed out and was left running");
        // A timed-out body or environment cleanup may still be using these instances.
        _classSettings = null;
        _testPlayers.Clear();
        _session = null;
        _environmentContext = null;
        _client = null;
        _serverHost = null;
        _sandbox = null;
        _gate?.Dispose();
        _gate = null;
    }

    // The next test starts with the window it was booted with. A client that cannot be put back
    // is torn down rather than pooled.
    private bool TryRestoreBootWindow()
    {
        try
        {
            _client?.Window.RestoreBootSize();
            return true;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Puts the world back as it was when the client joined and readies the client for the next
    /// test: removes the listeners the test left, restores the world, waits until the client has
    /// it, and tells mods and the class. Returns what it did, or why the pair cannot be reused.
    /// </summary>
    private async Task<(IsolationReport? Report, string? Failure)> TryRollbackAsync()
    {
        long start = System.Diagnostics.Stopwatch.GetTimestamp();
        EmbeddedServerHost? server = _serverHost;
        HeadlessClient? client = _client;
        ClientServerLoopbackSession? session = _session;
        if (_baseline == null || server == null || client == null || session == null) return (null, "the world was never captured");
        if (!server.IsRunning) return (null, "the server stopped");
        if (client.IsDisposed) return (null, "the client was disposed");
        if (session.Reconnects > 0) return (null, "the client reconnected");
        if (!session.IsConnected || session.IsLinkSevered || client.DisconnectSimulator.IsDisconnected) return (null, "the client was disconnected");

        try
        {
            await server.WaitForBackgroundWorkAsync().ConfigureAwait(false);
            if (!client.IsJoined) return (null, "the client is no longer in the world");
            if (server.RunOnGameThread(() => server.Server.GetClientByPlayername(PlayerName) == null)) return (null, "the player left the server");

            client.Controls.ReleaseAll();
            client.RunOnClientThread(() =>
            {
                foreach (Vintagestory.API.Client.GuiDialog dialog in client.Client.api.Gui.OpenedGuis.ToList())
                {
                    if (dialog.DialogType == Vintagestory.API.Client.EnumDialogType.Dialog) dialog.TryClose();
                }
            });
            client.NetworkDegradation.Reset();
            // Sequence numbers go on growing, so a `since` taken earlier stays valid.
            Network.ModNetworkLog.Of(client.Client)?.Clear();
            client.PacketRecorder.Stop();

            // Taken out before the restore, so the listeners the restore itself sets up for the
            // world's block entities stay.
            int listeners = RollbackParticipants.Remove(server, _serverListeners, IsTestListener)
                + RollbackParticipants.Remove(client, _clientListeners, IsTestListener);

            WorldRestoreResult restored = server.RestoreSnapshot(_baseline, new WorldRestoreFilter(RestoreModData, RestorePlayerAttribute) { VerifyStateHash = StrictIsolation });
            int chunks = restored.ChunksRestored;

            // The client has the world again once the server has sent every restored chunk.
            bool sent = await session.StepUntilAsync(
                () => server.RunOnGameThread(() => server.Server.Clients.Values.All(c => c.forceSendChunks.Count == 0 && c.forceSendMapChunks.Count == 0)),
                maxFrames: 600).ConfigureAwait(false);
            await session.StepFramesAsync(10).ConfigureAwait(false);

            // The server put the player back where it stood. Until the client has moved there too,
            // the two disagree on where the player is, and the server refuses interactions it
            // judges out of range.
            bool home = await PlayerIsHomeAsync(server, client, session).ConfigureAwait(false);

            // The restored entity reaches the client with the next physics tick. Until it has, the
            // client may still see the player dead, or with the test's health.
            bool synced = await session.StepUntilAsync(() => PlayerStateSynced(server, client), maxFrames: 600).ConfigureAwait(false);

            // The restored calendar went out with the restore; the client must have it before the
            // next test, and before mods are told. A client that ignored the server's calendar
            // dropped that packet, so it is sent again once the client follows.
            if (client.RunOnClientThread(() => ClientServerLoopbackSession.ClientCalendarInternals.IgnoresServer(client.Client)))
            {
                client.RunOnClientThread(() => ClientServerLoopbackSession.ClientCalendarInternals.FollowServer(client.Client));
                server.RunOnGameThread(server.Calendar.Broadcast);
            }

            string? calendar = null;
            try
            {
                await session.WaitForCalendarSyncAsync().ConfigureAwait(false);
            }
            catch (TimeoutException ex)
            {
                calendar = "the client's calendar did not follow the server's: " + ex.Message;
            }

            client.PacketRecorder.Clear();
            client.Sounds.Clear();
            client.Logs.Clear();
            server.Logs.Clear();

            if (!sent) return (null, "the server did not send the restored chunks within 600 frames");
            if (calendar != null) return (null, calendar);
            if (!home) return (null, "the player did not get back to where it stood within 600 frames");
            if (!synced) return (null, "the client did not get the player's restored health and life within 600 frames");
            if (!session.IsConnected || !client.IsJoined) return (null, "the client was disconnected during the rollback");

            await server.WaitForBackgroundWorkAsync().ConfigureAwait(false);

            int files;
            Server.RollbackParticipantResult serverDataFiles;
            Server.RollbackParticipantResult clientDataFiles;
            try
            {
                files = server.RunOnGameThread(() => _serverFiles?.Restore() ?? 0) + client.RunOnClientThread(() => _clientFiles?.Restore() ?? 0);
                serverDataFiles = server.RunOnGameThread(() => _serverFiles?.Verify("data-files/server")
                    ?? new Server.RollbackParticipantResult("data-files/server", "restored", null, null));
                clientDataFiles = client.RunOnClientThread(() => _clientFiles?.Verify("data-files/client")
                    ?? new Server.RollbackParticipantResult("data-files/client", "restored", null, null));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return (null, $"a data file could not be restored: {ex.Message}");
            }

            if (serverDataFiles.Status != "restored" || clientDataFiles.Status != "restored")
            {
                Server.RollbackParticipantResult failed = serverDataFiles.Status != "restored" ? serverDataFiles : clientDataFiles;
                return (null, $"rollback participant '{failed.Name}' {failed.Status}: state differs from the captured baseline");
            }

            server.RunOnGameThread(() => _landClaims?.Restore());
            IReadOnlyList<Server.RollbackParticipantResult> serverRegistered = server.RunOnGameThread(() => _serverParticipants?.RestoreAndVerify((ICoreAPI)server.Server.Api) ?? []);
            IReadOnlyList<Server.RollbackParticipantResult> clientRegistered = client.RunOnClientThread(() => _clientParticipants?.RestoreAndVerify(client.Client.api) ?? []);

            // Told only once the pair is ready to be kept. What the handlers log counts against the
            // next test.
            string? test = ScenarioTestInfo.Current?.DisplayName;
            string? failure = RollbackParticipants.Try($"A server {RollbackEvents.Restored} handler", () => RollbackParticipants.Push(server, RollbackEvents.Restored, test, chunks))
                ?? RollbackParticipants.Try($"A client {RollbackEvents.Restored} handler", () => RollbackParticipants.Push(client, RollbackEvents.Restored, test, chunks))
                ?? RollbackParticipants.Try(nameof(OnRollbackRestored), OnRollbackRestored);
            if (failure != null) return (null, failure);
            IReadOnlyList<Server.RollbackParticipantResult> serverVerified = server.RunOnGameThread(() => _serverParticipants?.Verify((ICoreAPI)server.Server.Api) ?? []);
            IReadOnlyList<Server.RollbackParticipantResult> clientVerified = client.RunOnClientThread(() => _clientParticipants?.Verify(client.Client.api) ?? []);
            List<Server.RollbackParticipantResult> registered = MergeParticipantResults(serverRegistered, serverVerified);
            registered.AddRange(MergeParticipantResults(clientRegistered, clientVerified));
            if (registered.FirstOrDefault(participant => participant.Status is "mismatch" or "failed") is { } participantFailure)
            {
                return (null, $"rollback participant '{participantFailure.Name}' {participantFailure.Status}: {participantFailure.Detail ?? "state differs from the captured baseline"}");
            }
            if (restored.Mismatches.Count > 0)
            {
                return (null, "state differs after rollback: " + string.Join(", ", restored.Mismatches));
            }

            return (new IsolationReport(IsolationKind.RolledBack, null, chunks, listeners, System.Diagnostics.Stopwatch.GetElapsedTime(start))
            {
                DataFilesRestored = files,
                PlayersRestored = restored.PlayersRestored,
                ModDataKeysRestored = restored.ModDataKeysRestored,
                MapRegionsRestored = restored.MapRegionsRestored,
                Participants = [
                    new Server.RollbackParticipantResult("listeners/server", "restored", null, null),
                    new Server.RollbackParticipantResult("listeners/client", "restored", null, null),
                    new Server.RollbackParticipantResult("world-snapshot", "restored", null, null),
                    .. restored.Participants,
                    new Server.RollbackParticipantResult("client/world-sync", "restored", null, null),
                    serverDataFiles,
                    clientDataFiles,
                    new Server.RollbackParticipantResult("claims", "restored", null, null),
                    new Server.RollbackParticipantResult("background-queues", "drained", null, null),
                    new Server.RollbackParticipantResult("rollback-events/server", "restored", null, null),
                    new Server.RollbackParticipantResult("rollback-events/client", "restored", null, null),
                    .. registered,
                ],
            }, null);
        }
        catch (Exception ex)
        {
            return (null, $"the rollback threw {ex.GetType().Name}: {ex.Message}");
        }
    }

    private static List<Server.RollbackParticipantResult> MergeParticipantResults(
        IReadOnlyList<Server.RollbackParticipantResult> restored,
        IReadOnlyList<Server.RollbackParticipantResult> verified) =>
        [.. restored.Select(previous => previous.Status == "restored"
            ? verified.FirstOrDefault(current => current.Name == previous.Name) ?? previous
            : previous)];

    /// <summary>
    /// Whether the server has sent the joined player's whole restored tree and the client sees the
    /// player alive or dead as the server does, with the server's health, and without the death
    /// dialog once alive.
    /// </summary>
    private bool PlayerStateSynced(EmbeddedServerHost server, HeadlessClient client)
    {
        // Until the server has sent the whole restored tree, the client cannot have it.
        (bool Alive, float? Health)? onServer = server.RunOnGameThread(() =>
            server.Server.GetClientByPlayername(PlayerName)?.Player?.Entity is { WatchedAttributes.AllDirty: false } entity
                ? (entity.Alive, entity.WatchedAttributes.GetTreeAttribute("health")?.TryGetFloat("currenthealth"))
                : ((bool, float?)?)null);
        if (onServer is not { } expected) return false;

        return client.RunOnClientThread(() =>
        {
            if (client.Client.EntityPlayer is not { } entity || entity.Alive != expected.Alive) return false;

            float? health = entity.WatchedAttributes.GetTreeAttribute("health")?.TryGetFloat("currenthealth");
            if (health.HasValue != expected.Health.HasValue || (health.HasValue && Math.Abs(health.Value - expected.Health!.Value) > 0.001f)) return false;

            return !expected.Alive || !client.Client.api.Gui.OpenedGuis.Any(g => g.GetType().Name == "GuiDialogDead");
        });
    }

    /// <summary>
    /// Steps until the client and the server both have the joined player within half a block of
    /// where the baseline put it.
    /// </summary>
    private async Task<bool> PlayerIsHomeAsync(EmbeddedServerHost server, HeadlessClient client, ClientServerLoopbackSession session)
    {
        string? uid = server.RunOnGameThread(() => server.Server.GetClientByPlayername(PlayerName)?.Player?.PlayerUID);
        if (uid == null || _baseline!.PositionOf(uid) is not { } home) return true;

        return await session.StepUntilAsync(
            () => client.RunOnClientThread(() => client.Client.EntityPlayer.Pos.XYZ.SquareDistanceTo(home) < 0.25)
                && server.RunOnGameThread(() => server.Server.GetClientByPlayername(PlayerName)?.Entityplayer?.Pos.XYZ.SquareDistanceTo(home) < 0.25),
            maxFrames: 600).ConfigureAwait(false);
    }

    private void Adopt(PooledClientServer pooled)
    {
        _sandbox = pooled.Sandbox;
        _serverHost = pooled.ServerHost;
        _client = pooled.Client;
        _session = pooled.Session;
        _clientModsDirectory = pooled.ClientModsDirectory;
        _baseline = pooled.Baseline;
        _baselineTracking = pooled.BaselineTracking;
        _serverListeners = pooled.ServerListeners;
        _clientListeners = pooled.ClientListeners;
        _serverParticipants = pooled.ServerParticipants;
        _clientParticipants = pooled.ClientParticipants;
        _landClaims = pooled.LandClaims;
        _files = pooled.Files;
        _serverFiles = pooled.ServerFiles;
        _clientFiles = pooled.ClientFiles;
    }

    private void AddSandboxAllowedRoots()
    {
        if (_sandbox != null) ModSandboxGuard.AddAllowedRoot(_sandbox.RootPath);
        if (_client?.DataPath is { Length: > 0 } dataPath) ModSandboxGuard.AddAllowedRoot(dataPath);
        ModSandboxGuard.AddAllowedRoot(HeadlessPlatformResolver.ResolveGamePath(ClientOptions.GameInstallPath));
    }

    private PooledClientServer Detach()
    {
        PooledClientServer pooled = new(_sandbox!, _serverHost!, _client!, _session!, _clientModsDirectory, _baseline!, _baselineTracking, _serverListeners, _clientListeners, _serverParticipants, _clientParticipants, _landClaims, _files, _serverFiles, _clientFiles);
        _sandbox = null;
        _serverHost = null;
        _client = null;
        _session = null;
        _baseline = null;
        _baselineTracking = null;
        _serverListeners = null;
        _clientListeners = null;
        _serverParticipants = null;
        _clientParticipants = null;
        _landClaims = null;
        return pooled;
    }

    private sealed record ClientServerPoolKey(
        ServerWorldOptions World, string ServerMods, string ClientMods, string PlayerName,
        ClientBootMode BootMode, int Width, int Height, string DataFiles, string Config);

    /// <summary>A joined client and its server, kept for the next test of the same class.</summary>
    private sealed record PooledClientServer(
        ServerSandbox Sandbox,
        EmbeddedServerHost ServerHost,
        HeadlessClient Client,
        ClientServerLoopbackSession Session,
        string? ClientModsDirectory,
        WorldSnapshot Baseline,
        IDisposable? BaselineTracking,
        ListenerWatermark? ServerListeners,
        ListenerWatermark? ClientListeners,
        RollbackParticipantCheckpoint? ServerParticipants,
        RollbackParticipantCheckpoint? ClientParticipants,
        LandClaimDriver.LandClaimBaseline? LandClaims,
        DataFileSet Files,
        DataFileBaseline? ServerFiles,
        DataFileBaseline? ClientFiles) : IDisposable
    {
        public void Dispose()
        {
            BaselineTracking?.Dispose();
            try
            {
                Session.Dispose();
            }
            catch
            {
                // Ignore session dispose errors during teardown
            }

            try
            {
                Client.Dispose();
            }
            catch
            {
                // Ignore client dispose errors during teardown
            }

            try
            {
                ServerHost.Dispose();
            }
            catch
            {
                // Ignore server dispose errors during teardown
            }

            try
            {
                Sandbox.Dispose();
            }
            catch
            {
                // Ignore sandbox cleanup errors during teardown
            }
        }
    }

    /// <summary>Joins a crowd of normal headless players in an explicit ring or grid, owned by this scenario.</summary>
    protected async Task<ServerTestPlayer[]> CreateTestPlayersAsync(int count, PlayerLayout layout, CancellationToken ct = default)
    {
        var host = _serverHost ?? throw new InvalidOperationException("The server is not initialized.");
        var players = await host.CreateTestPlayersAsync(count, layout, ct: ct).ConfigureAwait(false);
        _testPlayers.AddRange(players);
        return players;
    }

    /// <summary>
    /// Joins a headless player into the same server as the rendering client, for multiplayer
    /// scenarios. The player is a real multiplayer connection as far as the server can tell; the
    /// client sees it as another player. It leaves the server when the test ends.
    /// </summary>
    /// <param name="playerName">The player name. Must differ from <see cref="PlayerName"/>.</param>
    /// <exception cref="InvalidOperationException">The scenario is not initialized.</exception>
    protected async Task<ServerTestPlayer> CreateTestPlayerAsync(string playerName)
    {
        EmbeddedServerHost host = _serverHost ?? throw new InvalidOperationException("Session is not initialized. Call InitializeAsync first.");
        ServerTestPlayer player = await host.JoinPlayerAsync(playerName).ConfigureAwait(false);
        _testPlayers.Add(player);
        return player;
    }

    /// <summary>
    /// The joined player's server-side counterpart: the same player as the server sees it, with no
    /// connection of its own, so a test can change what the client will be told next.
    /// </summary>
    /// <remarks>
    /// <see cref="Player"/> is the client's copy and <see cref="ServerPlayer"/> the server's, which
    /// is what <c>ClientServerAssert.VitalsSynced</c> compares. It has no connection, so
    /// <c>Disconnect</c> does nothing; the scenario owns the connection.
    /// </remarks>
    /// <exception cref="InvalidOperationException">The client has not joined yet.</exception>
    protected ServerTestPlayer ServerPlayer
    {
        get
        {
            if (_serverPlayer is not null) return _serverPlayer;

            EmbeddedServerHost host = Server;
            string uid = Client.Client?.player?.PlayerUID
                ?? throw new InvalidOperationException("The client has not joined yet: it has no player.");

            Vintagestory.API.Server.IServerPlayer? joined = host.Server.Clients.Values
                .Select(c => c.Player)
                .FirstOrDefault(p => p?.PlayerUID == uid);

            if (joined is null) throw new InvalidOperationException($"The player '{uid}' is not connected to the server.");

            _serverPlayer = new ServerTestPlayer(uid);
            _serverPlayer.Bind(joined, host.Server, host);
            return _serverPlayer;
        }
    }

    /// <summary>
    /// Advances the server by one tick and the client by one frame in lockstep.
    /// </summary>
    /// <param name="dt">Delta time for the frame. Default is 1/60 second.</param>
    protected void Step(float dt = 1f / 60f)
    {
        Session.Step(dt);
    }

    /// <summary>
    /// Advances the server and client by N frames in lockstep.
    /// </summary>
    /// <param name="count">Number of frames to step.</param>
    /// <param name="dt">Delta time per frame. Default is 1/60 second.</param>
    protected void StepFrames(int count, float dt = 1f / 60f)
    {
        Session.StepFrames(count, dt);
    }

    /// <summary>
    /// Asynchronously advances until a condition is met or max frames reached.
    /// Returns false if maxFrames was reached without the condition becoming true.
    /// </summary>
    protected Task<bool> TryStepUntilAsync(
        Func<bool> condition,
        int maxFrames = 600,
        float dt = 1f / 60f,
        CancellationToken ct = default)
    {
        return Session.TryStepUntilAsync(condition, maxFrames, dt, ct: ct);
    }

    /// <summary>
    /// Asynchronously advances until a condition is met.
    /// Throws <see cref="PharosTimeoutException"/> if maxFrames was reached without the condition becoming true.
    /// </summary>
    protected Task WaitStepUntilAsync(
        Func<bool> condition,
        int maxFrames = 600,
        float dt = 1f / 60f,
        CancellationToken ct = default)
    {
        return Session.WaitStepUntilAsync(condition, maxFrames, dt, ct: ct);
    }

    /// <summary>
    /// Asynchronously advances until a condition is met or max frames reached.
    /// </summary>
    [Obsolete("Use TryStepUntilAsync or WaitStepUntilAsync instead. Removed in Pharos 1.0.", DiagnosticId = "PHAROSOBS060", UrlFormat = "https://zaldaryon.github.io/Pharos/deprecations#{0}")]
    protected Task<bool> StepUntilAsync(
        Func<bool> condition,
        int maxFrames = 600,
        float dt = 1f / 60f,
        CancellationToken ct = default)
    {
        return TryStepUntilAsync(condition, maxFrames, dt, ct);
    }

    /// <summary>
    /// Waits for the world to be ready with chunks loaded and meshed around the player.
    /// Throws <see cref="PharosTimeoutException"/> if maxFrames was reached without the world becoming ready.
    /// </summary>
    /// <param name="radius">Chunk radius around the player. Default is 1.</param>
    /// <param name="maxFrames">Maximum frames to wait. Default is 600.</param>
    /// <param name="ct">Cancellation token.</param>
    protected Task WaitForWorldReadyAsync(int radius = 1, int maxFrames = 600, CancellationToken ct = default)
    {
        return Session.WaitForWorldReadyAsync(radius, maxFrames, ct: ct);
    }

    /// <summary>
    /// Waits for the world to be ready with chunks loaded and meshed around the player.
    /// Returns false if maxFrames was reached without the world becoming ready.
    /// </summary>
    /// <param name="radius">Chunk radius around the player. Default is 1.</param>
    /// <param name="maxFrames">Maximum frames to wait. Default is 600.</param>
    /// <param name="ct">Cancellation token.</param>
    protected Task<bool> TryWaitForWorldReadyAsync(int radius = 1, int maxFrames = 600, CancellationToken ct = default)
    {
        return Session.TryWaitForWorldReadyAsync(radius, maxFrames, ct: ct);
    }
}
