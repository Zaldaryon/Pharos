using System.Text.Json;
using Zaldaryon.Pharos.Core;

namespace Zaldaryon.Pharos.Network;

/// <summary>Options for a second engine-mode client running in an isolated process.</summary>
public sealed record RemoteClientOptions
{
    /// <summary>The engine-mode client options. Its data folder is made unique when omitted.</summary>
    public Bootstrap.HeadlessClientOptions Client { get; init; } = new()
    {
        BootMode = Bootstrap.ClientBootMode.Engine,
    };

    /// <summary>Per-client settings to apply inside the child process before it joins.</summary>
    public ClientSettingsProfile? Settings { get; init; }

    /// <summary>Path to the packaged client-host assembly. Usually found automatically.</summary>
    public string? ClientHostPath { get; init; }

    /// <summary>Maximum time to boot, join the server, and complete the host handshake.</summary>
    public TimeSpan StartupTimeout { get; init; } = TimeSpan.FromMinutes(2);

    /// <summary>Target frame rate for the independently running remote client.</summary>
    public int FramesPerSecond { get; init; } = 60;

    /// <summary>Advance an in-process scenario session while remote waits are pending.</summary>
    public bool StepEmbeddedSession { get; init; } = true;

    /// <summary>Start a private Xvfb display for the child on Linux.</summary>
    public bool StartVirtualDisplay { get; init; } = true;

    /// <summary>Keep the remote client's data folder when it is disposed.</summary>
    public bool KeepDataPath { get; init; }

    internal Action<string>? PrepareDataPath { get; init; }
}

/// <summary>A closed, serializable query evaluated by the remote client on its engine thread.</summary>
public sealed record RemoteClientCondition
{
    private RemoteClientCondition(string kind, long? entityId, string? value)
    {
        Kind = kind;
        EntityId = entityId;
        Value = value;
    }

    /// <summary>The allow-listed query operation.</summary>
    public string Kind { get; }

    /// <summary>The entity id for entity queries.</summary>
    public long? EntityId { get; }

    /// <summary>The animation, dialog, or HUD code used by the query.</summary>
    public string? Value { get; }

    /// <summary>Waits until the remote client reports an active animation on an entity.</summary>
    public static RemoteClientCondition AnimationActive(long entityId, string animationCode)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(entityId);
        ArgumentException.ThrowIfNullOrWhiteSpace(animationCode);
        return new("animation-active", entityId, animationCode);
    }

    /// <summary>Waits until the remote client reports an open dialog by name or type.</summary>
    public static RemoteClientCondition DialogOpen(string nameOrType)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(nameOrType);
        return new("dialog-open", null, nameOrType);
    }

    /// <summary>Waits until the remote client reports an active HUD element by name or type.</summary>
    public static RemoteClientCondition HudElementActive(string nameOrType)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(nameOrType);
        return new("hud-active", null, nameOrType);
    }

    /// <summary>Waits until the client receives a message on a mod channel.</summary>
    public static RemoteClientCondition ModMessageReceived(string channel)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(channel);
        return new("mod-message-received", null, channel);
    }

    /// <summary>Waits until the client starts a sound at the given asset location.</summary>
    public static RemoteClientCondition SoundStarted(string location)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(location);
        return new("sound-started", null, location);
    }

    internal static RemoteClientCondition FromWire(RemoteConditionData data) => new(data.Kind, data.EntityId, data.Value);
}

/// <summary>A safe command in a small remote-client script.</summary>
public sealed record RemoteClientCommand
{
    private RemoteClientCommand(string kind, string? value, int x, int y, bool pressed)
    {
        Kind = kind;
        Value = value;
        X = x;
        Y = y;
        Pressed = pressed;
    }

    /// <summary>The allow-listed input or control operation.</summary>
    public string Kind { get; }

    /// <summary>Key or control name for the operation.</summary>
    public string? Value { get; }

    /// <summary>Horizontal coordinate or delta.</summary>
    public int X { get; }

    /// <summary>Vertical coordinate or delta.</summary>
    public int Y { get; }

    /// <summary>Whether a key or button is pressed.</summary>
    public bool Pressed { get; }

    /// <summary>Injects a mouse click at screen coordinates.</summary>
    public static RemoteClientCommand Click(int x, int y) => new("click", null, x, y, true);

    /// <summary>Moves the pointer by relative screen coordinates.</summary>
    public static RemoteClientCommand MouseDelta(int deltaX, int deltaY) => new("mouse-delta", null, deltaX, deltaY, false);

    /// <summary>Scrolls the mouse wheel by the given amount.</summary>
    public static RemoteClientCommand Scroll(int amount) => new("scroll", null, amount, 0, false);

    /// <summary>Types text into the focused client control.</summary>
    public static RemoteClientCommand TypeText(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (text.Length > RemoteClientProtocol.MaximumTextLength)
            throw new ArgumentOutOfRangeException(nameof(text), text.Length,
                $"A remote client command value cannot exceed {RemoteClientProtocol.MaximumTextLength} characters.");
        return new("type-text", text, 0, 0, false);
    }

    /// <summary>Presses or releases a named <see cref="Zaldaryon.Pharos.Player.PlayerAction"/>.</summary>
    public static RemoteClientCommand Control(string action, bool pressed = true)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(action);
        if (action.Length > RemoteClientProtocol.MaximumTextLength)
            throw new ArgumentOutOfRangeException(nameof(action), action.Length,
                $"A remote client command value cannot exceed {RemoteClientProtocol.MaximumTextLength} characters.");
        return new("control", action, 0, 0, pressed);
    }

    /// <summary>Presses or releases a named game key from <see cref="Zaldaryon.Pharos.Input.VirtualKey"/>.</summary>
    public static RemoteClientCommand Key(string key, bool pressed = true)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        if (key.Length > RemoteClientProtocol.MaximumTextLength)
            throw new ArgumentOutOfRangeException(nameof(key), key.Length,
                $"A remote client command value cannot exceed {RemoteClientProtocol.MaximumTextLength} characters.");
        return new("key", key, 0, 0, pressed);
    }

    internal static RemoteCommandData ToWire(RemoteClientCommand command) =>
        new(command.Kind, command.Value, command.X, command.Y, command.Pressed);
}

/// <summary>A sequence of safe input commands to run in order on the remote client.</summary>
public sealed record RemoteClientScript(IReadOnlyList<RemoteClientCommand> Commands)
{
    internal static void ValidateCommands(IReadOnlyList<RemoteClientCommand> commands)
    {
        ArgumentNullException.ThrowIfNull(commands);
        if (commands.Count > RemoteClientProtocol.MaximumScriptCommands)
        {
            throw new ArgumentOutOfRangeException(nameof(commands), commands.Count,
                $"A remote client script can contain at most {RemoteClientProtocol.MaximumScriptCommands} commands.");
        }

        for (int i = 0; i < commands.Count; i++)
        {
            RemoteClientCommand command = commands[i]
                ?? throw new ArgumentException($"Remote client script command {i} is null.", nameof(commands));
            if (command.Value is { Length: > RemoteClientProtocol.MaximumTextLength } value)
            {
                throw new ArgumentOutOfRangeException(nameof(commands), value.Length,
                    $"A remote client command value cannot exceed {RemoteClientProtocol.MaximumTextLength} characters.");
            }
        }
    }

    /// <summary>Creates a script from the supplied commands.</summary>
    public static RemoteClientScript From(params RemoteClientCommand[] commands)
    {
        ArgumentNullException.ThrowIfNull(commands);
        ValidateCommands(commands);
        return new RemoteClientScript(commands);
    }
}

/// <summary>A basic snapshot of state observable from the remote client.</summary>
public sealed record RemoteClientSnapshot(
    long Frame,
    IReadOnlyList<string> OpenDialogs,
    IReadOnlyList<string> HudElements,
    int CreatedSounds,
    int StartedSounds,
    int ModMessages,
    bool IsJoined);

internal sealed record RemoteConditionData(string Kind, long? EntityId, string? Value);
internal sealed record RemoteCommandData(string Kind, string? Value, int X, int Y, bool Pressed);
internal sealed record RemoteClientStartData(
    string Handshake,
    string Host,
    int Port,
    string PlayerName,
    string PlayerUid,
    string? SessionKey,
    string? SessionSignature,
    Bootstrap.HeadlessClientOptions Client,
    RemoteClientSettingsData? Settings,
    int FramesPerSecond,
    int StartupTimeoutMilliseconds);
internal sealed record RemoteClientSettingsData(string Name, IReadOnlyDictionary<string, JsonElement> Values);
internal sealed record RemoteWaitData(RemoteConditionData Condition, int MaxFrames, long StartFrame);
internal sealed record RemoteWaitResult(bool Matched, long Frame);
internal sealed record RemoteScriptData(IReadOnlyList<RemoteCommandData> Commands);
internal sealed record RemoteArtifactData(byte[]? Rgba, int Width, int Height, IReadOnlyList<Reporting.LogEntry> Logs, string? ProcessOutput);
internal sealed record RemoteAnimationData(long EntityId, string AnimationCode);
internal sealed record RemoteBlockData(int X, int Y, int Z);
internal sealed record RemoteUiActionData(string Dialog, string Element, string? Text, int X, int Y);
internal sealed record RemoteKeyData(string Key, bool Pressed);
internal sealed record RemotePointData(int X, int Y);
internal sealed record RemoteControlData(string Action, bool Pressed);
internal sealed record RemoteRpcEnvelope
{
    public int Version { get; init; } = 1;
    public string Type { get; init; } = "request";
    public long Id { get; init; }
    public string? Method { get; init; }
    public JsonElement? Payload { get; init; }
    public JsonElement? Result { get; init; }
    public string? Error { get; init; }
}
