using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;

namespace Zaldaryon.Pharos.Server;

/// <summary>The firewood and charcoal produced by a completed charcoal pit.</summary>
public sealed class CharcoalPitResult
{
    internal CharcoalPitResult(int firewoodLogs, int charcoal)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(firewoodLogs);
        ArgumentOutOfRangeException.ThrowIfNegative(charcoal);
        FirewoodLogs = firewoodLogs;
        Charcoal = charcoal;
    }

    /// <summary>The number of firewood items consumed by the pit.</summary>
    public int FirewoodLogs { get; }

    /// <summary>The number of charcoal units represented by the produced charcoal piles.</summary>
    public int Charcoal { get; }

    /// <summary>The number of charcoal units produced per firewood item.</summary>
    public double CharcoalPerLog => (double)Charcoal / FirewoodLogs;
}

/// <summary>Lights a sealed charcoal pit and runs its native warm-up and conversion timers.</summary>
public sealed class CharcoalPitFacade
{
    private readonly EmbeddedServerHost _host;
    private readonly BlockPos _pos;
    private CharcoalPitResult? _result;

    internal CharcoalPitFacade(EmbeddedServerHost host, BlockPos pos)
    {
        _host = host;
        _pos = pos.Copy();
    }

    /// <summary>Whether the native charcoal pit has been ignited.</summary>
    public bool Lit => _host.RunOnGameThread(() => (bool)GameMembers.Get(Pit(), "Lit")!);

    /// <summary>The largest side length the native charcoal pit will scan.</summary>
    public int MaxSize => _host.RunOnGameThread(() => (int)GameMembers.Get(Pit(), "MaxSize")!);

    /// <summary>Ignites the charcoal pit using its native warm-up state.</summary>
    /// <returns>This facade.</returns>
    /// <exception cref="InvalidOperationException">The pit is not sealed, has no firewood, or a scan chunk is not loaded.</exception>
    [TimeDomain(TimeDomain.Calendar)]
    public CharcoalPitFacade Ignite()
    {
        _result = null;
        _host.RunOnGameThread(() =>
        {
            object pit = Pit();
            if ((bool)GameMembers.Get(pit, "Lit")!) return;
            List<BlockPos> positions = ScanPit(pit, requireSealed: true);
            if (CountFirewood(positions) <= 0) throw new InvalidOperationException($"The charcoal pit at {_pos} contains no firewood.");
            GameMembers.Call(pit, "IgniteNow");
        });
        return this;
    }

    /// <summary>
    /// Advances the native warm-up and sealed burn deadlines, then counts the charcoal within the pit's scanned
    /// positions. A leak stops the run with the positions the caller needs to seal.
    /// </summary>
    /// <param name="ct">Cancellation token checked before each calendar advance and native listener step.</param>
    /// <returns>The original firewood count and resulting charcoal units.</returns>
    /// <exception cref="InvalidOperationException">The pit is unlit, leaking, unloaded, or does not convert.</exception>
    [TimeDomain(TimeDomain.Ticks | TimeDomain.Calendar | TimeDomain.Random)]
    public async Task<CharcoalPitResult> FinishAsync(CancellationToken ct = default)
    {
        if (_result is not null) return _result;
        ct.ThrowIfCancellationRequested();
        (List<BlockPos> positions, int firewood, double starting, int[] charcoalPileIds) = _host.RunOnGameThread(() =>
        {
            object pit = Pit();
            if (!(bool)GameMembers.Get(pit, "Lit")!) throw new InvalidOperationException("The charcoal pit is not lit. Call Ignite first.");
            List<BlockPos> scanned = ScanPit(pit, requireSealed: true);
            int logs = CountFirewood(scanned);
            if (logs <= 0) throw new InvalidOperationException($"The charcoal pit at {_pos} contains no firewood.");
            (double warmup, _) = Timers(pit);
            int[] pileIds = ((int[])GameMembers.Get(pit, "charcoalPileId")!).ToArray();
            return (scanned, logs, warmup, pileIds);
        });

        double now = _host.RunOnGameThread(() => ServerApi.World.Calendar.TotalHours);
        double deadlineAfter = _host.RunOnGameThread(() => Timers(Pit()).Finished);
        if (deadlineAfter <= 0)
        {
            if (starting > now)
            {
                ct.ThrowIfCancellationRequested();
                _host.Calendar.Advance(TimeSpan.FromHours(starting - now + (1d / 60d)));
            }

            // The calendar does not run block-entity listeners. Always step the listener while the pit is still warming up,
            // including when the deadline has passed but its native tick has not run yet.
            ct.ThrowIfCancellationRequested();
            await _host.TickListeners.FastForwardAsync(_pos, TimeSpan.FromSeconds(3), ct: ct).ConfigureAwait(false);
            deadlineAfter = _host.RunOnGameThread(() => Timers(Pit()).Finished);
        }

        if (deadlineAfter <= 0) throw new InvalidOperationException($"The charcoal pit at {_pos} did not enter its sealed burn.");
        _ = _host.RunOnGameThread(() => ScanPit(Pit(), requireSealed: true));
        now = _host.RunOnGameThread(() => ServerApi.World.Calendar.TotalHours);
        if (deadlineAfter > now)
        {
            ct.ThrowIfCancellationRequested();
            _host.Calendar.Advance(TimeSpan.FromHours(deadlineAfter - now + (1d / 60d)));
            await _host.TickListeners.FastForwardAsync(_pos, TimeSpan.FromSeconds(3), ct: ct).ConfigureAwait(false);
        }
        else
        {
            ct.ThrowIfCancellationRequested();
            await _host.TickListeners.FastForwardAsync(_pos, TimeSpan.FromSeconds(3), ct: ct).ConfigureAwait(false);
        }

        _result = _host.RunOnGameThread(() =>
        {
            object? remainingPit = ServerApi.World.BlockAccessor.GetBlockEntity(_pos);
            if (remainingPit?.GetType().Name == "BlockEntityCharcoalPit")
                throw new InvalidOperationException($"The charcoal pit at {_pos} has not converted; repair its seal and call FinishAsync again.");

            int charcoal = 0;
            foreach (BlockPos pos in positions)
            {
                Block block = ServerApi.World.BlockAccessor.GetBlock(pos);
                if (!charcoalPileIds.Contains(block.Id)) continue;
                if (!int.TryParse(block.Variant["amount"], out int amount))
                    throw new InvalidOperationException($"The produced charcoal block at {pos} has an invalid amount variant.");
                charcoal += amount;
            }

            return new CharcoalPitResult(firewood, charcoal);
        });

        Zaldaryon.Pharos.Metrics.Metrics.Record(
            "firing.charcoal_per_log",
            _result.CharcoalPerLog,
            Zaldaryon.Pharos.Metrics.MetricUnit.Ratio,
            Zaldaryon.Pharos.Metrics.MetricDirection.HigherIsBetter,
            Zaldaryon.Pharos.Metrics.MetricClock.Exact);
        return _result;
    }

    private List<BlockPos> ScanPit(object pit, bool requireSealed)
    {
        List<BlockPos> positions = [];
        Action<BlockPos> visit = pos => positions.Add(pos.Copy());
        object? check = GameMembers.TryGet(pit, "defaultCheckAction");
        if (check is null) throw new InvalidOperationException("The charcoal pit has no firewood scan action.");
        bool walked = (bool)GameMembers.Call(pit, "WalkPit", visit, check)!;
        if (!walked) throw new InvalidOperationException($"The charcoal pit at {_pos} scan reached an unloaded chunk.");

        HashSet<BlockPos>? holes = GameMembers.Call(pit, "FindHolesInPit") as HashSet<BlockPos>;
        if (holes is null) throw new InvalidOperationException($"The charcoal pit at {_pos} could not inspect all chunks around its fuel.");
        if (requireSealed && holes.Count > 0)
        {
            string missing = string.Join(", ", holes.OrderBy(pos => pos.X).ThenBy(pos => pos.Y).ThenBy(pos => pos.Z));
            throw new InvalidOperationException($"The charcoal pit at {_pos} is not sealed. Check these boundary positions: {missing}.");
        }

        return positions;
    }

    private int CountFirewood(IEnumerable<BlockPos> positions) => _host.RunOnGameThread(() =>
    {
        int total = 0;
        foreach (BlockPos pos in positions)
        {
            if (pos.Equals(_pos)) continue;
            BlockEntity? be = ServerApi.World.BlockAccessor.GetBlockEntity(pos);
            if (be is null) continue;
            InventoryBase inventory = (InventoryBase)GameMembers.Get(be, "Inventory")!;
            ItemStack? stack = inventory[0].Itemstack;
            if (stack?.Collectible.Code.Domain == "game" && stack.Collectible.Code.Path.EndsWith("firewood", StringComparison.Ordinal))
                total += stack.StackSize;
        }

        return total;
    });

    private (double Starting, double Finished) Timers(object pit)
    {
        TreeAttribute tree = new();
        GameMembers.Call(pit, "ToTreeAttributes", tree);
        return (tree.GetDouble("startingAfterTotalHours"), tree.GetDouble("finishedAfterTotalHours"));
    }

    private object Pit() => _host.RunOnGameThread(() =>
    {
        BlockEntity? be = ServerApi.World.BlockAccessor.GetBlockEntity(_pos);
        return be?.GetType().Name == "BlockEntityCharcoalPit"
            ? be
            : throw new InvalidOperationException($"There is no charcoal pit at {_pos}.");
    });

    private ICoreServerAPI ServerApi => (ICoreServerAPI)_host.Server.Api;
}
