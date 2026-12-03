using System;
using ProtoBuf;
using Vintagestory.API.Client;
using Vintagestory.API.Common;

namespace PharosClientOnlyMod;

[ProtoContract]
public sealed class Probe
{
    [ProtoMember(1)]
    public int Value { get; set; }
}

/// <summary>Registers a channel that a vanilla server cannot know about.</summary>
public sealed class PharosClientOnlySystem : ModSystem
{
    public const string ChannelName = "pharosclientonlymod:probe";
    private IClientNetworkChannel? _channel;

    public override void Start(ICoreAPI api)
    {
        if (api.Side == EnumAppSide.Client)
            _channel = (IClientNetworkChannel)api.Network.RegisterChannel(ChannelName).RegisterMessageType<Probe>();
    }

    public override void StartClientSide(ICoreClientAPI api)
    {
        // A game client must not send on a channel the server did not advertise. The scenario
        // checks that it remains disconnected and that the network recorder sees no packet.
        api.ChatCommands.Create("pharosclientonly")
            .HandleWith(_ =>
            {
                IClientNetworkChannel channel = _channel!;
                try
                {
                    channel.SendPacket(new Probe { Value = 1 });
                    return TextCommandResult.Success("sent");
                }
                catch (Exception error) when (!channel.Connected)
                {
                    return TextCommandResult.Success("blocked: " + error.Message);
                }
            });
    }
}
