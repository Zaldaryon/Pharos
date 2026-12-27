using System.Reflection;
using HarmonyLib;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.Server;

namespace Zaldaryon.Pharos.Server;

/// <summary>Native accessor variants to compare against the ordinary accessor.</summary>
[Flags]
public enum AccessorKind
{
    /// <summary>Ordinary immediate updates.</summary>
    Plain = 1,
    /// <summary>Staged, synchronized and relit updates.</summary>
    Bulk = 2,
    /// <summary>Minimal bulk update, without ordinary placement callbacks.</summary>
    BulkMinimal = 4,
    /// <summary>Undoable bulk updates.</summary>
    Revertable = 8,
    /// <summary>Prefetched read cache.</summary>
    Prefetch = 16,
    /// <summary>Chunk-caching accessor.</summary>
    Caching = 32,
    /// <summary>Native worldgen accessor, using its loaded-column path.</summary>
    Worldgen = 64,
    /// <summary>Every in-game accessor variant.</summary>
    Runtime = Plain | Bulk | BulkMinimal | Revertable | Prefetch | Caching,
    /// <summary>Runtime variants and the worldgen accessor.</summary>
    All = Runtime | Worldgen
}

/// <summary>Observations from one native accessor run.</summary>
public sealed class AccessorOutcome
{
    internal AccessorOutcome(AccessorKind kind, int staged, int commitCalls, int historyEntries, bool? clientSynced,
        IReadOnlyList<string> differences)
    {
        Kind = kind;
        Staged = staged;
        BeforeCommitCalls = commitCalls;
        HistoryEntries = historyEntries;
        ClientSynced = clientSynced;
        Differences = differences;
    }
    /// <summary>The actual accessor variant.</summary>
    public AccessorKind Kind { get; }
    /// <summary>Staged blocks observed before the kit's commit.</summary>
    public int Staged { get; }
    /// <summary>Number of native BeforeCommit callbacks.</summary>
    public int BeforeCommitCalls { get; }
    /// <summary>Native history entries, or zero for accessors without history.</summary>
    public int HistoryEntries { get; }
    /// <summary>Whether client block, decor and block-entity presence matched; null if no rendering session was provided.</summary>
    public bool? ClientSynced { get; }
    /// <summary>Concrete discrepancies relative to the ordinary accessor.</summary>
    public IReadOnlyList<string> Differences { get; }
}

/// <summary>The complete comparison, with distinct observations for each requested native accessor.</summary>
public sealed class AccessorReport
{
    internal AccessorReport(IReadOnlyList<AccessorOutcome> outcomes)
    {
        Outcomes = outcomes;
        Differences = Array.AsReadOnly(outcomes.SelectMany(o => o.Differences).ToArray());
    }
    /// <summary>Ordinary reference and every selected variant.</summary>
    public IReadOnlyList<AccessorOutcome> Outcomes { get; }
    /// <summary>All concrete discrepancies.</summary>
    public IReadOnlyList<string> Differences { get; }
}

/// <summary>Runs a bounded edit through real server accessors, restoring the same baseline each time.</summary>
public static class AccessorContract
{
    private static readonly AccessorKind[] s_kinds =
        [AccessorKind.Plain, AccessorKind.Bulk, AccessorKind.BulkMinimal, AccessorKind.Revertable,
            AccessorKind.Prefetch, AccessorKind.Caching, AccessorKind.Worldgen];
    private sealed record Cell(int Solid, int Fluid, string? Entity, string Decors, int BlockLight, int SunLight);
    private sealed record Result(Cell[] Cells, HashSet<string> Placed, HashSet<string> Neighbours,
        int Staged, int CommitCalls, int HistoryEntries, bool? Synced, bool? UndoRestored, bool? RedoRestored);

    /// <summary>Executes the same synchronous edit against each native accessor on a loaded region.</summary>
    /// <remarks>
    /// The callback must confine its edits to the box, must not capture an accessor, and must not advance the simulation.
    /// The kit commits staged changes, observes native callbacks, waits for relighting, and restores the world even on failure.
    /// A supplied loopback session additionally checks synchronization by advancing frames.
    /// The worldgen variant exercises native writes to already-loaded columns, not a full generation pass.
    /// Native worldgen ignores dimension offsets, so selecting it for a non-main dimension is rejected.
    /// </remarks>
    [TimeDomain(TimeDomain.Ticks | TimeDomain.Random | TimeDomain.Background)]
    public static async Task<AccessorReport> RunAsync(
        EmbeddedServerHost host, BlockPos min, BlockPos max, Action<IBlockAccessor> edit,
        AccessorKind kinds = AccessorKind.All, ClientServerLoopbackSession? session = null,
        int maxFrames = 120, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(edit);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxFrames);
        if (kinds == 0 || (kinds & ~AccessorKind.All) != 0) throw new ArgumentOutOfRangeException(nameof(kinds));
        if (session != null && (!session.IsConnected || session.NativeServer != host))
            throw new ArgumentException("The rendering session must be joined to this host.", nameof(session));
        BlockPos[] positions = Positions(min, max);
        if ((kinds & AccessorKind.Worldgen) != 0 && positions[0].dimension != 0)
            throw new ArgumentException("The game's worldgen accessor does not support dimension-adjusted writes.", nameof(kinds));
        ct.ThrowIfCancellationRequested();
        await host.World.WaitForRelightAsync(ct: ct).ConfigureAwait(false);
        Cell[] baseline = ReadServer(host, positions);
        WorldSnapshot snapshot = host.TakeSnapshot();
        List<AccessorOutcome> outcomes = [];
        Result? plain = null;
        try
        {
            foreach (AccessorKind kind in s_kinds)
            {
                if (kind != AccessorKind.Plain && (kind & kinds) == 0) continue;
                ct.ThrowIfCancellationRequested();
                host.RestoreSnapshot(snapshot);
                await host.World.WaitForRelightAsync(ct: ct).ConfigureAwait(false);
                if (session != null)
                    await session.WaitStepUntilAsync(() => ClientMatches(session, positions, baseline), maxFrames,
                        conditionDescription: "accessor baseline on client", ct: ct).ConfigureAwait(false);

                Result result = await Execute(host, positions, edit, kind, baseline, session, maxFrames, ct).ConfigureAwait(false);
                plain ??= result;
                List<string> differences = [];
                for (int i = 0; i < positions.Length; i++)
                {
                    Cell expected = plain.Cells[i], actual = result.Cells[i];
                    string prefix = $"{kind} at {positions[i]}";
                    if (expected.Solid != actual.Solid) differences.Add($"{prefix}: solid block expected {expected.Solid}, got {actual.Solid}");
                    if (expected.Fluid != actual.Fluid) differences.Add($"{prefix}: fluid block expected {expected.Fluid}, got {actual.Fluid}");
                    if (expected.Entity != actual.Entity) differences.Add($"{prefix}: block-entity tree differs");
                    if (expected.Decors != actual.Decors) differences.Add($"{prefix}: decors differ");
                    if (expected.BlockLight != actual.BlockLight || expected.SunLight != actual.SunLight)
                        differences.Add($"{prefix}: light expected {expected.BlockLight}/{expected.SunLight}, got {actual.BlockLight}/{actual.SunLight}");
                }
                foreach (string missing in plain.Placed.Except(result.Placed).Order(StringComparer.Ordinal))
                    differences.Add($"{kind}: OnBlockPlaced missing at {missing}");
                foreach (string extra in result.Placed.Except(plain.Placed).Order(StringComparer.Ordinal))
                    differences.Add($"{kind}: additional OnBlockPlaced at {extra}");
                foreach (string missing in plain.Neighbours.Except(result.Neighbours).Order(StringComparer.Ordinal))
                    differences.Add($"{kind}: missing neighbour update {missing}");
                foreach (string extra in result.Neighbours.Except(plain.Neighbours).Order(StringComparer.Ordinal))
                    differences.Add($"{kind}: additional neighbour update {extra}");
                if (result.Synced == false) differences.Add($"{kind}: client did not synchronize within {maxFrames} frames");
                if (result.UndoRestored == false) differences.Add($"{kind}: undo did not restore block layers, decor and block-entity trees");
                if (result.RedoRestored == false) differences.Add($"{kind}: redo did not restore block layers, decor and block-entity trees");
                outcomes.Add(new AccessorOutcome(kind, result.Staged, result.CommitCalls, result.HistoryEntries, result.Synced, differences.AsReadOnly()));
            }
        }
        finally
        {
            host.RestoreSnapshot(snapshot);
        }
        if (session != null)
            await session.WaitStepUntilAsync(() => ClientMatches(session, positions, baseline), maxFrames,
                conditionDescription: "restored accessor baseline on client", ct: ct).ConfigureAwait(false);
        return new AccessorReport(outcomes.AsReadOnly());
    }

    internal static BlockPos[] Positions(BlockPos min, BlockPos max)
    {
        ArgumentNullException.ThrowIfNull(min);
        ArgumentNullException.ThrowIfNull(max);
        long w = (long)max.X - min.X + 1, h = (long)max.Y - min.Y + 1, d = (long)max.Z - min.Z + 1;
        const int limit = 65_536;
        if (min.dimension != max.dimension || min.X < 0 || min.Y < 0 || min.Z < 0 ||
            w <= 0 || h <= 0 || d <= 0 || w > limit || h > limit || d > limit || w * h * d > limit)
            throw new ArgumentOutOfRangeException(nameof(max), "Use an ordered box of at most 65,536 cells in a single dimension.");
        List<BlockPos> cells = new((int)(w * h * d));
        for (int dy = 0; dy < h; dy++)
            for (int dz = 0; dz < d; dz++)
                for (int dx = 0; dx < w; dx++) cells.Add(min.AddCopy(dx, dy, dz));
        return cells.ToArray();
    }

    private static async Task<Result> Execute(EmbeddedServerHost host, BlockPos[] positions, Action<IBlockAccessor> edit,
        AccessorKind kind, Cell[] baseline, ClientServerLoopbackSession? session, int maxFrames, CancellationToken ct)
    {
        var placed = new HashSet<string>(StringComparer.Ordinal);
        var neighbours = new HashSet<string>(StringComparer.Ordinal);
        BlockPos min = positions[0], max = positions[^1];
        int radius = Math.Max(max.X - min.X, Math.Max(max.Y - min.Y, max.Z - min.Z)) + 1;
        int staged = 0, commits = 0, history = 0;
        IBlockAccessorRevertable? revertable = null;
        using (NeighbourUpdateTrace trace = host.Blocks.TraceNeighbourUpdates(min, radius))
        {
            host.RunOnGameThread(() =>
            {
                IWorldAccessor world = host.Api.World;
                PlacementObservation.Install(world.Blocks);
                IBlockAccessor access = kind switch
                {
                    AccessorKind.Plain => world.BlockAccessor,
                    AccessorKind.Bulk => world.GetBlockAccessorBulkUpdate(true, true),
                    AccessorKind.BulkMinimal => world.GetBlockAccessorBulkMinimalUpdate(true),
                    AccessorKind.Revertable => world.GetBlockAccessorRevertable(true, true),
                    AccessorKind.Prefetch => world.GetBlockAccessorPrefetch(true, true),
                    AccessorKind.Caching => world.GetCachingBlockAccessor(true, true),
                    AccessorKind.Worldgen => host.CreateWorldgenAccessor(),
                    _ => throw new ArgumentOutOfRangeException(nameof(kind))
                };
                IBulkBlockAccessor? bulk = access as IBulkBlockAccessor;
                ICachingBlockAccessor? cache = access as ICachingBlockAccessor;
                IWorldGenBlockAccessor? worldgen = access as IWorldGenBlockAccessor;
                revertable = access as IBlockAccessorRevertable;
                void BeforeCommit(IBulkBlockAccessor _) => commits++;
                if (bulk != null) bulk.BeforeCommit += BeforeCommit;
                // Worldgen writes may access generation queues, so no generation worker may own this region.
                bool suspended = false;
                List<(ServerMapChunk Map, List<Vec4i>? Lights, List<BlockPos> Updates, HashSet<BlockPos> Entities)> scheduled = [];
                try
                {
                    if (worldgen != null)
                    {
                        suspended = host.Server.Suspend(true, 10000);
                        if (!suspended) throw new InvalidOperationException("Could not pause world generation before testing the loaded-column path.");
                        worldgen.BeginColumn();
                        // The loaded-column fallback can queue light/BE work in map chunks.
                        // These queues are not ordinary block-accessor state and must not leak to the next variant.
                        int size = world.BlockAccessor.ChunkSize;
                        foreach (var column in positions.Select(p => (p.X / size, p.Z / size)).Distinct())
                        {
                            if (world.BlockAccessor.GetMapChunk(column.Item1, column.Item2) is ServerMapChunk map)
                                scheduled.Add((map, map.ScheduledBlockLightUpdates?.ToList(),
                                    map.ScheduledBlockUpdates.Select(p => p.Copy()).ToList(),
                                    map.NewBlockEntities.Select(p => p.Copy()).ToHashSet()));
                        }
                    }
                    if (access is IBlockAccessorPrefetch prefetch) prefetch.PrefetchBlocks(min, max);
                    cache?.Begin();
                    using (PlacementObservation.Start(world, positions, placed))
                    {
                        edit(access);
                        staged = bulk?.StagedBlocks.Count ?? 0;
                        access.Commit();
                    }
                    if (revertable != null)
                    {
                        history = revertable.AvailableHistoryStates;
                        if (history > 0) revertable.CommitBlockEntityData();
                    }
                }
                finally
                {
                    if (bulk != null) { bulk.BeforeCommit -= BeforeCommit; bulk.Rollback(); }
                    cache?.Dispose();
                    if (worldgen != null)
                    {
                        try
                        {
                            foreach (var state in scheduled)
                            {
                                state.Map.ScheduledBlockLightUpdates = state.Lights;
                                state.Map.ScheduledBlockUpdates = state.Updates;
                                state.Map.NewBlockEntities = state.Entities;
                            }
                            BlockAccessorWorldGen.ThreadDispose();
                        }
                        finally { if (suspended) host.Server.Suspend(false); }
                    }
                }
            });
            await host.World.WaitForRelightAsync(ct: ct).ConfigureAwait(false);
            foreach (NeighbourUpdate update in trace.Updates)
                if (update.Neighbour.dimension == min.dimension && update.Position.dimension == min.dimension &&
                    update.Neighbour.X >= min.X && update.Neighbour.X <= max.X &&
                    update.Neighbour.Y >= min.Y && update.Neighbour.Y <= max.Y &&
                    update.Neighbour.Z >= min.Z && update.Neighbour.Z <= max.Z)
                    neighbours.Add($"{Coordinate(update.Position)} <- {Coordinate(update.Neighbour)}");
        }

        Cell[] final = ReadServer(host, positions);
        bool? synced = session == null ? null : await session.TryStepUntilAsync(
            () => ClientMatches(session, positions, final), maxFrames, ct: ct).ConfigureAwait(false);
        bool? undo = null, redo = null;
        if (revertable != null && history > 0)
        {
            host.RunOnGameThread(() => revertable.ChangeHistoryState(1));
            undo = SameBlocks(ReadServer(host, positions), baseline);
            host.RunOnGameThread(() => revertable.ChangeHistoryState(-1));
            redo = SameBlocks(ReadServer(host, positions), final);
        }
        return new Result(final, placed, neighbours, staged, commits, history, synced, undo, redo);
    }

    private static bool SameBlocks(Cell[] left, Cell[] right) =>
        left.Zip(right).All(pair => (pair.First with { BlockLight = 0, SunLight = 0 }) ==
                                   (pair.Second with { BlockLight = 0, SunLight = 0 }));

    private static Cell[] ReadServer(EmbeddedServerHost host, BlockPos[] positions) =>
        host.RunOnGameThread(() =>
        {
            IBlockAccessor blocks = host.Api.World.BlockAccessor;
            if (positions.Any(pos => pos.X >= blocks.MapSizeX || pos.Y >= blocks.MapSizeY ||
                                     pos.Z >= blocks.MapSizeZ || blocks.GetChunkAtBlockPos(pos) == null))
                throw new InvalidOperationException("The comparison box must be inside loaded chunks.");
            return positions.Select(pos => Read(blocks, pos)).ToArray();
        });

    private static bool ClientMatches(ClientServerLoopbackSession session, BlockPos[] positions, Cell[] expected) =>
        session.Client.RunOnClientThread(() =>
        {
            IBlockAccessor? blocks = session.Client.Client.World?.BlockAccessor;
            if (blocks == null) return false;
            for (int i = 0; i < positions.Length; i++)
            {
                BlockPos pos = positions[i];
                if (blocks.GetChunkAtBlockPos(pos) == null) return false;
                Cell actual = Read(blocks, pos);
                Cell target = expected[i];
                if (actual.Solid != target.Solid || actual.Fluid != target.Fluid || actual.Decors != target.Decors ||
                    (actual.Entity == null) != (target.Entity == null)) return false;
            }
            return true;
        });

    private static Cell Read(IBlockAccessor blocks, BlockPos pos)
    {
        BlockEntity? entity = blocks.GetBlockEntity(pos);
        string? bytes = null;
        if (entity != null)
        {
            TreeAttribute attributes = new();
            entity.ToTreeAttributes(attributes);
            bytes = entity.GetType().FullName + ":" + Convert.ToBase64String(attributes.ToBytes());
        }
        var decors = blocks.GetSubDecors(pos);
        string decor = decors == null ? "" : string.Join(",", decors.OrderBy(p => p.Key).Select(p => $"{p.Key}={p.Value.BlockId}"));
        return new Cell(blocks.GetBlock(pos, BlockLayersAccess.Solid).BlockId, blocks.GetBlock(pos, BlockLayersAccess.Fluid).BlockId,
            bytes, decor, blocks.GetLightLevel(pos, EnumLightLevelType.OnlyBlockLight), blocks.GetLightLevel(pos, EnumLightLevelType.OnlySunLight));
    }

    internal static string Coordinate(BlockPos pos) => $"{pos.X},{pos.Y},{pos.Z} (dimension {pos.dimension})";

    private sealed class PlacementObservation : IDisposable
    {
        private static readonly Harmony s_harmony = new("zaldaryon.pharos.accessor-contract");
        private static readonly HashSet<MethodBase> s_patched = [];
        private static readonly object s_gate = new();
        [ThreadStatic] private static PlacementObservation? t_current;
        private readonly IWorldAccessor _world;
        private readonly HashSet<BlockPos> _positions;
        private readonly HashSet<string> _placed;
        private readonly PlacementObservation? _previous;

        private PlacementObservation(IWorldAccessor world, BlockPos[] positions, HashSet<string> placed)
        {
            _world = world;
            _positions = new(positions);
            _placed = placed;
            _previous = t_current;
            t_current = this;
        }

        internal static IDisposable Start(IWorldAccessor world, BlockPos[] positions, HashSet<string> placed)
            => new PlacementObservation(world, positions, placed);

        internal static void Install(IList<Block> blocks)
        {
            lock (s_gate)
            {
                foreach (Type type in blocks.Where(b => b != null).Select(b => b.GetType()).Distinct())
                {
                    MethodInfo? method = type.GetMethod(nameof(Block.OnBlockPlaced),
                        [typeof(IWorldAccessor), typeof(BlockPos), typeof(ItemStack)]);
                    if (method == null || s_patched.Contains(method)) continue;
                    s_harmony.Patch(method, prefix: new HarmonyMethod(typeof(PlacementObservation), nameof(Observe)));
                    s_patched.Add(method);
                }
            }
        }

        private static void Observe(IWorldAccessor __0, BlockPos __1)
        {
            PlacementObservation? current = t_current;
            if (current == null || !ReferenceEquals(current._world, __0) || !current._positions.Contains(__1)) return;
            current._placed.Add(Coordinate(__1));
        }

        public void Dispose() => t_current = _previous;
    }
}
