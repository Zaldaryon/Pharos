using System.Collections;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Zaldaryon.Pharos.Metrics;
using Zaldaryon.Pharos.XUnit;

namespace Zaldaryon.Pharos.Server;

/// <summary>A snapshot of one node's last torque integration in a mechanical network.</summary>
/// <param name="Position">The node's block position.</param>
/// <param name="DeviceType">The runtime node type.</param>
/// <param name="GearRatio">The ratio used by the last network integration, or null before the first sample.</param>
/// <param name="Torque">The node's torque returned to the network, or null before the first sample.</param>
/// <param name="Resistance">The node's resistance returned to the network, or null before the first sample.</param>
/// <param name="SampleTick">The mechanical tick of the last sample, or null before the first sample.</param>
public sealed class MechanicalNodeSnapshot
{
    internal MechanicalNodeSnapshot(BlockPos position, string deviceType, float? gearRatio, float? torque, float? resistance, long? sampleTick)
    {
        Position = position;
        DeviceType = deviceType;
        GearRatio = gearRatio;
        Torque = torque;
        Resistance = resistance;
        SampleTick = sampleTick;
    }

    /// <summary>The node's block position.</summary>
    public BlockPos Position { get; }

    /// <summary>The runtime node type.</summary>
    public string DeviceType { get; }

    /// <summary>The ratio used by the last network integration, or null before the first sample.</summary>
    public float? GearRatio { get; }

    /// <summary>The node's torque returned to the network, or null before the first sample.</summary>
    public float? Torque { get; }

    /// <summary>The node's resistance returned to the network, or null before the first sample.</summary>
    public float? Resistance { get; }

    /// <summary>The mechanical tick of the last sample, or null before the first sample.</summary>
    public long? SampleTick { get; }
}

/// <summary>A copy of the values and member nodes of a mechanical network.</summary>
/// <param name="NetworkId">The game's network identifier.</param>
/// <param name="Speed">The network's current speed.</param>
/// <param name="TotalAvailableTorque">The total torque the network can supply.</param>
/// <param name="NetworkTorque">The network's current torque.</param>
/// <param name="NetworkResistance">The network's current resistance.</param>
/// <param name="TurnDirection">The network's rotation direction value.</param>
/// <param name="AngleRadians">The network's current angle in radians.</param>
/// <param name="FullyLoaded">Whether every chunk containing the network is loaded.</param>
/// <param name="Members">The network nodes, with values from their last real integration.</param>
public sealed class MechanicalNetworkSnapshot
{
    internal MechanicalNetworkSnapshot(
        long networkId,
        float speed,
        float totalAvailableTorque,
        float networkTorque,
        float networkResistance,
        int turnDirection,
        float angleRadians,
        bool fullyLoaded,
        IReadOnlyList<MechanicalNodeSnapshot> members)
    {
        NetworkId = networkId;
        Speed = speed;
        TotalAvailableTorque = totalAvailableTorque;
        NetworkTorque = networkTorque;
        NetworkResistance = networkResistance;
        TurnDirection = turnDirection;
        AngleRadians = angleRadians;
        FullyLoaded = fullyLoaded;
        Members = members;
    }

    /// <summary>The game's network identifier.</summary>
    public long NetworkId { get; }

    /// <summary>The network's current speed.</summary>
    public float Speed { get; }

    /// <summary>The total torque the network can supply.</summary>
    public float TotalAvailableTorque { get; }

    /// <summary>The network's current torque.</summary>
    public float NetworkTorque { get; }

    /// <summary>The network's current resistance.</summary>
    public float NetworkResistance { get; }

    /// <summary>The network's rotation direction value.</summary>
    public int TurnDirection { get; }

    /// <summary>The network's current angle in radians.</summary>
    public float AngleRadians { get; }

    /// <summary>Whether every chunk containing the network is loaded.</summary>
    public bool FullyLoaded { get; }

    /// <summary>The network nodes, with values from their last real integration.</summary>
    public IReadOnlyList<MechanicalNodeSnapshot> Members { get; }

    /// <summary>Gets the node at a position, or null when that position is not part of this snapshot.</summary>
    public MechanicalNodeSnapshot? MemberAt(BlockPos pos)
    {
        ArgumentNullException.ThrowIfNull(pos);
        return Members.FirstOrDefault(member => SamePosition(member.Position, pos));
    }

    private static bool SamePosition(BlockPos left, BlockPos right) =>
        left.X == right.X && left.Y == right.Y && left.Z == right.Z && left.dimension == right.dimension;
}

/// <summary>Reads and changes mechanical power networks through Vintage Story's network lifecycle.</summary>
/// <remarks>
/// <para>Every read and mutation runs on the server game thread. Returned positions and lists are snapshots.</para>
/// <para>
/// Member torque, resistance and gear ratio come from the game's own integration call. They are null until a node
/// has participated in a network tick. Reading a network never calls a device getter a second time.
/// </para>
/// <para>
/// <see cref="WaitForSpeedAsync"/> and <see cref="SettleAsync"/> advance server ticks. Use
/// <see cref="EmbeddedServerHost.UseVirtualClock(int, bool)"/> when exact elapsed-time behavior is required.
/// </para>
/// </remarks>
public sealed class MechanicsDriver
{
    private const string SystemType = "Vintagestory.GameContent.Mechanics.MechanicalPowerMod";

    private readonly EmbeddedServerHost _host;
    private readonly object _gate = new();
    private readonly Dictionary<(int X, int Y, int Z, int Dimension), BrokenBlock> _broken = [];
    private object? _system;
    private bool _observerRegistered;

    internal MechanicsDriver(EmbeddedServerHost host) => _host = host;

    /// <summary>Whether Vintage Story's mechanical power system is available on this server.</summary>
    public bool IsAvailable => _host.RunOnGameThread(() => _host.Api.ModLoader.GetModSystem(SystemType) != null);

    /// <summary>Copies the current network at <paramref name="pos"/>, or returns null when the node is unconnected.</summary>
    /// <exception cref="ArgumentNullException"><paramref name="pos"/> is null.</exception>
    [TimeDomain(TimeDomain.Ticks)]
    public MechanicalNetworkSnapshot? NetworkAt(BlockPos pos)
    {
        ArgumentNullException.ThrowIfNull(pos);
        BlockPos at = pos.Copy();
        return _host.RunOnGameThread(() =>
        {
            object? system = RegisterObserver();
            if (system == null) return null;
            object? network = NetworkAt(system, at, out _);
            return network == null ? null : Snapshot(system, network);
        });
    }

    /// <summary>Advances the server until a network at <paramref name="pos"/> satisfies <paramref name="predicate"/>.</summary>
    /// <param name="pos">A node position.</param>
    /// <param name="predicate">The network condition.</param>
    /// <param name="maxTicks">The maximum number of server ticks to advance.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>The network snapshot that satisfied the condition.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="pos"/> or <paramref name="predicate"/> is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="maxTicks"/> is not positive.</exception>
    /// <exception cref="PharosTimeoutException">The condition was not satisfied within the tick budget.</exception>
    [TimeDomain(TimeDomain.Ticks)]
    public async Task<MechanicalNetworkSnapshot> WaitForSpeedAsync(
        BlockPos pos,
        System.Func<MechanicalNetworkSnapshot, bool> predicate,
        int maxTicks = 600,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(pos);
        ArgumentNullException.ThrowIfNull(predicate);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxTicks);
        BlockPos at = pos.Copy();
        int startTick = _host.TickCount;
        MechanicalNetworkSnapshot? reached = null;
        await _host.WaitTickUntilAsync(() =>
        {
            MechanicalNetworkSnapshot? current = NetworkAt(at);
            if (current == null || !predicate(current)) return false;
            reached = current;
            return true;
        }, maxTicks, $"mechanical network at {at} to reach the requested speed", ct).ConfigureAwait(false);
        Zaldaryon.Pharos.Metrics.Metrics.Record("mechanics.speed.reached", reached!.Speed, MetricUnit.Ratio);
        Zaldaryon.Pharos.Metrics.Metrics.Count("mechanics.speed.wait-ticks", Math.Max(0, _host.TickCount - startTick), MetricDirection.LowerIsBetter);
        return reached;
    }

    /// <summary>Advances the server until network speed stays within a tolerance for consecutive server ticks.</summary>
    /// <param name="pos">A node position.</param>
    /// <param name="maxTicks">The maximum number of server ticks to advance.</param>
    /// <param name="tolerance">The maximum speed difference between consecutive samples.</param>
    /// <param name="stableTicks">The number of consecutive stable comparisons required.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>The settled network snapshot.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="pos"/> is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">A tick count is not positive or the tolerance is invalid.</exception>
    /// <exception cref="PharosTimeoutException">The network did not settle within the tick budget.</exception>
    [TimeDomain(TimeDomain.Ticks)]
    public async Task<MechanicalNetworkSnapshot> SettleAsync(
        BlockPos pos,
        int maxTicks = 600,
        float tolerance = 0.001f,
        int stableTicks = 5,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(pos);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxTicks);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(stableTicks);
        if (!float.IsFinite(tolerance) || tolerance < 0)
            throw new ArgumentOutOfRangeException(nameof(tolerance), tolerance, "Tolerance must be finite and non-negative.");

        BlockPos at = pos.Copy();
        int startTick = _host.TickCount;
        int stableComparisons = 0;
        MechanicalNetworkSnapshot? previous = null;
        MechanicalNetworkSnapshot? settled = null;
        await _host.WaitTickUntilAsync(() =>
        {
            MechanicalNetworkSnapshot? current = NetworkAt(at);
            long? sampleTick = current?.MemberAt(at)?.SampleTick;
            long? previousSampleTick = previous?.MemberAt(at)?.SampleTick;
            if (current == null || !current.FullyLoaded || sampleTick == null)
            {
                previous = null;
                stableComparisons = 0;
                return false;
            }

            if (previous == null || previousSampleTick == null || current.NetworkId != previous.NetworkId
                || sampleTick.Value < previousSampleTick.Value)
            {
                previous = current;
                stableComparisons = 0;
                return false;
            }

            if (sampleTick.Value == previousSampleTick.Value) return false;

            if (MathF.Abs(current.Speed - previous.Speed) <= tolerance)
                stableComparisons++;
            else
                stableComparisons = 0;

            previous = current;
            if (stableComparisons < stableTicks) return false;
            settled = current;
            return true;
        }, maxTicks, $"mechanical network at {at} to settle", ct).ConfigureAwait(false);

        Zaldaryon.Pharos.Metrics.Metrics.Count("mechanics.settle.ticks", Math.Max(0, _host.TickCount - startTick), MetricDirection.LowerIsBetter);
        Zaldaryon.Pharos.Metrics.Metrics.Record("mechanics.speed.settled", settled!.Speed, MetricUnit.Ratio);
        return settled;
    }

    /// <summary>Rebuilds the network containing <paramref name="pos"/> using the game's own network API.</summary>
    /// <exception cref="ArgumentNullException"><paramref name="pos"/> is null.</exception>
    /// <exception cref="InvalidOperationException">No loaded mechanical network contains this position.</exception>
    [TimeDomain(TimeDomain.Ticks)]
    public void Rebuild(BlockPos pos)
    {
        ArgumentNullException.ThrowIfNull(pos);
        BlockPos at = pos.Copy();
        _host.RunOnGameThread(() =>
        {
            object system = RequireSystem();
            object network = NetworkAt(system, at, out _)
                ?? throw new InvalidOperationException($"No loaded mechanical network contains {at}.");
            GameMembers.Call(system, "RebuildNetwork", network, null);
        });
    }

    /// <summary>
    /// Removes a block through the block accessor so the game's node-removal callbacks can split the network.
    /// <see cref="Rejoin"/> restores its block id and block-entity attributes at the same position.
    /// </summary>
    /// <exception cref="ArgumentNullException"><paramref name="pos"/> is null.</exception>
    /// <exception cref="InvalidOperationException">The block is air or already broken through this driver.</exception>
    [TimeDomain(TimeDomain.Ticks)]
    public void Break(BlockPos pos)
    {
        ArgumentNullException.ThrowIfNull(pos);
        BlockPos at = pos.Copy();
        _host.RunOnGameThread(() =>
        {
            _ = RequireSystem();
            IBlockAccessor blocks = _host.Api.World.BlockAccessor;
            Block block = blocks.GetBlock(at);
            if (block == null || block.BlockId == 0) throw new InvalidOperationException($"There is no block to break at {at}.");
            var key = Key(at);
            if (_broken.ContainsKey(key)) throw new InvalidOperationException($"A block is already waiting to be rejoined at {at}.");

            BlockEntity? entity = blocks.GetBlockEntity(at);
            byte[]? attributes = null;
            if (entity != null)
            {
                TreeAttribute tree = new();
                entity.ToTreeAttributes(tree);
                attributes = tree.ToBytes();
            }

            _broken.Add(key, new BrokenBlock(block.BlockId, attributes));
            blocks.SetBlock(0, at);
            RebuildAdjacentNetworks(RequireSystem(), at);
        });
    }

    /// <summary>Restores a block removed by <see cref="Break"/> and rebuilds adjacent networks.</summary>
    /// <exception cref="ArgumentNullException"><paramref name="pos"/> is null.</exception>
    /// <exception cref="InvalidOperationException">No block is waiting to be rejoined, or its position is occupied.</exception>
    [TimeDomain(TimeDomain.Ticks)]
    public void Rejoin(BlockPos pos)
    {
        ArgumentNullException.ThrowIfNull(pos);
        BlockPos at = pos.Copy();
        _host.RunOnGameThread(() =>
        {
            object system = RequireSystem();
            if (!_broken.TryGetValue(Key(at), out BrokenBlock? broken))
                throw new InvalidOperationException($"No broken block is waiting to be rejoined at {at}.");

            IBlockAccessor blocks = _host.Api.World.BlockAccessor;
            if (blocks.GetBlock(at)?.BlockId != 0) throw new InvalidOperationException($"The position {at} is occupied.");
            blocks.SetBlock(broken.BlockId, at);
            try
            {
                if (broken.Attributes != null)
                {
                    BlockEntity entity = blocks.GetBlockEntity(at)
                        ?? throw new InvalidOperationException($"The restored block at {at} did not create its block entity.");
                    entity.FromTreeAttributes(TreeAttribute.CreateFromBytes(broken.Attributes), _host.Api.World);
                    entity.MarkDirty(true);
                }

                RebuildAdjacentNetworks(system, at);
                _broken.Remove(Key(at));
            }
            catch
            {
                blocks.SetBlock(0, at);
                RebuildAdjacentNetworks(system, at);
                throw;
            }
        });
    }

    /// <summary>Records work completed by a consumer, such as one item ground by a quern.</summary>
    /// <param name="pos">The consumer's position.</param>
    /// <param name="work">The number of work units completed.</param>
    /// <exception cref="ArgumentNullException"><paramref name="pos"/> is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="work"/> is negative.</exception>
    [TimeDomain(TimeDomain.Ticks)]
    public void RecordConsumerWork(BlockPos pos, long work)
    {
        ArgumentNullException.ThrowIfNull(pos);
        ArgumentOutOfRangeException.ThrowIfNegative(work);
        BlockPos at = pos.Copy();
        string consumer = _host.RunOnGameThread(() =>
            _host.Api.World.BlockAccessor.GetBlock(at)?.Code.ToString() ?? "unknown");
        Zaldaryon.Pharos.Metrics.Metrics.Count("mechanics.consumer.work", work, MetricDirection.HigherIsBetter,
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["consumer"] = consumer,
                ["position"] = $"{at.dimension}:{at.X},{at.Y},{at.Z}",
            });
    }

    internal void ReleaseObserver()
    {
        lock (_gate)
        {
            if (!_observerRegistered || _system == null) return;
            MechanicalPowerObserver.Unregister(_system);
            _system = null;
            _observerRegistered = false;
            _broken.Clear();
        }
    }

    private object? RegisterObserver()
    {
        lock (_gate)
        {
            object? system = _host.Api.ModLoader.GetModSystem(SystemType);
            if (system == null) return null;
            if (_observerRegistered) return _system;
            MechanicalPowerObserver.Register(system);
            _system = system;
            _observerRegistered = true;
            return system;
        }
    }

    private object RequireSystem() => RegisterObserver()
        ?? throw new InvalidOperationException("Vintage Story's mechanical power system is not available.");

    private object? NetworkAt(object system, BlockPos pos, out object? node)
    {
        object? data = GameMembers.TryGet(system, "data");
        if (data == null || GameMembers.TryGet(data, "networksById") is not IDictionary networks) { node = null; return null; }
        foreach (DictionaryEntry entry in networks)
        {
            if (entry.Value == null) continue;
            IDictionary nodes = (IDictionary)GameMembers.Get(entry.Value, "nodes")!;
            foreach (DictionaryEntry member in nodes)
            {
                if (member.Key is not BlockPos memberPos || !SamePosition(memberPos, pos)) continue;
                node = member.Value;
                return entry.Value;
            }
        }

        node = null;
        return null;
    }

    private MechanicalNetworkSnapshot Snapshot(object system, object network)
    {
        long networkId = Convert.ToInt64(GameMembers.Get(network, "networkId"), System.Globalization.CultureInfo.InvariantCulture);
        float speed = Convert.ToSingle(GameMembers.Get(network, "speed"), System.Globalization.CultureInfo.InvariantCulture);
        float availableTorque = Convert.ToSingle(GameMembers.Get(network, "totalAvailableTorque"), System.Globalization.CultureInfo.InvariantCulture);
        float torque = Convert.ToSingle(GameMembers.Get(network, "networkTorque"), System.Globalization.CultureInfo.InvariantCulture);
        float resistance = Convert.ToSingle(GameMembers.Get(network, "networkResistance"), System.Globalization.CultureInfo.InvariantCulture);
        int direction = Convert.ToInt32(GameMembers.Get(network, "TurnDir"), System.Globalization.CultureInfo.InvariantCulture);
        float angle = Convert.ToSingle(GameMembers.Get(network, "angle"), System.Globalization.CultureInfo.InvariantCulture);
        bool fullyLoaded = (bool)GameMembers.Get(network, "fullyLoaded")!;
        IDictionary nodes = (IDictionary)GameMembers.Get(network, "nodes")!;
        List<MechanicalNodeSnapshot> members = new(nodes.Count);
        foreach (DictionaryEntry entry in nodes)
        {
            if (entry.Key is not BlockPos pos || entry.Value == null) continue;
            MechanicalPowerSample? sample = MechanicalPowerObserver.TryGetSample(system, network, entry.Value, out MechanicalPowerSample captured)
                ? captured
                : null;
            members.Add(new MechanicalNodeSnapshot(pos.Copy(), entry.Value.GetType().Name,
                sample?.GearedRatio, sample?.Torque, sample?.Resistance, sample?.Tick));
        }

        return new MechanicalNetworkSnapshot(networkId, speed, availableTorque, torque, resistance, direction, angle,
            fullyLoaded, Array.AsReadOnly(members.ToArray()));
    }

    private void RebuildAdjacentNetworks(object system, BlockPos pos)
    {
        Dictionary<object, List<BlockPos>> affected = new(ReferenceEqualityComparer.Instance);
        foreach ((int X, int Y, int Z) offset in NeighborOffsets)
        {
            BlockPos neighbor = new(pos.X + offset.X, pos.Y + offset.Y, pos.Z + offset.Z, pos.dimension);
            object? network = NetworkAt(system, neighbor, out _);
            if (network == null) continue;
            if (!affected.TryGetValue(network, out List<BlockPos>? anchors))
            {
                anchors = [];
                affected.Add(network, anchors);
            }
            anchors.Add(neighbor);
        }

        foreach ((object network, List<BlockPos> anchors) in affected)
        {
            if (anchors.Any(anchor => ReferenceEquals(NetworkAt(system, anchor, out _), network)))
                GameMembers.Call(system, "RebuildNetwork", network, null);
        }
    }

    private static (int X, int Y, int Z)[] NeighborOffsets { get; } =
    [(-1, 0, 0), (1, 0, 0), (0, -1, 0), (0, 1, 0), (0, 0, -1), (0, 0, 1)];

    private static (int X, int Y, int Z, int Dimension) Key(BlockPos pos) => (pos.X, pos.Y, pos.Z, pos.dimension);

    private static bool SamePosition(BlockPos left, BlockPos right) =>
        left.X == right.X && left.Y == right.Y && left.Z == right.Z && left.dimension == right.dimension;

    private sealed record BrokenBlock(int BlockId, byte[]? Attributes);
}
