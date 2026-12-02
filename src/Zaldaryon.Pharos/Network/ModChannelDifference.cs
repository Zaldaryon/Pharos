namespace Zaldaryon.Pharos.Network;

/// <summary>A channel registration mismatch between an embedded server and its connected client.</summary>
/// <param name="Name">The stable channel name.</param>
/// <param name="Udp">Whether the channel uses UDP.</param>
/// <param name="ClientRegistered">Whether the client registered this channel.</param>
/// <param name="ServerRegistered">Whether the server registered this channel.</param>
/// <param name="ClientMessageTypes">Client message type names, sorted ordinally.</param>
/// <param name="ServerMessageTypes">Server message type names, sorted ordinally.</param>
public sealed class ModChannelDifference
{
    internal ModChannelDifference(
        string name,
        bool udp,
        bool clientRegistered,
        bool serverRegistered,
        IReadOnlyList<string> clientMessageTypes,
        IReadOnlyList<string> serverMessageTypes)
    {
        Name = name;
        Udp = udp;
        ClientRegistered = clientRegistered;
        ServerRegistered = serverRegistered;
        ClientMessageTypes = Array.AsReadOnly(clientMessageTypes.ToArray());
        ServerMessageTypes = Array.AsReadOnly(serverMessageTypes.ToArray());
    }

    /// <summary>The stable channel name.</summary>
    public string Name { get; }

    /// <summary>Whether the channel uses UDP.</summary>
    public bool Udp { get; }

    /// <summary>Whether the client registered this channel.</summary>
    public bool ClientRegistered { get; }

    /// <summary>Whether the server registered this channel.</summary>
    public bool ServerRegistered { get; }

    /// <summary>Client message type names, sorted ordinally.</summary>
    public IReadOnlyList<string> ClientMessageTypes { get; }

    /// <summary>Server message type names, sorted ordinally.</summary>
    public IReadOnlyList<string> ServerMessageTypes { get; }
}
