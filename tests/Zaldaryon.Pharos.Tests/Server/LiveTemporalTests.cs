using System.Collections;
using System.Reflection;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.MathTools;
using Xunit;
using Zaldaryon.Pharos.Bootstrap;
using Zaldaryon.Pharos.Core;
using Zaldaryon.Pharos.Server;
using Zaldaryon.Pharos.Tests.Support;
using Zaldaryon.Pharos.XUnit;

namespace Zaldaryon.Pharos.Tests.Server;

/// <summary>The temporal systems of the world: the stability, the storms, the rifts and the wards.</summary>
[Collection("Sequential")]
[Trait(PharosTraits.Category, PharosTraits.Live)]
[WorldConfig("temporalStability", true)]
[WorldConfig("temporalStorms", "sometimes")]
[WorldConfig("temporalRifts", "visible")]
public class LiveTemporalTests : ServerScenarioBase
{
    [ServerScenario]
    public async Task TheStability_IsRead()
    {
        ServerTestPlayer player = await CreateTestPlayerAsync(PlayerNames.Next());
        BlockPos pos = player.Entity!.Pos.AsBlockPos;

        float stability = Server.Temporal.StabilityAt(pos);

        Assert.InRange(stability, 0f, 2f);
    }

    [ServerScenario]
    public async Task TheStorm_StartsAndEnds()
    {
        ServerTestPlayer player = await CreateTestPlayerAsync(PlayerNames.Next());

        await Server.Temporal.StartStormAsync(TemporalStormStrength.Heavy);
        TemporalStorm storm = Server.Temporal.Storm;

        Assert.True(storm.Active, "The storm did not start.");
        Assert.Equal(2, storm.Strength);

        await Server.Temporal.EndStormAsync();
        Assert.False(Server.Temporal.Storm.Active, "The storm did not end.");
    }

    [ServerScenario]
    public async Task TheRifts_AreRead()
    {
        ServerTestPlayer player = await CreateTestPlayerAsync(PlayerNames.Next());

        Assert.NotNull(Server.Temporal.Rifts);
    }

    [ServerScenario]
    public async Task TheRift_OpensAndCloses()
    {
        ServerTestPlayer player = await CreateTestPlayerAsync(PlayerNames.Next());
        BlockPos pos = player.Entity!.Pos.AsBlockPos.AddCopy(3, 0, 0);

        TemporalRift rift = Server.Temporal.SpawnRift(pos, hours: 2);
        Assert.Contains(Server.Temporal.Rifts, r => r.RiftId == rift.RiftId);

        Server.Temporal.ClearRifts();
        Assert.DoesNotContain(Server.Temporal.Rifts, r => r.RiftId == rift.RiftId);
    }

    [ServerScenario]
    public void ASnapshot_RestoresTemporalRuntimeStateAndHonorsTheFilter()
    {
        Dictionary<string, object?> baselineStorm = Server!.RunOnGameThread(() =>
        {
            object temporalSystem = Api!.ModLoader.GetModSystem("Vintagestory.GameContent.SystemTemporalStability")!;
            object stormData = GetMember(temporalSystem, "StormData")!;
            SetMember(stormData, "spawnPatternCode", "pharos-rollback-baseline");
            SetMember(stormData, "nowStormActive", false);
            SetMember(stormData, "stormDayNotify", 7);
            SetMember(stormData, "stormGlitchStrength", 0.23f);
            SetMember(stormData, "stormActiveTotalDays", 42.5d);
            SetMember(stormData, "nextStormTotalDays", 7.25d);
            SetMember(stormData, "nextStormStrength", Enum.ToObject(GetMember(stormData, "nextStormStrength")!.GetType(), 2));
            SetMember(stormData, "nextStormStrDouble", 1.25d);
            SetMember(stormData, "rareSpawnCount", new Dictionary<string, int> { ["pharos:rollback-baseline"] = 3 });
            SetMember(temporalSystem, "modGlitchStrength", 0.12f);
            SetMember(temporalSystem, "nobreakSpawns", 13);
            SetMember(temporalSystem, "spawnBreakUntilMs", Api.World.ElapsedMilliseconds + 60_000);
            SetMember(temporalSystem, "rareSpawnsCountByCodeByPlayer", new Dictionary<string, Dictionary<string, int>>
            {
                ["pharos:rollback-player"] = new() { ["pharos:rollback-group"] = 5 },
            });
            return StormSystemState(temporalSystem, stormData, Api.World.ElapsedMilliseconds);
        });

        BlockPos pos = Server.RunOnGameThread(() => Server.DefaultSpawnPosition.AsBlockPos.AddCopy(3, 0, 0));
        TemporalRift baselineRift = Server.Temporal.SpawnRift(pos, hours: 2);
        (Dictionary<int, RiftState> baselineRifts, int[] baselinePublishedIds) = Server.RunOnGameThread(() =>
        {
            object riftsSystem = Api.ModLoader.GetModSystem("Vintagestory.GameContent.ModSystemRifts")!;
            object baselineRiftObject = ((IDictionary)GetMember(riftsSystem, "riftsById")!)[baselineRift.RiftId]!;
            SetMember(baselineRiftObject, "Size", 4.25f);
            return (RiftsById(riftsSystem), PublishedRifts(riftsSystem).Select(r => r.Id).ToArray());
        });
        int expectedNextRiftId = baselineRift.RiftId + 1;
        WorldSnapshot snapshot = Server!.TakeSnapshot();

        long mutatedSpawnBreakUntilMilliseconds = 0;
        Dictionary<string, object?> mutatedStorm = Server.RunOnGameThread(() =>
        {
            object temporalSystem = Api.ModLoader.GetModSystem("Vintagestory.GameContent.SystemTemporalStability")!;
            object stormData = GetMember(temporalSystem, "StormData")!;
            SetMember(stormData, "spawnPatternCode", "pharos-rollback-mutated");
            SetMember(stormData, "nowStormActive", true);
            SetMember(stormData, "stormDayNotify", -1);
            SetMember(stormData, "stormGlitchStrength", 0.91f);
            SetMember(stormData, "stormActiveTotalDays", 99d);
            SetMember(stormData, "nextStormTotalDays", 99.5d);
            SetMember(stormData, "nextStormStrength", Enum.ToObject(GetMember(stormData, "nextStormStrength")!.GetType(), 0));
            SetMember(stormData, "nextStormStrDouble", 0.5d);
            SetMember(stormData, "rareSpawnCount", new Dictionary<string, int> { ["pharos:rollback-mutated"] = 11 });
            SetMember(temporalSystem, "modGlitchStrength", 0.91f);
            SetMember(temporalSystem, "nobreakSpawns", 91);
            mutatedSpawnBreakUntilMilliseconds = Api.World.ElapsedMilliseconds + 120_000;
            SetMember(temporalSystem, "spawnBreakUntilMs", mutatedSpawnBreakUntilMilliseconds);
            SetMember(temporalSystem, "rareSpawnsCountByCodeByPlayer", new Dictionary<string, Dictionary<string, int>>
            {
                ["pharos:rollback-mutated-player"] = new() { ["pharos:rollback-mutated-group"] = 17 },
            });
            return StormSystemState(temporalSystem, stormData, Api.World.ElapsedMilliseconds);
        });
        Server.Temporal.SpawnRift(pos.AddCopy(1, 0, 0), hours: 3);
        Server.Temporal.ClearRifts();
        int mutatedNextRiftId = Server.RunOnGameThread(() =>
            Convert.ToInt32(GetMember(Api.ModLoader.GetModSystem("Vintagestory.GameContent.ModSystemRifts")!, "riftId")));

        WorldRestoreResult stormRestore = Server.RestoreSnapshot(
            snapshot,
            new WorldRestoreFilter(ModData: key => key != "temporalStormData") { VerifyStateHash = true });
        Assert.Empty(stormRestore.Mismatches);

        AssertStormState(mutatedStorm, Server.RunOnGameThread(() =>
        {
            object system = Api.ModLoader.GetModSystem("Vintagestory.GameContent.SystemTemporalStability")!;
            return StormSystemState(system, GetMember(system, "StormData")!, Api.World.ElapsedMilliseconds);
        }), ignoreSpawnBreakCountdown: true);
        Assert.Equal(mutatedSpawnBreakUntilMilliseconds, Server.RunOnGameThread(() =>
            Convert.ToInt64(GetMember(Api.ModLoader.GetModSystem("Vintagestory.GameContent.SystemTemporalStability")!, "spawnBreakUntilMs"))));
        Server.RunOnGameThread(() =>
        {
            object riftsSystem = Api.ModLoader.GetModSystem("Vintagestory.GameContent.ModSystemRifts")!;
            Assert.Equal(baselineRifts, RiftsById(riftsSystem));
            Assert.Equal(expectedNextRiftId, Convert.ToInt32(GetMember(riftsSystem, "riftId")));
        });

        Server.Temporal.SpawnRift(pos.AddCopy(2, 0, 0), hours: 1);
        Server.Temporal.ClearRifts();
        mutatedNextRiftId = Server.RunOnGameThread(() =>
            Convert.ToInt32(GetMember(Api.ModLoader.GetModSystem("Vintagestory.GameContent.ModSystemRifts")!, "riftId")));
        WorldRestoreResult riftRestore = Server.RestoreSnapshot(
            snapshot,
            new WorldRestoreFilter(ModData: key => key != "rifts") { VerifyStateHash = true });
        Assert.Empty(riftRestore.Mismatches);

        AssertStormState(baselineStorm, Server.RunOnGameThread(() =>
        {
            object system = Api.ModLoader.GetModSystem("Vintagestory.GameContent.SystemTemporalStability")!;
            return StormSystemState(system, GetMember(system, "StormData")!, Api.World.ElapsedMilliseconds);
        }));
        Assert.Equal(mutatedNextRiftId, Server.RunOnGameThread(() =>
            Convert.ToInt32(GetMember(Api.ModLoader.GetModSystem("Vintagestory.GameContent.ModSystemRifts")!, "riftId"))));
        Assert.Empty(Server.RunOnGameThread(() => RiftsById(Api.ModLoader.GetModSystem("Vintagestory.GameContent.ModSystemRifts")!)));
        Assert.Empty(Server.RunOnGameThread(() => PublishedRifts(Api.ModLoader.GetModSystem("Vintagestory.GameContent.ModSystemRifts")!)));

        Server.RestoreSnapshot(snapshot);

        AssertStormState(baselineStorm, Server.RunOnGameThread(() =>
        {
            object system = Api.ModLoader.GetModSystem("Vintagestory.GameContent.SystemTemporalStability")!;
            return StormSystemState(system, GetMember(system, "StormData")!, Api.World.ElapsedMilliseconds);
        }));
        Server.RunOnGameThread(() =>
        {
            object riftsSystem = Api.ModLoader.GetModSystem("Vintagestory.GameContent.ModSystemRifts")!;
            Assert.Equal(baselineRifts, RiftsById(riftsSystem));
            Assert.Equal(baselinePublishedIds, PublishedRifts(riftsSystem).Select(r => r.Id));
            IDictionary restoredById = (IDictionary)GetMember(riftsSystem, "riftsById")!;
            foreach (RiftState rift in PublishedRifts(riftsSystem))
            {
                Assert.Same(restoredById[rift.Id], FindPublishedRift(riftsSystem, rift.Id));
            }
        });

        TemporalRift nextRift = Server.Temporal.SpawnRift(pos.AddCopy(2, 0, 0), hours: 1);
        Assert.Equal(expectedNextRiftId, nextRift.RiftId);
    }

    [ServerScenario]
    public async Task ThePlayerStability_IsRead()
    {
        ServerTestPlayer player = await CreateTestPlayerAsync(PlayerNames.Next());

        Assert.InRange(player.Vitals.TemporalStability ?? -1, 0d, 1d);
    }

    [ServerScenario]
    public async Task TheGear_SetsTheSpawn()
    {
        ServerTestPlayer player = await CreateTestPlayerAsync(PlayerNames.Next());
        player.GiveItem("game:gear-temporal");
        BlockPos at = player.Entity!.Pos.AsBlockPos;

        BotResult result = await Server.Temporal.UseGearAsync(player, ticks: 90, target: at);

        Assert.True(result.Accepted, "The gear use was refused.");
        FuzzyEntityPos spawn = player.Player!.GetSpawnPosition(false);
        Assert.True(Math.Abs(spawn.X - at.X) <= 2 && Math.Abs(spawn.Z - at.Z) <= 2, "The gear did not set the spawn point.");
    }

    [ServerScenario]
    public async Task TheWard_IsRead()
    {
        ServerTestPlayer player = await CreateTestPlayerAsync(PlayerNames.Next());
        BlockPos pos = player.Entity!.Pos.AsBlockPos.AddCopy(2, -1, 0);
        Server.SetBlock(pos, "game:riftward");

        Assert.True(Server.Temporal.SetWard(pos, true), "The ward was not there.");
        Assert.True(Server.Temporal.Ward(pos).On, "The ward did not hold the rifts back.");
    }

    private static Dictionary<string, object?> StormSystemState(object system, object data, long elapsedMilliseconds)
    {
        Dictionary<string, object?> state = StormDataState(data);
        state["modGlitchStrength"] = GetMember(system, "modGlitchStrength");
        state["nobreakSpawns"] = GetMember(system, "nobreakSpawns");
        state["spawnBreakRemainingMilliseconds"] = Math.Max(0, Convert.ToInt64(GetMember(system, "spawnBreakUntilMs")) - elapsedMilliseconds);
        state["rareSpawnsCountByCodeByPlayer"] = DictionaryState((IDictionary)GetMember(system, "rareSpawnsCountByCodeByPlayer")!);
        return state;
    }

    private static Dictionary<string, object?> StormDataState(object data)
    {
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        return data.GetType().GetFields(flags)
            .Where(field => !field.IsStatic)
            .ToDictionary(
                field => field.Name,
                field => field.GetValue(data) is IDictionary dictionary
                    ? DictionaryState(dictionary)
                    : field.GetValue(data));
    }

    private static void AssertStormState(
        Dictionary<string, object?> expected,
        Dictionary<string, object?> actual,
        bool ignoreSpawnBreakCountdown = false)
    {
        Assert.Equal(expected.Keys.Order(), actual.Keys.Order());
        foreach ((string key, object? value) in expected)
        {
            if (key == "spawnBreakRemainingMilliseconds" && ignoreSpawnBreakCountdown) continue;

            if (value is IDictionary expectedDictionary)
            {
                Assert.Equal(
                    DictionaryState(expectedDictionary),
                    DictionaryState((IDictionary)actual[key]!));
            }
            else if (key == "spawnBreakRemainingMilliseconds")
            {
                Assert.InRange(Math.Abs(Convert.ToInt64(value) - Convert.ToInt64(actual[key])), 0, 5_000);
            }
            else
            {
                Assert.Equal(value, actual[key]);
            }
        }
    }

    private static Dictionary<int, RiftState> RiftsById(object system) =>
        DictionaryState((IDictionary)GetMember(system, "riftsById")!).ToDictionary(
            entry => (int)entry.Key,
            entry => RiftStateOf(entry.Value!));

    private static Dictionary<object, object?> DictionaryState(IDictionary dictionary)
    {
        Dictionary<object, object?> state = [];
        IDictionaryEnumerator entries = dictionary.GetEnumerator();
        while (entries.MoveNext())
        {
            state.Add(entries.Key, entries.Value is IDictionary nested ? DictionaryState(nested) : entries.Value);
        }
        return state;
    }

    private static IReadOnlyList<RiftState> PublishedRifts(object system) =>
        ((IEnumerable)GetMember(system, "ServerRifts")!).Cast<object>().Select(RiftStateOf).ToArray();

    private static object FindPublishedRift(object system, int id) =>
        ((IEnumerable)GetMember(system, "ServerRifts")!).Cast<object>()
            .Single(rift => RiftStateOf(rift).Id == id);

    private static RiftState RiftStateOf(object rift)
    {
        Vec3d position = (Vec3d)GetMember(rift, "Position")!;
        return new RiftState(
            (int)GetMember(rift, "RiftId")!,
            (float)GetMember(rift, "Size")!,
            position.X,
            position.Y,
            position.Z,
            (double)GetMember(rift, "SpawnedTotalHours")!,
            (double)GetMember(rift, "DieAtTotalHours")!);
    }

    private static object? GetMember(object target, string name)
    {
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        Type type = target.GetType();
        return type.GetProperty(name, flags)?.GetValue(target) ?? type.GetField(name, flags)?.GetValue(target);
    }

    private static void SetMember(object target, string name, object? value)
    {
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        Type type = target.GetType();
        if (type.GetProperty(name, flags) is { CanWrite: true } property) property.SetValue(target, value);
        else type.GetField(name, flags)!.SetValue(target, value);
    }

    private sealed record RiftState(int Id, float Size, double X, double Y, double Z, double Spawned, double Dies);
}

/// <summary>The next client-server scenario sees the storm and rifts restored by automatic rollback.</summary>
[Collection("Sequential")]
[Trait(PharosTraits.Category, PharosTraits.Live)]
[ServerWorld(Isolation = Isolation.Rollback)]
[WorldConfig("temporalStability", true)]
[WorldConfig("temporalStorms", "sometimes")]
[WorldConfig("temporalRifts", "visible")]
public sealed class LiveTemporalRollbackSyncTests : ClientServerScenarioBase
{
    private static RollbackBaseline? s_baseline;
    private static EmbeddedServerHost? s_previousHost;
    private static HeadlessClient? s_previousClient;

    protected override HeadlessClientOptions ClientOptions => new() { BootMode = ClientBootMode.Engine, Width = 640, Height = 360 };

    [ClientServerScenario]
    public Task First() => ChecksTheRestoredStateThenDirtiesItAsync();

    [ClientServerScenario]
    public Task Second() => ChecksTheRestoredStateThenDirtiesItAsync();

    private async Task ChecksTheRestoredStateThenDirtiesItAsync()
    {
        if (s_previousHost != null)
        {
            Assert.Same(s_previousHost, Server);
            Assert.Same(s_previousClient, Client);
        }
        s_previousHost = Server;
        s_previousClient = Client;

        await Session.StepFramesAsync(2);

        (string Pattern, bool Active, int[] ServerRifts, int NextRiftId) serverState = Server.RunOnGameThread(() =>
        {
            object temporalSystem = Api.ModLoader.GetModSystem("Vintagestory.GameContent.SystemTemporalStability")!;
            object stormData = GetMember(temporalSystem, "StormData")!;
            object riftsSystem = Api.ModLoader.GetModSystem("Vintagestory.GameContent.ModSystemRifts")!;
            return (
                (string)GetMember(stormData, "spawnPatternCode")!,
                (bool)GetMember(stormData, "nowStormActive")!,
                RiftIds((IDictionary)GetMember(riftsSystem, "riftsById")!),
                Convert.ToInt32(GetMember(riftsSystem, "riftId")));
        });
        (string Pattern, bool Active, int[] Rifts) clientState = Client.RunOnClientThread(() =>
        {
            object temporalSystem = Client.Client.api.ModLoader.GetModSystem("Vintagestory.GameContent.SystemTemporalStability")!;
            object stormData = GetMember(temporalSystem, "StormData")!;
            object riftsSystem = Client.Client.api.ModLoader.GetModSystem("Vintagestory.GameContent.ModSystemRifts")!;
            return (
                (string)GetMember(stormData, "spawnPatternCode")!,
                (bool)GetMember(stormData, "nowStormActive")!,
                RiftIds((IDictionary)GetMember(riftsSystem, "riftsById")!));
        });

        s_baseline ??= new RollbackBaseline(serverState.Pattern, serverState.Active, serverState.ServerRifts, serverState.NextRiftId, clientState.Rifts);
        Assert.Equal(s_baseline.Pattern, serverState.Pattern);
        Assert.Equal(s_baseline.Active, serverState.Active);
        Assert.Equal(s_baseline.ServerRifts, serverState.ServerRifts);
        Assert.Equal(s_baseline.NextRiftId, serverState.NextRiftId);
        Assert.Equal(s_baseline.Pattern, clientState.Pattern);
        Assert.Equal(s_baseline.Active, clientState.Active);
        Assert.Equal(s_baseline.ClientRifts, clientState.Rifts);

        Server.RunOnGameThread(() =>
        {
            object temporalSystem = Api.ModLoader.GetModSystem("Vintagestory.GameContent.SystemTemporalStability")!;
            object stormData = GetMember(temporalSystem, "StormData")!;
            SetMember(stormData, "spawnPatternCode", "pharos:rollback-client-probe");
            SetMember(stormData, "nowStormActive", false);
            SetMember(stormData, "nextStormTotalDays", Api.World.Calendar.TotalDays);
            SetMember(stormData, "stormDayNotify", 0);
        });
        await Server.Temporal.StartStormAsync(TemporalStormStrength.Heavy);
        BlockPos clientPosition = Client.RunOnClientThread(() => Client.Client.EntityPlayer.Pos.AsBlockPos.AddCopy(3, 0, 0));
        TemporalRift spawned = Server.Temporal.SpawnRift(clientPosition, hours: 2);
        Server.RunOnGameThread(() => GameMembersForTest.Call(
            Api.ModLoader.GetModSystem("Vintagestory.GameContent.ModSystemRifts")!, "BroadCastRifts", new object?[] { null }));

        await Session.StepFramesAsync(2);
        (string Pattern, bool Active, int[] Rifts) dirtiedClient = Client.RunOnClientThread(() =>
        {
            object temporalSystem = Client.Client.api.ModLoader.GetModSystem("Vintagestory.GameContent.SystemTemporalStability")!;
            object stormData = GetMember(temporalSystem, "StormData")!;
            object riftsSystem = Client.Client.api.ModLoader.GetModSystem("Vintagestory.GameContent.ModSystemRifts")!;
            return (
                (string)GetMember(stormData, "spawnPatternCode")!,
                (bool)GetMember(stormData, "nowStormActive")!,
                RiftIds((IDictionary)GetMember(riftsSystem, "riftsById")!));
        });
        Assert.Equal("pharos:rollback-client-probe", dirtiedClient.Pattern);
        Assert.True(dirtiedClient.Active);
        Assert.Contains(spawned.RiftId, dirtiedClient.Rifts);
    }

    private static int[] RiftIds(IDictionary rifts) => rifts.Keys.Cast<int>().Order().ToArray();

    private static object? GetMember(object target, string name)
    {
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        Type type = target.GetType();
        return type.GetProperty(name, flags)?.GetValue(target) ?? type.GetField(name, flags)?.GetValue(target);
    }

    private static void SetMember(object target, string name, object? value)
    {
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        Type type = target.GetType();
        if (type.GetProperty(name, flags) is { CanWrite: true } property) property.SetValue(target, value);
        else type.GetField(name, flags)!.SetValue(target, value);
    }

    private sealed record RollbackBaseline(string Pattern, bool Active, int[] ServerRifts, int NextRiftId, int[] ClientRifts);

    private static class GameMembersForTest
    {
        public static object? Call(object target, string name, params object?[] args)
        {
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
            MethodInfo method = target.GetType().GetMethods(flags)
                .First(method => method.Name == name && method.GetParameters().Length == args.Length);
            return method.Invoke(target, args);
        }
    }
}
