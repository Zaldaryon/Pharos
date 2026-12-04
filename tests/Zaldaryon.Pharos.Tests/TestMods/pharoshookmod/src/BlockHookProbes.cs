#pragma warning disable CS0618, CS0672 // Obsolete engine hooks are intentionally overridden for exhaustive coverage.

using System.Collections.Concurrent;
using System.Globalization;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;

namespace PharosHookMod;

/// <summary>Block fixture that records the exact virtual hook and copied argument values.</summary>
public sealed partial class PharosHookBlock : Block
{
    private BlockHookProbeLog? _hookLog;
    private int _serverTicksEnabled;
    private BlockHookProbeLog HookLog => System.Threading.LazyInitializer.EnsureInitialized(ref _hookLog)!;

    public void EnableServerTicksForCoverage() => System.Threading.Interlocked.Exchange(ref _serverTicksEnabled, 1);

    public long CallCount(string signature) => HookLog.CallCount(signature);

    public string? LastArguments(string signature) => HookLog.LastArguments(signature);

    public IReadOnlyList<string> ArgumentHistory(string signature) => HookLog.ArgumentHistory(signature);

    private void Record(string signature, params object?[] arguments) => HookLog.Record(signature, arguments);

    public override global::System.String ClimateColorMapForMap
    {
        get
        {
            Record("Block.System.String get_ClimateColorMapForMap()");
            if (BlockHookProbeLog.BaseCallsSuppressed) return default!;
            return base.ClimateColorMapForMap;
        }
    }
    public override global::System.Boolean ForFluidsLayer
    {
        get
        {
            Record("Block.Boolean get_ForFluidsLayer()");
            if (BlockHookProbeLog.BaseCallsSuppressed) return default!;
            return base.ForFluidsLayer;
        }
    }
    public override global::System.Int32 Id
    {
        get
        {
            Record("Block.Int32 get_Id()");
            if (BlockHookProbeLog.BaseCallsSuppressed) return default!;
            return base.Id;
        }
    }
    public override global::Vintagestory.API.Common.EnumItemClass ItemClass
    {
        get
        {
            Record("Block.Vintagestory.API.Common.EnumItemClass get_ItemClass()");
            if (BlockHookProbeLog.BaseCallsSuppressed) return default!;
            return base.ItemClass;
        }
    }
    public override global::System.String RemapToLiquidsLayer
    {
        get
        {
            Record("Block.System.String get_RemapToLiquidsLayer()");
            if (BlockHookProbeLog.BaseCallsSuppressed) return default!;
            return base.RemapToLiquidsLayer;
        }
    }
    public override global::System.String SeasonColorMapForMap
    {
        get
        {
            Record("Block.System.String get_SeasonColorMapForMap()");
            if (BlockHookProbeLog.BaseCallsSuppressed) return default!;
            return base.SeasonColorMapForMap;
        }
    }
    public override void Activate(global::Vintagestory.API.Common.IWorldAccessor world, global::Vintagestory.API.Common.Caller caller, global::Vintagestory.API.Common.BlockSelection blockSel, global::Vintagestory.API.Datastructures.ITreeAttribute activationArgs)
    {
        Record("Block.Void Activate(Vintagestory.API.Common.IWorldAccessor, Vintagestory.API.Common.Caller, Vintagestory.API.Common.BlockSelection, Vintagestory.API.Datastructures.ITreeAttribute)", world, caller, blockSel, activationArgs);
        if (BlockHookProbeLog.BaseCallsSuppressed) return;
        base.Activate(world, caller, blockSel, activationArgs);
    }
    public override void AddExtraHeldItemInfoPostMaterial(global::Vintagestory.API.Common.ItemSlot inSlot, global::System.Text.StringBuilder dsc, global::Vintagestory.API.Common.IWorldAccessor world)
    {
        Record("Block.Void AddExtraHeldItemInfoPostMaterial(Vintagestory.API.Common.ItemSlot, System.Text.StringBuilder, Vintagestory.API.Common.IWorldAccessor)", inSlot, dsc, world);
        if (BlockHookProbeLog.BaseCallsSuppressed) return;
        base.AddExtraHeldItemInfoPostMaterial(inSlot, dsc, world);
    }
    public override void AddMiningTierInfo(global::System.Text.StringBuilder sb)
    {
        Record("Block.Void AddMiningTierInfo(System.Text.StringBuilder)", sb);
        if (BlockHookProbeLog.BaseCallsSuppressed) return;
        base.AddMiningTierInfo(sb);
    }
    public override void AddMiningTierInfo(global::System.Text.StringBuilder sb, global::Vintagestory.API.Common.IWorldAccessor world, global::Vintagestory.API.MathTools.BlockPos pos)
    {
        Record("Block.Void AddMiningTierInfo(System.Text.StringBuilder, Vintagestory.API.Common.IWorldAccessor, Vintagestory.API.MathTools.BlockPos)", sb, world, pos);
        if (BlockHookProbeLog.BaseCallsSuppressed) return;
        base.AddMiningTierInfo(sb, world, pos);
    }
    public override global::System.Boolean AllowSnowCoverage(global::Vintagestory.API.Common.IWorldAccessor world, global::Vintagestory.API.MathTools.BlockPos blockPos)
    {
        Record("Block.Boolean AllowSnowCoverage(Vintagestory.API.Common.IWorldAccessor, Vintagestory.API.MathTools.BlockPos)", world, blockPos);
        if (BlockHookProbeLog.BaseCallsSuppressed) return default!;
        return base.AllowSnowCoverage(world, blockPos);
    }
    public override global::System.Boolean CanAcceptFallOnto(global::Vintagestory.API.Common.IWorldAccessor world, global::Vintagestory.API.MathTools.BlockPos pos, global::Vintagestory.API.Common.Block fallingBlock, global::Vintagestory.API.Datastructures.TreeAttribute blockEntityAttributes)
    {
        Record("Block.Boolean CanAcceptFallOnto(Vintagestory.API.Common.IWorldAccessor, Vintagestory.API.MathTools.BlockPos, Vintagestory.API.Common.Block, Vintagestory.API.Datastructures.TreeAttribute)", world, pos, fallingBlock, blockEntityAttributes);
        if (BlockHookProbeLog.BaseCallsSuppressed) return default!;
        return base.CanAcceptFallOnto(world, pos, fallingBlock, blockEntityAttributes);
    }
    public override global::System.Boolean CanAttachBlockAt(global::Vintagestory.API.Common.IBlockAccessor blockAccessor, global::Vintagestory.API.Common.Block block, global::Vintagestory.API.MathTools.BlockPos pos, global::Vintagestory.API.MathTools.BlockFacing blockFace, global::Vintagestory.API.MathTools.Cuboidi attachmentArea)
    {
        Record("Block.Boolean CanAttachBlockAt(Vintagestory.API.Common.IBlockAccessor, Vintagestory.API.Common.Block, Vintagestory.API.MathTools.BlockPos, Vintagestory.API.MathTools.BlockFacing, Vintagestory.API.MathTools.Cuboidi)", blockAccessor, block, pos, blockFace, attachmentArea);
        if (BlockHookProbeLog.BaseCallsSuppressed) return default!;
        return base.CanAttachBlockAt(blockAccessor, block, pos, blockFace, attachmentArea);
    }
    public override global::System.Boolean CanCreatureSpawnOn(global::Vintagestory.API.Common.IBlockAccessor blockAccessor, global::Vintagestory.API.MathTools.BlockPos pos, global::Vintagestory.API.Common.Entities.EntityProperties type, global::Vintagestory.API.Common.Entities.BaseSpawnConditions sc)
    {
        Record("Block.Boolean CanCreatureSpawnOn(Vintagestory.API.Common.IBlockAccessor, Vintagestory.API.MathTools.BlockPos, Vintagestory.API.Common.Entities.EntityProperties, Vintagestory.API.Common.Entities.BaseSpawnConditions)", blockAccessor, pos, type, sc);
        if (BlockHookProbeLog.BaseCallsSuppressed) return default!;
        return base.CanCreatureSpawnOn(blockAccessor, pos, type, sc);
    }
    public override global::System.Boolean CanPlaceBlock(global::Vintagestory.API.Common.IWorldAccessor world, global::Vintagestory.API.Common.IPlayer byPlayer, global::Vintagestory.API.Common.BlockSelection blockSel, ref global::System.String failureCode)
    {
        Record("Block.Boolean CanPlaceBlock(Vintagestory.API.Common.IWorldAccessor, Vintagestory.API.Common.IPlayer, Vintagestory.API.Common.BlockSelection, System.String ByRef)", world, byPlayer, blockSel, failureCode);
        if (BlockHookProbeLog.BaseCallsSuppressed) return default!;
        return base.CanPlaceBlock(world, byPlayer, blockSel, ref failureCode);
    }
    public override void DetermineTopMiddlePos()
    {
        Record("Block.Void DetermineTopMiddlePos()");
        if (BlockHookProbeLog.BaseCallsSuppressed) return;
        base.DetermineTopMiddlePos();
    }
    public override global::System.Boolean DisplacesLiquids(global::Vintagestory.API.Common.IBlockAccessor blockAccess, global::Vintagestory.API.MathTools.BlockPos pos)
    {
        Record("Block.Boolean DisplacesLiquids(Vintagestory.API.Common.IBlockAccessor, Vintagestory.API.MathTools.BlockPos)", blockAccess, pos);
        if (BlockHookProbeLog.BaseCallsSuppressed) return default!;
        return base.DisplacesLiquids(blockAccess, pos);
    }
    public override global::System.Boolean DoEmitSideAo(global::Vintagestory.API.Common.IGeometryTester caller, global::Vintagestory.API.MathTools.BlockFacing facing)
    {
        Record("Block.Boolean DoEmitSideAo(Vintagestory.API.Common.IGeometryTester, Vintagestory.API.MathTools.BlockFacing)", caller, facing);
        if (BlockHookProbeLog.BaseCallsSuppressed) return default!;
        return base.DoEmitSideAo(caller, facing);
    }
    public override global::System.Boolean DoEmitSideAoByFlag(global::Vintagestory.API.Common.IGeometryTester caller, global::Vintagestory.API.MathTools.Vec3iAndFacingFlags vec, global::System.Int32 flags)
    {
        Record("Block.Boolean DoEmitSideAoByFlag(Vintagestory.API.Common.IGeometryTester, Vintagestory.API.MathTools.Vec3iAndFacingFlags, Int32)", caller, vec, flags);
        if (BlockHookProbeLog.BaseCallsSuppressed) return default!;
        return base.DoEmitSideAoByFlag(caller, vec, flags);
    }
    public override global::System.Boolean DoPartialSelection(global::Vintagestory.API.Common.IWorldAccessor world, global::Vintagestory.API.MathTools.BlockPos pos)
    {
        Record("Block.Boolean DoPartialSelection(Vintagestory.API.Common.IWorldAccessor, Vintagestory.API.MathTools.BlockPos)", world, pos);
        if (BlockHookProbeLog.BaseCallsSuppressed) return default!;
        return base.DoPartialSelection(world, pos);
    }
    public override global::System.Boolean DoPlaceBlock(global::Vintagestory.API.Common.IWorldAccessor world, global::Vintagestory.API.Common.IPlayer byPlayer, global::Vintagestory.API.Common.BlockSelection blockSel, global::Vintagestory.API.Common.ItemStack byItemStack)
    {
        Record("Block.Boolean DoPlaceBlock(Vintagestory.API.Common.IWorldAccessor, Vintagestory.API.Common.IPlayer, Vintagestory.API.Common.BlockSelection, Vintagestory.API.Common.ItemStack)", world, byPlayer, blockSel, byItemStack);
        if (BlockHookProbeLog.BaseCallsSuppressed) return default!;
        return base.DoPlaceBlock(world, byPlayer, blockSel, byItemStack);
    }
    public override global::System.Double ExplosionDropChance(global::Vintagestory.API.Common.IWorldAccessor world, global::Vintagestory.API.MathTools.BlockPos pos, global::Vintagestory.API.Common.EnumBlastType blastType)
    {
        Record("Block.Double ExplosionDropChance(Vintagestory.API.Common.IWorldAccessor, Vintagestory.API.MathTools.BlockPos, Vintagestory.API.Common.EnumBlastType)", world, pos, blastType);
        if (BlockHookProbeLog.BaseCallsSuppressed) return default!;
        return base.ExplosionDropChance(world, pos, blastType);
    }
    public override void FreeRAMServer()
    {
        Record("Block.Void FreeRAMServer()");
        if (BlockHookProbeLog.BaseCallsSuppressed) return;
        base.FreeRAMServer();
    }
    public override global::System.Single GetAmbientSoundStrength(global::Vintagestory.API.Common.IWorldAccessor world, global::Vintagestory.API.MathTools.BlockPos pos)
    {
        Record("Block.Single GetAmbientSoundStrength(Vintagestory.API.Common.IWorldAccessor, Vintagestory.API.MathTools.BlockPos)", world, pos);
        if (BlockHookProbeLog.BaseCallsSuppressed) return default!;
        return base.GetAmbientSoundStrength(world, pos);
    }
    public override global::Vintagestory.API.Datastructures.JsonObject GetAttributes(global::Vintagestory.API.Common.IBlockAccessor blockAccessor, global::Vintagestory.API.MathTools.BlockPos pos)
    {
        Record("Block.Vintagestory.API.Datastructures.JsonObject GetAttributes(Vintagestory.API.Common.IBlockAccessor, Vintagestory.API.MathTools.BlockPos)", blockAccessor, pos);
        if (BlockHookProbeLog.BaseCallsSuppressed) return default!;
        return base.GetAttributes(blockAccessor, pos);
    }
    public override T GetBEBehavior<T>(global::Vintagestory.API.MathTools.BlockPos pos)
    {
        Record("Block.T GetBEBehavior[T](Vintagestory.API.MathTools.BlockPos)", pos);
        if (BlockHookProbeLog.BaseCallsSuppressed) return default!;
        return base.GetBEBehavior<T>(pos);
    }
    public override global::System.Double GetBlastResistance(global::Vintagestory.API.Common.IWorldAccessor world, global::Vintagestory.API.MathTools.BlockPos pos, global::Vintagestory.API.MathTools.Vec3f blastDirectionVector, global::Vintagestory.API.Common.EnumBlastType blastType)
    {
        Record("Block.Double GetBlastResistance(Vintagestory.API.Common.IWorldAccessor, Vintagestory.API.MathTools.BlockPos, Vintagestory.API.MathTools.Vec3f, Vintagestory.API.Common.EnumBlastType)", world, pos, blastDirectionVector, blastType);
        if (BlockHookProbeLog.BaseCallsSuppressed) return default!;
        return base.GetBlastResistance(world, pos, blastDirectionVector, blastType);
    }
    public override T GetBlockEntity<T>(global::Vintagestory.API.Common.BlockSelection blockSel)
    {
        Record("Block.T GetBlockEntity[T](Vintagestory.API.Common.BlockSelection)", blockSel);
        if (BlockHookProbeLog.BaseCallsSuppressed) return default!;
        return base.GetBlockEntity<T>(blockSel);
    }
    public override T GetBlockEntity<T>(global::Vintagestory.API.MathTools.BlockPos position)
    {
        Record("Block.T GetBlockEntity[T](Vintagestory.API.MathTools.BlockPos)", position);
        if (BlockHookProbeLog.BaseCallsSuppressed) return default!;
        return base.GetBlockEntity<T>(position);
    }
    public override global::Vintagestory.API.Common.EnumBlockMaterial GetBlockMaterial(global::Vintagestory.API.Common.IBlockAccessor blockAccessor, global::Vintagestory.API.MathTools.BlockPos pos, global::Vintagestory.API.Common.ItemStack stack)
    {
        Record("Block.Vintagestory.API.Common.EnumBlockMaterial GetBlockMaterial(Vintagestory.API.Common.IBlockAccessor, Vintagestory.API.MathTools.BlockPos, Vintagestory.API.Common.ItemStack)", blockAccessor, pos, stack);
        if (BlockHookProbeLog.BaseCallsSuppressed) return default!;
        return base.GetBlockMaterial(blockAccessor, pos, stack);
    }
    public override global::Vintagestory.API.MathTools.Cuboidf[] GetCollisionBoxes(global::Vintagestory.API.Common.IBlockAccessor blockAccessor, global::Vintagestory.API.MathTools.BlockPos pos)
    {
        Record("Block.Vintagestory.API.MathTools.Cuboidf[] GetCollisionBoxes(Vintagestory.API.Common.IBlockAccessor, Vintagestory.API.MathTools.BlockPos)", blockAccessor, pos);
        if (BlockHookProbeLog.BaseCallsSuppressed) return default!;
        return base.GetCollisionBoxes(blockAccessor, pos);
    }
    public override global::System.Int32 GetColor(global::Vintagestory.API.Client.ICoreClientAPI capi, global::Vintagestory.API.MathTools.BlockPos pos)
    {
        Record("Block.Int32 GetColor(Vintagestory.API.Client.ICoreClientAPI, Vintagestory.API.MathTools.BlockPos)", capi, pos);
        if (BlockHookProbeLog.BaseCallsSuppressed) return default!;
        return base.GetColor(capi, pos);
    }
    public override global::System.Int32 GetColorWithoutTint(global::Vintagestory.API.Client.ICoreClientAPI capi, global::Vintagestory.API.MathTools.BlockPos pos)
    {
        Record("Block.Int32 GetColorWithoutTint(Vintagestory.API.Client.ICoreClientAPI, Vintagestory.API.MathTools.BlockPos)", capi, pos);
        if (BlockHookProbeLog.BaseCallsSuppressed) return default!;
        return base.GetColorWithoutTint(capi, pos);
    }
    public override void GetDecal(global::Vintagestory.API.Common.IWorldAccessor world, global::Vintagestory.API.MathTools.BlockPos pos, global::Vintagestory.API.Client.ITexPositionSource decalTexSource, ref global::Vintagestory.API.Client.MeshData decalModelData, ref global::Vintagestory.API.Client.MeshData blockModelData)
    {
        Record("Block.Void GetDecal(Vintagestory.API.Common.IWorldAccessor, Vintagestory.API.MathTools.BlockPos, Vintagestory.API.Client.ITexPositionSource, Vintagestory.API.Client.MeshData ByRef, Vintagestory.API.Client.MeshData ByRef)", world, pos, decalTexSource, decalModelData, blockModelData);
        if (BlockHookProbeLog.BaseCallsSuppressed) return;
        base.GetDecal(world, pos, decalTexSource, ref decalModelData, ref blockModelData);
    }
    public override global::Vintagestory.API.Common.ItemStack[] GetDrops(global::Vintagestory.API.Common.IWorldAccessor world, global::Vintagestory.API.MathTools.BlockPos pos, global::Vintagestory.API.Common.IPlayer byPlayer, global::System.Single dropQuantityMultiplier)
    {
        Record("Block.Vintagestory.API.Common.ItemStack[] GetDrops(Vintagestory.API.Common.IWorldAccessor, Vintagestory.API.MathTools.BlockPos, Vintagestory.API.Common.IPlayer, Single)", world, pos, byPlayer, dropQuantityMultiplier);
        if (BlockHookProbeLog.BaseCallsSuppressed) return default!;
        return base.GetDrops(world, pos, byPlayer, dropQuantityMultiplier);
    }
    public override global::Vintagestory.API.Common.BlockDropItemStack[] GetDropsForHandbook(global::Vintagestory.API.Common.ItemStack handbookStack, global::Vintagestory.API.Common.IPlayer forPlayer)
    {
        Record("Block.Vintagestory.API.Common.BlockDropItemStack[] GetDropsForHandbook(Vintagestory.API.Common.ItemStack, Vintagestory.API.Common.IPlayer)", handbookStack, forPlayer);
        if (BlockHookProbeLog.BaseCallsSuppressed) return default!;
        return base.GetDropsForHandbook(handbookStack, forPlayer);
    }
    protected override global::Vintagestory.API.Common.BlockDropItemStack[] GetHandbookDropsFromBreakDrops(global::Vintagestory.API.Common.ItemStack handbookStack, global::Vintagestory.API.Common.IPlayer forPlayer)
    {
        Record("Block.Vintagestory.API.Common.BlockDropItemStack[] GetHandbookDropsFromBreakDrops(Vintagestory.API.Common.ItemStack, Vintagestory.API.Common.IPlayer)", handbookStack, forPlayer);
        if (BlockHookProbeLog.BaseCallsSuppressed) return default!;
        return base.GetHandbookDropsFromBreakDrops(handbookStack, forPlayer);
    }
    public override global::System.Int32 GetHeatRetention(global::Vintagestory.API.MathTools.BlockPos pos, global::Vintagestory.API.MathTools.BlockFacing facing)
    {
        Record("Block.Int32 GetHeatRetention(Vintagestory.API.MathTools.BlockPos, Vintagestory.API.MathTools.BlockFacing)", pos, facing);
        if (BlockHookProbeLog.BaseCallsSuppressed) return default!;
        return base.GetHeatRetention(pos, facing);
    }
    public override void GetHeldItemInfo(global::Vintagestory.API.Common.ItemSlot inSlot, global::System.Text.StringBuilder dsc, global::Vintagestory.API.Common.IWorldAccessor world, global::System.Boolean withDebugInfo)
    {
        Record("Block.Void GetHeldItemInfo(Vintagestory.API.Common.ItemSlot, System.Text.StringBuilder, Vintagestory.API.Common.IWorldAccessor, Boolean)", inSlot, dsc, world, withDebugInfo);
        if (BlockHookProbeLog.BaseCallsSuppressed) return;
        base.GetHeldItemInfo(inSlot, dsc, world, withDebugInfo);
    }
    public override global::Vintagestory.API.Common.AssetLocation GetHorizontallyFlippedBlockCode(global::Vintagestory.API.MathTools.EnumAxis axis)
    {
        Record("Block.Vintagestory.API.Common.AssetLocation GetHorizontallyFlippedBlockCode(Vintagestory.API.MathTools.EnumAxis)", axis);
        if (BlockHookProbeLog.BaseCallsSuppressed) return default!;
        return base.GetHorizontallyFlippedBlockCode(axis);
    }
    public override T GetInterface<T>(global::Vintagestory.API.Common.IWorldAccessor world, global::Vintagestory.API.MathTools.BlockPos pos)
    {
        Record("Block.T GetInterface[T](Vintagestory.API.Common.IWorldAccessor, Vintagestory.API.MathTools.BlockPos)", world, pos);
        if (BlockHookProbeLog.BaseCallsSuppressed) return default!;
        return base.GetInterface<T>(world, pos);
    }
    public override global::System.Int32 GetLightAbsorption(global::Vintagestory.API.Common.IBlockAccessor blockAccessor, global::Vintagestory.API.MathTools.BlockPos pos)
    {
        Record("Block.Int32 GetLightAbsorption(Vintagestory.API.Common.IBlockAccessor, Vintagestory.API.MathTools.BlockPos)", blockAccessor, pos);
        if (BlockHookProbeLog.BaseCallsSuppressed) return default!;
        return base.GetLightAbsorption(blockAccessor, pos);
    }
    public override global::System.Int32 GetLightAbsorption(global::Vintagestory.API.Common.IWorldChunk chunk, global::Vintagestory.API.MathTools.BlockPos pos)
    {
        Record("Block.Int32 GetLightAbsorption(Vintagestory.API.Common.IWorldChunk, Vintagestory.API.MathTools.BlockPos)", chunk, pos);
        if (BlockHookProbeLog.BaseCallsSuppressed) return default!;
        return base.GetLightAbsorption(chunk, pos);
    }
    public override global::System.Single GetLiquidBarrierHeightOnSide(global::Vintagestory.API.MathTools.BlockFacing face, global::Vintagestory.API.MathTools.BlockPos pos)
    {
        Record("Block.Single GetLiquidBarrierHeightOnSide(Vintagestory.API.MathTools.BlockFacing, Vintagestory.API.MathTools.BlockPos)", face, pos);
        if (BlockHookProbeLog.BaseCallsSuppressed) return default!;
        return base.GetLiquidBarrierHeightOnSide(face, pos);
    }
    public override global::System.String GetLiquidCode(global::Vintagestory.API.Common.IBlockAccessor blockAccessor, global::Vintagestory.API.MathTools.BlockPos pos)
    {
        Record("Block.System.String GetLiquidCode(Vintagestory.API.Common.IBlockAccessor, Vintagestory.API.MathTools.BlockPos)", blockAccessor, pos);
        if (BlockHookProbeLog.BaseCallsSuppressed) return default!;
        return base.GetLiquidCode(blockAccessor, pos);
    }
    public override global::Vintagestory.API.MathTools.Cuboidf GetParticleBreakBox(global::Vintagestory.API.Common.IBlockAccessor blockAccess, global::Vintagestory.API.MathTools.BlockPos pos, global::Vintagestory.API.MathTools.BlockFacing facing)
    {
        Record("Block.Vintagestory.API.MathTools.Cuboidf GetParticleBreakBox(Vintagestory.API.Common.IBlockAccessor, Vintagestory.API.MathTools.BlockPos, Vintagestory.API.MathTools.BlockFacing)", blockAccess, pos, facing);
        if (BlockHookProbeLog.BaseCallsSuppressed) return default!;
        return base.GetParticleBreakBox(blockAccess, pos, facing);
    }
    public override global::Vintagestory.API.MathTools.Cuboidf[] GetParticleCollisionBoxes(global::Vintagestory.API.Common.IBlockAccessor blockAccessor, global::Vintagestory.API.MathTools.BlockPos pos)
    {
        Record("Block.Vintagestory.API.MathTools.Cuboidf[] GetParticleCollisionBoxes(Vintagestory.API.Common.IBlockAccessor, Vintagestory.API.MathTools.BlockPos)", blockAccessor, pos);
        if (BlockHookProbeLog.BaseCallsSuppressed) return default!;
        return base.GetParticleCollisionBoxes(blockAccessor, pos);
    }
    public override global::System.String GetPlacedBlockInfo(global::Vintagestory.API.Common.IWorldAccessor world, global::Vintagestory.API.MathTools.BlockPos pos, global::Vintagestory.API.Common.IPlayer forPlayer)
    {
        Record("Block.System.String GetPlacedBlockInfo(Vintagestory.API.Common.IWorldAccessor, Vintagestory.API.MathTools.BlockPos, Vintagestory.API.Common.IPlayer)", world, pos, forPlayer);
        if (BlockHookProbeLog.BaseCallsSuppressed) return default!;
        return base.GetPlacedBlockInfo(world, pos, forPlayer);
    }
    public override global::Vintagestory.API.Client.WorldInteraction[] GetPlacedBlockInteractionHelp(global::Vintagestory.API.Common.IWorldAccessor world, global::Vintagestory.API.Common.BlockSelection selection, global::Vintagestory.API.Common.IPlayer forPlayer)
    {
        Record("Block.Vintagestory.API.Client.WorldInteraction[] GetPlacedBlockInteractionHelp(Vintagestory.API.Common.IWorldAccessor, Vintagestory.API.Common.BlockSelection, Vintagestory.API.Common.IPlayer)", world, selection, forPlayer);
        if (BlockHookProbeLog.BaseCallsSuppressed) return default!;
        return base.GetPlacedBlockInteractionHelp(world, selection, forPlayer);
    }
    public override global::System.String GetPlacedBlockName(global::Vintagestory.API.Common.IWorldAccessor world, global::Vintagestory.API.MathTools.BlockPos pos)
    {
        Record("Block.System.String GetPlacedBlockName(Vintagestory.API.Common.IWorldAccessor, Vintagestory.API.MathTools.BlockPos)", world, pos);
        if (BlockHookProbeLog.BaseCallsSuppressed) return default!;
        return base.GetPlacedBlockName(world, pos);
    }
    public override global::System.Int32 GetRandomColor(global::Vintagestory.API.Client.ICoreClientAPI capi, global::Vintagestory.API.Common.ItemStack stack)
    {
        Record("Block.Int32 GetRandomColor(Vintagestory.API.Client.ICoreClientAPI, Vintagestory.API.Common.ItemStack)", capi, stack);
        if (BlockHookProbeLog.BaseCallsSuppressed) return default!;
        return base.GetRandomColor(capi, stack);
    }
    public override global::System.Int32 GetRandomColor(global::Vintagestory.API.Client.ICoreClientAPI capi, global::Vintagestory.API.MathTools.BlockPos pos, global::Vintagestory.API.MathTools.BlockFacing facing, global::System.Int32 rndIndex)
    {
        Record("Block.Int32 GetRandomColor(Vintagestory.API.Client.ICoreClientAPI, Vintagestory.API.MathTools.BlockPos, Vintagestory.API.MathTools.BlockFacing, Int32)", capi, pos, facing, rndIndex);
        if (BlockHookProbeLog.BaseCallsSuppressed) return default!;
        return base.GetRandomColor(capi, pos, facing, rndIndex);
    }
    public override global::System.Int32 GetRequiredMiningTier(global::Vintagestory.API.Common.IWorldAccessor world, global::Vintagestory.API.MathTools.BlockPos pos)
    {
        Record("Block.Int32 GetRequiredMiningTier(Vintagestory.API.Common.IWorldAccessor, Vintagestory.API.MathTools.BlockPos)", world, pos);
        if (BlockHookProbeLog.BaseCallsSuppressed) return default!;
        return base.GetRequiredMiningTier(world, pos);
    }
    public override global::System.Single GetResistance(global::Vintagestory.API.Common.IBlockAccessor blockAccessor, global::Vintagestory.API.MathTools.BlockPos pos)
    {
        Record("Block.Single GetResistance(Vintagestory.API.Common.IBlockAccessor, Vintagestory.API.MathTools.BlockPos)", blockAccessor, pos);
        if (BlockHookProbeLog.BaseCallsSuppressed) return default!;
        return base.GetResistance(blockAccessor, pos);
    }
    public override global::System.Int32 GetRetention(global::Vintagestory.API.MathTools.BlockPos pos, global::Vintagestory.API.MathTools.BlockFacing facing, global::Vintagestory.API.Common.EnumRetentionType type)
    {
        Record("Block.Int32 GetRetention(Vintagestory.API.MathTools.BlockPos, Vintagestory.API.MathTools.BlockFacing, Vintagestory.API.Common.EnumRetentionType)", pos, facing, type);
        if (BlockHookProbeLog.BaseCallsSuppressed) return default!;
        return base.GetRetention(pos, facing, type);
    }
    public override global::Vintagestory.API.Common.AssetLocation GetRotatedBlockCode(global::System.Int32 angle)
    {
        Record("Block.Vintagestory.API.Common.AssetLocation GetRotatedBlockCode(Int32)", angle);
        if (BlockHookProbeLog.BaseCallsSuppressed) return default!;
        return base.GetRotatedBlockCode(angle);
    }
    public override global::Vintagestory.API.MathTools.Cuboidf[] GetSelectionBoxes(global::Vintagestory.API.Common.IBlockAccessor blockAccessor, global::Vintagestory.API.MathTools.BlockPos pos)
    {
        Record("Block.Vintagestory.API.MathTools.Cuboidf[] GetSelectionBoxes(Vintagestory.API.Common.IBlockAccessor, Vintagestory.API.MathTools.BlockPos)", blockAccessor, pos);
        if (BlockHookProbeLog.BaseCallsSuppressed) return default!;
        return base.GetSelectionBoxes(blockAccessor, pos);
    }
    public override global::Vintagestory.API.MathTools.Vec4f GetSelectionColor(global::Vintagestory.API.Client.ICoreClientAPI capi, global::Vintagestory.API.MathTools.BlockPos pos)
    {
        Record("Block.Vintagestory.API.MathTools.Vec4f GetSelectionColor(Vintagestory.API.Client.ICoreClientAPI, Vintagestory.API.MathTools.BlockPos)", capi, pos);
        if (BlockHookProbeLog.BaseCallsSuppressed) return default!;
        return base.GetSelectionColor(capi, pos);
    }
    public override global::Vintagestory.API.Common.Block GetSnowCoveredVariant(global::Vintagestory.API.MathTools.BlockPos pos, global::System.Single snowLevel)
    {
        Record("Block.Vintagestory.API.Common.Block GetSnowCoveredVariant(Vintagestory.API.MathTools.BlockPos, Single)", pos, snowLevel);
        if (BlockHookProbeLog.BaseCallsSuppressed) return default!;
        return base.GetSnowCoveredVariant(pos, snowLevel);
    }
    public override global::System.Single GetSnowLevel(global::Vintagestory.API.MathTools.BlockPos pos)
    {
        Record("Block.Single GetSnowLevel(Vintagestory.API.MathTools.BlockPos)", pos);
        if (BlockHookProbeLog.BaseCallsSuppressed) return default!;
        return base.GetSnowLevel(pos);
    }
    public override global::Vintagestory.API.Common.BlockSounds GetSounds(global::Vintagestory.API.Common.IBlockAccessor blockAccessor, global::Vintagestory.API.Common.BlockSelection blockSel, global::Vintagestory.API.Common.ItemStack stack)
    {
        Record("Block.Vintagestory.API.Common.BlockSounds GetSounds(Vintagestory.API.Common.IBlockAccessor, Vintagestory.API.Common.BlockSelection, Vintagestory.API.Common.ItemStack)", blockAccessor, blockSel, stack);
        if (BlockHookProbeLog.BaseCallsSuppressed) return default!;
        return base.GetSounds(blockAccessor, blockSel, stack);
    }
    public override global::Vintagestory.API.Common.BlockSounds GetSounds(global::Vintagestory.API.Common.IBlockAccessor blockAccessor, global::Vintagestory.API.MathTools.BlockPos pos, global::Vintagestory.API.Common.ItemStack stack)
    {
        Record("Block.Vintagestory.API.Common.BlockSounds GetSounds(Vintagestory.API.Common.IBlockAccessor, Vintagestory.API.MathTools.BlockPos, Vintagestory.API.Common.ItemStack)", blockAccessor, pos, stack);
        if (BlockHookProbeLog.BaseCallsSuppressed) return default!;
        return base.GetSounds(blockAccessor, pos, stack);
    }
    public override global::System.Single GetTraversalCost(global::Vintagestory.API.MathTools.BlockPos pos, global::Vintagestory.API.Common.EnumAICreatureType creatureType)
    {
        Record("Block.Single GetTraversalCost(Vintagestory.API.MathTools.BlockPos, Vintagestory.API.Common.EnumAICreatureType)", pos, creatureType);
        if (BlockHookProbeLog.BaseCallsSuppressed) return default!;
        return base.GetTraversalCost(pos, creatureType);
    }
    public override global::Vintagestory.API.Common.AssetLocation GetVerticallyFlippedBlockCode()
    {
        Record("Block.Vintagestory.API.Common.AssetLocation GetVerticallyFlippedBlockCode()");
        if (BlockHookProbeLog.BaseCallsSuppressed) return default!;
        return base.GetVerticallyFlippedBlockCode();
    }
    public override global::System.Boolean HasBehavior(global::System.String type, global::Vintagestory.API.Common.IClassRegistryAPI classRegistry)
    {
        Record("Block.Boolean HasBehavior(System.String, Vintagestory.API.Common.IClassRegistryAPI)", type, classRegistry);
        if (BlockHookProbeLog.BaseCallsSuppressed) return default!;
        return base.HasBehavior(type, classRegistry);
    }
    public override global::System.Boolean HasBehavior(global::System.Type type, global::System.Boolean withInheritance)
    {
        Record("Block.Boolean HasBehavior(System.Type, Boolean)", type, withInheritance);
        if (BlockHookProbeLog.BaseCallsSuppressed) return default!;
        return base.HasBehavior(type, withInheritance);
    }
    public override global::System.Boolean HasBehavior<T>(global::System.Boolean withInheritance)
    {
        Record("Block.Boolean HasBehavior[T](Boolean)", withInheritance);
        if (BlockHookProbeLog.BaseCallsSuppressed) return default!;
        return base.HasBehavior<T>(withInheritance);
    }
    public override global::System.Boolean IsClimbable(global::Vintagestory.API.MathTools.BlockPos pos)
    {
        Record("Block.Boolean IsClimbable(Vintagestory.API.MathTools.BlockPos)", pos);
        if (BlockHookProbeLog.BaseCallsSuppressed) return default!;
        return base.IsClimbable(pos);
    }
    public override global::System.Boolean IsReplacableBy(global::Vintagestory.API.Common.Block block)
    {
        Record("Block.Boolean IsReplacableBy(Vintagestory.API.Common.Block)", block);
        if (BlockHookProbeLog.BaseCallsSuppressed) return default!;
        return base.IsReplacableBy(block);
    }
    public override void LoadTextureSubIdForBlockColor()
    {
        Record("Block.Void LoadTextureSubIdForBlockColor()");
        if (BlockHookProbeLog.BaseCallsSuppressed) return;
        base.LoadTextureSubIdForBlockColor();
    }
    public override void OnAsyncClientParticleTick(global::Vintagestory.API.Client.IAsyncParticleManager manager, global::Vintagestory.API.MathTools.BlockPos pos, global::System.Single windAffectednessAtPos, global::System.Single secondsTicking)
    {
        Record("Block.Void OnAsyncClientParticleTick(Vintagestory.API.Client.IAsyncParticleManager, Vintagestory.API.MathTools.BlockPos, Single, Single)", manager, pos, windAffectednessAtPos, secondsTicking);
        if (BlockHookProbeLog.BaseCallsSuppressed) return;
        base.OnAsyncClientParticleTick(manager, pos, windAffectednessAtPos, secondsTicking);
    }
    public override void OnBeingLookedAt(global::Vintagestory.API.Common.IPlayer byPlayer, global::Vintagestory.API.Common.BlockSelection blockSel, global::System.Boolean firstTick)
    {
        Record("Block.Void OnBeingLookedAt(Vintagestory.API.Common.IPlayer, Vintagestory.API.Common.BlockSelection, Boolean)", byPlayer, blockSel, firstTick);
        if (BlockHookProbeLog.BaseCallsSuppressed) return;
        base.OnBeingLookedAt(byPlayer, blockSel, firstTick);
    }
    public override void OnBlockBroken(global::Vintagestory.API.Common.IWorldAccessor world, global::Vintagestory.API.MathTools.BlockPos pos, global::Vintagestory.API.Common.IPlayer byPlayer, global::System.Single dropQuantityMultiplier)
    {
        Record("Block.Void OnBlockBroken(Vintagestory.API.Common.IWorldAccessor, Vintagestory.API.MathTools.BlockPos, Vintagestory.API.Common.IPlayer, Single)", world, pos, byPlayer, dropQuantityMultiplier);
        if (BlockHookProbeLog.BaseCallsSuppressed) return;
        base.OnBlockBroken(world, pos, byPlayer, dropQuantityMultiplier);
    }
    public override void OnBlockExploded(global::Vintagestory.API.Common.IWorldAccessor world, global::Vintagestory.API.MathTools.BlockPos pos, global::Vintagestory.API.MathTools.BlockPos explosionCenter, global::Vintagestory.API.Common.EnumBlastType blastType)
    {
        Record("Block.Void OnBlockExploded(Vintagestory.API.Common.IWorldAccessor, Vintagestory.API.MathTools.BlockPos, Vintagestory.API.MathTools.BlockPos, Vintagestory.API.Common.EnumBlastType)", world, pos, explosionCenter, blastType);
        if (BlockHookProbeLog.BaseCallsSuppressed) return;
        base.OnBlockExploded(world, pos, explosionCenter, blastType);
    }
    public override void OnBlockExploded(global::Vintagestory.API.Common.IWorldAccessor world, global::Vintagestory.API.MathTools.BlockPos pos, global::Vintagestory.API.MathTools.BlockPos explosionCenter, global::Vintagestory.API.Common.EnumBlastType blastType, global::System.String ignitedByPlayerUid)
    {
        Record("Block.Void OnBlockExploded(Vintagestory.API.Common.IWorldAccessor, Vintagestory.API.MathTools.BlockPos, Vintagestory.API.MathTools.BlockPos, Vintagestory.API.Common.EnumBlastType, System.String)", world, pos, explosionCenter, blastType, ignitedByPlayerUid);
        if (BlockHookProbeLog.BaseCallsSuppressed) return;
        base.OnBlockExploded(world, pos, explosionCenter, blastType, ignitedByPlayerUid);
    }
    public override global::System.Boolean OnBlockInteractCancel(global::System.Single secondsUsed, global::Vintagestory.API.Common.IWorldAccessor world, global::Vintagestory.API.Common.IPlayer byPlayer, global::Vintagestory.API.Common.BlockSelection blockSel, global::Vintagestory.API.Common.EnumItemUseCancelReason cancelReason)
    {
        Record("Block.Boolean OnBlockInteractCancel(Single, Vintagestory.API.Common.IWorldAccessor, Vintagestory.API.Common.IPlayer, Vintagestory.API.Common.BlockSelection, Vintagestory.API.Common.EnumItemUseCancelReason)", secondsUsed, world, byPlayer, blockSel, cancelReason);
        if (BlockHookProbeLog.BaseCallsSuppressed) return default!;
        return base.OnBlockInteractCancel(secondsUsed, world, byPlayer, blockSel, cancelReason);
    }
    public override global::System.Boolean OnBlockInteractStart(global::Vintagestory.API.Common.IWorldAccessor world, global::Vintagestory.API.Common.IPlayer byPlayer, global::Vintagestory.API.Common.BlockSelection blockSel)
    {
        Record("Block.Boolean OnBlockInteractStart(Vintagestory.API.Common.IWorldAccessor, Vintagestory.API.Common.IPlayer, Vintagestory.API.Common.BlockSelection)", world, byPlayer, blockSel);
        if (BlockHookProbeLog.BaseCallsSuppressed) return default!;
        return base.OnBlockInteractStart(world, byPlayer, blockSel);
    }
    public override global::System.Boolean OnBlockInteractStep(global::System.Single secondsUsed, global::Vintagestory.API.Common.IWorldAccessor world, global::Vintagestory.API.Common.IPlayer byPlayer, global::Vintagestory.API.Common.BlockSelection blockSel)
    {
        Record("Block.Boolean OnBlockInteractStep(Single, Vintagestory.API.Common.IWorldAccessor, Vintagestory.API.Common.IPlayer, Vintagestory.API.Common.BlockSelection)", secondsUsed, world, byPlayer, blockSel);
        if (BlockHookProbeLog.BaseCallsSuppressed) return default!;
        return base.OnBlockInteractStep(secondsUsed, world, byPlayer, blockSel);
    }
    public override void OnBlockInteractStop(global::System.Single secondsUsed, global::Vintagestory.API.Common.IWorldAccessor world, global::Vintagestory.API.Common.IPlayer byPlayer, global::Vintagestory.API.Common.BlockSelection blockSel)
    {
        Record("Block.Void OnBlockInteractStop(Single, Vintagestory.API.Common.IWorldAccessor, Vintagestory.API.Common.IPlayer, Vintagestory.API.Common.BlockSelection)", secondsUsed, world, byPlayer, blockSel);
        if (BlockHookProbeLog.BaseCallsSuppressed) return;
        base.OnBlockInteractStop(secondsUsed, world, byPlayer, blockSel);
    }
    public override void OnBlockPlaced(global::Vintagestory.API.Common.IWorldAccessor world, global::Vintagestory.API.MathTools.BlockPos blockPos, global::Vintagestory.API.Common.ItemStack byItemStack)
    {
        Record("Block.Void OnBlockPlaced(Vintagestory.API.Common.IWorldAccessor, Vintagestory.API.MathTools.BlockPos, Vintagestory.API.Common.ItemStack)", world, blockPos, byItemStack);
        if (BlockHookProbeLog.BaseCallsSuppressed) return;
        base.OnBlockPlaced(world, blockPos, byItemStack);
    }
    public override void OnBlockRemoved(global::Vintagestory.API.Common.IWorldAccessor world, global::Vintagestory.API.MathTools.BlockPos pos)
    {
        Record("Block.Void OnBlockRemoved(Vintagestory.API.Common.IWorldAccessor, Vintagestory.API.MathTools.BlockPos)", world, pos);
        if (BlockHookProbeLog.BaseCallsSuppressed) return;
        base.OnBlockRemoved(world, pos);
    }
    public override void OnBrokenAsDecor(global::Vintagestory.API.Common.IWorldAccessor world, global::Vintagestory.API.MathTools.BlockPos pos, global::Vintagestory.API.MathTools.BlockFacing side)
    {
        Record("Block.Void OnBrokenAsDecor(Vintagestory.API.Common.IWorldAccessor, Vintagestory.API.MathTools.BlockPos, Vintagestory.API.MathTools.BlockFacing)", world, pos, side);
        if (BlockHookProbeLog.BaseCallsSuppressed) return;
        base.OnBrokenAsDecor(world, pos, side);
    }
    public override void OnCollectTextures(global::Vintagestory.API.Common.ICoreAPI api, global::Vintagestory.API.Common.ITextureLocationDictionary textureDict)
    {
        Record("Block.Void OnCollectTextures(Vintagestory.API.Common.ICoreAPI, Vintagestory.API.Common.ITextureLocationDictionary)", api, textureDict);
        if (BlockHookProbeLog.BaseCallsSuppressed) return;
        base.OnCollectTextures(api, textureDict);
    }
    public override void OnCreatedByCrafting(global::Vintagestory.API.Common.ItemSlot[] allInputslots, global::Vintagestory.API.Common.ItemSlot outputSlot, global::Vintagestory.API.Common.IRecipeBase byRecipe)
    {
        Record("Block.Void OnCreatedByCrafting(Vintagestory.API.Common.ItemSlot[], Vintagestory.API.Common.ItemSlot, Vintagestory.API.Common.IRecipeBase)", allInputslots, outputSlot, byRecipe);
        if (BlockHookProbeLog.BaseCallsSuppressed) return;
        base.OnCreatedByCrafting(allInputslots, outputSlot, byRecipe);
    }
    public override void OnDecalTesselation(global::Vintagestory.API.Common.IWorldAccessor world, global::Vintagestory.API.Client.MeshData decalMesh, global::Vintagestory.API.MathTools.BlockPos pos)
    {
        Record("Block.Void OnDecalTesselation(Vintagestory.API.Common.IWorldAccessor, Vintagestory.API.Client.MeshData, Vintagestory.API.MathTools.BlockPos)", world, decalMesh, pos);
        if (BlockHookProbeLog.BaseCallsSuppressed) return;
        base.OnDecalTesselation(world, decalMesh, pos);
    }
    public override void OnEntityCollide(global::Vintagestory.API.Common.IWorldAccessor world, global::Vintagestory.API.Common.Entities.Entity entity, global::Vintagestory.API.MathTools.BlockPos pos, global::Vintagestory.API.MathTools.BlockFacing facing, global::Vintagestory.API.MathTools.Vec3d collideSpeed, global::System.Boolean isImpact)
    {
        Record("Block.Void OnEntityCollide(Vintagestory.API.Common.IWorldAccessor, Vintagestory.API.Common.Entities.Entity, Vintagestory.API.MathTools.BlockPos, Vintagestory.API.MathTools.BlockFacing, Vintagestory.API.MathTools.Vec3d, Boolean)", world, entity, pos, facing, collideSpeed, isImpact);
        if (BlockHookProbeLog.BaseCallsSuppressed) return;
        base.OnEntityCollide(world, entity, pos, facing, collideSpeed, isImpact);
    }
    public override void OnEntityInside(global::Vintagestory.API.Common.IWorldAccessor world, global::Vintagestory.API.Common.Entities.Entity entity, global::Vintagestory.API.MathTools.BlockPos pos)
    {
        Record("Block.Void OnEntityInside(Vintagestory.API.Common.IWorldAccessor, Vintagestory.API.Common.Entities.Entity, Vintagestory.API.MathTools.BlockPos)", world, entity, pos);
        if (BlockHookProbeLog.BaseCallsSuppressed) return;
        base.OnEntityInside(world, entity, pos);
    }
    public override global::System.Boolean OnFallOnto(global::Vintagestory.API.Common.IWorldAccessor world, global::Vintagestory.API.MathTools.BlockPos pos, global::Vintagestory.API.Common.Block block, global::Vintagestory.API.Datastructures.TreeAttribute blockEntityAttributes)
    {
        Record("Block.Boolean OnFallOnto(Vintagestory.API.Common.IWorldAccessor, Vintagestory.API.MathTools.BlockPos, Vintagestory.API.Common.Block, Vintagestory.API.Datastructures.TreeAttribute)", world, pos, block, blockEntityAttributes);
        if (BlockHookProbeLog.BaseCallsSuppressed) return default!;
        return base.OnFallOnto(world, pos, block, blockEntityAttributes);
    }
    public override global::System.Single OnGettingBroken(global::Vintagestory.API.Common.IPlayer player, global::Vintagestory.API.Common.BlockSelection blockSel, global::Vintagestory.API.Common.ItemSlot itemslot, global::System.Single remainingResistance, global::System.Single dt, global::System.Int32 counter)
    {
        Record("Block.Single OnGettingBroken(Vintagestory.API.Common.IPlayer, Vintagestory.API.Common.BlockSelection, Vintagestory.API.Common.ItemSlot, Single, Single, Int32)", player, blockSel, itemslot, remainingResistance, dt, counter);
        if (BlockHookProbeLog.BaseCallsSuppressed) return default!;
        return base.OnGettingBroken(player, blockSel, itemslot, remainingResistance, dt, counter);
    }
    public override void OnJsonTesselation(ref global::Vintagestory.API.Client.MeshData sourceMesh, ref global::System.Int32[] lightRgbsByCorner, global::Vintagestory.API.MathTools.BlockPos pos, global::Vintagestory.API.Common.Block[] chunkExtBlocks, global::System.Int32 extIndex3d)
    {
        Record("Block.Void OnJsonTesselation(Vintagestory.API.Client.MeshData ByRef, Int32[] ByRef, Vintagestory.API.MathTools.BlockPos, Vintagestory.API.Common.Block[], Int32)", sourceMesh, lightRgbsByCorner, pos, chunkExtBlocks, extIndex3d);
        if (BlockHookProbeLog.BaseCallsSuppressed) return;
        base.OnJsonTesselation(ref sourceMesh, ref lightRgbsByCorner, pos, chunkExtBlocks, extIndex3d);
    }
    public override void OnLoaded(global::Vintagestory.API.Common.ICoreAPI api)
    {
        Record("Block.Void OnLoaded(Vintagestory.API.Common.ICoreAPI)", api);
        if (BlockHookProbeLog.BaseCallsSuppressed) return;
        base.OnLoaded(api);
    }
    public override void OnNeighbourBlockChange(global::Vintagestory.API.Common.IWorldAccessor world, global::Vintagestory.API.MathTools.BlockPos pos, global::Vintagestory.API.MathTools.BlockPos neibpos)
    {
        Record("Block.Void OnNeighbourBlockChange(Vintagestory.API.Common.IWorldAccessor, Vintagestory.API.MathTools.BlockPos, Vintagestory.API.MathTools.BlockPos)", world, pos, neibpos);
        if (BlockHookProbeLog.BaseCallsSuppressed) return;
        base.OnNeighbourBlockChange(world, pos, neibpos);
    }
    public override global::Vintagestory.API.Common.ItemStack OnPickBlock(global::Vintagestory.API.Common.IWorldAccessor world, global::Vintagestory.API.MathTools.BlockPos pos)
    {
        Record("Block.Vintagestory.API.Common.ItemStack OnPickBlock(Vintagestory.API.Common.IWorldAccessor, Vintagestory.API.MathTools.BlockPos)", world, pos);
        if (BlockHookProbeLog.BaseCallsSuppressed) return default!;
        return base.OnPickBlock(world, pos);
    }
    public override void OnServerGameTick(global::Vintagestory.API.Common.IWorldAccessor world, global::Vintagestory.API.MathTools.BlockPos pos, global::System.Object extra)
    {
        Record("Block.Void OnServerGameTick(Vintagestory.API.Common.IWorldAccessor, Vintagestory.API.MathTools.BlockPos, System.Object)", world, pos, extra);
        if (BlockHookProbeLog.BaseCallsSuppressed) return;
        base.OnServerGameTick(world, pos, extra);
    }
    public override void PerformSnowLevelUpdate(global::Vintagestory.API.Common.IBlockAccessor ba, global::Vintagestory.API.MathTools.BlockPos pos, global::Vintagestory.API.Common.Block newBlock, global::System.Single snowLevel)
    {
        Record("Block.Void PerformSnowLevelUpdate(Vintagestory.API.Common.IBlockAccessor, Vintagestory.API.MathTools.BlockPos, Vintagestory.API.Common.Block, Single)", ba, pos, newBlock, snowLevel);
        if (BlockHookProbeLog.BaseCallsSuppressed) return;
        base.PerformSnowLevelUpdate(ba, pos, newBlock, snowLevel);
    }
    public override global::System.Single RandomSoundPitch(global::Vintagestory.API.Common.IWorldAccessor world)
    {
        Record("Block.Single RandomSoundPitch(Vintagestory.API.Common.IWorldAccessor)", world);
        if (BlockHookProbeLog.BaseCallsSuppressed) return default!;
        return base.RandomSoundPitch(world);
    }
    public override global::System.Boolean ShouldMergeFace(global::System.Int32 facingIndex, global::Vintagestory.API.Common.Block neighbourBlock, global::System.Int32 intraChunkIndex3d)
    {
        Record("Block.Boolean ShouldMergeFace(Int32, Vintagestory.API.Common.Block, Int32)", facingIndex, neighbourBlock, intraChunkIndex3d);
        if (BlockHookProbeLog.BaseCallsSuppressed) return default!;
        return base.ShouldMergeFace(facingIndex, neighbourBlock, intraChunkIndex3d);
    }
    public override global::System.Boolean ShouldPlayAmbientSound(global::Vintagestory.API.Common.IWorldAccessor world, global::Vintagestory.API.MathTools.BlockPos pos)
    {
        Record("Block.Boolean ShouldPlayAmbientSound(Vintagestory.API.Common.IWorldAccessor, Vintagestory.API.MathTools.BlockPos)", world, pos);
        if (BlockHookProbeLog.BaseCallsSuppressed) return default!;
        return base.ShouldPlayAmbientSound(world, pos);
    }
    public override global::System.Boolean ShouldReceiveClientParticleTicks(global::Vintagestory.API.Common.IWorldAccessor world, global::Vintagestory.API.Common.IPlayer player, global::Vintagestory.API.MathTools.BlockPos pos, out global::System.Boolean isWindAffected)
    {
        Record("Block.Boolean ShouldReceiveClientParticleTicks(Vintagestory.API.Common.IWorldAccessor, Vintagestory.API.Common.IPlayer, Vintagestory.API.MathTools.BlockPos, Boolean ByRef)", world, player, pos);
        isWindAffected = default!;
        if (BlockHookProbeLog.BaseCallsSuppressed) return default!;
        return base.ShouldReceiveClientParticleTicks(world, player, pos, out isWindAffected);
    }
    public override global::System.Boolean ShouldReceiveServerGameTicks(global::Vintagestory.API.Common.IWorldAccessor world, global::Vintagestory.API.MathTools.BlockPos pos, global::System.Random offThreadRandom, out global::System.Object extra)
    {
        Record("Block.Boolean ShouldReceiveServerGameTicks(Vintagestory.API.Common.IWorldAccessor, Vintagestory.API.MathTools.BlockPos, System.Random, System.Object ByRef)", world, pos, offThreadRandom);
        extra = default!;
        if (BlockHookProbeLog.BaseCallsSuppressed) return default!;
        if (System.Threading.Volatile.Read(ref _serverTicksEnabled) != 0)
        {
            extra = "issue-307-tick";
            return true;
        }
        return base.ShouldReceiveServerGameTicks(world, pos, offThreadRandom, out extra);
    }
    public override global::System.Boolean SideIsSolid(global::Vintagestory.API.Common.IBlockAccessor blockAccess, global::Vintagestory.API.MathTools.BlockPos pos, global::System.Int32 faceIndex)
    {
        Record("Block.Boolean SideIsSolid(Vintagestory.API.Common.IBlockAccessor, Vintagestory.API.MathTools.BlockPos, Int32)", blockAccess, pos, faceIndex);
        if (BlockHookProbeLog.BaseCallsSuppressed) return default!;
        return base.SideIsSolid(blockAccess, pos, faceIndex);
    }
    public override global::System.Boolean SideIsSolid(global::Vintagestory.API.MathTools.BlockPos pos, global::System.Int32 faceIndex)
    {
        Record("Block.Boolean SideIsSolid(Vintagestory.API.MathTools.BlockPos, Int32)", pos, faceIndex);
        if (BlockHookProbeLog.BaseCallsSuppressed) return default!;
        return base.SideIsSolid(pos, faceIndex);
    }
    public override global::System.String ToString()
    {
        Record("Block.System.String ToString()");
        if (BlockHookProbeLog.BaseCallsSuppressed) return default!;
        return base.ToString();
    }
    public override global::System.Boolean TryPlaceBlock(global::Vintagestory.API.Common.IWorldAccessor world, global::Vintagestory.API.Common.IPlayer byPlayer, global::Vintagestory.API.Common.ItemStack itemstack, global::Vintagestory.API.Common.BlockSelection blockSel, ref global::System.String failureCode)
    {
        Record("Block.Boolean TryPlaceBlock(Vintagestory.API.Common.IWorldAccessor, Vintagestory.API.Common.IPlayer, Vintagestory.API.Common.ItemStack, Vintagestory.API.Common.BlockSelection, System.String ByRef)", world, byPlayer, itemstack, blockSel, failureCode);
        if (BlockHookProbeLog.BaseCallsSuppressed) return default!;
        return base.TryPlaceBlock(world, byPlayer, itemstack, blockSel, ref failureCode);
    }
    public override global::System.Boolean TryPlaceBlockForWorldGen(global::Vintagestory.API.Common.IBlockAccessor blockAccessor, global::Vintagestory.API.MathTools.BlockPos pos, global::Vintagestory.API.MathTools.BlockFacing onBlockFace, global::Vintagestory.API.MathTools.IRandom worldgenRandom, global::Vintagestory.API.Common.BlockPatchAttributes attributes)
    {
        Record("Block.Boolean TryPlaceBlockForWorldGen(Vintagestory.API.Common.IBlockAccessor, Vintagestory.API.MathTools.BlockPos, Vintagestory.API.MathTools.BlockFacing, Vintagestory.API.MathTools.IRandom, Vintagestory.API.Common.BlockPatchAttributes)", blockAccessor, pos, onBlockFace, worldgenRandom, attributes);
        if (BlockHookProbeLog.BaseCallsSuppressed) return default!;
        return base.TryPlaceBlockForWorldGen(blockAccessor, pos, onBlockFace, worldgenRandom, attributes);
    }
    public override global::System.Boolean TryPlaceBlockForWorldGenUnderwater(global::Vintagestory.API.Common.IBlockAccessor blockAccessor, global::Vintagestory.API.MathTools.BlockPos pos, global::Vintagestory.API.MathTools.BlockFacing onBlockFace, global::Vintagestory.API.MathTools.IRandom worldgenRandom, global::System.Int32 minWaterDepth, global::System.Int32 maxWaterDepth, global::Vintagestory.API.Common.BlockPatchAttributes attributes)
    {
        Record("Block.Boolean TryPlaceBlockForWorldGenUnderwater(Vintagestory.API.Common.IBlockAccessor, Vintagestory.API.MathTools.BlockPos, Vintagestory.API.MathTools.BlockFacing, Vintagestory.API.MathTools.IRandom, Int32, Int32, Vintagestory.API.Common.BlockPatchAttributes)", blockAccessor, pos, onBlockFace, worldgenRandom, minWaterDepth, maxWaterDepth, attributes);
        if (BlockHookProbeLog.BaseCallsSuppressed) return default!;
        return base.TryPlaceBlockForWorldGenUnderwater(blockAccessor, pos, onBlockFace, worldgenRandom, minWaterDepth, maxWaterDepth, attributes);
    }

}

/// <summary>Block behavior fixture that records the exact virtual hook and copied arguments.</summary>
public sealed partial class PharosHookBlockBehavior : BlockBehavior
{
    private BlockHookProbeLog? _hookLog;
    private int _clientParticleTicksEnabled;
    private int _blockInteractionsEnabled;
    private BlockHookProbeLog HookLog => System.Threading.LazyInitializer.EnsureInitialized(ref _hookLog)!;

    public PharosHookBlockBehavior(Block block) : base(block) { }

    public void EnableClientParticleTicksForCoverage() => System.Threading.Interlocked.Exchange(ref _clientParticleTicksEnabled, 1);
    public void EnableBlockInteractionsForCoverage() => System.Threading.Interlocked.Exchange(ref _blockInteractionsEnabled, 1);

    public long CallCount(string signature) => HookLog.CallCount(signature);

    public string? LastArguments(string signature) => HookLog.LastArguments(signature);

    public IReadOnlyList<string> ArgumentHistory(string signature) => HookLog.ArgumentHistory(signature);

    private void Record(string signature, params object?[] arguments) => HookLog.Record(signature, arguments);

    public override void Activate(global::Vintagestory.API.Common.IWorldAccessor world, global::Vintagestory.API.Common.Caller caller, global::Vintagestory.API.Common.BlockSelection blockSel, global::Vintagestory.API.Datastructures.ITreeAttribute activationArgs, ref global::Vintagestory.API.Common.EnumHandling handled)
    {
        Record("BlockBehavior.Void Activate(Vintagestory.API.Common.IWorldAccessor, Vintagestory.API.Common.Caller, Vintagestory.API.Common.BlockSelection, Vintagestory.API.Datastructures.ITreeAttribute, Vintagestory.API.Common.EnumHandling ByRef)", world, caller, blockSel, activationArgs, handled);
        if (BlockHookProbeLog.BaseCallsSuppressed) return;
        base.Activate(world, caller, blockSel, activationArgs, ref handled);
    }
    public override global::System.Boolean CanAttachBlockAt(global::Vintagestory.API.Common.IBlockAccessor world, global::Vintagestory.API.Common.Block block, global::Vintagestory.API.MathTools.BlockPos pos, global::Vintagestory.API.MathTools.BlockFacing blockFace, ref global::Vintagestory.API.Common.EnumHandling handling, global::Vintagestory.API.MathTools.Cuboidi attachmentArea)
    {
        Record("BlockBehavior.Boolean CanAttachBlockAt(Vintagestory.API.Common.IBlockAccessor, Vintagestory.API.Common.Block, Vintagestory.API.MathTools.BlockPos, Vintagestory.API.MathTools.BlockFacing, Vintagestory.API.Common.EnumHandling ByRef, Vintagestory.API.MathTools.Cuboidi)", world, block, pos, blockFace, handling, attachmentArea);
        if (BlockHookProbeLog.BaseCallsSuppressed) return default!;
        return base.CanAttachBlockAt(world, block, pos, blockFace, ref handling, attachmentArea);
    }
    public override global::System.Boolean CanCreatureSpawnOn(global::Vintagestory.API.Common.IBlockAccessor blockAccessor, global::Vintagestory.API.MathTools.BlockPos pos, global::Vintagestory.API.Common.Entities.EntityProperties type, global::Vintagestory.API.Common.Entities.BaseSpawnConditions sc, ref global::Vintagestory.API.Common.EnumHandling handling)
    {
        Record("BlockBehavior.Boolean CanCreatureSpawnOn(Vintagestory.API.Common.IBlockAccessor, Vintagestory.API.MathTools.BlockPos, Vintagestory.API.Common.Entities.EntityProperties, Vintagestory.API.Common.Entities.BaseSpawnConditions, Vintagestory.API.Common.EnumHandling ByRef)", blockAccessor, pos, type, sc, handling);
        if (BlockHookProbeLog.BaseCallsSuppressed) return default!;
        return base.CanCreatureSpawnOn(blockAccessor, pos, type, sc, ref handling);
    }
    public override global::System.Boolean CanPlaceBlock(global::Vintagestory.API.Common.IWorldAccessor world, global::Vintagestory.API.Common.IPlayer byPlayer, global::Vintagestory.API.Common.BlockSelection blockSel, ref global::Vintagestory.API.Common.EnumHandling handling, ref global::System.String failureCode)
    {
        Record("BlockBehavior.Boolean CanPlaceBlock(Vintagestory.API.Common.IWorldAccessor, Vintagestory.API.Common.IPlayer, Vintagestory.API.Common.BlockSelection, Vintagestory.API.Common.EnumHandling ByRef, System.String ByRef)", world, byPlayer, blockSel, handling, failureCode);
        if (BlockHookProbeLog.BaseCallsSuppressed) return default!;
        return base.CanPlaceBlock(world, byPlayer, blockSel, ref handling, ref failureCode);
    }
    public override global::System.Boolean DoPlaceBlock(global::Vintagestory.API.Common.IWorldAccessor world, global::Vintagestory.API.Common.IPlayer byPlayer, global::Vintagestory.API.Common.BlockSelection blockSel, global::Vintagestory.API.Common.ItemStack byItemStack, ref global::Vintagestory.API.Common.EnumHandling handling)
    {
        Record("BlockBehavior.Boolean DoPlaceBlock(Vintagestory.API.Common.IWorldAccessor, Vintagestory.API.Common.IPlayer, Vintagestory.API.Common.BlockSelection, Vintagestory.API.Common.ItemStack, Vintagestory.API.Common.EnumHandling ByRef)", world, byPlayer, blockSel, byItemStack, handling);
        if (BlockHookProbeLog.BaseCallsSuppressed) return default!;
        return base.DoPlaceBlock(world, byPlayer, blockSel, byItemStack, ref handling);
    }
    public override global::Vintagestory.API.Common.ItemStack[] GetDrops(global::Vintagestory.API.Common.IWorldAccessor world, global::Vintagestory.API.MathTools.BlockPos pos, global::Vintagestory.API.Common.IPlayer byPlayer, ref global::System.Single dropChanceMultiplier, ref global::Vintagestory.API.Common.EnumHandling handling)
    {
        Record("BlockBehavior.Vintagestory.API.Common.ItemStack[] GetDrops(Vintagestory.API.Common.IWorldAccessor, Vintagestory.API.MathTools.BlockPos, Vintagestory.API.Common.IPlayer, Single ByRef, Vintagestory.API.Common.EnumHandling ByRef)", world, pos, byPlayer, dropChanceMultiplier, handling);
        if (BlockHookProbeLog.BaseCallsSuppressed) return default!;
        return base.GetDrops(world, pos, byPlayer, ref dropChanceMultiplier, ref handling);
    }
    public override global::System.Int32 GetHeatRetention(global::Vintagestory.API.MathTools.BlockPos pos, global::Vintagestory.API.MathTools.BlockFacing facing, ref global::Vintagestory.API.Common.EnumHandling handled)
    {
        Record("BlockBehavior.Int32 GetHeatRetention(Vintagestory.API.MathTools.BlockPos, Vintagestory.API.MathTools.BlockFacing, Vintagestory.API.Common.EnumHandling ByRef)", pos, facing, handled);
        if (BlockHookProbeLog.BaseCallsSuppressed) return default!;
        return base.GetHeatRetention(pos, facing, ref handled);
    }
    public override global::System.String GetHeldBlockInfo(global::Vintagestory.API.Common.IWorldAccessor world, global::Vintagestory.API.Common.ItemSlot inSlot)
    {
        Record("BlockBehavior.System.String GetHeldBlockInfo(Vintagestory.API.Common.IWorldAccessor, Vintagestory.API.Common.ItemSlot)", world, inSlot);
        if (BlockHookProbeLog.BaseCallsSuppressed) return default!;
        return base.GetHeldBlockInfo(world, inSlot);
    }
    public override global::Vintagestory.API.Common.AssetLocation GetHorizontallyFlippedBlockCode(global::Vintagestory.API.MathTools.EnumAxis axis, ref global::Vintagestory.API.Common.EnumHandling handling)
    {
        Record("BlockBehavior.Vintagestory.API.Common.AssetLocation GetHorizontallyFlippedBlockCode(Vintagestory.API.MathTools.EnumAxis, Vintagestory.API.Common.EnumHandling ByRef)", axis, handling);
        if (BlockHookProbeLog.BaseCallsSuppressed) return default!;
        return base.GetHorizontallyFlippedBlockCode(axis, ref handling);
    }
    public override global::System.Single GetLiquidBarrierHeightOnSide(global::Vintagestory.API.MathTools.BlockFacing face, global::Vintagestory.API.MathTools.BlockPos pos, ref global::Vintagestory.API.Common.EnumHandling handled)
    {
        Record("BlockBehavior.Single GetLiquidBarrierHeightOnSide(Vintagestory.API.MathTools.BlockFacing, Vintagestory.API.MathTools.BlockPos, Vintagestory.API.Common.EnumHandling ByRef)", face, pos, handled);
        if (BlockHookProbeLog.BaseCallsSuppressed) return default!;
        return base.GetLiquidBarrierHeightOnSide(face, pos, ref handled);
    }
    public override global::System.Single GetMiningSpeedModifier(global::Vintagestory.API.Common.IWorldAccessor world, global::Vintagestory.API.MathTools.BlockPos pos, global::Vintagestory.API.Common.IPlayer byPlayer)
    {
        Record("BlockBehavior.Single GetMiningSpeedModifier(Vintagestory.API.Common.IWorldAccessor, Vintagestory.API.MathTools.BlockPos, Vintagestory.API.Common.IPlayer)", world, pos, byPlayer);
        if (BlockHookProbeLog.BaseCallsSuppressed) return default!;
        return base.GetMiningSpeedModifier(world, pos, byPlayer);
    }
    public override global::System.String GetPlacedBlockInfo(global::Vintagestory.API.Common.IWorldAccessor world, global::Vintagestory.API.MathTools.BlockPos pos, global::Vintagestory.API.Common.IPlayer forPlayer)
    {
        Record("BlockBehavior.System.String GetPlacedBlockInfo(Vintagestory.API.Common.IWorldAccessor, Vintagestory.API.MathTools.BlockPos, Vintagestory.API.Common.IPlayer)", world, pos, forPlayer);
        if (BlockHookProbeLog.BaseCallsSuppressed) return default!;
        return base.GetPlacedBlockInfo(world, pos, forPlayer);
    }
    public override global::Vintagestory.API.Client.WorldInteraction[] GetPlacedBlockInteractionHelp(global::Vintagestory.API.Common.IWorldAccessor world, global::Vintagestory.API.Common.BlockSelection selection, global::Vintagestory.API.Common.IPlayer forPlayer, ref global::Vintagestory.API.Common.EnumHandling handling)
    {
        Record("BlockBehavior.Vintagestory.API.Client.WorldInteraction[] GetPlacedBlockInteractionHelp(Vintagestory.API.Common.IWorldAccessor, Vintagestory.API.Common.BlockSelection, Vintagestory.API.Common.IPlayer, Vintagestory.API.Common.EnumHandling ByRef)", world, selection, forPlayer, handling);
        if (BlockHookProbeLog.BaseCallsSuppressed) return default!;
        return base.GetPlacedBlockInteractionHelp(world, selection, forPlayer, ref handling);
    }
    public override global::System.Int32 GetPlacedBlockInteractionHelpCount(global::Vintagestory.API.Common.IWorldAccessor world, global::Vintagestory.API.Common.BlockSelection selection, global::Vintagestory.API.Common.IPlayer forPlayer, ref global::Vintagestory.API.Common.EnumHandling handling)
    {
        Record("BlockBehavior.Int32 GetPlacedBlockInteractionHelpCount(Vintagestory.API.Common.IWorldAccessor, Vintagestory.API.Common.BlockSelection, Vintagestory.API.Common.IPlayer, Vintagestory.API.Common.EnumHandling ByRef)", world, selection, forPlayer, handling);
        if (BlockHookProbeLog.BaseCallsSuppressed) return default!;
        return base.GetPlacedBlockInteractionHelpCount(world, selection, forPlayer, ref handling);
    }
    public override void GetPlacedBlockName(global::System.Text.StringBuilder sb, global::Vintagestory.API.Common.IWorldAccessor world, global::Vintagestory.API.MathTools.BlockPos pos)
    {
        Record("BlockBehavior.Void GetPlacedBlockName(System.Text.StringBuilder, Vintagestory.API.Common.IWorldAccessor, Vintagestory.API.MathTools.BlockPos)", sb, world, pos);
        if (BlockHookProbeLog.BaseCallsSuppressed) return;
        base.GetPlacedBlockName(sb, world, pos);
    }
    public override global::System.Int32 GetRetention(global::Vintagestory.API.MathTools.BlockPos pos, global::Vintagestory.API.MathTools.BlockFacing facing, global::Vintagestory.API.Common.EnumRetentionType type, ref global::Vintagestory.API.Common.EnumHandling handled)
    {
        Record("BlockBehavior.Int32 GetRetention(Vintagestory.API.MathTools.BlockPos, Vintagestory.API.MathTools.BlockFacing, Vintagestory.API.Common.EnumRetentionType, Vintagestory.API.Common.EnumHandling ByRef)", pos, facing, type, handled);
        if (BlockHookProbeLog.BaseCallsSuppressed) return default!;
        return base.GetRetention(pos, facing, type, ref handled);
    }
    public override global::Vintagestory.API.Common.AssetLocation GetRotatedBlockCode(global::System.Int32 angle, ref global::Vintagestory.API.Common.EnumHandling handling)
    {
        Record("BlockBehavior.Vintagestory.API.Common.AssetLocation GetRotatedBlockCode(Int32, Vintagestory.API.Common.EnumHandling ByRef)", angle, handling);
        if (BlockHookProbeLog.BaseCallsSuppressed) return default!;
        return base.GetRotatedBlockCode(angle, ref handling);
    }
    public override global::Vintagestory.API.Common.AssetLocation GetSnowCoveredBlockCode(global::System.Single snowLevel)
    {
        Record("BlockBehavior.Vintagestory.API.Common.AssetLocation GetSnowCoveredBlockCode(Single)", snowLevel);
        if (BlockHookProbeLog.BaseCallsSuppressed) return default!;
        return base.GetSnowCoveredBlockCode(snowLevel);
    }
    public override global::Vintagestory.API.Common.AssetLocation GetVerticallyFlippedBlockCode(ref global::Vintagestory.API.Common.EnumHandling handling)
    {
        Record("BlockBehavior.Vintagestory.API.Common.AssetLocation GetVerticallyFlippedBlockCode(Vintagestory.API.Common.EnumHandling ByRef)", handling);
        if (BlockHookProbeLog.BaseCallsSuppressed) return default!;
        return base.GetVerticallyFlippedBlockCode(ref handling);
    }
    public override global::System.Boolean IsReplacableBy(global::Vintagestory.API.Common.Block block, ref global::Vintagestory.API.Common.EnumHandling handling)
    {
        Record("BlockBehavior.Boolean IsReplacableBy(Vintagestory.API.Common.Block, Vintagestory.API.Common.EnumHandling ByRef)", block, handling);
        if (BlockHookProbeLog.BaseCallsSuppressed) return default!;
        return base.IsReplacableBy(block, ref handling);
    }
    public override void OnAsyncClientParticleTick(global::Vintagestory.API.Client.IAsyncParticleManager manager, global::Vintagestory.API.MathTools.BlockPos pos, global::System.Single windAffectednessAtPos, global::System.Single secondsTicking)
    {
        Record("BlockBehavior.Void OnAsyncClientParticleTick(Vintagestory.API.Client.IAsyncParticleManager, Vintagestory.API.MathTools.BlockPos, Single, Single)", manager, pos, windAffectednessAtPos, secondsTicking);
        if (BlockHookProbeLog.BaseCallsSuppressed) return;
        base.OnAsyncClientParticleTick(manager, pos, windAffectednessAtPos, secondsTicking);
    }
    public override void OnBlockBroken(global::Vintagestory.API.Common.IWorldAccessor world, global::Vintagestory.API.MathTools.BlockPos pos, global::Vintagestory.API.Common.IPlayer byPlayer, global::System.Single dropQuantityMultiplier, ref global::Vintagestory.API.Common.EnumHandling handling)
    {
        Record("BlockBehavior.Void OnBlockBroken(Vintagestory.API.Common.IWorldAccessor, Vintagestory.API.MathTools.BlockPos, Vintagestory.API.Common.IPlayer, Single, Vintagestory.API.Common.EnumHandling ByRef)", world, pos, byPlayer, dropQuantityMultiplier, handling);
        if (BlockHookProbeLog.BaseCallsSuppressed) return;
        base.OnBlockBroken(world, pos, byPlayer, dropQuantityMultiplier, ref handling);
    }
    public override void OnBlockBroken(global::Vintagestory.API.Common.IWorldAccessor world, global::Vintagestory.API.MathTools.BlockPos pos, global::Vintagestory.API.Common.IPlayer byPlayer, ref global::Vintagestory.API.Common.EnumHandling handling)
    {
        Record("BlockBehavior.Void OnBlockBroken(Vintagestory.API.Common.IWorldAccessor, Vintagestory.API.MathTools.BlockPos, Vintagestory.API.Common.IPlayer, Vintagestory.API.Common.EnumHandling ByRef)", world, pos, byPlayer, handling);
        if (BlockHookProbeLog.BaseCallsSuppressed) return;
        base.OnBlockBroken(world, pos, byPlayer, ref handling);
    }
    public override void OnBlockExploded(global::Vintagestory.API.Common.IWorldAccessor world, global::Vintagestory.API.MathTools.BlockPos pos, global::Vintagestory.API.MathTools.BlockPos explosionCenter, global::Vintagestory.API.Common.EnumBlastType blastType, ref global::Vintagestory.API.Common.EnumHandling handling)
    {
        Record("BlockBehavior.Void OnBlockExploded(Vintagestory.API.Common.IWorldAccessor, Vintagestory.API.MathTools.BlockPos, Vintagestory.API.MathTools.BlockPos, Vintagestory.API.Common.EnumBlastType, Vintagestory.API.Common.EnumHandling ByRef)", world, pos, explosionCenter, blastType, handling);
        if (BlockHookProbeLog.BaseCallsSuppressed) return;
        base.OnBlockExploded(world, pos, explosionCenter, blastType, ref handling);
    }
    public override global::System.Boolean OnBlockInteractCancel(global::System.Single secondsUsed, global::Vintagestory.API.Common.IWorldAccessor world, global::Vintagestory.API.Common.IPlayer byPlayer, global::Vintagestory.API.Common.BlockSelection blockSel, ref global::Vintagestory.API.Common.EnumHandling handling)
    {
        Record("BlockBehavior.Boolean OnBlockInteractCancel(Single, Vintagestory.API.Common.IWorldAccessor, Vintagestory.API.Common.IPlayer, Vintagestory.API.Common.BlockSelection, Vintagestory.API.Common.EnumHandling ByRef)", secondsUsed, world, byPlayer, blockSel, handling);
        if (BlockHookProbeLog.BaseCallsSuppressed) return default!;
        if (System.Threading.Volatile.Read(ref _blockInteractionsEnabled) != 0)
        {
            handling = global::Vintagestory.API.Common.EnumHandling.Handled;
            return true;
        }
        return base.OnBlockInteractCancel(secondsUsed, world, byPlayer, blockSel, ref handling);
    }
    public override global::System.Boolean OnBlockInteractStart(global::Vintagestory.API.Common.IWorldAccessor world, global::Vintagestory.API.Common.IPlayer byPlayer, global::Vintagestory.API.Common.BlockSelection blockSel, ref global::Vintagestory.API.Common.EnumHandling handling)
    {
        Record("BlockBehavior.Boolean OnBlockInteractStart(Vintagestory.API.Common.IWorldAccessor, Vintagestory.API.Common.IPlayer, Vintagestory.API.Common.BlockSelection, Vintagestory.API.Common.EnumHandling ByRef)", world, byPlayer, blockSel, handling);
        if (BlockHookProbeLog.BaseCallsSuppressed) return default!;
        if (System.Threading.Volatile.Read(ref _blockInteractionsEnabled) != 0)
        {
            handling = global::Vintagestory.API.Common.EnumHandling.Handled;
            return true;
        }
        return base.OnBlockInteractStart(world, byPlayer, blockSel, ref handling);
    }
    public override global::System.Boolean OnBlockInteractStep(global::System.Single secondsUsed, global::Vintagestory.API.Common.IWorldAccessor world, global::Vintagestory.API.Common.IPlayer byPlayer, global::Vintagestory.API.Common.BlockSelection blockSel, ref global::Vintagestory.API.Common.EnumHandling handling)
    {
        Record("BlockBehavior.Boolean OnBlockInteractStep(Single, Vintagestory.API.Common.IWorldAccessor, Vintagestory.API.Common.IPlayer, Vintagestory.API.Common.BlockSelection, Vintagestory.API.Common.EnumHandling ByRef)", secondsUsed, world, byPlayer, blockSel, handling);
        if (BlockHookProbeLog.BaseCallsSuppressed) return default!;
        if (System.Threading.Volatile.Read(ref _blockInteractionsEnabled) != 0)
        {
            handling = global::Vintagestory.API.Common.EnumHandling.Handled;
            return true;
        }
        return base.OnBlockInteractStep(secondsUsed, world, byPlayer, blockSel, ref handling);
    }
    public override void OnBlockInteractStop(global::System.Single secondsUsed, global::Vintagestory.API.Common.IWorldAccessor world, global::Vintagestory.API.Common.IPlayer byPlayer, global::Vintagestory.API.Common.BlockSelection blockSel, ref global::Vintagestory.API.Common.EnumHandling handling)
    {
        Record("BlockBehavior.Void OnBlockInteractStop(Single, Vintagestory.API.Common.IWorldAccessor, Vintagestory.API.Common.IPlayer, Vintagestory.API.Common.BlockSelection, Vintagestory.API.Common.EnumHandling ByRef)", secondsUsed, world, byPlayer, blockSel, handling);
        if (BlockHookProbeLog.BaseCallsSuppressed) return;
        base.OnBlockInteractStop(secondsUsed, world, byPlayer, blockSel, ref handling);
    }
    public override void OnBlockPlaced(global::Vintagestory.API.Common.IWorldAccessor world, global::Vintagestory.API.MathTools.BlockPos blockPos, ref global::Vintagestory.API.Common.EnumHandling handling)
    {
        Record("BlockBehavior.Void OnBlockPlaced(Vintagestory.API.Common.IWorldAccessor, Vintagestory.API.MathTools.BlockPos, Vintagestory.API.Common.EnumHandling ByRef)", world, blockPos, handling);
        if (BlockHookProbeLog.BaseCallsSuppressed) return;
        base.OnBlockPlaced(world, blockPos, ref handling);
    }
    public override void OnBlockRemoved(global::Vintagestory.API.Common.IWorldAccessor world, global::Vintagestory.API.MathTools.BlockPos pos, ref global::Vintagestory.API.Common.EnumHandling handling)
    {
        Record("BlockBehavior.Void OnBlockRemoved(Vintagestory.API.Common.IWorldAccessor, Vintagestory.API.MathTools.BlockPos, Vintagestory.API.Common.EnumHandling ByRef)", world, pos, handling);
        if (BlockHookProbeLog.BaseCallsSuppressed) return;
        base.OnBlockRemoved(world, pos, ref handling);
    }
    public override void OnCreatedByCrafting(global::Vintagestory.API.Common.ItemSlot[] allInputSlots, global::Vintagestory.API.Common.ItemSlot outputSlot, global::Vintagestory.API.Common.IRecipeBase byRecipe, ref global::Vintagestory.API.Common.EnumHandling handled)
    {
        Record("BlockBehavior.Void OnCreatedByCrafting(Vintagestory.API.Common.ItemSlot[], Vintagestory.API.Common.ItemSlot, Vintagestory.API.Common.IRecipeBase, Vintagestory.API.Common.EnumHandling ByRef)", allInputSlots, outputSlot, byRecipe, handled);
        if (BlockHookProbeLog.BaseCallsSuppressed) return;
        base.OnCreatedByCrafting(allInputSlots, outputSlot, byRecipe, ref handled);
    }
    public override void OnNeighbourBlockChange(global::Vintagestory.API.Common.IWorldAccessor world, global::Vintagestory.API.MathTools.BlockPos pos, global::Vintagestory.API.MathTools.BlockPos neibpos, ref global::Vintagestory.API.Common.EnumHandling handling)
    {
        Record("BlockBehavior.Void OnNeighbourBlockChange(Vintagestory.API.Common.IWorldAccessor, Vintagestory.API.MathTools.BlockPos, Vintagestory.API.MathTools.BlockPos, Vintagestory.API.Common.EnumHandling ByRef)", world, pos, neibpos, handling);
        if (BlockHookProbeLog.BaseCallsSuppressed) return;
        base.OnNeighbourBlockChange(world, pos, neibpos, ref handling);
    }
    public override global::Vintagestory.API.Common.ItemStack OnPickBlock(global::Vintagestory.API.Common.IWorldAccessor world, global::Vintagestory.API.MathTools.BlockPos pos, ref global::Vintagestory.API.Common.EnumHandling handling)
    {
        Record("BlockBehavior.Vintagestory.API.Common.ItemStack OnPickBlock(Vintagestory.API.Common.IWorldAccessor, Vintagestory.API.MathTools.BlockPos, Vintagestory.API.Common.EnumHandling ByRef)", world, pos, handling);
        if (BlockHookProbeLog.BaseCallsSuppressed) return default!;
        return base.OnPickBlock(world, pos, ref handling);
    }
    public override global::System.Boolean ShouldReceiveClientParticleTicks(global::Vintagestory.API.Common.IWorldAccessor world, global::Vintagestory.API.Common.IPlayer byPlayer, global::Vintagestory.API.MathTools.BlockPos pos, ref global::Vintagestory.API.Common.EnumHandling handling)
    {
        Record("BlockBehavior.Boolean ShouldReceiveClientParticleTicks(Vintagestory.API.Common.IWorldAccessor, Vintagestory.API.Common.IPlayer, Vintagestory.API.MathTools.BlockPos, Vintagestory.API.Common.EnumHandling ByRef)", world, byPlayer, pos, handling);
        if (BlockHookProbeLog.BaseCallsSuppressed) return default!;
        if (System.Threading.Volatile.Read(ref _clientParticleTicksEnabled) != 0)
        {
            handling = global::Vintagestory.API.Common.EnumHandling.Handled;
            return true;
        }
        return base.ShouldReceiveClientParticleTicks(world, byPlayer, pos, ref handling);
    }
    public override global::System.Boolean TryPlaceBlock(global::Vintagestory.API.Common.IWorldAccessor world, global::Vintagestory.API.Common.IPlayer byPlayer, global::Vintagestory.API.Common.ItemStack itemstack, global::Vintagestory.API.Common.BlockSelection blockSel, ref global::Vintagestory.API.Common.EnumHandling handling, ref global::System.String failureCode)
    {
        Record("BlockBehavior.Boolean TryPlaceBlock(Vintagestory.API.Common.IWorldAccessor, Vintagestory.API.Common.IPlayer, Vintagestory.API.Common.ItemStack, Vintagestory.API.Common.BlockSelection, Vintagestory.API.Common.EnumHandling ByRef, System.String ByRef)", world, byPlayer, itemstack, blockSel, handling, failureCode);
        if (BlockHookProbeLog.BaseCallsSuppressed) return default!;
        return base.TryPlaceBlock(world, byPlayer, itemstack, blockSel, ref handling, ref failureCode);
    }

}

internal sealed class BlockHookProbeLog
{
    [ThreadStatic]
    private static int s_suppressionDepth;

    private readonly ConcurrentDictionary<string, Observation> _observations = new(StringComparer.Ordinal);

    public static bool BaseCallsSuppressed => s_suppressionDepth > 0;

    public static IDisposable SuppressBaseCalls()
    {
        s_suppressionDepth++;
        return new BaseCallSuppression();
    }

    public void Record(string signature, object?[] arguments)
    {
        string copiedArguments = string.Join(" | ", arguments.Select(FormatArgument));
        Observation observation = _observations.GetOrAdd(signature, static _ => new Observation());
        lock (observation)
        {
            observation.Count++;
            observation.LastArguments = copiedArguments;
            observation.ArgumentHistory.Add(copiedArguments);
        }
    }

    public long CallCount(string signature)
    {
        if (!_observations.TryGetValue(signature, out Observation? observation)) return 0;
        lock (observation) return observation.Count;
    }

    public string? LastArguments(string signature)
    {
        if (!_observations.TryGetValue(signature, out Observation? observation)) return null;
        lock (observation) return observation.LastArguments;
    }

    public IReadOnlyList<string> ArgumentHistory(string signature)
    {
        if (!_observations.TryGetValue(signature, out Observation? observation)) return [];
        lock (observation) return [.. observation.ArgumentHistory];
    }

    private static string FormatArgument(object? argument) => argument switch
    {
        null => "null",
        Caller caller => $"caller:{caller.Type}",
        IAsyncParticleManager manager => $"particle-manager:{manager.GetType().FullName}",
        IPlayer player => $"player:{player.PlayerName}",
        BlockPos position => $"pos:{position.X},{position.Y},{position.Z}",
        BlockFacing facing => $"facing:{facing.Code}",
        BlockSelection selection => $"selection:{selection.Position.X},{selection.Position.Y},{selection.Position.Z}",
        Block block => $"block:{block.Code}",
        ItemStack stack => $"item:{stack.Collectible?.Code}",
        TreeAttribute tree => $"tree:power={tree.GetInt("power")}",
        Entity entity => $"entity:{entity.EntityId}:{entity.Code}",
        IWorldAccessor world => $"world:{world.Side}",
        Enum value => value.ToString(),
        IFormattable value => value.ToString(null, CultureInfo.InvariantCulture),
        string value => value,
        _ => argument.GetType().FullName ?? argument.GetType().Name,
    };

    private sealed class Observation
    {
        public long Count;
        public string LastArguments = string.Empty;
        public List<string> ArgumentHistory = [];
    }

    private sealed class BaseCallSuppression : IDisposable
    {
        private bool _disposed;

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            s_suppressionDepth--;
        }
    }
}

#pragma warning restore CS0618, CS0672
