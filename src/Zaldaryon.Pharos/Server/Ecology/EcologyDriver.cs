using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Zaldaryon.Pharos.XUnit;

namespace Zaldaryon.Pharos.Server;

/// <summary>Server-side fixtures for bee hives, fishing and plant growth systems.</summary>
public sealed class EcologyDriver
{
    private readonly EmbeddedServerHost _host;

    internal EcologyDriver(EmbeddedServerHost host)
    {
        _host = host;
        Fishing = new EcologyFishingDriver(host);
    }

    /// <summary>Cast a fishing pole through the server's held-item packets and read local fish depletion.</summary>
    public EcologyFishingDriver Fishing { get; }

    /// <summary>Reads, advances and harvests a populated skep or beehive.</summary>
    /// <param name="pos">The hive block position.</param>
    [TimeDomain(TimeDomain.None)]
    public HiveFacade Hive(BlockPos pos) => new(_host, Copy(pos));

    /// <summary>Reads and advances a berry bush through its native growth listener.</summary>
    /// <param name="pos">The berry bush block position.</param>
    [TimeDomain(TimeDomain.None)]
    public BerryBushFacade Bush(BlockPos pos) => new(_host, Copy(pos));

    /// <summary>Reads and grows a tree sapling through its native growth listener.</summary>
    /// <param name="pos">The sapling block position.</param>
    [TimeDomain(TimeDomain.None)]
    public SaplingFacade Sapling(BlockPos pos) => new(_host, Copy(pos));

    /// <summary>Reads and advances the seasonal state of a native fruit tree.</summary>
    /// <param name="pos">A branch or foliage block in the tree.</param>
    [TimeDomain(TimeDomain.None)]
    public FruitTreeFacade FruitTree(BlockPos pos) => new(_host, Copy(pos));

    internal static BlockPos Copy(BlockPos pos)
    {
        ArgumentNullException.ThrowIfNull(pos);
        return pos.Copy();
    }

    internal object RequireBlockEntity(BlockPos pos, string expectedType)
        => RequireBlockEntityOnGameThread(pos, expectedType);

    internal object RequireBlockEntityOnGameThread(BlockPos pos, string expectedType) => _host.RunOnGameThread(() =>
    {
        ICoreServerAPI api = (ICoreServerAPI)_host.Server.Api;
        if (!api.World.IsFullyLoadedChunk(pos))
            throw new InvalidOperationException($"The chunk containing {pos} is not fully loaded.");

        BlockEntity? blockEntity = api.World.BlockAccessor.GetBlockEntity(pos);
        if (blockEntity == null || !TypeMatches(blockEntity, expectedType))
        {
            string actual = blockEntity?.GetType().FullName ?? "no block entity";
            throw new InvalidOperationException($"Expected {expectedType} at {pos}, found {actual}.");
        }

        return blockEntity;
    });

    internal string BlockCode(BlockPos pos) => _host.RunOnGameThread(() =>
        ((ICoreServerAPI)_host.Server.Api).World.BlockAccessor.GetBlock(pos).Code.ToString());

    internal async Task AdvanceAtAsync(BlockPos pos, double days, int maxDays, TimeSpan listenerSpan, CancellationToken ct)
    {
        if (!double.IsFinite(days) || days <= 0)
            throw new ArgumentOutOfRangeException(nameof(days), days, "Calendar advancement must be a finite positive number of days.");
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxDays);
        if (days > maxDays)
            throw new ArgumentOutOfRangeException(nameof(days), days, $"Advancement is limited to {maxDays} days per call.");

        double remaining = days;
        while (remaining > 0)
        {
            ct.ThrowIfCancellationRequested();
            _host.RunOnGameThread(() =>
            {
                ICoreServerAPI api = (ICoreServerAPI)_host.Server.Api;
                if (!api.World.IsFullyLoadedChunk(pos) || api.World.BlockAccessor.GetBlockEntity(pos) is null)
                    throw new InvalidOperationException($"The block entity at {pos} left its loaded chunk while calendar advancement was in progress.");
            });
            double stepDays = Math.Min(1, remaining);
            _host.Calendar.Advance(TimeSpan.FromDays(stepDays));
            await _host.TickListeners.FastForwardAsync(pos, listenerSpan, ct: ct).ConfigureAwait(false);
            remaining -= stepDays;
        }
    }

    internal static bool TypeMatches(object target, string fullName) =>
        target.GetType().FullName == fullName
        || target.GetType().BaseType?.FullName == fullName;

}

/// <summary>A skep's native population, flower count and harvest availability.</summary>
/// <param name="BlockCode">The placed block code.</param>
/// <param name="Population">The game's hive population value.</param>
/// <param name="NearbyFlowers">The flower count from the last completed native scan.</param>
/// <param name="NearbyHives">The nearby populated hive count from the last completed native scan.</param>
/// <param name="Harvestable">Whether the game currently permits honeycomb harvesting.</param>
/// <param name="HarvestableAtHours">The calendar hour at which the hive next becomes harvestable.</param>
public readonly record struct HiveReading(
    string BlockCode,
    string Population,
    int NearbyFlowers,
    int NearbyHives,
    bool Harvestable,
    double HarvestableAtHours);

/// <summary>A berry bush's native state and next growth interval.</summary>
/// <param name="BlockCode">The placed berry bush block code.</param>
/// <param name="State">The state's code, such as <c>empty</c>, <c>flowering</c> or <c>ripe</c>.</param>
/// <param name="Pruned">Whether the bush is currently pruned.</param>
/// <param name="HoursUntilNextStage">The time remaining according to the game's active transition.</param>
public readonly record struct BerryBushReading(string BlockCode, string State, bool Pruned, double HoursUntilNextStage);

/// <summary>A tree sapling's native growth stage and next growth deadline.</summary>
/// <param name="BlockCode">The placed sapling block code.</param>
/// <param name="Stage">The game's tree growth stage.</param>
/// <param name="GrowthAtHours">The calendar hour at which growth may next occur.</param>
public readonly record struct SaplingReading(string BlockCode, string Stage, double GrowthAtHours);

/// <summary>A fruit tree's seasonal state and progress for its registered tree type.</summary>
/// <param name="Root">The root block position.</param>
/// <param name="TreeType">The registered tree type, such as <c>apple</c>.</param>
/// <param name="State">The game's seasonal state.</param>
/// <param name="FoliageState">The selected branch or foliage block's harvest state.</param>
/// <param name="PartType">The selected tree part, such as a branch, leaves or stem.</param>
/// <param name="Progress">The game's progress through its current state.</param>
public readonly record struct FruitTreeReading(BlockPos Root, string TreeType, string State, string FoliageState, string PartType, double Progress);

internal static class EcologySystems
{
    internal const string BeeHive = "Vintagestory.GameContent.BlockEntityBeehive";
    internal const string BerryBush = "Vintagestory.GameContent.BlockEntityBerryBush";
    internal const string Sapling = "Vintagestory.GameContent.BlockEntitySapling";
    internal const string FruitTreeBranch = "Vintagestory.GameContent.BlockEntityFruitTreeBranch";
    internal const string FruitTreePart = "Vintagestory.GameContent.BlockEntityFruitTreePart";
    internal static readonly HashSet<string> FruitTreeStates = new(StringComparer.OrdinalIgnoreCase)
    {
        "Young", "Flowering", "Fruiting", "Ripe", "Empty", "EnterDormancy", "Dormant", "DormantVernalized", "Dead",
    };
    internal const string FishDepletion = "Vintagestory.GameContent.ModSystemFishDepletion";

    internal static object FindSystem(EmbeddedServerHost host, string typeName)
    {
        return host.RunOnGameThread(() =>
        {
            ICoreServerAPI api = (ICoreServerAPI)host.Server.Api;
            return api.ModLoader.Systems.FirstOrDefault(system => system.GetType().FullName == typeName)
                ?? throw new InvalidOperationException($"Vintage Story did not load {typeName}.");
        });
    }
}
