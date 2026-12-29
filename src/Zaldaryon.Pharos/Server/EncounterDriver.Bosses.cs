using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;

namespace Zaldaryon.Pharos.Server;

/// <summary>The native encounter state, expressed as a phase suitable for a scenario.</summary>
public enum BossPhase
{
    /// <summary>The Eidolon is running its inactive task.</summary>
    Dormant,
    /// <summary>The Eidolon is awake and at or above half health.</summary>
    Active,
    /// <summary>The Eidolon is below half health, the threshold for its additional slam spawns.</summary>
    Wounded,
    /// <summary>Erel is fighting in the present dimension.</summary>
    Present,
    /// <summary>Erel is fighting in the alternate dimension.</summary>
    Past,
    /// <summary>The game has marked Erel as annoyed following defeat (it need not die).</summary>
    Defeated,
    /// <summary>The boss entity is dead.</summary>
    Dead
}

/// <summary>A consistent read of the boss on the game thread.</summary>
public sealed class BossState
{
    internal BossState(BossPhase phase, float health, float maxHealth, int dimension, long? lastAttackTime, bool showHealthBar, IReadOnlyList<string> attacks)
        => (Phase, Health, MaxHealth, Dimension, LastAttackTime, ShowHealthBar, ActiveAttacks) = (phase, health, maxHealth, dimension, lastAttackTime, showHealthBar, attacks);

    /// <summary>The current phase.</summary>
    public BossPhase Phase { get; }
    /// <summary>Current health points.</summary>
    public float Health { get; }
    /// <summary>Maximum health points.</summary>
    public float MaxHealth { get; }
    /// <summary>Native dimension of the entity.</summary>
    public int Dimension { get; }
    /// <summary>Erel's last attack time in server milliseconds, or null for another boss.</summary>
    public long? LastAttackTime { get; }
    /// <summary>The native boss health-bar visibility flag.</summary>
    public bool ShowHealthBar { get; }
    /// <summary>Currently running native attack tasks, not locomotion or idle tasks.</summary>
    public IReadOnlyList<string> ActiveAttacks { get; }
}

/// <summary>A handle for a spawned or inspected native boss. Reads always sample the live entity.</summary>
public sealed class BossView
{
    private readonly EncounterDriver _driver;
    internal BossView(EncounterDriver driver, Entity entity) => (_driver, Entity) = (driver, entity);

    /// <summary>The actual game entity, suitable for the other entity and combat drivers.</summary>
    public Entity Entity { get; }

    /// <summary>Reads a consistent snapshot of phase, health and running attacks.</summary>
    [TimeDomain(TimeDomain.None)]
    public BossState Read() => _driver.ReadBoss(this);

    /// <summary>The boss's current native phase.</summary>
    public BossPhase Phase => Read().Phase;
    /// <summary>The boss's current health points.</summary>
    public float Health => Read().Health;
    /// <summary>The currently running native attack tasks.</summary>
    public IReadOnlyList<string> ActiveAttacks => Read().ActiveAttacks;
}

public sealed partial class EncounterDriver
{
    private const string ErelClass = "Vintagestory.GameContent.EntityErel";
    private const string EidolonClass = "Vintagestory.GameContent.EntityEidolon";
    private const string DevastationSystem = "Vintagestory.GameContent.ModSystemDevastationEffects";

    /// <summary>Spawns a native Erel or Eidolon in a loaded test arena.</summary>
    /// <remarks>
    /// Erel needs a devastation location and is managed as one entity per world. When no
    /// story location exists, the driver sets up a test devastation location at the arena.
    /// Use an isolated world; the arena remains in the native system for the life of that world.
    /// The caller prepares terrain, players and loaded chunks, and does not get an artificial attack.
    /// </remarks>
    [TimeDomain(TimeDomain.Ticks | TimeDomain.Calendar | TimeDomain.Random | TimeDomain.Background)]
    public Task<BossView> SpawnBossAsync(string code, Vec3d arena)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(code);
        ArgumentNullException.ThrowIfNull(arena);
        if (!double.IsFinite(arena.X) || !double.IsFinite(arena.Y) || !double.IsFinite(arena.Z))
            throw new ArgumentException("Arena coordinates must be finite.", nameof(arena));
        return Task.FromResult(_host.RunOnGameThread(() =>
        {
            var location = new AssetLocation(code);
            if (location.Domain == "game")
            {
                if (location.Path == "erel") location = new AssetLocation("game:erel-corrupted");
                if (location.Path == "eidolon") location = new AssetLocation("game:eidolon-immobilized");
            }
            var world = _host.Api.World;
            EntityProperties properties = world.GetEntityType(location)
                ?? throw new InvalidOperationException($"Unknown boss entity code '{code}'.");
            if (properties.Class is not ("EntityErel" or "EntityEidolon"))
                throw new ArgumentException($"'{code}' is not a supported boss.", nameof(code));

            Entity entity = world.ClassRegistry.CreateEntity(properties);
            entity.Pos.SetPos(arena.Clone());
            if (entity.GetType().FullName != ErelClass)
            {
                world.SpawnEntity(entity);
                return new BossView(this, entity);
            }

            object system = _host.Api.ModLoader.GetModSystem(DevastationSystem)
                ?? throw new InvalidOperationException("The native devastation system is unavailable.");
            object? previousErel = GameMembers.Get(system, "entityErel");
            if (previousErel is Entity existing && world.GetEntityById(existing.EntityId) is not null)
                throw new InvalidOperationException("A native Erel already exists in this world.");
            object? previousPresent = GameMembers.Get(system, "DevaLocationPresent");
            object? previousPast = GameMembers.Get(system, "DevaLocationPast");
            if (previousPresent is Vec3d tower && arena.HorizontalSquareDistanceTo(tower) > 70 * 70)
                throw new InvalidOperationException("The arena is outside the existing native devastation location. Use an isolated world for a new Erel arena.");

            try
            {
                if (previousPresent is null)
                {
                    Vec3d present = new(arena.X, Math.Max(0, arena.Y - 71), arena.Z);
                    Vec3d past = new(present.X, present.Y + Dimensions.AltWorld * (double)BlockPos.DimensionBoundary, present.Z);
                    GameMembers.Set(system, "DevaLocationPresent", present);
                    GameMembers.Set(system, "DevaLocationPast", past);
                }
                world.SpawnEntity(entity);
                GameMembers.Set(system, "entityErel", entity);
            }
            catch
            {
                if (world.GetEntityById(entity.EntityId) is not null)
                    world.DespawnEntity(entity, new EntityDespawnData { Reason = EnumDespawnReason.Removed });
                GameMembers.Set(system, "DevaLocationPresent", previousPresent);
                GameMembers.Set(system, "DevaLocationPast", previousPast);
                GameMembers.Set(system, "entityErel", previousErel);
                throw;
            }
            return new BossView(this, entity);
        }));
    }

    /// <summary>Gets a live view of an existing native boss loaded in this server.</summary>
    [TimeDomain(TimeDomain.None)]
    public BossView Boss(Entity entity)
    {
        ArgumentNullException.ThrowIfNull(entity);
        return _host.RunOnGameThread(() =>
        {
            RequireEntity(entity);
            if (entity.GetType().FullName is not (ErelClass or EidolonClass))
                throw new ArgumentException("The entity is not a supported native boss.", nameof(entity));
            return new BossView(this, entity);
        });
    }

    /// <summary>Uses Erel's own dimension change method, including its native effects and chunk update.</summary>
    /// <remarks>The destination dimension must be prepared by the scenario. Changing the dimension
    /// is not the same as marking Erel annoyed or directly assigning a phase.</remarks>
    [TimeDomain(TimeDomain.Ticks | TimeDomain.Calendar | TimeDomain.Random | TimeDomain.Background)]
    public void ChangeErelDimension(BossView boss, int dimension)
    {
        ArgumentNullException.ThrowIfNull(boss);
        if (dimension != Dimensions.NormalWorld && dimension != Dimensions.AltWorld)
            throw new ArgumentOutOfRangeException(nameof(dimension), "Erel uses the present and alternate world dimensions.");
        _host.RunOnGameThread(() =>
        {
            RequireEntity(boss.Entity);
            if (boss.Entity.GetType().FullName != ErelClass || !boss.Entity.Alive)
                throw new InvalidOperationException("A living native Erel is required.");
            GameMembers.Call(boss.Entity, "ChangeDimension", dimension);
        });
    }

    /// <summary>Waits for the boss's native encounter phase, advancing at most the specified ticks.</summary>
    [TimeDomain(TimeDomain.Ticks | TimeDomain.Calendar | TimeDomain.Random | TimeDomain.Background)]
    public Task WaitForPhaseAsync(BossView boss, BossPhase phase, int maxTicks = 600, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(boss);
        if (!Enum.IsDefined(phase)) throw new ArgumentOutOfRangeException(nameof(phase));
        return WaitForAsync(() => ReadBoss(boss).Phase == phase, $"boss {boss.Entity.EntityId} phase {phase}", maxTicks, ct);
    }

    /// <summary>Waits for a configured native attack task to become active on the boss.</summary>
    [TimeDomain(TimeDomain.Ticks | TimeDomain.Calendar | TimeDomain.Random | TimeDomain.Background)]
    public Task WaitForAttackAsync(BossView boss, string taskCode, int maxTicks = 600, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(boss);
        return WaitForTaskAsync(boss.Entity, taskCode, maxTicks, ct);
    }

    /// <summary>Waits for an entity's native AI task by registered code or configured ID, including hostile encounters.</summary>
    [TimeDomain(TimeDomain.Ticks | TimeDomain.Calendar | TimeDomain.Random | TimeDomain.Background)]
    public Task WaitForTaskAsync(Entity entity, string taskCode, int maxTicks = 600, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(entity);
        ArgumentException.ThrowIfNullOrWhiteSpace(taskCode);
        return WaitForAsync(() => _host.RunOnGameThread(() =>
        {
            RequireEntity(entity);
            return _host.Entities.ActiveTasks(entity).Contains(taskCode, StringComparer.OrdinalIgnoreCase);
        }), $"entity {entity.EntityId} task '{taskCode}'", maxTicks, ct);
    }

    internal BossState ReadBoss(BossView boss) => _host.RunOnGameThread(() =>
    {
        Entity entity = boss.Entity;
        RequireEntity(entity);
        string? type = entity.GetType().FullName;
        if (type is not (ErelClass or EidolonClass))
            throw new InvalidOperationException("The entity is not a supported native boss.");
        EntityBehavior healthBehavior = entity.GetBehavior("health")
            ?? throw new InvalidOperationException("The boss has no native health behavior.");
        float health = (float)GameMembers.Get(healthBehavior, "Health")!;
        float maximum = (float)GameMembers.Get(healthBehavior, "MaxHealth")!;
        IReadOnlyList<string> tasks = entity.Alive ? _host.Entities.ActiveTasks(entity) : [];
        BossPhase phase = !entity.Alive ? BossPhase.Dead : type == ErelClass
            ? entity.WatchedAttributes.GetBool("annoyed") ? BossPhase.Defeated
                : entity.Pos.Dimension == Dimensions.AltWorld ? BossPhase.Past : BossPhase.Present
            : tasks.Contains("inactive", StringComparer.OrdinalIgnoreCase) ? BossPhase.Dormant
                : health < maximum * 0.5f ? BossPhase.Wounded : BossPhase.Active;
        long? lastAttack = type == ErelClass ? (long)GameMembers.Get(entity, "LastAttackTime")! : null;
        string[] attacks = tasks.Where(task => task.ToLowerInvariant() is "flydiveattack" or "flyswoopattack" or "firefeathersattack"
            or "eidolonslam" or "eidolonmeleeattack" or "throwatentity").ToArray();
        return new BossState(phase, health, maximum, entity.Pos.Dimension, lastAttack, entity.WatchedAttributes.GetBool("showHealthbar", true), Array.AsReadOnly(attacks));
    });

    private void RequireEntity(Entity entity)
    {
        if (!_host.RunOnGameThread(() => ReferenceEquals(_host.Api.World.GetEntityById(entity.EntityId), entity)))
            throw new InvalidOperationException("The entity must be loaded in this embedded server.");
    }

    private async Task WaitForAsync(Func<bool> condition, string description, int maxTicks, CancellationToken ct)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxTicks);
        using VirtualClock? clock = _host.VirtualClock is { IsActive: true } ? null : _host.UseVirtualClock();
        if (!await _host.TryTickUntilAsync(condition, maxTicks, ct).ConfigureAwait(false) && !condition())
            throw new TimeoutException($"The native encounter did not reach {description} within {maxTicks} ticks.");
    }
}
