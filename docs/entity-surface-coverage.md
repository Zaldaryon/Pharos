# Entity and AI task surface coverage

This matrix is generated from `tests/Zaldaryon.Pharos.Tests/Fixtures/entity-surface-manifest.json` for Vintage Story 1.22.7.
The live server scenario compares the exact virtual member signatures and code-to-type registrations with this manifest.
Each AI task row links to an executable proof family checked against that task's registered code. Trigger, outcome, and after-stop text is descriptive documentation and is not fed to the test assertions.
The 500 ms after-stop observation suppresses rescheduling of the isolated task. Movement proofs confirm the task remains inactive; an in-flight path may continue after the task is stopped.
The quick CI lane checks that this generated file is current; the full CI lane runs the live registry comparison.

Regenerate with `python3 scripts/agent/generate-entity-surface-matrix.py`; use `--check` in CI.

Counts: 103 `Entity` members, 39 `EntityBehavior` members, 60 registered behaviors, and 46 registered AI tasks.

## Entity virtual members

| Member | Kind | Domain issue |
| --- | --- | --- |
| `Void AddBehavior(Vintagestory.API.Common.Entities.EntityBehavior)` | virtual member | [#239](https://github.com/Zaldaryon/Pharos/issues/239) |
| `Void AfterInitialized(Boolean)` | virtual member | [#239](https://github.com/Zaldaryon/Pharos/issues/239) |
| `Boolean CanCollect(Vintagestory.API.Common.Entities.Entity)` | virtual member | [#356](https://github.com/Zaldaryon/Pharos/issues/356) |
| `Void DidImportOrExport(Vintagestory.API.MathTools.BlockPos)` | virtual member | [#239](https://github.com/Zaldaryon/Pharos/issues/239) |
| `Void Die(Vintagestory.API.Common.EnumDespawnReason, Vintagestory.API.Common.DamageSource)` | virtual member | [#236](https://github.com/Zaldaryon/Pharos/issues/236) |
| `Void FromBytes(System.IO.BinaryReader, Boolean)` | virtual member | [#239](https://github.com/Zaldaryon/Pharos/issues/239) |
| `Void FromBytes(System.IO.BinaryReader, Boolean, System.Collections.Generic.Dictionary`2[System.String,System.String])` | virtual member | [#239](https://github.com/Zaldaryon/Pharos/issues/239) |
| `TEntityBehavior GetBehavior[TEntityBehavior]()` | virtual member | [#239](https://github.com/Zaldaryon/Pharos/issues/239) |
| `Vintagestory.API.Common.Entities.EntityBehavior GetBehavior(System.String)` | virtual member | [#239](https://github.com/Zaldaryon/Pharos/issues/239) |
| `Vintagestory.API.Common.ItemStack[] GetDrops(Vintagestory.API.Common.IWorldAccessor, Vintagestory.API.MathTools.BlockPos, Vintagestory.API.Common.IPlayer)` | virtual member | [#236](https://github.com/Zaldaryon/Pharos/issues/236) |
| `Void GetHeadPositionFromWatchedAttributes()` | virtual member | [#239](https://github.com/Zaldaryon/Pharos/issues/239) |
| `System.String GetInfoText()` | virtual member | [#239](https://github.com/Zaldaryon/Pharos/issues/239) |
| `Vintagestory.API.Client.WorldInteraction[] GetInteractionHelp(Vintagestory.API.Client.IClientWorldAccessor, Vintagestory.API.Common.EntitySelection, Vintagestory.API.Client.IClientPlayer)` | virtual member | [#239](https://github.com/Zaldaryon/Pharos/issues/239) |
| `TInterface GetInterface[TInterface]()` | virtual member | [#239](https://github.com/Zaldaryon/Pharos/issues/239) |
| `System.Collections.Generic.List`1[TInterface] GetInterfaces[TInterface]()` | virtual member | [#239](https://github.com/Zaldaryon/Pharos/issues/239) |
| `System.String GetName()` | virtual member | [#239](https://github.com/Zaldaryon/Pharos/issues/239) |
| `System.String GetPrefixAndCreatureName(System.String)` | virtual member | [#239](https://github.com/Zaldaryon/Pharos/issues/239) |
| `Vintagestory.API.Client.ITexPositionSource GetTextureSource()` | virtual member | [#239](https://github.com/Zaldaryon/Pharos/issues/239) |
| `Double GetTouchDistance()` | virtual member | [#239](https://github.com/Zaldaryon/Pharos/issues/239) |
| `Boolean HasBehavior(System.String)` | virtual member | [#239](https://github.com/Zaldaryon/Pharos/issues/239) |
| `Boolean HasBehavior[TEntityBehavior]()` | virtual member | [#239](https://github.com/Zaldaryon/Pharos/issues/239) |
| `Boolean HasTags(System.String[])` | virtual member | [#239](https://github.com/Zaldaryon/Pharos/issues/239) |
| `Void Ignite()` | virtual member | [#239](https://github.com/Zaldaryon/Pharos/issues/239) |
| `Boolean InRangeOf(Vintagestory.API.MathTools.Vec3d, Single, Single)` | virtual member | [#239](https://github.com/Zaldaryon/Pharos/issues/239) |
| `Void Initialize(Vintagestory.API.Common.Entities.EntityProperties, Vintagestory.API.Common.ICoreAPI, Int64)` | virtual member | [#239](https://github.com/Zaldaryon/Pharos/issues/239) |
| `Boolean IntersectsRay(Vintagestory.API.MathTools.Ray, Vintagestory.API.MathTools.AABBIntersectionTest, Double ByRef, Int32 ByRef)` | virtual member | [#239](https://github.com/Zaldaryon/Pharos/issues/239) |
| `Boolean IsActivityRunning(System.String)` | virtual member | [#239](https://github.com/Zaldaryon/Pharos/issues/239) |
| `Void MarkShapeModified()` | virtual member | [#239](https://github.com/Zaldaryon/Pharos/issues/239) |
| `Void Notify(System.String, System.Object)` | virtual member | [#239](https://github.com/Zaldaryon/Pharos/issues/239) |
| `Void OnAsyncParticleTick(Single, Vintagestory.API.Client.IAsyncParticleManager)` | virtual member | [#239](https://github.com/Zaldaryon/Pharos/issues/239) |
| `Vintagestory.API.Common.ItemStack OnCollected(Vintagestory.API.Common.Entities.Entity)` | virtual member | [#239](https://github.com/Zaldaryon/Pharos/issues/239) |
| `Void OnCollideWithLiquid()` | virtual member | [#239](https://github.com/Zaldaryon/Pharos/issues/239) |
| `Void OnCollided()` | virtual member | [#239](https://github.com/Zaldaryon/Pharos/issues/239) |
| `Void OnEntityDespawn(Vintagestory.API.Common.Entities.EntityDespawnData)` | virtual member | [#239](https://github.com/Zaldaryon/Pharos/issues/239) |
| `Void OnEntityLoaded()` | virtual member | [#239](https://github.com/Zaldaryon/Pharos/issues/239) |
| `Void OnEntitySpawn()` | virtual member | [#239](https://github.com/Zaldaryon/Pharos/issues/239) |
| `Void OnExitedLiquid()` | virtual member | [#239](https://github.com/Zaldaryon/Pharos/issues/239) |
| `Void OnFallToGround(Double)` | virtual member | [#239](https://github.com/Zaldaryon/Pharos/issues/239) |
| `Void OnGameTick(Single)` | virtual member | [#239](https://github.com/Zaldaryon/Pharos/issues/239) |
| `Void OnHurt(Vintagestory.API.Common.DamageSource, Single)` | virtual member | [#236](https://github.com/Zaldaryon/Pharos/issues/236) |
| `Void OnInteract(Vintagestory.API.Common.EntityAgent, Vintagestory.API.Common.ItemSlot, Vintagestory.API.MathTools.Vec3d, Vintagestory.API.Common.EnumInteractMode)` | virtual member | [#239](https://github.com/Zaldaryon/Pharos/issues/239) |
| `Void OnLoadCollectibleMappings(Vintagestory.API.Common.IWorldAccessor, System.Collections.Generic.Dictionary`2[System.Int32,Vintagestory.API.Common.AssetLocation], System.Collections.Generic.Dictionary`2[System.Int32,Vintagestory.API.Common.AssetLocation], Int32, Boolean)` | virtual member | [#239](https://github.com/Zaldaryon/Pharos/issues/239) |
| `Void OnReceivedClientPacket(Vintagestory.API.Server.IServerPlayer, Int32, Byte[])` | virtual member | [#239](https://github.com/Zaldaryon/Pharos/issues/239) |
| `Void OnReceivedServerAnimations(Int32[], Int32, Single[])` | virtual member | [#239](https://github.com/Zaldaryon/Pharos/issues/239) |
| `Void OnReceivedServerPacket(Int32, Byte[])` | virtual member | [#239](https://github.com/Zaldaryon/Pharos/issues/239) |
| `Void OnReceivedServerPos(Boolean)` | virtual member | [#239](https://github.com/Zaldaryon/Pharos/issues/239) |
| `Void OnStateChanged(Vintagestory.API.Common.EnumEntityState)` | virtual member | [#239](https://github.com/Zaldaryon/Pharos/issues/239) |
| `Void OnStoreCollectibleMappings(System.Collections.Generic.Dictionary`2[System.Int32,Vintagestory.API.Common.AssetLocation], System.Collections.Generic.Dictionary`2[System.Int32,Vintagestory.API.Common.AssetLocation])` | virtual member | [#239](https://github.com/Zaldaryon/Pharos/issues/239) |
| `Void OnTesselated()` | virtual member | [#239](https://github.com/Zaldaryon/Pharos/issues/239) |
| `Void OnTesselation(Vintagestory.API.Common.Shape ByRef, System.String)` | virtual member | [#239](https://github.com/Zaldaryon/Pharos/issues/239) |
| `Void OnTesselation(Vintagestory.API.Common.Shape ByRef, System.String, Boolean ByRef)` | virtual member | [#239](https://github.com/Zaldaryon/Pharos/issues/239) |
| `Void PlayEntitySound(System.String, Vintagestory.API.Common.IPlayer)` | virtual member | [#239](https://github.com/Zaldaryon/Pharos/issues/239) |
| `Boolean ReceiveDamage(Vintagestory.API.Common.DamageSource, Single)` | virtual member | [#236](https://github.com/Zaldaryon/Pharos/issues/236) |
| `Int32 RemainingActivityTime(System.String)` | virtual member | [#239](https://github.com/Zaldaryon/Pharos/issues/239) |
| `Void RemoveBehavior(Vintagestory.API.Common.Entities.EntityBehavior)` | virtual member | [#239](https://github.com/Zaldaryon/Pharos/issues/239) |
| `Void Revive()` | virtual member | [#236](https://github.com/Zaldaryon/Pharos/issues/236) |
| `Void SetActivityRunning(System.String, Int32)` | virtual member | [#239](https://github.com/Zaldaryon/Pharos/issues/239) |
| `Void SetAttributesFrom(Newtonsoft.Json.Linq.JToken)` | virtual member | [#239](https://github.com/Zaldaryon/Pharos/issues/239) |
| `Void SetCollisionBox(Single, Single)` | virtual member | [#239](https://github.com/Zaldaryon/Pharos/issues/239) |
| `Void SetHeadPositionToWatchedAttributes()` | virtual member | [#239](https://github.com/Zaldaryon/Pharos/issues/239) |
| `Void SetSelectionBox(Single, Single)` | virtual member | [#239](https://github.com/Zaldaryon/Pharos/issues/239) |
| `Boolean ShouldReceiveDamage(Vintagestory.API.Common.DamageSource, Single)` | virtual member | [#236](https://github.com/Zaldaryon/Pharos/issues/236) |
| `Void SpawnWaterMovementParticles(Single, Double, Double, Double)` | virtual member | [#239](https://github.com/Zaldaryon/Pharos/issues/239) |
| `Void StartAnimation(System.String)` | virtual member | [#239](https://github.com/Zaldaryon/Pharos/issues/239) |
| `Void StopAnimation(System.String)` | virtual member | [#239](https://github.com/Zaldaryon/Pharos/issues/239) |
| `Void TeleportTo(Int32, Int32, Int32)` | virtual member | [#237](https://github.com/Zaldaryon/Pharos/issues/237) |
| `Void TeleportTo(Vintagestory.API.Common.Entities.EntityPos, System.Action)` | virtual member | [#237](https://github.com/Zaldaryon/Pharos/issues/237) |
| `Void TeleportTo(Vintagestory.API.MathTools.BlockPos)` | virtual member | [#237](https://github.com/Zaldaryon/Pharos/issues/237) |
| `Void TeleportTo(Vintagestory.API.MathTools.Vec3d)` | virtual member | [#237](https://github.com/Zaldaryon/Pharos/issues/237) |
| `Void TeleportToDouble(Double, Double, Double, System.Action)` | virtual member | [#239](https://github.com/Zaldaryon/Pharos/issues/239) |
| `Void ToBytes(System.IO.BinaryWriter, Boolean)` | virtual member | [#239](https://github.com/Zaldaryon/Pharos/issues/239) |
| `Boolean TryEarlyLoadCollectibleMappings(Vintagestory.API.Common.IWorldAccessor, System.Collections.Generic.Dictionary`2[System.Int32,Vintagestory.API.Common.AssetLocation], System.Collections.Generic.Dictionary`2[System.Int32,Vintagestory.API.Common.AssetLocation], Int32, Boolean)` | virtual member | [#239](https://github.com/Zaldaryon/Pharos/issues/239) |
| `Boolean TryGiveItemStack(Vintagestory.API.Common.ItemStack)` | virtual member | [#236](https://github.com/Zaldaryon/Pharos/issues/236) |
| `Void UpdateAnimationDebugAttributes()` | virtual member | [#239](https://github.com/Zaldaryon/Pharos/issues/239) |
| `Void UpdateDebugAttributes()` | virtual member | [#239](https://github.com/Zaldaryon/Pharos/issues/239) |
| `Void WillExport(Vintagestory.API.MathTools.BlockPos)` | virtual member | [#239](https://github.com/Zaldaryon/Pharos/issues/239) |
| `Boolean get_AdjustCollisionBoxToAnimation()` | property accessor | [#239](https://github.com/Zaldaryon/Pharos/issues/239) |
| `Boolean get_Alive()` | property accessor | [#239](https://github.com/Zaldaryon/Pharos/issues/239) |
| `Boolean get_AllowOutsideLoadedRange()` | property accessor | [#239](https://github.com/Zaldaryon/Pharos/issues/239) |
| `Boolean get_AlwaysActive()` | property accessor | [#239](https://github.com/Zaldaryon/Pharos/issues/239) |
| `Vintagestory.API.Common.IAnimationManager get_AnimManager()` | property accessor | [#239](https://github.com/Zaldaryon/Pharos/issues/239) |
| `Boolean get_ApplyGravity()` | property accessor | [#239](https://github.com/Zaldaryon/Pharos/issues/239) |
| `Boolean get_CanAttackInside()` | property accessor | [#239](https://github.com/Zaldaryon/Pharos/issues/239) |
| `Boolean get_CanStepPitch()` | property accessor | [#239](https://github.com/Zaldaryon/Pharos/issues/239) |
| `Boolean get_CanSwivel()` | property accessor | [#239](https://github.com/Zaldaryon/Pharos/issues/239) |
| `Boolean get_CanSwivelNow()` | property accessor | [#239](https://github.com/Zaldaryon/Pharos/issues/239) |
| `Double get_FrustumSphereRadius()` | property accessor | [#239](https://github.com/Zaldaryon/Pharos/issues/239) |
| `Single get_ImpactBlockUpdateChance()` | property accessor | [#239](https://github.com/Zaldaryon/Pharos/issues/239) |
| `Boolean get_IsCreature()` | property accessor | [#239](https://github.com/Zaldaryon/Pharos/issues/239) |
| `Boolean get_IsInteractable()` | property accessor | [#239](https://github.com/Zaldaryon/Pharos/issues/239) |
| `Double get_LadderFixDelta()` | property accessor | [#239](https://github.com/Zaldaryon/Pharos/issues/239) |
| `Byte[] get_LightHsv()` | property accessor | [#239](https://github.com/Zaldaryon/Pharos/issues/239) |
| `Vintagestory.API.MathTools.Vec3d get_LocalEyePos()` | property accessor | [#239](https://github.com/Zaldaryon/Pharos/issues/239) |
| `Single get_MaterialDensity()` | property accessor | [#239](https://github.com/Zaldaryon/Pharos/issues/239) |
| `Boolean get_ShouldDespawn()` | property accessor | [#239](https://github.com/Zaldaryon/Pharos/issues/239) |
| `Boolean get_StoreWithChunk()` | property accessor | [#239](https://github.com/Zaldaryon/Pharos/issues/239) |
| `Double get_SwimmingOffsetY()` | property accessor | [#239](https://github.com/Zaldaryon/Pharos/issues/239) |
| `Void set_Alive(Boolean)` | property accessor | [#239](https://github.com/Zaldaryon/Pharos/issues/239) |
| `Void set_AlwaysActive(Boolean)` | property accessor | [#239](https://github.com/Zaldaryon/Pharos/issues/239) |
| `Void set_AnimManager(Vintagestory.API.Common.IAnimationManager)` | property accessor | [#239](https://github.com/Zaldaryon/Pharos/issues/239) |
| `Void set_ImpactBlockUpdateChance(Single)` | property accessor | [#239](https://github.com/Zaldaryon/Pharos/issues/239) |
| `Void set_LightHsv(Byte[])` | property accessor | [#239](https://github.com/Zaldaryon/Pharos/issues/239) |
| `Void set_LocalEyePos(Vintagestory.API.MathTools.Vec3d)` | property accessor | [#239](https://github.com/Zaldaryon/Pharos/issues/239) |

## EntityBehavior virtual members

| Member | Kind | Domain issue |
| --- | --- | --- |
| `Void AfterInitialized(Boolean)` | virtual member | [#239](https://github.com/Zaldaryon/Pharos/issues/239) |
| `Void DidAttack(Vintagestory.API.Common.DamageSource, Vintagestory.API.Common.EntityAgent, Vintagestory.API.Common.EnumHandling ByRef)` | virtual member | [#236](https://github.com/Zaldaryon/Pharos/issues/236) |
| `Void FromBytes(Boolean)` | virtual member | [#239](https://github.com/Zaldaryon/Pharos/issues/239) |
| `Vintagestory.API.Common.ItemStack[] GetDrops(Vintagestory.API.Common.IWorldAccessor, Vintagestory.API.MathTools.BlockPos, Vintagestory.API.Common.IPlayer, Vintagestory.API.Common.EnumHandling ByRef)` | virtual member | [#239](https://github.com/Zaldaryon/Pharos/issues/239) |
| `Void GetInfoText(System.Text.StringBuilder)` | virtual member | [#239](https://github.com/Zaldaryon/Pharos/issues/239) |
| `Vintagestory.API.Client.WorldInteraction[] GetInteractionHelp(Vintagestory.API.Client.IClientWorldAccessor, Vintagestory.API.Common.EntitySelection, Vintagestory.API.Client.IClientPlayer, Vintagestory.API.Common.EnumHandling ByRef)` | virtual member | [#239](https://github.com/Zaldaryon/Pharos/issues/239) |
| `System.String GetName(Vintagestory.API.Common.EnumHandling ByRef)` | virtual member | [#239](https://github.com/Zaldaryon/Pharos/issues/239) |
| `Vintagestory.API.Client.ITexPositionSource GetTextureSource(Vintagestory.API.Common.EnumHandling ByRef)` | virtual member | [#239](https://github.com/Zaldaryon/Pharos/issues/239) |
| `Single GetTouchDistance(Vintagestory.API.Common.EnumHandling ByRef)` | virtual member | [#239](https://github.com/Zaldaryon/Pharos/issues/239) |
| `Void Initialize(Vintagestory.API.Common.Entities.EntityProperties, Vintagestory.API.Datastructures.JsonObject)` | virtual member | [#239](https://github.com/Zaldaryon/Pharos/issues/239) |
| `Boolean IntersectsRay(Vintagestory.API.MathTools.Ray, Vintagestory.API.MathTools.AABBIntersectionTest, Double ByRef, Int32 ByRef, Vintagestory.API.Common.EnumHandling ByRef)` | virtual member | [#239](https://github.com/Zaldaryon/Pharos/issues/239) |
| `Void Notify(System.String, System.Object)` | virtual member | [#239](https://github.com/Zaldaryon/Pharos/issues/239) |
| `Void OnEntityDeath(Vintagestory.API.Common.DamageSource)` | virtual member | [#236](https://github.com/Zaldaryon/Pharos/issues/236) |
| `Void OnEntityDespawn(Vintagestory.API.Common.Entities.EntityDespawnData)` | virtual member | [#239](https://github.com/Zaldaryon/Pharos/issues/239) |
| `Void OnEntityLoaded()` | virtual member | [#239](https://github.com/Zaldaryon/Pharos/issues/239) |
| `Void OnEntityReceiveDamage(Vintagestory.API.Common.DamageSource, Single ByRef)` | virtual member | [#236](https://github.com/Zaldaryon/Pharos/issues/236) |
| `Void OnEntityReceiveSaturation(Single, Vintagestory.API.Common.EnumFoodCategory, Single, Single)` | virtual member | [#235](https://github.com/Zaldaryon/Pharos/issues/235) |
| `Void OnEntityRevive()` | virtual member | [#236](https://github.com/Zaldaryon/Pharos/issues/236) |
| `Void OnEntitySpawn()` | virtual member | [#239](https://github.com/Zaldaryon/Pharos/issues/239) |
| `Void OnFallToGround(Vintagestory.API.MathTools.Vec3d, Double)` | virtual member | [#239](https://github.com/Zaldaryon/Pharos/issues/239) |
| `Void OnGameTick(Single)` | virtual member | [#239](https://github.com/Zaldaryon/Pharos/issues/239) |
| `Void OnInteract(Vintagestory.API.Common.EntityAgent, Vintagestory.API.Common.ItemSlot, Vintagestory.API.MathTools.Vec3d, Vintagestory.API.Common.EnumInteractMode, Vintagestory.API.Common.EnumHandling ByRef)` | virtual member | [#239](https://github.com/Zaldaryon/Pharos/issues/239) |
| `Void OnLoadCollectibleMappings(Vintagestory.API.Common.IWorldAccessor, System.Collections.Generic.Dictionary`2[System.Int32,Vintagestory.API.Common.AssetLocation], System.Collections.Generic.Dictionary`2[System.Int32,Vintagestory.API.Common.AssetLocation], Boolean)` | virtual member | [#239](https://github.com/Zaldaryon/Pharos/issues/239) |
| `Void OnReceivedClientPacket(Vintagestory.API.Server.IServerPlayer, Int32, Byte[], Vintagestory.API.Common.EnumHandling ByRef)` | virtual member | [#239](https://github.com/Zaldaryon/Pharos/issues/239) |
| `Void OnReceivedServerPacket(Int32, Byte[], Vintagestory.API.Common.EnumHandling ByRef)` | virtual member | [#239](https://github.com/Zaldaryon/Pharos/issues/239) |
| `Void OnReceivedServerPos(Boolean, Vintagestory.API.Common.EnumHandling ByRef)` | virtual member | [#239](https://github.com/Zaldaryon/Pharos/issues/239) |
| `Void OnStateChanged(Vintagestory.API.Common.EnumEntityState, Vintagestory.API.Common.EnumHandling ByRef)` | virtual member | [#239](https://github.com/Zaldaryon/Pharos/issues/239) |
| `Void OnStoreCollectibleMappings(System.Collections.Generic.Dictionary`2[System.Int32,Vintagestory.API.Common.AssetLocation], System.Collections.Generic.Dictionary`2[System.Int32,Vintagestory.API.Common.AssetLocation])` | virtual member | [#239](https://github.com/Zaldaryon/Pharos/issues/239) |
| `Void OnTesselated()` | virtual member | [#239](https://github.com/Zaldaryon/Pharos/issues/239) |
| `Void OnTesselation(Vintagestory.API.Common.Shape ByRef, System.String, Boolean ByRef, System.String[] ByRef)` | virtual member | [#239](https://github.com/Zaldaryon/Pharos/issues/239) |
| `System.String PropertyName()` | abstract hook | [#239](https://github.com/Zaldaryon/Pharos/issues/239) |
| `Boolean ShouldEarlyLoadCollectibleMappings()` | virtual member | [#239](https://github.com/Zaldaryon/Pharos/issues/239) |
| `Void TestCommand(System.Object)` | virtual member | [#239](https://github.com/Zaldaryon/Pharos/issues/239) |
| `Void ToBytes(Boolean)` | virtual member | [#239](https://github.com/Zaldaryon/Pharos/issues/239) |
| `Boolean ToleratesDamageFrom(Vintagestory.API.Common.Entities.Entity, Vintagestory.API.Common.EnumHandling ByRef)` | virtual member | [#236](https://github.com/Zaldaryon/Pharos/issues/236) |
| `Boolean TryEarlyLoadCollectibleMappings(Vintagestory.API.Common.IWorldAccessor, System.Collections.Generic.Dictionary`2[System.Int32,Vintagestory.API.Common.AssetLocation], System.Collections.Generic.Dictionary`2[System.Int32,Vintagestory.API.Common.AssetLocation], Boolean, Vintagestory.API.Common.Entities.EntityProperties, Vintagestory.API.Datastructures.JsonObject)` | virtual member | [#239](https://github.com/Zaldaryon/Pharos/issues/239) |
| `Boolean TryGiveItemStack(Vintagestory.API.Common.ItemStack, Vintagestory.API.Common.EnumHandling ByRef)` | virtual member | [#239](https://github.com/Zaldaryon/Pharos/issues/239) |
| `Void UpdateColSelBoxes()` | virtual member | [#239](https://github.com/Zaldaryon/Pharos/issues/239) |
| `Boolean get_ThreadSafe()` | property accessor | [#239](https://github.com/Zaldaryon/Pharos/issues/239) |

## Registered entity behaviors

| Behavior code | Runtime type | Domain issue |
| --- | --- | --- |
| `activitydriven` | `Vintagestory.GameContent.EntityBehaviorActivityDriven` | [#239](https://github.com/Zaldaryon/Pharos/issues/239) |
| `aimingaccuracy` | `Vintagestory.GameContent.EntityBehaviorAimingAccuracy` | [#350](https://github.com/Zaldaryon/Pharos/issues/350) |
| `antlergrowth` | `Vintagestory.GameContent.EntityBehaviorAntlerGrowth` | [#356](https://github.com/Zaldaryon/Pharos/issues/356) |
| `attachable` | `Vintagestory.GameContent.EntityBehaviorAttachable` | [#237](https://github.com/Zaldaryon/Pharos/issues/237) |
| `bodytemperature` | `Vintagestory.GameContent.EntityBehaviorBodyTemperature` | [#235](https://github.com/Zaldaryon/Pharos/issues/235) |
| `boss` | `Vintagestory.GameContent.EntityBehaviorBoss` | [#350](https://github.com/Zaldaryon/Pharos/issues/350) |
| `bossErel` | `Vintagestory.GameContent.EntityBehaviorErelBoss` | [#350](https://github.com/Zaldaryon/Pharos/issues/350) |
| `breathe` | `Vintagestory.GameContent.EntityBehaviorBreathe` | [#235](https://github.com/Zaldaryon/Pharos/issues/235) |
| `collectitems` | `Vintagestory.GameContent.EntityBehaviorCollectEntities` | [#356](https://github.com/Zaldaryon/Pharos/issues/356) |
| `commandable` | `Vintagestory.GameContent.EntityBehaviorCommandable` | [#237](https://github.com/Zaldaryon/Pharos/issues/237) |
| `controlledphysics` | `Vintagestory.GameContent.EntityBehaviorControlledPhysics` | [#239](https://github.com/Zaldaryon/Pharos/issues/239) |
| `conversable` | `Vintagestory.GameContent.EntityBehaviorConversable` | [#357](https://github.com/Zaldaryon/Pharos/issues/357) |
| `creaturecarrier` | `Vintagestory.GameContent.EntityBehaviorCreatureCarrier` | [#237](https://github.com/Zaldaryon/Pharos/issues/237) |
| `deaddecay` | `Vintagestory.GameContent.EntityBehaviorDeadDecay` | [#236](https://github.com/Zaldaryon/Pharos/issues/236) |
| `despawn` | `Vintagestory.GameContent.EntityBehaviorDespawn` | [#239](https://github.com/Zaldaryon/Pharos/issues/239) |
| `drunktyping` | `Vintagestory.GameContent.EntityBehaviorDrunkTyping` | [#357](https://github.com/Zaldaryon/Pharos/issues/357) |
| `ellipsoidalrepulseagents` | `Vintagestory.GameContent.EntityBehaviorEllipsoidalRepulseAgents` | [#350](https://github.com/Zaldaryon/Pharos/issues/350) |
| `emotionstates` | `Vintagestory.GameContent.EntityBehaviorEmotionStates` | [#350](https://github.com/Zaldaryon/Pharos/issues/350) |
| `entitystatetags` | `Vintagestory.GameContent.EntityBehaviorEntityStateTags` | [#350](https://github.com/Zaldaryon/Pharos/issues/350) |
| `extraskinnable` | `Vintagestory.GameContent.EntityBehaviorExtraSkinnable` | [#239](https://github.com/Zaldaryon/Pharos/issues/239) |
| `floatupwhenstuck` | `Vintagestory.GameContent.EntityBehaviorFloatUpWhenStuck` | [#239](https://github.com/Zaldaryon/Pharos/issues/239) |
| `gait` | `Vintagestory.GameContent.EntityBehaviorGait` | [#239](https://github.com/Zaldaryon/Pharos/issues/239) |
| `grow` | `Vintagestory.GameContent.EntityBehaviorGrow` | [#356](https://github.com/Zaldaryon/Pharos/issues/356) |
| `harvestable` | `Vintagestory.GameContent.EntityBehaviorHarvestable` | [#356](https://github.com/Zaldaryon/Pharos/issues/356) |
| `health` | `Vintagestory.GameContent.EntityBehaviorHealth` | [#235](https://github.com/Zaldaryon/Pharos/issues/235) |
| `hidewatersurface` | `Vintagestory.GameContent.EntityBehaviorHideWaterSurface` | [#239](https://github.com/Zaldaryon/Pharos/issues/239) |
| `hunger` | `Vintagestory.GameContent.EntityBehaviorHunger` | [#235](https://github.com/Zaldaryon/Pharos/issues/235) |
| `idleanimations` | `Vintagestory.GameContent.EntityBehaviorIdleAnimations` | [#357](https://github.com/Zaldaryon/Pharos/issues/357) |
| `interpolateposition` | `EntityBehaviorInterpolatePosition` | [#239](https://github.com/Zaldaryon/Pharos/issues/239) |
| `milkable` | `Vintagestory.GameContent.EntityBehaviorMilkable` | [#356](https://github.com/Zaldaryon/Pharos/issues/356) |
| `mortallywoundable` | `Vintagestory.GameContent.EntityBehaviorMortallyWoundable` | [#236](https://github.com/Zaldaryon/Pharos/issues/236) |
| `mouthinventory` | `Vintagestory.GameContent.EntityBehaviorMouthInventory` | [#356](https://github.com/Zaldaryon/Pharos/issues/356) |
| `multiply` | `Vintagestory.GameContent.EntityBehaviorMultiply` | [#356](https://github.com/Zaldaryon/Pharos/issues/356) |
| `multiplybase` | `Vintagestory.GameContent.EntityBehaviorMultiplyBase` | [#356](https://github.com/Zaldaryon/Pharos/issues/356) |
| `nametag` | `Vintagestory.GameContent.EntityBehaviorNameTag` | [#357](https://github.com/Zaldaryon/Pharos/issues/357) |
| `openablecontainer` | `Vintagestory.GameContent.EntityBehaviorOpenableContainer` | [#239](https://github.com/Zaldaryon/Pharos/issues/239) |
| `ownable` | `Vintagestory.GameContent.EntityBehaviorOwnable` | [#237](https://github.com/Zaldaryon/Pharos/issues/237) |
| `passivephysics` | `Vintagestory.API.Common.EntityBehaviorPassivePhysics` | [#239](https://github.com/Zaldaryon/Pharos/issues/239) |
| `passivephysicsmultibox` | `Vintagestory.API.Common.EntityBehaviorPassivePhysicsMultiBox` | [#239](https://github.com/Zaldaryon/Pharos/issues/239) |
| `pettable` | `Vintagestory.GameContent.EntityBehaviorPettable` | [#237](https://github.com/Zaldaryon/Pharos/issues/237) |
| `placeblock` | `Vintagestory.GameContent.EntityBehaviorPlaceBlock` | [#239](https://github.com/Zaldaryon/Pharos/issues/239) |
| `playerinventory` | `Vintagestory.GameContent.EntityBehaviorPlayerInventory` | [#235](https://github.com/Zaldaryon/Pharos/issues/235) |
| `playerphysics` | `Vintagestory.GameContent.EntityBehaviorPlayerPhysics` | [#237](https://github.com/Zaldaryon/Pharos/issues/237) |
| `playerrevivable` | `Vintagestory.GameContent.EntityBehaviorPlayerRevivable` | [#236](https://github.com/Zaldaryon/Pharos/issues/236) |
| `repulseagents` | `Vintagestory.GameContent.EntityBehaviorRepulseAgents` | [#350](https://github.com/Zaldaryon/Pharos/issues/350) |
| `revivablesimple` | `Vintagestory.GameContent.EntityBehaviorRevivableSimple` | [#236](https://github.com/Zaldaryon/Pharos/issues/236) |
| `reviveondeath` | `Vintagestory.GameContent.EntityBehaviorReviveOnDeath` | [#236](https://github.com/Zaldaryon/Pharos/issues/236) |
| `rideable` | `Vintagestory.GameContent.EntityBehaviorRideable` | [#237](https://github.com/Zaldaryon/Pharos/issues/237) |
| `rideableaccessories` | `Vintagestory.GameContent.EntityBehaviorRideableAccessories` | [#237](https://github.com/Zaldaryon/Pharos/issues/237) |
| `rightclickpickup` | `Vintagestory.GameContent.EntityBehaviorRightClickPickup` | [#239](https://github.com/Zaldaryon/Pharos/issues/239) |
| `ripharvestable` | `Vintagestory.GameContent.EntityBehaviorRipHarvestable` | [#356](https://github.com/Zaldaryon/Pharos/issues/356) |
| `ropetieable` | `Vintagestory.GameContent.EntityBehaviorRopeTieable` | [#237](https://github.com/Zaldaryon/Pharos/issues/237) |
| `seatable` | `Vintagestory.GameContent.EntityBehaviorSeatable` | [#237](https://github.com/Zaldaryon/Pharos/issues/237) |
| `selectionboxes` | `Vintagestory.GameContent.EntityBehaviorSelectionBoxes` | [#239](https://github.com/Zaldaryon/Pharos/issues/239) |
| `seraphinventory` | `Vintagestory.GameContent.EntityBehaviorSeraphInventory` | [#235](https://github.com/Zaldaryon/Pharos/issues/235) |
| `taskai` | `Vintagestory.GameContent.EntityBehaviorTaskAI` | [#239](https://github.com/Zaldaryon/Pharos/issues/239) |
| `temporalStabilityAffected` | `Vintagestory.GameContent.EntityBehaviorTemporalStabilityAffected` | [#350](https://github.com/Zaldaryon/Pharos/issues/350) |
| `tiredness` | `Vintagestory.GameContent.EntityBehaviorTiredness` | [#235](https://github.com/Zaldaryon/Pharos/issues/235) |
| `villagerinventory` | `Vintagestory.GameContent.EntityBehaviorVillagerInv` | [#357](https://github.com/Zaldaryon/Pharos/issues/357) |
| `writingsurface` | `Vintagestory.GameContent.EntityBehaviorWritingSurface` | [#357](https://github.com/Zaldaryon/Pharos/issues/357) |

## Registered AI tasks

| Task code | Runtime type | Declared entity | Test actor | Config source | Executable proof | Trigger description | Outcome description | After-stop observation | Scenario |
| --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |
| `bellalarm` | `Vintagestory.GameContent.AiTaskBellAlarm` | `game:bell-normal` | `game:bell-normal` | `bellalarm` | `bell-spawn` | A nearby survival player matches onNearbyEntityCodes. | The task spawns one configured drifter encounter entity. | Stopping the task prevents another encounter spawn. | `AiTaskCoverageTests.RegisteredTask_IsolatedTaskProducesItsDeclaredOutcomeAndStops` |
| `bellalarm-r` | `Vintagestory.GameContent.AiTaskBellAlarmR` | `game:bell-normal` | `game:bell-normal` | `bellalarm` | `bell-spawn` | A nearby survival player matches onNearbyEntityCodes. | The task spawns one configured drifter encounter entity. | Stopping the task prevents another encounter spawn. | `AiTaskCoverageTests.RegisteredTask_IsolatedTaskProducesItsDeclaredOutcomeAndStops` |
| `cometoowner` | `Vintagestory.GameContent.AiTaskComeToOwner` | `game:locust-bronze-hacked` | `game:locust-bronze-hacked` | `cometoowner` | `owner-approach` | The entity has an ownedby UID for the nearby player and starts eight blocks away. | The entity moves closer to its owner. | The task stays inactive during the 500 ms observation after stopping. | `AiTaskCoverageTests.RegisteredTask_IsolatedTaskProducesItsDeclaredOutcomeAndStops` |
| `cometoowner-r` | `Vintagestory.GameContent.AiTaskComeToOwnerR` | `game:locust-bronze-hacked` | `game:locust-bronze-hacked` | `cometoowner` | `owner-approach` | The entity has an ownedby UID for the nearby player and starts eight blocks away. | The entity moves closer to its owner. | The task stays inactive during the 500 ms observation after stopping. | `AiTaskCoverageTests.RegisteredTask_IsolatedTaskProducesItsDeclaredOutcomeAndStops` |
| `eathelditem-r` | `Vintagestory.GameContent.AiTaskEatHeldItemR` | `game:raccoon-common-adult-male` | `game:raccoon-common-adult-male` | `explicit-minimal` | `held-food-consumption` | A raccoon starts with three accepted food items in its left-hand inventory slot. | The task consumes held or inventory food and raises hunger saturation. | Stopping the task leaves the remaining food and hunger unchanged. | `AiTaskCoverageTests.RegisteredTask_IsolatedTaskProducesItsDeclaredOutcomeAndStops` |
| `eidolonmeleeattack` | `Vintagestory.GameContent.AiTaskEidolonMeleeAttack` | `game:eidolon-immobilized` | `game:trader-female-agriculture-cold` | `eidolon-immobilized` | `damage-player` | A survival player stands within the Eidolon melee attack range. | The specialized attack lowers the player health. | Stopping the task prevents another attack. | `AiTaskCoverageTests.RegisteredTask_IsolatedTaskProducesItsDeclaredOutcomeAndStops` |
| `eidolonslam` | `Vintagestory.GameContent.AiTaskEidolonSlam` | `game:eidolon-immobilized` | `game:trader-female-agriculture-cold` | `eidolon-immobilized` | `spawn-projectile` | A survival player stands within the configured slam range. | The task spawns its configured rockfall projectile. | Stopping the task prevents another projectile spawn. | `AiTaskCoverageTests.RegisteredTask_IsolatedTaskProducesItsDeclaredOutcomeAndStops` |
| `fishmovefast` | `Vintagestory.GameContent.AiTaskFishMoveFast` | `game:fish-freshwater-crappie-black-adult` | `game:fish-freshwater-crappie-black-adult` | `freshwater-adult` | `liquid-waypoint` | The fish is swimming and liquid blocks surround its start position. | The swimming fish moves toward a liquid waypoint. | The task stays inactive during the 500 ms observation after stopping. | `AiTaskCoverageTests.RegisteredTask_IsolatedTaskProducesItsDeclaredOutcomeAndStops` |
| `fishoutofwater` | `Vintagestory.GameContent.AiTaskFishOutOfWater` | `game:fish-freshwater-crappie-black-adult` | `game:fish-freshwater-crappie-black-adult` | `freshwater-adult` | `liquid-waypoint` | The fish is on dry ground next to a ring of liquid blocks. | The fish chooses a nearby liquid block and moves toward it. | The task stays inactive during the 500 ms observation after stopping. | `AiTaskCoverageTests.RegisteredTask_IsolatedTaskProducesItsDeclaredOutcomeAndStops` |
| `fleeentity` | `Vintagestory.GameContent.AiTaskFleeEntity` | `game:trader-female-agriculture-cold` | `game:trader-female-agriculture-cold` | `fleeentity` | `flee-target` | A matching chicken rooster starts three blocks from the isolated trader. | The trader increases its distance from the matching creature. | The task stays inactive during the 500 ms observation after stopping. | `AiTaskCoverageTests.RegisteredTask_IsolatedTaskProducesItsDeclaredOutcomeAndStops` |
| `fleeentity-r` | `Vintagestory.GameContent.AiTaskFleeEntityR` | `game:trader-female-agriculture-cold` | `game:trader-female-agriculture-cold` | `fleeentity` | `flee-target` | A matching chicken rooster starts three blocks from the isolated trader. | The trader increases its distance from the matching creature. | The task stays inactive during the 500 ms observation after stopping. | `AiTaskCoverageTests.RegisteredTask_IsolatedTaskProducesItsDeclaredOutcomeAndStops` |
| `followleadholder` | `Vintagestory.GameContent.AiTaskFollowLeadHolder` | `game:chicken-hen` | `game:chicken-hen` | `followleadholder` | `follow-lead` | A chicken is attached to the nearby player with a real rope link. | The chicken moves closer to its rope-linked holder. | The task stays inactive during the 500 ms observation after stopping. | `AiTaskCoverageTests.RegisteredTask_IsolatedTaskProducesItsDeclaredOutcomeAndStops` |
| `followleadholder-r` | `Vintagestory.GameContent.AiTaskFollowLeadHolderR` | `game:chicken-hen` | `game:chicken-hen` | `followleadholder` | `follow-lead` | A chicken is attached to the nearby player with a real rope link. | The task starts a path toward its rope-linked holder. | The stopped task stays out of the active list for 500 ms; its in-flight path may continue. | `AiTaskCoverageTests.RegisteredTask_IsolatedTaskProducesItsDeclaredOutcomeAndStops` |
| `getoutofwater` | `Vintagestory.GameContent.AiTaskGetOutOfWater` | `game:bellmini-normal` | `game:bellmini-normal` | `getoutofwater` | `leave-liquid` | The isolated entity is marked swimming with its feet in liquid. | The entity starts moving toward a dry position. | The task stays inactive during the 500 ms observation after stopping. | `AiTaskCoverageTests.RegisteredTask_IsolatedTaskProducesItsDeclaredOutcomeAndStops` |
| `getoutofwater-r` | `Vintagestory.GameContent.AiTaskGetOutOfWaterR` | `game:bellmini-normal` | `game:bellmini-normal` | `getoutofwater` | `leave-liquid` | The isolated entity is marked swimming with its feet in liquid. | The entity starts moving toward a dry position. | The task stays inactive during the 500 ms observation after stopping. | `AiTaskCoverageTests.RegisteredTask_IsolatedTaskProducesItsDeclaredOutcomeAndStops` |
| `gotoentity` | `Vintagestory.GameContent.AiTaskGotoEntity` | `game:chicken-rooster` | `game:chicken-rooster` | `programmatic-target` | `target-approach` | The isolated gotoentity task receives a loaded owner entity ID before spawn. | The rooster moves closer to the supplied target. | The task stays inactive during the 500 ms observation after stopping. | `AiTaskCoverageTests.RegisteredTask_IsolatedTaskProducesItsDeclaredOutcomeAndStops` |
| `idle` | `Vintagestory.GameContent.AiTaskIdle` | `game:trader-female-agriculture-cold` | `game:trader-female-agriculture-cold` | `idle` | `idle-animation` | The isolated trader has no competing AI task and can execute immediately. | The idle task starts its configured laugh animation and changes its idle sound modifier. | Stopping the task clears the laugh animation. | `AiTaskCoverageTests.RegisteredTask_IsolatedTaskProducesItsDeclaredOutcomeAndStops` |
| `idle-r` | `Vintagestory.GameContent.AiTaskIdleR` | `game:trader-female-agriculture-cold` | `game:trader-female-agriculture-cold` | `idle` | `idle-animation` | The isolated trader has no competing AI task and can execute immediately. | The idle task starts its configured laugh animation and changes its idle sound modifier. | Stopping the task clears the laugh animation. | `AiTaskCoverageTests.RegisteredTask_IsolatedTaskProducesItsDeclaredOutcomeAndStops` |
| `jealousmeleeattack` | `Vintagestory.GameContent.AiTaskJealousMeleeAttack` | `game:locust-bronze-hacked` | `game:locust-bronze-hacked` | `jealousmeleeattack` | `damage-rival` | A locust is near a chicken rival that is actively targeting the guarded player. | The task lowers the rival entity health. | Stopping the task prevents further rival damage. | `AiTaskCoverageTests.RegisteredTask_IsolatedTaskProducesItsDeclaredOutcomeAndStops` |
| `jealousseekentity` | `Vintagestory.GameContent.AiTaskJealousSeekEntity` | `game:locust-bronze-hacked` | `game:locust-bronze-hacked` | `jealousseekentity` | `approach-rival` | A locust is near a chicken rival that is actively targeting the guarded player. | The task moves closer to its rival target. | The task stays inactive during the 500 ms observation after stopping. | `AiTaskCoverageTests.RegisteredTask_IsolatedTaskProducesItsDeclaredOutcomeAndStops` |
| `lookaround` | `Vintagestory.GameContent.AiTaskLookAround` | `game:trader-female-agriculture-cold` | `game:trader-female-agriculture-cold` | `lookaround` | `turn-once` | The isolated trader has no competing AI task and can execute immediately. | The task changes entity yaw when it starts. | Stopping the task prevents another yaw change. | `AiTaskCoverageTests.RegisteredTask_IsolatedTaskProducesItsDeclaredOutcomeAndStops` |
| `lookaround-r` | `Vintagestory.GameContent.AiTaskLookAroundR` | `game:trader-female-agriculture-cold` | `game:trader-female-agriculture-cold` | `lookaround` | `turn-once` | The isolated trader has no competing AI task and can execute immediately. | The task changes entity yaw when it starts. | Stopping the task prevents another yaw change. | `AiTaskCoverageTests.RegisteredTask_IsolatedTaskProducesItsDeclaredOutcomeAndStops` |
| `lookatentity` | `Vintagestory.GameContent.AiTaskLookAtEntity` | `game:eidolon-immobilized` | `game:trader-female-agriculture-cold` | `lookatentity` | `face-target` | A visible chicken rooster matches entityCodes inside the configured search range. | The task turns the entity toward a matching creature. | Stopping the task prevents further turning. | `AiTaskCoverageTests.RegisteredTask_IsolatedTaskProducesItsDeclaredOutcomeAndStops` |
| `lookatentity-r` | `Vintagestory.GameContent.AiTaskLookAtEntityR` | `game:eidolon-immobilized` | `game:trader-female-agriculture-cold` | `lookatentity` | `face-target` | A visible chicken rooster matches entityCodes inside the configured search range. | The task turns the entity toward a matching creature. | Stopping the task prevents further turning. | `AiTaskCoverageTests.RegisteredTask_IsolatedTaskProducesItsDeclaredOutcomeAndStops` |
| `meleeattack` | `Vintagestory.GameContent.AiTaskMeleeAttack` | `game:trader-female-agriculture-cold` | `game:trader-female-agriculture-cold` | `meleeattack` | `damage-player` | A survival-mode player is within melee range of the isolated trader. | The task lowers the player health. | Stopping the task prevents further player damage. | `AiTaskCoverageTests.RegisteredTask_IsolatedTaskProducesItsDeclaredOutcomeAndStops` |
| `meleeattack-r` | `Vintagestory.GameContent.AiTaskMeleeAttackR` | `game:trader-female-agriculture-cold` | `game:trader-female-agriculture-cold` | `meleeattack` | `damage-player` | A survival-mode player is within melee range of the isolated trader. | The task lowers the player health. | Stopping the task prevents further player damage. | `AiTaskCoverageTests.RegisteredTask_IsolatedTaskProducesItsDeclaredOutcomeAndStops` |
| `meleeattacktargetingentity` | `Vintagestory.GameContent.AiTaskMeleeAttackTargetingEntity` | `game:locust-bronze-hacked` | `game:locust-bronze-hacked` | `meleeattacktargetingentity` | `damage-rival` | A guarded locust and an eligible rival entity are within melee range. | The task lowers the rival entity health. | Stopping the task prevents further rival damage. | `AiTaskCoverageTests.RegisteredTask_IsolatedTaskProducesItsDeclaredOutcomeAndStops` |
| `seekblockandlay` | `Vintagestory.GameContent.AiTaskSeekBlockAndLay` | `game:chicken-hen` | `game:chicken-hen` | `seekblockandlay` | `lay-egg` | A hungry hen, suitable ground nest POI, and nearby rooster satisfy the laying preconditions. | The task adds a raw chicken egg to the selected nest. | Stopping the task prevents another egg from being laid. | `AiTaskCoverageTests.RegisteredTask_IsolatedTaskProducesItsDeclaredOutcomeAndStops` |
| `seekbobber` | `Vintagestory.GameContent.AiTaskSeekBobber` | `game:fish-freshwater-crappie-black-adult` | `game:fish-freshwater-crappie-black-adult` | `seekbobber` | `approach-bobber` | A baited bobber is in range while the fish is swimming. | The fish moves closer to the baited bobber. | The task stays inactive during the 500 ms observation after stopping. | `AiTaskCoverageTests.RegisteredTask_IsolatedTaskProducesItsDeclaredOutcomeAndStops` |
| `seekentity` | `Vintagestory.GameContent.AiTaskSeekEntity` | `game:trader-female-agriculture-cold` | `game:trader-female-agriculture-cold` | `seekentity` | `approach-target` | A matching chicken rooster is visible inside the configured search range. | The entity moves closer to the matching creature. | The task stays inactive during the 500 ms observation after stopping. | `AiTaskCoverageTests.RegisteredTask_IsolatedTaskProducesItsDeclaredOutcomeAndStops` |
| `seekentity-r` | `Vintagestory.GameContent.AiTaskSeekEntityR` | `game:trader-female-agriculture-cold` | `game:trader-female-agriculture-cold` | `seekentity` | `approach-target` | A matching chicken rooster is visible inside the configured search range. | The entity moves closer to the matching creature. | The task stays inactive during the 500 ms observation after stopping. | `AiTaskCoverageTests.RegisteredTask_IsolatedTaskProducesItsDeclaredOutcomeAndStops` |
| `seekfoodandeat` | `Vintagestory.GameContent.AiTaskSeekFoodAndEat` | `game:chicken-baby` | `game:chicken-baby` | `seekfoodandeat` | `eat-loose-food` | A suitable spelt grain item is spawned within search range of the chick. | The task consumes the grain and raises the chick hunger saturation. | Stopping the task prevents further food or hunger changes. | `AiTaskCoverageTests.RegisteredTask_IsolatedTaskProducesItsDeclaredOutcomeAndStops` |
| `seekfoodandeat-r` | `Vintagestory.GameContent.AiTaskSeekFoodAndEatR` | `game:chicken-baby` | `game:chicken-baby` | `seekfoodandeat` | `eat-loose-food` | A suitable spelt grain item is spawned within search range of the chick. | The task consumes the grain and raises the chick hunger saturation. | Stopping the task prevents further food or hunger changes. | `AiTaskCoverageTests.RegisteredTask_IsolatedTaskProducesItsDeclaredOutcomeAndStops` |
| `seektargetingentity` | `Vintagestory.GameContent.AiTaskSeekTargetingEntity` | `game:locust-bronze-hacked` | `game:locust-bronze-hacked` | `seektargetingentity` | `approach-rival` | A guarded locust and an eligible rival entity are within pursuit range. | The task moves closer to its rival target. | The task stays inactive during the 500 ms observation after stopping. | `AiTaskCoverageTests.RegisteredTask_IsolatedTaskProducesItsDeclaredOutcomeAndStops` |
| `shootatentity-r` | `Vintagestory.GameContent.AiTaskShootAtEntityR` | `game:eidolon-immobilized` | `game:trader-female-agriculture-cold` | `throwatentity-adapted` | `spawn-projectile` | A survival player satisfies the task range and target predicates. | The task spawns its configured projectile entity. | Stopping the task prevents another projectile spawn. | `AiTaskCoverageTests.RegisteredTask_IsolatedTaskProducesItsDeclaredOutcomeAndStops` |
| `stayclosetoentity` | `Vintagestory.GameContent.AiTaskStayCloseToEntity` | `game:bellmini-normal` | `game:bellmini-normal` | `stayclosetoentity` | `stay-close` | The selected player target is loaded and farther away than the configured follow distance. | The entity moves closer to its player or guarded target. | The task stays inactive during the 500 ms observation after stopping. | `AiTaskCoverageTests.RegisteredTask_IsolatedTaskProducesItsDeclaredOutcomeAndStops` |
| `stayclosetoentity-r` | `Vintagestory.GameContent.AiTaskStayCloseToEntityR` | `game:bellmini-normal` | `game:bellmini-normal` | `stayclosetoentity` | `stay-close` | The selected player target is loaded and farther away than the configured follow distance. | The entity moves closer to its player or guarded target. | The task stays inactive during the 500 ms observation after stopping. | `AiTaskCoverageTests.RegisteredTask_IsolatedTaskProducesItsDeclaredOutcomeAndStops` |
| `stayclosetoguardedentity` | `Vintagestory.GameContent.AiTaskStayCloseToGuardedEntity` | `game:locust-bronze-hacked` | `game:locust-bronze-hacked` | `stayclosetoguardedentity` | `stay-close` | The selected player target is loaded and farther away than the configured follow distance. | The entity moves closer to its player or guarded target. | The task stays inactive during the 500 ms observation after stopping. | `AiTaskCoverageTests.RegisteredTask_IsolatedTaskProducesItsDeclaredOutcomeAndStops` |
| `stayinrange` | `Vintagestory.GameContent.AiTaskStayInRange` | `game:bowtorn-surface` | `game:bowtorn-surface` | `stayinrange` | `maintain-range` | The player starts inside the task minimum range, below its configured target range. | The entity increases its distance toward the configured range. | The task stays inactive during the 500 ms observation after stopping. | `AiTaskCoverageTests.RegisteredTask_IsolatedTaskProducesItsDeclaredOutcomeAndStops` |
| `stayinrange-r` | `Vintagestory.GameContent.AiTaskStayInRangeR` | `game:bowtorn-surface` | `game:bowtorn-surface` | `stayinrange` | `maintain-range` | The player starts inside the task minimum range, below its configured target range. | The entity increases its distance toward the configured range. | The task stays inactive during the 500 ms observation after stopping. | `AiTaskCoverageTests.RegisteredTask_IsolatedTaskProducesItsDeclaredOutcomeAndStops` |
| `throwatentity` | `Vintagestory.GameContent.AiTaskThrowAtEntity` | `game:eidolon-immobilized` | `game:trader-female-agriculture-cold` | `throwatentity` | `spawn-projectile` | A survival player satisfies the task range and target predicates. | The task spawns its configured projectile entity. | Stopping the task prevents another projectile spawn. | `AiTaskCoverageTests.RegisteredTask_IsolatedTaskProducesItsDeclaredOutcomeAndStops` |
| `turretmode` | `Vintagestory.GameContent.AiTaskTurretMode` | `game:bowtorn-surface` | `game:bowtorn-surface` | `turretmode` | `spawn-projectile` | A survival player satisfies the task range and target predicates. | The task spawns its configured projectile entity. | Stopping the task prevents another projectile spawn. | `AiTaskCoverageTests.RegisteredTask_IsolatedTaskProducesItsDeclaredOutcomeAndStops` |
| `turretmode-r` | `Vintagestory.GameContent.AiTaskTurretModeR` | `game:bowtorn-surface` | `game:bowtorn-surface` | `turretmode` | `spawn-projectile` | A survival player satisfies the task range and target predicates. | The task spawns its configured projectile entity. | Stopping the task prevents another projectile spawn. | `AiTaskCoverageTests.RegisteredTask_IsolatedTaskProducesItsDeclaredOutcomeAndStops` |
| `useinventory` | `Vintagestory.GameContent.AiTaskUseInventory` | `game:raccoon-common-adult-male` | `game:raccoon-common-adult-male` | `useinventory` | `held-food-consumption` | A raccoon starts with three accepted food items in its left-hand inventory slot. | The task consumes held or inventory food and raises hunger saturation. | Stopping the task leaves the remaining food and hunger unchanged. | `AiTaskCoverageTests.RegisteredTask_IsolatedTaskProducesItsDeclaredOutcomeAndStops` |
| `wander` | `Vintagestory.GameContent.AiTaskWander` | `game:trader-female-agriculture-cold` | `game:trader-female-agriculture-cold` | `wander` | `wander` | The isolated trader has no target and a nonzero wander range. | The entity moves from its starting position along its wander route. | The task stays inactive during the 500 ms observation after stopping. | `AiTaskCoverageTests.RegisteredTask_IsolatedTaskProducesItsDeclaredOutcomeAndStops` |
| `wander-r` | `Vintagestory.GameContent.AiTaskWanderR` | `game:trader-female-agriculture-cold` | `game:trader-female-agriculture-cold` | `wander` | `wander` | The isolated trader has no target and a nonzero wander range. | The entity moves from its starting position along its wander route. | The task stays inactive during the 500 ms observation after stopping. | `AiTaskCoverageTests.RegisteredTask_IsolatedTaskProducesItsDeclaredOutcomeAndStops` |
