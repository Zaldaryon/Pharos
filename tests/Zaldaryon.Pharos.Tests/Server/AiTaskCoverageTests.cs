using System.Reflection;
using System.Runtime.CompilerServices;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;
using Xunit;
using Zaldaryon.Pharos.Events;
using Zaldaryon.Pharos.Server;
using Zaldaryon.Pharos.Tests.Support;
using Zaldaryon.Pharos.XUnit;

namespace Zaldaryon.Pharos.Tests.Server;

[Collection("Sequential")]
[Seeded(321)]
[ServerWorld(seed: 321, playStyle: "creativebuilding", worldType: "superflat")]
[WorldConfig("creatureHostility", "aggressive")]
public sealed class AiTaskCoverageTests : ServerScenarioBase
{
    private const string ManifestFile = "entity-surface-manifest.json";

    public static IEnumerable<object[]> RegisteredTaskFixtures()
    {
        string path = Path.Combine(AppContext.BaseDirectory, "Fixtures", ManifestFile);
        JObject manifest = JObject.Parse(File.ReadAllText(path));
        foreach (JObject task in manifest["aiTasks"]!.Cast<JObject>())
        {
            yield return
            [
                task.Value<string>("code")!,
                task.Value<string>("type")!,
                task.Value<string>("testEntityCode") ?? task.Value<string>("entityCode")!,
                task["config"]!.ToString(Formatting.None),
                task.Value<string>("proofKind")!
            ];
        }
    }

    [ServerTheory]
    [MemberData(nameof(RegisteredTaskFixtures))]
    public async Task RegisteredTask_IsolatedTaskProducesItsDeclaredOutcomeAndStops(
        string taskCode,
        string expectedType,
        string entityCode,
        string taskConfigJson,
        string proofKind)
    {
        Assert.Equal(ProofKindFor(taskCode), proofKind);
        ServerTestPlayer player = await CreateTestPlayerAsync(PlayerNames.Next());
        Entity owner = player.Entity!;
        string ownerUid = player.Player!.PlayerUID;
        float startDistance = StartDistance(taskCode);
        Vec3d spawnPosition = owner.Pos.XYZ.AddCopy(startDistance, 0, 0);
        JObject config = PrepareTaskConfiguration(taskCode, taskConfigJson);
        if (taskCode == "gotoentity") config["targetEntityId"] = owner.EntityId;
        Entity? taskTarget = owner;
        Entity? encounterTarget = null;
        EntityItem? food = null;
        Entity? bobber = null;
        TestAnimalNest? nest = null;
        POIRegistry? poiRegistry = null;

        if (UsesCreatureTarget(taskCode))
        {
            taskTarget = await Server.Entities.SpawnAsync("game:chicken-rooster", spawnPosition.AddCopy(-4, 0, 0));
        }

        SetTargetGameMode(player);
        if (taskCode is "jealousmeleeattack" or "jealousseekentity")
        {
            encounterTarget = await SpawnGuardedCompanionAsync(owner, owner.Pos.XYZ.AddCopy(3, 0, 0));
            taskTarget = encounterTarget;
        }
        if (taskCode is "meleeattacktargetingentity" or "seektargetingentity")
        {
            encounterTarget = await SpawnTargetingCompanionAsync(owner, owner.Pos.XYZ.AddCopy(3, 0, 0));
            taskTarget = encounterTarget;
            Assert.Contains("seekentity", Server.Entities.ActiveTasks(encounterTarget));
            Assert.Same(owner, TaskTarget(entityTask(encounterTarget)));
        }
        if (taskCode is "seekfoodandeat" or "seekfoodandeat-r")
        {
            food = SpawnFoodFor(spawnPosition, taskCode);
            taskTarget = food;
        }
        if (taskCode == "seekbobber")
        {
            bobber = await SpawnBaitedBobberAsync(spawnPosition.AddCopy(-4, 0, 0), owner);
            taskTarget = bobber;
        }
        // EntityPartitioning does not include freshly spawned players and fixture entities until
        // the world has advanced. Let the server index every target before constructing the actor.
        Server.Ticks(2);

        EnsureTaskRegistrationOwnerLoaded(taskCode);
        Entity entity = await Server.Entities.SpawnWithOnlyTaskAsync(
            entityCode,
            JsonObject.FromJson(config.ToString(Formatting.None)),
            spawnPosition,
            created => ConfigureEntityBeforeSpawn(created, taskCode, ownerUid, owner.EntityId));

        if (taskCode == "cometoowner")
        {
            SetField(entityTask(entity), "lastExecutedMs", Server.RunOnGameThread(() => Api.World.ElapsedMilliseconds - 1_000L));
        }

        if (taskCode == "followleadholder" || taskCode == "followleadholder-r")
            CreateLeadLink(entity, owner);

        if (taskCode is "seekfoodandeat" or "seekfoodandeat-r")
        {
            SetField(entityTask(entity), "lastPOISearchTotalMs", -100_000L);
        }

        if (taskCode == "fishmovefast")
        {
            FillLiquidAround(entity);
            Server.Entities.InLiquid(entity, feetInLiquid: true, swimming: true);
            SetField(entityTask(entity), "wanderRangeHorizontal", NatFloat.createUniform(1, 0));
            SetField(entityTask(entity), "wanderRangeVertical", NatFloat.createUniform(1, 0));
        }
        else if (taskCode == "fishoutofwater")
        {
            FillLiquidRing(entity);
        }

        if (taskCode is "eathelditem-r" or "useinventory")
            SetHeldFood(entity, taskCode);

        if (taskCode == "seekbobber")
        {
            Server.Entities.InLiquid(entity, feetInLiquid: true, swimming: true);
        }

        if (taskCode is "seekblockandlay" or "seekblockandlay-r")
        {
            SetField(entityTask(entity), "lastPOISearchTotalMs", -100_000L);
            poiRegistry = Api.ModLoader.GetModSystem<POIRegistry>(true);
            nest = new TestAnimalNest(spawnPosition.AddCopy(0.75, 0, 0));
            Server.RunOnGameThread(() => poiRegistry.AddPOI(nest));
            await Server.Entities.SpawnAsync("game:chicken-rooster", spawnPosition.AddCopy(2, 0, 0));
        }

        if (taskCode is "stayclosetoguardedentity" or "jealousmeleeattack" or "jealousseekentity" or "meleeattacktargetingentity" or "seektargetingentity")
            Server.RunOnGameThread(() => SetField(entityTask(entity), "guardedEntity", owner));

        if (taskCode is "meleeattack" or "eidolonmeleeattack")
            SetField(entityTask(entity), "lastCheckOrAttackMs", Server.RunOnGameThread(() => Api.World.ElapsedMilliseconds - 4_000L));

        if (taskCode == "stayclosetoguardedentity")
        {
            Assert.Same(owner, FindField(entityTask(entity).GetType(), "guardedEntity")?.GetValue(entityTask(entity)));
            Assert.False(entity.WatchedAttributes.GetBool("commandSit", false));
        }
        if (taskCode == "seekbobber")
        {
            Assert.NotNull(bobber);
            IAiTask bobberTask = entityTask(entity);
            MethodInfo canSense = FindMethod(bobberTask.GetType(), "CanSense")
                ?? throw new InvalidOperationException("The bobber task has no CanSense(Entity, double) method.");
            Assert.True((bool)(canSense.Invoke(bobberTask, [bobber, 20d]) ?? false),
                $"The '{bobber.GetType().FullName}' with bait is not accepted by the fish.");
            EntityPartitioning partitioning = Api.ModLoader.GetModSystem<EntityPartitioning>(true);
            Assert.Same(bobber, partitioning.GetNearestEntity(entity.Pos.XYZ, 20,
                candidate => candidate.EntityId == bobber.EntityId, EnumEntitySearchType.Inanimate));
        }

        EntityBehaviorTaskAI taskAi = Assert.IsType<EntityBehaviorTaskAI>(entity.GetBehavior("taskai"));
        IAiTask task = Assert.Single(Server.RunOnGameThread(() => taskAi.TaskManager.AllTasks.ToArray()));
        Assert.Equal(expectedType, task.GetType().FullName);
        Assert.Equal(taskCode, AiTaskRegistry.TaskCodes[task.GetType()]);
        Assert.Empty(Server.Entities.ActiveTasks(entity));
        if (taskCode == "fishoutofwater")
        {
            Server.RunOnGameThread(() => ((AiTaskBase)task).Priority = -1);
            Server.Ticks(2);
            Server.RunOnGameThread(() => ((AiTaskBase)task).Priority = 100);
        }
        Server.RunOnGameThread(() => PrepareRuntimeTrigger(task, taskCode));

        if (taskCode is "getoutofwater" or "getoutofwater-r")
        {
            FillLiquidAround(entity);
            Server.Entities.InLiquid(entity, feetInLiquid: true, swimming: true);
        }
        if (taskCode == "fishoutofwater")
        {
            Server.Entities.InLiquid(entity, feetInLiquid: false, swimming: false);
            SetField(task, "wanderRangeHorizontal", NatFloat.createUniform(1, 0));
            SetField(task, "wanderRangeVertical", NatFloat.createUniform(1, 0));
        }

        using VirtualClock clock = Server.UseVirtualClock(tickMs: 50);
        using ServerEventLog events = Server.Events.Record(ServerEvents.EntitySpawned);
        float targetHealthBefore = taskTarget is null ? 0 : Health(taskTarget);
        int heldCountBefore = HeldStackSize(entity);
        float hungerBefore = Hunger(entity);
        Vec3d startPosition = entity.Pos.XYZ;
        float startTargetDistance = taskTarget is null ? 0 : Distance(entity.Pos.XYZ, taskTarget.Pos.XYZ);
        float startYaw = entity.Pos.Yaw;

        if (taskCode == "followleadholder-r")
        {
            Server.RunOnGameThread(() =>
            {
                Server.Entities.StartTask(entity, taskCode);
                try
                {
                    Assert.Contains(taskCode, Server.Entities.ActiveTasks(entity));
                    Assert.Same(owner, TaskTarget(task));
                    object pathTraverser = FindField(task.GetType(), "pathTraverser")?.GetValue(task)
                        ?? throw new InvalidOperationException("followleadholder-r did not initialize its path traverser.");
                    bool pathActive = (bool)(pathTraverser.GetType().GetField("Active", BindingFlags.Instance | BindingFlags.Public)?.GetValue(pathTraverser)
                        ?? throw new InvalidOperationException("The followleadholder-r path traverser has no Active field."));
                    Vec3d pathTarget = (Vec3d)(pathTraverser.GetType().GetProperty("CurrentTarget", BindingFlags.Instance | BindingFlags.Public)?.GetValue(pathTraverser)
                        ?? throw new InvalidOperationException("The followleadholder-r path traverser has no current target."));
                    Assert.True(pathActive, "followleadholder-r did not start a path toward its holder.");
                    Assert.True(Distance(pathTarget, owner.Pos.XYZ) < 0.01f,
                        $"followleadholder-r path target {pathTarget} does not match holder {owner.Pos.XYZ}.");
                }
                finally
                {
                    PreventTaskReschedule(task);
                    if (Server.Entities.ActiveTasks(entity).Contains(taskCode, StringComparer.Ordinal))
                        Server.Entities.StopTask(entity, taskCode);
                }
            });
            Assert.DoesNotContain(taskCode, Server.Entities.ActiveTasks(entity));
            await AssertOutcomeStopsAsync(taskCode, proofKind, entity, taskTarget, food, nest, events, clock);
            return;
        }

        try
        {
            if (taskCode == "seekbobber")
            {
                Server.RunOnGameThread(() =>
                {
                    FieldInfo randomField = GetTaskRandomField(typeof(AiTaskBase), "randTL");
                    object? previousRandom = randomField.GetValue(null);
                    try
                    {
                        // AiTaskSeekEntity has a 50% readiness gate. Scope a known-success sample
                        // to the explicit start so unrelated game-thread ticks cannot consume it.
                        randomField.SetValue(null, new AlwaysReadyRandom());
                        Server.Entities.StartTask(entity, taskCode);
                    }
                    finally
                    {
                        randomField.SetValue(null, previousRandom);
                    }
                });
            }
            else
            {
                Server.Entities.StartTask(entity, taskCode);
            }
        }
        catch (InvalidOperationException exception)
        {
            string retry = Server.RunOnGameThread(() =>
            {
                bool ready = task.ShouldExecute();
                return $"Retry ShouldExecute={ready}; target={DescribeEntity(TaskTarget(task))}; guarded={DescribeEntity(FindField(task.GetType(), "guardedEntity")?.GetValue(task) as Entity)}; ownedBy={entity.WatchedAttributes.GetTreeAttribute("ownedby")?.GetString("uid")}; elapsed={Api.World.ElapsedMilliseconds}.";
            });
            throw new InvalidOperationException($"{exception.Message} {TaskReadinessContext(task, entity)} {retry}", exception);
        }
        Assert.Contains(taskCode, Server.Entities.ActiveTasks(entity));
        await DriveAndAssertOutcomeAsync(taskCode, proofKind, entity, taskTarget, encounterTarget, food, nest, events, clock,
            startPosition, startTargetDistance, startYaw, targetHealthBefore, heldCountBefore, hungerBefore);

        Server.RunOnGameThread(() =>
        {
            if (Server.Entities.ActiveTasks(entity).Contains(taskCode, StringComparer.Ordinal))
                Server.Entities.StopTask(entity, taskCode);
            // The task manager immediately reevaluates eligible tasks after a stop. Keep this isolated
            // task from being scheduled again while the stop effects are observed.
            PreventTaskReschedule(task);
        });
        Assert.DoesNotContain(taskCode, Server.Entities.ActiveTasks(entity));

        await AssertOutcomeStopsAsync(taskCode, proofKind, entity, taskTarget, food, nest, events, clock);
        if (nest is not null && poiRegistry is not null)
            Server.RunOnGameThread(() => poiRegistry.RemovePOI(nest));
    }

    private JObject PrepareTaskConfiguration(string code, string json)
    {
        JObject config = JObject.Parse(json);
        config["priority"] = 100;
        config["priorityForCancel"] = 101;
        config["executionChance"] = 1.0;
        config["enabled"] = true;
        config["initialMinCoolDown"] = 0;
        config["initialMaxCoolDown"] = 0;
        config["minCooldownMs"] = 0;
        config["maxCooldownMs"] = 0;
        config["minCooldownHours"] = 0;
        config["maxCooldownHours"] = 0;
        config.Remove("whenNotInEmotionState");

        config.Remove("whenInEmotionState");
        if (code == "followleadholder-r") config["priority"] = -1;

        if (IsTargetSearchTask(code))
        {
            config["entityCodes"] = IsTaskingCompanion(code) ? new JArray("locust-*")
                : UsesCreatureTarget(code) ? new JArray("chicken-rooster") : new JArray("player");
            config["searchingRange"] = 40;
            config["seekingRange"] = 40;
            config["searchRange"] = 40;
            config["targetSearchCooldownMs"] = 0;
            config["searchWaitMs"] = 0;
            config["maxFollowTime"] = 120;
            config["maxFollowTimeSec"] = 120;
        }

        switch (code)
        {
            case "bellalarm":
            case "bellalarm-r":
                config["onNearbyEntityCodes"] = new JArray("player");
                config["entitiesToSpawn"] = new JArray("game:drifter-deep");
                config["spawnMaxQuantity"] = 1;
                config["spawnIntervalMinMs"] = 50;
                config["spawnIntervalMaxMs"] = 51;
                config["spawnRange"] = 4;
                break;
            case "eidolonmeleeattack":
                config["entityCodes"] = new JArray("player");
                config["damage"] = 1;
                config["damagePlayerAtMs"] = 200;
                config["attackDurationMs"] = 3000;
                config["minDist"] = 2;
                config["minVerDist"] = 2;
                config["attackAngleRangeDeg"] = 360;
                break;
            case "meleeattack":
            case "meleeattack-r":
            case "meleeattacktargetingentity":
            case "jealousmeleeattack":
                config["damage"] = 1;
                config["damagePlayerAtMs"] = 500;
                config["attackDurationMs"] = 3000;
                config["minDist"] = 2;
                config["minVerDist"] = 2;
                config["attackAngleRangeDeg"] = 360;
                break;
            case "eidolonslam":
                config["entityCodes"] = new JArray("player");
                config["projectileCode"] = "thrownboulder-granite";
                config["projectileDamage"] = 1;
                config["spawnRange"] = 1;
                config["spawnHeight"] = 2;
                config["spawnAmount"] = 1;
                config["durationMs"] = 600;
                config["releaseAtMs"] = 200;
                config["maxDist"] = 12;
                break;
            case "cometoowner":
            case "cometoowner-r":
                config["searchRange"] = 40;
                config["seekingRange"] = 40;
                config["minSeekSeconds"] = 0;
                config["entityCode"] = "player";
                break;
            case "followleadholder-r":
                config["seekingRange"] = 40;
                config["maxDistanceToTarget"] = 5;
                break;
            case "fishmovefast":
                config["wanderRangeMin"] = 3;
                config["wanderRangeMax"] = 6;
                config["whenSwimming"] = true;
                break;
            case "fishoutofwater":
                config["movespeed"] = 0.1;
                break;
            case "eathelditem-r":
                config["durationSec"] = 0.1;
                config["chanceToUseFoodWithoutEating"] = 1.0;
                break;
            case "useinventory":
                config["useTime"] = 0.1;
                break;
            case "seekfoodandeat":
                config["eatTime"] = 0.1;
                config["eatLooseItems"] = true;
                break;
            case "seekfoodandeat-r":
                config["eatTimeSec"] = 0.1;
                config["poiSearchCooldown"] = 0;
                config["eatLooseItems"] = true;
                config["chanceToSeekFoodWithoutEating"] = 1.0;
                break;
            case "seekblockandlay":
            case "seekblockandlay-r":
                config["layTime"] = 0.1;
                config["sitDays"] = 1;
                config["mincooldownHours"] = 0;
                config["maxcooldownHours"] = 0;
                break;
            case "stayclosetoentity":
            case "stayclosetoentity-r":
                config["entityCode"] = "player";
                config["maxDistance"] = 2;
                config["maxDistanceToTarget"] = 2;
                config["searchRange"] = 40;
                config["seekingRange"] = 40;
                break;
            case "stayclosetoguardedentity":
                config["entityCode"] = "player";
                config["maxDistance"] = 2;
                break;
            case "stayinrange":
                config["targetRange"] = 5;
                config["targetRangeTolerance"] = 1;
                config["searchRange"] = 40;
                break;
            case "stayinrange-r":
                config["targetRangeMin"] = 5;
                config["targetRangeMax"] = 7;
                config["searchRange"] = 40;
                config["seekingRange"] = 40;
                break;
            case "wander":
            case "wander-r":
                config["maxDistanceToSpawn"] = code == "wander-r" ? 0 : 100;
                config["wanderRangeMin"] = 3;
                config["wanderRangeMax"] = 6;
                if (code == "wander-r") config["stayCloseToSpawn"] = false;
                break;
            case "turretmode":
            case "turretmode-r":
                config["sensingRange"] = 35;
                config["seekingRange"] = 35;
                config["firingRangeMin"] = 5;
                config["firingRangeMax"] = 30;
                config["abortRange"] = 4;
                break;
            case "throwatentity":
            case "shootatentity-r":
                config["entityCodes"] = new JArray("player");
                config["seekingRange"] = 30;
                config["targetSearchCooldownMs"] = 0;
                config["throwAtMs"] = 200;
                config["releaseAtMs"] = 200;
                config["durationMs"] = 1000;
                config["maxTurnAngleDeg"] = 180;
                config["maxOffAngleThrowDeg"] = 180;
                break;
            case "seekbobber":
                config["whenSwimming"] = true;
                config["entityCodes"] = new JArray("bobber-*");
                config["seekingRange"] = 20;
                break;
            case "getoutofwater":
            case "getoutofwater-r":
                config["whenSwimming"] = true;
                config["executionChance"] = 1;
                break;
            case "lookatentity":
            case "lookatentity-r":
                config["entityCodes"] = new JArray("chicken-rooster");
                config["seekingRange"] = 30;
                config["maxTurnAngleDeg"] = 180;
                break;
        }

        if (code.StartsWith("fleeentity", StringComparison.Ordinal))
            config["entityCodes"] = new JArray("chicken-rooster");
        if (code.StartsWith("jealous", StringComparison.Ordinal))
            config["entityCodes"] = new JArray("locust-*");
        if (code is "meleeattacktargetingentity" or "seektargetingentity")
            config["entityCodes"] = new JArray("*");
        if (code == "gotoentity") config["targetEntityId"] = 0;
        return config;
    }

    private void PrepareRuntimeTrigger(IAiTask task, string code)
    {
        if (task is AiTaskBase baseTask)
        {
            baseTask.WhenInEmotionStates = null;
            baseTask.ExecutionChance = 1;
            if (code != "seekbobber") ResetTaskRandom(typeof(AiTaskBase), "randTL");
        }

        object? rConfig = FindField(task.GetType(), "baseConfig")?.GetValue(task);
        if (rConfig is not null)
            SetPropertyOrFieldIfPresent(rConfig, "WhenInEmotionState", Array.Empty<string>());
        if (rConfig is not null)
            SetPropertyOrFieldIfPresent(rConfig, "ExecutionChance", 1f);
        if (rConfig is not null)
            ResetTaskRandom(typeof(AiTaskBaseR), "randThreadStatic");
        SetPropertyOrFieldIfPresent(task, "TargetOnlyInteractableEntities", false);
        if (rConfig is not null)
            SetPropertyOrFieldIfPresent(rConfig, "TargetOnlyInteractableEntities", false);

        SetFieldIfPresent(task, "cooldownUntilMs", -100_000L);
        SetFieldIfPresent(task, "cooldownUntilTotalHours", -100_000d);
        SetFieldIfPresent(task, "searchWaitMs", 0);
        SetFieldIfPresent(task, "lastSearchTotalMs", -100_000L);
        SetFieldIfPresent(task, "lastPOISearchTotalMs", -100_000L);
        SetFieldIfPresent(task, "lastTargetSearchMs", -100_000L);
        if (code is "idle-r") SetFieldIfPresent(task, "StopWhenTargetDetected", false);
    }

    private async Task DriveAndAssertOutcomeAsync(
        string code,
        string proofKind,
        Entity entity,
        Entity? target,
        Entity? encounterTarget,
        EntityItem? food,
        TestAnimalNest? nest,
        ServerEventLog events,
        VirtualClock clock,
        Vec3d startPosition,
        float startTargetDistance,
        float startYaw,
        float targetHealthBefore,
        int heldCountBefore,
        float hungerBefore)
    {
        switch (proofKind)
        {
            case "turn-once":
                Assert.True(await UntilAsync(clock, () => Math.Abs(AngleDistance(startYaw, entity.Pos.Yaw)) > 0.01f, 10),
                    $"{code}: expected the configured task outcome for proof '{proofKind}'.");
                return;

            case "face-target":
                Assert.NotNull(target);
                float initialFacingError = Server.RunOnGameThread(() => FacingError(startPosition, startYaw, target.Pos.XYZ));
                Assert.True(await UntilAsync(clock, () => Server.RunOnGameThread(() =>
                        FacingError(entity.Pos.XYZ, entity.Pos.Yaw, target.Pos.XYZ) < initialFacingError - 0.01f), 80),
                    $"{code}: expected the configured task outcome for proof '{proofKind}'.");
                return;

            case "idle-animation":
                Assert.Equal(0f, Server.RunOnGameThread(() => entity.IdleSoundChanceModifier));
                Assert.True(Server.RunOnGameThread(() => IsAnimationActive(entity, "laugh")), $"{code}: expected the configured task outcome for proof '{proofKind}'.");
                return;

            case "held-food-consumption":
                Assert.True(await UntilAsync(clock, () => HeldStackSize(entity) < heldCountBefore, 100),
                    $"{code}: expected the configured task outcome for proof '{proofKind}'.");
                Assert.True(Server.RunOnGameThread(() => Hunger(entity) > hungerBefore),
                    $"{code} consumed food without increasing hunger saturation.");
                return;

            case "eat-loose-food":
                Assert.NotNull(food);
                Assert.True(await UntilAsync(clock, () => !food.Alive || (food.Itemstack?.StackSize ?? 0) < 4, 220),
                    $"{code} did not consume the nearby suitable grain item.");
                Assert.True(Server.RunOnGameThread(() => Hunger(entity) > hungerBefore),
                    $"{code} consumed food without increasing hunger saturation.");
                return;

            case "lay-egg":
                Assert.NotNull(nest);
                Assert.True(await UntilAsync(clock, () => nest.Egg is not null, 120),
                    $"{code}: expected the configured task outcome for proof '{proofKind}'.");
                Assert.Equal("game:egg-chicken-raw", Server.RunOnGameThread(() => nest.Egg!.Collectible.Code.ToString()));
                return;

            case "damage-player":
                Assert.NotNull(target);
                Assert.True(await UntilAsync(clock, () => Health(target) < targetHealthBefore, 120),
                    $"{code}: expected the configured task outcome for proof '{proofKind}'.");
                return;

            case "damage-rival":
                Assert.NotNull(encounterTarget);
                Assert.True(await UntilAsync(clock, () => Health(encounterTarget) < targetHealthBefore, 150),
                    $"{code}: expected the configured task outcome for proof '{proofKind}'; selected target={DescribeEntity(TaskTarget(entityTask(entity)))}, expected rival={DescribeEntity(encounterTarget)}, guarded target={DescribeEntity(target)}, rival health={Health(encounterTarget):F2}/{targetHealthBefore:F2}.");
                return;

            case "spawn-projectile":
                Assert.True(await UntilAsync(clock, () => events.EntitySpawned.Any(IsCombatProjectile), 300),
                    $"{code}: expected the configured task outcome for proof '{proofKind}'.");
                return;

            case "bell-spawn":
                Assert.True(await UntilAsync(clock, () => events.EntitySpawned.Any(IsBellSpawn), 300),
                    $"{code}: expected the configured task outcome for proof '{proofKind}'.");
                return;

            case "owner-approach":
            case "flee-target":
            case "follow-lead":
            case "target-approach":
            case "approach-rival":
            case "approach-bobber":
            case "approach-target":
            case "stay-close":
            case "maintain-range":
            case "wander":
                Assert.NotNull(target ?? encounterTarget);
                Entity movementTarget = encounterTarget ?? target!;
                bool moved = await UntilAsync(clock, () => MovementOutcome(code, entity, movementTarget, startPosition, startTargetDistance), 220);
                Assert.True(moved, $"{code}: expected the configured task outcome for proof '{proofKind}'; entity moved from {startPosition} to {Server.RunOnGameThread(() => entity.Pos.XYZ)}.");
                return;

            case "leave-liquid":
                Vec3d escapeTarget = Server.RunOnGameThread(() => SelectedMovementDestination(code, entityTask(entity)));
                AssertDestinationLiquidState(code, escapeTarget);
                bool escaped = await UntilAsync(clock, () => MovesCloserTo(entity.Pos.XYZ, startPosition, escapeTarget), 220);
                Assert.True(escaped, $"{code} moved from {startPosition} without getting closer to its dry destination {escapeTarget}.");
                return;

            case "liquid-waypoint":
                Vec3d waypoint = Server.RunOnGameThread(() => SelectedMovementDestination(code, entityTask(entity)));
                AssertDestinationLiquidState(code, waypoint);
                bool approachedWaypoint = await UntilAsync(clock, () => MovesCloserTo(entity.Pos.XYZ, startPosition, waypoint), 220);
                Assert.True(approachedWaypoint, $"{code} moved from {startPosition} without getting closer to its liquid waypoint {waypoint}.");
                return;

            default:
                throw new InvalidOperationException($"AI task '{code}' has no executable proof for '{proofKind}'.");
        }
    }

    private async Task AssertOutcomeStopsAsync(
        string code,
        string proofKind,
        Entity entity,
        Entity? target,
        EntityItem? food,
        TestAnimalNest? nest,
        ServerEventLog events,
        VirtualClock clock)
    {
        var stopState = Server.RunOnGameThread(() => (
            Yaw: entity.Pos.Yaw,
            Health: target is null ? 0 : Health(target),
            HeldCount: HeldStackSize(entity),
            Hunger: Hunger(entity),
            FoodCount: food?.Itemstack?.StackSize ?? 0,
            Egg: nest?.Egg));
        int eventsAtStop = proofKind is "spawn-projectile" or "bell-spawn" ? EventCount(proofKind, events) : 0;

        clock.Advance(TimeSpan.FromMilliseconds(500));
        Assert.DoesNotContain(code, Server.Entities.ActiveTasks(entity));
        switch (proofKind)
        {
            case "turn-once":
            case "face-target":
                Assert.True(Math.Abs(AngleDistance(stopState.Yaw, Server.RunOnGameThread(() => entity.Pos.Yaw))) < 0.1f, $"{code}: entity yaw changed after the task stopped.");
                break;
            case "idle-animation":
                Assert.False(Server.RunOnGameThread(() => IsAnimationActive(entity, "laugh")), $"{code}: laugh animation remained active after the task stopped.");
                break;
            case "held-food-consumption":
                Assert.Equal(stopState.HeldCount, Server.RunOnGameThread(() => HeldStackSize(entity)));
                Assert.Equal(stopState.Hunger, Server.RunOnGameThread(() => Hunger(entity)));
                break;
            case "eat-loose-food":
                Assert.Equal(stopState.Hunger, Server.RunOnGameThread(() => Hunger(entity)));
                if (food is { Alive: true })
                    Assert.Equal(stopState.FoodCount, Server.RunOnGameThread(() => food.Itemstack?.StackSize ?? 0));
                break;
            case "lay-egg":
                Assert.Same(stopState.Egg, Server.RunOnGameThread(() => nest?.Egg));
                break;
            case "damage-player":
            case "damage-rival":
                Assert.NotNull(target);
                float rivalHealthAfterStop = Server.RunOnGameThread(() => Health(target));
                Assert.True(rivalHealthAfterStop >= stopState.Health,
                    $"{code}: rival health fell from {stopState.Health:F2} to {rivalHealthAfterStop:F2} after the task stopped.");
                break;
            case "spawn-projectile":
            case "bell-spawn":
                Assert.Equal(eventsAtStop, EventCount(proofKind, events));
                break;
            case "owner-approach":
            case "flee-target":
            case "follow-lead":
            case "leave-liquid":
            case "target-approach":
            case "approach-rival":
            case "approach-bobber":
            case "approach-target":
            case "stay-close":
            case "maintain-range":
            case "wander":
            case "liquid-waypoint":
                // A completed path may continue moving the entity briefly after the task is removed.
                // The active-task assertion above proves the task stayed stopped through this window.
                break;
            default:
                throw new InvalidOperationException($"AI task '{code}' has no stop proof for '{proofKind}'.");
        }
    }

    private static int EventCount(string proofKind, ServerEventLog events) => proofKind switch
    {
        "spawn-projectile" => events.EntitySpawned.Count(IsCombatProjectile),
        "bell-spawn" => events.EntitySpawned.Count(IsBellSpawn),
        _ => throw new InvalidOperationException($"AI proof '{proofKind}' does not record entity spawns.")
    };

    private async Task<Entity> SpawnGuardedCompanionAsync(Entity owner, Vec3d position)
    {
        JObject config = PrepareTaskConfiguration("stayclosetoguardedentity", "{\"code\":\"stayclosetoguardedentity\",\"priority\":2,\"entityCode\":\"player\",\"maxDistance\":2}");
        Entity companion = await Server.Entities.SpawnWithOnlyTaskAsync(
            "game:locust-bronze-hacked",
            JsonObject.FromJson(config.ToString(Formatting.None)),
            position,
            entity => entity.WatchedAttributes.SetLong("guardedEntityId", owner.EntityId));
        IAiTask task = entityTask(companion);
        Server.RunOnGameThread(() =>
        {
            SetField(task, "guardedEntity", owner);
            PrepareRuntimeTrigger(task, "stayclosetoguardedentity");
        });
        Server.Entities.StartTask(companion, "stayclosetoguardedentity");
        Assert.Contains("stayclosetoguardedentity", Server.Entities.ActiveTasks(companion));
        Assert.Same(owner, TaskTarget(entityTask(companion)));
        return companion;
    }

    private async Task<Entity> SpawnTargetingCompanionAsync(Entity owner, Vec3d position)
    {
        JObject config = PrepareTaskConfiguration("seekentity", "{\"code\":\"seekentity\",\"entityCodes\":[\"player\"],\"priority\":2,\"seekingRange\":30,\"movespeed\":0.01,\"searchWaitMs\":0,\"friendlyTarget\":true}");
        config["entityCodes"] = new JArray("player");
        Server.Ticks(2);
        Entity companion = await Server.Entities.SpawnWithOnlyTaskAsync(
            "game:locust-bronze-hacked",
            JsonObject.FromJson(config.ToString(Formatting.None)),
            position);
        IAiTask task = entityTask(companion);
        Server.RunOnGameThread(() => PrepareRuntimeTrigger(task, "seekentity"));
        Server.Entities.StartTask(companion, "seekentity");
        Assert.Contains("seekentity", Server.Entities.ActiveTasks(companion));
        Assert.Same(owner, TaskTarget(task));
        return companion;
    }

    private EntityItem SpawnFoodFor(Vec3d position, string code)
    {
        string itemCode = code == "seekfoodandeat" || code == "seekfoodandeat-r" ? "game:grain-spelt" : "game:grain-spelt";
        return Server.RunOnGameThread(() =>
        {
            Item item = Api.World.GetItem(new AssetLocation(itemCode))
                ?? throw new InvalidOperationException($"Required AI test food '{itemCode}' is unavailable.");
            EntityItem spawned = Api.World.SpawnItemEntity(new ItemStack(item, 4), position.AddCopy(-3, 0, 0)) as EntityItem
                ?? throw new InvalidOperationException("The server did not create the AI food item entity.");
            return spawned;
        });
    }

    private async Task<Entity> SpawnBaitedBobberAsync(Vec3d position, Entity attachedEntity)
    {
        Entity entity = await Server.Entities.SpawnAsync("game:bobber-normal", position,
            created => created.WatchedAttributes.SetLong("attachedToEntityId", attachedEntity.EntityId));
        Assert.Equal("Vintagestory.GameContent.EntityBobber", entity.GetType().FullName);
        Item bait = Server.RunOnGameThread(() => Api.World.GetItem(new AssetLocation("game:creature-earthworm"))
            ?? throw new InvalidOperationException("The game:creature-earthworm bait item is unavailable."));
        Server.RunOnGameThread(() =>
        {
            PropertyInfo baitStack = entity.GetType().GetProperty("BaitStack")
                ?? throw new InvalidOperationException("The game bobber has no BaitStack property.");
            ItemStack stack = new(bait, 1);
            baitStack.SetValue(entity, stack);
            entity.WatchedAttributes.SetItemstack("baitStack", stack);
        });
        return entity;
    }

    private void SetHeldFood(Entity entity, string code)
    {
        if (entity is not EntityAgent agent) throw new InvalidOperationException($"'{entity.Code}' is not an EntityAgent.");
        string itemCode = code == "useinventory" ? "game:honeycomb" : "game:fruit-redcurrant";
        Server.RunOnGameThread(() =>
        {
            Item item = Api.World.GetItem(new AssetLocation(itemCode))
                ?? throw new InvalidOperationException($"Required AI test food '{itemCode}' is unavailable.");
            ItemSlot slot = agent.LeftHandItemSlot
                ?? throw new InvalidOperationException($"'{entity.Code}' has no initialized left-hand food slot.");
            slot.Itemstack = new ItemStack(item, 3);
            slot.MarkDirty();
        });
    }

    private void CreateLeadLink(Entity animal, Entity owner)
    {
        ClothManager manager = Api.ModLoader.GetModSystem<ClothManager>(true);
        Vec3d start = animal.Pos.XYZ.AddCopy(0, 0.5, 0);
        Vec3d end = owner.Pos.XYZ.AddCopy(0, 1, 0);
        ClothSystem cloth = ClothSystem.CreateRope(Api, manager, start, end, null);
        manager.RegisterCloth(cloth);
        object tieable = animal.GetBehavior("ropetieable")
            ?? throw new InvalidOperationException("The test chicken has no rope-tieable behavior.");
        MethodInfo attach = tieable.GetType().GetMethod("Attach", [typeof(ClothSystem), cloth.FirstPoint.GetType()])
            ?? throw new InvalidOperationException("The rope-tieable behavior has no Attach(ClothSystem, ClothPoint) method.");
        attach.Invoke(tieable, [cloth, cloth.FirstPoint]);
        cloth.LastPoint.PinTo(owner, new Vec3f(0, 1, 0));
    }

    private void SetTargetGameMode(ServerTestPlayer player)
    {
        Server.RunOnGameThread(() => player.Player!.WorldData.CurrentGameMode = EnumGameMode.Survival);
    }

    private static void ConfigureEntityBeforeSpawn(Entity entity, string taskCode, string ownerUid, long ownerId)
    {
        entity.WatchedAttributes.SetInt("generation", taskCode is "followleadholder" or "followleadholder-r" ? 10 : 0);
        if (IsOwnerTask(taskCode))
        {
            TreeAttribute ownedBy = new();
            ownedBy.SetString("uid", ownerUid);
            entity.WatchedAttributes["ownedby"] = ownedBy;
        }
        if (taskCode is "stayclosetoguardedentity" or "jealousmeleeattack" or "jealousseekentity"
            or "meleeattacktargetingentity" or "seektargetingentity")
            entity.WatchedAttributes.SetLong("guardedEntityId", ownerId);
        if (taskCode is "seekblockandlay" or "seekblockandlay-r")
        {
            TreeAttribute hunger = new();
            hunger.SetFloat("saturation", 4);
            entity.WatchedAttributes["hunger"] = hunger;
        }
        if (taskCode is "seekfoodandeat" or "seekfoodandeat-r")
        {
            TreeAttribute hunger = new();
            hunger.SetFloat("saturation", 0.5f);
            entity.WatchedAttributes["hunger"] = hunger;
        }
        if (taskCode is "throwatentity" or "shootatentity-r")
            entity.Pos.Yaw = 4.712389f;
        if (taskCode is "meleeattack" or "meleeattack-r" or "meleeattacktargetingentity" or "jealousmeleeattack" or "eidolonmeleeattack")
            entity.Pos.Yaw = 4.712389f;
        if (taskCode is "lookatentity" or "lookatentity-r")
            entity.Pos.Yaw = 0;
    }

    private void FillLiquidAround(Entity entity) => Server.RunOnGameThread(() =>
    {
        Block water = Api.World.GetBlock(new AssetLocation("game:water-still-7"))
            ?? throw new InvalidOperationException("The game:water-still-7 liquid block is unavailable.");
        BlockPos center = entity.Pos.AsBlockPos;
        for (int dx = -2; dx <= 2; dx++)
        for (int dz = -2; dz <= 2; dz++)
        for (int dy = 0; dy < 3; dy++)
            Api.World.BlockAccessor.SetBlock(water.BlockId, center.AddCopy(dx, dy, dz));
    });

    private void FillLiquidRing(Entity entity) => Server.RunOnGameThread(() =>
    {
        Block water = Api.World.GetBlock(new AssetLocation("game:water-still-7"))
            ?? throw new InvalidOperationException("The game:water-still-7 liquid block is unavailable.");
        BlockPos center = entity.Pos.AsBlockPos;
        for (int dx = -3; dx <= 3; dx++)
        for (int dz = -3; dz <= 3; dz++)
        for (int dy = -2; dy <= 2; dy++)
        {
            if (dx == 0 && dz == 0) continue;
            Api.World.BlockAccessor.SetBlock(water.BlockId, center.AddCopy(dx, dy, dz));
        }
    });

    private static float StartDistance(string code) => code switch
    {
        "turretmode" or "turretmode-r" => 20,
        "bellalarm" or "bellalarm-r" => 4,
        "stayinrange" or "stayinrange-r" => 2,
        "lookaround" or "lookaround-r" or "lookatentity" or "lookatentity-r" => 4,
        "meleeattack" or "meleeattack-r" or "jealousmeleeattack" or "eidolonmeleeattack" => 1.5f,
        "meleeattacktargetingentity" or "seektargetingentity" => 4,
        "throwatentity" or "shootatentity-r" => 6,
        "fleeentity" or "fleeentity-r" => 3,
        _ => 8
    };

    private static bool IsOwnerTask(string code) => code is "cometoowner" or "cometoowner-r";

    private static bool IsTaskingCompanion(string code) => code.StartsWith("jealous", StringComparison.Ordinal)
        || code is "meleeattacktargetingentity" or "seektargetingentity";

    private static bool UsesCreatureTarget(string code) => code is "fleeentity" or "fleeentity-r" or "lookatentity" or "lookatentity-r"
        or "seekentity" or "seekentity-r";

    private static void ResetTaskRandom(Type taskBaseType, string fieldName)
    {
        FieldInfo randomField = GetTaskRandomField(taskBaseType, fieldName);
        int seed = 0;
        while (true)
        {
            Random candidate = new(seed);
            if (candidate.NextDouble() < 0.1 && candidate.NextDouble() < 0.1)
            {
                randomField.SetValue(null, new Random(seed));
                return;
            }
            seed++;
        }
    }

    private static FieldInfo GetTaskRandomField(Type taskBaseType, string fieldName) =>
        taskBaseType.GetField(fieldName, BindingFlags.Static | BindingFlags.NonPublic)
        ?? throw new InvalidOperationException($"{taskBaseType.FullName}.{fieldName} is unavailable.");

    private sealed class AlwaysReadyRandom : Random
    {
        public override double NextDouble() => 0;
    }

    private static bool IsTargetSearchTask(string code) => code is "bellalarm" or "bellalarm-r" or "cometoowner" or "cometoowner-r"
        or "fleeentity" or "fleeentity-r" or "followleadholder" or "followleadholder-r" or "jealousmeleeattack" or "jealousseekentity"
        or "lookatentity" or "lookatentity-r" or "meleeattack" or "meleeattack-r" or "meleeattacktargetingentity" or "seekbobber"
        or "seekentity" or "seekentity-r" or "seektargetingentity" or "shootatentity-r" or "stayclosetoentity" or "stayclosetoentity-r"
        or "stayclosetoguardedentity" or "stayinrange" or "stayinrange-r" or "throwatentity" or "turretmode" or "turretmode-r";

    private static string ProofKindFor(string code) => code switch
    {
        "bellalarm" or "bellalarm-r" => "bell-spawn",
        "cometoowner" or "cometoowner-r" => "owner-approach",
        "eathelditem-r" or "useinventory" => "held-food-consumption",
        "fleeentity" or "fleeentity-r" => "flee-target",
        "followleadholder" or "followleadholder-r" => "follow-lead",
        "getoutofwater" or "getoutofwater-r" => "leave-liquid",
        "fishmovefast" or "fishoutofwater" => "liquid-waypoint",
        "eidolonmeleeattack" => "damage-player",
        "eidolonslam" => "spawn-projectile",
        "gotoentity" => "target-approach",
        "idle" or "idle-r" => "idle-animation",
        "jealousmeleeattack" or "meleeattacktargetingentity" => "damage-rival",
        "jealousseekentity" or "seektargetingentity" => "approach-rival",
        "lookaround" or "lookaround-r" => "turn-once",
        "lookatentity" or "lookatentity-r" => "face-target",
        "meleeattack" or "meleeattack-r" => "damage-player",
        "seekblockandlay" => "lay-egg",
        "seekbobber" => "approach-bobber",
        "seekentity" or "seekentity-r" => "approach-target",
        "seekfoodandeat" or "seekfoodandeat-r" => "eat-loose-food",
        "shootatentity-r" or "throwatentity" or "turretmode" or "turretmode-r" => "spawn-projectile",
        "stayclosetoentity" or "stayclosetoentity-r" or "stayclosetoguardedentity" => "stay-close",
        "stayinrange" or "stayinrange-r" => "maintain-range",
        "wander" or "wander-r" => "wander",
        _ => throw new InvalidOperationException($"AI task '{code}' has no proof kind.")
    };

    private static bool MovementOutcome(string code, Entity entity, Entity target, Vec3d startPosition, float startDistance)
    {
        float moved = Distance(startPosition, entity.Pos.XYZ);
        float distance = Distance(entity.Pos.XYZ, target.Pos.XYZ);
        return code switch
        {
            "fleeentity" or "fleeentity-r" => distance > startDistance + 0.1f,
            "stayinrange" or "stayinrange-r" => Math.Abs(distance - 6f) < Math.Abs(startDistance - 6f),
            "wander" or "wander-r" => moved > 0.1f,
            "bellalarm" or "bellalarm-r" or "cometoowner" or "cometoowner-r" or "eathelditem-r" or "useinventory"
                or "followleadholder" or "followleadholder-r" or "gotoentity" or "idle" or "idle-r"
                or "jealousmeleeattack" or "jealousseekentity" or "lookaround" or "lookaround-r" or "lookatentity" or "lookatentity-r"
                or "meleeattack" or "meleeattack-r" or "meleeattacktargetingentity" or "seekblockandlay" or "seekbobber"
                or "seekentity" or "seekentity-r" or "seekfoodandeat" or "seekfoodandeat-r" or "seektargetingentity"
                or "shootatentity-r" or "stayclosetoentity" or "stayclosetoentity-r" or "stayclosetoguardedentity"
                or "throwatentity" or "turretmode" or "turretmode-r" => distance < startDistance - 0.1f,
            _ => throw new InvalidOperationException($"AI task '{code}' has no movement predicate.")
        };
    }

    private static Vec3d SelectedMovementDestination(string code, IAiTask task)
    {
        string fieldName = code switch
        {
            "getoutofwater" or "getoutofwater-r" => "target",
            "fishoutofwater" => "targetPos",
            "fishmovefast" => "MainTarget",
            _ => throw new InvalidOperationException($"AI task '{code}' has no selected movement destination.")
        };
        object? value = FindField(task.GetType(), fieldName)?.GetValue(task);
        if (value is not Vec3d destination)
            throw new InvalidOperationException($"AI task '{code}' did not select a {fieldName} position.");
        return new Vec3d(destination.X, destination.Y, destination.Z);
    }

    private void AssertDestinationLiquidState(string code, Vec3d destination)
    {
        bool shouldBeLiquid = code is "fishoutofwater" or "fishmovefast";
        bool isLiquid = Server.RunOnGameThread(() => Api.World.BlockAccessor.GetBlock(
            new BlockPos((int)destination.X, (int)destination.Y, (int)destination.Z), 2).IsLiquid());
        Assert.Equal(shouldBeLiquid, isLiquid);
    }

    private static bool MovesCloserTo(Vec3d currentPosition, Vec3d startPosition, Vec3d destination) =>
        Distance(currentPosition, destination) < Distance(startPosition, destination) - 0.1f;

    private static float FacingError(Vec3d position, float yaw, Vec3d target)
    {
        float desiredYaw = (float)Math.Atan2(target.X - position.X, target.Z - position.Z);
        return Math.Abs(AngleDistance(yaw, desiredYaw));
    }

    private static bool IsCombatProjectile(EntitySpawned record) => record.Code?.Path is "thrownboulder-granite" or "bowtornprojectile";

    private static bool IsBellSpawn(EntitySpawned record) => record.Code?.Path is "drifter-deep" or "drifter-tainted"
        or "drifter-corrupt" or "shiver-deep" or "bowtorn-deep" or "locust-corrupt";

    private static bool IsAnimationActive(Entity entity, string code)
    {
        MethodInfo method = entity.AnimManager.GetType().GetMethod("IsAnimationActive", [typeof(string[])])
            ?? throw new InvalidOperationException("Vintage Story animation manager has no IsAnimationActive(string[]) method.");
        return (bool)(method.Invoke(entity.AnimManager, [new[] { code }]) ?? false);
    }

    private static IAiTask entityTask(Entity entity)
    {
        EntityBehaviorTaskAI taskAi = entity.GetBehavior<EntityBehaviorTaskAI>()
            ?? throw new InvalidOperationException($"Entity {entity.EntityId} has no task AI behavior.");
        return Assert.Single(taskAi.TaskManager.AllTasks);
    }

    private static void SetField(object target, string name, object value)
    {
        FieldInfo field = FindField(target.GetType(), name)
            ?? throw new InvalidOperationException($"{target.GetType().FullName}.{name} is unavailable.");
        field.SetValue(target, value);
    }

    private static void SetFieldIfPresent(object target, string name, object value) => FindField(target.GetType(), name)?.SetValue(target, value);

    private static void SetPropertyOrFieldIfPresent(object target, string name, object? value)
    {
        PropertyInfo? property = target.GetType().GetProperty(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        if (property?.SetMethod is not null)
        {
            property.SetValue(target, value);
            return;
        }

        FindField(target.GetType(), name)?.SetValue(target, value);
    }

    private static FieldInfo? FindField(Type type, string name)
    {
        for (Type? current = type; current is not null; current = current.BaseType)
        {
            FieldInfo? field = current.GetField(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
            if (field is not null) return field;
        }
        return null;
    }

    private static string TaskReadinessContext(IAiTask task, Entity entity)
    {
        string[] checks = ["CheckExecutionChance", "CheckCooldowns", "CheckEntityState", "CheckEmotionStates",
            "CheckEntityLightLevel", "CheckDayTimeFrames", "CheckTemperature"];
        List<string> results = [];
        foreach (string name in checks)
        {
            MethodInfo? method = FindMethod(task.GetType(), name);
            if (method is null) continue;
            try
            {
                results.Add($"{name}={method.Invoke(task, null)}");
            }
            catch (TargetInvocationException exception)
            {
                results.Add($"{name} threw {exception.InnerException?.GetType().Name}: {exception.InnerException?.Message}");
            }
        }

        object? config = FindField(task.GetType(), "baseConfig")?.GetValue(task);
        string[] configNames = ["ExecutionChance", "WhenSwimming", "WhenFeetInLiquid", "MinGeneration", "MaxGeneration",
            "DuringDayTimeFrames", "EntityLightLevels", "TemperatureRange", "WhenInEmotionState", "WhenNotInEmotionState"];
        string configState = config is null ? "config=<null>" : string.Join(", ", configNames.Select(name =>
        {
            PropertyInfo? property = config.GetType().GetProperty(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            object? value = property?.GetValue(config) ?? FindField(config.GetType(), name)?.GetValue(config);
            return $"{name}={FormatDiagnosticValue(value)}";
        }));

        return $"Readiness checks: [{string.Join(", ", results)}]; {configState}; actor state={entity.State}, swimming={entity.Swimming}, feetInLiquid={entity.FeetInLiquid}, generation={entity.WatchedAttributes.GetInt("generation")}, pos={entity.Pos.XYZ}.";
    }

    private static MethodInfo? FindMethod(Type type, string name)
    {
        for (Type? current = type; current is not null; current = current.BaseType)
        {
            MethodInfo? method = current.GetMethod(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
            if (method is not null) return method;
        }
        return null;
    }

    private static string FormatDiagnosticValue(object? value) => value switch
    {
        null => "<null>",
        Array array => $"[{string.Join(",", array.Cast<object?>().Select(FormatDiagnosticValue))}]",
        _ => Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture) ?? value.GetType().Name
    };

    private static Entity? TaskTarget(IAiTask task)
    {
        PropertyInfo? property = task.GetType().GetProperty("TargetEntity", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        return property?.GetValue(task) as Entity ?? FindField(task.GetType(), "targetEntity")?.GetValue(task) as Entity;
    }

    private static string DescribeEntity(Entity? entity) => entity is null
        ? "<null>"
        : $"{entity.Code}#{entity.EntityId}@{entity.Pos.XYZ}";

    private static void PreventTaskReschedule(IAiTask task)
    {
        if (task is AiTaskBase baseTask) baseTask.Priority = -1;
        object? rConfig = FindField(task.GetType(), "baseConfig")?.GetValue(task);
        if (rConfig is not null) SetPropertyOrFieldIfPresent(rConfig, "Priority", -1f);
    }

    private void EnsureTaskRegistrationOwnerLoaded(string taskCode)
    {
        string? registrationOwner = taskCode switch
        {
            "eidolonmeleeattack" or "eidolonslam" => "Vintagestory.GameContent.EntityEidolon",
            "fishmovefast" or "fishoutofwater" => "Vintagestory.GameContent.EntityFish",
            _ => null
        };
        if (registrationOwner is null) return;

        Type type = AppDomain.CurrentDomain.GetAssemblies()
            .Select(assembly => assembly.GetType(registrationOwner, throwOnError: false))
            .FirstOrDefault(candidate => candidate is not null)
            ?? throw new InvalidOperationException($"AI task registration owner '{registrationOwner}' is unavailable.");
        Server.RunOnGameThread(() => RuntimeHelpers.RunClassConstructor(type.TypeHandle));
    }

    private async Task<bool> UntilAsync(VirtualClock clock, Func<bool> predicate, int maxTicks)
    {
        for (int tick = 0; tick < maxTicks; tick++)
        {
            if (Server.RunOnGameThread(predicate)) return true;
            clock.Advance(TimeSpan.FromMilliseconds(50));
            await Task.Yield();
        }
        return Server.RunOnGameThread(predicate);
    }

    private static float Health(Entity entity) => entity.WatchedAttributes.GetTreeAttribute("health")?.GetFloat("currenthealth", 20) ?? 20;
    private static float Hunger(Entity entity) => entity.WatchedAttributes.GetTreeAttribute("hunger")?.GetFloat("saturation", 0) ?? 0;
    private static int HeldStackSize(Entity entity) => (entity as EntityAgent)?.LeftHandItemSlot?.Itemstack?.StackSize ?? 0;
    private static float Distance(Vec3d a, Vec3d b) => (float)a.DistanceTo(b);
    private static float AngleDistance(float a, float b) => GameMath.AngleRadDistance(a, b);

    private sealed class TestAnimalNest(Vec3d position) : IAnimalNest
    {
        private Entity? occupier;

        public Vec3d Position { get; } = position;
        public string Type => "nest";
        public float DistanceWeighting => 1;
        public ItemStack? Egg { get; private set; }

        public bool IsSuitableFor(Entity entity, string[] nestTypes) => nestTypes.Contains("ground", StringComparer.Ordinal);
        public bool Occupied(Entity entity) => occupier is not null && occupier.EntityId != entity.EntityId;
        public void SetOccupier(Entity entity) => occupier = entity;

        public bool TryAddEgg(ItemStack egg)
        {
            Egg = egg;
            return true;
        }
    }
}
