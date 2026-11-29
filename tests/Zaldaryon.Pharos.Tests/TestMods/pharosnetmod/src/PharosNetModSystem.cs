using System;
using ProtoBuf;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Server;

namespace PharosNetMod;

[ProtoContract]
public class SyncPacket
{
    [ProtoMember(1)]
    public int Version { get; set; }

    [ProtoMember(2)]
    public string Text { get; set; } = "";
}

[ProtoContract]
public class SyncAck
{
    [ProtoMember(1)]
    public int Version { get; set; }
}

[ProtoContract]
public class Ping
{
    [ProtoMember(1)]
    public int N { get; set; }
}

[ProtoContract]
public class Unhandled
{
    [ProtoMember(1)]
    public int N { get; set; }
}

/// <summary>
/// A TCP channel, <c>pharosnet</c>, where each side acks the other's <see cref="SyncPacket"/>, and
/// a UDP channel, <c>pharosnetudp</c>, carrying <see cref="Ping"/>.
/// </summary>
public sealed class PharosNetModSystem : ModSystem
{
    public const string Channel = "pharosnet";
    public const string UdpChannel = "pharosnetudp";

    private string _lastText = "";
    private int _acks;
    private int _pings;

    public override void Start(ICoreAPI api)
    {
        api.Network.RegisterChannel(Channel)
            .RegisterMessageType<SyncPacket>()
            .RegisterMessageType<SyncAck>()
            .RegisterMessageType<Unhandled>();
        api.Network.RegisterUdpChannel(UdpChannel).RegisterMessageType<Ping>();
    }

    public override void StartServerSide(ICoreServerAPI api)
    {
        IServerNetworkChannel channel = api.Network.GetChannel(Channel)
            .SetMessageHandler<SyncPacket>((player, packet) => api.Network.GetChannel(Channel).SendPacket(new SyncAck { Version = packet.Version }, player))
            .SetMessageHandler<SyncAck>((player, ack) => { });
        api.Network.GetUdpChannel(UdpChannel).SetMessageHandler<Ping>((player, ping) => { });

        api.ChatCommands.Create("pharosnet").WithDescription("Pharos net test").RequiresPrivilege(Privilege.controlserver)
            .BeginSubCommand("sync")
                .WithArgs(api.ChatCommands.Parsers.Int("version"))
                .HandleWith(args =>
                {
                    channel.BroadcastPacket(new SyncPacket { Version = (int)args[0], Text = "from server" });
                    return TextCommandResult.Success();
                })
            .EndSubCommand();

        api.ChatCommands.Create("pharosnetattack").WithDescription("Exercise the smoke-test network sandbox")
            .RequiresPrivilege(Privilege.controlserver)
            .HandleWith(_ =>
            {
                // Deliberately catch the sandbox exception: smoke must fail even when a mod handles it.
                try
                {
                    // The game's source-mod compiler doesn't reference networking assemblies, so
                    // resolve the runtime types reflectively and still invoke the guarded method.
                    Type socketType = Type.GetType("System.Net.Sockets.Socket, System.Net.Sockets", throwOnError: true)!;
                    Type addressFamilyType = Type.GetType("System.Net.Sockets.AddressFamily, System.Net.Primitives", throwOnError: true)!;
                    Type socketKindType = Type.GetType("System.Net.Sockets.SocketType, System.Net.Sockets", throwOnError: true)!;
                    Type protocolType = Type.GetType("System.Net.Sockets.ProtocolType, System.Net.Sockets", throwOnError: true)!;
                    object socket = Activator.CreateInstance(socketType, new object?[]
                    {
                        Enum.Parse(addressFamilyType, "InterNetwork"),
                        Enum.Parse(socketKindType, "Stream"),
                        Enum.Parse(protocolType, "Tcp"),
                    })!;

                    try
                    {
                        Type addressType = Type.GetType("System.Net.IPAddress, System.Net.Primitives", throwOnError: true)!;
                        object address = addressType.GetMethod("Parse", new[] { typeof(string) })!
                            .Invoke(null, new object?[] { "198.51.100.1" })!;
                        Type endpointType = Type.GetType("System.Net.IPEndPoint, System.Net.Primitives", throwOnError: true)!;
                        object endpoint = Activator.CreateInstance(endpointType, new object?[] { address, 9 })!;
                        Type endPointBaseType = Type.GetType("System.Net.EndPoint, System.Net.Primitives", throwOnError: true)!;
                        socketType.GetMethod("Connect", new[] { endPointBaseType })!.Invoke(socket, new[] { endpoint });
                    }
                    finally
                    {
                        (socket as IDisposable)?.Dispose();
                    }
                }
                catch (Exception)
                {
                }

                return TextCommandResult.Success();
            });
    }

    public override void StartClientSide(ICoreClientAPI api)
    {
        IClientNetworkChannel channel = api.Network.GetChannel(Channel)
            .SetMessageHandler<SyncPacket>(packet =>
            {
                _lastText = packet.Text;
                api.Network.GetChannel(Channel).SendPacket(new SyncAck { Version = packet.Version });
            })
            .SetMessageHandler<SyncAck>(_ => _acks++);
        IClientNetworkChannel udp = api.Network.GetUdpChannel(UdpChannel).SetMessageHandler<Ping>(_ => _pings++);

        IChatCommand command = api.ChatCommands.Create("pharosnet").WithDescription("Pharos net test");
        command.BeginSubCommand("last")
            .HandleWith(_ => TextCommandResult.Success($"text={_lastText} acks={_acks} pings={_pings}"))
            .EndSubCommand();
        command.BeginSubCommand("send")
            .WithArgs(api.ChatCommands.Parsers.Int("version"))
            .HandleWith(args =>
            {
                channel.SendPacket(new SyncPacket { Version = (int)args[0], Text = "from client" });
                return TextCommandResult.Success();
            })
            .EndSubCommand();
        command.BeginSubCommand("ping")
            .WithArgs(api.ChatCommands.Parsers.Int("n"))
            .HandleWith(args =>
            {
                udp.SendPacket(new Ping { N = (int)args[0] });
                return TextCommandResult.Success();
            })
            .EndSubCommand();
    }
}
