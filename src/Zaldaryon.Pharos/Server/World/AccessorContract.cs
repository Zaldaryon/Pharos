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
    /// <summary>Minimal bulk update, without the regular relight and BeforeCommit path.</summary>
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
        IReadOnlyDictionary<string, int> stagedIds, int committedUpdates, int historyStores, int historyRestores,
        IReadOnlyList<string> differences)
    {
        Kind = kind;
        Staged = staged;
        BeforeCommitCalls = commitCalls;
        HistoryEntries = historyEntries;
        ClientSynced = clientSynced;
        StagedBlockIds = stagedIds;
        CommittedUpdates = committedUpdates;
        HistoryStoreCalls = historyStores;
        HistoryRestoreCalls = historyRestores;
        Differences = differences;
    }
    /// <summary>The actual accessor variant.</summary>
    public AccessorKind Kind { get; }
    /// <summary>Staged blocks observed before the kit's commit.</summary>
    public int Staged { get; }
    /// <summary>Number of native BeforeCommit callbacks.</summary>
    public int BeforeCommitCalls { get; }
    /// <summary>Native staged solid block IDs just before commit, keyed by dimension-aware coordinate.</summary>
    public IReadOnlyDictionary<string, int> StagedBlockIds { get; }
    /// <summary>Number of block updates returned by the native commit.</summary>
    public int CommittedUpdates { get; }
    /// <summary>Native history-state store callbacks during the edit.</summary>
    public int HistoryStoreCalls { get; }
    /// <summary>Native history-state restore callbacks during undo and redo.</summary>
    public int HistoryRestoreCalls { get; }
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
    private sealed record Result(Cell[] Cells, Dictionary<string, int> Placed, Dictionary<string, int> Neighbours,
        int Staged, int CommitCalls, int HistoryEntries, bool? Synced, bool? UndoRestored, bool? RedoRestored,
        IReadOnlyDictionary<string, int> StagedIds, int CommittedUpdates, int HistoryStores, int HistoryRestores);

    /// <summary>Executes the same synchronous edit against each native accessor on a loaded region.</summary>
    /// <remarks>
    /// The trusted, bounded callback must confine its edits to the box, must not capture an accessor,
    /// and must not advance the simulation or manage the accessor lifecycle. This is not a sandbox for arbitrary mod code.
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
        if (!host.AccessorComparisonGate.Wait(0))
            throw new InvalidOperationException("An accessor comparison is already running on this host.");
        try
        {
            return await RunCoreAsync(host, positions, edit, kinds, session, maxFrames, ct).ConfigureAwait(false);
        }
        finally { host.AccessorComparisonGate.Release(); }
    }

    private static async Task<AccessorReport> RunCoreAsync(EmbeddedServerHost host, BlockPos[] positions,
        Action<IBlockAccessor> edit, AccessorKind kinds, ClientServerLoopbackSession? session, int maxFrames, CancellationToken ct)
    {
        await host.World.WaitForRelightAsync(ct: ct).ConfigureAwait(false);
        Cell[] baseline = ReadServer(host, positions);
        WorldSnapshot snapshot = host.TakeSnapshot();
        List<AccessorOutcome> outcomes = [];
        Result? plain = null;
        Exception? failure = null;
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
                CompareEvents(kind, "OnBlockPlaced", plain.Placed, result.Placed, differences);
                CompareEvents(kind, "neighbour update", plain.Neighbours, result.Neighbours, differences);
                if (result.Synced == false) differences.Add($"{kind}: client did not synchronize within {maxFrames} frames");
                if (result.UndoRestored == false) differences.Add($"{kind}: undo did not restore block layers, decor and block-entity trees");
                if (result.RedoRestored == false) differences.Add($"{kind}: redo did not restore block layers, decor and block-entity trees");
                outcomes.Add(new AccessorOutcome(kind, result.Staged, result.CommitCalls, result.HistoryEntries, result.Synced,
                    result.StagedIds, result.CommittedUpdates, result.HistoryStores, result.HistoryRestores, differences.AsReadOnly()));
            }
        }
        catch (Exception ex)
        {
            failure = ex;
            throw;
        }
        finally
        {
            try
            {
                host.RestoreSnapshot(snapshot);
                // Cleanup must not inherit a cancelled token, and the final restore must
                // also settle lighting/client state when the edit or an earlier wait throws.
                await host.World.WaitForRelightAsync(ct: CancellationToken.None).ConfigureAwait(false);
                if (session != null)
                    await session.WaitStepUntilAsync(() => ClientMatches(session, positions, baseline), maxFrames,
                        conditionDescription: "restored accessor baseline on client", ct: CancellationToken.None).ConfigureAwait(false);
            }
            catch (Exception cleanup) when (failure != null)
            {
                throw new AggregateException("Accessor comparison and baseline restoration both failed.", failure, cleanup);
            }
        }
        return new AccessorReport(outcomes.AsReadOnly());
    }

    private static void Record(Dictionary<string, int> counts, string key) =>
        counts[key] = counts.GetValueOrDefault(key) + 1;

    private static void CompareEvents(AccessorKind kind, string name, Dictionary<string, int> expected,
        Dictionary<string, int> actual, List<string> differences)
    {
        foreach (string key in expected.Keys.Concat(actual.Keys).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal))
        {
            int want = expected.GetValueOrDefault(key), got = actual.GetValueOrDefault(key);
            if (want > got) differences.Add($"{kind}: {name} missing at {key} (expected {want}, got {got})");
            else if (want < got) differences.Add($"{kind}: additional {name} at {key} (expected {want}, got {got})");
        }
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
        var placed = new Dictionary<string, int>(StringComparer.Ordinal);
        var neighbours = new Dictionary<string, int>(StringComparer.Ordinal);
        BlockPos min = positions[0], max = positions[^1];
        int radius = Math.Max(max.X - min.X, Math.Max(max.Y - min.Y, max.Z - min.Z)) + 1;
        int staged = 0, commits = 0, history = 0, committed = 0, stores = 0, restores = 0;
        var stagedIds = new Dictionary<string, int>(StringComparer.Ordinal);
        void OnStore(HistoryState _) => stores++;
        void OnRestore(HistoryState _, int direction) => restores++;
        IBlockAccessorRevertable? revertable = null;
        using (NeighbourUpdateTrace trace = host.Blocks.TraceNeighbourUpdates(min, radius))
        {
            host.RunOnGameThread(() =>
            {
                IWorldAccessor world = host.Api.World;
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
                if (revertable != null)
                {
                    revertable.OnStoreHistoryState += OnStore;
                    revertable.OnRestoreHistoryState += OnRestore;
                }
                // Worldgen writes may access generation queues, so no generation worker may own this region.
                bool wasSuspended = host.Server.Suspended;
                List<(int X, int Z, ServerMapChunk Map, List<Vec4i>? Lights, List<BlockPos> Updates, HashSet<BlockPos> Entities)> scheduled = [];
                try
                {
                    if (worldgen != null)
                    {
                        if (!wasSuspended && !host.Server.Suspend(true, 10000)) throw new InvalidOperationException("Could not pause world generation before testing the loaded-column path.");
                        worldgen.BeginColumn();
                        // The loaded-column fallback can queue light/BE work in map chunks.
                        // These queues are not ordinary block-accessor state and must not leak to the next variant.
                        int size = world.BlockAccessor.ChunkSize;
                        foreach (var column in positions.Select(p => (p.X / size, p.Z / size)).Distinct())
                        {
                            if (world.BlockAccessor.GetMapChunk(column.Item1, column.Item2) is ServerMapChunk map)
                            {
                                scheduled.Add((column.Item1, column.Item2, map, map.ScheduledBlockLightUpdates,
                                    map.ScheduledBlockUpdates, map.NewBlockEntities));
                                // Isolate existing native queue contents from this lane.
                                map.ScheduledBlockLightUpdates = null;
                                map.ScheduledBlockUpdates = [];
                                map.NewBlockEntities = [];
                            }
                        }
                    }
                    if (access is IBlockAccessorPrefetch prefetch) prefetch.PrefetchBlocks(min, max);
                    cache?.Begin();
                    using (PlacementObservation.Start(world, positions, placed))
                    {
                        edit(access);
                        staged = bulk?.StagedBlocks.Count ?? 0;
                        if (bulk != null)
                            foreach (BlockPos pos in bulk.StagedBlocks.Keys)
                                stagedIds.Add(Coordinate(pos), bulk.GetStagedBlockId(pos));
                        // Revertable multi-edit is the native batched/synchronized history path.
                        // An empty batch has no native history to finalize.
                        bool multi = revertable != null && staged > 0;
                        if (multi) revertable!.BeginMultiEdit();
                        List<BlockUpdate> updates = access.Commit() ?? [];
                        committed = updates.Count;
                        if (bulk != null && updates.Any(u => u.OldFluidBlockId > 0 && u.NewFluidBlockId == 0))
                            bulk.PostCommitCleanup(updates);
                        if (multi) revertable!.EndMultiEdit();
                    }
                    if (worldgen != null)
                        foreach (var state in scheduled)
                            worldgen.RunScheduledBlockLightUpdates(state.X, state.Z);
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
                        finally { if (!wasSuspended && host.Server.Suspended) host.Server.Suspend(false); }
                    }
                }
            });
            await host.World.WaitForRelightAsync(ct: ct).ConfigureAwait(false);
            foreach (NeighbourUpdate update in trace.Updates)
                if (update.Neighbour.dimension == min.dimension && update.Position.dimension == min.dimension &&
                    update.Neighbour.X >= min.X && update.Neighbour.X <= max.X &&
                    update.Neighbour.Y >= min.Y && update.Neighbour.Y <= max.Y &&
                    update.Neighbour.Z >= min.Z && update.Neighbour.Z <= max.Z)
                    Record(neighbours, $"{Coordinate(update.Position)} <- {Coordinate(update.Neighbour)}");
        }

        Cell[] final = ReadServer(host, positions);
        bool? synced = session == null ? null : await session.TryStepUntilAsync(
            () => ClientMatches(session, positions, final), maxFrames, ct: ct).ConfigureAwait(false);
        bool? undo = null, redo = null;
        if (revertable != null && history > 0)
        {
            host.RunOnGameThread(() => revertable.ChangeHistoryState(1));
            undo = SameBlocks(ReadServer(host, positions), baseline);
            if (session != null)
                synced = await session.TryStepUntilAsync(() => ClientMatches(session, positions, baseline), maxFrames, ct: ct)
                    .ConfigureAwait(false) && synced == true;
            host.RunOnGameThread(() => revertable.ChangeHistoryState(-1));
            redo = SameBlocks(ReadServer(host, positions), final);
            if (session != null)
                synced = await session.TryStepUntilAsync(() => ClientMatches(session, positions, final), maxFrames, ct: ct)
                    .ConfigureAwait(false) && synced == true;
        }
        if (revertable != null)
            host.RunOnGameThread(() =>
            {
                revertable.OnStoreHistoryState -= OnStore;
                revertable.OnRestoreHistoryState -= OnRestore;
            });
        return new Result(final, placed, neighbours, staged, commits, history, synced, undo, redo,
            new System.Collections.ObjectModel.ReadOnlyDictionary<string, int>(stagedIds), committed, stores, restores);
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
        private static readonly Dictionary<MethodBase, int> s_patched = [];
        private static readonly object s_gate = new();
        [ThreadStatic] private static PlacementObservation? t_current;
        private readonly IWorldAccessor _world;
        private readonly HashSet<BlockPos> _positions;
        private readonly Dictionary<string, int> _placed;
        private readonly List<MethodBase> _methods = [];
        private readonly PlacementObservation? _previous;

        private PlacementObservation(IWorldAccessor world, BlockPos[] positions, Dictionary<string, int> placed)
        {
            _world = world;
            _positions = new(positions);
            _placed = placed;
            _previous = t_current;
            try
            {
                Install(world.Blocks);
                t_current = this;
            }
            catch { Uninstall(); throw; }
        }

        internal static IDisposable Start(IWorldAccessor world, BlockPos[] positions, Dictionary<string, int> placed)
            => new PlacementObservation(world, positions, placed);

        private void Install(IList<Block> blocks)
        {
            lock (s_gate)
            {
                HashSet<MethodBase> methods = [];
                foreach (Type blockType in blocks.Where(b => b != null).Select(b => b.GetType()).Distinct())
                {
                    // Harmony requires the declaring implementation, not a reflected inherited method.
                    for (Type? type = blockType; type != null && typeof(Block).IsAssignableFrom(type); type = type.BaseType)
                    {
                        MethodInfo? method = type.GetMethod(nameof(Block.OnBlockPlaced),
                            BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly, null,
                            [typeof(IWorldAccessor), typeof(BlockPos), typeof(ItemStack)], null);
                        if (method != null && !method.IsAbstract) methods.Add(method);
                    }
                }
                foreach (MethodBase method in methods)
                {
                    if (!s_patched.TryGetValue(method, out int references))
                        s_harmony.Patch(method, prefix: new HarmonyMethod(typeof(PlacementObservation), nameof(Observe)));
                    s_patched[method] = references + 1;
                    _methods.Add(method);
                }
            }
        }

        private void Uninstall()
        {
            lock (s_gate)
            {
                foreach (MethodBase method in _methods)
                {
                    int references = s_patched[method] - 1;
                    if (references == 0)
                    {
                        s_harmony.Unpatch(method, HarmonyPatchType.Prefix, s_harmony.Id);
                        s_patched.Remove(method);
                    }
                    else s_patched[method] = references;
                }
                _methods.Clear();
            }
        }

        private static void Observe(Block __instance, MethodBase __originalMethod, IWorldAccessor __0, BlockPos __1)
        {
            PlacementObservation? current = t_current;
            if (current == null || !ReferenceEquals(current._world, __0) || !current._positions.Contains(__1)) return;
            // An override commonly invokes base.OnBlockPlaced. Count the effective virtual
            // call once, while preserving repeated top-level calls at the same position.
            MethodInfo? effective = __instance.GetType().GetMethod(nameof(Block.OnBlockPlaced),
                [typeof(IWorldAccessor), typeof(BlockPos), typeof(ItemStack)]);
            if (effective?.DeclaringType == __originalMethod.DeclaringType)
                Record(current._placed, Coordinate(__1));
        }

        public void Dispose()
        {
            t_current = _previous;
            Uninstall();
        }
    }
}
