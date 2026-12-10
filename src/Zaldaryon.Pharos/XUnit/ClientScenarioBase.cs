using System.Diagnostics;
using Zaldaryon.Pharos.Bootstrap;
using Zaldaryon.Pharos.Core;
using Zaldaryon.Pharos.Metrics;
using Zaldaryon.Pharos.Platform;
using Zaldaryon.Pharos.Player;
using Zaldaryon.Pharos.Reporting;
using Zaldaryon.Pharos.Scenarios;
using Zaldaryon.Pharos.Server;
using Zaldaryon.Pharos.Timing;
using Zaldaryon.Pharos.XUnit.Execution;

namespace Zaldaryon.Pharos.XUnit;

/// <summary>
/// Abstract base class for client scenario tests: boots a headless client before each test and
/// tears it down, or pools it, afterwards.
/// </summary>
/// <remarks>
/// <para>
/// The client is booted from <see cref="ClientOptions"/>. Mods listed by
/// <see cref="PharosModsAttribute"/> on the class or the assembly are staged into a mod folder the
/// client loads from. Only an engine-mode client loads mods; a fixture-mode client never starts
/// the mod loader.
/// </para>
/// <para>
/// <see cref="IsolationMode.SharedClient"/> keeps the client for the next test of the same class
/// as it is. <see cref="IsolationMode.RollbackState"/> keeps it too, but puts the player position
/// and camera back where they were when the client was first booted.
/// <see cref="IsolationMode.FreshClient"/> boots a new client for every test.
/// </para>
/// <para>
/// Scenarios run one at a time, whatever the test collection layout: the game keeps process-wide
/// static state, so two clients or servers cannot boot side by side in one process.
/// </para>
/// </remarks>
public abstract class ClientScenarioBase : IScenarioLifecycle, IAsyncDisposable
{
    private readonly ScenarioRun _run = new();
    // Set when InitializeAsync starts. NUnit and TUnit build their own instance of a scenario class,
    // which the scenario engine never starts, and dispose it after the test: that instance has no
    // host, pooled or otherwise, and nothing to tear down.
    private bool _started;
    private ScenarioMetricsSession? _metrics;

    /// <summary>The active mod sandbox and its recorded events for this scenario attempt.</summary>
    protected Sandbox Sandbox => ScenarioTestInfo.Current?.Sandbox
        ?? throw new InvalidOperationException("Sandbox is not available outside a running scenario.");
    private bool _recordingForArtifacts;
    private IDisposable? _classSettings;
    private ClientIsolationManager? _isolationManager;
    private IDisposable? _gate;
    private PooledClient? _pooled;
    private ScenarioContext? _environmentContext;
    private Variants.ResolvedVariant? _activeVariant;

    /// <summary>The active scenario context, providing cleanup hooks and <see cref="ScenarioContext.CompareAsync(Func{Task}, Func{Task}, int, Variants.VariantCompareOptions?, CancellationToken)"/>.</summary>
    protected ScenarioContext Scenario => _environmentContext
        ?? throw new InvalidOperationException("Scenario context is available once the scenario body begins.");

    private HeadlessClient? _client;

    /// <summary>
    /// The headless client instance.
    /// </summary>
    /// <exception cref="InvalidOperationException">The client is accessed before InitializeAsync has booted it.</exception>
    protected HeadlessClient Client => _client ?? throw new InvalidOperationException("Client is not available. It can only be accessed after scenario initialization has booted the client.");

    /// <summary>
    /// Test player abstraction for controlling and querying the player entity.
    /// </summary>
    protected IClientTestPlayer Player => Client.TestPlayer;

    /// <summary>
    /// Frame controller for deterministic frame stepping.
    /// </summary>
    protected DeterministicFrameController FrameController => Client.FrameController;

    /// <summary>Polls an assertion once per deterministic client frame until it passes.</summary>
    protected Task SucceedWhenAsync(Action assertion, int maxFrames = 600, CancellationToken ct = default)
    {
        DeterministicFrameController frames = FrameController ?? throw new InvalidOperationException("Client frame controller is not available.");
        return ScenarioTickWait.SucceedWhenAsync(assertion, maxFrames, (count, token) =>
        {
            token.ThrowIfCancellationRequested();
            frames.StepFrames(count);
            return Task.CompletedTask;
        }, ct);
    }

    /// <summary>Creates a sequence that advances this client by deterministic frames.</summary>
    protected ScenarioSequence Sequence()
    {
        DeterministicFrameController frames = FrameController ?? throw new InvalidOperationException("Client frame controller is not available.");
        return new ScenarioSequence((count, token) =>
        {
            token.ThrowIfCancellationRequested();
            frames.StepFrames(count);
            return Task.CompletedTask;
        });
    }

    /// <summary>
    /// The isolation mode used for tests in this class.
    /// Override in derived classes to change isolation behavior.
    /// </summary>
    protected virtual Isolation Isolation => Isolation.Recycle;

    /// <summary>
    /// The legacy isolation mode used for tests in this class.
    /// </summary>
    [Obsolete("Use Isolation instead. Removed in Pharos 1.0.", DiagnosticId = "PHAROSOBS053", UrlFormat = "https://zaldaryon.github.io/Pharos/deprecations#{0}")]
    protected virtual IsolationMode IsolationMode => Isolation.ToIsolationMode();

    private Isolation EffectiveIsolation =>
        Isolation != Isolation.Recycle
            ? Isolation
            : (IsolationMode != IsolationMode.SharedClient ? IsolationMode.ToIsolation() : Isolation.Recycle);

    /// <summary>
    /// The options the client is booted with. Fixture mode by default.
    /// </summary>
    protected virtual HeadlessClientOptions ClientOptions => new();

    /// <summary>
    /// Gets how long a test waits for another scenario to release the host before it fails.
    /// </summary>
    protected virtual TimeSpan HostWaitTimeout => (Debugger.IsAttached || string.Equals(Environment.GetEnvironmentVariable("PHAROS_DEBUG"), "1", StringComparison.Ordinal)) ? Timeout.InfiniteTimeSpan : TimeSpan.FromMinutes(10);

    /// <summary>
    /// Whether the test fails when the client logged an error during it that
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
    /// What the test saves when it fails or times out; see <see cref="Reporting.FailureArtifacts"/>
    /// and <c>docs/failure-artifacts.md</c>.
    /// </summary>
    protected virtual FailureArtifacts Artifacts => FailureArtifacts.Default;

    /// <summary>
    /// Called when the test fails, while the client is still up, to add files of the test's own
    /// to <paramref name="directory"/>, the folder of its failure artifacts.
    /// </summary>
    protected virtual void OnFailure(string directory)
    {
    }

    /// <summary>
    /// Gets the isolation manager, creating it lazily with the current Isolation mode.
    /// </summary>
    /// <returns>The ClientIsolationManager for this scenario.</returns>
    protected ClientIsolationManager GetIsolationManager()
    {
        return _isolationManager ??= new ClientIsolationManager(EffectiveIsolation);
    }

    /// <summary>
    /// Boots the client, or takes the pooled one when <see cref="Isolation"/> allows it.
    /// </summary>
    public virtual async Task InitializeAsync()
    {
        _started = true;
        BootCheck.ThrowIfFailedBefore(GetType());
        if (GetType().IsDefined(typeof(DataFilesAttribute), inherit: true)
            || ScenarioTestInfo.Current?.Method?.IsDefined(typeof(DataFilesAttribute), inherit: true) == true)
        {
            throw new NotSupportedException("[DataFiles] works in ServerScenarioBase and ClientServerScenarioBase classes, not in client-only scenarios.");
        }

        _gate = await ScenarioHostPool.EnterAsync(HostWaitTimeout).ConfigureAwait(false);

        try
        {
            HeadlessClientOptions options = ClientOptions;
            _activeVariant = Variants.VariantResolver.ResolveActive(ScenarioTestInfo.Current);
            IReadOnlyList<string> mods = ScenarioAttributes.ClientMods(GetType());
            if (_activeVariant != null)
            {
                mods = _activeVariant.BootContext.FilterMods(mods, Vintagestory.API.Common.EnumAppSide.Client);
                if (ScenarioTestInfo.Current is { } test)
                {
                    Dictionary<string, string> cfg = test.Configuration != null
                        ? new Dictionary<string, string>(test.Configuration, StringComparer.Ordinal)
                        : new Dictionary<string, string>(StringComparer.Ordinal);
                    foreach ((string k, string v) in _activeVariant.ConfigurationEntries()) cfg[k] = v;
                    test.Configuration = cfg;
                    ScenarioAttemptState.Current?.SetConfiguration(cfg);
                }
            }
            string modsKey = string.Join("|", mods) + (_activeVariant?.PoolKey is { } vk ? "|" + vk : "");
            ClientPoolKey key = new(options.BootMode, options.Width, options.Height, options.CharacterClass, modsKey);

            _pooled = EffectiveIsolation == Isolation.Restart
                ? null
                : ScenarioHostPool.Take<PooledClient>(GetType(), key);

            if (_pooled == null)
            {
                ScenarioHostPool.Clear();
                using IDisposable modSystemScope = _activeVariant != null
                    ? Variants.ModSystemVariantHooks.Activate(_activeVariant.BootContext.DisabledModSystems)
                    : Variants.ModSystemVariantHooks.Activate([]);
                _pooled = PooledClient.Boot(options, mods, key);

                // An engine-mode client here never joins a server, so its mods never start: its
                // boot ends here, and what its tests log is not part of it.
                _pooled.Client.Logs.CompleteBoot();
                if (BootCheck.Enforce(GetType(), _pooled.Client.BootDiagnostics))
                {
                    _pooled.Client.Logs.Clear();
                }
            }
            else if (EffectiveIsolation == Isolation.Rollback && _pooled.Baseline != null)
            {
                GetIsolationManager().RestoreState(_pooled.Client, _pooled.Baseline);
            }

            if (!_pooled.Client.IsDisposed) _pooled.Client.Window.RestoreBootSize();

            _client = _pooled.Client;
            if (_client.DataPath is { Length: > 0 } dataPath) ModSandboxGuard.AddAllowedRoot(dataPath);
            ModSandboxGuard.AddAllowedRoot(HeadlessPlatformResolver.ResolveGamePath(options.GameInstallPath));
            GetIsolationManager().PrepareForTest(_client);

            if (ScenarioAttributes.ClientSettings(GetType()) is { } settings)
            {
                _classSettings = Client.Settings.Apply(settings);
            }
        }
        catch (Exception ex)
        {
            Exception failure = ScenarioRun.SetupFailed(ex, (error, test) => Describe(test, error, timedOut: false, _pooled?.Client));

            // xUnit does not call DisposeAsync after a failed InitializeAsync: the client goes
            // now, or the next scenario boots a second one beside it.
            try
            {
                _classSettings?.Dispose();
            }
            catch
            {
                // The client is disposed below anyway.
            }

            _classSettings = null;
            if (_pooled != null)
            {
                try
                {
                    _pooled.Dispose();
                }
                catch
                {
                    // A client that fails to shut down must not hide why it failed to start.
                }

                _pooled = null;
                ScenarioHostPool.HostDisposed();
            }

            _client = null;

            _gate.Dispose();
            _gate = null;
            if (ReferenceEquals(failure, ex)) throw;
            throw failure;
        }
    }

    /// <summary>
    /// The client's boot diagnostics judged against the class's <see cref="AllowBootDiagnosticAttribute"/>s,
    /// whether or not the class is <see cref="StrictBootAttribute"/>. See <c>docs/boot-diagnostics.md</c>.
    /// </summary>
    protected BootDiagnosticsResult UnexpectedBootDiagnostics => BootCheck.Evaluate(GetType(), Client?.BootDiagnostics);

    void IScenarioLifecycle.BeforeBody()
    {
        // Each test sees its own missing translations, in the language the client booted with.
        if (Client is { IsEngineMode: true } langClient)
        {
            langClient.Lang.RestoreBootLanguage();
            langClient.Lang.Reset();
        }

        _run.BodyStarting(Client?.FrameController.TotalFrames, ticks: null);
        if (Artifacts.HasFlag(FailureArtifacts.Packets) && Client is { PacketRecorder.IsRecording: false } client)
        {
            client.PacketRecorder.Start();
            _recordingForArtifacts = true;
        }

        ScenarioRun.SeedRandom(this, server: null, Client?.Random);
        _metrics = ScenarioMetricsSession.Start(
            ScenarioTestInfo.Current ?? throw new InvalidOperationException("Scenario test information is not available."),
            client: Client, server: null);
    }

    void IScenarioLifecycle.ReleaseHostOnSetupFailure()
    {
        try
        {
            _classSettings?.Dispose();
        }
        catch
        {
            // The client is disposed below anyway.
        }

        _classSettings = null;
        if (_pooled != null)
        {
            try
            {
                _pooled.Dispose();
            }
            catch
            {
                // A client that fails to shut down must not hide why it failed to start.
            }

            _pooled = null;
            ScenarioHostPool.HostDisposed();
        }

        _client = null;
        _gate?.Dispose();
        _gate = null;
    }

    Task IScenarioLifecycle.ApplyEnvironmentsAsync(CancellationToken cancellationToken) =>
        ApplyEnvironmentsInternalAsync(cancellationToken);

    private async Task ApplyEnvironmentsInternalAsync(CancellationToken cancellationToken)
    {
        ScenarioTestInfo test = ScenarioTestInfo.Current ?? throw new InvalidOperationException("Scenario test information is not available.");
        _environmentContext = new ScenarioContext(server: null, Client, session: null);
        await ScenarioEnvironments.ApplyAsync(test.TestClass, test.Method, _environmentContext, cancellationToken).ConfigureAwait(false);

        if (_activeVariant is { } resolved)
        {
            Variants.VariantContext variantContext = new(resolved.Name, server: null, Client, session: null, serverDataPath: null, clientDataPath: Client.DataPath);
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

    void IScenarioLifecycle.CheckLoggedErrors() =>
        LoggedErrorGate.ThrowIfAny(LoggedErrorGate.Collect(FailOnLoggedErrors, AllowedLoggedErrors, Client?.Logs));

    void IScenarioLifecycle.BodyTimedOut(bool stillRunning) => _run.BodyTimedOut(stillRunning);

    EmbeddedServerHost? IScenarioLifecycle.FixtureServer => null;

    string? IScenarioLifecycle.CaptureFailure(ScenarioTestInfo test, Exception exception, bool timedOut)
    {
        ScenarioFailure failure = Describe(test, exception, timedOut, Client);
        _metrics?.Complete(timedOut, FailureArtifactWriter.CreateDirectory(failure));
        _metrics = null;
        return FailureArtifactWriter.Write(failure).Summary();
    }

    private ScenarioFailure Describe(ScenarioTestInfo test, Exception exception, bool timedOut, HeadlessClient? client) => new()
    {
        DisplayName = test.DisplayName,
        TestClass = test.TestClass,
        MethodName = test.MethodName,
        TimedOut = timedOut,
        Exception = exception,
        Client = client,
        RemoteClients = test.RemoteClients,
        // A fixture-mode client renders on the test's own thread: after a timeout the body may
        // still hold its GL context. An engine-mode client's capture queues on its own thread.
        ClientReachable = !_run.Abandoned && !(timedOut && client?.BootMode == ClientBootMode.Fixture),
        Isolation = EffectiveIsolation.ToString(),
        RandomSeed = client?.Random.CurrentSeed,
        RandomSeedSource = client?.Random.CurrentSource,
        Frames = ScenarioRun.Since(_run.FramesAtStart, client?.FrameController.TotalFrames),
        Artifacts = Artifacts,
        AddFiles = OnFailure,
    };

    /// <summary>
    /// Disposes the client, or pools it for the next test of this class.
    /// </summary>
    public virtual async Task DisposeAsync()
    {
        if (!_started) return;
        if (!_run.Abandoned && Client is { IsEngineMode: true } langClient) langClient.Lang.RestoreBootLanguage();

        IReadOnlyList<LogEntry> loggedErrors = _run.PipelineChecksLoggedErrors
            ? []
            : LoggedErrorGate.Collect(FailOnLoggedErrors, AllowedLoggedErrors, Client?.Logs);

        if (_run.Abandoned)
        {
            AbandonRunningScenario();
            return;
        }

        Exception? keptFrameFailure = Client?.WriteKeptFrameArtifacts();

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
            throw new TimeoutException("Scenario environment cleanup did not stop; the client was abandoned to avoid reusing it in a dirty state.", environmentFailure);
        }

        Events.LeftOpenLogs.Close(null, Client);

        // The recording started for the failure artifacts must not run on into the next test.
        if (_recordingForArtifacts && _client is { IsDisposed: false } recorded)
        {
            recorded.PacketRecorder.Stop();
            recorded.PacketRecorder.Clear();
        }

        // Settings are process-wide, and a pooled client serves the next test as it is left.
        try
        {
            _classSettings?.Dispose();
        }
        finally
        {
            _classSettings = null;
        }

        // The static generators belong to the whole process: they go back before the client is pooled or disposed.
        string? random = _client is { IsDisposed: false } seeded
            ? RollbackParticipants.Try("Restoring the random generators", () => World.RandomSeeding.EndScenario(server: null, seeded.Random))
            : RollbackParticipants.Try("Restoring the random generators", () => World.RandomSeeding.EndScenario(null, null));

        try
        {
            if (_pooled != null)
            {
                if (ScenarioHostPool.CanReuseAfterEnvironmentCleanup(environmentFailure) && EffectiveIsolation != Isolation.Restart && random == null && !_pooled.Client.IsDisposed && !_run.TimedOut && !_pooled.Client.IsDataPathRetained
                    && TryRestoreBootWindow(_pooled.Client))
                {
                    // The next test judges only what it logs itself.
                    _pooled.Client.Logs.Clear();
                    ScenarioHostPool.Return(GetType(), _pooled.Key, _pooled);
                }
                else
                {
                    _pooled.Dispose();
                    ScenarioHostPool.HostDisposed();
                }
            }
        }
        finally
        {
            _pooled = null;
            _client = null;
            _gate?.Dispose();
            _gate = null;
        }

        Exception? teardownFailure = environmentFailure == null ? keptFrameFailure
            : keptFrameFailure == null ? environmentFailure
            : new AggregateException(environmentFailure, keptFrameFailure);
        ScenarioFailures.ThrowAll(teardownFailure, () => LoggedErrorGate.ThrowIfAny(loggedErrors));
    }

    ValueTask IAsyncDisposable.DisposeAsync() => new(DisposeAsync());

    private void AbandonRunningScenario()
    {
        // A timed-out body or environment cleanup may still be using this client.
        World.RandomSeeding.Abandon();
        _classSettings = null;
        _pooled = null;
        _client = null;
        _environmentContext = null;
        _gate?.Dispose();
        _gate = null;
    }

    /// <summary>
    /// Sets the client instance directly, bypassing <see cref="InitializeAsync"/>.
    /// </summary>
    internal void SetClient(HeadlessClient client)
    {
        _client = client;
    }

    private sealed record ClientPoolKey(ClientBootMode BootMode, int Width, int Height, string CharacterClass, string Mods);

    private sealed class PooledClient : IDisposable
    {
        private readonly string? _modsDirectory;

        private PooledClient(HeadlessClient client, ClientPoolKey key, string? modsDirectory)
        {
            Client = client;
            Key = key;
            _modsDirectory = modsDirectory;
            Baseline = IsolationContext.Capture(client.TestPlayer, client.FrameController);
        }

        public HeadlessClient Client { get; }
        public ClientPoolKey Key { get; }
        public IsolationContext? Baseline { get; }

        public static PooledClient Boot(HeadlessClientOptions options, IReadOnlyList<string> mods, ClientPoolKey key)
        {
            string? modsDirectory = null;
            if (mods.Count > 0)
            {
                modsDirectory = Path.Combine(Path.GetTempPath(), "pharos-client-mods-" + Guid.NewGuid().ToString("N")[..8]);
                ScenarioAttributes.StageMods(mods, modsDirectory);
                options = WithModPath(options, modsDirectory);
            }

            try
            {
                return new PooledClient(HeadlessClientBootstrap.Boot(options), key, modsDirectory);
            }
            catch
            {
                DeleteDirectory(modsDirectory);
                throw;
            }
        }

        public void Dispose()
        {
            try
            {
                Client.Dispose();
            }
            finally
            {
                DeleteDirectory(_modsDirectory);
            }
        }

        private static HeadlessClientOptions WithModPath(HeadlessClientOptions options, string modsDirectory) => new()
        {
            Width = options.Width,
            Height = options.Height,
            GameInstallPath = options.GameInstallPath,
            DataPath = options.DataPath,
            AssetsPath = options.AssetsPath,
            DisableAudio = options.DisableAudio,
            UseNullAudioDevice = options.UseNullAudioDevice,
            ConfigureMesaEnvironment = options.ConfigureMesaEnvironment,
            ForceSoftwareRendering = options.ForceSoftwareRendering,
            MesaGlVersionOverride = options.MesaGlVersionOverride,
            MesaGlslVersionOverride = options.MesaGlslVersionOverride,
            LinuxDisplay = options.LinuxDisplay,
            BootMode = options.BootMode,
            CompleteCharacterSelection = options.CompleteCharacterSelection,
            CharacterClass = options.CharacterClass,
            LoadBridge = options.LoadBridge,
            ModPaths = [.. options.ModPaths, modsDirectory],
        };

        private static void DeleteDirectory(string? path)
        {
            if (path == null || !Directory.Exists(path)) return;

            try
            {
                Directory.Delete(path, recursive: true);
            }
            catch
            {
                // Best effort temporary cleanup
            }
        }
    }

    // The next test starts with the window it was booted with; a client that cannot be put
    // back is torn down rather than handed on at the wrong size.
    private static bool TryRestoreBootWindow(HeadlessClient client)
    {
        try
        {
            client.Window.RestoreBootSize();
            return true;
        }
        catch
        {
            return false;
        }
    }
}
