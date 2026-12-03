using ProtoBuf;
using Vintagestory.API.Common;
using Vintagestory.API.Server;

namespace PharosOptionalServerMod;

[ProtoContract]
public sealed class Probe
{
    [ProtoMember(1)]
    public int Value { get; set; }
}

/// <summary>Registers and deliberately sends on a server-only channel for mismatch coverage.</summary>
public sealed class PharosOptionalServerSystem : ModSystem
{
    public override void Start(ICoreAPI api) => api.Network.RegisterChannel("pharosoptionalserver")
        .RegisterMessageType<Probe>();

    public override void StartServerSide(ICoreServerAPI api)
    {
        IServerNetworkChannel channel = api.Network.GetChannel("pharosoptionalserver");
        api.Event.PlayerNowPlaying += player => channel.SendPacket(new Probe { Value = 1 }, player);
    }
}
