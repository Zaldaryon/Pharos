using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Text;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;

namespace PharosHookMod;

public sealed class PharosHookModSystem : ModSystem
{
    public override void Start(ICoreAPI api)
    {
        api.RegisterBlockClass("PharosHookBlock", typeof(PharosHookBlock));
        api.RegisterBlockBehaviorClass("PharosHookBlockBehavior", typeof(PharosHookBlockBehavior));
        api.RegisterBlockEntityClass("PharosHookBlockEntity", typeof(PharosHookBlockEntity));
        api.RegisterBlockEntityBehaviorClass("PharosHookBehavior", typeof(PharosHookBehavior));
    }
}

/// <summary>A block entity that records each virtual hook for the surface coverage scenarios.</summary>
public sealed class PharosHookBlockEntity : BlockEntity
{
    private readonly ConcurrentDictionary<string, int> _calls = new(StringComparer.Ordinal);

    public int StoredItemId { get; private set; }

    public string StoredItemCode { get; private set; } = "";

    public string ResolvedItemCode { get; private set; } = "";

    public int LastPacketId { get; private set; }

    public byte[] LastPacketData { get; private set; } = Array.Empty<byte>();

    public void SetStoredCollectible(string code, int legacyId)
    {
        StoredItemCode = code;
        StoredItemId = legacyId;
        ResolvedItemCode = "";
    }

    public int CallCount(string hook) => _calls.GetValueOrDefault(hook);

    private void Record(string hook, int parameterCount)
    {
        string key = $"{hook}/{parameterCount}";
        _calls.AddOrUpdate(key, 1, static (_, count) => count + 1);
    }

    public override void CreateBehaviors(Block block, IWorldAccessor worldForResolve)
    {
        base.CreateBehaviors(block, worldForResolve);
        Record(nameof(CreateBehaviors), 2);
    }

    public override void Initialize(ICoreAPI api)
    {
        base.Initialize(api);
        Record(nameof(Initialize), 1);
    }

    public override long RegisterGameTickListener(Action<float> onGameTick, int millisecondInterval, int initialDelayOffsetMs = 0)
    {
        Record("RegisterGameTickListener.Single", 0);
        return base.RegisterGameTickListener(onGameTick, millisecondInterval, initialDelayOffsetMs);
    }

    public override long RegisterGameTickListener(Action<IWorldAccessor, BlockPos, float> onGameTick, int millisecondInterval, int initialDelayOffsetMs = 0)
    {
        Record("RegisterGameTickListener.World", 0);
        return base.RegisterGameTickListener(onGameTick, millisecondInterval, initialDelayOffsetMs);
    }

    public override void UnregisterGameTickListener(long listenerId)
    {
        Record(nameof(UnregisterGameTickListener), 1);
        base.UnregisterGameTickListener(listenerId);
    }

    public override void UnregisterAllTickListeners()
    {
        Record(nameof(UnregisterAllTickListeners), 0);
        base.UnregisterAllTickListeners();
    }

    public override long RegisterDelayedCallback(Action<float> callback, int delay)
    {
        Record(nameof(RegisterDelayedCallback), 2);
        return base.RegisterDelayedCallback(callback, delay);
    }

    public override void UnregisterDelayedCallback(long listenerId)
    {
        Record(nameof(UnregisterDelayedCallback), 1);
        base.UnregisterDelayedCallback(listenerId);
    }

    public override void TickingExceptionHandler(Exception e)
    {
        Record(nameof(TickingExceptionHandler), 1);
    }

    public override void OnBlockRemoved()
    {
        base.OnBlockRemoved();
        Record(nameof(OnBlockRemoved), 0);
    }

    public override void OnExchanged(Block block)
    {
        base.OnExchanged(block);
        Record(nameof(OnExchanged), 1);
    }

    public override void OnBlockBroken(IPlayer? byPlayer = null)
    {
        base.OnBlockBroken(byPlayer);
        Record(nameof(OnBlockBroken), 1);
    }

    public override void HistoryStateRestore()
    {
        base.HistoryStateRestore();
        Record(nameof(HistoryStateRestore), 0);
    }

    public override void OnBlockUnloaded()
    {
        base.OnBlockUnloaded();
        Record(nameof(OnBlockUnloaded), 0);
    }

    public override void OnBlockPlaced(ItemStack? byItemStack = null)
    {
        base.OnBlockPlaced(byItemStack);
        Record(nameof(OnBlockPlaced), 1);
    }

    public override void ToTreeAttributes(ITreeAttribute tree)
    {
        base.ToTreeAttributes(tree);
        tree.SetInt("hookStoredItemId", StoredItemId);
        tree.SetString("hookStoredItemCode", StoredItemCode);
        Record(nameof(ToTreeAttributes), 1);
    }

    public override void FromTreeAttributes(ITreeAttribute tree, IWorldAccessor worldForResolve)
    {
        base.FromTreeAttributes(tree, worldForResolve);
        StoredItemId = tree.GetInt("hookStoredItemId");
        StoredItemCode = tree.GetString("hookStoredItemCode");
        Record(nameof(FromTreeAttributes), 2);
    }

    public override void OnReceivedClientPacket(IPlayer fromPlayer, int packetid, byte[] data)
    {
        base.OnReceivedClientPacket(fromPlayer, packetid, data);
        LastPacketId = packetid;
        LastPacketData = data;
        Record(nameof(OnReceivedClientPacket), 3);
    }

    public override void OnReceivedServerPacket(int packetid, byte[] data)
    {
        base.OnReceivedServerPacket(packetid, data);
        LastPacketId = packetid;
        LastPacketData = data;
        Record(nameof(OnReceivedServerPacket), 2);
        if (Api?.Side == EnumAppSide.Client && packetid == 43)
        {
            ((ICoreClientAPI)Api).Network.SendBlockEntityPacket(Pos, 44, data);
        }
    }

    public override void MarkDirty(bool redrawOnClient = false, IPlayer? skipPlayer = null)
    {
        base.MarkDirty(redrawOnClient, skipPlayer);
        Record(nameof(MarkDirty), 2);
    }

    public override void GetBlockInfo(IPlayer forPlayer, StringBuilder dsc)
    {
        base.GetBlockInfo(forPlayer, dsc);
        Record(nameof(GetBlockInfo), 2);
    }

    public override void OnStoreCollectibleMappings(Dictionary<int, AssetLocation> blockIdMapping, Dictionary<int, AssetLocation> itemIdMapping)
    {
        base.OnStoreCollectibleMappings(blockIdMapping, itemIdMapping);
        if (StoredItemId != 0 && StoredItemCode.Length > 0)
        {
            itemIdMapping[StoredItemId] = new AssetLocation(StoredItemCode);
        }
        Record(nameof(OnStoreCollectibleMappings), 2);
    }

#pragma warning disable CS0618
    [Obsolete("Legacy hook coverage probe.")]
    public override void OnLoadCollectibleMappings(IWorldAccessor worldForNewMappings, Dictionary<int, AssetLocation> oldBlockIdMapping, Dictionary<int, AssetLocation> oldItemIdMapping, int schematicSeed)
    {
        base.OnLoadCollectibleMappings(worldForNewMappings, oldBlockIdMapping, oldItemIdMapping, schematicSeed);
        ResolveStoredCollectible(worldForNewMappings, oldItemIdMapping);
        Record("OnLoadCollectibleMappings.Legacy", 0);
    }
#pragma warning restore CS0618

    public override void OnLoadCollectibleMappings(IWorldAccessor worldForNewMappings, Dictionary<int, AssetLocation> oldBlockIdMapping, Dictionary<int, AssetLocation> oldItemIdMapping, int schematicSeed, bool resolveImports)
    {
        base.OnLoadCollectibleMappings(worldForNewMappings, oldBlockIdMapping, oldItemIdMapping, schematicSeed, resolveImports);
        ResolveStoredCollectible(worldForNewMappings, oldItemIdMapping);
        Record("OnLoadCollectibleMappings.ResolveImports", 0);
    }

    // Only the explicit tessellation-probe scenario enables this marker.
    public volatile bool ThrowOnTessellation;
    public volatile bool UseCustomTessellation;

    public override bool OnTesselation(ITerrainMeshPool mesher, ITesselatorAPI tessThreadTesselator)
    {
        Record(nameof(OnTesselation), 2);
        if (ThrowOnTessellation) throw new InvalidOperationException("pharos test tessellation marker");
        if (UseCustomTessellation)
        {
            tessThreadTesselator.TesselateBlock(Block, out MeshData mesh);
            Array.Fill(mesh.ClimateColorMapIds, (byte)2);
            Array.Fill(mesh.SeasonColorMapIds, (byte)3);
            mesher.AddMeshData(mesh, new ColorMapData(3, 2, 100, 50, false), EnumLodPool.FarDistanceOnly);
            return true;
        }
        return base.OnTesselation(mesher, tessThreadTesselator);
    }

    public override void OnPlacementBySchematic(ICoreServerAPI api, IBlockAccessor blockAccessor, BlockPos pos, Dictionary<int, Dictionary<int, int>> replaceBlocks, int centerrockblockid, Block layerBlock, bool resolveImports)
    {
        base.OnPlacementBySchematic(api, blockAccessor, pos, replaceBlocks, centerrockblockid, layerBlock, resolveImports);
        Record(nameof(OnPlacementBySchematic), 7);
    }

    private void ResolveStoredCollectible(IWorldAccessor world, Dictionary<int, AssetLocation> oldItemIdMapping)
    {
        if (oldItemIdMapping.TryGetValue(StoredItemId, out AssetLocation? code) && code is not null)
        {
            ResolvedItemCode = world.GetItem(code)?.Code?.ToString() ?? "";
        }
    }
}

/// <summary>A behavior attached through the block asset and dispatched by its block entity.</summary>
public sealed class PharosHookBehavior : BlockEntityBehavior
{
    private readonly ConcurrentDictionary<string, int> _calls = new(StringComparer.Ordinal);

    public PharosHookBehavior(BlockEntity blockentity) : base(blockentity) { }

    public int CallCount(string hook) => _calls.GetValueOrDefault(hook);

    private void Record(string hook, int parameterCount)
    {
        string key = $"{hook}/{parameterCount}";
        _calls.AddOrUpdate(key, 1, static (_, count) => count + 1);
    }

    public override void Initialize(ICoreAPI api, JsonObject properties)
    {
        base.Initialize(api, properties);
        Record(nameof(Initialize), 2);
    }

    public override void OnBlockRemoved()
    {
        base.OnBlockRemoved();
        Record(nameof(OnBlockRemoved), 0);
    }

    public override void OnBlockUnloaded()
    {
        base.OnBlockUnloaded();
        Record(nameof(OnBlockUnloaded), 0);
    }

    public override void OnBlockBroken(IPlayer? byPlayer = null)
    {
        base.OnBlockBroken(byPlayer);
        Record(nameof(OnBlockBroken), 1);
    }

    public override void OnBlockPlaced(ItemStack? byItemStack = null)
    {
        base.OnBlockPlaced(byItemStack);
        Record(nameof(OnBlockPlaced), 1);
    }

    public override void ToTreeAttributes(ITreeAttribute tree)
    {
        base.ToTreeAttributes(tree);
        Record(nameof(ToTreeAttributes), 1);
    }

    public override void FromTreeAttributes(ITreeAttribute tree, IWorldAccessor worldForResolve)
    {
        base.FromTreeAttributes(tree, worldForResolve);
        Record(nameof(FromTreeAttributes), 2);
    }

    public override void OnReceivedClientPacket(IPlayer fromPlayer, int packetid, byte[] data)
    {
        base.OnReceivedClientPacket(fromPlayer, packetid, data);
        Record(nameof(OnReceivedClientPacket), 3);
    }

    public override void OnReceivedServerPacket(int packetid, byte[] data)
    {
        base.OnReceivedServerPacket(packetid, data);
        Record(nameof(OnReceivedServerPacket), 2);
    }

    public override void GetBlockInfo(IPlayer forPlayer, StringBuilder dsc)
    {
        base.GetBlockInfo(forPlayer, dsc);
        Record(nameof(GetBlockInfo), 2);
    }

    public override void OnStoreCollectibleMappings(Dictionary<int, AssetLocation> blockIdMapping, Dictionary<int, AssetLocation> itemIdMapping)
    {
        base.OnStoreCollectibleMappings(blockIdMapping, itemIdMapping);
        Record(nameof(OnStoreCollectibleMappings), 2);
    }

#pragma warning disable CS0618
    [Obsolete("Legacy hook coverage probe.")]
    public override void OnLoadCollectibleMappings(IWorldAccessor worldForNewMappings, Dictionary<int, AssetLocation> oldBlockIdMapping, Dictionary<int, AssetLocation> oldItemIdMapping, int schematicSeed)
    {
        base.OnLoadCollectibleMappings(worldForNewMappings, oldBlockIdMapping, oldItemIdMapping, schematicSeed);
        Record("OnLoadCollectibleMappings.Legacy", 0);
    }
#pragma warning restore CS0618

    public override void OnLoadCollectibleMappings(IWorldAccessor worldForNewMappings, Dictionary<int, AssetLocation> oldBlockIdMapping, Dictionary<int, AssetLocation> oldItemIdMapping, int schematicSeed, bool resolveImports)
    {
        base.OnLoadCollectibleMappings(worldForNewMappings, oldBlockIdMapping, oldItemIdMapping, schematicSeed, resolveImports);
        Record("OnLoadCollectibleMappings.ResolveImports", 0);
    }

    public override bool OnTesselation(ITerrainMeshPool mesher, ITesselatorAPI tessThreadTesselator)
    {
        Record(nameof(OnTesselation), 2);
        return base.OnTesselation(mesher, tessThreadTesselator);
    }

    public override void OnPlacementBySchematic(ICoreServerAPI api, IBlockAccessor blockAccessor, BlockPos pos, Dictionary<int, Dictionary<int, int>> replaceBlocks, int centerrockblockid, Block layerBlock, bool resolveImports)
    {
        base.OnPlacementBySchematic(api, blockAccessor, pos, replaceBlocks, centerrockblockid, layerBlock, resolveImports);
        Record(nameof(OnPlacementBySchematic), 7);
    }
}
