using System.Reflection;
using Newtonsoft.Json.Linq;
using PharosHookMod;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.MathTools;
using Xunit;
using Zaldaryon.Pharos.Bootstrap;
using Zaldaryon.Pharos.Player;
using Zaldaryon.Pharos.XUnit;

namespace Zaldaryon.Pharos.Tests.Server;

[Collection("Sequential")]
[ServerWorld(seed: 307, playStyle: "surviveandbuild", worldType: "superflat")]
[ServerConfig("allowFallingBlocks", true)]
[ServerMods(FromProject = "../../../TestMods/pharoshookmod/PharosHookMod.csproj")]
#if DEBUG
[ClientMods("../../../TestMods/pharoshookmod/bin/Debug/net10.0")]
#else
[ClientMods("../../../TestMods/pharoshookmod/bin/Release/net10.0")]
#endif
public sealed class BlockHookVisualCoverageTests : ClientServerScenarioBase
{
    private const string HookBlockCode = "pharoshookmod:hooksurface";
    private const string JsonTesselationProbe = "Block.Void OnJsonTesselation(Vintagestory.API.Client.MeshData ByRef, Int32[] ByRef, Vintagestory.API.MathTools.BlockPos, Vintagestory.API.Common.Block[], Int32)";
    private const string DecalTesselationProbe = "Block.Void OnDecalTesselation(Vintagestory.API.Common.IWorldAccessor, Vintagestory.API.Client.MeshData, Vintagestory.API.MathTools.BlockPos)";
    private const string RandomColorAtPositionProbe = "Block.Int32 GetRandomColor(Vintagestory.API.Client.ICoreClientAPI, Vintagestory.API.MathTools.BlockPos, Vintagestory.API.MathTools.BlockFacing, Int32)";
    private const string RandomColorForItemProbe = "Block.Int32 GetRandomColor(Vintagestory.API.Client.ICoreClientAPI, Vintagestory.API.Common.ItemStack)";
    private const string ShouldReceiveClientTicksBlockProbe = "Block.Boolean ShouldReceiveClientParticleTicks(Vintagestory.API.Common.IWorldAccessor, Vintagestory.API.Common.IPlayer, Vintagestory.API.MathTools.BlockPos, Boolean ByRef)";
    private const string ShouldReceiveClientTicksBehaviorProbe = "BlockBehavior.Boolean ShouldReceiveClientParticleTicks(Vintagestory.API.Common.IWorldAccessor, Vintagestory.API.Common.IPlayer, Vintagestory.API.MathTools.BlockPos, Vintagestory.API.Common.EnumHandling ByRef)";
    private const string AsyncClientParticleBlockProbe = "Block.Void OnAsyncClientParticleTick(Vintagestory.API.Client.IAsyncParticleManager, Vintagestory.API.MathTools.BlockPos, Single, Single)";
    private const string AsyncClientParticleBehaviorProbe = "BlockBehavior.Void OnAsyncClientParticleTick(Vintagestory.API.Client.IAsyncParticleManager, Vintagestory.API.MathTools.BlockPos, Single, Single)";
    private const string InteractStartBlockProbe = "Block.Boolean OnBlockInteractStart(Vintagestory.API.Common.IWorldAccessor, Vintagestory.API.Common.IPlayer, Vintagestory.API.Common.BlockSelection)";
    private const string InteractStepBlockProbe = "Block.Boolean OnBlockInteractStep(Single, Vintagestory.API.Common.IWorldAccessor, Vintagestory.API.Common.IPlayer, Vintagestory.API.Common.BlockSelection)";
    private const string InteractCancelBlockProbe = "Block.Boolean OnBlockInteractCancel(Single, Vintagestory.API.Common.IWorldAccessor, Vintagestory.API.Common.IPlayer, Vintagestory.API.Common.BlockSelection, Vintagestory.API.Common.EnumItemUseCancelReason)";
    private const string InteractStopBlockProbe = "Block.Void OnBlockInteractStop(Single, Vintagestory.API.Common.IWorldAccessor, Vintagestory.API.Common.IPlayer, Vintagestory.API.Common.BlockSelection)";
    private const string InteractStartBehaviorProbe = "BlockBehavior.Boolean OnBlockInteractStart(Vintagestory.API.Common.IWorldAccessor, Vintagestory.API.Common.IPlayer, Vintagestory.API.Common.BlockSelection, Vintagestory.API.Common.EnumHandling ByRef)";
    private const string InteractStepBehaviorProbe = "BlockBehavior.Boolean OnBlockInteractStep(Single, Vintagestory.API.Common.IWorldAccessor, Vintagestory.API.Common.IPlayer, Vintagestory.API.Common.BlockSelection, Vintagestory.API.Common.EnumHandling ByRef)";
    private const string InteractCancelBehaviorProbe = "BlockBehavior.Boolean OnBlockInteractCancel(Single, Vintagestory.API.Common.IWorldAccessor, Vintagestory.API.Common.IPlayer, Vintagestory.API.Common.BlockSelection, Vintagestory.API.Common.EnumHandling ByRef)";
    private const string InteractStopBehaviorProbe = "BlockBehavior.Void OnBlockInteractStop(Single, Vintagestory.API.Common.IWorldAccessor, Vintagestory.API.Common.IPlayer, Vintagestory.API.Common.BlockSelection, Vintagestory.API.Common.EnumHandling ByRef)";
    private const string GettingBrokenProbe = "Block.Single OnGettingBroken(Vintagestory.API.Common.IPlayer, Vintagestory.API.Common.BlockSelection, Vintagestory.API.Common.ItemSlot, Single, Single, Int32)";

    protected override HeadlessClientOptions ClientOptions => new()
    {
        BootMode = ClientBootMode.Engine,
        Width = 640,
        Height = 360,
    };

    [ClientServerScenario(TimeoutMs = 600_000)]
    [RequireGameVersion(">=1.22.7")]
    public async Task EngineClientVisualHooksReceiveChunkAndParticleCalls()
    {
        await Session!.StepFramesAsync(60);
        BlockPos position = Client!.RunOnClientThread(() => GroundInFront(2));
        Block clientBlock = Client.RunOnClientThread(() => Client.Client.api.World.GetBlock(new AssetLocation(HookBlockCode))
            ?? throw new InvalidOperationException($"Test mod block '{HookBlockCode}' was not loaded on the client."));
        Block clientFallingBlock = Client.RunOnClientThread(() => Client.Client.api.World.GetBlock(new AssetLocation("pharoshookmod:hookfalling"))
            ?? throw new InvalidOperationException("Test mod falling block 'pharoshookmod:hookfalling' was not loaded on the client."));
        BlockBehavior clientParticleBehavior = Client.RunOnClientThread(() => Assert.Single(clientBlock.BlockBehaviors,
            candidate => candidate.GetType().FullName == "PharosHookMod.PharosHookBlockBehavior"));
        Client.RunOnClientThread(() => InvokeFixtureHook(clientParticleBehavior, "EnableClientParticleTicksForCoverage"));
        Client.RunOnClientThread(() => InvokeFixtureHook(clientParticleBehavior, "EnableBlockInteractionsForCoverage"));

        JObject hookManifest = JObject.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "block-hook-manifest.json")));
        string visualScenario = $"{nameof(BlockHookVisualCoverageTests)}.{nameof(EngineClientVisualHooksReceiveChunkAndParticleCalls)}";
        List<(string ProbeKey, string Signature, object Probe, long Before)> visualHookCalls = [];
        foreach (JToken row in hookManifest["blockMembers"]!.Where(row => row!["driverScenario"]!.Value<string>() == visualScenario))
        {
            string probeKey = row["probeKey"]!.Value<string>()!;
            string signature = row["signature"]!.Value<string>()!;
            object probe = row["declaringType"]!.Value<string>() switch
            {
                "BlockBehavior" => clientParticleBehavior,
                "Block" when signature.Contains("GetRandomColor(Vintagestory.API.Client.ICoreClientAPI, Vintagestory.API.Common.ItemStack)", StringComparison.Ordinal) => clientFallingBlock,
                "Block" => clientBlock,
                string declaringType => throw new InvalidOperationException($"Unknown visual hook declaring type {declaringType}.")
            };
            visualHookCalls.Add((probeKey, signature, probe, CallCount(probe, probeKey)));
        }

        long jsonBefore = CallCount(clientBlock, JsonTesselationProbe);
        long positionColorBefore = CallCount(clientBlock, RandomColorAtPositionProbe);
        long decalBefore = CallCount(clientBlock, DecalTesselationProbe);
        long gettingBrokenBefore = CallCount(clientBlock, GettingBrokenProbe);
        long itemColorBefore = CallCount(clientFallingBlock, RandomColorForItemProbe);
        long shouldClientTicksBlockBefore = CallCount(clientBlock, ShouldReceiveClientTicksBlockProbe);
        long shouldClientTicksBehaviorBefore = CallCount(clientParticleBehavior, ShouldReceiveClientTicksBehaviorProbe);
        long asyncParticleBlockBefore = CallCount(clientBlock, AsyncClientParticleBlockProbe);
        long asyncParticleBehaviorBefore = CallCount(clientParticleBehavior, AsyncClientParticleBehaviorProbe);
        Dictionary<string, long> interactionBlockBefore = new(StringComparer.Ordinal)
        {
            [InteractStartBlockProbe] = CallCount(clientBlock, InteractStartBlockProbe),
            [InteractStepBlockProbe] = CallCount(clientBlock, InteractStepBlockProbe),
            [InteractCancelBlockProbe] = CallCount(clientBlock, InteractCancelBlockProbe),
            [InteractStopBlockProbe] = CallCount(clientBlock, InteractStopBlockProbe),
        };
        Dictionary<string, long> interactionBehaviorBefore = new(StringComparer.Ordinal)
        {
            [InteractStartBehaviorProbe] = CallCount(clientParticleBehavior, InteractStartBehaviorProbe),
            [InteractStepBehaviorProbe] = CallCount(clientParticleBehavior, InteractStepBehaviorProbe),
            [InteractCancelBehaviorProbe] = CallCount(clientParticleBehavior, InteractCancelBehaviorProbe),
            [InteractStopBehaviorProbe] = CallCount(clientParticleBehavior, InteractStopBehaviorProbe),
        };

        Server.RunOnGameThread(() =>
        {
            Block serverBlock = Server!.Api.World.GetBlock(new AssetLocation(HookBlockCode))
                ?? throw new InvalidOperationException($"Test mod block '{HookBlockCode}' was not loaded on the server.");
            Server.Api.World.BlockAccessor.SetBlock(serverBlock.BlockId, position);
            Server.Api.World.BlockAccessor.MarkBlockDirty(position);
        });

        await WaitStepUntilAsync(
            () => Client!.RunOnClientThread(() => Client.Client.World.BlockAccessor.GetBlock(position).Code?.ToString() == HookBlockCode),
            maxFrames: 600);
        await WaitStepUntilAsync(
            () => CallCount(clientBlock, AsyncClientParticleBlockProbe) > asyncParticleBlockBefore
                && CallCount(clientParticleBehavior, AsyncClientParticleBehaviorProbe) > asyncParticleBehaviorBefore,
            maxFrames: 600);

        Assert.True(CallCount(clientBlock, ShouldReceiveClientTicksBlockProbe) > shouldClientTicksBlockBefore,
            "The client block scanner did not ask whether the fixture should receive particle ticks.");
        Assert.True(CallCount(clientParticleBehavior, ShouldReceiveClientTicksBehaviorProbe) > shouldClientTicksBehaviorBefore,
            "The client block scanner did not ask the fixture behavior whether it should receive particle ticks.");
        Assert.Contains($"world:{EnumAppSide.Client}", LastArguments(clientBlock, ShouldReceiveClientTicksBlockProbe));
        Assert.Contains($"pos:{position.X},{position.Y},{position.Z}", LastArguments(clientBlock, ShouldReceiveClientTicksBlockProbe));
        Assert.Contains($"pos:{position.X},{position.Y},{position.Z}", LastArguments(clientParticleBehavior, ShouldReceiveClientTicksBehaviorProbe));
        Assert.Contains("player:", LastArguments(clientParticleBehavior, ShouldReceiveClientTicksBehaviorProbe));
        Assert.DoesNotContain("player:null", LastArguments(clientParticleBehavior, ShouldReceiveClientTicksBehaviorProbe));
        Assert.Contains("particle-manager:", LastArguments(clientBlock, AsyncClientParticleBlockProbe));
        Assert.Contains($"pos:{position.X},{position.Y},{position.Z}", LastArguments(clientBlock, AsyncClientParticleBlockProbe));
        Assert.Contains("particle-manager:", LastArguments(clientParticleBehavior, AsyncClientParticleBehaviorProbe));
        Assert.Contains($"pos:{position.X},{position.Y},{position.Z}", LastArguments(clientParticleBehavior, AsyncClientParticleBehaviorProbe));

        Assert.True(await Session.Blocks.UseAsync(position), "The client did not send a use action to the hook block.");
        Assert.True(await Session.Blocks.AimAtAsync(position), "The client could not aim at the hook block for a held interaction.");
        Client.Controls.Press(PlayerAction.Use);
        try
        {
            await Session.StepFramesAsync(8);
        }
        finally
        {
            Client.Controls.Release(PlayerAction.Use);
        }
        await Session.StepFramesAsync(2);
        foreach ((string signature, long before) in interactionBlockBefore)
        {
            Assert.True(CallCount(clientBlock, signature) > before, $"The client interaction did not call {signature}.");
            Assert.Contains($"selection:{position.X},{position.Y},{position.Z}", LastArguments(clientBlock, signature));
        }
        foreach ((string signature, long before) in interactionBehaviorBefore)
        {
            Assert.True(CallCount(clientParticleBehavior, signature) > before, $"The client interaction did not call {signature}.");
            Assert.Contains($"selection:{position.X},{position.Y},{position.Z}", LastArguments(clientParticleBehavior, signature));
        }
        AssertValidCancelReason(clientBlock, InteractCancelBlockProbe);
        AssertValidBehaviorHandling(clientParticleBehavior, InteractCancelBehaviorProbe);
        Client.RunOnClientThread(() => InvokeFixtureHook(clientParticleBehavior, "DisableBlockInteractionsForCoverage"));
        int retessellated = 0;
        Client.RunOnClientThread(() => Client.Client.api.World.BlockAccessor.MarkBlockDirty(
            position,
            () => Interlocked.Exchange(ref retessellated, 1)));
        await WaitStepUntilAsync(() => Volatile.Read(ref retessellated) == 1, maxFrames: 600);

        Assert.True(CallCount(clientBlock, JsonTesselationProbe) > jsonBefore,
            "The targeted chunk did not call Block.OnJsonTesselation on the hook block.");
        Assert.Contains($"pos:{position.X},{position.Y},{position.Z}", LastArguments(clientBlock, JsonTesselationProbe));

        const string pickaxeCode = "game:pickaxe-copper";
        ServerPlayer.GiveItem(pickaxeCode);
        bool pickaxeArrived = await TryStepUntilAsync(
            () => Client!.RunOnClientThread(() => Client.TestPlayer.Inventory.Hotbar?.Any(slot =>
                slot?.Itemstack?.Collectible.Code.ToString() == pickaxeCode) == true),
            maxFrames: 120);
        Assert.True(pickaxeArrived, "The survival player's copper pickaxe never reached the client hotbar");
        int pickaxeSlot = Client!.RunOnClientThread(() =>
        {
            IInventory hotbar = Client.TestPlayer.Inventory.Hotbar!;
            return Enumerable.Range(0, hotbar.Count).First(index =>
                hotbar[index]?.Itemstack?.Collectible.Code.ToString() == pickaxeCode);
        });
        Client.Input.PressKey(pickaxeSlot == 9 ? GlKeys.Number0 : GlKeys.Number1 + pickaxeSlot);
        await Session.StepFramesAsync(2);
        Assert.Equal(pickaxeSlot, Client.RunOnClientThread(() => Client.Client.player.InventoryManager.ActiveHotbarSlotNumber));
        bool pickaxeSelectedOnServer = await TryStepUntilAsync(
            () => Server!.RunOnGameThread(() => ServerPlayer.Player?.InventoryManager.ActiveHotbarSlotNumber == pickaxeSlot),
            maxFrames: 120);
        Assert.True(pickaxeSelectedOnServer, "The server never observed the survival player's copper pickaxe selection");

        Assert.True(await Session.Blocks.AimAtAsync(position), $"The client could not aim at the hook block at {position}.");
        Client.Controls.Press(PlayerAction.Attack);
        try
        {
            await Client.Decals.WaitForDecalAsync(position, maxFrames: 600);
        }
        finally
        {
            Client.Controls.Release(PlayerAction.Attack);
        }

        Assert.True(CallCount(clientBlock, DecalTesselationProbe) > decalBefore,
            "The engine did not call Block.OnDecalTesselation while meshing the block's crack decal.");
        Assert.Contains($"pos:{position.X},{position.Y},{position.Z}", LastArguments(clientBlock, DecalTesselationProbe));

        const string finishingPickaxeCode = "game:pickaxe-steel";
        ServerPlayer.GiveItem(finishingPickaxeCode);
        bool finishingPickaxeArrived = await TryStepUntilAsync(
            () => Client!.RunOnClientThread(() => Client.TestPlayer.Inventory.Hotbar?.Any(slot =>
                slot?.Itemstack?.Collectible.Code.ToString() == finishingPickaxeCode) == true),
            maxFrames: 120);
        Assert.True(finishingPickaxeArrived, "The survival player's steel pickaxe never reached the client hotbar");
        int finishingPickaxeSlot = Client!.RunOnClientThread(() =>
        {
            IInventory hotbar = Client.TestPlayer.Inventory.Hotbar!;
            return Enumerable.Range(0, hotbar.Count).First(index =>
                hotbar[index]?.Itemstack?.Collectible.Code.ToString() == finishingPickaxeCode);
        });
        Client.Input.PressKey(finishingPickaxeSlot == 9 ? GlKeys.Number0 : GlKeys.Number1 + finishingPickaxeSlot);
        await Session.StepFramesAsync(2);
        Assert.Equal(finishingPickaxeSlot, Client.RunOnClientThread(() => Client.Client.player.InventoryManager.ActiveHotbarSlotNumber));
        bool finishingPickaxeSelectedOnServer = await TryStepUntilAsync(
            () => Server!.RunOnGameThread(() => ServerPlayer.Player?.InventoryManager.ActiveHotbarSlotNumber == finishingPickaxeSlot),
            maxFrames: 120);
        Assert.True(finishingPickaxeSelectedOnServer, "The server never observed the survival player's steel pickaxe selection");

        // Engine-mode mining advances with client frames; allow slower headless Windows clients
        // enough time to finish breaking this stone fixture. The earlier copper-pickaxe pass
        // already exercised real resistance and crack-decal progression; make only the final
        // strike quick so this visual-hook check does not depend on the runner's render speed.
        Client.RunOnClientThread(() => clientBlock.Resistance = 0.05f);
        Server.RunOnGameThread(() =>
        {
            Block serverBlock = Server!.Api.World.GetBlock(new AssetLocation(HookBlockCode))
                ?? throw new InvalidOperationException($"Test mod block '{HookBlockCode}' was not loaded on the server.");
            serverBlock.Resistance = 0.05f;
        });
        Assert.True(await Session.Blocks.BreakAsync(position, maxFrames: 300),
            "The hook block did not break through the engine interaction path.");
        Assert.True(CallCount(clientBlock, GettingBrokenProbe) > gettingBrokenBefore,
            "The client mining interaction did not call Block.OnGettingBroken.");
        string gettingBrokenArguments = LastArguments(clientBlock, GettingBrokenProbe);
        Assert.Contains($"selection:{position.X},{position.Y},{position.Z}", gettingBrokenArguments);
        Assert.Contains("player:", gettingBrokenArguments);
        Assert.DoesNotContain("player:null", gettingBrokenArguments);
        Assert.True(CallCount(clientBlock, RandomColorAtPositionProbe) > positionColorBefore,
            "Breaking the hook block did not call the particle-color Block.GetRandomColor overload.");
        Assert.Contains($"pos:{position.X},{position.Y},{position.Z}", LastArguments(clientBlock, RandomColorAtPositionProbe));

        BlockPos fallingPosition = position.UpCopy(8);
        Server.RunOnGameThread(() =>
        {
            Block serverFallingBlock = Server!.Api.World.GetBlock(new AssetLocation("pharoshookmod:hookfalling"))
                ?? throw new InvalidOperationException("Test mod falling block 'pharoshookmod:hookfalling' was not loaded on the server.");
            BlockPos supportPosition = fallingPosition.DownCopy();
            int supportBlockId = Server.Api.World.GetBlock(new AssetLocation("game:rock-granite"))!.BlockId;
            int airBlockId = Server.Api.World.GetBlock(new AssetLocation("game:air"))!.BlockId;
            Server.Api.World.BlockAccessor.SetBlock(supportBlockId, supportPosition);
            Server.Api.World.BlockAccessor.SetBlock(serverFallingBlock.BlockId, fallingPosition);
            Server.Api.World.BlockAccessor.SetBlock(airBlockId, supportPosition);
            Server.Api.World.BlockAccessor.TriggerNeighbourBlockUpdate(supportPosition);
        });
        await Server.WaitTickUntilAsync(
            () => Server.RunOnGameThread(() => Server.Api.World.LoadedEntities.Values.Any(
                entity => entity.Alive && entity.GetType().Name == "EntityBlockFalling")),
            maxTicks: 200,
            conditionDescription: "the hook block to enter the engine falling-block pipeline");
        await WaitStepUntilAsync(
            () => CallCount(clientFallingBlock, RandomColorForItemProbe) > itemColorBefore,
            maxFrames: 600);
        Assert.Contains("item:pharoshookmod:hookfalling", LastArguments(clientFallingBlock, RandomColorForItemProbe));

        Client.RunOnClientThread(() =>
        {
            PharosHookBlock hookBlock = Assert.IsType<PharosHookBlock>(clientBlock);
            _ = hookBlock.GetColor(Client.Client.api, position);
            _ = hookBlock.GetColorWithoutTint(Client.Client.api, position);
            _ = hookBlock.GetSelectionColor(Client.Client.api, position);
            MeshData decalMesh = new(1);
            MeshData blockMesh = new(1);
            hookBlock.GetDecal(Client.Client.api.World, position, new CoverageTextureSource(), ref decalMesh, ref blockMesh);
        });

        foreach ((string probeKey, string signature, object probe, long before) in visualHookCalls)
        {
            Assert.True(CallCount(probe, probeKey) > before,
                $"The engine client route did not call the fixture for {probeKey}.");
            string arguments = LastArguments(probe, probeKey);
            Assert.NotEmpty(arguments);
            Assert.DoesNotContain("null", arguments);
            if (signature.Contains("BlockPos", StringComparison.Ordinal))
            {
                Assert.Contains($"pos:{position.X},{position.Y},{position.Z}", arguments);
            }
            if (signature.Contains("ItemStack", StringComparison.Ordinal))
            {
                Assert.Contains("item:pharoshookmod:hookfalling", arguments);
            }
        }
    }

    private BlockPos GroundInFront(int distance)
    {
        EntityPos player = Client!.Client.EntityPlayer.Pos;
        return new BlockPos((int)Math.Floor(player.X) + distance, (int)Math.Floor(player.Y) - 1, (int)Math.Floor(player.Z), 0);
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
            ?? throw new InvalidOperationException($"{probe.GetType().FullName} does not expose its hook arguments.");
        return (string?)method.Invoke(probe, [signature]) ?? "";
    }

    private static void InvokeFixtureHook(object probe, string methodName)
    {
        MethodInfo method = probe.GetType().GetMethod(methodName, BindingFlags.Public | BindingFlags.Instance)
            ?? throw new InvalidOperationException($"{probe.GetType().FullName} does not expose {methodName}.");
        method.Invoke(probe, null);
    }

    private sealed class CoverageTextureSource : ITexPositionSource
    {
        public TextureAtlasPosition? this[string textureCode] => null;

        public Size2i? AtlasSize => null;
    }

    private static void AssertValidCancelReason(object probe, string signature)
    {
        string reason = LastArguments(probe, signature).Split(" | ", StringSplitOptions.TrimEntries).Last();
        Assert.True(Enum.TryParse(reason, out EnumItemUseCancelReason _),
            $"The engine passed an unknown block interaction cancellation reason '{reason}'.");
    }

    private static void AssertValidBehaviorHandling(object probe, string signature)
    {
        string handling = LastArguments(probe, signature).Split(" | ", StringSplitOptions.TrimEntries).Last();
        Assert.True(Enum.TryParse(handling, out EnumHandling _),
            $"The engine passed an unknown block behavior handling value '{handling}'.");
    }
}
