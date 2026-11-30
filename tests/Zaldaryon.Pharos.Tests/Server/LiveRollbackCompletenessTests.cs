using System.Collections;
using System.Reflection;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Xunit;
using Zaldaryon.Pharos.Assertions;
using Zaldaryon.Pharos.Core;
using Zaldaryon.Pharos.Server;
using Zaldaryon.Pharos.XUnit;

namespace Zaldaryon.Pharos.Tests.Server;

/// <summary>Checks rollback surfaces through the same public helper available to mod tests.</summary>
[Collection("Sequential")]
[Trait(PharosTraits.Category, PharosTraits.Live)]
public class LiveRollbackCompletenessTests : ServerScenarioBase
{
    [ServerScenario]
    public async Task PlayerWorldData_ViewDistanceRestoresWithoutCallingTheRecursiveEngineSetter()
    {
        ServerTestPlayer player = await CreateTestPlayerAsync("RbkViewDistance");
        object worldData = player.Player!.WorldData;
        FieldInfo viewDistance = worldData.GetType().GetField("Viewdistance", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
            ?? throw new MissingFieldException(worldData.GetType().FullName, "Viewdistance");
        int baseline = Server.RunOnGameThread(() => (int)viewDistance.GetValue(worldData)!);

        await PharosAssert.RollsBackCleanly(Server, host => host.RunOnGameThread(() => viewDistance.SetValue(worldData, baseline + 1)));

        int restored = Server.RunOnGameThread(() => (int)viewDistance.GetValue(worldData)!);
        Assert.Equal(baseline, restored);
    }

    [ServerScenario]
    public async Task SecurityGroupsClaimsAndPvp_ReturnToTheirCapturedState()
    {
        ServerTestPlayer owner = await CreateTestPlayerAsync("RbkOwner");
        string suffix = Guid.NewGuid().ToString("N");
        string groupName = "rollback-" + suffix;
        string playerName = "rollback" + suffix[..12];
        BlockPos pos = new((int)Math.Floor(owner.Entity!.Pos.X) + 5, (int)Math.Floor(owner.Entity.Pos.Y), (int)Math.Floor(owner.Entity.Pos.Z) + 5);
        Cuboidi area = new(pos.X, pos.Y, pos.Z, pos.X + 2, pos.Y + 2, pos.Z + 2);
        bool pvp = Server.Pvp.Enabled;
        EnumWhitelistMode whitelistMode = Server.Admin.WhitelistMode;

        await PharosAssert.RollsBackCleanly(Server, host =>
        {
            host.Admin.Ban(playerName, reason: "rollback regression");
            host.Admin.Whitelist(playerName, "rollback regression");
            host.Admin.WhitelistMode = EnumWhitelistMode.On;
            host.Groups.Create(groupName, owner);
            host.LandClaims.Add(owner, area);
            host.Pvp.Enabled = !pvp;
        });

        Assert.Null(Server.Groups.Find(groupName));
        Assert.Empty(Server.LandClaims.At(pos));
        Assert.Null(Server.Admin.BanOf(playerName));
        Assert.False(Server.Admin.IsWhitelisted(playerName));
        Assert.Equal(whitelistMode, Server.Admin.WhitelistMode);
        Assert.Equal(pvp, Server.Pvp.Enabled);
    }

    [ServerScenario]
    public async Task TraderStock_ReturnsToItsCapturedState()
    {
        ServerTestPlayer player = await CreateTestPlayerAsync("RbkTrader");
        player.GiveItem("game:gear-rusty", 20);
        Entity trader = await Server.Entities.SpawnAsync("game:trader-male-artisan-temperate", player.Entity!.Pos.XYZ.AddCopy(2, 0, 0));
        Server.Ticks(5);
        TradeStockEntry[] baseline = Server.Trade.Of(trader, player).Selling.ToArray();
        TradeStockEntry stock = baseline.First(entry => entry.Stock > 0);
        Assert.True(Server.RunOnGameThread(() => ((IServerWorldAccessor)Api!.World).LoadedEntities.ContainsKey(trader.EntityId)));

        await PharosAssert.RollsBackCleanly(Server, async host =>
        {
            TradeResult trade = await host.Trade.TradeAsync(player, trader, [stock.Code]);
            Assert.Equal("Success", trade.Result);
            Assert.Equal(stock.Stock - 1, host.Trade.Of(trader, player).Selling.First(entry => entry.Code == stock.Code).Stock);
        });

        Entity? restored = Server.RunOnGameThread(() => Api!.World.GetEntityById(trader.EntityId));
        Assert.NotNull(restored);
        TraderView restoredView = Server.Trade.Of(restored, player);
        string inventory = Server.RunOnGameThread(() =>
        {
            object traderInventory = Get(restored!, "Inventory")!;
            Array slots = (Array)Get(traderInventory, "SellingSlots")!;
            string state = string.Join(",", slots.Cast<object>().Take(5).Select(slot => Get(slot, "TradeItem") is { } item
                ? $"{Get(item, "Stock")}:{Get(item, "Stack")}" : "empty"));
            return $"{restored!.GetType().FullName} inventory={traderInventory.GetType().FullName} loaded={((IServerWorldAccessor)Api!.World).LoadedEntities.ContainsKey(restored.EntityId)} slots={state}";
        });
        Assert.True(baseline.SequenceEqual(restoredView.Selling), inventory);
    }

    [ServerScenario]
    public async Task MiniDimensionChunks_ReturnToTheirCapturedState()
    {
        (IMiniDimension Dimension, BlockPos Position, string BaselineCode, int DirtyBlockId) baseline = Server.RunOnGameThread(() =>
        {
            IMiniDimension dimension = Api!.World.BlockAccessor.CreateMiniDimension(new Vec3d(0, 0, 0));
            const int subDimensionId = 321;
            dimension.SetSubDimensionId(subDimensionId);
            Server.Server.GetType().GetMethod("SetMiniDimension", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!
                .Invoke(Server.Server, [dimension, subDimensionId]);
            BlockPos pos = new(1, 1, 1);
            Block stone = Api!.World.GetBlock(new AssetLocation("game:rock-granite"))
                ?? throw new InvalidOperationException("The granite rock block is not loaded.");
            Block dirty = Api.World.Blocks.First(block => block is { Id: > 0 } && block.Id != stone.Id);
            dimension.SetBlock(stone.Id, pos);
            return (dimension, pos, stone.Code.ToString(), dirty.Id);
        });

        await PharosAssert.RollsBackCleanly(Server, host => host.RunOnGameThread(() => baseline.Dimension.SetBlock(baseline.DirtyBlockId, baseline.Position)));

        string restored = Server.RunOnGameThread(() => baseline.Dimension.GetBlock(baseline.Position).Code.ToString());
        Assert.Equal(baseline.BaselineCode, restored);
    }

    [ServerScenario]
    public async Task SurvivalCachesAndMechanicalNetworks_ReturnToTheirCapturedState()
    {
        ServerTestPlayer owner = await CreateTestPlayerAsync("RbkCache");
        string uid = owner.Player!.PlayerUID;
        BlockPos fishPos = new((int)Math.Floor(owner.Entity!.Pos.X) + 20, (int)Math.Floor(owner.Entity.Pos.Y), (int)Math.Floor(owner.Entity.Pos.Z) + 20);
        string token = Guid.NewGuid().ToString("N");
        ChannelState channel = new();
        using IDisposable registration = RollbackStateParticipants.Register((ICoreAPI)Server.Api, channel);

        (object mechanical, IDictionary networks, object baselineNetwork, long baselineId, HashSet<long> baselineIds) = Server.RunOnGameThread(() =>
        {
            object system = FindSystem("Vintagestory.GameContent.Mechanics.MechanicalPowerMod");
            object data = Get(system, "data")!;
            IDictionary liveNetworks = (IDictionary)Get(data, "networksById")!;
            HashSet<long> ids = liveNetworks.Keys.Cast<object>().Select(Convert.ToInt64).ToHashSet();
            long id = Convert.ToInt64(Get(data, "nextNetworkId"));
            Type networkType = liveNetworks.GetType().GetGenericArguments()[1];
            object baseline = Activator.CreateInstance(networkType, system, id)!;
            Set(baseline, "Speed", 1.25f);
            Set(baseline, "AngleRad", 2.5f);
            Set(baseline, "NetworkTorque", 3.5f);
            liveNetworks.Add(id, baseline);
            Set(data, "nextNetworkId", id + 1);
            ids.Add(id);
            return (system, liveNetworks, baseline, id, ids);
        });

        await PharosAssert.RollsBackCleanly(Server, host => host.RunOnGameThread(() =>
        {
            channel.Value = "dirty";
            object fish = FindSystem("Vintagestory.GameContent.ModSystemFishDepletion");
            Call(fish, "AddHarvest", fishPos, 7);

            object ownership = FindSystem("Vintagestory.GameContent.ModSystemEntityOwnership");
            IDictionary owners = (IDictionary)Get(ownership, "OwnerShipsByPlayerUid")!;
            Type groupsType = owners.GetType().GetGenericArguments()[1];
            IDictionary groups = (IDictionary)Activator.CreateInstance(groupsType)!;
            Type ownershipType = groupsType.GetGenericArguments()[1];
            object owned = Activator.CreateInstance(ownershipType)!;
            Set(owned, "EntityId", 123456L);
            Set(owned, "Name", "rollback dirty");
            groups.Add("test-" + token, owned);
            owners.Add(uid, groups);

            object journalSystem = FindSystem("Vintagestory.GameContent.ModJournal");
            IDictionary journals = (IDictionary)Get(journalSystem, "journalsByPlayerUid")!;
            Type journalType = journals.GetType().GetGenericArguments()[1];
            object journal = Activator.CreateInstance(journalType)!;
            IList entries = (IList)Get(journal, "Entries")!;
            Type entryType = entries.GetType().GetGenericArguments()[0];
            object entry = Activator.CreateInstance(entryType)!;
            Set(entry, "EntryId", 0);
            Set(entry, "LoreCode", "test:" + token);
            Set(entry, "Title", "rollback dirty");
            entries.Add(entry);
            journals.Add(uid, journal);

            Type networkType = baselineNetwork.GetType();
            Set(baselineNetwork, "Speed", 9.5f);
            Set(baselineNetwork, "AngleRad", 11.5f);
            Set(baselineNetwork, "NetworkTorque", 13.5f);
            object data = Get(mechanical, "data")!;
            long rogueId = Convert.ToInt64(Get(data, "nextNetworkId"));
            object rogue = Activator.CreateInstance(networkType, mechanical, rogueId)!;
            networks.Add(rogueId, rogue);
            Set(data, "nextNetworkId", rogueId + 1);
        }));

        Server.RunOnGameThread(() =>
        {
            object fish = FindSystem("Vintagestory.GameContent.ModSystemFishDepletion");
            Assert.Equal(0f, Convert.ToSingle(Call(fish, "GetHarvestAmount", fishPos)));
            object ownership = FindSystem("Vintagestory.GameContent.ModSystemEntityOwnership");
            Assert.Empty((IDictionary)Get(ownership, "OwnerShipsByPlayerUid")!);
            object journalSystem = FindSystem("Vintagestory.GameContent.ModJournal");
            Assert.Empty((IDictionary)Get(journalSystem, "journalsByPlayerUid")!);
            Assert.True(baselineIds.SetEquals(networks.Keys.Cast<object>().Select(Convert.ToInt64)));
            Assert.Equal(1.25f, Get(baselineNetwork, "Speed"));
            Assert.Equal(2.5f, Get(baselineNetwork, "AngleRad"));
            Assert.Equal(3.5f, Get(baselineNetwork, "NetworkTorque"));
            Assert.Equal(baselineId, Convert.ToInt64(Get(baselineNetwork, "networkId")));
            Assert.Equal("baseline", channel.Value);
        });
    }

    [ServerScenario]
    public async Task StrictHashVerification_ExcludesFilteredSurvivalCaches()
    {
        await CreateTestPlayerAsync("RbkFilteredCache");
        string uid = "pharos-filtered-" + Guid.NewGuid().ToString("N");
        WorldSnapshot snapshot = Server.TakeSnapshot();

        Server.RunOnGameThread(() =>
        {
            object ownership = FindSystem("Vintagestory.GameContent.ModSystemEntityOwnership");
            IDictionary owners = (IDictionary)Get(ownership, "OwnerShipsByPlayerUid")!;
            Type groupsType = owners.GetType().GetGenericArguments()[1];
            Type ownershipType = groupsType.GetGenericArguments()[1];
            IDictionary groups = (IDictionary)Activator.CreateInstance(groupsType)!;
            object owned = Activator.CreateInstance(ownershipType)!;
            Set(owned, "EntityId", 987654L);
            Set(owned, "Name", "filtered rollback state");
            groups.Add("group-" + uid, owned);
            owners.Add(uid, groups);
        });

        WorldRestoreResult result = Server.RestoreSnapshot(
            snapshot,
            new WorldRestoreFilter(ModData: key => key != "entityownership") { VerifyStateHash = true });

        Assert.Empty(result.Mismatches);
        Server.RunOnGameThread(() =>
        {
            object ownership = FindSystem("Vintagestory.GameContent.ModSystemEntityOwnership");
            IDictionary owners = (IDictionary)Get(ownership, "OwnerShipsByPlayerUid")!;
            Assert.True(owners.Contains(uid), "The filtered ownership cache was not preserved.");
        });
        Server.RestoreSnapshot(snapshot);
    }

    private object FindSystem(string typeName)
    {
        Type type = AppDomain.CurrentDomain.GetAssemblies()
            .Select(assembly => assembly.GetType(typeName, throwOnError: false))
            .First(found => found != null)!;
        MethodInfo get = typeof(Vintagestory.API.Common.IModLoader).GetMethods()
            .Single(method => method.Name == "GetModSystem" && method.IsGenericMethodDefinition);
        return get.MakeGenericMethod(type).Invoke(Api!.ModLoader, [false])!;
    }

    private static object? Get(object target, string name)
    {
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        for (Type? type = target.GetType(); type != null; type = type.BaseType)
        {
            if (type.GetField(name, flags | BindingFlags.DeclaredOnly) is { } field) return field.GetValue(target);
            if (type.GetProperty(name, flags | BindingFlags.DeclaredOnly) is { } property) return property.GetValue(target);
        }

        throw new MissingMemberException(target.GetType().FullName, name);
    }

    private static void Set(object target, string name, object? value)
    {
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        for (Type? type = target.GetType(); type != null; type = type.BaseType)
        {
            if (type.GetField(name, flags | BindingFlags.DeclaredOnly) is { } field)
            {
                field.SetValue(target, value);
                return;
            }

            if (type.GetProperty(name, flags | BindingFlags.DeclaredOnly) is { CanWrite: true } property)
            {
                property.SetValue(target, value);
                return;
            }
        }

        throw new MissingMemberException(target.GetType().FullName, name);
    }

    private static object? Call(object target, string name, params object?[] args)
    {
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        MethodInfo method = target.GetType().GetMethods(flags)
            .First(candidate => candidate.Name == name && candidate.GetParameters().Length == args.Length
                && candidate.GetParameters().Zip(args).All(pair => pair.Second == null || pair.First.ParameterType.IsInstanceOfType(pair.Second)));
        return method.Invoke(target, args);
    }

    private sealed class ChannelState : IRollbackStateParticipant
    {
        public string Name => "test:server-channel-state";
        public string Value { get; set; } = "baseline";
        public object Capture(ICoreAPI api) => Value;
        public void Restore(ICoreAPI api, object? snapshot) => Value = (string)snapshot!;
        public string StateHash(ICoreAPI api) => Value;
    }
}
