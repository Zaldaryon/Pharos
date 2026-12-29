using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;
using Xunit;
using Zaldaryon.Pharos.Events;
using Zaldaryon.Pharos.Server;
using Zaldaryon.Pharos.XUnit;

namespace Zaldaryon.Pharos.Tests.Server;

[Collection("Sequential")]
[ServerWorld(seed: 4242, playStyle: "surviveandbuild", worldType: "superflat", Isolation = Isolation.Restart)]
public sealed class LiveEncounterTests : ServerScenarioBase
{
    [ServerScenario]
    public async Task Downed_ObservesNativeRevivalWindowUntilItExpires()
    {
        ServerTestPlayer player = await CreateTestPlayerAsync("Downed");
        Server.Calendar.Freeze();

        Assert.Equal(new DownedState(true, false, 0), Server.Encounters.Downed(player));

        await player.KillAsync();

        DownedState downed = Server.Encounters.Downed(player);
        Assert.False(downed.IsAlive);
        Assert.True(downed.IsDowned);
        Assert.True(downed.RemainingGameHours > 0);

        Server.Calendar.Advance(TimeSpan.FromHours(downed.RemainingGameHours + 1));
        Assert.Equal(new DownedState(false, false, 0), Server.Encounters.Downed(player));
    }
    [ServerScenario]
    public async Task ReviveAsync_UsesTheHelpersHeldItem()
    {
        ServerTestPlayer victim = await CreateTestPlayerAsync("Victim");
        ServerTestPlayer helper = await CreateTestPlayerAsync("Helper");
        using VirtualClock clock = Server.UseVirtualClock();
        Server.RunOnGameThread(() =>
        {
            var slot = helper.Player!.InventoryManager.ActiveHotbarSlot;
            slot.Itemstack = new ItemStack(Server.Api.World.GetItem(new AssetLocation("game:poultice-linen-horsetail")), 2);
            slot.MarkDirty();
        });
        var pos = Server.RunOnGameThread(() => victim.Entity!.Pos.XYZ);
        await helper.TeleportToAsync(pos.X + 1.5, pos.Y, pos.Z);
        await victim.KillAsync();
        Assert.True(Server.Encounters.Downed(victim).IsDowned);

        await Server.Encounters.ReviveAsync(victim, helper);

        Assert.True(Server.Encounters.Downed(victim).IsAlive);
        Assert.Equal(1, Server.RunOnGameThread(() => helper.Player!.InventoryManager.ActiveHotbarSlot.StackSize));
        Assert.False(Server.RunOnGameThread(() => helper.Entity!.Controls.CtrlKey));
        Assert.Equal(EnumHandInteract.None, Server.RunOnGameThread(() => helper.Entity!.Controls.HandUse));
    }

    [ServerScenario]
    public async Task Eidolon_ExposesNativePhasesAndAutomaticRevival()
    {
        ServerTestPlayer fighter = await CreateTestPlayerAsync("Fighter");
        using VirtualClock clock = Server.UseVirtualClock();
        Server.Random.Seed(4242);
        fighter.Vitals.Set(maxHealth: 1000, health: 1000);
        Vec3d center = Server.RunOnGameThread(() => fighter.Entity!.Pos.XYZ.AddCopy(2, 0, 0));
        BossView boss = await Server.Encounters.SpawnBossAsync("game:eidolon", center);
        Assert.Equal(BossPhase.Dormant, boss.Phase);
        Assert.InRange(boss.Health, 499, 501);
        Assert.False(boss.Read().ShowHealthBar);
        await Server.Encounters.WaitForPhaseAsync(boss, BossPhase.Dormant, maxTicks: 1);
        await Assert.ThrowsAsync<TimeoutException>(() => Server.Encounters.WaitForAttackAsync(boss, "eidolonslam", maxTicks: 1));
        Server.Entities.Notify(boss.Entity, "stoptask", "inactive");
        await Server.Encounters.WaitForPhaseAsync(boss, BossPhase.Active, maxTicks: 10);
        await Server.Encounters.WaitForAttackAsync(boss, "eidolonmeleeattack", maxTicks: 600);
        Assert.Contains("eidolonmeleeattack", boss.ActiveAttacks);
        int hit = 0;
        var metrics = await Balance.BossEncounter(Server, fighter.Entity!, boss, actions: 2, async _ =>
        {
            // Use the same unarmoured combatant and native damage path in both phases.
            clock.Advance(TimeSpan.FromSeconds(2));
            await fighter.DamageAsync(3, DamageInfo.FromEntity(boss.Entity));
            Server.RunOnGameThread(() => boss.Entity.ReceiveDamage(new DamageSource
            {
                Source = EnumDamageSource.Entity,
                SourceEntity = fighter.Entity,
                Type = EnumDamageType.BluntAttack,
            }, hit++ == 0 ? 300 : 1000));
            Server.Tick();
            if (hit == 1) await Server.Encounters.WaitForPhaseAsync(boss, BossPhase.Wounded, maxTicks: 20);
        });
        Assert.Equal(BossPhase.Dead, boss.Phase);
        Assert.Equal(1, metrics["boss.killed"]);
        Assert.Equal(1, metrics["boss.defeated"]);
        Assert.True(metrics["boss.ms_to_kill"] > 0);
        Assert.True(metrics["boss.ticks_to_kill"] > 0);
        Assert.True(metrics["boss.damage_taken.active"] > 0);
        Assert.True(metrics["boss.damage_taken.wounded"] > 0);
        Assert.DoesNotContain("boss.ms_to_defeat", metrics.Keys);
        double wait = Assert.IsType<double>(Server.Encounters.HoursUntilRevival(boss.Entity));
        Assert.InRange(wait, 167, 192);
        Server.Calendar.Advance(TimeSpan.FromHours(wait + 1));
        await Server.Encounters.WaitForPhaseAsync(boss, BossPhase.Active, maxTicks: 60);
    }

    [ServerScenario]
    public async Task Erel_SpawnsWithNativeArenaAndIsNotMistakenForADeadBoss()
    {
        ServerTestPlayer fighter = await CreateTestPlayerAsync("ErelFighter");
        using VirtualClock clock = Server.UseVirtualClock();
        Server.Random.Seed(172);
        Vec3d center = Server.RunOnGameThread(() => fighter.Entity!.Pos.XYZ.AddCopy(0, 12, 0));
        BossView boss = await Server.Encounters.SpawnBossAsync("game:erel", center);
        Assert.Equal(BossPhase.Present, boss.Phase);
        Assert.Equal("game:erel-corrupted", boss.Entity.Code.ToString());
        Assert.Equal(200, boss.Health);
        Assert.True(boss.Read().ShowHealthBar);
        Assert.Equal(0, boss.Read().LastAttackTime);
        Server.Encounters.ChangeErelDimension(boss, Dimensions.AltWorld);
        Assert.Equal(BossPhase.Past, boss.Phase);
        Server.Encounters.ChangeErelDimension(boss, Dimensions.NormalWorld);
        Assert.Equal(BossPhase.Present, boss.Phase);
        Server.Ticks(25);
        Assert.Equal(BossPhase.Present, boss.Phase);
        await Assert.ThrowsAsync<InvalidOperationException>(() => Server.Encounters.SpawnBossAsync("game:erel", center));
        Vec3d bossPos = Server.RunOnGameThread(() => boss.Entity.Pos.XYZ);
        await fighter.TeleportToAsync(bossPos.X, Math.Max(3, bossPos.Y - 8), bossPos.Z);
        var outcomes = await Balance.BossEncounter(Server, fighter.Entity!, boss, actions: 1, _ =>
        {
            // An actual hit against Erel uses its damage scaling and cannot kill it.
            Server.RunOnGameThread(() => boss.Entity.ReceiveDamage(new DamageSource
            {
                Source = EnumDamageSource.Entity,
                SourceEntity = fighter.Entity,
                Type = EnumDamageType.BluntAttack,
            }, 1000));
            Server.Ticks(35);
            return Task.CompletedTask;
        });
        Assert.Equal(BossPhase.Defeated, boss.Phase);
        Assert.True(boss.Entity.Alive);
        Assert.Equal(1, outcomes["boss.defeated"]);
        Assert.Equal(0, outcomes["boss.killed"]);
        Assert.Contains("boss.ms_to_defeat", outcomes.Keys);
        Assert.DoesNotContain("boss.ms_to_kill", outcomes.Keys);
        Assert.Contains("boss.damage_taken.present", outcomes.Keys);
    }

    [ServerScenario]
    public async Task CorpseReturn_ConsumesNativeFuelAndArrivesAtRecordedDeath()
    {
        ServerTestPlayer player = await CreateTestPlayerAsync("Return");
        using VirtualClock clock = Server.UseVirtualClock();
        Vec3d start = Server.RunOnGameThread(() => player.Entity!.Pos.XYZ);
        await player.KillAsync();
        await player.RespawnAsync();
        BlockPos pad = new((int)start.X + 6, (int)start.Y, (int)start.Z, 0);
        Server.SetBlock(pad, "game:corpsereturnteleporter-north");
        Server.SetBlock(pad.UpCopy(), "game:air");
        Server.RunOnGameThread(() =>
        {
            var slot = player.Player!.InventoryManager.ActiveHotbarSlot;
            slot.Itemstack = new ItemStack(Server.Api.World.GetItem(new AssetLocation("game:gear-temporal")), 2);
            slot.MarkDirty();
        });
        await player.TeleportToAsync(pad.X + 0.5, pad.Y + 0.125, pad.Z + 0.5);
        Vec3d arrived = await Server.Encounters.CorpseReturn.UseAsync(player, pad);
        Assert.InRange(arrived.DistanceTo(start), 0, 1);
        Assert.Equal(1, Server.RunOnGameThread(() => player.Player!.InventoryManager.ActiveHotbarSlot.StackSize));
    }

    [ServerScenario]
    public async Task WoundedCreature_ReportsNativeMortallyWoundedState()
    {
        ServerTestPlayer player = await CreateTestPlayerAsync("Elk");
        using VirtualClock clock = Server.UseVirtualClock();
        Vec3d pos = Server.RunOnGameThread(() => player.Entity!.Pos.XYZ.AddCopy(4, 0, 0));
        Entity elk = await Server.Entities.SpawnAsync("game:tameddeer-elk-male-adult", pos);
        Assert.Equal(CreatureWoundPhase.Normal, Server.Encounters.WoundPhase(elk));
        Server.RunOnGameThread(() => elk.ReceiveDamage(new DamageSource { Source = EnumDamageSource.Void, Type = EnumDamageType.Injury }, 1000));
        Assert.Equal(CreatureWoundPhase.MortallyWounded, Server.Encounters.WoundPhase(elk));
        Assert.True(elk.Alive);
    }

    [ServerScenario]
    public async Task Gliding_OnlyRecognizesEquippedGlider()
    {
        ServerTestPlayer player = await CreateTestPlayerAsync("Glider");
        Assert.False(Server.Encounters.Gliding(player).HasGlider);
        Server.RunOnGameThread(() =>
        {
            var inventory = player.Player!.InventoryManager.GetOwnInventory(GlobalConstants.backpackInvClassName);
            var slot = inventory.First(s => s is ItemSlotBackpack);
            slot.Itemstack = new ItemStack(Server.Api.World.GetItem(new AssetLocation("game:glider")));
            slot.MarkDirty();
        });
        GlidingState state = Server.Encounters.Gliding(player);
        Assert.True(state.HasGlider);
        Assert.False(state.IsGliding);
    }

    [ServerScenario]
    public async Task HostileEncounters_UseNativeTaskAiForDrifterShiverBellAndBees()
    {
        ServerTestPlayer player = await CreateTestPlayerAsync("Hostiles");
        using VirtualClock clock = Server.UseVirtualClock();
        Server.Random.Seed(73);
        Vec3d pos = Server.RunOnGameThread(() => player.Entity!.Pos.XYZ);
        string[] codes = ["game:bell-normal", "game:drifter-normal", "game:shiver-surface", "game:beemob"];
        for (int i = 0; i < codes.Length; i++)
        {
            Entity hostile = await Server.Entities.SpawnAsync(codes[i], pos.AddCopy(i + 1.5, 0, 0));
            Assert.True(hostile.Alive);
            Assert.Contains(hostile.GetType().Name, new[] { "EntityDrifter", "EntityShiver", "EntityBell", "EntityBeeMob" });
            Assert.NotNull(Server.Entities.ActiveTasks(hostile));
            if (i == 0)
            {
                await Server.Encounters.WaitForTaskAsync(hostile, "bellalarm", maxTicks: 600);
                Assert.Contains("bellalarm", Server.Entities.ActiveTasks(hostile));
            }
        }
    }

    [ServerScenario]
    public async Task ReviveSimple_UsesNativeRepairAndConsumesTheStack()
    {
        ServerTestPlayer helper = await CreateTestPlayerAsync("LocustHelper");
        using VirtualClock clock = Server.UseVirtualClock();
        Vec3d center = Server.RunOnGameThread(() => helper.Entity!.Pos.XYZ.AddCopy(1.5, 0, 0));
        Entity locust = await Server.Entities.SpawnAsync("game:locust-bronze-hacked", center);
        Server.RunOnGameThread(() =>
        {
            locust.ReceiveDamage(new DamageSource { Source = EnumDamageSource.Void, Type = EnumDamageType.Injury }, 5);
            var slot = helper.Player!.InventoryManager.ActiveHotbarSlot;
            slot.Itemstack = new ItemStack(Server.Api.World.GetBlock(new AssetLocation("game:metal-parts")), 2);
            slot.MarkDirty();
        });
        await Server.Encounters.ReviveSimpleAsync(locust, helper);
        Assert.Equal(1, Server.RunOnGameThread(() => helper.Player!.InventoryManager.ActiveHotbarSlot.StackSize));
        Assert.False(Server.RunOnGameThread(() => helper.Entity!.Controls.ShiftKey));
    }

    [ServerScenario]
    public async Task Erel_WaitsForRealFireFeathersAttack()
    {
        ServerTestPlayer fighter = await CreateTestPlayerAsync("AirborneFighter");
        using VirtualClock clock = Server.UseVirtualClock(tickMs: 50);
        // The native task checks elapsed uptime, the player's distance from its spawn
        // point and line of sight. Keep the target outside the circling radius but
        // within the firefeathers seeking range, and do not start during boot cooldown.
        if (clock.ElapsedMilliseconds < 45_000)
            clock.Advance(TimeSpan.FromMilliseconds(45_000 - clock.ElapsedMilliseconds));
        fighter.Vitals.Set(maxHealth: 1000, health: 1000);
        Vec3d ground = Server.RunOnGameThread(() => fighter.Entity!.Pos.XYZ);
        // Keep the survival player inside the native vertical seeking range instead
        // of letting gravity pull them back to the ground during the wait.
        BlockPos platform = new((int)ground.X + 40, (int)ground.Y + 44, (int)ground.Z, 0);
        for (int dx = -2; dx <= 2; dx++)
        for (int dz = -2; dz <= 2; dz++)
            Server.SetBlock(platform.AddCopy(dx, 0, dz), "game:rock-granite");
        await fighter.TeleportToAsync(platform.X + 0.5, platform.Y + 1, platform.Z + 0.5);
        Server.Random.Seed(225, typeof(LiveEncounterTests).Assembly);
        await Server.WaitForBackgroundWorkAsync();
        using LockstepBackground background = Server.UseLockstepBackground(BackgroundSystems.All);
        Server.Ticks(2);
        Server.Random.Seed(225, typeof(LiveEncounterTests).Assembly);
        BossView erel = await Server.Encounters.SpawnBossAsync("game:erel",
            ground.AddCopy(0, 72, 0));
        // Isolate the attack under test from competing native attacks in the
        // same AI slot. Native targeting, cooldown, flight and projectile logic
        // are still responsible for starting and completing FireFeathers.
        AiTaskManager manager = Server.RunOnGameThread(() =>
            erel.Entity.GetBehavior<EntityBehaviorTaskAI>()!.TaskManager);
        bool AllowTask(IAiTask task) => AiTaskRegistry.TaskCodes[task.GetType()] is not "flydiveattack" and not "flyswoopattack";
        Server.RunOnGameThread(() => manager.OnShouldExecuteTask += AllowTask);
        using ServerEventLog events = Server.Events.Record(ServerEvents.EntitySpawned);
        try
        {
            await Server.Encounters.WaitForAttackAsync(erel, "fireFeathersAttack", maxTicks: 1600);
            Assert.Contains("firefeathersattack", erel.ActiveAttacks);
            long priorAttack = erel.Read().LastAttackTime ?? 0;
            Assert.True(await Server.TryTickUntilAsync(() => erel.Read().LastAttackTime > priorAttack, maxTicks: 200));
            Assert.Contains(events.EntitySpawned, spawned =>
                spawned.Code?.Path.StartsWith("erelprojectile-", StringComparison.Ordinal) == true);
        }
        catch (TimeoutException ex)
        {
            string state = Server.RunOnGameThread(() =>
                $"Erel={erel.Entity.Pos.XYZ}; player={fighter.Entity!.Pos.XYZ}; " +
                $"tasks={string.Join(", ", manager.AllTasks.Select(t => t.GetType().Name))}; " +
                $"active={string.Join(", ", erel.ActiveAttacks)}");
            throw new TimeoutException($"{ex.Message} Arena state: {state}", ex);
        }
        finally
        {
            Server.RunOnGameThread(() => manager.OnShouldExecuteTask -= AllowTask);
        }
    }
}
