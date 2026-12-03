using Zaldaryon.Pharos.Core;

namespace Zaldaryon.Pharos.Network;

/// <summary>The outcome of waiting for an engine-mode client to join a server.</summary>
public enum ClientJoinStatus
{
    /// <summary>The client joined and entered the world.</summary>
    Joined,
    /// <summary>The server requires one or more mods that the client does not have.</summary>
    RequiredModsMissing,
    /// <summary>The game disconnected the client for another reason.</summary>
    Disconnected,
    /// <summary>The client neither joined nor disconnected before the timeout.</summary>
    TimedOut,
}

/// <summary>A stable snapshot of a client join attempt.</summary>
public sealed class ClientJoinResult
{
    internal ClientJoinResult(ClientJoinStatus status, IEnumerable<string>? missingMods = null, string? disconnectReason = null)
    {
        Status = status;
        MissingMods = Array.AsReadOnly((missingMods ?? []).Distinct(StringComparer.OrdinalIgnoreCase).ToArray());
        DisconnectReason = disconnectReason;
    }

    /// <summary>How the join attempt ended.</summary>
    public ClientJoinStatus Status { get; }

    /// <summary>Mod IDs the server required on the client, when the game reports them.</summary>
    public IReadOnlyList<string> MissingMods { get; }

    /// <summary>Why the game disconnected the client, or null when it joined or timed out.</summary>
    public string? DisconnectReason { get; }

    internal static ClientJoinResult? Capture(HeadlessClient client)
    {
        return client.RunOnClientThread(() =>
        {
            if (client.IsJoined) return new ClientJoinResult(ClientJoinStatus.Joined);

            // Vintage Story exposes the IDs before opening its download screen. Snapshot them
            // while polling so callers never need to automate the GUI or start a download.
            string? action = client.Client.disconnectAction;
            List<string>? missing = client.Client.disconnectMissingMods;
            if (action == "trydownloadmods" || missing is { Count: > 0 })
            {
                return new ClientJoinResult(ClientJoinStatus.RequiredModsMissing, missing, client.Client.disconnectReason);
            }

            string? reason = client.Client.disconnectReason;
            return !string.IsNullOrWhiteSpace(reason)
                ? new ClientJoinResult(ClientJoinStatus.Disconnected, disconnectReason: reason)
                : null;
        });
    }
}
