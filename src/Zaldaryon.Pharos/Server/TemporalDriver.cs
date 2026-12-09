using System.Collections;
using System.Reflection;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Zaldaryon.Pharos.Core;
using Zaldaryon.Pharos.XUnit;

namespace Zaldaryon.Pharos.Server;

/// <summary>What the storm of the world is doing.</summary>
/// <param name="Active">Whether a storm is running now.</param>
/// <param name="NextStormDays">The day the next storm starts.</param>
/// <param name="Strength">The strength of the next storm.</param>
/// <param name="GlitchStrength">How much the world comes apart during the storm.</param>
/// <param name="SpawnPatternCode">The code of the pattern the storm spawns with.</param>
public sealed record TemporalStorm(
    bool Active,
    double NextStormDays,
    int Strength,
    float GlitchStrength,
    string SpawnPatternCode);

/// <summary>One rift of the world.</summary>
/// <param name="RiftId">The rift's id.</param>
/// <param name="Position">Where the rift is.</param>
/// <param name="SpawnedTotalHours">The hour the rift appeared.</param>
/// <param name="DieAtTotalHours">The hour the rift disappears.</param>
public sealed record TemporalRift(int RiftId, Vec3d Position, double SpawnedTotalHours, double DieAtTotalHours);

/// <summary>What a rift ward does.</summary>
/// <param name="On">Whether the ward holds the rifts back.</param>
public sealed record TemporalWard(bool On);

/// <summary>The strength of a temporal storm, as the game names it.</summary>
public enum TemporalStormStrength
{
    /// <summary>A light storm.</summary>
    Light = 0,

    /// <summary>A medium storm.</summary>
    Medium = 1,

    /// <summary>A heavy storm.</summary>
    Heavy = 2,
}

/// <summary>
/// The temporal systems of the world: how stable a place is, whether a storm runs, where the
/// rifts are and what the rift wards hold back.
/// </summary>
public sealed class TemporalDriver
{
    private const string StabilitySystem = "Vintagestory.GameContent.SystemTemporalStability";
    private const string RiftsSystem = "Vintagestory.GameContent.ModSystemRifts";
    private const string RiftWardBlockEntity = "BlockEntityRiftWard";

    private readonly EmbeddedServerHost _host;

    private const BindingFlags InstanceFlags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

    internal TemporalDriver(EmbeddedServerHost host) => _host = host;

    /// <summary>Captures the built-in storm and rift state without retaining live mutable objects.</summary>
    internal SnapshotState CaptureState()
    {
        long capturedAtElapsedMilliseconds = _host.Api.World.ElapsedMilliseconds;
        object? temporalSystem = System(StabilitySystem);
        object? stormData = temporalSystem == null ? null : GameMembers.TryGet(temporalSystem, "StormData");
        StormState? storm = temporalSystem == null || stormData == null ? null : CaptureStormState(temporalSystem, stormData, capturedAtElapsedMilliseconds);

        object? riftsSystem = System(RiftsSystem);
        if (riftsSystem == null) return new SnapshotState(storm, null, null, null, capturedAtElapsedMilliseconds);

        object? liveById = GameMembers.TryGet(riftsSystem, "riftsById");
        object? liveServerRifts = GameMembers.TryGet(riftsSystem, "ServerRifts");
        if (liveById is not IDictionary byId || liveServerRifts is not IEnumerable published)
        {
            return new SnapshotState(storm, null, null, null, capturedAtElapsedMilliseconds);
        }

        Dictionary<int, object> rifts = [];
        IDictionaryEnumerator entries = byId.GetEnumerator();
        while (entries.MoveNext())
        {
            if (entries.Value is { } rift) rifts.Add(Convert.ToInt32(entries.Key), CopyRift(rift));
        }

        object[] serverRifts = published.Cast<object>().Select(CopyRift).ToArray();
        int nextId = Convert.ToInt32(GameMembers.Get(riftsSystem, "riftId"));
        return new SnapshotState(
            storm,
            rifts,
            serverRifts,
            nextId,
            capturedAtElapsedMilliseconds);
    }

    /// <summary>Restores captured state for the save-game keys allowed by <paramref name="filter"/>.</summary>
    internal long? RestoreState(SnapshotState? snapshot, WorldRestoreFilter filter)
    {
        if (snapshot == null) return null;

        long? stormRestoredAtElapsedMilliseconds = null;

        if (snapshot.Storm is { } savedStorm && filter.RestoresModData("temporalStormData") && System(StabilitySystem) is { } temporalSystem)
        {
            object? liveStorm = GameMembers.TryGet(temporalSystem, "StormData");
            if (liveStorm != null)
            {
                CopyStormDataInto(savedStorm.Data, liveStorm);
                if (savedStorm.ModGlitchStrength is { } modGlitchStrength)
                {
                    GameMembers.Set(temporalSystem, "modGlitchStrength", modGlitchStrength);
                }
                if (savedStorm.NoBreakSpawns is { } noBreakSpawns)
                {
                    GameMembers.Set(temporalSystem, "nobreakSpawns", noBreakSpawns);
                }
                if (savedStorm.SpawnBreakRemainingMilliseconds is { } remainingMilliseconds)
                {
                    // This deadline is measured against elapsed wall time, which continues through a rollback.
                    stormRestoredAtElapsedMilliseconds = _host.Api.World.ElapsedMilliseconds;
                    GameMembers.Set(temporalSystem, "spawnBreakUntilMs", stormRestoredAtElapsedMilliseconds + remainingMilliseconds);
                }
                if (savedStorm.RareSpawnsCountByCodeByPlayer is { } rareSpawnsCountByCodeByPlayer)
                {
                    GameMembers.Set(temporalSystem, "rareSpawnsCountByCodeByPlayer", CopyMutable(rareSpawnsCountByCodeByPlayer));
                }
                BroadcastStorm(temporalSystem, liveStorm);
            }
        }

        if (snapshot.RiftsById is { } savedRifts && snapshot.ServerRifts is { } savedPublishedRifts
            && filter.RestoresModData("rifts") && System(RiftsSystem) is { } riftsSystem)
        {
            IDictionary liveById = (IDictionary)GameMembers.Get(riftsSystem, "riftsById")!;
            liveById.Clear();
            Dictionary<int, object> restoredById = [];
            foreach ((int id, object savedRift) in savedRifts)
            {
                object rift = CopyRift(savedRift);
                liveById.Add(id, rift);
                restoredById.Add(id, rift);
            }

            object livePublished = GameMembers.Get(riftsSystem, "ServerRifts")!;
            if (Activator.CreateInstance(livePublished.GetType()) is not IList published)
            {
                throw new InvalidOperationException($"The game's {livePublished.GetType().FullName} cannot be rebuilt.");
            }

            foreach (object savedRift in savedPublishedRifts)
            {
                int id = Convert.ToInt32(GameMembers.Get(savedRift, "RiftId"));
                published.Add(restoredById.TryGetValue(id, out object? rift) ? rift : CopyRift(savedRift));
            }

            GameMembers.Set(riftsSystem, "serverRifts", published);
            GameMembers.Set(riftsSystem, "riftId", snapshot.NextRiftId);
            GameMembers.Call(riftsSystem, "BroadCastRifts", new object?[] { null });
        }

        return stormRestoredAtElapsedMilliseconds;
    }

    internal sealed record SnapshotState(
        StormState? Storm,
        IReadOnlyDictionary<int, object>? RiftsById,
        object[]? ServerRifts,
        int? NextRiftId,
        long CapturedAtElapsedMilliseconds);

    internal sealed record StormState(
        object Data,
        object? ModGlitchStrength,
        object? NoBreakSpawns,
        long? SpawnBreakRemainingMilliseconds,
        object? RareSpawnsCountByCodeByPlayer);

    private StormState CaptureStormState(object system, object data, long capturedAtElapsedMilliseconds)
    {
        object? breakUntil = GameMembers.TryGet(system, "spawnBreakUntilMs");
        long? breakRemaining = breakUntil == null
            ? null
            : Math.Max(0, Convert.ToInt64(breakUntil) - capturedAtElapsedMilliseconds);

        object? rareSpawnsCountByCodeByPlayer = GameMembers.TryGet(system, "rareSpawnsCountByCodeByPlayer");
        return new StormState(
            CopyStormData(data),
            GameMembers.TryGet(system, "modGlitchStrength"),
            GameMembers.TryGet(system, "nobreakSpawns"),
            breakRemaining,
            rareSpawnsCountByCodeByPlayer == null ? null : CopyMutable(rareSpawnsCountByCodeByPlayer));
    }

    private static object CopyStormData(object source)
    {
        object copy = MemberwiseClone(source);
        foreach (FieldInfo field in source.GetType().GetFields(InstanceFlags))
        {
            if (field.GetValue(source) is IDictionary dictionary) field.SetValue(copy, CopyDictionary(dictionary));
        }
        return copy;
    }

    private static void CopyStormDataInto(object source, object target)
    {
        foreach (FieldInfo field in source.GetType().GetFields(InstanceFlags))
        {
            object? value = field.GetValue(source);
            field.SetValue(target, value is IDictionary dictionary ? CopyDictionary(dictionary) : value);
        }
    }

    private static object CopyRift(object source)
    {
        object copy = MemberwiseClone(source);
        foreach (FieldInfo field in source.GetType().GetFields(InstanceFlags))
        {
            object? value = field.GetValue(source);
            object? detached = CopyMutable(value);
            if (!ReferenceEquals(value, detached)) field.SetValue(copy, detached);
        }
        return copy;
    }

    private static object? CopyMutable(object? value) => value switch
    {
        IDictionary dictionary => CopyDictionary(dictionary),
        Vec3d position => new Vec3d(position.X, position.Y, position.Z),
        _ => value,
    };

    private static IDictionary CopyDictionary(IDictionary source)
    {
        if (Activator.CreateInstance(source.GetType()) is not IDictionary copy)
        {
            throw new InvalidOperationException($"The game's {source.GetType().FullName} cannot be copied.");
        }

        IDictionaryEnumerator entries = source.GetEnumerator();
        while (entries.MoveNext()) copy.Add(entries.Key, CopyMutable(entries.Value));
        return copy;
    }

    private static object MemberwiseClone(object source) =>
        typeof(object).GetMethod("MemberwiseClone", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(source, null)!;

    private static void BroadcastStorm(object temporalSystem, object stormData)
    {
        object? channel = GameMembers.TryGet(temporalSystem, "serverChannel");
        if (channel == null) return;

        MethodInfo? broadcast = channel.GetType().GetInterfaces()
            .SelectMany(type => type.GetMethods())
            .FirstOrDefault(method => method.Name == "BroadcastPacket" && method.IsGenericMethodDefinition && method.GetParameters().Length == 2);
        if (broadcast == null) throw new MissingMethodException(channel.GetType().FullName, "BroadcastPacket<T>");

        try
        {
            broadcast.MakeGenericMethod(stormData.GetType()).Invoke(channel, [stormData, Array.Empty<IServerPlayer>()]);
        }
        catch (TargetInvocationException ex) when (ex.InnerException != null)
        {
            global::System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(ex.InnerException).Throw();
        }
    }

    /// <summary>
    /// How stable a place is, the way the game says it.
    /// </summary>
    /// <param name="pos">The place to read.</param>
    [TimeDomain(TimeDomain.Ticks | TimeDomain.Calendar | TimeDomain.Random | TimeDomain.Background)]
    public float StabilityAt(BlockPos pos)
    {
        ArgumentNullException.ThrowIfNull(pos);

        return _host.RunOnGameThread(() =>
        {
            object? system = System(StabilitySystem);
            if (system == null) return 1f;
            return (float)(GameMembers.Call(system, "GetTemporalStability", pos) ?? 1f);
        });
    }

    /// <summary>
    /// The storm of the world, as the game keeps it.
    /// </summary>
    public TemporalStorm Storm
    {
        get
        {
            return _host.RunOnGameThread(() =>
            {
                object? system = System(StabilitySystem);
                if (system == null) return new TemporalStorm(false, 0, 0, 0, "");

                object? data = GameMembers.TryGet(system, "StormData");
                if (data == null) return new TemporalStorm(false, 0, 0, 0, "");

                return new TemporalStorm(
                    (bool)(GameMembers.TryGet(data, "nowStormActive") ?? false),
                    (double)(GameMembers.TryGet(data, "nextStormTotalDays") ?? 0d),
                    Convert.ToInt32(GameMembers.TryGet(data, "nextStormStrength") ?? 0),
                    (float)(GameMembers.TryGet(data, "stormGlitchStrength") ?? 0f),
                    (string)(GameMembers.TryGet(data, "spawnPatternCode") ?? ""));
            });
        }
    }

    /// <summary>
    /// Starts a storm now, with a strength, the way the game's own storm tick does.
    /// </summary>
    /// <param name="strength">The strength of the storm.</param>
    /// <param name="ct">Cancels the wait.</param>
    [TimeDomain(TimeDomain.Ticks | TimeDomain.Calendar | TimeDomain.Random | TimeDomain.Background)]
    public Task StartStormAsync(TemporalStormStrength strength = TemporalStormStrength.Heavy, CancellationToken ct = default)
    {
        int level = (int)strength;
        ArgumentOutOfRangeException.ThrowIfNegative(level);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(level, 2);

        ct.ThrowIfCancellationRequested();
        _host.RunOnGameThread(() =>
        {
            object? system = System(StabilitySystem);
            if (system == null) return;

            object? data = GameMembers.TryGet(system, "StormData");
            if (data == null) return;

            // The field is the game's own enumeration, light, medium and heavy.
            object strengthValue = GameMembers.TryGet(data, "nextStormStrength") ?? 0;
            GameMembers.Set(data, "nextStormStrength", Enum.ToObject(strengthValue.GetType(), level));
            GameMembers.Set(data, "nextStormStrDouble", (double)level);
            GameMembers.Set(data, "nextStormTotalDays", _host.Api.World.Calendar.TotalDays);
            GameMembers.Set(data, "stormDayNotify", 0);

            // The storm begins when the world's own storm tick runs.
            GameMembers.Call(system, "onTempStormTick", 0f);
        });
        return Task.CompletedTask;
    }

    /// <summary>
    /// Ends the storm of the world now.
    /// </summary>
    /// <param name="ct">Cancels the wait.</param>
    [TimeDomain(TimeDomain.Ticks | TimeDomain.Calendar | TimeDomain.Random | TimeDomain.Background)]
    public Task EndStormAsync(CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        _host.RunOnGameThread(() =>
        {
            object? system = System(StabilitySystem);
            if (system == null) return;

            object? data = GameMembers.TryGet(system, "StormData");
            if (data == null) return;

            GameMembers.Set(data, "nowStormActive", false);
            GameMembers.Set(data, "stormGlitchStrength", 0f);
            GameMembers.Set(data, "stormActiveTotalDays", 0d);

            // Move the next storm into the future, so the world's own storm tick does not begin
            // another one right away.
            GameMembers.Call(system, "prepareNextStorm");
        });
        return Task.CompletedTask;
    }

    /// <summary>
    /// The rifts that are open now.
    /// </summary>
    public IReadOnlyList<TemporalRift> Rifts
    {
        get
        {
            return _host.RunOnGameThread(() =>
            {
                List<TemporalRift> rifts = [];
                object? system = System(RiftsSystem);
                if (system == null) return (IReadOnlyList<TemporalRift>)rifts;

                if (GameMembers.TryGet(system, "ServerRifts") is System.Collections.IEnumerable list)
                {
                    foreach (object? rift in list)
                    {
                        if (rift != null) rifts.Add(RiftOf(rift));
                    }
                }

                return (IReadOnlyList<TemporalRift>)rifts;
            });
        }
    }

    /// <summary>
    /// Opens a rift at a place, with the hours it stays, and adds it to the game's own list.
    /// </summary>
    /// <param name="pos">Where the rift opens.</param>
    /// <param name="hours">How long the rift stays open.</param>
    /// <returns>The rift that was opened.</returns>
    [TimeDomain(TimeDomain.Ticks | TimeDomain.Calendar | TimeDomain.Random | TimeDomain.Background)]
    public TemporalRift SpawnRift(BlockPos pos, double hours = 1)
    {
        ArgumentNullException.ThrowIfNull(pos);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(hours);

        return _host.RunOnGameThread(() =>
        {
            object system = System(RiftsSystem)
                ?? throw new InvalidOperationException("The rifts system is not loaded.");

            object rifts = GameMembers.Get(system, "ServerRifts")!;
            Type riftType = rifts.GetType().GetGenericArguments()[0];
            object rift = Activator.CreateInstance(riftType)
                ?? throw new InvalidOperationException("The game's rift type could not be created.");

            double now = _host.Api.World.Calendar.TotalHours;
            int id = Convert.ToInt32(GameMembers.Get(system, "NextRiftId"));
            GameMembers.Set(rift, "RiftId", id);
            GameMembers.Set(rift, "Position", new Vec3d(pos.X + 0.5, pos.Y + 0.5, pos.Z + 0.5));
            GameMembers.Set(rift, "SpawnedTotalHours", now);
            GameMembers.Set(rift, "DieAtTotalHours", now + hours);

            ((System.Collections.IList)rifts).Add(rift);
            ((System.Collections.IDictionary)GameMembers.Get(system, "riftsById")!).Add(id, rift);

            // The wards listen to the game's own event, so tell them what was opened.
            if (GameMembers.TryGet(system, "OnRiftSpawned") is Delegate spawned)
            {
                spawned.DynamicInvoke(rift);
            }

            return RiftOf(rift);
        });
    }

    /// <summary>Closes every rift that is open now.</summary>
    [TimeDomain(TimeDomain.Ticks | TimeDomain.Calendar | TimeDomain.Random | TimeDomain.Background)]
    public void ClearRifts()
    {
        _host.RunOnGameThread(() =>
        {
            object? system = System(RiftsSystem);
            if (system == null) return;

            ((System.Collections.IList)GameMembers.Get(system, "ServerRifts")!).Clear();
            ((System.Collections.IDictionary)GameMembers.Get(system, "riftsById")!).Clear();
        });
    }

    /// <summary>
    /// Reads what a rift ward does.
    /// </summary>
    /// <param name="pos">The rift ward.</param>
    [TimeDomain(TimeDomain.Ticks | TimeDomain.Calendar | TimeDomain.Random | TimeDomain.Background)]
    public TemporalWard Ward(BlockPos pos)
    {
        ArgumentNullException.ThrowIfNull(pos);

        return _host.RunOnGameThread(() =>
        {
            object? ward = GameMembers.FindBlockEntity(_host.Api.World.BlockAccessor, pos, RiftWardBlockEntity);
            if (ward == null) return new TemporalWard(false);
            return new TemporalWard((bool)(GameMembers.TryGet(ward, "On") ?? false));
        });
    }

    /// <summary>
    /// Switches a rift ward on or off, the way the ward does.
    /// </summary>
    /// <param name="pos">The rift ward.</param>
    /// <param name="on">Whether the ward holds the rifts back.</param>
    [TimeDomain(TimeDomain.Ticks | TimeDomain.Calendar | TimeDomain.Random | TimeDomain.Background)]
    public bool SetWard(BlockPos pos, bool on)
    {
        ArgumentNullException.ThrowIfNull(pos);

        return _host.RunOnGameThread(() =>
        {
            object? ward = GameMembers.FindBlockEntity(_host.Api.World.BlockAccessor, pos, RiftWardBlockEntity);
            if (ward == null) return false;

            if (on)
            {
                // A ward that was just placed may not have been initialized yet, and it only
                // switches on while it has fuel.
                if (ward is BlockEntity blockEntity && blockEntity.Api == null)
                {
                    blockEntity.Initialize(_host.Api);
                }

                if (GameMembers.TryGet(ward, "fuelDays") is double fuel && fuel <= 0)
                {
                    GameMembers.Set(ward, "fuelDays", 1d);
                }

                GameMembers.Call(ward, "Activate");
            }
            else GameMembers.Call(ward, "Deactivate");
            return true;
        });
    }

    /// <summary>
    /// Holds a temporal gear on a block until it sets the player's spawn point, the way a player
    /// does.
    /// </summary>
    /// <param name="player">The player who holds the gear.</param>
    /// <param name="slot">The hotbar slot the gear is in.</param>
    /// <param name="ticks">How many ticks to hold it.</param>
    /// <param name="target">The block to hold it on, or the player's own place.</param>
    /// <param name="ct">Cancels the wait.</param>
    /// <returns>The result of the held use.</returns>
    [TimeDomain(TimeDomain.Ticks | TimeDomain.Calendar | TimeDomain.Random | TimeDomain.Background)]
    public async Task<BotResult> UseGearAsync(
        ServerTestPlayer player,
        int slot = 0,
        int ticks = 90,
        BlockPos? target = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentOutOfRangeException.ThrowIfNegative(slot);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(ticks);

        await player.Bot.SelectSlotAsync(slot, ct: ct).ConfigureAwait(false);
        BlockPos at = target
            ?? player.Entity?.Pos.AsBlockPos
            ?? throw new InvalidOperationException($"The player '{player.PlayerName}' has no entity.");

        // The gear measures its hold in the time that passed, not in ticks, so the hold runs on a
        // clock the ticks drive.
        using VirtualClock? clock = _host.VirtualClock is null ? _host.UseVirtualClock(tickMs: 50) : null;
        return await player.Bot.UseHeldAsync(ticks, at, ct: ct).ConfigureAwait(false);
    }

    private static TemporalRift RiftOf(object rift) => new(
        Convert.ToInt32(GameMembers.TryGet(rift, "RiftId") ?? 0),
        GameMembers.TryGet(rift, "Position") as Vec3d ?? new Vec3d(),
        (double)(GameMembers.TryGet(rift, "SpawnedTotalHours") ?? 0d),
        (double)(GameMembers.TryGet(rift, "DieAtTotalHours") ?? 0d));

    private object? System(string typeName) => _host.Api.ModLoader.GetModSystem(typeName);
}
