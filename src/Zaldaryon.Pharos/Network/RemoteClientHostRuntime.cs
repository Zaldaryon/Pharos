using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Zaldaryon.Pharos.Audio;
using Zaldaryon.Pharos.Bootstrap;
using Zaldaryon.Pharos.Core;
using Zaldaryon.Pharos.Input;
using Zaldaryon.Pharos.Player;
using Zaldaryon.Pharos.Platform;
using Zaldaryon.Pharos.Reporting;
using Zaldaryon.Pharos.Server;
using Zaldaryon.Pharos.UI;

namespace Zaldaryon.Pharos.Network;

/// <summary>Entry point invoked by the package's small ClientHost executable.</summary>
public static class RemoteClientHostRuntime
{
    internal const int MaximumLoggedEntries = 512;
    internal const int MaximumLogMessageLength = 2048;

    /// <summary>Runs one remote client until the parent sends a shutdown request.</summary>
    public static async Task<int> RunAsync(Stream stream, string expectedHandshake)
    {
        ArgumentNullException.ThrowIfNull(stream);
        ArgumentException.ThrowIfNullOrWhiteSpace(expectedHandshake);

        SemaphoreSlim writeGate = new(1, 1);
        CancellationTokenSource lifetime = new();
        ConcurrentDictionary<long, RemoteWaitOperation> waits = new();
        List<Task> waitCompletionTasks = [];
        HeadlessClient? client = null;
        IDisposable? settingsRestore = null;
        RemoteServerSession? session = null;
        Task? frameLoop = null;
        Exception? frameLoopError = null;
        long startupRequestId = 1;
        bool initialized = false;
        try
        {
            RemoteRpcEnvelope initialization = await RemoteClientProtocol.ReadAsync(stream, lifetime.Token).ConfigureAwait(false);
            startupRequestId = initialization.Id;
            if (initialization.Type != "request" || initialization.Id <= 0 || initialization.Method != "initialize")
            {
                throw new InvalidDataException("The first remote-client message must initialize the host.");
            }

            RemoteClientStartData start = RemoteClientProtocol.Deserialize<RemoteClientStartData>(initialization.Payload);
            if (!FixedTimeEquals(start.Handshake, expectedHandshake))
            {
                await WriteErrorAsync(stream, writeGate, initialization.Id, "The remote-client handshake token did not match.").ConfigureAwait(false);
                return 2;
            }

            if (start.Port is < 1 or > 65535 || start.FramesPerSecond is < 1 or > 240
                || start.StartupTimeoutMilliseconds is < 1 or > 600_000)
            {
                await WriteErrorAsync(stream, writeGate, initialization.Id, "The remote-client startup options were invalid.").ConfigureAwait(false);
                return 2;
            }

            ValidateClientOptions(start.Client);
            HeadlessPlatformResolver.Initialize(
                start.Client,
                Environment.GetEnvironmentVariable("PHAROS_REMOTE_BUILD_PATH"));
            client = HeadlessClientBootstrap.Boot(start.Client);
            if (start.Settings is { } settings)
            {
                settingsRestore = client.Settings.Apply(new ClientSettingsProfile(settings.Name, ReadSettings(settings)));
            }

            ClientAuth auth = start.SessionKey is { Length: > 0 } sessionKey
                ? ClientAuth.Online(start.PlayerName, start.PlayerUid, sessionKey, start.SessionSignature ?? "")
                : ClientAuth.Offline(start.PlayerName);

            session = client.ConnectRemote(start.Host, start.Port, auth);
            using (CancellationTokenSource startup = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token))
            {
                startup.CancelAfter(TimeSpan.FromMilliseconds(start.StartupTimeoutMilliseconds));
                bool joined = await session.WaitForPlayerJoinedAsync(
                    TimeSpan.FromMilliseconds(start.StartupTimeoutMilliseconds), startup.Token).ConfigureAwait(false);
                if (!joined)
                {
                    string reason = session.DisconnectReason ?? "the server did not finish the join";
                    throw new TimeoutException($"Remote client '{start.PlayerName}' could not join {start.Host}:{start.Port}: {reason}.");
                }
            }

            await WriteResultAsync(stream, writeGate, initialization.Id, true).ConfigureAwait(false);
            initialized = true;
            frameLoop = Task.Run(() => FrameLoopAsync(client, session, start.FramesPerSecond, waits, lifetime.Token));
            while (!lifetime.IsCancellationRequested)
            {
                RemoteRpcEnvelope request;
                try
                {
                    Task<RemoteRpcEnvelope> read = RemoteClientProtocol.ReadAsync(stream, lifetime.Token);
                    if (await Task.WhenAny(read, frameLoop).ConfigureAwait(false) == frameLoop)
                    {
                        try { await frameLoop.ConfigureAwait(false); }
                        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
                        catch (Exception ex) { frameLoopError = ex; }
                        if (!lifetime.IsCancellationRequested)
                        {
                            throw new InvalidOperationException("The remote client frame loop stopped unexpectedly.", frameLoopError);
                        }

                        break;
                    }

                    request = await read.ConfigureAwait(false);
                }
                catch (EndOfStreamException)
                {
                    break;
                }

                if (request.Type == "cancel")
                {
                    if (long.TryParse(request.Method, System.Globalization.NumberStyles.None,
                        System.Globalization.CultureInfo.InvariantCulture, out long waitId)
                        && waits.TryGetValue(waitId, out RemoteWaitOperation? wait))
                    {
                        wait.Cancel();
                    }

                    continue;
                }

                if (request.Type != "request" || request.Id <= 0 || request.Method == null)
                {
                    throw new InvalidDataException("The remote-client request envelope was invalid.");
                }

                if (request.Method == "wait")
                {
                    try
                    {
                        RemoteWaitOperation wait = new(request.Id, RemoteClientProtocol.Deserialize<RemoteWaitData>(request.Payload), client);
                        if (!waits.TryAdd(request.Id, wait)) throw new InvalidDataException("A remote-client wait id was reused.");
                        waitCompletionTasks.RemoveAll(task => task.IsCompleted);
                        waitCompletionTasks.Add(CompleteWaitAsync(stream, writeGate, wait, waits, lifetime.Token));
                    }
                    catch (Exception ex)
                    {
                        await WriteErrorAsync(stream, writeGate, request.Id, SafeMessage(ex)).ConfigureAwait(false);
                    }

                    continue;
                }

                if (request.Method == "shutdown")
                {
                    await WriteResultAsync(stream, writeGate, request.Id, true).ConfigureAwait(false);
                    lifetime.Cancel();
                    break;
                }

                try
                {
                    JsonElement result = await DispatchAsync(client, request.Method, request.Payload).ConfigureAwait(false);
                    await WriteResultElementAsync(stream, writeGate, request.Id, result).ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    await WriteErrorAsync(stream, writeGate, request.Id, SafeMessage(ex)).ConfigureAwait(false);
                }
            }

            lifetime.Cancel();
            foreach (RemoteWaitOperation wait in waits.Values) wait.Cancel();
            if (frameLoop != null)
            {
                try { await frameLoop.ConfigureAwait(false); }
                catch (OperationCanceledException) { }
                catch (Exception ex) { frameLoopError = ex; }
            }

            try { await Task.WhenAll(waitCompletionTasks).ConfigureAwait(false); }
            catch (Exception ex) { frameLoopError ??= ex; }

            try { session.Dispose(); }
            catch (Exception ex) { frameLoopError ??= ex; }
            try { settingsRestore?.Dispose(); }
            catch (Exception ex) { frameLoopError ??= ex; }
            try { client.Dispose(); }
            catch (Exception ex) { frameLoopError ??= ex; }
            client = null;
            session = null;
            return frameLoopError == null ? 0 : 3;
        }
        catch (Exception ex)
        {
            lifetime.Cancel();
            foreach (RemoteWaitOperation wait in waits.Values) wait.Cancel();
            if (frameLoop != null)
            {
                try { await frameLoop.ConfigureAwait(false); }
                catch (OperationCanceledException) { }
                catch (Exception frameError) { frameLoopError ??= frameError; }
            }

            try { await Task.WhenAll(waitCompletionTasks).ConfigureAwait(false); }
            catch (Exception waitError) { frameLoopError ??= waitError; }

            if (session != null)
            {
                try { session.Dispose(); }
                catch { }
            }

            if (client != null)
            {
                try { settingsRestore?.Dispose(); }
                catch { }
                try { client.Dispose(); }
                catch { }
            }

            try
            {
                if (stream.CanWrite && !lifetime.IsCancellationRequested && !initialized)
                {
                    await WriteErrorAsync(stream, writeGate, startupRequestId, SafeMessage(ex)).ConfigureAwait(false);
                }
            }
            catch { }

            Console.Error.WriteLine(ex);
            return 1;
        }
        finally
        {
            lifetime.Cancel();
            foreach (RemoteWaitOperation wait in waits.Values) wait.Cancel();
            try { await Task.WhenAll(waitCompletionTasks).ConfigureAwait(false); }
            catch { }
            lifetime.Dispose();
            writeGate.Dispose();
        }
    }

    private static async Task FrameLoopAsync(
        HeadlessClient client,
        RemoteServerSession session,
        int framesPerSecond,
        ConcurrentDictionary<long, RemoteWaitOperation> waits,
        CancellationToken ct)
    {
        using PeriodicTimer timer = new(TimeSpan.FromSeconds(1d / framesPerSecond));
        while (await timer.WaitForNextTickAsync(ct).ConfigureAwait(false))
        {
            await session.StepAsync(ct: ct).ConfigureAwait(false);
            long frame = client.FrameController.TotalFrames;

            // One owner evaluates conditions after each completed frame. RPC handlers marshal
            // changes and captures to this same engine thread and never render directly.
            client.RunOnClientThread(() =>
            {
                foreach (RemoteWaitOperation wait in waits.Values)
                {
                    wait.Check(client, frame);
                }
            });
        }
    }

    private static async Task CompleteWaitAsync(
        Stream stream,
        SemaphoreSlim writeGate,
        RemoteWaitOperation wait,
        ConcurrentDictionary<long, RemoteWaitOperation> waits,
        CancellationToken hostToken)
    {
        try
        {
            RemoteWaitResult result = await wait.Completion.Task
                .WaitAsync(wait.Cancellation.Token)
                .WaitAsync(hostToken)
                .ConfigureAwait(false);
            await WriteResultAsync(stream, writeGate, wait.Id, result).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            try { await WriteErrorAsync(stream, writeGate, wait.Id, "The remote wait was cancelled.").ConfigureAwait(false); }
            catch (Exception ex) when (ex is IOException or ObjectDisposedException) { }
        }
        catch (Exception ex)
        {
            try { await WriteErrorAsync(stream, writeGate, wait.Id, SafeMessage(ex)).ConfigureAwait(false); }
            catch (Exception writeError) when (writeError is IOException or ObjectDisposedException) { }
        }
        finally
        {
            waits.TryRemove(wait.Id, out _);
            wait.Dispose();
        }
    }

    private static async Task<JsonElement> DispatchAsync(
        HeadlessClient client,
        string method,
        JsonElement? payload)
    {
        switch (method)
        {
            case "snapshot":
            {
                RemoteClientSnapshot snapshot = client.RunOnClientThread(() =>
                {
                    GuiSnapshot gui = client.Gui.Snapshot();
                    return new RemoteClientSnapshot(
                        client.FrameController.TotalFrames,
                        gui.OpenDialogs,
                        gui.HudElements,
                        client.Sounds.Created.Count,
                        client.Sounds.Started.Count,
                        client.ModNetwork.Messages().Count,
                        client.IsJoined);
                });
                return RemoteClientProtocol.ToElement(snapshot);
            }
            case "frame.capture":
            {
                FramebufferSnapshot frame = client.CaptureFrame();
                return RemoteClientProtocol.ToElement(new RemoteFrameData(frame.RawRgba, frame.Width, frame.Height));
            }
            case "blocks.get":
            {
                RemoteBlockData position = RemoteClientProtocol.Deserialize<RemoteBlockData>(payload);
                RemoteBlockSnapshot block = client.RunOnClientThread(() =>
                {
                    Vintagestory.API.MathTools.BlockPos pos = new(position.X, position.Y, position.Z);
                    Vintagestory.API.Common.Block value = client.Client.World.BlockAccessor.GetBlock(pos);
                    return new RemoteBlockSnapshot(value.BlockId, value.Code?.ToString() ?? "");
                });
                return RemoteClientProtocol.ToElement(block);
            }
            case "entities.animations":
            {
                RemoteAnimationData query = RemoteClientProtocol.Deserialize<RemoteAnimationData>(payload);
                if (query.EntityId <= 0) throw new ArgumentOutOfRangeException(nameof(query.EntityId));
                return RemoteClientProtocol.ToElement(client.Entities.Animations(query.EntityId));
            }
            case "ui.snapshot":
                return RemoteClientProtocol.ToElement(client.RunOnClientThread(client.Gui.Snapshot));
            case "ui.layout":
            {
                string name = RequiredString(payload, "nameOrType");
                DialogLayout layout = client.RunOnClientThread(() => client.Ui?.Layout(name)
                    ?? throw new InvalidOperationException("The remote client has no engine-mode UI."));
                return RemoteClientProtocol.ToElement(layout);
            }
            case "ui.click":
            {
                (string name, string element) = TwoStrings(payload, "nameOrType", "elementKey");
                client.RunOnClientThread(() => (client.Ui ?? throw new InvalidOperationException("The remote client has no engine-mode UI.")).Click(name, element));
                return RemoteClientProtocol.ToElement(true);
            }
            case "ui.type":
            {
                (string name, string element) = TwoStrings(payload, "nameOrType", "elementKey");
                string text = RequiredString(payload, "text");
                ValidateText(text);
                client.RunOnClientThread(() => (client.Ui ?? throw new InvalidOperationException("The remote client has no engine-mode UI.")).TypeInto(name, element, text));
                return RemoteClientProtocol.ToElement(true);
            }
            case "input.key":
            {
                RemoteKeyData data = RemoteClientProtocol.Deserialize<RemoteKeyData>(payload);
                if (!Enum.TryParse(data.Key, ignoreCase: true, out VirtualKey key) || !Enum.IsDefined(key))
                    throw new ArgumentException($"Unknown virtual key '{data.Key}'.");
                client.RunOnClientThread(() => client.Input.InjectKey(key, data.Pressed));
                return RemoteClientProtocol.ToElement(true);
            }
            case "input.mouse-button":
            {
                RemoteKeyData data = RemoteClientProtocol.Deserialize<RemoteKeyData>(payload);
                if (!Enum.TryParse(data.Key, ignoreCase: true, out VirtualMouseButton button) || !Enum.IsDefined(button))
                    throw new ArgumentException($"Unknown mouse button '{data.Key}'.");
                client.RunOnClientThread(() => client.Input.InjectMouseButton(button, data.Pressed));
                return RemoteClientProtocol.ToElement(true);
            }
            case "input.mouse-move":
            case "input.mouse-delta":
            {
                RemotePointData point = RemoteClientProtocol.Deserialize<RemotePointData>(payload);
                ValidatePointerValue(point.X);
                ValidatePointerValue(point.Y);
                client.RunOnClientThread(() =>
                {
                    if (method == "input.mouse-move") client.Input.InjectMouseMove(point.X, point.Y);
                    else client.Input.InjectMouseDelta(point.X, point.Y);
                });
                return RemoteClientProtocol.ToElement(true);
            }
            case "input.scroll":
            {
                RemotePointData point = RemoteClientProtocol.Deserialize<RemotePointData>(payload);
                if (point.X is < -10_000 or > 10_000) throw new ArgumentOutOfRangeException(nameof(point.X));
                client.RunOnClientThread(() => client.Input.InjectScroll(point.X));
                return RemoteClientProtocol.ToElement(true);
            }
            case "input.click":
            {
                RemoteUiActionData data = RemoteClientProtocol.Deserialize<RemoteUiActionData>(payload);
                client.RunOnClientThread(() => client.Input.Click(data.X, data.Y));
                return RemoteClientProtocol.ToElement(true);
            }
            case "input.type-text":
            {
                string text = RequiredString(payload, "text");
                ValidateText(text);
                client.RunOnClientThread(() => client.Input.TypeText(text));
                return RemoteClientProtocol.ToElement(true);
            }
            case "controls.set":
            {
                RemoteControlData data = RemoteClientProtocol.Deserialize<RemoteControlData>(payload);
                if (!Enum.TryParse(data.Action, ignoreCase: true, out PlayerAction action) || !Enum.IsDefined(action))
                    throw new ArgumentException($"Unknown player action '{data.Action}'.");
                client.RunOnClientThread(() =>
                {
                    if (data.Pressed) client.Controls.Press(action);
                    else client.Controls.Release(action);
                });
                return RemoteClientProtocol.ToElement(true);
            }
            case "controls.release-all":
                client.RunOnClientThread(client.Controls.ReleaseAll);
                return RemoteClientProtocol.ToElement(true);
            case "mod-network.messages":
            {
                string? channel = OptionalString(payload, "channel");
                IReadOnlyList<ModMessage> messages = client.ModNetwork.Messages(channel).TakeLast(1000).ToArray();
                return RemoteClientProtocol.ToElement(messages);
            }
            case "sounds.snapshot":
            {
                RemoteSoundSnapshot sounds = client.RunOnClientThread(() => new RemoteSoundSnapshot(
                    client.Sounds.Created.TakeLast(1000).Select(RemoteSound.From).ToArray(),
                    client.Sounds.Started.TakeLast(1000).Select(RemoteSound.From).ToArray()));
                return RemoteClientProtocol.ToElement(sounds);
            }
            case "logs.entries":
                return RemoteClientProtocol.ToElement(BoundedLogs(client.Logs.Entries, MaximumLoggedEntries));
            case "script.run":
            {
                RemoteScriptData script = RemoteClientProtocol.Deserialize<RemoteScriptData>(payload);
                if (script.Commands.Count > RemoteClientProtocol.MaximumScriptCommands)
                    throw new ArgumentOutOfRangeException(nameof(script), "The remote script contains too many commands.");
                client.RunOnClientThread(() =>
                {
                    foreach (RemoteCommandData command in script.Commands) RunCommand(client, command);
                });
                return RemoteClientProtocol.ToElement(true);
            }
            case "artifacts.capture":
            {
                FramebufferSnapshot? frame = null;
                try { frame = client.CaptureFrame(); }
                catch (Exception ex) when (ex is InvalidOperationException or ObjectDisposedException or IOException) { }
                RemoteArtifactData artifacts = new(
                    frame?.RawRgba,
                    frame?.Width ?? 0,
                    frame?.Height ?? 0,
                    [],
                    null);
                return RemoteClientProtocol.ToElement(artifacts);
            }
            default:
                throw new InvalidOperationException($"Remote client operation '{method}' is not allowed.");
        }
    }

    private static void RunCommand(HeadlessClient client, RemoteCommandData command)
    {
        if (command.Value?.Length > RemoteClientProtocol.MaximumTextLength)
            throw new ArgumentOutOfRangeException(nameof(command), "A remote script value was too long.");
        switch (command.Kind)
        {
            case "click":
                client.Input.Click(command.X, command.Y);
                break;
            case "type-text":
                client.Input.TypeText(command.Value ?? "");
                break;
            case "mouse-delta":
                ValidatePointerValue(command.X);
                ValidatePointerValue(command.Y);
                client.Input.InjectMouseDelta(command.X, command.Y);
                break;
            case "scroll":
                if (command.X is < -10_000 or > 10_000) throw new ArgumentOutOfRangeException(nameof(command.X));
                client.Input.InjectScroll(command.X);
                break;
            case "control":
                if (!Enum.TryParse(command.Value, ignoreCase: true, out PlayerAction action) || !Enum.IsDefined(action))
                    throw new ArgumentException($"Unknown player action '{command.Value}'.");
                if (command.Pressed) client.Controls.Press(action);
                else client.Controls.Release(action);
                break;
            case "key":
                if (!Enum.TryParse(command.Value, ignoreCase: true, out VirtualKey key) || !Enum.IsDefined(key))
                    throw new ArgumentException($"Unknown virtual key '{command.Value}'.");
                client.Input.InjectKey(key, command.Pressed);
                break;
            default:
                throw new InvalidOperationException($"Remote script command '{command.Kind}' is not allowed.");
        }
    }

    private static async Task WriteResultAsync<T>(Stream stream, SemaphoreSlim writeGate, long id, T result) =>
        await RemoteClientProtocol.WriteAsync(stream, new RemoteRpcEnvelope
        {
            Type = "response",
            Id = id,
            Result = RemoteClientProtocol.ToElement(result),
        }, writeGate, CancellationToken.None).ConfigureAwait(false);

    private static Task WriteResultElementAsync(Stream stream, SemaphoreSlim writeGate, long id, JsonElement result) =>
        RemoteClientProtocol.WriteAsync(stream, new RemoteRpcEnvelope
        {
            Type = "response",
            Id = id,
            Result = result,
        }, writeGate, CancellationToken.None);

    private static Task WriteErrorAsync(Stream stream, SemaphoreSlim writeGate, long id, string message) =>
        RemoteClientProtocol.WriteAsync(stream, new RemoteRpcEnvelope
        {
            Type = "response",
            Id = id,
            Error = message.Length <= 4096 ? message : message[..4096],
        }, writeGate, CancellationToken.None);

    private static string RequiredString(JsonElement? payload, string name)
    {
        string? value = RemoteClientProtocol.Deserialize<JsonElement>(payload).TryGetProperty(name, out JsonElement property)
            && property.ValueKind == JsonValueKind.String
            ? property.GetString()
            : null;
        ArgumentException.ThrowIfNullOrWhiteSpace(value);
        return value;
    }

    private static string? OptionalString(JsonElement? payload, string name)
    {
        JsonElement data = RemoteClientProtocol.Deserialize<JsonElement>(payload);
        return data.TryGetProperty(name, out JsonElement property) && property.ValueKind == JsonValueKind.String
            ? property.GetString()
            : null;
    }

    private static (string First, string Second) TwoStrings(JsonElement? payload, string firstName, string secondName) =>
        (RequiredString(payload, firstName), RequiredString(payload, secondName));

    private static void ValidateText(string value)
    {
        if (value.Length > RemoteClientProtocol.MaximumTextLength)
            throw new ArgumentOutOfRangeException(nameof(value), "Remote input text exceeded the maximum length.");
    }

    private static void ValidatePointerValue(int value)
    {
        if (value is < -100_000 or > 100_000)
            throw new ArgumentOutOfRangeException(nameof(value), "Remote pointer coordinates and deltas are limited to 100,000 pixels.");
    }

    private static void ValidateClientOptions(HeadlessClientOptions options)
    {
        if (options.BootMode != ClientBootMode.Engine) throw new InvalidDataException("Remote clients require engine boot mode.");
        if (options.Width is < 320 or > 7680 || options.Height is < 240 or > 4320)
            throw new InvalidDataException("Remote client window dimensions are outside the supported range.");
        long frameBytes = (long)options.Width * options.Height * 4;
        if (frameBytes > RemoteClientProtocol.MaximumFrameRgbaBytes)
        {
            throw new InvalidDataException(
                $"Remote client captures are limited to {RemoteClientProtocol.MaximumFrameRgbaBytes:N0} RGBA bytes; choose a smaller window resolution.");
        }
        if (options.ModPaths.Count > 128 || options.ModPaths.Any(string.IsNullOrWhiteSpace))
            throw new InvalidDataException("Remote client mod path configuration is invalid.");
        if (options.DataPath is not { Length: > 0 } dataPath || !Path.IsPathFullyQualified(dataPath))
            throw new InvalidDataException("Remote client data path must be an absolute path.");
    }

    internal static IReadOnlyDictionary<string, object> ReadSettings(RemoteClientSettingsData settings)
    {
        if (settings.Values.Count > 128 || string.IsNullOrWhiteSpace(settings.Name) || settings.Name.Length > 256)
            throw new InvalidDataException("Remote client settings profile is outside the supported limits.");

        Dictionary<string, object> values = new(StringComparer.OrdinalIgnoreCase);
        foreach ((string key, JsonElement value) in settings.Values)
        {
            if (string.IsNullOrWhiteSpace(key) || key.Length > 256)
                throw new InvalidDataException("Remote client setting keys must contain at most 256 characters.");

            object parsed = value.ValueKind switch
            {
                JsonValueKind.String when value.GetString() is { Length: <= RemoteClientProtocol.MaximumTextLength } text => text,
                JsonValueKind.True => true,
                JsonValueKind.False => false,
                JsonValueKind.Number when value.TryGetInt32(out int integer) => integer,
                JsonValueKind.Number when value.TryGetInt64(out long longInteger) => longInteger,
                JsonValueKind.Number when value.TryGetUInt64(out ulong unsignedInteger) => unsignedInteger,
                JsonValueKind.Number when value.TryGetDecimal(out decimal decimalNumber) => decimalNumber,
                JsonValueKind.Number when value.TryGetDouble(out double number)
                    && double.IsFinite(number) && Math.Abs(number) <= float.MaxValue => number,
                _ => throw new InvalidDataException($"Remote setting '{key}' must be an integer, number, boolean or string."),
            };
            values.Add(key, parsed);
        }

        return values;
    }

    private static bool FixedTimeEquals(string actual, string expected)
    {
        byte[] actualBytes = Encoding.ASCII.GetBytes(actual);
        byte[] expectedBytes = Encoding.ASCII.GetBytes(expected);
        return actualBytes.Length == expectedBytes.Length && CryptographicOperations.FixedTimeEquals(actualBytes, expectedBytes);
    }

    private static string SafeMessage(Exception ex) => ex is JsonException or InvalidDataException
        ? ex.Message
        : $"{ex.GetType().Name}: {ex.Message}";

    internal static IReadOnlyList<LogEntry> BoundedLogs(IReadOnlyList<LogEntry> entries, int maximum)
    {
        return entries.TakeLast(maximum)
            .Select(entry => entry.Message.Length <= MaximumLogMessageLength
                ? entry
                : entry with { Message = entry.Message[..MaximumLogMessageLength] })
            .ToArray();
    }

    private sealed class RemoteWaitOperation : IDisposable
    {
        private readonly long _startFrame;
        private readonly RemoteClientCondition _condition;
        private int _cancelled;

        public RemoteWaitOperation(long id, RemoteWaitData data, HeadlessClient client)
        {
            if (data.MaxFrames is < 1 or > RemoteClientProtocol.MaximumWaitFrames)
                throw new ArgumentOutOfRangeException(nameof(data.MaxFrames));

            Id = id;
            _startFrame = client.FrameController.TotalFrames;
            _condition = RemoteClientCondition.FromWire(data.Condition);
            ValidateCondition(_condition);
            Cancellation = new CancellationTokenSource();
            Completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
            MaxFrames = data.MaxFrames;
        }

        public long Id { get; }
        public int MaxFrames { get; }
        public CancellationTokenSource Cancellation { get; }
        public TaskCompletionSource<RemoteWaitResult> Completion { get; }

        public void Cancel()
        {
            Interlocked.Exchange(ref _cancelled, 1);
            try { Cancellation.Cancel(); }
            catch (ObjectDisposedException) { }
        }

        public void Check(HeadlessClient client, long frame)
        {
            if (Completion.Task.IsCompleted || Volatile.Read(ref _cancelled) != 0) return;
            bool matched = Evaluate(client, _condition);
            if (matched)
            {
                Completion.TrySetResult(new RemoteWaitResult(true, frame));
            }
            else if (frame - _startFrame >= MaxFrames)
            {
                Completion.TrySetResult(new RemoteWaitResult(false, frame));
            }
        }

        public void Dispose() => Cancellation.Dispose();
    }

    private static bool Evaluate(HeadlessClient client, RemoteClientCondition condition) => condition.Kind switch
    {
        "animation-active" => client.Entities.Animations(condition.EntityId!.Value)
            .Any(animation => animation.Active && string.Equals(animation.Code, condition.Value, StringComparison.OrdinalIgnoreCase)),
        "dialog-open" => client.Gui.Snapshot().OpenDialogs
            .Any(name => string.Equals(name, condition.Value, StringComparison.OrdinalIgnoreCase)),
        "hud-active" => client.Gui.Snapshot().HudElements
            .Any(name => string.Equals(name, condition.Value, StringComparison.OrdinalIgnoreCase)),
        "mod-message-received" => client.ModNetwork.Messages()
            .Any(message => message.Direction == ModMessageDirection.Received
                && string.Equals(message.Channel, condition.Value, StringComparison.Ordinal)),
        "sound-started" => client.Sounds.WasPlayed(condition.Value!),
        _ => throw new InvalidDataException($"Remote condition '{condition.Kind}' is not allowed."),
    };

    private static void ValidateCondition(RemoteClientCondition condition)
    {
        if (condition.Value is { Length: > RemoteClientProtocol.MaximumTextLength })
            throw new InvalidDataException("Remote condition text exceeded the maximum length.");
        if (condition.Kind == "animation-active" && (condition.EntityId is not > 0 || string.IsNullOrWhiteSpace(condition.Value)))
            throw new InvalidDataException("Animation conditions need a positive entity id and animation code.");
        if (condition.Kind is not ("animation-active" or "dialog-open" or "hud-active" or "mod-message-received" or "sound-started"))
            throw new InvalidDataException($"Remote condition '{condition.Kind}' is not allowed.");
    }
}
