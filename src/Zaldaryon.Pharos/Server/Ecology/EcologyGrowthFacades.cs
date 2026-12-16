using System.Collections;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Zaldaryon.Pharos.Metrics;
using Zaldaryon.Pharos.XUnit;

namespace Zaldaryon.Pharos.Server;

/// <summary>A bee hive's native population, flowers and honey readiness.</summary>
public sealed class HiveFacade
{
    private readonly EmbeddedServerHost _host;
    private readonly BlockPos _pos;

    internal HiveFacade(EmbeddedServerHost host, BlockPos pos)
    {
        _host = host;
        _pos = pos;
    }

    /// <summary>The hive block position.</summary>
    public BlockPos Position => EcologyDriver.Copy(_pos);

    /// <summary>Reads the last completed native flower scan and current harvest state.</summary>
    [TimeDomain(TimeDomain.Ticks | TimeDomain.Calendar)]
    public HiveReading Read()
    {
        return _host.RunOnGameThread(() =>
        {
            object hive = _host.Ecology.RequireBlockEntityOnGameThread(_pos, EcologySystems.BeeHive);
            return new HiveReading(
                _host.Server.GetBlock(_pos).Code.ToString(),
                Convert.ToString(GameMembers.Get(hive, "hivePopSize"), System.Globalization.CultureInfo.InvariantCulture)
                    ?? throw new InvalidOperationException("The hive population is null."),
                Convert.ToInt32(GameMembers.Get(hive, "quantityNearbyFlowers"), System.Globalization.CultureInfo.InvariantCulture),
                Convert.ToInt32(GameMembers.Get(hive, "quantityNearbyHives"), System.Globalization.CultureInfo.InvariantCulture),
                Convert.ToBoolean(GameMembers.Get(hive, "Harvestable"), System.Globalization.CultureInfo.InvariantCulture),
                Convert.ToDouble(GameMembers.Get(hive, "harvestableAtTotalHours"), System.Globalization.CultureInfo.InvariantCulture));
        });
    }

    /// <summary>Advances the calendar and native hive listeners by the requested number of days.</summary>
    /// <param name="days">Game calendar days to advance.</param>
    /// <param name="maxDays">Maximum days accepted by one call.</param>
    /// <param name="ct">Cancels between daily advances.</param>
    [TimeDomain(TimeDomain.Ticks | TimeDomain.Calendar | TimeDomain.Dt | TimeDomain.Random)]
    public async Task<HiveReading> AdvanceAsync(double days, int maxDays = 365, CancellationToken ct = default)
    {
        _ = RequireHive();
        await _host.Ecology.AdvanceAtAsync(_pos, days, maxDays, TimeSpan.FromSeconds(150), ct).ConfigureAwait(false);
        return Read();
    }

    /// <summary>Breaks a harvestable skep through the joined player's normal block breaking path.</summary>
    /// <param name="player">The player who harvests the hive.</param>
    /// <param name="maxTicks">Maximum server ticks to complete the break.</param>
    /// <param name="ct">Cancels the block interaction.</param>
    /// <returns>The number of honeycomb items the player's inventory received.</returns>
    /// <exception cref="InvalidOperationException">The hive is not harvestable or the game did not drop honeycomb.</exception>
    [TimeDomain(TimeDomain.Ticks | TimeDomain.Random)]
    public async Task<int> HarvestAsync(ServerTestPlayer player, int maxTicks = 200, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxTicks);
        HiveReading before = Read();
        if (!before.Harvestable) throw new InvalidOperationException($"The hive at {_pos} is not harvestable.");
        if (!before.BlockCode.StartsWith("game:skep-", StringComparison.Ordinal))
            throw new InvalidOperationException($"Only a player skep can be harvested through block breaking; {_pos} contains {before.BlockCode}.");

        int honeyBefore = CountInventory(player, "game:honeycomb");
        BotResult broken = await player.Bot.BreakBlockAsync(_pos, maxTicks: maxTicks, ct: ct).ConfigureAwait(false);
        if (!broken.Accepted) throw new InvalidOperationException(broken.Reason ?? broken.Error?.Code ?? $"The player could not break the skep at {_pos}.");

        for (int tick = 0; tick < maxTicks && CountInventory(player, "game:honeycomb") <= honeyBefore; tick++)
        {
            ct.ThrowIfCancellationRequested();
            _host.Tick();
            await Task.Delay(1, ct).ConfigureAwait(false);
        }

        int honey = CountInventory(player, "game:honeycomb") - honeyBefore;
        if (honey <= 0) throw new InvalidOperationException($"Breaking the harvestable skep at {_pos} yielded no honeycomb. Check the player's active tool and inventory capacity.");

        global::Zaldaryon.Pharos.Metrics.Metrics.Count("ecology.honeycomb", honey);
        global::Zaldaryon.Pharos.Metrics.Metrics.Record("ecology.honeycomb_per_hive_season", honey, MetricUnit.Ratio);
        return honey;
    }

    private object RequireHive() => _host.Ecology.RequireBlockEntity(_pos, EcologySystems.BeeHive);

    private int CountInventory(ServerTestPlayer player, string code) => _host.RunOnGameThread(() =>
        player.Player!.InventoryManager.Inventories.Values
            .Where(inventory => inventory.ClassName != GlobalConstants.creativeInvClassName)
            .SelectMany(inventory => inventory)
            .Where(slot => slot.Itemstack?.Collectible?.Code.ToString() == code)
            .Sum(slot => slot.Itemstack!.StackSize));
}

/// <summary>A berry bush's native variant and current growth deadline.</summary>
public sealed class BerryBushFacade
{
    private readonly EmbeddedServerHost _host;
    private readonly BlockPos _pos;

    internal BerryBushFacade(EmbeddedServerHost host, BlockPos pos)
    {
        _host = host;
        _pos = pos;
    }

    /// <summary>Reads the berry bush's current variant and remaining native transition interval.</summary>
    [TimeDomain(TimeDomain.Ticks | TimeDomain.Calendar | TimeDomain.Random)]
    public BerryBushReading Read()
    {
        return _host.RunOnGameThread(() =>
        {
            object bush = _host.Ecology.RequireBlockEntityOnGameThread(_pos, EcologySystems.BerryBush);
            Block block = _host.Server.GetBlock(_pos);
            double transition = Convert.ToDouble(GameMembers.Get(bush, "transitionHoursLeft"), System.Globalization.CultureInfo.InvariantCulture);
            bool pruned = Convert.ToBoolean(GameMembers.Get(bush, "Pruned"), System.Globalization.CultureInfo.InvariantCulture);
            string state = block.Variant["state"];
            if (string.IsNullOrWhiteSpace(state)) throw new InvalidOperationException($"Berry bush at {_pos} has no state variant.");
            return new BerryBushReading(block.Code.ToString(), state, pruned, Math.Max(0, transition));
        });
    }

    /// <summary>Advances the native listener until the bush changes state or the day limit expires.</summary>
    /// <param name="maxDays">Maximum calendar days to advance.</param>
    /// <param name="ct">Cancels between daily advances.</param>
    /// <returns>The new state and days played.</returns>
    [TimeDomain(TimeDomain.Ticks | TimeDomain.Calendar | TimeDomain.Dt | TimeDomain.Random)]
    public async Task<(BerryBushReading State, double DaysPlayed)> GrowAsync(int maxDays = 365, CancellationToken ct = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxDays);
        string initial = Read().State;
        for (int day = 1; day <= maxDays; day++)
        {
            ct.ThrowIfCancellationRequested();
            await _host.Ecology.AdvanceAtAsync(_pos, 1, 1, TimeSpan.FromSeconds(9), ct).ConfigureAwait(false);
            BerryBushReading current = Read();
            if (current.State != initial) return (current, day);
        }

        throw new TimeoutException($"The berry bush at {_pos} did not leave state '{initial}' within {maxDays} game days.");
    }
}

/// <summary>A tree sapling's native growth stage and resulting tree block.</summary>
public sealed class SaplingFacade
{
    private readonly EmbeddedServerHost _host;
    private readonly BlockPos _pos;

    internal SaplingFacade(EmbeddedServerHost host, BlockPos pos)
    {
        _host = host;
        _pos = pos;
    }

    /// <summary>Reads the current sapling stage and its calendar deadline.</summary>
    [TimeDomain(TimeDomain.Ticks | TimeDomain.Calendar | TimeDomain.Random)]
    public SaplingReading Read()
    {
        return _host.RunOnGameThread(() =>
        {
            object sapling = _host.Ecology.RequireBlockEntityOnGameThread(_pos, EcologySystems.Sapling);
            return new SaplingReading(
                _host.Server.GetBlock(_pos).Code.ToString(),
                Convert.ToString(GameMembers.Get(sapling, "stage"), System.Globalization.CultureInfo.InvariantCulture)
                    ?? throw new InvalidOperationException("The sapling stage is null."),
                Convert.ToDouble(GameMembers.Get(sapling, "totalHoursTillGrowth"), System.Globalization.CultureInfo.InvariantCulture));
        });
    }

    /// <summary>Advances the sapling's native listener until it becomes a tree or the limit expires.</summary>
    /// <param name="maxDays">Maximum calendar days to advance.</param>
    /// <param name="ct">Cancels between daily advances.</param>
    /// <returns>The block code at the planting position and days played.</returns>
    [TimeDomain(TimeDomain.Ticks | TimeDomain.Calendar | TimeDomain.Dt | TimeDomain.Random | TimeDomain.Background)]
    public async Task<(string BlockCode, double DaysPlayed)> GrowAsync(int maxDays = 365, CancellationToken ct = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxDays);
        SaplingReading initial = Read();
        BlockPos min = _pos.AddCopy(-32, 0, -32);
        BlockPos max = _pos.AddCopy(32, 32, 32);
        await _host.EnsureChunksLoadedAsync(min, max, ct: ct).ConfigureAwait(false);
        EnsureSaplingAreaLoaded();
        for (int day = 1; day <= maxDays; day++)
        {
            ct.ThrowIfCancellationRequested();
            await _host.Ecology.AdvanceAtAsync(_pos, 1, 1, TimeSpan.FromSeconds(3), ct).ConfigureAwait(false);
            bool stillSapling = _host.RunOnGameThread(() => _host.GetBlockEntity(_pos) is { } entity
                && EcologyDriver.TypeMatches(entity, EcologySystems.Sapling));
            if (!stillSapling)
            {
                string grownBlock = _host.Ecology.BlockCode(_pos);
                if (string.Equals(grownBlock, initial.BlockCode, StringComparison.Ordinal))
                    throw new InvalidOperationException($"The sapling block entity disappeared at {_pos}, but the block did not change from {initial.BlockCode}.");
                if (string.Equals(grownBlock, "game:air", StringComparison.Ordinal))
                    throw new InvalidOperationException($"The sapling at {_pos} disappeared without leaving a tree block.");
                return (grownBlock, day);
            }
        }

        throw new TimeoutException($"The sapling at {_pos} did not grow into a tree within {maxDays} game days.");
    }

    private void EnsureSaplingAreaLoaded()
    {
        _host.RunOnGameThread(() =>
        {
            ICoreServerAPI api = (ICoreServerAPI)_host.Server.Api;
            foreach (BlockFacing facing in BlockFacing.HORIZONTALS)
            {
                BlockPos edge = _pos.AddCopy(facing.Normali.X * 32, 0, facing.Normali.Z * 32);
                if (api.World.BlockAccessor.GetChunkAtBlockPos(edge) is null)
                    throw new InvalidOperationException($"Sapling growth at {_pos} needs the chunk at {edge} loaded for its native four-direction tree clearance check.");
            }
        });
    }
}

/// <summary>A native fruit tree's seasonal state and fruit harvest interaction.</summary>
public sealed class FruitTreeFacade
{
    private const int HarvestHoldMilliseconds = 1150;
    private readonly EmbeddedServerHost _host;
    private readonly BlockPos _at;

    internal FruitTreeFacade(EmbeddedServerHost host, BlockPos at)
    {
        _host = host;
        _at = at;
    }

    /// <summary>Reads the tree's root, registered type and seasonal state.</summary>
    [TimeDomain(TimeDomain.Ticks | TimeDomain.Calendar | TimeDomain.Random)]
    public FruitTreeReading Read()
    {
        return _host.RunOnGameThread(() =>
        {
            (BlockPos rootPos, string treeType, object part, object root) = RootOnGameThread();
            object properties = Properties(root, treeType);
            double progress = Convert.ToDouble(GameMembers.Call(root, "GetCurrentStateProgress", treeType), System.Globalization.CultureInfo.InvariantCulture);
            string state = Convert.ToString(GameMembers.Get(properties, "State"), System.Globalization.CultureInfo.InvariantCulture)
                ?? throw new InvalidOperationException("The fruit tree seasonal state is null.");
            string foliageState = Convert.ToString(GameMembers.Get(part, "FoliageState"), System.Globalization.CultureInfo.InvariantCulture)
                ?? throw new InvalidOperationException("The fruit tree foliage state is null.");
            string partType = Convert.ToString(GameMembers.Get(part, "PartType"), System.Globalization.CultureInfo.InvariantCulture)
                ?? throw new InvalidOperationException("The fruit tree part type is null.");
            return new FruitTreeReading(rootPos, treeType, state, foliageState, partType, progress);
        });
    }

    /// <summary>Advances the calendar and root listener until the requested native seasonal state.</summary>
    /// <param name="state">The game's state name, such as <c>Ripe</c>.</param>
    /// <param name="maxDays">Maximum calendar days to advance.</param>
    /// <param name="ct">Cancels between daily advances.</param>
    [TimeDomain(TimeDomain.Ticks | TimeDomain.Calendar | TimeDomain.Dt | TimeDomain.Random)]
    public async Task<FruitTreeReading> AdvanceToAsync(string state = "Ripe", int maxDays = 365, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(state);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxDays);
        if (!EcologySystems.FruitTreeStates.Contains(state))
            throw new ArgumentException($"'{state}' is not a Vintage Story fruit-tree state.", nameof(state));
        FruitTreeReading reading = Read();
        for (int day = 0; day < maxDays && !string.Equals(reading.State, state, StringComparison.OrdinalIgnoreCase); day++)
        {
            ct.ThrowIfCancellationRequested();
            await _host.Ecology.AdvanceAtAsync(reading.Root, 1, 1, TimeSpan.FromSeconds(11), ct).ConfigureAwait(false);
            reading = Read();
        }

        if (!string.Equals(reading.State, state, StringComparison.OrdinalIgnoreCase))
            throw new TimeoutException($"The fruit tree at {_at} remained in state '{reading.State}' after {maxDays} game days; requested '{state}'.");
        return reading;
    }

    /// <summary>Uses the game's timed interaction on this ripe branch or foliage and returns delivered fruit.</summary>
    /// <param name="player">The player who harvests the fruit.</param>
    /// <param name="maxTicks">Maximum server ticks to accept and finish the native harvest interaction.</param>
    /// <param name="ct">Cancels the interaction.</param>
    [TimeDomain(TimeDomain.Ticks | TimeDomain.Dt | TimeDomain.Random)]
    public async Task<int> HarvestAsync(ServerTestPlayer player, int maxTicks = 200, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxTicks);
        using VirtualClock? harvestClock = _host.VirtualClock is null
            ? _host.UseVirtualClock(tickMs: 50, followCalendar: false)
            : null;
        BlockPos rootPos = RootPosition();
        int fruit = await HarvestPartAsync(player, _at, rootPos, maxTicks, ct).ConfigureAwait(false);
        global::Zaldaryon.Pharos.Metrics.Metrics.Count("ecology.fruit", fruit);
        return fruit;
    }

    /// <summary>Harvests every currently ripe part connected to this tree root and records one tree yield sample.</summary>
    /// <param name="player">The player who harvests the fruit.</param>
    /// <param name="approach">Moves the player within reach of a part when needed. The caller owns restoring the player's position.</param>
    /// <param name="maxTicks">Maximum server ticks to accept and finish each native harvest interaction.</param>
    /// <param name="ct">Cancels between parts and during an interaction.</param>
    /// <remarks>
    /// The driver loads a bounded canopy area and a one-chunk boundary halo, then reads native block entities in those chunks. Parts outside or at the search boundary are rejected so a truncated tree cannot produce a partial per-tree sample. If a pick fails after earlier parts were harvested, those native harvests remain and no per-tree sample is recorded.
    /// </remarks>
    [TimeDomain(TimeDomain.Ticks | TimeDomain.Dt | TimeDomain.Random | TimeDomain.Background)]
    public async Task<int> HarvestTreeAsync(
        ServerTestPlayer player,
        System.Func<BlockPos, CancellationToken, Task>? approach = null,
        int maxTicks = 200,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxTicks);
        BlockPos rootPos = RootPosition();
        CanopyBounds bounds = GetCanopyBounds(rootPos);
        await _host.EnsureChunksLoadedAsync(bounds.SearchMin, bounds.SearchMax, ct: ct).ConfigureAwait(false);

        IReadOnlyList<TreePart> ripeParts = FindRipeParts(rootPos, bounds);
        if (ripeParts.Count == 0)
            throw new InvalidOperationException($"The fruit tree at {rootPos} has no ripe, harvestable branches or foliage.");

        if (approach is null)
        {
            TreePart? unreachable = ripeParts.FirstOrDefault(part => !WithinPickingRange(player, part.Position));
            if (unreachable is not null)
                throw new InvalidOperationException($"The ripe part at {unreachable.Position} is outside the player's picking range. Move the player or provide an approach callback.");
        }

        using VirtualClock? harvestClock = _host.VirtualClock is null
            ? _host.UseVirtualClock(tickMs: 50, followCalendar: false)
            : null;
        int totalFruit = 0;
        foreach (TreePart part in ripeParts)
        {
            ct.ThrowIfCancellationRequested();
            if (!WithinPickingRange(player, part.Position))
            {
                if (approach is null) throw new InvalidOperationException($"The ripe part at {part.Position} is outside the player's picking range.");
                await approach(EcologyDriver.Copy(part.Position), ct).ConfigureAwait(false);
            }
            totalFruit = checked(totalFruit + await HarvestPartAsync(player, part.Position, rootPos, maxTicks, ct).ConfigureAwait(false));
        }

        if (totalFruit <= 0) throw new InvalidOperationException($"Harvesting the ripe canopy at {rootPos} delivered no fruit to the player's inventory.");
        global::Zaldaryon.Pharos.Metrics.Metrics.Count("ecology.fruit", totalFruit);
        global::Zaldaryon.Pharos.Metrics.Metrics.Record("ecology.fruit_per_tree", totalFruit, MetricUnit.Ratio);
        return totalFruit;
    }

    private async Task<int> HarvestPartAsync(ServerTestPlayer player, BlockPos position, BlockPos expectedRoot, int maxTicks, CancellationToken ct)
    {
        (bool Ripe, string PartType, string[] FruitCodes) state = _host.RunOnGameThread(() =>
        {
            object part = RequirePartForRootOnGameThread(position, expectedRoot);
            return (
                string.Equals(Convert.ToString(GameMembers.Get(part, "FoliageState"), System.Globalization.CultureInfo.InvariantCulture), "Ripe", StringComparison.Ordinal),
                Convert.ToString(GameMembers.Get(part, "PartType"), System.Globalization.CultureInfo.InvariantCulture) ?? string.Empty,
                ReadFruitCodes(part, _host.Server.Api.World));
        });
        if (!state.Ripe) throw new InvalidOperationException($"The fruit tree part at {position} is not ripe foliage.");
        if (string.Equals(state.PartType, "Stem", StringComparison.Ordinal))
            throw new InvalidOperationException($"The ripe fruit tree part at {position} is a stem, which Vintage Story does not allow the player to harvest.");
        if (!WithinPickingRange(player, position))
            throw new InvalidOperationException($"The ripe part at {position} is outside the player's picking range.");

        Dictionary<string, int> before = CountInventory(player);
        (EntityPlayer Entity, float Yaw, float Pitch) aim = _host.RunOnGameThread(() =>
        {
            EntityPlayer entity = player.Entity!;
            float yaw = entity.Pos.Yaw;
            float pitch = entity.Pos.Pitch;
            double dx = position.X + 0.5 - entity.Pos.X;
            double dz = position.Z + 0.5 - entity.Pos.Z;
            double dy = position.Y + 0.5 - (entity.Pos.Y + entity.LocalEyePos.Y);
            entity.Pos.Yaw = (float)Math.Atan2(-dx, -dz);
            entity.Pos.Pitch = (float)Math.Atan2(dy, Math.Max(0.001, Math.Sqrt(dx * dx + dz * dz)));
            return (entity, yaw, pitch);
        });
        string stateAfter = string.Empty;
        string? interactionFailure = null;
        int tickMilliseconds = _host.VirtualClock?.TickMs
            ?? throw new InvalidOperationException("Fruit-tree harvesting requires an active virtual clock.");
        if (tickMilliseconds <= 0) throw new InvalidOperationException($"The server tick duration must be positive, found {tickMilliseconds} ms.");
        int holdTicks = Math.Max(1, (int)Math.Ceiling((double)HarvestHoldMilliseconds / tickMilliseconds));
        try
        {
            foreach (BlockFacing face in BlockFacing.ALLFACES)
            {
                ct.ThrowIfCancellationRequested();
                // Native fruit-tree parts need more than 1.1 simulated seconds and end the interaction at 1.3 seconds.
                BotResult harvested = await player.Bot.UseBlockForAsync(position, ticks: holdTicks, face: face, maxTicks: maxTicks, ct: ct).ConfigureAwait(false);
                if (!harvested.Accepted)
                {
                    interactionFailure = harvested.Reason ?? harvested.Error?.Code;
                    continue;
                }

                stateAfter = _host.RunOnGameThread(() =>
                {
                    object currentPart = RequirePartForRootOnGameThread(position, expectedRoot);
                    return Convert.ToString(GameMembers.Get(currentPart, "FoliageState"), System.Globalization.CultureInfo.InvariantCulture) ?? string.Empty;
                });
                if (string.Equals(stateAfter, "Plain", StringComparison.Ordinal)) break;
            }
        }
        finally
        {
            _host.RunOnGameThread(() =>
            {
                if (player.IsConnected && ReferenceEquals(player.Entity, aim.Entity))
                {
                    aim.Entity.Pos.Yaw = aim.Yaw;
                    aim.Entity.Pos.Pitch = aim.Pitch;
                }
            });
        }
        if (!string.Equals(stateAfter, "Plain", StringComparison.Ordinal))
            throw new InvalidOperationException(interactionFailure
                ?? $"The native harvest interaction left fruit tree part at {position} (part type {state.PartType}) in state '{stateAfter}'.");

        Dictionary<string, int> after = CountInventory(player);
        int fruit = state.FruitCodes.Sum(code => Math.Max(0, after.GetValueOrDefault(code) - before.GetValueOrDefault(code)));
        if (fruit <= 0) throw new InvalidOperationException($"Harvesting ripe foliage at {position} delivered no fruit to the player's inventory.");
        return fruit;
    }

    private CanopyBounds GetCanopyBounds(BlockPos rootPos) => _host.RunOnGameThread(() =>
    {
        IBlockAccessor blocks = _host.Server.Api.World.BlockAccessor;
        int chunkSize = GlobalConstants.ChunkSize;
        BlockPos scanMin = rootPos.AddCopy(-16, 0, -16);
        BlockPos scanMax = rootPos.AddCopy(16, 16, 16);
        BlockPos searchMin = ClipToWorld(scanMin.AddCopy(-chunkSize, -chunkSize, -chunkSize), blocks);
        BlockPos searchMax = ClipToWorld(scanMax.AddCopy(chunkSize, chunkSize, chunkSize), blocks);
        return new CanopyBounds(scanMin, scanMax, searchMin, searchMax);
    });

    private static BlockPos ClipToWorld(BlockPos position, IBlockAccessor blocks)
    {
        position.X = Math.Clamp(position.X, 0, blocks.MapSizeX - 1);
        position.Y = Math.Clamp(position.Y, 0, blocks.MapSizeY - 1);
        position.Z = Math.Clamp(position.Z, 0, blocks.MapSizeZ - 1);
        return position;
    }

    private IReadOnlyList<TreePart> FindRipeParts(BlockPos rootPos, CanopyBounds bounds)
    {
        return _host.RunOnGameThread(() =>
        {
            ICoreServerAPI api = (ICoreServerAPI)_host.Server.Api;
            BlockPos min = bounds.ScanMin;
            BlockPos max = bounds.ScanMax;
            List<TreePart> allParts = [];
            int chunkSize = GlobalConstants.ChunkSize;
            BlockPos searchMin = bounds.SearchMin;
            BlockPos searchMax = bounds.SearchMax;
            int minChunkX = ChunkCoordinate(searchMin.X, chunkSize);
            int maxChunkX = ChunkCoordinate(searchMax.X, chunkSize);
            int minChunkY = ChunkCoordinate(searchMin.Y, chunkSize);
            int maxChunkY = ChunkCoordinate(searchMax.Y, chunkSize);
            int minChunkZ = ChunkCoordinate(searchMin.Z, chunkSize);
            int maxChunkZ = ChunkCoordinate(searchMax.Z, chunkSize);
            HashSet<BlockEntity> seen = [];
            for (int chunkX = minChunkX; chunkX <= maxChunkX; chunkX++)
            for (int chunkY = minChunkY; chunkY <= maxChunkY; chunkY++)
            for (int chunkZ = minChunkZ; chunkZ <= maxChunkZ; chunkZ++)
            {
                IWorldChunk chunk = api.World.BlockAccessor.GetChunk(chunkX, chunkY, chunkZ)
                    ?? throw new InvalidOperationException($"The fruit tree canopy chunk {chunkX},{chunkY},{chunkZ} was not loaded.");
                foreach (BlockEntity part in chunk.BlockEntities.Values)
                {
                    if (!seen.Add(part) || part.Pos.dimension != rootPos.dimension
                        || part.Pos.X < searchMin.X || part.Pos.X > searchMax.X
                        || part.Pos.Y < searchMin.Y || part.Pos.Y > searchMax.Y
                        || part.Pos.Z < searchMin.Z || part.Pos.Z > searchMax.Z
                        || !EcologyDriver.TypeMatches(part, EcologySystems.FruitTreePart)) continue;

                    Vec3i offset = (Vec3i)(GameMembers.Get(part, "RootOff")
                        ?? throw new InvalidOperationException($"The fruit tree part at {part.Pos} has no root offset."));
                    BlockPos partRoot = part.Pos.AddCopy(offset.X, offset.Y, offset.Z);
                    if (partRoot.dimension != rootPos.dimension || !partRoot.Equals(rootPos)) continue;

                    if (part.Pos.X < min.X || part.Pos.X > max.X || part.Pos.Y < min.Y || part.Pos.Y > max.Y || part.Pos.Z < min.Z || part.Pos.Z > max.Z)
                        throw new InvalidOperationException($"The fruit tree at {rootPos} extends beyond the 16-block harvest scan area at {part.Pos}; enlarge the loaded canopy area before harvesting.");

                    string foliage = Convert.ToString(GameMembers.Get(part, "FoliageState"), System.Globalization.CultureInfo.InvariantCulture) ?? string.Empty;
                    string partType = Convert.ToString(GameMembers.Get(part, "PartType"), System.Globalization.CultureInfo.InvariantCulture) ?? string.Empty;
                    allParts.Add(new TreePart(EcologyDriver.Copy(part.Pos), foliage, partType));
                }
            }

            TreePart? boundary = allParts.FirstOrDefault(part =>
                part.Position.X == min.X || part.Position.X == max.X
                || part.Position.Y == max.Y
                || part.Position.Z == min.Z || part.Position.Z == max.Z);
            if (boundary is not null)
                throw new InvalidOperationException($"The fruit tree at {rootPos} reaches the 16-block harvest scan boundary at {boundary.Position}; increase the loaded canopy area before harvesting.");

            return allParts
                .Where(part => string.Equals(part.FoliageState, "Ripe", StringComparison.Ordinal)
                    && !string.Equals(part.PartType, "Stem", StringComparison.Ordinal))
                .OrderBy(part => part.Position.Y)
                .ThenBy(part => part.Position.X)
                .ThenBy(part => part.Position.Z)
                .ToArray();
        });
    }

    private bool WithinPickingRange(ServerTestPlayer player, BlockPos position) => _host.RunOnGameThread(() =>
    {
        EntityPlayer entity = player.Entity ?? throw new InvalidOperationException($"Player {player.PlayerName} has no live entity.");
        if (player.Player is null || !player.IsConnected) throw new InvalidOperationException($"Player {player.PlayerName} is not connected.");
        if (entity.Pos.Dimension != position.dimension) return false;
        double eyeX = entity.Pos.X + entity.LocalEyePos.X;
        double eyeY = entity.Pos.Y + entity.LocalEyePos.Y;
        double eyeZ = entity.Pos.Z + entity.LocalEyePos.Z;
        double dx = position.X + 0.5 - eyeX;
        double dy = position.Y + 0.5 - eyeY;
        double dz = position.Z + 0.5 - eyeZ;
        double range = player.Player.WorldData.PickingRange;
        return dx * dx + dy * dy + dz * dz <= range * range;
    });

    private object RequirePartForRootOnGameThread(BlockPos position, BlockPos expectedRoot)
    {
        object part = _host.Ecology.RequireBlockEntityOnGameThread(position, EcologySystems.FruitTreePart);
        Vec3i offset = (Vec3i)(GameMembers.Get(part, "RootOff")
            ?? throw new InvalidOperationException($"The fruit tree part at {position} has no root offset."));
        BlockPos actualRoot = position.AddCopy(offset.X, offset.Y, offset.Z);
        if (actualRoot.dimension != expectedRoot.dimension || !actualRoot.Equals(expectedRoot))
            throw new InvalidOperationException($"The fruit tree part at {position} now belongs to root {actualRoot}, not {expectedRoot}.");
        return part;
    }

    private sealed record TreePart(BlockPos Position, string FoliageState, string PartType);
    private sealed record CanopyBounds(BlockPos ScanMin, BlockPos ScanMax, BlockPos SearchMin, BlockPos SearchMax);

    private static int ChunkCoordinate(int block, int chunkSize)
    {
        int quotient = Math.DivRem(block, chunkSize, out int remainder);
        return remainder < 0 ? quotient - 1 : quotient;
    }

    private BlockPos RootPosition() => _host.RunOnGameThread(() => RootOnGameThread().RootPos);

    private (BlockPos RootPos, string TreeType, object Part, object Root) RootOnGameThread()
    {
        object part = _host.Ecology.RequireBlockEntityOnGameThread(_at, EcologySystems.FruitTreePart);
        Vec3i offset = (Vec3i)(GameMembers.Get(part, "RootOff")
            ?? throw new InvalidOperationException("The fruit tree part has no root offset."));
        BlockPos rootPos = _at.AddCopy(offset.X, offset.Y, offset.Z);
        object rootBranch = _host.GetBlockEntity(rootPos)
            ?? throw new InvalidOperationException($"The fruit tree root block entity is missing at {rootPos}.");
        string treeType = Convert.ToString(GameMembers.Get(part, "TreeType"), System.Globalization.CultureInfo.InvariantCulture)
            ?? throw new InvalidOperationException("The fruit tree part has no tree type.");
        object rootBehavior = ((IEnumerable)(GameMembers.Get(rootBranch, "Behaviors")
            ?? throw new InvalidOperationException("The fruit tree root has no behavior list.")))
            .Cast<object>()
            .FirstOrDefault(behavior => behavior.GetType().FullName == "Vintagestory.GameContent.FruitTreeRootBH")
            ?? throw new InvalidOperationException($"The fruit tree at {rootPos} has no native root behavior.");
        _ = Properties(rootBehavior, treeType);
        return (rootPos, treeType, part, rootBehavior);
    }

    private static object Properties(object root, string treeType)
    {
        IDictionary props = (IDictionary)(GameMembers.Get(root, "propsByType")
            ?? throw new InvalidOperationException("The fruit tree root has no properties."));
        return props[treeType] ?? throw new InvalidOperationException($"The fruit tree root has no properties for '{treeType}'.");
    }

    private static string[] ReadFruitCodes(object part, IWorldAccessor world)
    {
        object? treeTypeValue = GameMembers.Get(part, "TreeType");
        string treeType = Convert.ToString(treeTypeValue, System.Globalization.CultureInfo.InvariantCulture)
            ?? throw new InvalidOperationException("The fruit tree block has no tree type.");
        Block block = (Block)(GameMembers.Get(part, "Block")
            ?? throw new InvalidOperationException("The fruit tree part has no block."));
        string? branchCode = block.Attributes["branchBlock"].AsString();
        Block branch = branchCode == null
            ? block
            : world.GetBlock(AssetLocation.Create(branchCode, block.Code.Domain))
                ?? throw new InvalidOperationException($"The fruit tree branch block '{branchCode}' is missing.");
        object typeProps = GameMembers.Get(branch, "TypeProps")
            ?? throw new InvalidOperationException($"The fruit tree branch '{branch.Code}' has no type properties.");
        object props = ((IDictionary)typeProps)[treeType]
            ?? throw new InvalidOperationException($"The fruit tree branch '{branch.Code}' has no properties for '{treeType}'.");
        IEnumerable fruitStacks = (IEnumerable)(GameMembers.Get(props, "FruitStacks")
            ?? throw new InvalidOperationException($"The fruit tree '{treeType}' has no fruit stacks."));
        List<string> codes = [];
        foreach (object stack in fruitStacks)
        {
            object? item = GameMembers.Get(stack, "ResolvedItemstack");
            object? collectible = item == null ? null : GameMembers.Get(item, "Collectible");
            object? code = collectible == null ? null : GameMembers.Get(collectible, "Code");
            if (code != null) codes.Add(code.ToString()!);
        }
        return [.. codes.Distinct(StringComparer.Ordinal)];
    }

    private Dictionary<string, int> CountInventory(ServerTestPlayer player) => _host.RunOnGameThread(() =>
        player.Player!.InventoryManager.Inventories.Values
            .Where(inventory => inventory.ClassName != GlobalConstants.creativeInvClassName)
            .SelectMany(inventory => inventory)
            .Where(slot => !slot.Empty && slot.Itemstack?.Collectible != null)
            .GroupBy(slot => slot.Itemstack!.Collectible.Code.ToString(), StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.Sum(slot => slot.Itemstack!.StackSize), StringComparer.Ordinal));
}
