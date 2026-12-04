#pragma warning disable CS0618 // Obsolete hooks remain part of the compatibility inventory.

using System;
using System.Text;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
namespace PharosHookMod;
public sealed partial class PharosHookBlock
{
    public void DriveCoverageHook(string key, ICoreAPI api, ICoreClientAPI? clientApi, IWorldAccessor world, IBlockAccessor blockAccessor, IWorldChunk chunk, Block block, BlockBehavior behavior, IPlayer player, Entity entity, BlockPos pos, BlockFacing face, BlockSelection selection, ItemStack stack, ItemSlot slot, TreeAttribute tree, StringBuilder builder)
    {
        using IDisposable suppression = BlockHookProbeLog.SuppressBaseCalls();
        switch (key)
        {
            case "Block.Boolean AllowSnowCoverage(Vintagestory.API.Common.IWorldAccessor, Vintagestory.API.MathTools.BlockPos)":
            {
                _ = this.AllowSnowCoverage(world, pos);
                break;
            }
            case "Block.Boolean CanAcceptFallOnto(Vintagestory.API.Common.IWorldAccessor, Vintagestory.API.MathTools.BlockPos, Vintagestory.API.Common.Block, Vintagestory.API.Datastructures.TreeAttribute)":
            {
                _ = this.CanAcceptFallOnto(world, pos, this, tree);
                break;
            }
            case "Block.Boolean CanAttachBlockAt(Vintagestory.API.Common.IBlockAccessor, Vintagestory.API.Common.Block, Vintagestory.API.MathTools.BlockPos, Vintagestory.API.MathTools.BlockFacing, Vintagestory.API.MathTools.Cuboidi)":
            {
                _ = this.CanAttachBlockAt(blockAccessor, this, pos, face, new Cuboidi(0, 0, 0, 1, 1, 1));
                break;
            }
            case "Block.Boolean CanCreatureSpawnOn(Vintagestory.API.Common.IBlockAccessor, Vintagestory.API.MathTools.BlockPos, Vintagestory.API.Common.Entities.EntityProperties, Vintagestory.API.Common.Entities.BaseSpawnConditions)":
            {
                _ = this.CanCreatureSpawnOn(blockAccessor, pos, entity.Properties, new BaseSpawnConditions());
                break;
            }
            case "Block.Boolean CanPlaceBlock(Vintagestory.API.Common.IWorldAccessor, Vintagestory.API.Common.IPlayer, Vintagestory.API.Common.BlockSelection, System.String ByRef)":
            {
                global::System.String arg3 = string.Empty;
                _ = this.CanPlaceBlock(world, player, selection, ref arg3);
                break;
            }
            case "Block.Boolean DisplacesLiquids(Vintagestory.API.Common.IBlockAccessor, Vintagestory.API.MathTools.BlockPos)":
            {
                _ = this.DisplacesLiquids(blockAccessor, pos);
                break;
            }
            case "Block.Boolean DoEmitSideAo(Vintagestory.API.Common.IGeometryTester, Vintagestory.API.MathTools.BlockFacing)":
            {
                _ = this.DoEmitSideAo(new CoverageGeometryTester(), face);
                break;
            }
            case "Block.Boolean DoEmitSideAoByFlag(Vintagestory.API.Common.IGeometryTester, Vintagestory.API.MathTools.Vec3iAndFacingFlags, Int32)":
            {
                _ = this.DoEmitSideAoByFlag(new CoverageGeometryTester(), new Vec3iAndFacingFlags(0, 0, 0, 1, 0), 1);
                break;
            }
            case "Block.Boolean DoPartialSelection(Vintagestory.API.Common.IWorldAccessor, Vintagestory.API.MathTools.BlockPos)":
            {
                _ = this.DoPartialSelection(world, pos);
                break;
            }
            case "Block.Boolean DoPlaceBlock(Vintagestory.API.Common.IWorldAccessor, Vintagestory.API.Common.IPlayer, Vintagestory.API.Common.BlockSelection, Vintagestory.API.Common.ItemStack)":
            {
                _ = this.DoPlaceBlock(world, player, selection, stack);
                break;
            }
            case "Block.Boolean HasBehavior(System.String, Vintagestory.API.Common.IClassRegistryAPI)":
            {
                _ = this.HasBehavior(string.Empty, api.ClassRegistry);
                break;
            }
            case "Block.Boolean HasBehavior(System.Type, Boolean)":
            {
                _ = this.HasBehavior(typeof(BlockBehavior), false);
                break;
            }
            case "Block.Boolean HasBehavior[T](Boolean)":
            {
                _ = this.HasBehavior<global::Vintagestory.API.Common.BlockBehavior>(false);
                break;
            }
            case "Block.Boolean IsClimbable(Vintagestory.API.MathTools.BlockPos)":
            {
                _ = this.IsClimbable(pos);
                break;
            }
            case "Block.Boolean IsReplacableBy(Vintagestory.API.Common.Block)":
            {
                _ = this.IsReplacableBy(this);
                break;
            }
            case "Block.Boolean OnBlockInteractCancel(Single, Vintagestory.API.Common.IWorldAccessor, Vintagestory.API.Common.IPlayer, Vintagestory.API.Common.BlockSelection, Vintagestory.API.Common.EnumItemUseCancelReason)":
            {
                _ = this.OnBlockInteractCancel(0.25f, world, player, selection, default);
                break;
            }
            case "Block.Boolean OnBlockInteractStart(Vintagestory.API.Common.IWorldAccessor, Vintagestory.API.Common.IPlayer, Vintagestory.API.Common.BlockSelection)":
            {
                _ = this.OnBlockInteractStart(world, player, selection);
                break;
            }
            case "Block.Boolean OnBlockInteractStep(Single, Vintagestory.API.Common.IWorldAccessor, Vintagestory.API.Common.IPlayer, Vintagestory.API.Common.BlockSelection)":
            {
                _ = this.OnBlockInteractStep(0.25f, world, player, selection);
                break;
            }
            case "Block.Boolean OnFallOnto(Vintagestory.API.Common.IWorldAccessor, Vintagestory.API.MathTools.BlockPos, Vintagestory.API.Common.Block, Vintagestory.API.Datastructures.TreeAttribute)":
            {
                _ = this.OnFallOnto(world, pos, this, tree);
                break;
            }
            case "Block.Boolean ShouldMergeFace(Int32, Vintagestory.API.Common.Block, Int32)":
            {
                _ = this.ShouldMergeFace(0, this, 0);
                break;
            }
            case "Block.Boolean ShouldPlayAmbientSound(Vintagestory.API.Common.IWorldAccessor, Vintagestory.API.MathTools.BlockPos)":
            {
                _ = this.ShouldPlayAmbientSound(world, pos);
                break;
            }
            case "Block.Boolean ShouldReceiveClientParticleTicks(Vintagestory.API.Common.IWorldAccessor, Vintagestory.API.Common.IPlayer, Vintagestory.API.MathTools.BlockPos, Boolean ByRef)":
            {
                global::System.Boolean arg3 = default!;
                _ = this.ShouldReceiveClientParticleTicks(world, player, pos, out arg3);
                break;
            }
            case "Block.Boolean ShouldReceiveServerGameTicks(Vintagestory.API.Common.IWorldAccessor, Vintagestory.API.MathTools.BlockPos, System.Random, System.Object ByRef)":
            {
                global::System.Object arg3 = default!;
                _ = this.ShouldReceiveServerGameTicks(world, pos, new Random(307), out arg3);
                break;
            }
            case "Block.Boolean SideIsSolid(Vintagestory.API.Common.IBlockAccessor, Vintagestory.API.MathTools.BlockPos, Int32)":
            {
                _ = this.SideIsSolid(blockAccessor, pos, 0);
                break;
            }
            case "Block.Boolean SideIsSolid(Vintagestory.API.MathTools.BlockPos, Int32)":
            {
                _ = this.SideIsSolid(pos, 0);
                break;
            }
            case "Block.Boolean TryPlaceBlock(Vintagestory.API.Common.IWorldAccessor, Vintagestory.API.Common.IPlayer, Vintagestory.API.Common.ItemStack, Vintagestory.API.Common.BlockSelection, System.String ByRef)":
            {
                global::System.String arg4 = string.Empty;
                _ = this.TryPlaceBlock(world, player, stack, selection, ref arg4);
                break;
            }
            case "Block.Boolean TryPlaceBlockForWorldGen(Vintagestory.API.Common.IBlockAccessor, Vintagestory.API.MathTools.BlockPos, Vintagestory.API.MathTools.BlockFacing, Vintagestory.API.MathTools.IRandom, Vintagestory.API.Common.BlockPatchAttributes)":
            {
                _ = this.TryPlaceBlockForWorldGen(blockAccessor, pos, face, new LCGRandom(307), new BlockPatchAttributes());
                break;
            }
            case "Block.Boolean TryPlaceBlockForWorldGenUnderwater(Vintagestory.API.Common.IBlockAccessor, Vintagestory.API.MathTools.BlockPos, Vintagestory.API.MathTools.BlockFacing, Vintagestory.API.MathTools.IRandom, Int32, Int32, Vintagestory.API.Common.BlockPatchAttributes)":
            {
                _ = this.TryPlaceBlockForWorldGenUnderwater(blockAccessor, pos, face, new LCGRandom(307), 1, 8, new BlockPatchAttributes());
                break;
            }
            case "Block.Boolean get_ForFluidsLayer()":
            {
                _ = this.ForFluidsLayer;
                break;
            }
            case "Block.Double ExplosionDropChance(Vintagestory.API.Common.IWorldAccessor, Vintagestory.API.MathTools.BlockPos, Vintagestory.API.Common.EnumBlastType)":
            {
                _ = this.ExplosionDropChance(world, pos, default);
                break;
            }
            case "Block.Double GetBlastResistance(Vintagestory.API.Common.IWorldAccessor, Vintagestory.API.MathTools.BlockPos, Vintagestory.API.MathTools.Vec3f, Vintagestory.API.Common.EnumBlastType)":
            {
                _ = this.GetBlastResistance(world, pos, new Vec3f(1, 0, 0), default);
                break;
            }
            case "Block.Int32 GetColor(Vintagestory.API.Client.ICoreClientAPI, Vintagestory.API.MathTools.BlockPos)":
            {
                _ = this.GetColor(clientApi!, pos);
                break;
            }
            case "Block.Int32 GetColorWithoutTint(Vintagestory.API.Client.ICoreClientAPI, Vintagestory.API.MathTools.BlockPos)":
            {
                _ = this.GetColorWithoutTint(clientApi!, pos);
                break;
            }
            case "Block.Int32 GetHeatRetention(Vintagestory.API.MathTools.BlockPos, Vintagestory.API.MathTools.BlockFacing)":
            {
                _ = this.GetHeatRetention(pos, face);
                break;
            }
            case "Block.Int32 GetLightAbsorption(Vintagestory.API.Common.IBlockAccessor, Vintagestory.API.MathTools.BlockPos)":
            {
                _ = this.GetLightAbsorption(blockAccessor, pos);
                break;
            }
            case "Block.Int32 GetLightAbsorption(Vintagestory.API.Common.IWorldChunk, Vintagestory.API.MathTools.BlockPos)":
            {
                _ = this.GetLightAbsorption(chunk, pos);
                break;
            }
            case "Block.Int32 GetRandomColor(Vintagestory.API.Client.ICoreClientAPI, Vintagestory.API.Common.ItemStack)":
            {
                _ = this.GetRandomColor(clientApi!, stack);
                break;
            }
            case "Block.Int32 GetRandomColor(Vintagestory.API.Client.ICoreClientAPI, Vintagestory.API.MathTools.BlockPos, Vintagestory.API.MathTools.BlockFacing, Int32)":
            {
                _ = this.GetRandomColor(clientApi!, pos, face, 0);
                break;
            }
            case "Block.Int32 GetRequiredMiningTier(Vintagestory.API.Common.IWorldAccessor, Vintagestory.API.MathTools.BlockPos)":
            {
                _ = this.GetRequiredMiningTier(world, pos);
                break;
            }
            case "Block.Int32 GetRetention(Vintagestory.API.MathTools.BlockPos, Vintagestory.API.MathTools.BlockFacing, Vintagestory.API.Common.EnumRetentionType)":
            {
                _ = this.GetRetention(pos, face, default);
                break;
            }
            case "Block.Int32 get_Id()":
            {
                _ = this.Id;
                break;
            }
            case "Block.Single GetAmbientSoundStrength(Vintagestory.API.Common.IWorldAccessor, Vintagestory.API.MathTools.BlockPos)":
            {
                _ = this.GetAmbientSoundStrength(world, pos);
                break;
            }
            case "Block.Single GetLiquidBarrierHeightOnSide(Vintagestory.API.MathTools.BlockFacing, Vintagestory.API.MathTools.BlockPos)":
            {
                _ = this.GetLiquidBarrierHeightOnSide(face, pos);
                break;
            }
            case "Block.Single GetResistance(Vintagestory.API.Common.IBlockAccessor, Vintagestory.API.MathTools.BlockPos)":
            {
                _ = this.GetResistance(blockAccessor, pos);
                break;
            }
            case "Block.Single GetSnowLevel(Vintagestory.API.MathTools.BlockPos)":
            {
                _ = this.GetSnowLevel(pos);
                break;
            }
            case "Block.Single GetTraversalCost(Vintagestory.API.MathTools.BlockPos, Vintagestory.API.Common.EnumAICreatureType)":
            {
                _ = this.GetTraversalCost(pos, default);
                break;
            }
            case "Block.Single OnGettingBroken(Vintagestory.API.Common.IPlayer, Vintagestory.API.Common.BlockSelection, Vintagestory.API.Common.ItemSlot, Single, Single, Int32)":
            {
                _ = this.OnGettingBroken(player, selection, slot, 0.25f, 0.25f, 0);
                break;
            }
            case "Block.Single RandomSoundPitch(Vintagestory.API.Common.IWorldAccessor)":
            {
                _ = this.RandomSoundPitch(world);
                break;
            }
            case "Block.System.String GetLiquidCode(Vintagestory.API.Common.IBlockAccessor, Vintagestory.API.MathTools.BlockPos)":
            {
                _ = this.GetLiquidCode(blockAccessor, pos);
                break;
            }
            case "Block.System.String GetPlacedBlockInfo(Vintagestory.API.Common.IWorldAccessor, Vintagestory.API.MathTools.BlockPos, Vintagestory.API.Common.IPlayer)":
            {
                _ = this.GetPlacedBlockInfo(world, pos, player);
                break;
            }
            case "Block.System.String GetPlacedBlockName(Vintagestory.API.Common.IWorldAccessor, Vintagestory.API.MathTools.BlockPos)":
            {
                _ = this.GetPlacedBlockName(world, pos);
                break;
            }
            case "Block.System.String ToString()":
            {
                _ = this.ToString();
                break;
            }
            case "Block.System.String get_ClimateColorMapForMap()":
            {
                _ = this.ClimateColorMapForMap;
                break;
            }
            case "Block.System.String get_RemapToLiquidsLayer()":
            {
                _ = this.RemapToLiquidsLayer;
                break;
            }
            case "Block.System.String get_SeasonColorMapForMap()":
            {
                _ = this.SeasonColorMapForMap;
                break;
            }
            case "Block.T GetBEBehavior[T](Vintagestory.API.MathTools.BlockPos)":
            {
                _ = this.GetBEBehavior<global::Vintagestory.API.Common.BlockEntityBehavior>(pos);
                break;
            }
            case "Block.T GetBlockEntity[T](Vintagestory.API.Common.BlockSelection)":
            {
                _ = this.GetBlockEntity<global::Vintagestory.API.Common.BlockEntity>(selection);
                break;
            }
            case "Block.T GetBlockEntity[T](Vintagestory.API.MathTools.BlockPos)":
            {
                _ = this.GetBlockEntity<global::Vintagestory.API.Common.BlockEntity>(pos);
                break;
            }
            case "Block.T GetInterface[T](Vintagestory.API.Common.IWorldAccessor, Vintagestory.API.MathTools.BlockPos)":
            {
                _ = this.GetInterface<global::Vintagestory.API.Common.IBlockAccessor>(world, pos);
                break;
            }
            case "Block.Vintagestory.API.Client.WorldInteraction[] GetPlacedBlockInteractionHelp(Vintagestory.API.Common.IWorldAccessor, Vintagestory.API.Common.BlockSelection, Vintagestory.API.Common.IPlayer)":
            {
                _ = this.GetPlacedBlockInteractionHelp(world, selection, player);
                break;
            }
            case "Block.Vintagestory.API.Common.AssetLocation GetHorizontallyFlippedBlockCode(Vintagestory.API.MathTools.EnumAxis)":
            {
                _ = this.GetHorizontallyFlippedBlockCode(default);
                break;
            }
            case "Block.Vintagestory.API.Common.AssetLocation GetRotatedBlockCode(Int32)":
            {
                _ = this.GetRotatedBlockCode(0);
                break;
            }
            case "Block.Vintagestory.API.Common.AssetLocation GetVerticallyFlippedBlockCode()":
            {
                _ = this.GetVerticallyFlippedBlockCode();
                break;
            }
            case "Block.Vintagestory.API.Common.Block GetSnowCoveredVariant(Vintagestory.API.MathTools.BlockPos, Single)":
            {
                _ = this.GetSnowCoveredVariant(pos, 0.25f);
                break;
            }
            case "Block.Vintagestory.API.Common.BlockDropItemStack[] GetDropsForHandbook(Vintagestory.API.Common.ItemStack, Vintagestory.API.Common.IPlayer)":
            {
                _ = this.GetDropsForHandbook(stack, player);
                break;
            }
            case "Block.Vintagestory.API.Common.BlockDropItemStack[] GetHandbookDropsFromBreakDrops(Vintagestory.API.Common.ItemStack, Vintagestory.API.Common.IPlayer)":
            {
                _ = this.GetHandbookDropsFromBreakDrops(stack, player);
                break;
            }
            case "Block.Vintagestory.API.Common.BlockSounds GetSounds(Vintagestory.API.Common.IBlockAccessor, Vintagestory.API.Common.BlockSelection, Vintagestory.API.Common.ItemStack)":
            {
                _ = this.GetSounds(blockAccessor, selection, stack);
                break;
            }
            case "Block.Vintagestory.API.Common.BlockSounds GetSounds(Vintagestory.API.Common.IBlockAccessor, Vintagestory.API.MathTools.BlockPos, Vintagestory.API.Common.ItemStack)":
            {
                _ = this.GetSounds(blockAccessor, pos, stack);
                break;
            }
            case "Block.Vintagestory.API.Common.EnumBlockMaterial GetBlockMaterial(Vintagestory.API.Common.IBlockAccessor, Vintagestory.API.MathTools.BlockPos, Vintagestory.API.Common.ItemStack)":
            {
                _ = this.GetBlockMaterial(blockAccessor, pos, stack);
                break;
            }
            case "Block.Vintagestory.API.Common.EnumItemClass get_ItemClass()":
            {
                _ = this.ItemClass;
                break;
            }
            case "Block.Vintagestory.API.Common.ItemStack OnPickBlock(Vintagestory.API.Common.IWorldAccessor, Vintagestory.API.MathTools.BlockPos)":
            {
                _ = this.OnPickBlock(world, pos);
                break;
            }
            case "Block.Vintagestory.API.Common.ItemStack[] GetDrops(Vintagestory.API.Common.IWorldAccessor, Vintagestory.API.MathTools.BlockPos, Vintagestory.API.Common.IPlayer, Single)":
            {
                _ = this.GetDrops(world, pos, player, 0.25f);
                break;
            }
            case "Block.Vintagestory.API.Datastructures.JsonObject GetAttributes(Vintagestory.API.Common.IBlockAccessor, Vintagestory.API.MathTools.BlockPos)":
            {
                _ = this.GetAttributes(blockAccessor, pos);
                break;
            }
            case "Block.Vintagestory.API.MathTools.Cuboidf GetParticleBreakBox(Vintagestory.API.Common.IBlockAccessor, Vintagestory.API.MathTools.BlockPos, Vintagestory.API.MathTools.BlockFacing)":
            {
                _ = this.GetParticleBreakBox(blockAccessor, pos, face);
                break;
            }
            case "Block.Vintagestory.API.MathTools.Cuboidf[] GetCollisionBoxes(Vintagestory.API.Common.IBlockAccessor, Vintagestory.API.MathTools.BlockPos)":
            {
                _ = this.GetCollisionBoxes(blockAccessor, pos);
                break;
            }
            case "Block.Vintagestory.API.MathTools.Cuboidf[] GetParticleCollisionBoxes(Vintagestory.API.Common.IBlockAccessor, Vintagestory.API.MathTools.BlockPos)":
            {
                _ = this.GetParticleCollisionBoxes(blockAccessor, pos);
                break;
            }
            case "Block.Vintagestory.API.MathTools.Cuboidf[] GetSelectionBoxes(Vintagestory.API.Common.IBlockAccessor, Vintagestory.API.MathTools.BlockPos)":
            {
                _ = this.GetSelectionBoxes(blockAccessor, pos);
                break;
            }
            case "Block.Vintagestory.API.MathTools.Vec4f GetSelectionColor(Vintagestory.API.Client.ICoreClientAPI, Vintagestory.API.MathTools.BlockPos)":
            {
                _ = this.GetSelectionColor(clientApi!, pos);
                break;
            }
            case "Block.Void Activate(Vintagestory.API.Common.IWorldAccessor, Vintagestory.API.Common.Caller, Vintagestory.API.Common.BlockSelection, Vintagestory.API.Datastructures.ITreeAttribute)":
            {
                this.Activate(world, new Caller(), selection, tree);
                break;
            }
            case "Block.Void AddExtraHeldItemInfoPostMaterial(Vintagestory.API.Common.ItemSlot, System.Text.StringBuilder, Vintagestory.API.Common.IWorldAccessor)":
            {
                this.AddExtraHeldItemInfoPostMaterial(slot, builder, world);
                break;
            }
            case "Block.Void AddMiningTierInfo(System.Text.StringBuilder)":
            {
                this.AddMiningTierInfo(builder);
                break;
            }
            case "Block.Void AddMiningTierInfo(System.Text.StringBuilder, Vintagestory.API.Common.IWorldAccessor, Vintagestory.API.MathTools.BlockPos)":
            {
                this.AddMiningTierInfo(builder, world, pos);
                break;
            }
            case "Block.Void DetermineTopMiddlePos()":
            {
                this.DetermineTopMiddlePos();
                break;
            }
            case "Block.Void FreeRAMServer()":
            {
                this.FreeRAMServer();
                break;
            }
            case "Block.Void GetDecal(Vintagestory.API.Common.IWorldAccessor, Vintagestory.API.MathTools.BlockPos, Vintagestory.API.Client.ITexPositionSource, Vintagestory.API.Client.MeshData ByRef, Vintagestory.API.Client.MeshData ByRef)":
            {
                global::Vintagestory.API.Client.MeshData arg3 = new(1);
                global::Vintagestory.API.Client.MeshData arg4 = new(1);
                this.GetDecal(world, pos, new CoverageTextureSource(), ref arg3, ref arg4);
                break;
            }
            case "Block.Void GetHeldItemInfo(Vintagestory.API.Common.ItemSlot, System.Text.StringBuilder, Vintagestory.API.Common.IWorldAccessor, Boolean)":
            {
                this.GetHeldItemInfo(slot, builder, world, false);
                break;
            }
            case "Block.Void LoadTextureSubIdForBlockColor()":
            {
                this.LoadTextureSubIdForBlockColor();
                break;
            }
            case "Block.Void OnAsyncClientParticleTick(Vintagestory.API.Client.IAsyncParticleManager, Vintagestory.API.MathTools.BlockPos, Single, Single)":
            {
                this.OnAsyncClientParticleTick(new CoverageAsyncParticleManager(blockAccessor), pos, 0.25f, 0.25f);
                break;
            }
            case "Block.Void OnBeingLookedAt(Vintagestory.API.Common.IPlayer, Vintagestory.API.Common.BlockSelection, Boolean)":
            {
                this.OnBeingLookedAt(player, selection, false);
                break;
            }
            case "Block.Void OnBlockBroken(Vintagestory.API.Common.IWorldAccessor, Vintagestory.API.MathTools.BlockPos, Vintagestory.API.Common.IPlayer, Single)":
            {
                this.OnBlockBroken(world, pos, player, 0.25f);
                break;
            }
            case "Block.Void OnBlockExploded(Vintagestory.API.Common.IWorldAccessor, Vintagestory.API.MathTools.BlockPos, Vintagestory.API.MathTools.BlockPos, Vintagestory.API.Common.EnumBlastType)":
            {
                this.OnBlockExploded(world, pos, pos, default);
                break;
            }
            case "Block.Void OnBlockExploded(Vintagestory.API.Common.IWorldAccessor, Vintagestory.API.MathTools.BlockPos, Vintagestory.API.MathTools.BlockPos, Vintagestory.API.Common.EnumBlastType, System.String)":
            {
                this.OnBlockExploded(world, pos, pos, default, string.Empty);
                break;
            }
            case "Block.Void OnBlockInteractStop(Single, Vintagestory.API.Common.IWorldAccessor, Vintagestory.API.Common.IPlayer, Vintagestory.API.Common.BlockSelection)":
            {
                this.OnBlockInteractStop(0.25f, world, player, selection);
                break;
            }
            case "Block.Void OnBlockPlaced(Vintagestory.API.Common.IWorldAccessor, Vintagestory.API.MathTools.BlockPos, Vintagestory.API.Common.ItemStack)":
            {
                this.OnBlockPlaced(world, pos, stack);
                break;
            }
            case "Block.Void OnBlockRemoved(Vintagestory.API.Common.IWorldAccessor, Vintagestory.API.MathTools.BlockPos)":
            {
                this.OnBlockRemoved(world, pos);
                break;
            }
            case "Block.Void OnBrokenAsDecor(Vintagestory.API.Common.IWorldAccessor, Vintagestory.API.MathTools.BlockPos, Vintagestory.API.MathTools.BlockFacing)":
            {
                this.OnBrokenAsDecor(world, pos, face);
                break;
            }
            case "Block.Void OnCollectTextures(Vintagestory.API.Common.ICoreAPI, Vintagestory.API.Common.ITextureLocationDictionary)":
            {
                this.OnCollectTextures(api, new CoverageTextureLocationDictionary());
                break;
            }
            case "Block.Void OnCreatedByCrafting(Vintagestory.API.Common.ItemSlot[], Vintagestory.API.Common.ItemSlot, Vintagestory.API.Common.IRecipeBase)":
            {
                this.OnCreatedByCrafting([slot], slot, new CoverageRecipe());
                break;
            }
            case "Block.Void OnDecalTesselation(Vintagestory.API.Common.IWorldAccessor, Vintagestory.API.Client.MeshData, Vintagestory.API.MathTools.BlockPos)":
            {
                this.OnDecalTesselation(world, new global::Vintagestory.API.Client.MeshData(1), pos);
                break;
            }
            case "Block.Void OnEntityCollide(Vintagestory.API.Common.IWorldAccessor, Vintagestory.API.Common.Entities.Entity, Vintagestory.API.MathTools.BlockPos, Vintagestory.API.MathTools.BlockFacing, Vintagestory.API.MathTools.Vec3d, Boolean)":
            {
                this.OnEntityCollide(world, entity, pos, face, new Vec3d(0, 0, 1), false);
                break;
            }
            case "Block.Void OnEntityInside(Vintagestory.API.Common.IWorldAccessor, Vintagestory.API.Common.Entities.Entity, Vintagestory.API.MathTools.BlockPos)":
            {
                this.OnEntityInside(world, entity, pos);
                break;
            }
            case "Block.Void OnJsonTesselation(Vintagestory.API.Client.MeshData ByRef, Int32[] ByRef, Vintagestory.API.MathTools.BlockPos, Vintagestory.API.Common.Block[], Int32)":
            {
                global::Vintagestory.API.Client.MeshData arg0 = new(1);
                global::System.Int32[] arg1 = new global::System.Int32[4];
                this.OnJsonTesselation(ref arg0, ref arg1, pos, [this], 0);
                break;
            }
            case "Block.Void OnLoaded(Vintagestory.API.Common.ICoreAPI)":
            {
                this.OnLoaded(api);
                break;
            }
            case "Block.Void OnNeighbourBlockChange(Vintagestory.API.Common.IWorldAccessor, Vintagestory.API.MathTools.BlockPos, Vintagestory.API.MathTools.BlockPos)":
            {
                this.OnNeighbourBlockChange(world, pos, pos);
                break;
            }
            case "Block.Void OnServerGameTick(Vintagestory.API.Common.IWorldAccessor, Vintagestory.API.MathTools.BlockPos, System.Object)":
            {
                this.OnServerGameTick(world, pos, new object());
                break;
            }
            case "Block.Void PerformSnowLevelUpdate(Vintagestory.API.Common.IBlockAccessor, Vintagestory.API.MathTools.BlockPos, Vintagestory.API.Common.Block, Single)":
            {
                this.PerformSnowLevelUpdate(blockAccessor, pos, this, 0.25f);
                break;
            }
            default:
                throw new ArgumentOutOfRangeException(nameof(key), key, "Unknown block hook coverage key.");
        }
    }
}

public sealed partial class PharosHookBlockBehavior
{
    public void DriveCoverageHook(string key, ICoreAPI api, ICoreClientAPI? clientApi, IWorldAccessor world, IBlockAccessor blockAccessor, IWorldChunk chunk, Block block, BlockBehavior behavior, IPlayer player, Entity entity, BlockPos pos, BlockFacing face, BlockSelection selection, ItemStack stack, ItemSlot slot, TreeAttribute tree, StringBuilder builder)
    {
        using IDisposable suppression = BlockHookProbeLog.SuppressBaseCalls();
        switch (key)
        {
            case "BlockBehavior.Boolean CanAttachBlockAt(Vintagestory.API.Common.IBlockAccessor, Vintagestory.API.Common.Block, Vintagestory.API.MathTools.BlockPos, Vintagestory.API.MathTools.BlockFacing, Vintagestory.API.Common.EnumHandling ByRef, Vintagestory.API.MathTools.Cuboidi)":
            {
                global::Vintagestory.API.Common.EnumHandling arg4 = default;
                _ = this.CanAttachBlockAt(blockAccessor, block, pos, face, ref arg4, new Cuboidi(0, 0, 0, 1, 1, 1));
                break;
            }
            case "BlockBehavior.Boolean CanCreatureSpawnOn(Vintagestory.API.Common.IBlockAccessor, Vintagestory.API.MathTools.BlockPos, Vintagestory.API.Common.Entities.EntityProperties, Vintagestory.API.Common.Entities.BaseSpawnConditions, Vintagestory.API.Common.EnumHandling ByRef)":
            {
                global::Vintagestory.API.Common.EnumHandling arg4 = default;
                _ = this.CanCreatureSpawnOn(blockAccessor, pos, entity.Properties, new BaseSpawnConditions(), ref arg4);
                break;
            }
            case "BlockBehavior.Boolean CanPlaceBlock(Vintagestory.API.Common.IWorldAccessor, Vintagestory.API.Common.IPlayer, Vintagestory.API.Common.BlockSelection, Vintagestory.API.Common.EnumHandling ByRef, System.String ByRef)":
            {
                global::Vintagestory.API.Common.EnumHandling arg3 = default;
                global::System.String arg4 = string.Empty;
                _ = this.CanPlaceBlock(world, player, selection, ref arg3, ref arg4);
                break;
            }
            case "BlockBehavior.Boolean DoPlaceBlock(Vintagestory.API.Common.IWorldAccessor, Vintagestory.API.Common.IPlayer, Vintagestory.API.Common.BlockSelection, Vintagestory.API.Common.ItemStack, Vintagestory.API.Common.EnumHandling ByRef)":
            {
                global::Vintagestory.API.Common.EnumHandling arg4 = default;
                _ = this.DoPlaceBlock(world, player, selection, stack, ref arg4);
                break;
            }
            case "BlockBehavior.Boolean IsReplacableBy(Vintagestory.API.Common.Block, Vintagestory.API.Common.EnumHandling ByRef)":
            {
                global::Vintagestory.API.Common.EnumHandling arg1 = default;
                _ = this.IsReplacableBy(block, ref arg1);
                break;
            }
            case "BlockBehavior.Boolean OnBlockInteractCancel(Single, Vintagestory.API.Common.IWorldAccessor, Vintagestory.API.Common.IPlayer, Vintagestory.API.Common.BlockSelection, Vintagestory.API.Common.EnumHandling ByRef)":
            {
                global::Vintagestory.API.Common.EnumHandling arg4 = default;
                _ = this.OnBlockInteractCancel(0.25f, world, player, selection, ref arg4);
                break;
            }
            case "BlockBehavior.Boolean OnBlockInteractStart(Vintagestory.API.Common.IWorldAccessor, Vintagestory.API.Common.IPlayer, Vintagestory.API.Common.BlockSelection, Vintagestory.API.Common.EnumHandling ByRef)":
            {
                global::Vintagestory.API.Common.EnumHandling arg3 = default;
                _ = this.OnBlockInteractStart(world, player, selection, ref arg3);
                break;
            }
            case "BlockBehavior.Boolean OnBlockInteractStep(Single, Vintagestory.API.Common.IWorldAccessor, Vintagestory.API.Common.IPlayer, Vintagestory.API.Common.BlockSelection, Vintagestory.API.Common.EnumHandling ByRef)":
            {
                global::Vintagestory.API.Common.EnumHandling arg4 = default;
                _ = this.OnBlockInteractStep(0.25f, world, player, selection, ref arg4);
                break;
            }
            case "BlockBehavior.Boolean ShouldReceiveClientParticleTicks(Vintagestory.API.Common.IWorldAccessor, Vintagestory.API.Common.IPlayer, Vintagestory.API.MathTools.BlockPos, Vintagestory.API.Common.EnumHandling ByRef)":
            {
                global::Vintagestory.API.Common.EnumHandling arg3 = default;
                _ = this.ShouldReceiveClientParticleTicks(world, player, pos, ref arg3);
                break;
            }
            case "BlockBehavior.Boolean TryPlaceBlock(Vintagestory.API.Common.IWorldAccessor, Vintagestory.API.Common.IPlayer, Vintagestory.API.Common.ItemStack, Vintagestory.API.Common.BlockSelection, Vintagestory.API.Common.EnumHandling ByRef, System.String ByRef)":
            {
                global::Vintagestory.API.Common.EnumHandling arg4 = default;
                global::System.String arg5 = string.Empty;
                _ = this.TryPlaceBlock(world, player, stack, selection, ref arg4, ref arg5);
                break;
            }
            case "BlockBehavior.Int32 GetHeatRetention(Vintagestory.API.MathTools.BlockPos, Vintagestory.API.MathTools.BlockFacing, Vintagestory.API.Common.EnumHandling ByRef)":
            {
                global::Vintagestory.API.Common.EnumHandling arg2 = default;
                _ = this.GetHeatRetention(pos, face, ref arg2);
                break;
            }
            case "BlockBehavior.Int32 GetPlacedBlockInteractionHelpCount(Vintagestory.API.Common.IWorldAccessor, Vintagestory.API.Common.BlockSelection, Vintagestory.API.Common.IPlayer, Vintagestory.API.Common.EnumHandling ByRef)":
            {
                global::Vintagestory.API.Common.EnumHandling arg3 = default;
                _ = this.GetPlacedBlockInteractionHelpCount(world, selection, player, ref arg3);
                break;
            }
            case "BlockBehavior.Int32 GetRetention(Vintagestory.API.MathTools.BlockPos, Vintagestory.API.MathTools.BlockFacing, Vintagestory.API.Common.EnumRetentionType, Vintagestory.API.Common.EnumHandling ByRef)":
            {
                global::Vintagestory.API.Common.EnumHandling arg3 = default;
                _ = this.GetRetention(pos, face, default, ref arg3);
                break;
            }
            case "BlockBehavior.Single GetLiquidBarrierHeightOnSide(Vintagestory.API.MathTools.BlockFacing, Vintagestory.API.MathTools.BlockPos, Vintagestory.API.Common.EnumHandling ByRef)":
            {
                global::Vintagestory.API.Common.EnumHandling arg2 = default;
                _ = this.GetLiquidBarrierHeightOnSide(face, pos, ref arg2);
                break;
            }
            case "BlockBehavior.Single GetMiningSpeedModifier(Vintagestory.API.Common.IWorldAccessor, Vintagestory.API.MathTools.BlockPos, Vintagestory.API.Common.IPlayer)":
            {
                _ = this.GetMiningSpeedModifier(world, pos, player);
                break;
            }
            case "BlockBehavior.System.String GetHeldBlockInfo(Vintagestory.API.Common.IWorldAccessor, Vintagestory.API.Common.ItemSlot)":
            {
                _ = this.GetHeldBlockInfo(world, slot);
                break;
            }
            case "BlockBehavior.System.String GetPlacedBlockInfo(Vintagestory.API.Common.IWorldAccessor, Vintagestory.API.MathTools.BlockPos, Vintagestory.API.Common.IPlayer)":
            {
                _ = this.GetPlacedBlockInfo(world, pos, player);
                break;
            }
            case "BlockBehavior.Vintagestory.API.Client.WorldInteraction[] GetPlacedBlockInteractionHelp(Vintagestory.API.Common.IWorldAccessor, Vintagestory.API.Common.BlockSelection, Vintagestory.API.Common.IPlayer, Vintagestory.API.Common.EnumHandling ByRef)":
            {
                global::Vintagestory.API.Common.EnumHandling arg3 = default;
                _ = this.GetPlacedBlockInteractionHelp(world, selection, player, ref arg3);
                break;
            }
            case "BlockBehavior.Vintagestory.API.Common.AssetLocation GetHorizontallyFlippedBlockCode(Vintagestory.API.MathTools.EnumAxis, Vintagestory.API.Common.EnumHandling ByRef)":
            {
                global::Vintagestory.API.Common.EnumHandling arg1 = default;
                _ = this.GetHorizontallyFlippedBlockCode(default, ref arg1);
                break;
            }
            case "BlockBehavior.Vintagestory.API.Common.AssetLocation GetRotatedBlockCode(Int32, Vintagestory.API.Common.EnumHandling ByRef)":
            {
                global::Vintagestory.API.Common.EnumHandling arg1 = default;
                _ = this.GetRotatedBlockCode(0, ref arg1);
                break;
            }
            case "BlockBehavior.Vintagestory.API.Common.AssetLocation GetSnowCoveredBlockCode(Single)":
            {
                _ = this.GetSnowCoveredBlockCode(0.25f);
                break;
            }
            case "BlockBehavior.Vintagestory.API.Common.AssetLocation GetVerticallyFlippedBlockCode(Vintagestory.API.Common.EnumHandling ByRef)":
            {
                global::Vintagestory.API.Common.EnumHandling arg0 = default;
                _ = this.GetVerticallyFlippedBlockCode(ref arg0);
                break;
            }
            case "BlockBehavior.Vintagestory.API.Common.ItemStack OnPickBlock(Vintagestory.API.Common.IWorldAccessor, Vintagestory.API.MathTools.BlockPos, Vintagestory.API.Common.EnumHandling ByRef)":
            {
                global::Vintagestory.API.Common.EnumHandling arg2 = default;
                _ = this.OnPickBlock(world, pos, ref arg2);
                break;
            }
            case "BlockBehavior.Vintagestory.API.Common.ItemStack[] GetDrops(Vintagestory.API.Common.IWorldAccessor, Vintagestory.API.MathTools.BlockPos, Vintagestory.API.Common.IPlayer, Single ByRef, Vintagestory.API.Common.EnumHandling ByRef)":
            {
                global::System.Single arg3 = 0.25f;
                global::Vintagestory.API.Common.EnumHandling arg4 = default;
                _ = this.GetDrops(world, pos, player, ref arg3, ref arg4);
                break;
            }
            case "BlockBehavior.Void Activate(Vintagestory.API.Common.IWorldAccessor, Vintagestory.API.Common.Caller, Vintagestory.API.Common.BlockSelection, Vintagestory.API.Datastructures.ITreeAttribute, Vintagestory.API.Common.EnumHandling ByRef)":
            {
                global::Vintagestory.API.Common.EnumHandling arg4 = default;
                this.Activate(world, new Caller(), selection, tree, ref arg4);
                break;
            }
            case "BlockBehavior.Void GetPlacedBlockName(System.Text.StringBuilder, Vintagestory.API.Common.IWorldAccessor, Vintagestory.API.MathTools.BlockPos)":
            {
                this.GetPlacedBlockName(builder, world, pos);
                break;
            }
            case "BlockBehavior.Void OnAsyncClientParticleTick(Vintagestory.API.Client.IAsyncParticleManager, Vintagestory.API.MathTools.BlockPos, Single, Single)":
            {
                this.OnAsyncClientParticleTick(new CoverageAsyncParticleManager(blockAccessor), pos, 0.25f, 0.25f);
                break;
            }
            case "BlockBehavior.Void OnBlockBroken(Vintagestory.API.Common.IWorldAccessor, Vintagestory.API.MathTools.BlockPos, Vintagestory.API.Common.IPlayer, Single, Vintagestory.API.Common.EnumHandling ByRef)":
            {
                global::Vintagestory.API.Common.EnumHandling arg4 = default;
                this.OnBlockBroken(world, pos, player, 0.25f, ref arg4);
                break;
            }
            case "BlockBehavior.Void OnBlockBroken(Vintagestory.API.Common.IWorldAccessor, Vintagestory.API.MathTools.BlockPos, Vintagestory.API.Common.IPlayer, Vintagestory.API.Common.EnumHandling ByRef)":
            {
                global::Vintagestory.API.Common.EnumHandling arg3 = default;
                this.OnBlockBroken(world, pos, player, ref arg3);
                break;
            }
            case "BlockBehavior.Void OnBlockExploded(Vintagestory.API.Common.IWorldAccessor, Vintagestory.API.MathTools.BlockPos, Vintagestory.API.MathTools.BlockPos, Vintagestory.API.Common.EnumBlastType, Vintagestory.API.Common.EnumHandling ByRef)":
            {
                global::Vintagestory.API.Common.EnumHandling arg4 = default;
                this.OnBlockExploded(world, pos, pos, default, ref arg4);
                break;
            }
            case "BlockBehavior.Void OnBlockInteractStop(Single, Vintagestory.API.Common.IWorldAccessor, Vintagestory.API.Common.IPlayer, Vintagestory.API.Common.BlockSelection, Vintagestory.API.Common.EnumHandling ByRef)":
            {
                global::Vintagestory.API.Common.EnumHandling arg4 = default;
                this.OnBlockInteractStop(0.25f, world, player, selection, ref arg4);
                break;
            }
            case "BlockBehavior.Void OnBlockPlaced(Vintagestory.API.Common.IWorldAccessor, Vintagestory.API.MathTools.BlockPos, Vintagestory.API.Common.EnumHandling ByRef)":
            {
                global::Vintagestory.API.Common.EnumHandling arg2 = default;
                this.OnBlockPlaced(world, pos, ref arg2);
                break;
            }
            case "BlockBehavior.Void OnBlockRemoved(Vintagestory.API.Common.IWorldAccessor, Vintagestory.API.MathTools.BlockPos, Vintagestory.API.Common.EnumHandling ByRef)":
            {
                global::Vintagestory.API.Common.EnumHandling arg2 = default;
                this.OnBlockRemoved(world, pos, ref arg2);
                break;
            }
            case "BlockBehavior.Void OnCreatedByCrafting(Vintagestory.API.Common.ItemSlot[], Vintagestory.API.Common.ItemSlot, Vintagestory.API.Common.IRecipeBase, Vintagestory.API.Common.EnumHandling ByRef)":
            {
                global::Vintagestory.API.Common.EnumHandling arg3 = default;
                this.OnCreatedByCrafting([slot], slot, new CoverageRecipe(), ref arg3);
                break;
            }
            case "BlockBehavior.Void OnNeighbourBlockChange(Vintagestory.API.Common.IWorldAccessor, Vintagestory.API.MathTools.BlockPos, Vintagestory.API.MathTools.BlockPos, Vintagestory.API.Common.EnumHandling ByRef)":
            {
                global::Vintagestory.API.Common.EnumHandling arg3 = default;
                this.OnNeighbourBlockChange(world, pos, pos, ref arg3);
                break;
            }
            default:
                throw new ArgumentOutOfRangeException(nameof(key), key, "Unknown block hook coverage key.");
        }
    }
}

#pragma warning restore CS0618
