using System.Collections;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using Newtonsoft.Json;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.API.Util;
using Vintagestory.Common.Database;
using Vintagestory.Server;

namespace Zaldaryon.Pharos.Server;

/// <summary>Snapshots state that the save-game bytes do not update in already-running game systems.</summary>
internal sealed class RollbackRuntimeState
{
    private static readonly BindingFlags Flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    private readonly IReadOnlyDictionary<string, string> _playerData;
    private readonly IReadOnlyDictionary<string, string> _playerDataHashes;
    private readonly IReadOnlyDictionary<string, byte[]?> _playerDataFiles;
    private readonly IReadOnlyList<SystemState> _systems;
    private readonly LandClaimDriver.LandClaimBaseline _claims;
    private readonly string _claimsHash;
    private readonly PvpDriver.Baseline _pvp;
    private readonly ReinforcementDriver.Baseline _reinforcements;
    private readonly ClimateDriver.Baseline _climate;
    private readonly MechanicalNetworkSnapshot? _mechanical;
    private readonly TraderInventorySnapshot _traders;
    private readonly MiniDimensionSnapshot _miniDimensions;

    private RollbackRuntimeState(
        IReadOnlyDictionary<string, string> playerData,
        IReadOnlyDictionary<string, string> playerDataHashes,
        IReadOnlyDictionary<string, byte[]?> playerDataFiles,
        IReadOnlyList<SystemState> systems,
        LandClaimDriver.LandClaimBaseline claims,
        string claimsHash,
        PvpDriver.Baseline pvp,
        ReinforcementDriver.Baseline reinforcements,
        ClimateDriver.Baseline climate,
        MechanicalNetworkSnapshot? mechanical,
        TraderInventorySnapshot traders,
        MiniDimensionSnapshot miniDimensions)
    {
        _playerData = playerData;
        _playerDataHashes = playerDataHashes;
        _playerDataFiles = playerDataFiles;
        _systems = systems;
        _claims = claims;
        _claimsHash = claimsHash;
        _pvp = pvp;
        _reinforcements = reinforcements;
        _climate = climate;
        _mechanical = mechanical;
        _traders = traders;
        _miniDimensions = miniDimensions;
    }

    public string StateHashFor(WorldRestoreFilter? filter) => Hash(string.Join("\n", [
        string.Join("\n", _playerDataHashes.OrderBy(item => item.Key, StringComparer.Ordinal).Select(item => item.Key + ":" + item.Value)),
        string.Join("\n", _playerDataFiles.OrderBy(item => item.Key, StringComparer.Ordinal).Select(item => item.Key + ":" + (item.Value == null ? "missing" : Hash(Convert.ToBase64String(item.Value))))),
        string.Join("\n", _systems
            .Where(item => filter == null || item.ModDataKeys.All(filter.RestoresModData))
            .OrderBy(item => item.Name, StringComparer.Ordinal)
            .Select(item => item.Name + ":" + item.BeforeHash)),
        "claims:" + _claimsHash,
        "pvp:" + _pvp.Fingerprint,
        "reinforcements:" + Hash(_reinforcements.Fingerprint),
        "climate:" + Hash(_climate.Fingerprint),
        "mechanical:" + (_mechanical?.StateHash ?? "not-loaded"),
        "traders:" + _traders.StateHash,
        "mini-dimensions:" + _miniDimensions.StateHash,
    ]));

    public static RollbackRuntimeState Capture(EmbeddedServerHost host)
    {
        ServerMain server = host.Server;
        Dictionary<string, string> playerData = [];
        Dictionary<string, string> hashes = [];
        foreach (string name in new[] { "BannedPlayers", "WhitelistedPlayers", "PlayerGroupsById", "playerDataDirty", "playerGroupsDirty", "bannedListDirty", "whiteListDirty" })
        {
            object? value = Member(server.PlayerDataManager, name);
            string json = JsonConvert.SerializeObject(value, Formatting.None);
            playerData.Add(name, json);
            hashes.Add(name, Hash(json));
        }

        Dictionary<string, byte[]?> playerDataFiles = new(StringComparer.Ordinal);
        foreach (string name in new[] { "playersbanned.json", "playerswhitelisted.json", "playergroups.json" })
        {
            string path = Path.Combine(GamePaths.PlayerData, name);
            playerDataFiles.Add(name, File.Exists(path) ? File.ReadAllBytes(path) : null);
        }

        ICoreServerAPI api = (ICoreServerAPI)server.Api;
        List<SystemState> systems = [];
        AddSystem(systems, api, "survival/entity-ownership", "Vintagestory.GameContent.ModSystemEntityOwnership", ["OwnerShipsByPlayerUid"], "Event_SaveGameLoaded", "entityownership");
        AddSystem(systems, api, "survival/fish-depletion", "Vintagestory.GameContent.ModSystemFishDepletion", ["harvestedLocations"], "Event_SaveGameLoaded", "harvestedFishLocations");
        AddSystem(systems, api, "survival/journal", "Vintagestory.GameContent.ModJournal", ["journalsByPlayerUid", "loreDiscoveryiesByPlayerUid"], "OnSaveGameLoaded", "journalItemsByPlayerUid", "loreDiscoveriesByPlayerUid");
        AddSystem(systems, api, "survival/teleporter-locations", "Vintagestory.GameContent.TeleporterManager", ["Locations"], "OnLoadGame", "tpLocations");
        return new RollbackRuntimeState(
            playerData,
            hashes,
            playerDataFiles,
            systems,
            host.LandClaims.Capture(),
            ClaimsHash(host),
            host.Pvp.Capture(),
            host.Reinforcement.Capture(),
            host.Climate.Capture(),
            MechanicalNetworkSnapshot.Capture((ICoreServerAPI)server.Api),
            TraderInventorySnapshot.Capture(server),
            MiniDimensionSnapshot.Capture(server));
    }

    public void PrepareWorldRestore(EmbeddedServerHost host) => _mechanical?.Prepare(host);

    public void FinishWorldRestore(EmbeddedServerHost host) => _mechanical?.Finish(host);

    public IReadOnlyList<RollbackParticipantResult> Restore(EmbeddedServerHost host, WorldRestoreFilter filter)
    {
        ServerMain server = host.Server;
        foreach ((string name, string json) in _playerData)
        {
            FieldInfo field = FindField(server.PlayerDataManager.GetType(), name);
            object? value = JsonConvert.DeserializeObject(json, field.FieldType);
            field.SetValue(server.PlayerDataManager, value);
        }

        foreach ((string name, byte[]? bytes) in _playerDataFiles)
        {
            string path = Path.Combine(GamePaths.PlayerData, name);
            if (bytes == null)
            {
                if (File.Exists(path)) File.Delete(path);
            }
            else if (!File.Exists(path) || !File.ReadAllBytes(path).AsSpan().SequenceEqual(bytes))
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllBytes(path, bytes);
            }
        }

        RebuildOnlineGroupMembers(server);
        List<RollbackParticipantResult> results = [];
        _claims.Restore();
        string claimsAfter = ClaimsHash(host);
        results.Add(new RollbackParticipantResult("claims", claimsAfter == _claimsHash ? "restored" : "mismatch", _claimsHash, claimsAfter));
        _pvp.Restore();
        string pvpAfter = host.Pvp.Enabled ? "enabled" : "disabled";
        results.Add(new RollbackParticipantResult("pvp", pvpAfter == _pvp.Fingerprint ? "restored" : "mismatch", Hash(_pvp.Fingerprint), Hash(pvpAfter)));
        _reinforcements.Restore();
        string reinforcementAfter = host.Reinforcement.Fingerprint();
        results.Add(new RollbackParticipantResult("reinforcements", reinforcementAfter == _reinforcements.Fingerprint ? "restored" : "mismatch", Hash(_reinforcements.Fingerprint), Hash(reinforcementAfter)));
        _climate.Restore();
        string climateAfter = host.Climate.Fingerprint();
        results.Add(new RollbackParticipantResult("climate", climateAfter == _climate.Fingerprint ? "restored" : "mismatch", Hash(_climate.Fingerprint), Hash(climateAfter)));
        if (_mechanical != null) results.Add(_mechanical.Verify((ICoreServerAPI)server.Api));
        results.AddRange(_traders.RestoreAndVerify(server));
        results.AddRange(_miniDimensions.RestoreAndVerify(server));
        foreach (SystemState state in _systems)
        {
            string? blockedKey = state.ModDataKeys.FirstOrDefault(key => !filter.RestoresModData(key));
            if (blockedKey != null)
            {
                results.Add(new RollbackParticipantResult(state.Name, "skipped", state.BeforeHash, null, $"filtered by mod-data key {blockedKey}"));
                continue;
            }

            object? system = FindSystem((ICoreServerAPI)server.Api, state.TypeName);
            if (system == null)
            {
                results.Add(new RollbackParticipantResult(state.Name, "skipped", state.BeforeHash, null, "system is not loaded"));
                continue;
            }

            GameMembers.Call(system, state.ReloadMethod);
            foreach ((string fieldName, byte[]? saved) in state.FieldStates)
            {
                FieldInfo field = FindField(system.GetType(), fieldName);
                field.SetValue(system, saved == null ? null : Deserialize(field.FieldType, saved));
            }
            if (state.Name == "survival/entity-ownership") SyncOwnership(server, system);
            if (state.Name == "survival/journal") SyncJournals(server, system);
            if (state.Name == "survival/teleporter-locations") SyncTeleporters(server, system);

            string after = HashSystemFields(system, state.Fields);
            results.Add(new RollbackParticipantResult(state.Name, after == state.BeforeHash ? "restored" : "mismatch", state.BeforeHash, after));
        }

        foreach ((string name, string before) in _playerDataHashes)
        {
            object? value = Member(server.PlayerDataManager, name);
            string after = Hash(JsonConvert.SerializeObject(value, Formatting.None));
            results.Add(new RollbackParticipantResult("player-data/" + name, after == before ? "restored" : "mismatch", before, after));
        }

        string beforeFiles = Hash(string.Join("\n", _playerDataFiles.OrderBy(item => item.Key, StringComparer.Ordinal).Select(item => item.Key + ":" + (item.Value == null ? "missing" : Hash(Convert.ToBase64String(item.Value))))));
        string afterFiles = Hash(string.Join("\n", _playerDataFiles.Keys.Order(StringComparer.Ordinal).Select(name =>
        {
            string path = Path.Combine(GamePaths.PlayerData, name);
            return name + ":" + (File.Exists(path) ? Hash(Convert.ToBase64String(File.ReadAllBytes(path))) : "missing");
        })));
        results.Add(new RollbackParticipantResult("player-data/files", afterFiles == beforeFiles ? "restored" : "mismatch", beforeFiles, afterFiles));

        return results;
    }

    private static void AddSystem(
        ICollection<SystemState> states,
        ICoreServerAPI api,
        string name,
        string typeName,
        string[] fields,
        string reloadMethod,
        params string[] modDataKeys)
    {
        object? system = FindSystem(api, typeName);
        if (system == null) return;
        Dictionary<string, byte[]?> saved = fields.ToDictionary(
            fieldName => fieldName,
            fieldName =>
            {
                FieldInfo field = FindField(system.GetType(), fieldName);
                object? value = field.GetValue(system);
                return value == null ? null : Serialize(field.FieldType, value);
            },
            StringComparer.Ordinal);
        states.Add(new SystemState(name, typeName, fields, reloadMethod, modDataKeys, saved, HashSystemFields(system, fields)));
    }

    private static string HashSystemFields(object system, IReadOnlyList<string> fields)
    {
        StringBuilder value = new();
        foreach (string fieldName in fields.Order(StringComparer.Ordinal))
        {
            FieldInfo field = FindField(system.GetType(), fieldName);
            object? state = field.GetValue(system);
            byte[] bytes = state == null ? [] : Serialize(field.FieldType, state);
            value.Append(fieldName).Append(':').Append(Convert.ToHexString(SHA256.HashData(bytes))).Append('\n');
        }

        return Hash(value.ToString());
    }

    private static byte[] Serialize(Type type, object value)
    {
        MethodInfo method = typeof(SerializerUtil).GetMethods(BindingFlags.Public | BindingFlags.Static)
            .Single(candidate => candidate.Name == nameof(SerializerUtil.Serialize) && candidate.IsGenericMethodDefinition && candidate.GetParameters().Length == 1)
            .MakeGenericMethod(type);
        try
        {
            return (byte[])method.Invoke(null, [value])!;
        }
        catch (TargetInvocationException ex) when (ex.InnerException != null)
        {
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(ex.InnerException).Throw();
            throw;
        }
    }

    private static object? Deserialize(Type type, byte[] bytes)
    {
        MethodInfo method = typeof(SerializerUtil).GetMethods(BindingFlags.Public | BindingFlags.Static)
            .Single(candidate => candidate.Name == nameof(SerializerUtil.Deserialize)
                && candidate.IsGenericMethodDefinition
                && candidate.GetParameters() is [{ ParameterType: var parameterType }]
                && parameterType == typeof(byte[]))
            .MakeGenericMethod(type);
        try
        {
            return method.Invoke(null, [bytes]);
        }
        catch (TargetInvocationException ex) when (ex.InnerException != null)
        {
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(ex.InnerException).Throw();
            throw;
        }
    }

    private static object? FindSystem(ICoreServerAPI api, string typeName)
    {
        Type? type = AppDomain.CurrentDomain.GetAssemblies()
            .Select(assembly => assembly.GetType(typeName, throwOnError: false))
            .FirstOrDefault(found => found != null);
        if (type == null) return null;
        MethodInfo get = typeof(IModLoader).GetMethods()
            .Single(method => method.Name == "GetModSystem" && method.IsGenericMethodDefinition);
        return get.MakeGenericMethod(type).Invoke(api.ModLoader, [false]);
    }

    private static object? Member(object target, string name)
    {
        FieldInfo? field = FindFieldOrNull(target.GetType(), name);
        if (field != null) return field.GetValue(target);
        PropertyInfo? property = target.GetType().GetProperty(name, Flags);
        if (property != null) return property.GetValue(target);
        throw new MissingMemberException(target.GetType().FullName, name);
    }

    private static object? TryMember(object target, string name)
    {
        FieldInfo? field = FindFieldOrNull(target.GetType(), name);
        if (field != null) return field.GetValue(target);
        PropertyInfo? property = target.GetType().GetProperty(name, Flags);
        return property?.GetValue(target);
    }

    private static void SetMember(object target, string name, object? value)
    {
        FieldInfo? field = FindFieldOrNull(target.GetType(), name);
        if (field != null)
        {
            field.SetValue(target, value);
            return;
        }

        PropertyInfo? property = target.GetType().GetProperty(name, Flags);
        if (property?.CanWrite == true)
        {
            property.SetValue(target, value);
            return;
        }

        throw new MissingMemberException(target.GetType().FullName, name);
    }

    private static FieldInfo FindField(Type type, string name) => FindFieldOrNull(type, name)
        ?? throw new MissingFieldException(type.FullName, name);

    private static FieldInfo? FindFieldOrNull(Type type, string name)
    {
        for (Type? current = type; current != null; current = current.BaseType)
        {
            if (current.GetField(name, Flags | BindingFlags.DeclaredOnly) is { } field) return field;
        }

        return null;
    }

    private static void RebuildOnlineGroupMembers(ServerMain server)
    {
        if (Member(server.PlayerDataManager, "PlayerGroupsById") is not IDictionary groups) return;
        foreach (object? group in groups.Values)
        {
            if (group == null || GameMembers.TryGet(group, "OnlinePlayers") is not IList online) continue;
            online.Clear();
            int uid = Convert.ToInt32(GameMembers.Get(group, "Uid"));
            foreach (ConnectedClient client in server.Clients.Values)
            {
                if (client.Player is not { } player) continue;
                object? memberships = GameMembers.Get(player.ServerData, "PlayerGroupMemberships");
                if (memberships is IDictionary dictionary && dictionary.Contains(uid)) online.Add(player);
            }
        }
    }

    private static void SyncOwnership(ServerMain server, object system)
    {
        object? channel = GameMembers.TryGet(system, "serverNetworkChannel");
        if (channel == null) return;
        Type? packetType = system.GetType().Assembly.GetType("Vintagestory.GameContent.EntityOwnershipPacket", throwOnError: false);
        if (packetType == null) return;
        foreach (ConnectedClient client in server.Clients.Values)
        {
            if (client.Player is not { } player) continue;
            object packet = Activator.CreateInstance(packetType)!;
            IDictionary? byPlayer = GameMembers.TryGet(system, "OwnerShipsByPlayerUid") as IDictionary;
            if (byPlayer?.Contains(player.PlayerUID) == true)
            {
                object? map = byPlayer[player.PlayerUID];
                packetType.GetField("OwnerShipByGroup", Flags)?.SetValue(packet, map);
            }
            Send(channel, packetType, packet, player);
        }
    }

    private static void SyncTeleporters(ServerMain server, object system)
    {
        // The native block entity retains a reference into the manager's location dictionary.
        // Rebind it after restoring the manager; serialized block entities contain names only.
        var locations = (IDictionary)GameMembers.Get(system, "Locations")!;
        foreach (DictionaryEntry entry in locations)
        {
            if (entry.Key is not BlockPos pos) continue;
            BlockEntity? be = server.Api.World.BlockAccessor.GetBlockEntity(pos);
            if (be?.GetType().FullName == "Vintagestory.GameContent.BlockEntityTeleporter")
                GameMembers.Set(be, "tpLocation", entry.Value);
        }
    }

    private static void SyncJournals(ServerMain server, object system)
    {
        object? channel = GameMembers.TryGet(system, "serverChannel");
        if (channel == null) return;
        Type? journalType = system.GetType().Assembly.GetType("Vintagestory.GameContent.Journal", throwOnError: false);
        if (journalType == null) return;
        IDictionary? journals = GameMembers.TryGet(system, "journalsByPlayerUid") as IDictionary;
        foreach (ConnectedClient client in server.Clients.Values)
        {
            if (client.Player is not { } player) continue;
            object journal = journals?.Contains(player.PlayerUID) == true
                ? journals[player.PlayerUID]!
                : Activator.CreateInstance(journalType)!;
            Send(channel, journalType, journal, player);
        }
    }

    private static void Send(object channel, Type packetType, object packet, IServerPlayer player)
    {
        MethodInfo send = channel.GetType().GetMethods(Flags)
            .Single(method => method.Name == "SendPacket" && method.IsGenericMethodDefinition && method.GetParameters().Length == 2)
            .MakeGenericMethod(packetType);
        send.Invoke(channel, [packet, new[] { player }]);
    }

    private static string Hash(string value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));

    private static string ClaimsHash(EmbeddedServerHost host) => Hash(JsonConvert.SerializeObject(host.LandClaims.All, Formatting.None));

    private sealed record SystemState(
        string Name,
        string TypeName,
        string[] Fields,
        string ReloadMethod,
        string[] ModDataKeys,
        IReadOnlyDictionary<string, byte[]?> FieldStates,
        string BeforeHash);

    private sealed class TraderInventorySnapshot
    {
        private const string TradingHumanoid = "Vintagestory.GameContent.EntityTradingHumanoid";
        private readonly IReadOnlyDictionary<long, byte[]> _inventories;

        private TraderInventorySnapshot(IReadOnlyDictionary<long, byte[]> inventories) => _inventories = inventories;

        public string StateHash => Fingerprint(_inventories);

        public static TraderInventorySnapshot Capture(ServerMain server) => new(CaptureInventories(server));

        public IReadOnlyList<RollbackParticipantResult> RestoreAndVerify(ServerMain server)
        {
            foreach ((long id, byte[] bytes) in _inventories)
            {
                Entity entity = server.GetEntityById(id)
                    ?? throw new InvalidOperationException($"Trader entity {id} was not present after the chunk restore.");
                object inventory = Member(entity, "Inventory")
                    ?? throw new InvalidOperationException($"Trader entity {id} has no inventory after the chunk restore.");
                TreeAttribute tree = TreeAttribute.CreateFromBytes(bytes);
                GameMembers.Call(inventory, "FromTreeAttributes", tree);
                entity.WatchedAttributes.SetAttribute("traderInventory", tree);
                ICoreServerAPI api = (ICoreServerAPI)server.Api;
                ResolveInventoryStacks(inventory, api.World);
                if (api.WorldManager.GetChunk(entity.Pos.AsBlockPos) is { } chunk) chunk.MarkModified();
                api.Network.BroadcastEntityPacket(id, 1234, bytes);
            }

            Dictionary<long, byte[]> after = CaptureInventories(server);
            List<RollbackParticipantResult> results = [];
            foreach (long id in _inventories.Keys.Union(after.Keys).Order())
            {
                _inventories.TryGetValue(id, out byte[]? beforeBytes);
                after.TryGetValue(id, out byte[]? afterBytes);
                string? before = beforeBytes == null ? null : Hash(Convert.ToBase64String(beforeBytes));
                string? current = afterBytes == null ? null : Hash(Convert.ToBase64String(afterBytes));
                results.Add(new RollbackParticipantResult($"trader-inventory/{id}", before == current ? "restored" : "mismatch", before, current));
            }

            return results;
        }

        private static Dictionary<long, byte[]> CaptureInventories(ServerMain server)
        {
            Dictionary<long, byte[]> inventories = [];
            foreach (Entity entity in ((IServerWorldAccessor)server).LoadedEntities.Values)
            {
                if (!IsTradingHumanoid(entity)) continue;
                if (Member(entity, "Inventory") is not { } inventory) continue;
                TreeAttribute tree = new();
                GameMembers.Call(inventory, "ToTreeAttributes", tree);
                inventories[entity.EntityId] = tree.ToBytes();
            }

            return inventories;
        }

        private static bool IsTradingHumanoid(Entity entity)
        {
            for (Type? type = entity.GetType(); type != null; type = type.BaseType)
            {
                if (string.Equals(type.FullName, TradingHumanoid, StringComparison.Ordinal)) return true;
            }

            return false;
        }

        private static void ResolveInventoryStacks(object inventory, IWorldAccessor world)
        {
            if (Member(inventory, "slots") is not IEnumerable slots) return;
            foreach (object? slot in slots)
            {
                if (slot == null) continue;
                if (TryMember(slot, "Itemstack") is ItemStack itemStack) itemStack.ResolveBlockOrItem(world);
                if (TryMember(slot, "TradeItem") is { } tradeItem && TryMember(tradeItem, "Stack") is ItemStack tradeStack)
                {
                    tradeStack.ResolveBlockOrItem(world);
                }
            }
        }

        private static string Fingerprint(IReadOnlyDictionary<long, byte[]> inventories) => Hash(string.Join("\n", inventories.OrderBy(item => item.Key)
            .Select(item => item.Key.ToString(System.Globalization.CultureInfo.InvariantCulture) + ":" + Hash(Convert.ToBase64String(item.Value)))));
    }

    internal static void DiscardCreatedMiniDimension(ServerMain server, int id) =>
        MiniDimensionSnapshot.Discard(server, id);

    private sealed class MiniDimensionSnapshot
    {
        private readonly IReadOnlyDictionary<int, MiniDimensionState> _dimensions;
        private readonly int _allocated;

        private MiniDimensionSnapshot(IReadOnlyDictionary<int, MiniDimensionState> dimensions, int allocated) => (_dimensions, _allocated) = (dimensions, allocated);

        public string StateHash => Hash(_allocated.ToString(System.Globalization.CultureInfo.InvariantCulture) + ":" + Fingerprint(_dimensions));

        public static MiniDimensionSnapshot Capture(ServerMain server)
        {
            if (Member(server, "LoadedMiniDimensions") is not IDictionary dimensions) return new MiniDimensionSnapshot(new Dictionary<int, MiniDimensionState>(), ((SaveGame)((ICoreServerAPI)server.Api).WorldManager.SaveGame).MiniDimensionsCreated);
            Dictionary<int, MiniDimensionState> captured = [];
            foreach (DictionaryEntry item in Entries(dimensions))
            {
                if (item.Key == null || item.Value is not IMiniDimension dimension) continue;
                captured[Convert.ToInt32(item.Key)] = MiniDimensionState.Capture(dimension);
            }

            return new MiniDimensionSnapshot(captured, ((SaveGame)((ICoreServerAPI)server.Api).WorldManager.SaveGame).MiniDimensionsCreated);
        }

        public IReadOnlyList<RollbackParticipantResult> RestoreAndVerify(ServerMain server)
        {
            IDictionary live = (IDictionary)Member(server, "LoadedMiniDimensions")!;
            HashSet<int> baselineIds = _dimensions.Keys.ToHashSet();
            foreach (int id in Entries(live).Where(item => item.Key != null && !baselineIds.Contains(Convert.ToInt32(item.Key)))
                .Select(item => Convert.ToInt32(item.Key)).ToArray())
                Discard(server, id);

            foreach ((int id, MiniDimensionState state) in _dimensions.OrderBy(pair => pair.Key))
            {
                live[id] = state.Dimension;
                state.Restore(server);
            }

            ((SaveGame)((ICoreServerAPI)server.Api).WorldManager.SaveGame).MiniDimensionsCreated = _allocated;
            MiniDimensionSnapshot after = Capture(server);
            List<RollbackParticipantResult> results = [];
            foreach (int id in _dimensions.Keys.Union(after._dimensions.Keys).Order())
            {
                _dimensions.TryGetValue(id, out MiniDimensionState? before);
                after._dimensions.TryGetValue(id, out MiniDimensionState? current);
                string? beforeHash = before?.Fingerprint;
                string? afterHash = current?.Fingerprint;
                string? detail = beforeHash == afterHash ? null : before?.Differences(current) ?? "dimension presence changed";
                results.Add(new RollbackParticipantResult($"mini-dimension/{id}", beforeHash == afterHash ? "restored" : "mismatch", beforeHash, afterHash, detail));
            }

            return results;
        }

        internal static void Discard(ServerMain server, int id)
        {
            IDictionary live = (IDictionary)Member(server, "LoadedMiniDimensions")!;
            if (live[id] is IMiniDimension extra)
            {
                IDictionary chunks = Member(extra, "chunks") as IDictionary
                    ?? throw new InvalidOperationException("A mini dimension has no chunk map.");
                MiniDimensionState.RemoveChunksAddedAfterBaseline(server, chunks, []);
                chunks.Clear();
                if (Member(extra, "dirtychunks") is FastSetOfLongs dirtyChunks) dirtyChunks.Clear();
                extra.ClearChunks();
                extra.Dirty = false;
            }
            live.Remove(id);
        }

        private static string Fingerprint(IReadOnlyDictionary<int, MiniDimensionState> dimensions) => Hash(string.Join("\n", dimensions.OrderBy(item => item.Key)
            .Select(item => item.Key.ToString(System.Globalization.CultureInfo.InvariantCulture) + ":" + item.Value.Fingerprint)));

        private static IEnumerable<DictionaryEntry> Entries(IDictionary dictionary)
        {
            IDictionaryEnumerator enumerator = dictionary.GetEnumerator();
            while (enumerator.MoveNext()) yield return enumerator.Entry;
        }

        private sealed class MiniDimensionState
        {
            private readonly int _subDimensionId;
            private readonly EntityPos _currentPos;
            private readonly bool _dirty;
            private readonly bool _trackSelection;
            private readonly int _blocksPreviewSubDimension;
            private readonly BlockPos _selectionTrackingOriginalPos;
            private readonly Vec3d _centerOfMass;
            private readonly object? _totalMass;
            private readonly long[] _dirtyChunks;
            private readonly IReadOnlyDictionary<long, byte[]> _chunks;

            private MiniDimensionState(IMiniDimension dimension)
            {
                Dimension = dimension;
                _subDimensionId = dimension.subDimensionId;
                _currentPos = dimension.CurrentPos.Copy();
                _dirty = dimension.Dirty;
                _trackSelection = dimension.TrackSelection;
                _blocksPreviewSubDimension = dimension.BlocksPreviewSubDimension_Server;
                _selectionTrackingOriginalPos = dimension.selectionTrackingOriginalPos?.Copy() ?? new BlockPos(0, 0, 0);
                _centerOfMass = Member(dimension, "CenterOfMass") is Vec3d center ? new Vec3d(center.X, center.Y, center.Z) : new Vec3d(0, 0, 0);
                _totalMass = TryMember(dimension, "totalMass");
                _dirtyChunks = TryMember(dimension, "dirtychunks") is IEnumerable dirtyChunks
                    ? dirtyChunks.Cast<object?>().Where(value => value != null).Select(Convert.ToInt64).ToArray()
                    : [];
                IDictionary chunks = Member(dimension, "chunks") as IDictionary
                    ?? throw new InvalidOperationException("A mini dimension has no chunk map.");
                Dictionary<long, byte[]> snapshots = [];
                foreach (DictionaryEntry item in Entries(chunks))
                {
                    if (item.Key == null || item.Value == null) continue;
                    snapshots[Convert.ToInt64(item.Key)] = ChunkBytes(item.Value);
                }
                _chunks = snapshots;
                Fingerprint = FingerprintOf(dimension, _subDimensionId, _currentPos, _dirty, _trackSelection,
                    _blocksPreviewSubDimension, _selectionTrackingOriginalPos, _centerOfMass, _totalMass, _dirtyChunks, _chunks);
            }

            public IMiniDimension Dimension { get; }

            public string Fingerprint { get; }

            public static MiniDimensionState Capture(IMiniDimension dimension) => new(dimension);

            public string Differences(MiniDimensionState? current)
            {
                if (current == null) return "dimension is missing";
                List<string> changed = [];
                if (_subDimensionId != current._subDimensionId) changed.Add("subDimensionId");
                if (!JsonEquals(_currentPos, current._currentPos)) changed.Add("CurrentPos");
                if (_dirty != current._dirty) changed.Add("Dirty");
                if (_trackSelection != current._trackSelection) changed.Add("TrackSelection");
                if (_blocksPreviewSubDimension != current._blocksPreviewSubDimension) changed.Add("BlocksPreviewSubDimension_Server");
                if (!JsonEquals(_selectionTrackingOriginalPos, current._selectionTrackingOriginalPos)) changed.Add("selectionTrackingOriginalPos");
                if (!JsonEquals(_centerOfMass, current._centerOfMass)) changed.Add("CenterOfMass");
                if (!Equals(_totalMass, current._totalMass)) changed.Add("totalMass");
                if (!_dirtyChunks.SequenceEqual(current._dirtyChunks)) changed.Add("dirtychunks");
                if (!ChunksEqual(_chunks, current._chunks)) changed.Add("chunks");
                return changed.Count == 0 ? "fingerprint differs" : "changed " + string.Join(", ", changed);
            }

            public void Restore(ServerMain server)
            {
                Dimension.SetSubDimensionId(_subDimensionId);
                Dimension.CurrentPos = _currentPos.Copy();
                Dimension.Dirty = _dirty;
                Dimension.TrackSelection = _trackSelection;
                Dimension.BlocksPreviewSubDimension_Server = _blocksPreviewSubDimension;
                Dimension.selectionTrackingOriginalPos = _selectionTrackingOriginalPos.Copy();
                if (Member(Dimension, "CenterOfMass") is Vec3d center) center.Set(_centerOfMass.X, _centerOfMass.Y, _centerOfMass.Z);
                if (_totalMass != null) SetMember(Dimension, "totalMass", _totalMass);

                IDictionary chunks = (IDictionary)Member(Dimension, "chunks")!;
                RemoveChunksAddedAfterBaseline(server, chunks, _chunks.Keys);
                chunks.Clear();
                foreach ((long index, byte[] bytes) in _chunks.OrderBy(pair => pair.Key))
                {
                    ServerChunk? current = server.GetLoadedChunk(index);
                    if (current == null) throw new InvalidOperationException($"Mini dimension chunk {index} was not loaded when its snapshot was restored.");
                    if (!current.ToBytes().AsSpan().SequenceEqual(bytes)) WorldSnapshot.RestoreChunk(server, index, current, bytes);
                    chunks[index] = server.GetLoadedChunk(index)!;
                }

                if (Member(Dimension, "dirtychunks") is FastSetOfLongs dirtyChunks)
                {
                    dirtyChunks.Clear();
                    foreach (long index in _dirtyChunks) dirtyChunks.Add(index);
                }
            }

            private static IEnumerable<DictionaryEntry> Entries(IDictionary dictionary)
            {
                IDictionaryEnumerator enumerator = dictionary.GetEnumerator();
                while (enumerator.MoveNext()) yield return enumerator.Entry;
            }

            private static byte[] ChunkBytes(object chunk)
            {
                MethodInfo method = chunk.GetType().GetMethods(Flags)
                    .Single(candidate => candidate.Name == "ToBytes" && candidate.GetParameters().Length == 0);
                return (byte[])method.Invoke(chunk, null)!;
            }

            public static void RemoveChunksAddedAfterBaseline(ServerMain server, IDictionary currentChunks, IEnumerable<long> baselineIndices)
            {
                HashSet<long> baseline = baselineIndices.ToHashSet();
                foreach (DictionaryEntry item in Entries(currentChunks))
                {
                    if (item.Key == null) continue;
                    long index = Convert.ToInt64(item.Key);
                    if (baseline.Contains(index)) continue;
                    if (server.GetLoadedChunk(index) is { } current) WorldSnapshot.RemoveMiniDimensionChunk(server, index, current);
                }
            }

            private static string FingerprintOf(
                IMiniDimension dimension,
                int subDimensionId,
                EntityPos currentPos,
                bool dirty,
                bool trackSelection,
                int blocksPreviewSubDimension,
                BlockPos selectionTrackingOriginalPos,
                Vec3d centerOfMass,
                object? totalMass,
                IReadOnlyList<long> dirtyChunks,
                IReadOnlyDictionary<long, byte[]> chunks)
            {
                string chunkHash = string.Join("\n", chunks.OrderBy(item => item.Key)
                    .Select(item => item.Key.ToString(System.Globalization.CultureInfo.InvariantCulture) + ":" + Hash(Convert.ToBase64String(item.Value))));
                return Hash(JsonConvert.SerializeObject(new
                {
                    subDimensionId,
                    currentPos,
                    dirty,
                    trackSelection,
                    blocksPreviewSubDimension,
                    selectionTrackingOriginalPos,
                    centerOfMass,
                    totalMass,
                    dirtyChunks,
                    chunks = chunkHash,
                    liveDimension = dimension.subDimensionId,
                }, Formatting.None));
            }

            private static bool JsonEquals(object? left, object? right) =>
                string.Equals(JsonConvert.SerializeObject(left, Formatting.None), JsonConvert.SerializeObject(right, Formatting.None), StringComparison.Ordinal);

            private static bool ChunksEqual(IReadOnlyDictionary<long, byte[]> left, IReadOnlyDictionary<long, byte[]> right) =>
                left.Count == right.Count && left.All(item => right.TryGetValue(item.Key, out byte[]? bytes) && item.Value.AsSpan().SequenceEqual(bytes));
        }
    }

    /// <summary>Restores the mechanical graph using baseline network objects, then lets restored block entities rejoin them.</summary>
    private sealed class MechanicalNetworkSnapshot
    {
        private static readonly string[] NetworkValues = [
            "networkId", "totalAvailableTorque", "networkResistance", "speed", "serverSideAngle", "angle",
            "networkTorque", "TurnDir", "clientSpeed", "fullyLoaded", "firstTick", "DirectionHasReversed", "Valid",
        ];
        private static readonly string[] NetworkMaps = ["nodes", "inChunks"];
        private readonly object _system;
        private readonly object _data;
        private readonly object? _nextNetworkId;
        private readonly object? _tickNumber;
        private readonly Dictionary<object, NetworkSnapshot> _networks;
        private readonly object? _allNetworksFullyLoaded;
        private readonly object? _nowFullyLoaded;
        private readonly string _beforeHash;

        private MechanicalNetworkSnapshot(object system, object data)
        {
            _system = system;
            _data = data;
            _nextNetworkId = GameMembers.TryGet(data, "nextNetworkId");
            _tickNumber = GameMembers.TryGet(data, "tickNumber");
            IDictionary live = (IDictionary)GameMembers.Get(data, "networksById")!;
            _networks = [];
            foreach (DictionaryEntry item in live)
            {
                if (item.Key == null || item.Value == null) continue;
                _networks[item.Key] = new NetworkSnapshot(item.Value);
            }

            _allNetworksFullyLoaded = GameMembers.TryGet(system, "allNetworksFullyLoaded");
            _nowFullyLoaded = CloneMember(GameMembers.TryGet(system, "nowFullyLoaded"));
            _beforeHash = Fingerprint();
        }

        public static MechanicalNetworkSnapshot? Capture(ICoreServerAPI api)
        {
            object? system = FindSystem(api, "Vintagestory.GameContent.Mechanics.MechanicalPowerMod");
            if (system == null) return null;
            object? data = GameMembers.TryGet(system, "data");
            return data == null ? null : new MechanicalNetworkSnapshot(system, data);
        }

        public void Prepare(EmbeddedServerHost host)
        {
            object? liveData = GameMembers.TryGet(_system, "data");
            if (liveData != null)
            {
                IDictionary liveNetworks = (IDictionary)GameMembers.Get(liveData, "networksById")!;
                HashSet<object> baselineIds = _networks.Keys.ToHashSet();
                foreach (object id in liveNetworks.Keys.Cast<object>().Where(id => !baselineIds.Contains(id)).ToArray()) SendNetworkRemoved(host, id);
            }

            GameMembers.Set(_system, "data", _data);
            GameMembers.Set(_data, "nextNetworkId", _nextNetworkId);
            GameMembers.Set(_data, "tickNumber", _tickNumber);
            IDictionary networks = (IDictionary)GameMembers.Get(_data, "networksById")!;
            networks.Clear();
            foreach ((object id, NetworkSnapshot network) in _networks) networks.Add(id, network.Network);
            foreach (NetworkSnapshot network in _networks.Values) network.Restore();
            if (_allNetworksFullyLoaded is { } all) GameMembers.Set(_system, "allNetworksFullyLoaded", all);
            if (_nowFullyLoaded != null) GameMembers.Set(_system, "nowFullyLoaded", CloneMember(_nowFullyLoaded));
            MechanicalPowerObserver.Clear(_system);
        }

        public void Finish(EmbeddedServerHost host)
        {
            IDictionary networks = (IDictionary)GameMembers.Get(_data, "networksById")!;
            foreach (object network in networks.Values)
            {
                GameMembers.Call(network, "broadcastData");
            }
        }

        public RollbackParticipantResult Verify(ICoreServerAPI api)
        {
            string after = CurrentFingerprint();
            return new RollbackParticipantResult("mechanical-networks", after == _beforeHash ? "restored" : "mismatch", _beforeHash, after);
        }

        public string StateHash => _beforeHash;

        private string Fingerprint()
        {
            List<string> networkStates = [];
            foreach ((object id, NetworkSnapshot network) in _networks.OrderBy(pair => Convert.ToInt64(pair.Key)))
            {
                networkStates.Add(Convert.ToString(id, System.Globalization.CultureInfo.InvariantCulture) + ":" + network.Fingerprint());
            }

            return Hash(string.Join("\n", [
                Convert.ToString(_nextNetworkId, System.Globalization.CultureInfo.InvariantCulture) ?? "",
                Convert.ToString(_tickNumber, System.Globalization.CultureInfo.InvariantCulture) ?? "",
                Convert.ToString(_allNetworksFullyLoaded, System.Globalization.CultureInfo.InvariantCulture) ?? "",
                FullyLoadedFingerprint(_nowFullyLoaded),
                string.Join(";", networkStates),
            ]));
        }

        private string CurrentFingerprint()
        {
            object? data = GameMembers.TryGet(_system, "data");
            if (data == null) return Hash("missing");
            IDictionary networks = (IDictionary)GameMembers.Get(data, "networksById")!;
            List<string> networkStates = [];
            foreach (DictionaryEntry item in Entries(networks).OrderBy(pair => Convert.ToInt64(pair.Key)))
            {
                if (item.Key == null || item.Value == null) continue;
                networkStates.Add(Convert.ToString(item.Key, System.Globalization.CultureInfo.InvariantCulture) + ":" + new NetworkSnapshot(item.Value).Fingerprint());
            }

            return Hash(string.Join("\n", [
                Convert.ToString(GameMembers.TryGet(data, "nextNetworkId"), System.Globalization.CultureInfo.InvariantCulture) ?? "",
                Convert.ToString(GameMembers.TryGet(data, "tickNumber"), System.Globalization.CultureInfo.InvariantCulture) ?? "",
                Convert.ToString(GameMembers.TryGet(_system, "allNetworksFullyLoaded"), System.Globalization.CultureInfo.InvariantCulture) ?? "",
                FullyLoadedFingerprint(GameMembers.TryGet(_system, "nowFullyLoaded")),
                string.Join(";", networkStates),
            ]));
        }

        private static string FullyLoadedFingerprint(object? networks) => networks is IEnumerable values
            ? string.Join(";", values.Cast<object?>().Where(value => value != null)
                .Select(value => Convert.ToString(GameMembers.TryGet(value!, "networkId"), System.Globalization.CultureInfo.InvariantCulture))
                .Order(StringComparer.Ordinal))
            : "<null>";

        private static IEnumerable<DictionaryEntry> Entries(IDictionary dictionary)
        {
            IDictionaryEnumerator enumerator = dictionary.GetEnumerator();
            while (enumerator.MoveNext()) yield return enumerator.Entry;
        }

        private static void SendNetworkRemoved(EmbeddedServerHost host, object id)
        {
            ICoreServerAPI api = (ICoreServerAPI)host.Server.Api;
            object? system = FindSystem(api, "Vintagestory.GameContent.Mechanics.MechanicalPowerMod");
            object? channel = system == null ? null : GameMembers.TryGet(system, "serverNwChannel");
            Type? packetType = system?.GetType().Assembly.GetType("Vintagestory.GameContent.Mechanics.NetworkRemovedPacket", throwOnError: false);
            if (channel == null || packetType == null) return;
            object packet = Activator.CreateInstance(packetType)!;
            packetType.GetField("networkId", Flags)?.SetValue(packet, id);
            MethodInfo broadcast = channel.GetType().GetMethods(Flags)
                .Single(method => method.Name == "BroadcastPacket" && method.IsGenericMethodDefinition && method.GetParameters().Length == 2)
                .MakeGenericMethod(packetType);
            broadcast.Invoke(channel, [packet, Array.Empty<IServerPlayer>()]);
        }

        private sealed class NetworkSnapshot
        {
            private readonly IReadOnlyDictionary<string, object?> _values;
            private readonly IReadOnlyDictionary<string, object?> _maps;

            public object Network { get; }

            public NetworkSnapshot(object network)
            {
                Network = network;
                _values = NetworkValues.ToDictionary(name => name, name => GameMembers.TryGet(network, name), StringComparer.Ordinal);
                _maps = NetworkMaps.ToDictionary(name => name, name => CloneMember(GameMembers.TryGet(network, name)), StringComparer.Ordinal);
            }

            public void Restore()
            {
                foreach ((string name, object? value) in _values) GameMembers.Set(Network, name, value);
                foreach ((string name, object? value) in _maps) GameMembers.Set(Network, name, CloneMember(value));
            }

            public string Fingerprint()
            {
                StringBuilder result = new();
                foreach ((string name, object? value) in _values.OrderBy(pair => pair.Key, StringComparer.Ordinal))
                {
                    result.Append(name).Append('=').Append(JsonConvert.SerializeObject(value, Formatting.None)).Append(';');
                }
                foreach ((string name, object? value) in _maps.OrderBy(pair => pair.Key, StringComparer.Ordinal))
                {
                    result.Append(name).Append('=').Append(MapFingerprint(name, value)).Append(';');
                }

                return Hash(result.ToString());
            }

            private static string MapFingerprint(string name, object? value)
            {
                if (value is not IDictionary map) return JsonConvert.SerializeObject(value, Formatting.None);
                if (name == "nodes")
                {
                    return string.Join(";", map.Keys.Cast<object>().Select(Position).Order(StringComparer.Ordinal));
                }

                return string.Join(";", Entries(map).Select(entry => Position(entry.Key!) + "=" + JsonConvert.SerializeObject(entry.Value, Formatting.None)).Order(StringComparer.Ordinal));
            }

            private static string Position(object value) => string.Join(",", new[] { "X", "Y", "Z", "Dimension", "dimension" }
                .Select(name => GameMembers.TryGet(value, name))
                .Where(part => part != null)
                .Select(part => Convert.ToString(part, System.Globalization.CultureInfo.InvariantCulture)));
        }

        private static object? CloneMember(object? value)
        {
            if (value is IDictionary source)
            {
                IDictionary clone = (IDictionary)Activator.CreateInstance(value.GetType())!;
                foreach (DictionaryEntry item in source) clone.Add(item.Key, item.Value);
                return clone;
            }

            if (value is IList list && Activator.CreateInstance(value.GetType()) is IList listClone)
            {
                foreach (object? item in list) listClone.Add(item);
                return listClone;
            }

            return value;
        }

        private static string Hash(string value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
    }
}
