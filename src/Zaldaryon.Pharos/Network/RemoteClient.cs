using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO.Pipes;
using System.Security.Cryptography;
using System.Text.Json;
using Zaldaryon.Pharos.Audio;
using Zaldaryon.Pharos.Bootstrap;
using Zaldaryon.Pharos.Core;
using Zaldaryon.Pharos.Input;
using Zaldaryon.Pharos.Player;
using Zaldaryon.Pharos.Reporting;
using Zaldaryon.Pharos.Scenarios;
using Zaldaryon.Pharos.Server;
using Zaldaryon.Pharos.UI;

namespace Zaldaryon.Pharos.Network;

/// <summary>
/// An engine-mode client in a separate process, connected to an embedded server over TCP.
/// </summary>
/// <remarks>
/// Each remote client owns its Vintage Story statics, renderer, data directory and engine threads.
/// Calls cross a versioned, allow-listed JSON protocol over a private named pipe; game objects and
/// delegates never cross the process boundary. The child renders continuously while test code
/// sends input, queries state and waits on <see cref="RemoteClientCondition"/> values.
/// </remarks>
public sealed class RemoteClient : IAsyncDisposable
{
    private static readonly TimeSpan s_shutdownTimeout = TimeSpan.FromSeconds(5);

    private readonly Process _process;
    private readonly NamedPipeServerStream _pipe;
    private readonly RemoteRpcPeer _peer;
    private readonly Func<CancellationToken, Task>? _parentSessionStepper;
    private readonly string? _ownedDataPath;
    private readonly string? _dataPath;
    private readonly bool _keepDataPath;
    private readonly ConcurrentQueue<string> _processOutput;
    private readonly object _artifactGate = new();
    private RemoteArtifactData? _cachedArtifacts;
    private int _disposed;
    private int _dataPathCleaned;
    private bool _deferDataCleanupToScenario;

    private RemoteClient(
        Process process,
        NamedPipeServerStream pipe,
        RemoteRpcPeer peer,
        Func<CancellationToken, Task>? parentSessionStepper,
        string? ownedDataPath,
        string? dataPath,
        bool keepDataPath,
        ConcurrentQueue<string> processOutput,
        string playerName,
        string host,
        int port,
        int framesPerSecond)
    {
        _process = process;
        _pipe = pipe;
        _peer = peer;
        _parentSessionStepper = parentSessionStepper;
        _ownedDataPath = ownedDataPath;
        _dataPath = dataPath;
        _keepDataPath = keepDataPath;
        _processOutput = processOutput;
        PlayerName = playerName;
        Host = host;
        Port = port;
        FramesPerSecond = framesPerSecond;
        Input = new RemoteClientInput(this);
        Controls = new RemoteClientControls(this);
        Blocks = new RemoteClientBlocks(this);
        Ui = new RemoteClientUi(this);
        Hud = new RemoteClientHud(this);
        Entities = new RemoteClientEntities(this);
        ModNetwork = new RemoteClientModNetwork(this);
        Sounds = new RemoteClientSounds(this);
        Logs = new RemoteClientLogs(this);
    }

    /// <summary>The player name the remote client joined with.</summary>
    public string PlayerName { get; }

    /// <summary>The embedded server's network address.</summary>
    public string Host { get; }

    /// <summary>The embedded server's TCP port.</summary>
    public int Port { get; }

    /// <summary>The frame rate requested for the remote client.</summary>
    public int FramesPerSecond { get; }

    internal string? ArtifactDataPath => _dataPath;

    /// <summary>Input injection for the remote game window.</summary>
    public RemoteClientInput Input { get; }

    /// <summary>Player controls for the remote client.</summary>
    public RemoteClientControls Controls { get; }

    /// <summary>Block reads from the remote client's current world.</summary>
    public RemoteClientBlocks Blocks { get; }

    /// <summary>GUI state and interaction for the remote client.</summary>
    public RemoteClientUi Ui { get; }

    /// <summary>HUD state for the remote client.</summary>
    public RemoteClientHud Hud { get; }

    /// <summary>Entity render state, including animations, for the remote client.</summary>
    public RemoteClientEntities Entities { get; }

    /// <summary>Messages received and sent on the remote client's mod channels.</summary>
    public RemoteClientModNetwork ModNetwork { get; }

    /// <summary>Sounds observed by the remote client.</summary>
    public RemoteClientSounds Sounds { get; }

    /// <summary>Logs produced by the remote client process.</summary>
    public RemoteClientLogs Logs { get; }

    /// <summary>Whether the host process is still running.</summary>
    public bool IsRunning => Volatile.Read(ref _disposed) == 0 && !_process.HasExited;

    /// <summary>
    /// Boots a second engine-mode client under an offline identity and joins the embedded server.
    /// The server must have a TCP listener, normally configured with <c>[ServerWorld(ListenPort = 0)]</c>.
    /// </summary>
    public static Task<RemoteClient> JoinAsync(EmbeddedServerHost server, string playerName) =>
        JoinAsync(server, ClientAuth.Offline(playerName), new RemoteClientOptions(), CancellationToken.None);

    /// <summary>Boots an offline engine-mode client with the specified options and joins the server.</summary>
    public static Task<RemoteClient> JoinAsync(EmbeddedServerHost server, string playerName, RemoteClientOptions options) =>
        JoinAsync(server, ClientAuth.Offline(playerName), options, CancellationToken.None);

    /// <summary>Boots an offline engine-mode client with options and cancellation and joins the server.</summary>
    public static Task<RemoteClient> JoinAsync(EmbeddedServerHost server, string playerName, RemoteClientOptions? options, CancellationToken ct) =>
        JoinAsync(server, ClientAuth.Offline(playerName), options, ct);

    /// <summary>Boots a second engine-mode client with the supplied identity and default options.</summary>
    public static Task<RemoteClient> JoinAsync(EmbeddedServerHost server, ClientAuth auth) =>
        JoinAsync(server, auth, new RemoteClientOptions(), CancellationToken.None);

    /// <summary>Boots a second engine-mode client with the supplied identity and options.</summary>
    public static Task<RemoteClient> JoinAsync(EmbeddedServerHost server, ClientAuth auth, RemoteClientOptions options) =>
        JoinAsync(server, auth, options, CancellationToken.None);

    /// <summary>Boots a second engine-mode client with the supplied identity and joins the server.</summary>
    public static async Task<RemoteClient> JoinAsync(
        EmbeddedServerHost server,
        ClientAuth auth,
        RemoteClientOptions? options,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(server);
        ArgumentNullException.ThrowIfNull(auth);
        options ??= new RemoteClientOptions();
        ValidateOptions(options);

        int port = server.Port ?? throw new InvalidOperationException(
            "The embedded server does not listen on TCP. Set ServerWorldOptions.ListenPort to 0 or a free port.");
        RemoteClientSettingsData? settingsData = ToSettingsData(options.Settings);
        string playerName = auth.PlayerName;
        string host = server.Options.ListenAddress;
        string pipeName = "pharos-remote-" + Guid.NewGuid().ToString("N");
        string handshake = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        string? ownedDataPath = null;
        HeadlessClientOptions clientOptions = options.Client;
        ConcurrentQueue<string> processOutput = new();
        Process? process = null;
        NamedPipeServerStream? pipe = null;
        RemoteRpcPeer? peer = null;

        try
        {
            if (string.IsNullOrWhiteSpace(clientOptions.DataPath))
            {
                ownedDataPath = Path.Combine(Path.GetTempPath(), "pharos-remote-" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(ownedDataPath);
                options.PrepareDataPath?.Invoke(ownedDataPath);
                clientOptions = CopyOptions(clientOptions, ownedDataPath);
            }
            else if (options.PrepareDataPath != null)
            {
                throw new ArgumentException("Scenario client files require an isolated remote data folder; leave Client.DataPath unset.", nameof(options));
            }

            string hostAssembly = LocateHost(options.ClientHostPath);
            string coreAssembly = typeof(RemoteClient).Assembly.Location;
            pipe = new NamedPipeServerStream(
                pipeName,
                PipeDirection.InOut,
                maxNumberOfServerInstances: 1,
                PipeTransmissionMode.Byte,
                PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly,
                inBufferSize: 64 * 1024,
                outBufferSize: 64 * 1024);

            ProcessStartInfo start = CreateStartInfo(hostAssembly, pipeName, coreAssembly, handshake, options, clientOptions);
            process = new Process { StartInfo = start, EnableRaisingEvents = true };
            process.OutputDataReceived += (_, e) => EnqueueOutput(processOutput, e.Data);
            process.ErrorDataReceived += (_, e) => EnqueueOutput(processOutput, e.Data);
            if (!process.Start()) throw new InvalidOperationException("The remote client host process did not start.");
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();

            using CancellationTokenSource timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(options.StartupTimeout);
            await pipe.WaitForConnectionAsync(timeout.Token).ConfigureAwait(false);
            peer = new RemoteRpcPeer(pipe);

            RemoteClientStartData startData = new(
                handshake,
                host,
                port,
                auth.PlayerName,
                auth.PlayerUid,
                auth.SessionKey,
                auth.SessionSignature,
                clientOptions,
                settingsData,
                options.FramesPerSecond,
                (int)options.StartupTimeout.TotalMilliseconds);

            Task<bool> initialize = peer.RequestAsync<RemoteClientStartData, bool>("initialize", startData, timeout.Token);
            if (options.StepEmbeddedSession && server.SessionStepper is { } sessionStepper)
            {
                await CompleteWhileSteppingParentAsync(initialize, sessionStepper, options.FramesPerSecond, timeout.Token).ConfigureAwait(false);
            }
            else
            {
                await initialize.ConfigureAwait(false);
            }

            RemoteClient remoteClient = new(
                process,
                pipe,
                peer,
                options.StepEmbeddedSession ? server.SessionStepper : null,
                ownedDataPath,
                clientOptions.DataPath,
                options.KeepDataPath,
                processOutput,
                playerName,
                host,
                port,
                options.FramesPerSecond);
            if (ScenarioTestInfo.Current is { } scenario)
            {
                remoteClient._deferDataCleanupToScenario = true;
                scenario.RegisterRemoteClient(remoteClient);
            }
            return remoteClient;
        }
        catch (Exception ex)
        {
            if (peer != null) await peer.DisposeAsync().ConfigureAwait(false);
            else if (pipe != null) await pipe.DisposeAsync().ConfigureAwait(false);
            if (process != null)
            {
                await StopProcessAsync(process).ConfigureAwait(false);
                process.Dispose();
            }

            if (ownedDataPath != null && !options.KeepDataPath) TryDeleteDirectory(ownedDataPath);
            string childOutput = string.Join(Environment.NewLine, processOutput.ToArray());
            if (!string.IsNullOrWhiteSpace(childOutput) && !ct.IsCancellationRequested)
            {
                if (childOutput.Length > 16_384) childOutput = childOutput[^16_384..];
                throw new InvalidOperationException(
                    $"Remote client '{playerName}' failed during startup: {ex.Message}{Environment.NewLine}Child process output:{Environment.NewLine}{childOutput}",
                    ex);
            }

            throw;
        }
    }

    /// <summary>Reads a concise, immutable snapshot of the remote client's current visible state.</summary>
    public Task<RemoteClientSnapshot> SnapshotAsync(CancellationToken ct = default) =>
        RequestAsync<RemoteClientSnapshot>("snapshot", new { }, ct);

    /// <summary>Captures the remote client's latest rendered frame.</summary>
    public async Task<FramebufferSnapshot> CaptureFrameAsync(CancellationToken ct = default)
    {
        RemoteFrameData frame = await RequestAsync<RemoteFrameData>("frame.capture", new { }, ct).ConfigureAwait(false);
        FramebufferSnapshot snapshot = new(frame.RawRgba, frame.Width, frame.Height);
        lock (_artifactGate)
        {
            _cachedArtifacts = (_cachedArtifacts ?? new RemoteArtifactData(null, 0, 0, [], null)) with
            {
                Rgba = snapshot.RawRgba,
                Width = snapshot.Width,
                Height = snapshot.Height,
            };
        }

        return snapshot;
    }

    /// <summary>
    /// Waits until a closed, serializable condition is true or the remote client has rendered
    /// <paramref name="maxFrames"/> more frames. The condition is evaluated on the child engine thread.
    /// </summary>
    /// <exception cref="TimeoutException">The condition was not reached within the remote frame budget.</exception>
    public async Task WaitForAsync(RemoteClientCondition condition, int maxFrames = 600, CancellationToken ct = default)
    {
        bool matched = await TryWaitForAsync(condition, maxFrames, ct).ConfigureAwait(false);
        if (!matched)
        {
            throw new TimeoutException($"Remote client '{PlayerName}' did not satisfy '{condition.Kind}' within {maxFrames} rendered frames.");
        }
    }

    /// <summary>Tries a remote condition for at most <paramref name="maxFrames"/> rendered frames.</summary>
    public async Task<bool> TryWaitForAsync(RemoteClientCondition condition, int maxFrames = 600, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(condition);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxFrames);
        if (maxFrames > RemoteClientProtocol.MaximumWaitFrames)
        {
            throw new ArgumentOutOfRangeException(nameof(maxFrames), maxFrames,
                $"The remote frame budget cannot exceed {RemoteClientProtocol.MaximumWaitFrames}.");
        }

        RemoteConditionData data = new(condition.Kind, condition.EntityId, condition.Value);
        Task<RemoteWaitResult> wait = _peer.RequestAsync<RemoteWaitData, RemoteWaitResult>(
            "wait", new RemoteWaitData(data, maxFrames, 0), ct);
        RemoteWaitResult result = await AwaitAndAdvanceParentAsync(wait, ct).ConfigureAwait(false);
        return result.Matched;
    }

    /// <summary>Runs a bounded list of allow-listed input commands on the remote client.</summary>
    public Task RunAsync(RemoteClientScript script, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(script);
        RemoteClientScript.ValidateCommands(script.Commands);
        RemoteCommandData[] commands = script.Commands.Select(RemoteClientCommand.ToWire).ToArray();
        return RequestAsync<bool>("script.run", new RemoteScriptData(commands), ct);
    }

    internal Task<TResponse> RequestAsync<TResponse>(string method, object payload, CancellationToken ct) =>
        _peer.RequestAsync<object, TResponse>(method, payload, ct);

    internal async Task<T> AwaitAndAdvanceParentAsync<T>(Task<T> request, CancellationToken ct)
    {
        if (_parentSessionStepper != null)
        {
            using PeriodicTimer timer = new(TimeSpan.FromSeconds(1d / FramesPerSecond));
            while (!request.IsCompleted)
            {
                if (!await timer.WaitForNextTickAsync(ct).ConfigureAwait(false)) break;
                if (!request.IsCompleted) await _parentSessionStepper(ct).ConfigureAwait(false);
            }
        }

        return await request.ConfigureAwait(false);
    }

    internal async Task<RemoteArtifactData> CaptureArtifactsAsync(CancellationToken ct)
    {
        lock (_artifactGate)
        {
            if (_cachedArtifacts is { } cached && _process.HasExited) return WithProcessOutput(cached);
        }

        if (IsRunning)
        {
            try
            {
                RemoteArtifactData artifacts = await CaptureRemoteArtifactsAsync(ct).ConfigureAwait(false);
                lock (_artifactGate) _cachedArtifacts = artifacts;
                return WithProcessOutput(artifacts);
            }
            catch (Exception ex) when (ex is IOException or TimeoutException or RemoteClientException or OperationCanceledException or ObjectDisposedException)
            {
                lock (_artifactGate)
                {
                    RemoteArtifactData fallback = _cachedArtifacts ?? new RemoteArtifactData(null, 0, 0, [], null);
                    return WithProcessOutput(fallback with { ProcessOutput = Append(fallback.ProcessOutput, ex.Message) });
                }
            }
        }

        lock (_artifactGate)
        {
            return WithProcessOutput(_cachedArtifacts ?? new RemoteArtifactData(null, 0, 0, [], null));
        }
    }

    internal RemoteArtifactData CachedArtifacts
    {
        get
        {
            lock (_artifactGate)
            {
                return WithProcessOutput(_cachedArtifacts ?? new RemoteArtifactData(null, 0, 0, [], null));
            }
        }
    }

    internal async Task<RemoteArtifactData> CaptureFailureArtifactsAsync(CancellationToken ct)
    {
        if (!IsRunning) return CachedArtifacts;
        try
        {
            RemoteArtifactData artifacts = await CaptureRemoteArtifactsAsync(ct).ConfigureAwait(false);
            lock (_artifactGate) _cachedArtifacts = artifacts;
            return WithProcessOutput(artifacts);
        }
        catch (Exception ex) when (ex is IOException or TimeoutException or RemoteClientException or OperationCanceledException or ObjectDisposedException)
        {
            lock (_artifactGate)
            {
                RemoteArtifactData fallback = _cachedArtifacts ?? new RemoteArtifactData(null, 0, 0, [], null);
                return WithProcessOutput(fallback with { ProcessOutput = Append(fallback.ProcessOutput, ex.Message) });
            }
        }
    }

    private RemoteArtifactData WithProcessOutput(RemoteArtifactData artifacts) => artifacts with
    {
        ProcessOutput = Append(artifacts.ProcessOutput, string.Join(Environment.NewLine, _processOutput.ToArray())),
    };

    private async Task<RemoteArtifactData> CaptureRemoteArtifactsAsync(CancellationToken ct)
    {
        RemoteArtifactData artifacts = await RequestAsync<RemoteArtifactData>("artifacts.capture", new { }, ct).ConfigureAwait(false);
        lock (_artifactGate) _cachedArtifacts = artifacts;
        try
        {
            IReadOnlyList<LogEntry> logs = await RequestAsync<IReadOnlyList<LogEntry>>("logs.entries", new { }, ct).ConfigureAwait(false);
            artifacts = artifacts with { Logs = logs };
        }
        catch (Exception ex) when (ex is IOException or TimeoutException or RemoteClientException or OperationCanceledException or ObjectDisposedException)
        {
            artifacts = artifacts with { ProcessOutput = Append(artifacts.ProcessOutput, ex.Message) };
        }

        lock (_artifactGate) _cachedArtifacts = artifacts;
        return WithProcessOutput(artifacts);
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;

        try
        {
            using CancellationTokenSource captureTimeout = new(s_shutdownTimeout);
            try
            {
                RemoteArtifactData artifacts = await CaptureRemoteArtifactsAsync(captureTimeout.Token).ConfigureAwait(false);
                lock (_artifactGate) _cachedArtifacts = artifacts;
            }
            catch (Exception ex) when (ex is IOException or TimeoutException or RemoteClientException or OperationCanceledException or ObjectDisposedException)
            {
                lock (_artifactGate)
                {
                    RemoteArtifactData current = _cachedArtifacts ?? new RemoteArtifactData(null, 0, 0, [], null);
                    _cachedArtifacts = current with { ProcessOutput = Append(current.ProcessOutput, ex.Message) };
                }
            }

            using CancellationTokenSource shutdownTimeout = new(s_shutdownTimeout);
            try { _ = await RequestAsync<bool>("shutdown", new { }, shutdownTimeout.Token).ConfigureAwait(false); }
            catch (Exception ex) when (ex is IOException or TimeoutException or RemoteClientException or OperationCanceledException or ObjectDisposedException) { }

            await _peer.DisposeAsync().ConfigureAwait(false);
            await StopProcessAsync(_process).ConfigureAwait(false);
        }
        finally
        {
            await _pipe.DisposeAsync().ConfigureAwait(false);
            _process.Dispose();
            if (!_deferDataCleanupToScenario) CleanupOwnedDataPath();
        }
    }

    internal void CleanupOwnedDataPath()
    {
        if (Interlocked.Exchange(ref _dataPathCleaned, 1) == 0
            && !_keepDataPath
            && _ownedDataPath != null)
        {
            TryDeleteDirectory(_ownedDataPath);
        }
    }

    private static async Task CompleteWhileSteppingParentAsync<T>(Task<T> operation, Func<CancellationToken, Task> stepper, int fps, CancellationToken ct)
    {
        using PeriodicTimer timer = new(TimeSpan.FromSeconds(1d / fps));
        while (!operation.IsCompleted)
        {
            if (!await timer.WaitForNextTickAsync(ct).ConfigureAwait(false)) break;
            if (!operation.IsCompleted) await stepper(ct).ConfigureAwait(false);
        }

        _ = await operation.ConfigureAwait(false);
    }

    private static ProcessStartInfo CreateStartInfo(
        string hostAssembly,
        string pipeName,
        string coreAssembly,
        string handshake,
        RemoteClientOptions options,
        HeadlessClientOptions client)
    {
        string dotnet = Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") is { Length: > 0 } hostPath
            ? hostPath
            : "dotnet";
        ProcessStartInfo start;
        if (OperatingSystem.IsLinux() && options.StartVirtualDisplay)
        {
            string xvfb = FindExecutable("xvfb-run")
                ?? throw new InvalidOperationException("Remote rendering on Linux needs xvfb-run when StartVirtualDisplay is enabled.");
            start = new ProcessStartInfo(xvfb)
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
            };
            start.ArgumentList.Add("-a");
            start.ArgumentList.Add("-s");
            start.ArgumentList.Add($"-screen 0 {client.Width}x{client.Height}x24");
            start.ArgumentList.Add(dotnet);
        }
        else
        {
            start = new ProcessStartInfo(dotnet)
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
            };
        }

        start.ArgumentList.Add(hostAssembly);
        start.ArgumentList.Add("--pipe");
        start.ArgumentList.Add(pipeName);
        start.Environment["PHAROS_REMOTE_HANDSHAKE"] = handshake;
        start.Environment["PHAROS_REMOTE_CORE_PATH"] = coreAssembly;
        string buildOutputDirectory = Path.GetDirectoryName(typeof(Vintagestory.API.Common.ICoreAPI).Assembly.Location)
            ?? Path.GetDirectoryName(coreAssembly)!;
        start.Environment["PHAROS_REMOTE_BUILD_PATH"] = buildOutputDirectory;
        if (client.GameInstallPath is { Length: > 0 } gamePath)
        {
            start.Environment["VINTAGE_STORY"] = gamePath;
        }

        return start;
    }

    private static void ValidateOptions(RemoteClientOptions options)
    {
        if (options.Client.BootMode != ClientBootMode.Engine)
        {
            throw new ArgumentException("A remote client must use ClientBootMode.Engine.", nameof(options));
        }

        if (options.FramesPerSecond is < 1 or > 240)
        {
            throw new ArgumentOutOfRangeException(nameof(options), options.FramesPerSecond, "Remote client frame rate must be between 1 and 240.");
        }

        long frameBytes = (long)options.Client.Width * options.Client.Height * 4;
        if (frameBytes > RemoteClientProtocol.MaximumFrameRgbaBytes)
        {
            throw new ArgumentException(
                $"Remote client captures are limited to {RemoteClientProtocol.MaximumFrameRgbaBytes:N0} RGBA bytes; choose a smaller window resolution.",
                nameof(options));
        }

        if (options.StartupTimeout <= TimeSpan.Zero || options.StartupTimeout > TimeSpan.FromMinutes(10))
        {
            throw new ArgumentOutOfRangeException(nameof(options), options.StartupTimeout, "Remote client startup timeout must be between zero and ten minutes.");
        }
    }

    private static HeadlessClientOptions CopyOptions(HeadlessClientOptions options, string dataPath) => new()
    {
        Width = options.Width,
        Height = options.Height,
        GameInstallPath = options.GameInstallPath,
        DataPath = dataPath,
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
        ModPaths = options.ModPaths,
        LoadBridge = options.LoadBridge,
    };

    internal static RemoteClientSettingsData? ToSettingsData(ClientSettingsProfile? profile)
    {
        if (profile == null) return null;
        if (string.IsNullOrWhiteSpace(profile.Name) || profile.Name.Length > 256)
            throw new ArgumentException("Remote client settings profile names must contain 1 to 256 characters.", nameof(profile));
        ArgumentNullException.ThrowIfNull(profile.Values);
        if (profile.Values.Count > 128)
            throw new ArgumentOutOfRangeException(nameof(profile), profile.Values.Count,
                "A remote client settings profile can contain at most 128 values.");

        Dictionary<string, JsonElement> values = new(StringComparer.OrdinalIgnoreCase);
        foreach ((string key, object value) in profile.Values)
        {
            if (string.IsNullOrWhiteSpace(key) || key.Length > 256)
                throw new ArgumentException("Remote client setting keys must contain 1 to 256 characters.", nameof(profile));
            values.Add(key, ToSettingElement(key, value));
        }

        return new RemoteClientSettingsData(profile.Name, values);
    }

    private static JsonElement ToSettingElement(string key, object value) => value switch
    {
        string text when text.Length <= RemoteClientProtocol.MaximumTextLength => JsonSerializer.SerializeToElement(text),
        string => throw new ArgumentOutOfRangeException(nameof(value),
            $"Remote client setting '{key}' exceeds {RemoteClientProtocol.MaximumTextLength} characters."),
        bool boolean => JsonSerializer.SerializeToElement(boolean),
        sbyte number => JsonSerializer.SerializeToElement((int)number),
        byte number => JsonSerializer.SerializeToElement((int)number),
        short number => JsonSerializer.SerializeToElement((int)number),
        ushort number => JsonSerializer.SerializeToElement((int)number),
        int number => JsonSerializer.SerializeToElement(number),
        uint number => JsonSerializer.SerializeToElement(number),
        long number => JsonSerializer.SerializeToElement(number),
        ulong number => JsonSerializer.SerializeToElement(number),
        float number when float.IsFinite(number) => JsonSerializer.SerializeToElement(number),
        double number when double.IsFinite(number) && Math.Abs(number) <= float.MaxValue => JsonSerializer.SerializeToElement(number),
        double => throw new ArgumentOutOfRangeException(nameof(value),
            $"Remote client setting '{key}' must fit within the finite Single range."),
        decimal number => JsonSerializer.SerializeToElement(number),
        _ => throw new ArgumentException(
            $"Remote client setting '{key}' must be a boolean, number or string value.", nameof(value)),
    };

    private static string LocateHost(string? candidate)
    {
        List<string> paths = [];
        if (!string.IsNullOrWhiteSpace(candidate)) paths.Add(candidate);
        if (Environment.GetEnvironmentVariable("PHAROS_CLIENT_HOST") is { Length: > 0 } fromEnvironment) paths.Add(fromEnvironment);
        string baseDirectory = AppContext.BaseDirectory;
        paths.Add(Path.Combine(baseDirectory, "pharos-client-host", "Zaldaryon.Pharos.ClientHost.dll"));
        paths.Add(Path.Combine(baseDirectory, "Zaldaryon.Pharos.ClientHost.dll"));

        string? result = paths.FirstOrDefault(File.Exists);
        return result == null
            ? throw new FileNotFoundException("The Pharos ClientHost asset was not found. Build the ClientHost project or use the Pharos package, which includes this host, or set PHAROS_CLIENT_HOST.")
            : Path.GetFullPath(result);
    }

    private static string? FindExecutable(string name)
    {
        string? path = Environment.GetEnvironmentVariable("PATH");
        if (string.IsNullOrEmpty(path)) return null;
        foreach (string directory in path.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            string candidate = Path.Combine(directory, name);
            if (File.Exists(candidate)) return candidate;
        }

        return null;
    }

    private static void EnqueueOutput(ConcurrentQueue<string> output, string? line)
    {
        if (line is not { Length: > 0 }) return;
        output.Enqueue(line.Length <= 4096 ? line : line[..4096]);
        while (output.Count > 256) output.TryDequeue(out _);
    }

    private static async Task StopProcessAsync(Process process)
    {
        if (process.HasExited) return;
        try
        {
            using CancellationTokenSource timeout = new(s_shutdownTimeout);
            await process.WaitForExitAsync(timeout.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            try { process.Kill(entireProcessTree: true); }
            catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception) { }
            try { await process.WaitForExitAsync().ConfigureAwait(false); }
            catch (InvalidOperationException) { }
        }
    }

    private static void TryDeleteDirectory(string path)
    {
        try { if (Directory.Exists(path)) Directory.Delete(path, recursive: true); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    private static string? Append(string? previous, string? next)
    {
        if (string.IsNullOrWhiteSpace(next)) return previous;
        return string.IsNullOrWhiteSpace(previous) ? next : previous + Environment.NewLine + next;
    }
}

/// <summary>Input injection methods for a <see cref="RemoteClient"/>.</summary>
public sealed class RemoteClientInput
{
    private readonly RemoteClient _client;
    internal RemoteClientInput(RemoteClient client) => _client = client;

    /// <summary>Injects a key down or up event by <see cref="VirtualKey"/> name.</summary>
    public Task KeyAsync(VirtualKey key, bool pressed, CancellationToken ct = default) =>
        _client.RequestAsync<bool>("input.key", new RemoteKeyData(key.ToString(), pressed), ct);

    /// <summary>Moves the pointer and sends a button down or up event.</summary>
    public Task MouseButtonAsync(VirtualMouseButton button, bool pressed, CancellationToken ct = default) =>
        _client.RequestAsync<bool>("input.mouse-button", new RemoteKeyData(button.ToString(), pressed), ct);

    /// <summary>Moves the pointer to an absolute screen coordinate.</summary>
    public Task MouseMoveAsync(int x, int y, CancellationToken ct = default) =>
        _client.RequestAsync<bool>("input.mouse-move", new RemotePointData(x, y), ct);

    /// <summary>Moves the pointer by a relative amount, as for a grabbed mouse.</summary>
    public Task MouseDeltaAsync(int deltaX, int deltaY, CancellationToken ct = default) =>
        _client.RequestAsync<bool>("input.mouse-delta", new RemotePointData(deltaX, deltaY), ct);

    /// <summary>Scrolls the mouse wheel by the given amount.</summary>
    public Task ScrollAsync(int amount, CancellationToken ct = default) =>
        _client.RequestAsync<bool>("input.scroll", new RemotePointData(amount, 0), ct);

    /// <summary>Clicks at a screen coordinate.</summary>
    public Task ClickAsync(int x, int y, CancellationToken ct = default) =>
        _client.RequestAsync<bool>("input.click", new RemoteUiActionData("", "", null, x, y), ct);

    /// <summary>Types text into the focused control.</summary>
    public Task TypeTextAsync(string text, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (text.Length > RemoteClientProtocol.MaximumTextLength) throw new ArgumentOutOfRangeException(nameof(text));
        return _client.RequestAsync<bool>("input.type-text", new { text }, ct);
    }
}

/// <summary>Movement and interaction controls for a <see cref="RemoteClient"/>.</summary>
public sealed class RemoteClientControls
{
    private readonly RemoteClient _client;
    internal RemoteClientControls(RemoteClient client) => _client = client;

    /// <summary>Presses or releases a player control.</summary>
    public Task SetAsync(PlayerAction action, bool pressed, CancellationToken ct = default) =>
        _client.RequestAsync<bool>("controls.set", new RemoteControlData(action.ToString(), pressed), ct);

    /// <summary>Releases every player control currently held by the remote client.</summary>
    public Task ReleaseAllAsync(CancellationToken ct = default) => _client.RequestAsync<bool>("controls.release-all", new { }, ct);
}

/// <summary>Block queries for a <see cref="RemoteClient"/>.</summary>
public sealed class RemoteClientBlocks
{
    private readonly RemoteClient _client;
    internal RemoteClientBlocks(RemoteClient client) => _client = client;

    /// <summary>Reads the block visible to the remote client at a world coordinate.</summary>
    public Task<RemoteBlockSnapshot> GetAsync(int x, int y, int z, CancellationToken ct = default) =>
        _client.RequestAsync<RemoteBlockSnapshot>("blocks.get", new RemoteBlockData(x, y, z), ct);
}

/// <summary>UI inspection and interaction methods for a <see cref="RemoteClient"/>.</summary>
public sealed class RemoteClientUi
{
    private readonly RemoteClient _client;
    internal RemoteClientUi(RemoteClient client) => _client = client;

    /// <summary>Reads open dialogs, HUD names and current dialog layouts.</summary>
    public Task<GuiSnapshot> SnapshotAsync(CancellationToken ct = default) => _client.RequestAsync<GuiSnapshot>("ui.snapshot", new { }, ct);

    /// <summary>Reads the layout for a dialog by name or type.</summary>
    public Task<DialogLayout> LayoutAsync(string nameOrType, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(nameOrType);
        return _client.RequestAsync<DialogLayout>("ui.layout", new { nameOrType }, ct);
    }

    /// <summary>Clicks a named element in a dialog.</summary>
    public Task ClickAsync(string nameOrType, string elementKey, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(nameOrType);
        ArgumentException.ThrowIfNullOrWhiteSpace(elementKey);
        return _client.RequestAsync<bool>("ui.click", new { nameOrType, elementKey }, ct);
    }

    /// <summary>Types text into a named element in a dialog.</summary>
    public Task TypeIntoAsync(string nameOrType, string elementKey, string text, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(nameOrType);
        ArgumentException.ThrowIfNullOrWhiteSpace(elementKey);
        ArgumentNullException.ThrowIfNull(text);
        if (text.Length > RemoteClientProtocol.MaximumTextLength) throw new ArgumentOutOfRangeException(nameof(text));
        return _client.RequestAsync<bool>("ui.type", new { nameOrType, elementKey, text }, ct);
    }
}

/// <summary>HUD readback for a <see cref="RemoteClient"/>.</summary>
public sealed class RemoteClientHud
{
    private readonly RemoteClient _client;
    internal RemoteClientHud(RemoteClient client) => _client = client;

    /// <summary>Reads the active HUD element names.</summary>
    public async Task<IReadOnlyList<string>> ElementsAsync(CancellationToken ct = default) =>
        (await _client.SnapshotAsync(ct).ConfigureAwait(false)).HudElements;
}

/// <summary>Entity render state for a <see cref="RemoteClient"/>.</summary>
public sealed class RemoteClientEntities
{
    private readonly RemoteClient _client;
    internal RemoteClientEntities(RemoteClient client) => _client = client;

    /// <summary>Reads active animations for one entity.</summary>
    public Task<IReadOnlyList<Inspection.AnimationSnapshot>> AnimationsAsync(long entityId, CancellationToken ct = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(entityId);
        return _client.RequestAsync<IReadOnlyList<Inspection.AnimationSnapshot>>(
            "entities.animations", new RemoteAnimationData(entityId, ""), ct);
    }
}

/// <summary>Mod-channel messages for a <see cref="RemoteClient"/>.</summary>
public sealed class RemoteClientModNetwork
{
    private readonly RemoteClient _client;
    internal RemoteClientModNetwork(RemoteClient client) => _client = client;

    /// <summary>Reads the messages recorded on the remote client.</summary>
    public Task<IReadOnlyList<ModMessage>> MessagesAsync(string? channel = null, CancellationToken ct = default) =>
        _client.RequestAsync<IReadOnlyList<ModMessage>>("mod-network.messages", new { channel }, ct);

    /// <summary>Reads messages the remote client's registered handlers received.</summary>
    public async Task<IReadOnlyList<ModMessage>> ReceivedAsync(string? channel = null, CancellationToken ct = default) =>
        (await MessagesAsync(channel, ct).ConfigureAwait(false))
            .Where(message => message.Direction == ModMessageDirection.Received)
            .ToArray();
}

/// <summary>Sound readback for a <see cref="RemoteClient"/>.</summary>
public sealed class RemoteClientSounds
{
    private readonly RemoteClient _client;
    internal RemoteClientSounds(RemoteClient client) => _client = client;

    /// <summary>Reads sounds created and started by the remote client.</summary>
    public Task<RemoteSoundSnapshot> SnapshotAsync(CancellationToken ct = default) =>
        _client.RequestAsync<RemoteSoundSnapshot>("sounds.snapshot", new { }, ct);
}

/// <summary>Log readback for a <see cref="RemoteClient"/>.</summary>
public sealed class RemoteClientLogs
{
    private readonly RemoteClient _client;
    internal RemoteClientLogs(RemoteClient client) => _client = client;

    /// <summary>Reads up to the latest 512 remote log entries; individual messages are capped at 4096 characters.</summary>
    public Task<IReadOnlyList<LogEntry>> EntriesAsync(CancellationToken ct = default) =>
        _client.RequestAsync<IReadOnlyList<LogEntry>>("logs.entries", new { }, ct);
}

/// <summary>A block id and code read from the remote client's world.</summary>
public sealed record RemoteBlockSnapshot(int BlockId, string Code);

/// <summary>Created and started sounds observed by the remote client.</summary>
public sealed record RemoteSoundSnapshot(IReadOnlyList<RemoteSound> Created, IReadOnlyList<RemoteSound> Started);

/// <summary>A sound event with process-neutral position and category values.</summary>
public sealed record RemoteSound(string Location, float? X, float? Y, float? Z, float Volume, float Range, string Type, bool Loop, long Sequence)
{
    internal static RemoteSound From(RecordedSound sound) => new(
        sound.Location,
        sound.Position?.X,
        sound.Position?.Y,
        sound.Position?.Z,
        sound.Volume,
        sound.Range,
        sound.Type.ToString(),
        sound.Loop,
        sound.Sequence);
}

internal sealed record RemoteFrameData(byte[] RawRgba, int Width, int Height);
