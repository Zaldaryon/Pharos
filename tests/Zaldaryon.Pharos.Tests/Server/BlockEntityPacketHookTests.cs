using System.Reflection;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Xunit;
using Zaldaryon.Pharos.Bootstrap;
using Zaldaryon.Pharos.XUnit;

namespace Zaldaryon.Pharos.Tests.Server;

[Collection("Sequential")]
[ServerMods(FromProject = "../../../TestMods/pharoshookmod/PharosHookMod.csproj")]
#if DEBUG
[ClientMods("../../../TestMods/pharoshookmod/bin/Debug/net10.0")]
#else
[ClientMods("../../../TestMods/pharoshookmod/bin/Release/net10.0")]
#endif
public sealed class BlockEntityPacketHookTests : ClientServerScenarioBase
{
    private const string HookBlock = "pharoshookmod:hookblock";

    protected override HeadlessClientOptions ClientOptions => new()
    {
        BootMode = ClientBootMode.Engine,
        Width = 640,
        Height = 360,
    };

    [ClientServerScenario]
    [RequireGameVersion(">=1.22.7")]
    public async Task BlockEntityPacketsReachTheClientAndServerHooks()
    {
        BlockPos position = Client!.RunOnClientThread(() => Client.Client.EntityPlayer.Pos.AsBlockPos.AddCopy(2, -1, 0));
        BlockEntity serverEntity = Server.RunOnGameThread(() =>
        {
            Block block = Server.Api.World.GetBlock(new AssetLocation(HookBlock))
                ?? throw new InvalidOperationException($"Test mod block '{HookBlock}' was not loaded on the server.");
            Server.Api.World.BlockAccessor.SetBlock(block.BlockId, position);
            Server.Api.World.BlockAccessor.MarkBlockDirty(position);
            return Server.Api.World.BlockAccessor.GetBlockEntity(position)
                ?? throw new InvalidOperationException($"No server block entity was created at {position}.");
        });

        await WaitStepUntilAsync(
            () => Client.RunOnClientThread(() => Client.Client.api.World.BlockAccessor.GetBlockEntity(position) is not null),
            maxFrames: 600);
        await Session!.WaitForChunkMeshedAsync(position);

        BlockEntity clientEntity = Client.RunOnClientThread(() => Client.Client.api.World.BlockAccessor.GetBlockEntity(position)!);
        BlockEntityBehavior clientBehavior = Assert.Single(clientEntity.Behaviors);
        Assert.True(CallCount(clientEntity, "OnTesselation/2") > 0);
        Assert.True(CallCount(clientBehavior, "OnTesselation/2") > 0);

        Client.RunOnClientThread(() => ((ICoreClientAPI)Client.Client.api).Network.SendBlockEntityPacket(position, 41, [1, 2, 3]));
        await WaitStepUntilAsync(
            () => Server.RunOnGameThread(() => ReadProperty<int>(serverEntity, "LastPacketId") == 41),
            maxFrames: 600);
        Assert.Equal([1, 2, 3], ReadProperty<byte[]>(serverEntity, "LastPacketData"));
        Assert.True(CallCount(serverEntity, "OnReceivedClientPacket/3") > 0);
        Assert.True(CallCount(Assert.Single(serverEntity.Behaviors), "OnReceivedClientPacket/3") > 0);

        Server.RunOnGameThread(() => ((IServerNetworkAPI)Server.Api.Network).BroadcastBlockEntityPacket(position, 43, [9, 8, 7]));
        await WaitStepUntilAsync(
            () => Client.RunOnClientThread(() => ReadProperty<int>(clientEntity, "LastPacketId") == 43),
            maxFrames: 600);
        Assert.Equal([9, 8, 7], ReadProperty<byte[]>(clientEntity, "LastPacketData"));
        Assert.True(CallCount(clientEntity, "OnReceivedServerPacket/2") > 0);
        Assert.True(CallCount(clientBehavior, "OnReceivedServerPacket/2") > 0);
        await WaitStepUntilAsync(
            () => Server.RunOnGameThread(() => ReadProperty<int>(serverEntity, "LastPacketId") == 44),
            maxFrames: 600);
        Assert.Equal([9, 8, 7], ReadProperty<byte[]>(serverEntity, "LastPacketData"));
        AssertManifestProofs("blockEntityMembers", nameof(BlockEntityPacketsReachTheClientAndServerHooks), clientEntity, serverEntity);
        AssertManifestProofs("blockEntityBehaviorMembers", nameof(BlockEntityPacketsReachTheClientAndServerHooks), clientBehavior, Assert.Single(serverEntity.Behaviors));
    }

    private static void AssertManifestProofs(string section, string scenario, params object[] instances)
    {
        JObject manifest = JObject.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "entity-surface-manifest.json")));
        string fullScenario = $"{nameof(BlockEntityPacketHookTests)}.{scenario}";
        JToken[] rows = manifest[section]!.Where(row => row["scenario"]!.Value<string>() == fullScenario).ToArray();
        Assert.NotEmpty(rows);
        foreach (JToken row in rows)
        {
            string proofKey = row["proofKey"]!.Value<string>()!;
            int observed = instances.Sum(instance => CallCount(instance, proofKey));
            Assert.True(observed > 0, $"{section} member {row["signature"]} was not observed by {row["scenario"]}; expected probe key '{proofKey}'.");
        }
    }

    private static int CallCount(object instance, string key)
    {
        MethodInfo method = instance.GetType().GetMethod("CallCount", BindingFlags.Public | BindingFlags.Instance)
            ?? throw new InvalidOperationException($"{instance.GetType().FullName} does not expose its hook probe counter.");
        return (int)(method.Invoke(instance, [key]) ?? 0);
    }

    private static T ReadProperty<T>(object instance, string propertyName)
    {
        PropertyInfo property = instance.GetType().GetProperty(propertyName, BindingFlags.Public | BindingFlags.Instance)
            ?? throw new InvalidOperationException($"{instance.GetType().FullName} has no {propertyName} property.");
        return (T)(property.GetValue(instance) ?? throw new InvalidOperationException($"{propertyName} is null."));
    }
}
