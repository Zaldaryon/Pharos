using System.Reflection;
using System.Text;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Xunit;
using Zaldaryon.Pharos.Events;
using Zaldaryon.Pharos.Tests.Support;
using Zaldaryon.Pharos.XUnit;

namespace Zaldaryon.Pharos.Tests.Server;

[Collection("Sequential")]
[ServerWorld(seed: 311, playStyle: "creativebuilding", worldType: "superflat")]
[ServerMods(FromProject = "../../../TestMods/pharoshookmod/PharosHookMod.csproj")]
public sealed class BlockEntityHookCoverageTests : ServerScenarioBase
{
    private const string HookBlock = "pharoshookmod:hookblock";
    private const string ExchangeBlock = "pharoshookmod:hookexchange";

    [ServerScenario]
    [RequireGameVersion(">=1.22.7")]
    public async Task EveryBlockEntityHookIsObservedByItsExecutableProbe()
    {
        Assert.Equal("PharosHookMod.PharosHookBlockEntity",
            Api!.World.ClassRegistry.GetBlockEntity("PharosHookBlockEntity").FullName);
        Assert.Equal("PharosHookMod.PharosHookBehavior",
            Api.World.ClassRegistry.GetBlockEntityBehaviorClass("PharosHookBehavior").FullName);

        BlockPos anchor = Server.RunOnGameThread(() => Server.DefaultSpawnPosition.AsBlockPos.AddCopy(4, 0, 4));
        BlockPos destination = anchor.AddCopy(2, 0, 0);
        BlockEntity source = PlaceHookBlock(anchor);
        object sourceBehavior = Assert.Single(source.Behaviors);

        Assert.True(CallCount(source, "CreateBehaviors/2") > 0);
        Assert.True(CallCount(source, "Initialize/1") > 0);
        Assert.True(CallCount(sourceBehavior, "Initialize/2") > 0);

        Invoke(source, "SetStoredCollectible", "game:ingot-copper", 311000);
        string schematicPath = Path.Combine(Path.GetTempPath(), $"pharos-hook-{Guid.NewGuid():N}.json");
        try
        {
            string? exportError = Server.RunOnGameThread(() => new BlockSchematic(
                (IServerWorldAccessor)Api!.World,
                anchor,
                anchor.AddCopy(1, 1, 1),
                notLiquids: true).Save(schematicPath));
            Assert.Null(exportError);

            Server.Blocks.Exchange(anchor, ExchangeBlock);
            Assert.Equal(ExchangeBlock, CodeAt(anchor));
            Assert.Same(source, RequireBlockEntity(anchor));
            Assert.True(CallCount(source, "OnExchanged/1") > 0);

            await Server.PlaceSchematicAsync(schematicPath, destination);
            Assert.Equal(HookBlock, CodeAt(destination));
            BlockEntity imported = RequireBlockEntity(destination);
            object importedBehavior = Assert.Single(imported.Behaviors);

            Assert.Equal("game:ingot-copper", ReadProperty<string>(imported, "ResolvedItemCode"));
            Assert.True(CallCount(source, "OnStoreCollectibleMappings/2") > 0);
            Assert.True(CallCount(imported, "OnLoadCollectibleMappings.ResolveImports/0") > 0);
            Assert.True(CallCount(imported, "OnPlacementBySchematic/7") > 0);
            Assert.True(CallCount(sourceBehavior, "OnStoreCollectibleMappings/2") > 0);
            Assert.True(CallCount(importedBehavior, "OnLoadCollectibleMappings.ResolveImports/0") > 0);
            Assert.True(CallCount(importedBehavior, "OnPlacementBySchematic/7") > 0);

            InvokeHooksWithoutDedicatedEngineRoute(source, sourceBehavior);
            AssertManifestProofs("blockEntityMembers", nameof(EveryBlockEntityHookIsObservedByItsExecutableProbe), source, imported);
            AssertManifestProofs("blockEntityBehaviorMembers", nameof(EveryBlockEntityHookIsObservedByItsExecutableProbe), sourceBehavior, importedBehavior);
        }
        finally
        {
            File.Delete(schematicPath);
        }
    }

    [ServerScenario]
    public async Task PlayerBotPlacementAndBreakingDispatchBlockEntityHooks()
    {
        ServerTestPlayer player = await CreateTestPlayerAsync(PlayerNames.Next());
        Server.RunOnGameThread(() => player.Player!.WorldData.CurrentGameMode = EnumGameMode.Creative);
        player.GiveItem(HookBlock);
        BlockPos position = Server.RunOnGameThread(() => player.Entity!.Pos.AsBlockPos.AddCopy(2, 1, 1));

        BotResult placed = await player.Bot.PlaceBlockAsync(position);

        Assert.True(placed.Accepted, placed.Reason ?? placed.Error?.Code);
        BlockEntity blockEntity = RequireBlockEntity(position);
        object behavior = Assert.Single(blockEntity.Behaviors);
        Assert.True(CallCount(blockEntity, "OnBlockPlaced/1") > 0);
        Assert.True(CallCount(behavior, "OnBlockPlaced/1") > 0);

        BotResult broken = await player.Bot.BreakBlockAsync(position);

        Assert.True(broken.Accepted, broken.Reason ?? broken.Error?.Code);
        Assert.Equal("game:air", CodeAt(position));
        Assert.True(CallCount(blockEntity, "OnBlockBroken/1") > 0);
        Assert.True(CallCount(blockEntity, "OnBlockRemoved/0") > 0);
        Assert.True(CallCount(behavior, "OnBlockBroken/1") > 0);
        Assert.True(CallCount(behavior, "OnBlockRemoved/0") > 0);
        AssertManifestProofs("blockEntityMembers", nameof(PlayerBotPlacementAndBreakingDispatchBlockEntityHooks), blockEntity);
        AssertManifestProofs("blockEntityBehaviorMembers", nameof(PlayerBotPlacementAndBreakingDispatchBlockEntityHooks), behavior);
    }

    [ServerScenario]
    public async Task ChunkUnloadAndReloadUnloadsAndRestoresTheBlockEntity()
    {
        ServerTestPlayer player = await CreateTestPlayerAsync(PlayerNames.Next());
        BlockPos position = Server.RunOnGameThread(() => player.Entity!.Pos.AsBlockPos.AddCopy(4, 0, 0));
        BlockEntity before = PlaceHookBlock(position);
        object beforeBehavior = Assert.Single(before.Behaviors);
        Invoke(before, "SetStoredCollectible", "game:ingot-copper", 311000);
        Server.RunOnGameThread(() => before.MarkDirty());
        await Server.SaveWorldAsync();
        using ServerEventLog events = Server.Events.Record(ServerEvents.Chunks);
        long mark = events.Mark();
        Server.RunOnGameThread(() => Api!.WorldManager.UnloadChunkColumn(position.X >> 5, position.Z >> 5));
        await events.WaitForAsync<ChunkColumnUnloaded>(chunk => chunk.ChunkX == position.X >> 5 && chunk.ChunkZ == position.Z >> 5,
            since: mark,
            maxTicks: 10);

        Assert.True(CallCount(before, "OnBlockUnloaded/0") > 0);
        Assert.True(CallCount(beforeBehavior, "OnBlockUnloaded/0") > 0);
        await Server.EnsureChunksLoadedAsync(position, position);
        BlockEntity restored = RequireBlockEntity(position);
        Assert.NotSame(before, restored);
        Assert.Equal("game:ingot-copper", ReadProperty<string>(restored, "StoredItemCode"));
        Assert.True(CallCount(restored, "FromTreeAttributes/2") > 0);
        AssertManifestProofs("blockEntityMembers", nameof(ChunkUnloadAndReloadUnloadsAndRestoresTheBlockEntity), before);
        AssertManifestProofs("blockEntityBehaviorMembers", nameof(ChunkUnloadAndReloadUnloadsAndRestoresTheBlockEntity), beforeBehavior);
    }

    [ServerScenario]
    public Task RevertableBlockUndoRestoresBlockEntityHistory()
    {
        BlockPos position = Server.RunOnGameThread(() => Server.DefaultSpawnPosition.AsBlockPos.AddCopy(6, 0, 4));
        BlockEntity original = PlaceHookBlock(position);
        Invoke(original, "SetStoredCollectible", "game:ingot-copper", 311000);
        Server.RunOnGameThread(() => original.MarkDirty());

        BlockEntity restored = Server.RunOnGameThread(() =>
        {
            IWorldAccessor world = Api!.World;
            IBlockAccessorRevertable history = world.GetBlockAccessorRevertable(synchronize: true, relight: true);
            Block air = world.GetBlock(new AssetLocation("game:air"))
                ?? throw new InvalidOperationException("The game air block was not registered.");
            history.SetBlock(air.BlockId, position);
            history.Commit();
            Assert.Equal("game:air", world.BlockAccessor.GetBlock(position).Code.ToString());

            history.ChangeHistoryState();
            return world.BlockAccessor.GetBlockEntity(position)
                ?? throw new InvalidOperationException($"Undo did not restore a block entity at {position}.");
        });

        Assert.NotSame(original, restored);
        Assert.Equal(HookBlock, CodeAt(position));
        Assert.Equal("game:ingot-copper", ReadProperty<string>(restored, "StoredItemCode"));
        AssertManifestProofs("blockEntityMembers", nameof(RevertableBlockUndoRestoresBlockEntityHistory), restored);
        Assert.Equal(0, CallCount(original, "HistoryStateRestore/0"));
        return Task.CompletedTask;
    }

    private void InvokeHooksWithoutDedicatedEngineRoute(BlockEntity blockEntity, object behavior)
    {
        int singleListenerCalls = 0;
        int worldListenerCalls = 0;
        int delayedCalls = 0;
        int cancelledCalls = 0;
        long[] listenerIds = Server.RunOnGameThread(() =>
        {
            blockEntity.MarkDirty();
            blockEntity.GetBlockInfo(null!, new StringBuilder());
            Dictionary<int, AssetLocation> blocks = [];
            Dictionary<int, AssetLocation> items = new() { [311000] = new AssetLocation("game:ingot-copper") };
#pragma warning disable CS0618
            blockEntity.OnLoadCollectibleMappings(Api!.World, blocks, items, schematicSeed: 311);
            ((BlockEntityBehavior)behavior).OnLoadCollectibleMappings(Api.World, blocks, items, schematicSeed: 311);
#pragma warning restore CS0618

            long singleListener = blockEntity.RegisterGameTickListener(_ => singleListenerCalls++, 1);
            long worldListener = blockEntity.RegisterGameTickListener((_, _, _) => worldListenerCalls++, 1);
            long delayed = blockEntity.RegisterDelayedCallback(_ => delayedCalls++, 1);
            long cancelledDelayed = blockEntity.RegisterDelayedCallback(_ => cancelledCalls++, 60000);
            long cancelledListener = blockEntity.RegisterGameTickListener(_ => throw new InvalidOperationException("cancelled hook listener ran"), 60000);
            long throwingListener = blockEntity.RegisterGameTickListener(
                _ => throw new InvalidOperationException("expected block entity tick failure"),
                1);
            blockEntity.UnregisterGameTickListener(cancelledListener);
            blockEntity.UnregisterDelayedCallback(cancelledDelayed);
            return new long[] { singleListener, worldListener, delayed, throwingListener };
        });

        Server.Ticks(6);

        Assert.True(singleListenerCalls > 0);
        Assert.True(worldListenerCalls > 0);
        Assert.True(delayedCalls > 0);
        Assert.Equal(0, cancelledCalls);
        Assert.True(CallCount(blockEntity, "TickingExceptionHandler/1") > 0);

        Server.RunOnGameThread(() =>
        {
            blockEntity.UnregisterGameTickListener(listenerIds[0]);
            blockEntity.UnregisterAllTickListeners();
            blockEntity.UnregisterDelayedCallback(listenerIds[2]);
        });
    }

    private void AssertManifestProofs(string section, string scenario, params object[] instances)
    {
        JObject manifest = JObject.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "entity-surface-manifest.json")));
        string fullScenario = $"{GetType().Name}.{scenario}";
        JToken[] rows = manifest[section]!.Where(row => row["scenario"]!.Value<string>() == fullScenario).ToArray();
        Assert.NotEmpty(rows);
        foreach (JToken row in rows)
        {
            string key = row["proofKey"]!.Value<string>()!;
            int observed = instances.Sum(instance => CallCount(instance, key));
            Assert.True(observed > 0,
                $"{section} member {row["signature"]} was not observed by {row["scenario"]}; expected probe key '{key}'.");
        }
    }

    private BlockEntity PlaceHookBlock(BlockPos position) => Server.RunOnGameThread(() =>
    {
        Block block = Api!.World.GetBlock(new AssetLocation(HookBlock))
            ?? throw new InvalidOperationException($"Test mod block '{HookBlock}' was not loaded.");
        Api.World.BlockAccessor.SetBlock(block.BlockId, position);
        return Api.World.BlockAccessor.GetBlockEntity(position)
            ?? throw new InvalidOperationException($"No block entity was created at {position}.");
    });

    private BlockEntity RequireBlockEntity(BlockPos position) => Server.RunOnGameThread(() =>
        Api!.World.BlockAccessor.GetBlockEntity(position)
            ?? throw new InvalidOperationException($"No block entity exists at {position}."));

    private string CodeAt(BlockPos position) => Server.RunOnGameThread(() =>
        Api!.World.BlockAccessor.GetBlock(position).Code.ToString());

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

    private static void Invoke(object instance, string methodName, params object[] arguments)
    {
        MethodInfo method = instance.GetType().GetMethod(methodName, BindingFlags.Public | BindingFlags.Instance)
            ?? throw new InvalidOperationException($"{instance.GetType().FullName} has no {methodName} method.");
        method.Invoke(instance, arguments);
    }
}
