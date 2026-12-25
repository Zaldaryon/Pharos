using System.Reflection;
using System.Text;
using Newtonsoft.Json.Linq;
using PharosHookMod;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Xunit;
using Zaldaryon.Pharos.Server;
using Zaldaryon.Pharos.Tests.Support;
using Zaldaryon.Pharos.XUnit;

namespace Zaldaryon.Pharos.Tests.Server;

[Collection("Sequential")]
[ServerWorld(seed: 307, playStyle: "creativebuilding", worldType: "superflat")]
[ServerConfig("allowFallingBlocks", true)]
[ServerMods(FromProject = "../../../TestMods/pharoshookmod/PharosHookMod.csproj")]
public sealed class BlockHookCoverageTests : ServerScenarioBase
{
    private const string HookBlockCode = "pharoshookmod:hooksurface";
    private const string BlockPlacedProbe = "Block.Void OnBlockPlaced(Vintagestory.API.Common.IWorldAccessor, Vintagestory.API.MathTools.BlockPos, Vintagestory.API.Common.ItemStack)";
    private const string BehaviorPlacedProbe = "BlockBehavior.Void OnBlockPlaced(Vintagestory.API.Common.IWorldAccessor, Vintagestory.API.MathTools.BlockPos, Vintagestory.API.Common.EnumHandling ByRef)";
    private const string BlockActivateProbe = "Block.Void Activate(Vintagestory.API.Common.IWorldAccessor, Vintagestory.API.Common.Caller, Vintagestory.API.Common.BlockSelection, Vintagestory.API.Datastructures.ITreeAttribute)";
    private const string BehaviorActivateProbe = "BlockBehavior.Void Activate(Vintagestory.API.Common.IWorldAccessor, Vintagestory.API.Common.Caller, Vintagestory.API.Common.BlockSelection, Vintagestory.API.Datastructures.ITreeAttribute, Vintagestory.API.Common.EnumHandling ByRef)";
    private const string DecorBrokenProbe = "Block.Void OnBrokenAsDecor(Vintagestory.API.Common.IWorldAccessor, Vintagestory.API.MathTools.BlockPos, Vintagestory.API.MathTools.BlockFacing)";
    private const string UnderwaterWorldgenProbe = "Block.Boolean TryPlaceBlockForWorldGenUnderwater(Vintagestory.API.Common.IBlockAccessor, Vintagestory.API.MathTools.BlockPos, Vintagestory.API.MathTools.BlockFacing, Vintagestory.API.MathTools.IRandom, Int32, Int32, Vintagestory.API.Common.BlockPatchAttributes)";
    private const string WorldgenProbe = "Block.Boolean TryPlaceBlockForWorldGen(Vintagestory.API.Common.IBlockAccessor, Vintagestory.API.MathTools.BlockPos, Vintagestory.API.MathTools.BlockFacing, Vintagestory.API.MathTools.IRandom, Vintagestory.API.Common.BlockPatchAttributes)";
    private const string AllowSnowProbe = "Block.Boolean AllowSnowCoverage(Vintagestory.API.Common.IWorldAccessor, Vintagestory.API.MathTools.BlockPos)";
    private const string SnowLevelProbe = "Block.Single GetSnowLevel(Vintagestory.API.MathTools.BlockPos)";
    private const string SnowVariantProbe = "Block.Vintagestory.API.Common.Block GetSnowCoveredVariant(Vintagestory.API.MathTools.BlockPos, Single)";
    private const string SnowUpdateProbe = "Block.Void PerformSnowLevelUpdate(Vintagestory.API.Common.IBlockAccessor, Vintagestory.API.MathTools.BlockPos, Vintagestory.API.Common.Block, Single)";
    private const string ShouldTickProbe = "Block.Boolean ShouldReceiveServerGameTicks(Vintagestory.API.Common.IWorldAccessor, Vintagestory.API.MathTools.BlockPos, System.Random, System.Object ByRef)";
    private const string ServerTickProbe = "Block.Void OnServerGameTick(Vintagestory.API.Common.IWorldAccessor, Vintagestory.API.MathTools.BlockPos, System.Object)";
    private const string BlockDropsProbe = "Block.Vintagestory.API.Common.ItemStack[] GetDrops(Vintagestory.API.Common.IWorldAccessor, Vintagestory.API.MathTools.BlockPos, Vintagestory.API.Common.IPlayer, Single)";
    private const string BehaviorDropsProbe = "BlockBehavior.Vintagestory.API.Common.ItemStack[] GetDrops(Vintagestory.API.Common.IWorldAccessor, Vintagestory.API.MathTools.BlockPos, Vintagestory.API.Common.IPlayer, Single ByRef, Vintagestory.API.Common.EnumHandling ByRef)";
    private const string BlockBrokenProbe = "Block.Void OnBlockBroken(Vintagestory.API.Common.IWorldAccessor, Vintagestory.API.MathTools.BlockPos, Vintagestory.API.Common.IPlayer, Single)";
    private const string BehaviorBrokenWithMultiplierProbe = "BlockBehavior.Void OnBlockBroken(Vintagestory.API.Common.IWorldAccessor, Vintagestory.API.MathTools.BlockPos, Vintagestory.API.Common.IPlayer, Single, Vintagestory.API.Common.EnumHandling ByRef)";
    private const string BehaviorBrokenProbe = "BlockBehavior.Void OnBlockBroken(Vintagestory.API.Common.IWorldAccessor, Vintagestory.API.MathTools.BlockPos, Vintagestory.API.Common.IPlayer, Vintagestory.API.Common.EnumHandling ByRef)";
    private const string BlockExplodedProbe = "Block.Void OnBlockExploded(Vintagestory.API.Common.IWorldAccessor, Vintagestory.API.MathTools.BlockPos, Vintagestory.API.MathTools.BlockPos, Vintagestory.API.Common.EnumBlastType)";
    private const string BlockExplodedByEntityProbe = "Block.Void OnBlockExploded(Vintagestory.API.Common.IWorldAccessor, Vintagestory.API.MathTools.BlockPos, Vintagestory.API.MathTools.BlockPos, Vintagestory.API.Common.EnumBlastType, System.String)";
    private const string BehaviorExplodedProbe = "BlockBehavior.Void OnBlockExploded(Vintagestory.API.Common.IWorldAccessor, Vintagestory.API.MathTools.BlockPos, Vintagestory.API.MathTools.BlockPos, Vintagestory.API.Common.EnumBlastType, Vintagestory.API.Common.EnumHandling ByRef)";
    private const string OnNeighbourProbe = "Block.Void OnNeighbourBlockChange(Vintagestory.API.Common.IWorldAccessor, Vintagestory.API.MathTools.BlockPos, Vintagestory.API.MathTools.BlockPos)";
    private const string BehaviorNeighbourProbe = "BlockBehavior.Void OnNeighbourBlockChange(Vintagestory.API.Common.IWorldAccessor, Vintagestory.API.MathTools.BlockPos, Vintagestory.API.MathTools.BlockPos, Vintagestory.API.Common.EnumHandling ByRef)";
    private const string OnFallOntoProbe = "Block.Boolean OnFallOnto(Vintagestory.API.Common.IWorldAccessor, Vintagestory.API.MathTools.BlockPos, Vintagestory.API.Common.Block, Vintagestory.API.Datastructures.TreeAttribute)";
    private const string CanAcceptFallOntoProbe = "Block.Boolean CanAcceptFallOnto(Vintagestory.API.Common.IWorldAccessor, Vintagestory.API.MathTools.BlockPos, Vintagestory.API.Common.Block, Vintagestory.API.Datastructures.TreeAttribute)";
    private const string EntityCollideProbe = "Block.Void OnEntityCollide(Vintagestory.API.Common.IWorldAccessor, Vintagestory.API.Common.Entities.Entity, Vintagestory.API.MathTools.BlockPos, Vintagestory.API.MathTools.BlockFacing, Vintagestory.API.MathTools.Vec3d, Boolean)";
    private const string EntityInsideProbe = "Block.Void OnEntityInside(Vintagestory.API.Common.IWorldAccessor, Vintagestory.API.Common.Entities.Entity, Vintagestory.API.MathTools.BlockPos)";

    [ServerScenario]
    [RequireGameVersion(">=1.22.7")]
    public async Task PlayerBotPlacementDispatchesBlockAndBehaviorHooks()
    {
        ServerTestPlayer player = await CreateTestPlayerAsync(PlayerNames.Next());
        Server.RunOnGameThread(() => player.Player!.WorldData.CurrentGameMode = EnumGameMode.Creative);
        player.GiveItem(HookBlockCode);
        BlockPos position = Server.RunOnGameThread(() => player.Entity!.Pos.AsBlockPos.AddCopy(2, 1, 1));

        BotResult result = await player.Bot.PlaceBlockAsync(position);

        Assert.True(result.Accepted, result.Reason ?? result.Error?.Code);
        Block block = Server.RunOnGameThread(() => Api!.World.BlockAccessor.GetBlock(position));
        Assert.Equal("PharosHookMod.PharosHookBlock", block.GetType().FullName);
        BlockBehavior behavior = Assert.Single(block.BlockBehaviors, candidate => candidate.GetType().FullName == "PharosHookMod.PharosHookBlockBehavior");
        Assert.True(CallCount(block, BlockPlacedProbe) > 0);
        Assert.True(CallCount(behavior, BehaviorPlacedProbe) > 0);
        Assert.Contains($"pos:{position.X},{position.Y},{position.Z}", LastArguments(block, BlockPlacedProbe));
        Assert.Contains($"pos:{position.X},{position.Y},{position.Z}", LastArguments(behavior, BehaviorPlacedProbe));
        AssertManifestRouteProofs(
            nameof(PlayerBotPlacementDispatchesBlockAndBehaviorHooks), position, HookBlockCode, block, behavior);
    }

    [ServerScenario]
    [RequireGameVersion(">=1.22.7")]
    public async Task EveryVirtualHookIsInvokedViaThePublicGameThread()
    {
        JObject manifest = JObject.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "block-hook-manifest.json")));
        string gameVersion = manifest["gameVersion"]!.Value<string>()!;
        // The manifest records the reference game version. Compare the actual runtime surface on every tested version.
        Assert.False(string.IsNullOrWhiteSpace(gameVersion));

        JArray members = manifest["blockMembers"]!.Value<JArray>()!;
        AssertSet("Block virtual members", members.Where(row => row!["declaringType"]!.Value<string>() == "Block").Select(row => row!["signature"]!.Value<string>()!), VirtualMemberSignatures(typeof(Block)), gameVersion);
        AssertSet("BlockBehavior virtual members", members.Where(row => row!["declaringType"]!.Value<string>() == "BlockBehavior").Select(row => row!["signature"]!.Value<string>()!), VirtualMemberSignatures(typeof(BlockBehavior)), gameVersion);

        ServerTestPlayer player = await CreateTestPlayerAsync(PlayerNames.Next());
        BlockPos position = Server.RunOnGameThread(() => player.Entity!.Pos.AsBlockPos.AddCopy(2, 1, 1));
        this.SetBlock(position, HookBlockCode);

        (Block block, BlockBehavior behavior) = HookBlockAt(position);
        AssertSet("PharosHookBlock overrides", VirtualMemberSignatures(typeof(Block)), VirtualMemberSignatures(block.GetType()), gameVersion);
        AssertSet("PharosHookBlockBehavior overrides", VirtualMemberSignatures(typeof(BlockBehavior)), VirtualMemberSignatures(behavior.GetType()), gameVersion);

        HookInvocationContext context = Server.RunOnGameThread(() =>
        {
            ICoreAPI api = Api!;
            IWorldAccessor world = api.World;
            IBlockAccessor blockAccessor = world.BlockAccessor;
            IWorldChunk chunk = blockAccessor.GetChunkAtBlockPos(position)
                ?? throw new InvalidOperationException($"The chunk at {position} is not loaded.");
            ItemSlot slot = player.Player!.InventoryManager.ActiveHotbarSlot;
            TreeAttribute tree = new();
            tree.SetInt("power", 15);
            return new HookInvocationContext(
                api,
                world,
                blockAccessor,
                chunk,
                block,
                behavior,
                player.Player,
                player.Entity!,
                position,
                BlockFacing.UP,
                new BlockSelection(position, BlockFacing.UP, block),
                new ItemStack(block),
                slot,
                tree,
                new StringBuilder());
        });

        foreach (JToken member in members)
        {
            string declaringType = member["declaringType"]!.Value<string>()!;
            string probeKey = member["probeKey"]!.Value<string>()!;
            if (member["driverScenario"]!.Value<string>() != $"{nameof(BlockHookCoverageTests)}.{nameof(EveryVirtualHookIsInvokedViaThePublicGameThread)}")
            {
                continue;
            }
            object probe = declaringType == "Block" ? block : behavior;
            if (declaringType is not ("Block" or "BlockBehavior"))
            {
                throw new InvalidOperationException($"Unknown hook declaring type {declaringType}.");
            }
            long before = CallCount(probe, probeKey);

            Server.RunOnGameThread(() =>
            {
                if (probe is PharosHookBlock blockProbe)
                {
                    blockProbe.DriveCoverageHook(probeKey, context.Api, null, context.World,
                        context.BlockAccessor, context.Chunk, context.Block, context.Behavior,
                        context.Player, context.Entity, context.Position, context.Face,
                        context.Selection, context.Stack, context.Slot, context.Tree, context.Builder);
                }
                else if (probe is PharosHookBlockBehavior behaviorProbe)
                {
                    behaviorProbe.DriveCoverageHook(probeKey, context.Api, null, context.World,
                        context.BlockAccessor, context.Chunk, context.Block, context.Behavior,
                        context.Player, context.Entity, context.Position, context.Face,
                        context.Selection, context.Stack, context.Slot, context.Tree, context.Builder);
                }
                else
                {
                    throw new InvalidOperationException($"Unexpected hook probe type {probe.GetType().FullName}.");
                }
            });

            Assert.Equal(before + 1, CallCount(probe, probeKey));
            string arguments = LastArguments(probe, probeKey);
            Assert.NotNull(arguments);
            string signature = member["signature"]!.Value<string>()!;
            string parameters = signature[(signature.IndexOf('(') + 1)..signature.LastIndexOf(')')];
            if (signature.EndsWith("()", StringComparison.Ordinal))
            {
                Assert.Empty(arguments);
            }
            else
            {
                Assert.DoesNotContain("null", arguments);
            }
            if (parameters.Contains("BlockPos", StringComparison.Ordinal))
            {
                Assert.Contains($"pos:{position.X},{position.Y},{position.Z}", arguments);
            }
            if (parameters.Contains("BlockSelection", StringComparison.Ordinal))
            {
                Assert.Contains($"selection:{position.X},{position.Y},{position.Z}", arguments);
            }
            if (parameters.Contains("IWorldAccessor", StringComparison.Ordinal))
            {
                Assert.Contains($"world:{EnumAppSide.Server}", arguments);
            }
            if (parameters.Contains("IPlayer", StringComparison.Ordinal))
            {
                Assert.Contains($"player:{context.Player.PlayerName}", arguments);
            }
            if (parameters.Contains("ItemStack", StringComparison.Ordinal))
            {
                Assert.Contains($"item:{HookBlockCode}", arguments);
            }
            if (parameters.Contains("TreeAttribute", StringComparison.Ordinal))
            {
                Assert.Contains("tree:power=15", arguments);
            }
            if (parameters.Contains("Caller", StringComparison.Ordinal))
            {
                Assert.Contains("caller:Block", arguments);
            }
        }
    }

    [ServerScenario]
    [RequireGameVersion(">=1.22.7")]
    public void Activate_DispatchesTheBlockAndBehaviorWithSelectionAndArguments()
    {
        BlockPos position = SpawnHookBlock();
        TreeAttribute activationArgs = new();
        activationArgs.SetInt("power", 15);

        Server.Blocks.Activate(position, activationArgs);

        (Block block, BlockBehavior behavior) = HookBlockAt(position);
        Assert.Equal(1, CallCount(block, BlockActivateProbe));
        Assert.Equal(1, CallCount(behavior, BehaviorActivateProbe));
        Assert.Contains("caller:Block", LastArguments(block, BlockActivateProbe));
        Assert.Contains("caller:Block", LastArguments(behavior, BehaviorActivateProbe));
        Assert.Contains($"selection:{position.X},{position.Y},{position.Z}", LastArguments(block, BlockActivateProbe));
        Assert.Contains("tree:power=15", LastArguments(block, BlockActivateProbe));
        Assert.Contains($"selection:{position.X},{position.Y},{position.Z}", LastArguments(behavior, BehaviorActivateProbe));
        Assert.Contains("tree:power=15", LastArguments(behavior, BehaviorActivateProbe));
    }

    [ServerScenario]
    [RequireGameVersion(">=1.22.7")]
    public void BreakDecor_DispatchesOnBrokenAsDecorAndRemovesTheDecor()
    {
        BlockPos position = SpawnHookBlock();
        Server.RunOnGameThread(() =>
        {
            IWorldChunk chunk = Api!.World.BlockAccessor.GetChunkAtBlockPos(position)
                ?? throw new InvalidOperationException($"The chunk at {position} is not loaded.");
            Block block = Api.World.GetBlock(new AssetLocation(HookBlockCode))!;
            Assert.True(chunk.SetDecor(block, position.ToColumnIndex3d(), BlockFacing.UP));
        });

        Assert.True(Server.Blocks.BreakDecor(position, BlockFacing.UP));

        Block hookBlock = Server.RunOnGameThread(() => Api!.World.GetBlock(new AssetLocation(HookBlockCode))!);
        Assert.True(CallCount(hookBlock, DecorBrokenProbe) > 0);
        Assert.Contains($"pos:{position.X},{position.Y},{position.Z}", LastArguments(hookBlock, DecorBrokenProbe));
        Assert.Null(Server.RunOnGameThread(() => Api!.World.BlockAccessor.GetDecor(position, new DecorBits(BlockFacing.UP))));
    }

    [ServerScenario]
    [RequireGameVersion(">=1.22.7")]
    public void UnderwaterWorldgen_UsesTheTargetBlockHookAndDeterministicPositionSeed()
    {
        BlockPos position = Server.RunOnGameThread(() =>
        {
            BlockPos candidate = Api!.World.DefaultSpawnPosition.AsBlockPos.AddCopy(4, 8, 4);
            Api.World.BlockAccessor.SetBlock(Api.World.GetBlock(new AssetLocation("game:water-still-7"))!.BlockId, candidate);
            return candidate;
        });

        bool placed = Server.Worldgen.TryPlaceBlockForWorldGenUnderwater(
            HookBlockCode, position, BlockFacing.UP, minWaterDepth: 1, maxWaterDepth: 8, seed: 307);

        Assert.True(placed);
        Block block = Server.RunOnGameThread(() => Api!.World.BlockAccessor.GetBlock(position));
        Assert.Equal("PharosHookMod.PharosHookBlock", block.GetType().FullName);
        Assert.Equal(1, CallCount(block, UnderwaterWorldgenProbe));
        Assert.Contains($"pos:{position.X},{position.Y},{position.Z}", LastArguments(block, UnderwaterWorldgenProbe));
        Assert.Contains("1 | 8", LastArguments(block, UnderwaterWorldgenProbe));
    }

    [ServerScenario]
    [RequireGameVersion(">=1.22.7")]
    public void Worldgen_UsesTheTargetBlocksDeterministicPlacementHook()
    {
        BlockPos position = Server.RunOnGameThread(() => Api!.World.DefaultSpawnPosition.AsBlockPos.AddCopy(5, 8, 5));
        Block block = Server.RunOnGameThread(() => Api!.World.GetBlock(new AssetLocation(HookBlockCode))!);
        long callsBefore = CallCount(block, WorldgenProbe);

        _ = Server.Worldgen.TryPlaceBlockForWorldGen(HookBlockCode, position, BlockFacing.UP, seed: 307);

        Assert.True(CallCount(block, WorldgenProbe) > callsBefore);
        Assert.Contains($"pos:{position.X},{position.Y},{position.Z}", LastArguments(block, WorldgenProbe));
        Assert.Contains("facing:up", LastArguments(block, WorldgenProbe));
    }

    [ServerScenario]
    [RequireGameVersion(">=1.22.7")]
    public void SnowDriver_DispatchesAllBlockSnowHooks()
    {
        BlockPos position = SpawnHookBlock();
        Block block = Server.RunOnGameThread(() => Api!.World.GetBlock(new AssetLocation(HookBlockCode))!);
        long[] callsBefore = [CallCount(block, AllowSnowProbe), CallCount(block, SnowLevelProbe), CallCount(block, SnowVariantProbe), CallCount(block, SnowUpdateProbe)];

        _ = Server.Snow.AllowsSnow(position);
        _ = Server.Snow.LevelAt(position);
        _ = Server.Snow.SnowCoveredVariantAt(position, 0.5f);
        Server.Snow.PerformSnowLevelUpdate(position, "game:snowlayer-1", 0.5f);

        string[] signatures = [AllowSnowProbe, SnowLevelProbe, SnowVariantProbe, SnowUpdateProbe];
        for (int index = 0; index < signatures.Length; index++)
        {
            Assert.True(CallCount(block, signatures[index]) > callsBefore[index], $"Snow driver did not call {signatures[index]}.");
            Assert.Contains($"pos:{position.X},{position.Y},{position.Z}", LastArguments(block, signatures[index]));
        }
        Assert.Contains("0.5", LastArguments(block, SnowVariantProbe));
        Assert.Contains("game:snowlayer-1", LastArguments(block, SnowUpdateProbe));
    }

    [ServerScenario]
    [RequireGameVersion(">=1.22.7")]
    public void BlockTickDriver_DispatchesTheTickPredicateAndCallback()
    {
        BlockPos position = SpawnHookBlock();
        Block block = Server.RunOnGameThread(() => Api!.World.BlockAccessor.GetBlock(position));
        EnableFixtureHook(block, "EnableServerTicksForCoverage");
        Server.BlockTicks.Pause();
        long shouldTickBefore = CallCount(block, ShouldTickProbe);
        long serverTickBefore = CallCount(block, ServerTickProbe);

        try
        {
            Assert.True(Server.BlockTicks.Tick(position, seed: 307));
        }
        finally
        {
            Server.BlockTicks.Resume();
        }

        Assert.True(CallCount(block, ShouldTickProbe) > shouldTickBefore);
        Assert.True(CallCount(block, ServerTickProbe) > serverTickBefore);
        Assert.Contains($"pos:{position.X},{position.Y},{position.Z}", LastArguments(block, ShouldTickProbe));
        Assert.Contains($"pos:{position.X},{position.Y},{position.Z}", LastArguments(block, ServerTickProbe));
        Assert.Contains("issue-307-tick", LastArguments(block, ServerTickProbe));
    }

    [ServerScenario]
    [RequireGameVersion(">=1.22.7")]
    public async Task DropsDriver_DispatchesBlockAndBehaviorGetDrops()
    {
        ServerTestPlayer player = await CreateTestPlayerAsync(PlayerNames.Next());
        BlockPos position = Server.RunOnGameThread(() => player.Entity!.Pos.AsBlockPos.AddCopy(2, -1, 0));
        this.SetBlock(position, HookBlockCode);
        (Block block, BlockBehavior behavior) = HookBlockAt(position);

        DropDistribution drops = Server.Blocks.Drops(position, player.Player, rolls: 1);

        Assert.Equal(1, drops.Rolls);
        Assert.True(CallCount(block, BlockDropsProbe) > 0);
        Assert.True(CallCount(behavior, BehaviorDropsProbe) > 0);
        Assert.Contains($"pos:{position.X},{position.Y},{position.Z}", LastArguments(block, BlockDropsProbe));
        Assert.Contains($"pos:{position.X},{position.Y},{position.Z}", LastArguments(behavior, BehaviorDropsProbe));
        Assert.Contains($"player:{player.Player!.PlayerName}", LastArguments(block, BlockDropsProbe));
        Assert.Contains("player:", LastArguments(behavior, BehaviorDropsProbe));
    }

    [ServerScenario]
    [RequireGameVersion(">=1.22.7")]
    public async Task BreakAndCollectDispatchesEveryBlockBreakHook()
    {
        ServerTestPlayer player = await CreateTestPlayerAsync(PlayerNames.Next());
        Server.RunOnGameThread(() => player.Player!.WorldData.CurrentGameMode = EnumGameMode.Survival);
        BlockPos position = Server.RunOnGameThread(() => player.Entity!.Pos.AsBlockPos.AddCopy(2, -1, 0));
        this.SetBlock(position, HookBlockCode);
        (Block block, BlockBehavior behavior) = HookBlockAt(position);

        _ = await Server.Blocks.BreakAndCollectAsync(player, position);

        Assert.Equal(0, Server.GetBlock(position).Id);
        Assert.True(CallCount(block, BlockBrokenProbe) > 0);
        Assert.True(CallCount(behavior, BehaviorBrokenWithMultiplierProbe) > 0);
        Assert.True(CallCount(behavior, BehaviorBrokenProbe) > 0);
        Assert.Contains($"pos:{position.X},{position.Y},{position.Z}", LastArguments(block, BlockBrokenProbe));
        Assert.Contains($"pos:{position.X},{position.Y},{position.Z}", LastArguments(behavior, BehaviorBrokenWithMultiplierProbe));
        Assert.Contains($"pos:{position.X},{position.Y},{position.Z}", LastArguments(behavior, BehaviorBrokenProbe));
    }

    [ServerScenario]
    [RequireGameVersion(">=1.22.7")]
    public async Task ExplodeAsyncDispatchesBlockAndBehaviorExplosionHooks()
    {
        ServerTestPlayer player = await CreateTestPlayerAsync(PlayerNames.Next());
        BlockPos position = Server.RunOnGameThread(() => player.Entity!.Pos.AsBlockPos.AddCopy(4, 0, 0));
        this.SetBlock(position, HookBlockCode);
        (Block block, BlockBehavior behavior) = HookBlockAt(position);

        await Server.World.ExplodeAsync(position, EnumBlastType.RockBlast, destructionRadius: 4, injureRadius: 6);

        Assert.True(CallCount(block, BlockExplodedProbe) > 0 || CallCount(block, BlockExplodedByEntityProbe) > 0);
        Assert.True(CallCount(behavior, BehaviorExplodedProbe) > 0);
        string blockArguments = LastArguments(block, BlockExplodedProbe) + LastArguments(block, BlockExplodedByEntityProbe);
        Assert.Contains($"pos:{position.X},{position.Y},{position.Z}", blockArguments);
        Assert.Contains($"pos:{position.X},{position.Y},{position.Z}", LastArguments(behavior, BehaviorExplodedProbe));
    }

    [ServerScenario]
    [RequireGameVersion(">=1.22.7")]
    public async Task NeighbourUpdateTrace_ObservesTheBlockHookAndBehavior()
    {
        ServerTestPlayer player = await CreateTestPlayerAsync(PlayerNames.Next());
        BlockPos position = Server.RunOnGameThread(() => player.Entity!.Pos.AsBlockPos.AddCopy(2, -1, 0));
        BlockPos neighbour = position.AddCopy(1, 0, 0);
        this.SetBlock(position, HookBlockCode);
        this.SetBlock(neighbour, "game:rock-granite");
        (Block block, BlockBehavior behavior) = HookBlockAt(position);

        using NeighbourUpdateTrace trace = Server.Blocks.TraceNeighbourUpdates(position, radius: 1);
        Server.RunOnGameThread(() => block.OnNeighbourBlockChange(Api!.World, position, neighbour));

        NeighbourUpdate update = await trace.WaitForAsync(position, maxTicks: 20);
        Assert.Equal(position, update.Position);
        Assert.Equal(neighbour, update.Neighbour);
        Assert.True(CallCount(block, OnNeighbourProbe) > 0);
        Assert.True(CallCount(behavior, BehaviorNeighbourProbe) > 0);
        Assert.Contains($"pos:{position.X},{position.Y},{position.Z}", LastArguments(block, OnNeighbourProbe));
        Assert.Contains($"pos:{neighbour.X},{neighbour.Y},{neighbour.Z}", LastArguments(block, OnNeighbourProbe));
        Assert.Contains($"pos:{position.X},{position.Y},{position.Z}", LastArguments(behavior, BehaviorNeighbourProbe));
        Assert.Contains($"pos:{neighbour.X},{neighbour.Y},{neighbour.Z}", LastArguments(behavior, BehaviorNeighbourProbe));
    }

    [ServerScenario]
    [RequireGameVersion(">=1.22.7")]
    public async Task ContactTraceDispatchesEntityCollisionAndInsideHooks()
    {
        ServerTestPlayer player = await CreateTestPlayerAsync(PlayerNames.Next());
        BlockPos position = Server.RunOnGameThread(() => player.Entity!.Pos.AsBlockPos.AddCopy(4, 0, 0));
        this.SetBlock(position, HookBlockCode);
        Block block = Server.RunOnGameThread(() => Api!.World.BlockAccessor.GetBlock(position));
        using ContactTrace trace = Server.Blocks.TraceContacts(position, radius: 2);
        Entity entity = await Server.Entities.SpawnAsync("game:chicken-hen", position.UpCopy(2));

        Assert.NotNull(entity);
        _ = await trace.WaitForAnyAsync(maxTicks: 200);
        Server.Ticks(40);

        Assert.True(CallCount(block, EntityCollideProbe) > 0 || CallCount(block, EntityInsideProbe) > 0);
        IEnumerable<string> arguments = ArgumentHistory(block, EntityCollideProbe).Concat(ArgumentHistory(block, EntityInsideProbe));
        Assert.Contains(arguments, call => call.Contains($"entity:{entity.EntityId}:game:chicken-hen", StringComparison.Ordinal)
            && call.Contains($"pos:{position.X},{position.Y},{position.Z}", StringComparison.Ordinal));
    }

    [ServerScenario]
    [RequireGameVersion(">=1.22.7")]
    public async Task FallingBlockContactDispatchesFallAcceptanceAndLandingHooks()
    {
        ServerTestPlayer player = await CreateTestPlayerAsync(PlayerNames.Next());
        BlockPos position = Server.RunOnGameThread(() => player.Entity!.Pos.AsBlockPos.AddCopy(4, -1, 0));
        this.SetBlock(position, HookBlockCode);
        Block block = Server.RunOnGameThread(() => Api!.World.BlockAccessor.GetBlock(position));
        using ContactTrace trace = Server.Blocks.TraceContacts(position, radius: 2);
        TreeAttribute attributes = new();
        attributes.SetInt("power", 15);

        _ = Server.Blocks.CanAcceptFallOnto(position, "game:sand-granite", attributes);
        _ = Server.Blocks.OnFallOnto(position, "game:sand-granite", attributes);

        ContactEvent fall = await trace.WaitForAsync(ContactHook.FallOnto, position, maxTicks: 1);

        Assert.True(CallCount(block, CanAcceptFallOntoProbe) > 0);
        Assert.True(CallCount(block, OnFallOntoProbe) > 0);
        Assert.Equal(0, fall.EntityId);
        Assert.Equal(position, fall.Position);
        Assert.Contains($"pos:{position.X},{position.Y},{position.Z}", LastArguments(block, CanAcceptFallOntoProbe));
        Assert.Contains($"pos:{position.X},{position.Y},{position.Z}", LastArguments(block, OnFallOntoProbe));
        Assert.Contains("block:game:sand-granite", LastArguments(block, CanAcceptFallOntoProbe));
        Assert.Contains("tree:power=15", LastArguments(block, OnFallOntoProbe));
    }

    private BlockPos SpawnHookBlock()
    {
        BlockPos position = Server.RunOnGameThread(() => Api!.World.DefaultSpawnPosition.AsBlockPos.AddCopy(2, 1, 2));
        this.SetBlock(position, HookBlockCode);
        return position;
    }

    private (Block Block, BlockBehavior Behavior) HookBlockAt(BlockPos position)
    {
        return Server.RunOnGameThread(() =>
        {
            Block block = Api!.World.BlockAccessor.GetBlock(position);
            BlockBehavior behavior = Assert.Single(block.BlockBehaviors,
                candidate => candidate.GetType().FullName == "PharosHookMod.PharosHookBlockBehavior");
            return (block, behavior);
        });
    }

    private sealed record HookInvocationContext(
        ICoreAPI Api,
        IWorldAccessor World,
        IBlockAccessor BlockAccessor,
        IWorldChunk Chunk,
        Block Block,
        BlockBehavior Behavior,
        IPlayer Player,
        Entity Entity,
        BlockPos Position,
        BlockFacing Face,
        BlockSelection Selection,
        ItemStack Stack,
        ItemSlot Slot,
        TreeAttribute Tree,
        StringBuilder Builder);

    private static IEnumerable<string> VirtualMemberSignatures(Type type) =>
        type.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly)
            .Where(method => method.IsVirtual && !method.IsFinal)
            .Select(method => method.ToString() ?? throw new InvalidOperationException($"{type.FullName} contains a virtual method without a signature."));

    private static void AssertSet(string label, IEnumerable<string> expectedValues, IEnumerable<string> actualValues, string expectedGameVersion)
    {
        HashSet<string> expected = new(expectedValues, StringComparer.Ordinal);
        HashSet<string> actual = new(actualValues, StringComparer.Ordinal);
        string[] missing = expected.Except(actual, StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
        string[] added = actual.Except(expected, StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
        Assert.True(missing.Length == 0 && added.Length == 0,
            $"{label} in Vintage Story {GameVersion.ShortGameVersion} differs from the {expectedGameVersion} manifest. Missing: [{string.Join("; ", missing)}]. Added: [{string.Join("; ", added)}].");
    }

    private static long CallCount(object probe, string signature)
    {
        MethodInfo method = probe.GetType().GetMethod("CallCount", BindingFlags.Public | BindingFlags.Instance)
            ?? throw new InvalidOperationException($"{probe.GetType().FullName} does not expose its hook counts.");
        return Convert.ToInt64(method.Invoke(probe, [signature]));
    }

    private static string LastArguments(object probe, string signature)
    {
        MethodInfo method = probe.GetType().GetMethod("LastArguments", BindingFlags.Public | BindingFlags.Instance)
            ?? throw new InvalidOperationException($"{probe.GetType().FullName} does not expose its last hook arguments.");
        return (string?)method.Invoke(probe, [signature]) ?? "";
    }

    private static IReadOnlyList<string> ArgumentHistory(object probe, string signature)
    {
        MethodInfo method = probe.GetType().GetMethod("ArgumentHistory", BindingFlags.Public | BindingFlags.Instance)
            ?? throw new InvalidOperationException($"{probe.GetType().FullName} does not expose its hook argument history.");
        return (IReadOnlyList<string>?)method.Invoke(probe, [signature]) ?? [];
    }

    private static void EnableFixtureHook(object probe, string methodName)
    {
        MethodInfo method = probe.GetType().GetMethod(methodName, BindingFlags.Public | BindingFlags.Instance)
            ?? throw new InvalidOperationException($"{probe.GetType().FullName} does not expose {methodName}.");
        method.Invoke(probe, null);
    }

    private void AssertManifestRouteProofs(string scenario, BlockPos position, string blockCode, params object[] probes)
    {
        JObject manifest = JObject.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "block-hook-manifest.json")));
        string fullScenario = $"{nameof(BlockHookCoverageTests)}.{scenario}";
        JToken[] rows = manifest["blockMembers"]!.Where(row => row!["driverScenario"]!.Value<string>() == fullScenario).ToArray();
        Assert.NotEmpty(rows);

        foreach (JToken row in rows)
        {
            string probeKey = row["probeKey"]!.Value<string>()!;
            string signature = row["signature"]!.Value<string>()!;
            string[] observedArguments = probes
                .Where(probe => CallCount(probe, probeKey) > 0)
                .Select(probe => LastArguments(probe, probeKey))
                .ToArray();
            Assert.NotEmpty(observedArguments);
            string arguments = string.Join("\n", observedArguments);
            if (signature.Contains("BlockPos", StringComparison.Ordinal))
            {
                Assert.Contains($"pos:{position.X},{position.Y},{position.Z}", arguments);
            }
            if (signature.Contains("BlockSelection", StringComparison.Ordinal))
            {
                Assert.Contains($"selection:{position.X},{position.Y},{position.Z}", arguments);
            }
            if (signature.Contains("ItemStack", StringComparison.Ordinal))
            {
                Assert.Contains($"item:{blockCode}", arguments);
            }
            if (signature.Contains("BlockFacing", StringComparison.Ordinal))
            {
                Assert.Contains(BlockFacing.UP.ToString(), arguments);
            }
        }
    }
}
