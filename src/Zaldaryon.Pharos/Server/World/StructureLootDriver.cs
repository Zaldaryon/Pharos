using System.Collections;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Zaldaryon.Pharos.Metrics;

namespace Zaldaryon.Pharos.Server;

/// <summary>A single item or block loot outcome across seeded native rolls.</summary>
public sealed record LootCount(string Code, EnumItemClass Class, long Quantity, int Occurrences);

/// <summary>The actual distribution of native loot rolls.</summary>
public sealed class LootDistribution
{
    internal LootDistribution(int rolls, IReadOnlyList<LootCount> counts, int emptyRolls, double? totalValue)
        => (Rolls, Counts, EmptyRolls, TotalValue) = (rolls, counts, emptyRolls, totalValue);
    /// <summary>Number of native rolls.</summary>
    public int Rolls { get; }
    /// <summary>Counts by collectible code and class.</summary>
    public IReadOnlyList<LootCount> Counts { get; }
    /// <summary>Rolls producing no items.</summary>
    public int EmptyRolls { get; }
    /// <summary>Total value using the caller's valuation function, or null if not supplied.</summary>
    public double? TotalValue { get; }
    /// <summary>Publishes loot distribution counts and optional mean value per roll.</summary>
    public void Publish(string key)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        string prefix = "worldgen.loot." + FindResult.NormalizeMetricKey(key);
        var metrics = new List<MetricReading> { new(prefix + ".items_per_roll", Counts.Sum(c => (double)c.Quantity) / Rolls, MetricUnit.ItemsPerRoll, MetricDirection.Neutral, MetricClock.Seeded),
            new(prefix + ".empty_rolls", EmptyRolls, MetricUnit.Count, MetricDirection.Neutral, MetricClock.Exact) };
        if (TotalValue is double value) metrics.Add(new(prefix + ".value_per_roll", value / Rolls, MetricUnit.Count, MetricDirection.Neutral, MetricClock.Seeded));
        Zaldaryon.Pharos.Metrics.Metrics.Publish(metrics);
    }
}

/// <summary>A code referenced by a loot definition that does not resolve to a registered collectible.</summary>
public sealed record UnresolvedLoot(string Source, string Code, EnumItemClass Class);

/// <summary>Rolls real game loot without breaking blocks or changing a container's inventory.</summary>
public sealed class StructureLootDriver
{
    private readonly EmbeddedServerHost _host;
    internal StructureLootDriver(EmbeddedServerHost host) => _host = host;

    /// <summary>Samples a native loot vessel or registered stack randomizer with the default seed.</summary>
    [TimeDomain(TimeDomain.Random)]
    public LootDistribution Roll(string code, int rolls) => Roll(code, rolls, 0, null);

    /// <summary>Samples a native loot vessel or registered stack randomizer with a specified seed.</summary>
    [TimeDomain(TimeDomain.Random)]
    public LootDistribution Roll(string code, int rolls, int seed) => Roll(code, rolls, seed, null);

    /// <summary>Calls the native loot vessel or registered stack randomizer using a local seeded stream.</summary>
    [TimeDomain(TimeDomain.Random)]
    public LootDistribution Roll(string code, int rolls, int seed, System.Func<ItemStack, double>? value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(code);
        CheckRolls(rolls);
        // Registered container stack randomizers are items rather than blocks.
        ItemStack? template = _host.RunOnGameThread(() =>
        {
            Item? item = _host.Api.World.GetItem(new AssetLocation(code));
            return IsNative(item, "Vintagestory.GameContent.ItemStackRandomizer") ? new ItemStack(item) : null;
        });
        if (template != null) return Roll(template, rolls, seed, value);
        return _host.RunOnGameThread(() => _host.Structures.Quiesce(() =>
        {
            Block block = _host.Api.World.GetBlock(new AssetLocation(code)) ?? throw new ArgumentException($"Unknown block '{code}'.", nameof(code));
            if (!IsNative(block, "Vintagestory.GameContent.BlockLootVessel")) throw new ArgumentException($"'{code}' is not a native loot vessel.", nameof(code));
            var list = GameMembers.Get(block, "lootList") ?? throw new InvalidOperationException("The loot vessel has not loaded its loot list.");
            var entries = (IList)GameMembers.Get(list, "lootItems")!;
            object[] original = entries.Cast<object>().ToArray();
            Random? previous = _host.Server.rand.Value;
            _host.Server.rand.Value = new Random(seed);
            try { return Sample(rolls, () => block.GetDrops(_host.Api.World, new BlockPos(0), null, 1), value); }
            finally
            {
                _host.Server.rand.Value = previous!;
                entries.Clear(); foreach (object entry in original) entries.Add(entry);
            }
        }));
    }

    /// <summary>Samples a native container randomizer with the default seed.</summary>
    [TimeDomain(TimeDomain.Random)]
    public LootDistribution Roll(ItemStack template, int rolls) => Roll(template, rolls, 0, null);

    /// <summary>Samples a native container randomizer with a specified seed.</summary>
    [TimeDomain(TimeDomain.Random)]
    public LootDistribution Roll(ItemStack template, int rolls, int seed) => Roll(template, rolls, seed, null);

    /// <summary>Resolves the same native loot/stack randomizer used when importing structure containers.</summary>
    /// <remarks>Every roll uses a fresh copy. The input stack, inventory, randomizer order and live RNG are not changed.</remarks>
    [TimeDomain(TimeDomain.Random)]
    public LootDistribution Roll(ItemStack template, int rolls, int seed, System.Func<ItemStack, double>? value)
    {
        ArgumentNullException.ThrowIfNull(template);
        CheckRolls(rolls);
        ItemStack originalStack = template.Clone();
        return _host.RunOnGameThread(() => _host.Structures.Quiesce(() =>
        {
            CollectibleObject collectible = originalStack.Collectible;
            bool stackRandomizer = IsNative(collectible, "Vintagestory.GameContent.ItemStackRandomizer");
            if (!stackRandomizer && !IsNative(collectible, "Vintagestory.GameContent.ItemLootRandomizer"))
                throw new ArgumentException("The template must be a native container randomizer.", nameof(template));
            var previous = GameMembers.Get(collectible, "rand");
            Array? entries = stackRandomizer ? (Array?)GameMembers.Get(collectible, "Stacks") : null;
            Array? original = entries?.Clone() as Array;
            GameMembers.Set(collectible, "rand", new Random(seed));
            try
            {
                return Sample(rolls, () =>
                {
                    var slot = new DummySlot(originalStack.Clone());
                    ((IResolvableCollectible)collectible).Resolve(slot, _host.Api.World, true);
                    return slot.Itemstack == null ? [] : [slot.Itemstack];
                }, value);
            }
            finally
            {
                GameMembers.Set(collectible, "rand", previous);
                if (entries != null && original != null) Array.Copy(original, entries, entries.Length);
            }
        }));
    }

    /// <summary>Checks native vessel, static randomizer and schematic container stack references in a domain.</summary>
    [TimeDomain(TimeDomain.None)]
    public IReadOnlyList<UnresolvedLoot> Unresolved(string domain)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(domain);
        return _host.RunOnGameThread(() => _host.Structures.Quiesce(() =>
        {
            var world = _host.Api.World;
            var errors = new List<UnresolvedLoot>();
            void Check(string source, AssetLocation code, EnumItemClass itemClass)
            {
                if (itemClass == EnumItemClass.Block ? world.GetBlock(code) == null : world.GetItem(code) == null)
                    errors.Add(new(source, code.ToString(), itemClass));
            }
            foreach (Block block in world.Blocks.Where(b => b?.Code?.Domain == domain && IsNative(b, "Vintagestory.GameContent.BlockLootVessel")))
            {
                object? list = GameMembers.Get(block, "lootList");
                if (list == null) continue;
                foreach (object entry in StructureDriver.Objects(GameMembers.Get(list, "lootItems")))
                    foreach (AssetLocation code in StructureDriver.Objects(GameMembers.Get(entry, "codes")).Cast<AssetLocation>())
                        Check(block.Code.ToString(), code, (EnumItemClass)GameMembers.Get(entry, "type")!);
            }
            foreach (Item item in world.Items.Where(i => i?.Code?.Domain == domain && IsNative(i, "Vintagestory.GameContent.ItemStackRandomizer")))
                foreach (object entry in StructureDriver.Objects(GameMembers.Get(item, "Stacks")))
                    Check(item.Code.ToString(), new AssetLocation((string)GameMembers.Get(entry, "Code")!), (EnumItemClass)GameMembers.Get(entry, "Type")!);
            // Container loot is serialized in schematic block-entity trees. Inspect the
            // original ID mapping before the game's importer discards unresolved stacks.
            foreach (string folder in new[] { "schematics/", "story/", "dungeontiles/", "hookgeneratedstructures/" })
            {
                foreach (IAsset asset in _host.Api.Assets.GetManyInCategory("worldgen", folder, domain))
                {
                    if (asset.Location.Domain != domain || !asset.Location.Path.EndsWith(".json", StringComparison.Ordinal)) continue;
                    var schematic = asset.ToObject<BlockSchematic>();
                    if (schematic?.BlockEntities == null) continue;
                    foreach (var encoded in schematic.BlockEntities.Values)
                    {
                        var tree = schematic.DecodeBlockEntityData(encoded);
                        foreach (ItemStack stack in EmbeddedStacks(tree))
                        {
                            var map = stack.Class == EnumItemClass.Block ? schematic.BlockCodes : schematic.ItemCodes;
                            if (map == null || !map.TryGetValue(stack.Id, out AssetLocation? itemCode))
                                errors.Add(new(asset.Location.ToString(), $"unmapped-id:{stack.Id}", stack.Class));
                            else Check(asset.Location.ToString(), itemCode, stack.Class);
                        }
                    }
                }
            }
            return Array.AsReadOnly(errors.Distinct().OrderBy(e => e.Source, StringComparer.Ordinal).ThenBy(e => e.Code, StringComparer.Ordinal).ToArray());
        }));
    }

    /// <summary>Reads actual collectible stacks from a native structure container inventory, without taking them.</summary>
    [TimeDomain(TimeDomain.None)]
    public IReadOnlyList<ItemStack> Contents(BlockPos pos)
    {
        ArgumentNullException.ThrowIfNull(pos);
        BlockPos copy = pos.Copy();
        return _host.RunOnGameThread(() =>
        {
            if (_host.Api.World.BlockAccessor.GetBlockEntity(copy) is not IBlockEntityContainer container)
                throw new InvalidOperationException($"No native container at {copy}.");
            return Array.AsReadOnly(container.Inventory.Where(slot => !slot.Empty).Select(slot => slot.Itemstack!.Clone()).ToArray());
        });
    }

    private static IEnumerable<ItemStack> EmbeddedStacks(ITreeAttribute tree)
    {
        foreach (var entry in tree)
        {
            if (entry.Value is ITreeAttribute nested)
                foreach (var stack in EmbeddedStacks(nested)) yield return stack;
            else if (entry.Value is ItemstackAttribute { value: { } stack })
            {
                yield return stack;
                foreach (var nestedStack in EmbeddedStacks(stack.Attributes)) yield return nestedStack;
            }
        }
    }

    internal static LootDistribution Sample(int rolls, System.Func<ItemStack[]> roll, System.Func<ItemStack, double>? value)
    {
        var quantities = new Dictionary<(string Code, EnumItemClass Class), (long Quantity, int Occurrences)>();
        int empty = 0;
        double total = 0;
        for (int i = 0; i < rolls; i++)
        {
            ItemStack[] stacks = roll().Where(s => s?.Collectible?.Code != null && s.StackSize > 0).ToArray();
            if (stacks.Length == 0) empty++;
            foreach (var group in stacks.GroupBy(s => (s.Collectible.Code.ToString(), s.Class)))
            {
                quantities.TryGetValue(group.Key, out var previous);
                quantities[group.Key] = (checked(previous.Quantity + group.Sum(s => (long)s.StackSize)), previous.Occurrences + 1);
            }
            if (value != null) foreach (ItemStack stack in stacks)
            {
                double amount = value(stack.Clone());
                if (!double.IsFinite(amount) || !double.IsFinite(total + amount)) throw new ArgumentException("Loot value must be finite.", nameof(value));
                total += amount;
            }
        }
        return new(rolls, Array.AsReadOnly(quantities.Select(kv => new LootCount(kv.Key.Code, kv.Key.Class, kv.Value.Quantity, kv.Value.Occurrences))
            .OrderBy(count => count.Code, StringComparer.Ordinal).ThenBy(count => count.Class).ToArray()), empty, value == null ? null : total);
    }
    private static void CheckRolls(int rolls)
    {
        if (rolls < 1 || rolls > 100000) throw new ArgumentOutOfRangeException(nameof(rolls), "Use 1 to 100,000 rolls.");
    }
    private static bool IsNative(CollectibleObject? collectible, string name)
    {
        for (Type? type = collectible?.GetType(); type != null; type = type.BaseType) if (type.FullName == name) return true;
        return false;
    }
}
