using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

namespace Zaldaryon.Pharos.Scenarios;

/// <summary>A stable pseudo-random stream for one property trial.</summary>
/// <remarks>The SplitMix64-v1 algorithm is part of Pharos's property replay format.</remarks>
public sealed class PropertyRandom
{
    private ulong _state;

    /// <summary>Creates a stream from <paramref name="seed"/>.</summary>
    public PropertyRandom(int seed) => _state = unchecked((uint)seed);

    /// <summary>Returns an integer in the inclusive range.</summary>
    public int NextInt32(int minInclusive, int maxInclusive)
    {
        if (minInclusive > maxInclusive) throw new ArgumentOutOfRangeException(nameof(minInclusive));
        ulong range = (ulong)((long)maxInclusive - minInclusive) + 1;
        ulong threshold = unchecked(0UL - range) % range;
        ulong value;
        do value = NextUInt64(); while (value < threshold);
        return checked((int)((long)minInclusive + (long)(value % range)));
    }

    /// <summary>Returns a value in the inclusive range from zero through <paramref name="maxInclusive"/>.</summary>
    public int NextInt32(int maxInclusive) => NextInt32(0, maxInclusive);

    /// <summary>Returns a value from zero, inclusive, to one, exclusive.</summary>
    public double NextDouble() => (NextUInt64() >> 11) * (1.0 / (1UL << 53));

    /// <summary>Fills <paramref name="buffer"/> from this stream.</summary>
    public void NextBytes(Span<byte> buffer)
    {
        int offset = 0;
        while (offset < buffer.Length)
        {
            ulong value = NextUInt64();
            for (int i = 0; i < sizeof(ulong) && offset < buffer.Length; i++, offset++)
            {
                buffer[offset] = (byte)value;
                value >>= 8;
            }
        }
    }

    internal ulong NextUInt64()
    {
        ulong value = (_state += 0x9E3779B97F4A7C15UL);
        value = (value ^ (value >> 30)) * 0xBF58476D1CE4E5B9UL;
        value = (value ^ (value >> 27)) * 0x94D049BB133111EBUL;
        return value ^ (value >> 31);
    }
}

/// <summary>How a generated value becomes a stable JSON value and back.</summary>
public sealed class PropertyValueCodec<T>
{
    /// <summary>Creates a codec from deterministic JSON conversion delegates.</summary>
    public PropertyValueCodec(System.Func<T, string> serialize, System.Func<string, T> deserialize)
    {
        Serialize = serialize ?? throw new ArgumentNullException(nameof(serialize));
        Deserialize = deserialize ?? throw new ArgumentNullException(nameof(deserialize));
    }

    /// <summary>Creates a codec using <see cref="System.Text.Json.JsonSerializer"/>.</summary>
    public static PropertyValueCodec<T> Json(JsonSerializerOptions? options = null) => new(
        value => JsonSerializer.Serialize(value, options),
        json => JsonSerializer.Deserialize<T>(json, options)
            ?? throw new JsonException($"The JSON value did not contain a {typeof(T).Name}."));

    /// <summary>Serializes one value as JSON.</summary>
    public System.Func<T, string> Serialize { get; }

    /// <summary>Reads one value from JSON.</summary>
    public System.Func<string, T> Deserialize { get; }
}

/// <summary>A seeded value generator, deterministic shrinker, and replay codec.</summary>
public sealed class Gen<T>
{
    private const int DefaultShrinkCandidateLimit = 500;
    private const int MaxSerializedValueCharacters = 2 * 1024 * 1024;
    private readonly System.Func<PropertyRandom, int, T> _generate;
    private readonly System.Func<T, IEnumerable<T>> _shrink;
    private readonly PropertyValueCodec<T> _codec;

    private Gen(string id, System.Func<PropertyRandom, int, T> generate, System.Func<T, IEnumerable<T>> shrink, PropertyValueCodec<T> codec)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        Id = id;
        _generate = generate ?? throw new ArgumentNullException(nameof(generate));
        _shrink = shrink ?? throw new ArgumentNullException(nameof(shrink));
        _codec = codec ?? throw new ArgumentNullException(nameof(codec));
    }

    /// <summary>The stable generator identifier stored in property replay files.</summary>
    public string Id { get; }

    /// <summary>Creates a custom generator with an ordered shrinker and a replay codec.</summary>
    public static Gen<T> Create(
        string id,
        System.Func<PropertyRandom, int, T> generate,
        System.Func<T, IEnumerable<T>> shrink,
        PropertyValueCodec<T> codec) => new(id, generate, shrink, codec);

    /// <summary>Generates one value from <paramref name="random"/> at the requested size.</summary>
    public T Generate(PropertyRandom random, int size = 100)
    {
        ArgumentNullException.ThrowIfNull(random);
        ArgumentOutOfRangeException.ThrowIfNegative(size);
        return _generate(random, size);
    }

    /// <summary>Returns up to <paramref name="maxCandidates"/> unique shrink candidates in deterministic order.</summary>
    public IEnumerable<T> Shrink(T value, int maxCandidates = DefaultShrinkCandidateLimit)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(maxCandidates);
        HashSet<string> seen = new(StringComparer.Ordinal) { Serialize(value) };
        int inspected = 0;
        using IEnumerator<T> candidates = ShrinkCandidates(value).GetEnumerator();
        while (inspected < maxCandidates && candidates.MoveNext())
        {
            inspected++;
            T candidate = candidates.Current;
            if (seen.Add(Serialize(candidate))) yield return candidate;
        }
    }

    internal IEnumerable<T> ShrinkCandidates(T value) => _shrink(value) ?? [];

    /// <summary>Serializes one generated value for replay or cloning.</summary>
    public string Serialize(T value)
    {
        string json = _codec.Serialize(value);
        if (json.Length > MaxSerializedValueCharacters) throw new InvalidDataException($"A property value may contain at most {MaxSerializedValueCharacters} JSON characters.");
        using JsonDocument _ = JsonDocument.Parse(json);
        return json;
    }

    /// <summary>Recreates a value from a replay JSON value.</summary>
    public T Deserialize(string json)
    {
        using JsonDocument _ = JsonDocument.Parse(json);
        return _codec.Deserialize(json);
    }

    internal T Clone(T value) => Deserialize(Serialize(value));
}

/// <summary>A compact, immutable set of inventory slots for generated property inputs.</summary>
public sealed class InventorySlice
{
    /// <summary>Creates a slice beginning at <paramref name="startSlot"/>.</summary>
    public InventorySlice(int startSlot, IEnumerable<ItemStack?> slots)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(startSlot);
        ArgumentNullException.ThrowIfNull(slots);
        StartSlot = startSlot;
        Slots = Array.AsReadOnly(slots.ToArray());
    }

    /// <summary>The first inventory slot represented.</summary>
    public int StartSlot { get; }

    /// <summary>The generated stack in each slot, or null for an empty slot.</summary>
    public IReadOnlyList<ItemStack?> Slots { get; }
}

/// <summary>Factories and combinators for seeded Vintage Story property inputs.</summary>
public static class Gen
{
    private const int MaxGeneratedCollectionLength = 4096;
    private const int MaxPacketPayloadLength = 1_048_576;

    /// <summary>Generates integers in an inclusive range and shrinks toward zero or the nearest boundary.</summary>
    public static Gen<int> Int32(int minInclusive, int maxInclusive)
    {
        if (minInclusive > maxInclusive) throw new ArgumentOutOfRangeException(nameof(minInclusive));
        return Gen<int>.Create(
            $"int32:{minInclusive.ToString(CultureInfo.InvariantCulture)}:{maxInclusive.ToString(CultureInfo.InvariantCulture)}:v1",
            (random, _) => random.NextInt32(minInclusive, maxInclusive),
            value => ShrinkInt(value, minInclusive, maxInclusive),
            PropertyValueCodec<int>.Json());
    }

    /// <summary>Generates booleans and shrinks true to false.</summary>
    public static Gen<bool> Boolean() => Gen<bool>.Create(
        "boolean:v1",
        (random, _) => random.NextInt32(0, 1) == 1,
        value => value ? [false] : [],
        PropertyValueCodec<bool>.Json());

    /// <summary>Generates byte payloads up to <paramref name="maxLength"/> and shrinks toward empty bytes.</summary>
    public static Gen<byte[]> PacketPayload(int maxLength)
    {
        if (maxLength < 0 || maxLength > MaxPacketPayloadLength) throw new ArgumentOutOfRangeException(nameof(maxLength));
        return Gen<byte[]>.Create(
            $"packet-payload:{maxLength.ToString(CultureInfo.InvariantCulture)}:v1",
            (random, size) =>
            {
                int length = random.NextInt32(0, Math.Min(maxLength, size));
                byte[] bytes = new byte[length];
                random.NextBytes(bytes);
                return bytes;
            },
            ShrinkBytes,
            new PropertyValueCodec<byte[]>(
                bytes => JsonSerializer.Serialize(Convert.ToBase64String(bytes)),
                json =>
                {
                    string encoded = JsonSerializer.Deserialize<string>(json) ?? throw new JsonException("A packet payload must be a base64 string.");
                    byte[] bytes;
                    try { bytes = Convert.FromBase64String(encoded); }
                    catch (FormatException ex) { throw new JsonException("A packet payload must be valid base64.", ex); }
                    if (bytes.Length > maxLength) throw new JsonException($"A packet payload may contain at most {maxLength} bytes.");
                    return bytes;
                }));
    }

    /// <summary>Generates block positions in the supplied coordinate range and shrinks them toward the origin.</summary>
    public static Gen<BlockPos> BlockPos(int minCoordinate, int maxCoordinate, int dimension = 0)
    {
        if (minCoordinate > maxCoordinate) throw new ArgumentOutOfRangeException(nameof(minCoordinate));
        return Gen<BlockPos>.Create(
            $"block-pos:{minCoordinate.ToString(CultureInfo.InvariantCulture)}:{maxCoordinate.ToString(CultureInfo.InvariantCulture)}:{dimension.ToString(CultureInfo.InvariantCulture)}:v1",
            (random, _) => new BlockPos(
                random.NextInt32(minCoordinate, maxCoordinate),
                random.NextInt32(minCoordinate, maxCoordinate),
                random.NextInt32(minCoordinate, maxCoordinate),
                dimension),
            position => ShrinkBlockPos(position, minCoordinate, maxCoordinate, dimension),
            new PropertyValueCodec<BlockPos>(
                position => new JsonObject
                {
                    ["x"] = position.X,
                    ["y"] = position.Y,
                    ["z"] = position.Z,
                    ["dimension"] = position.dimension,
                }.ToJsonString(),
                json =>
                {
                    JsonObject value = JsonNode.Parse(json)?.AsObject() ?? throw new JsonException("A block position must be a JSON object.");
                    return new BlockPos(value["x"]!.GetValue<int>(), value["y"]!.GetValue<int>(), value["z"]!.GetValue<int>(), value["dimension"]!.GetValue<int>());
                }));
    }

    /// <summary>Generates registered items matching <paramref name="codePattern"/> and shrinks stack sizes.</summary>
    /// <remarks>Creates its item-code domain immediately, so query the live item registry from the game thread.</remarks>
    public static Gen<ItemStack> Item(ICoreAPI api, string codePattern, int maxStackSize = 64)
    {
        ArgumentNullException.ThrowIfNull(api);
        ArgumentException.ThrowIfNullOrWhiteSpace(codePattern);
        if (maxStackSize < 1) throw new ArgumentOutOfRangeException(nameof(maxStackSize));

        Item[] items = api.World.SearchItems(new AssetLocation(codePattern))
            .Where(item => item?.Code != null)
            .OrderBy(item => item.Code.ToString(), StringComparer.Ordinal)
            .ToArray();
        if (items.Length == 0) throw new ArgumentException($"No registered items match '{codePattern}'.", nameof(codePattern));
        Dictionary<string, Item> byCode = items.ToDictionary(item => item.Code.ToString(), StringComparer.Ordinal);
        string[] codes = [.. byCode.Keys.Order(StringComparer.Ordinal)];

        int MaximumCount(string code)
        {
            if (!byCode.TryGetValue(code, out Item? item))
            {
                throw new JsonException($"Item '{code}' is outside generator domain '{codePattern}'.");
            }

            return Math.Min(maxStackSize, item.MaxStackSize);
        }

        ItemStack Make(string code, int count)
        {
            int maximum = MaximumCount(code);
            if (count < 1 || count > maximum) throw new JsonException($"Item '{code}' stack count must be from 1 to {maximum}.");
            Item item = byCode[code];

            return new ItemStack(item, count);
        }

        string Code(ItemStack stack) => stack.Collectible?.Code?.ToString()
            ?? throw new JsonException("An item stack without a registered collectible cannot be replayed.");

        string Serialize(ItemStack stack)
        {
            string code = Code(stack);
            int maximum = MaximumCount(code);
            if (stack.StackSize < 1 || stack.StackSize > maximum)
                throw new JsonException($"Item '{code}' stack count must be from 1 to {maximum}.");
            return new JsonObject { ["code"] = code, ["count"] = stack.StackSize }.ToJsonString();
        }

        string itemDomain = string.Join("\n", codes.Select(code => $"{code}:{MaximumCount(code)}"));
        string itemDomainHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(itemDomain))).ToLowerInvariant();

        return Gen<ItemStack>.Create(
            $"item:{codePattern}:{maxStackSize.ToString(CultureInfo.InvariantCulture)}:{itemDomainHash}:v1",
            (random, _) =>
            {
                string code = codes[random.NextInt32(0, codes.Length - 1)];
                return Make(code, random.NextInt32(1, MaximumCount(code)));
            },
            stack =>
            {
                string code = Code(stack);
                List<ItemStack> candidates = [];
                foreach (int count in ShrinkInt(stack.StackSize, 1, MaximumCount(code))) candidates.Add(Make(code, count));
                int index = Array.BinarySearch(codes, code, StringComparer.Ordinal);
                for (int i = 0; i < index; i++) candidates.Add(Make(codes[i], Math.Min(stack.StackSize, MaximumCount(codes[i]))));
                return candidates;
            },
            new PropertyValueCodec<ItemStack>(
                Serialize,
                json =>
                {
                    JsonObject value = JsonNode.Parse(json)?.AsObject() ?? throw new JsonException("An item stack must be a JSON object.");
                    int count = value["count"]!.GetValue<int>();
                    return Make(value["code"]!.GetValue<string>(), count);
                }));
    }

    /// <summary>Generates inventory slot lists and shrinks by removing slots, then reducing their stacks.</summary>
    public static Gen<InventorySlice> InventorySlice(Gen<ItemStack> items, int maxSlots, int maxStartSlot = 0)
    {
        ArgumentNullException.ThrowIfNull(items);
        ValidateCollectionLimit(maxSlots, nameof(maxSlots));
        ArgumentOutOfRangeException.ThrowIfNegative(maxStartSlot);
        return Gen<InventorySlice>.Create(
            $"inventory-slice:{items.Id}:{maxSlots.ToString(CultureInfo.InvariantCulture)}:{maxStartSlot.ToString(CultureInfo.InvariantCulture)}:v1",
            (random, size) =>
            {
                int count = random.NextInt32(0, Math.Min(maxSlots, size));
                ItemStack?[] slots = new ItemStack?[count];
                for (int i = 0; i < slots.Length; i++)
                {
                    if (random.NextInt32(0, 3) != 0) slots[i] = items.Generate(random, size);
                }

                return new InventorySlice(random.NextInt32(0, maxStartSlot), slots);
            },
            slice => ShrinkSlice(slice, items),
            new PropertyValueCodec<InventorySlice>(
                slice => SerializeSlice(slice, items),
                json => DeserializeSlice(json, items, maxSlots, maxStartSlot)));
    }

    /// <summary>Generates a bounded crafting or inventory arrangement. Use a slot count that matches the target grid.</summary>
    public static Gen<InventorySlice> GridArrangement(Gen<ItemStack> items, int maxItems = 16) => InventorySlice(items, maxItems);

    /// <summary>Generates lists up to <paramref name="maxLength"/> and shrinks by deleting ranges and shrinking elements.</summary>
    public static Gen<IReadOnlyList<T>> ListOf<T>(Gen<T> elements, int maxLength)
    {
        ArgumentNullException.ThrowIfNull(elements);
        ValidateCollectionLimit(maxLength, nameof(maxLength));
        return Gen<IReadOnlyList<T>>.Create(
            $"list:{elements.Id}:{maxLength.ToString(CultureInfo.InvariantCulture)}:v1",
            (random, size) =>
            {
                int count = random.NextInt32(0, Math.Min(maxLength, size));
                T[] values = new T[count];
                for (int i = 0; i < values.Length; i++) values[i] = elements.Generate(random, size);
                return Array.AsReadOnly(values);
            },
            values => ShrinkList(values, elements),
            new PropertyValueCodec<IReadOnlyList<T>>(
                values => JsonSerializer.Serialize(values.Select(elements.Serialize).ToArray()),
                json =>
                {
                    string[] entries = JsonSerializer.Deserialize<string[]>(json) ?? throw new JsonException("A generated list must be a JSON array.");
                    if (entries.Length > maxLength) throw new JsonException($"A generated list may contain at most {maxLength} values.");
                    return Array.AsReadOnly(entries.Select(elements.Deserialize).ToArray());
                }));
    }

    /// <summary>Chooses among fixed values and shrinks toward the first choice.</summary>
    public static Gen<T> Choose<T>(IReadOnlyList<T> values, PropertyValueCodec<T> codec, IEqualityComparer<T>? comparer = null)
    {
        ArgumentNullException.ThrowIfNull(values);
        ArgumentNullException.ThrowIfNull(codec);
        if (values.Count == 0 || values.Count > MaxGeneratedCollectionLength) throw new ArgumentOutOfRangeException(nameof(values));
        T[] choices = values.ToArray();
        comparer ??= EqualityComparer<T>.Default;
        string choiceMaterial = JsonSerializer.Serialize(choices.Select(codec.Serialize).ToArray());
        string choiceHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(choiceMaterial))).ToLowerInvariant();
        return Gen<T>.Create(
            $"choose:{typeof(T).FullName}:{choiceHash}:v1",
            (random, _) => codec.Deserialize(codec.Serialize(choices[random.NextInt32(0, choices.Length - 1)])),
            value =>
            {
                int index = Array.FindIndex(choices, candidate => comparer.Equals(candidate, value));
                return index < 0 ? [] : choices.Take(index).Select(choice => codec.Deserialize(codec.Serialize(choice)));
            },
            codec);
    }

    private static IEnumerable<int> ShrinkInt(int value, int min, int max)
    {
        int target = Math.Clamp(0, min, max);
        if (value == target) yield break;
        yield return target;
        long distance = (long)value - target;
        while (Math.Abs(distance) > 1)
        {
            distance /= 2;
            long candidate = target + distance;
            if (candidate >= min && candidate <= max && candidate != value) yield return (int)candidate;
        }

        if (value > min) yield return min;
        else if (value < max) yield return max;
    }

    private static IEnumerable<byte[]> ShrinkBytes(byte[] value)
    {
        if (value.Length == 0) yield break;
        yield return [];
        foreach (byte[] shorter in DeleteRanges(value)) yield return shorter;

        for (int i = 0; i < value.Length; i++)
        {
            if (value[i] == 0) continue;
            byte[] candidate = (byte[])value.Clone();
            candidate[i] = 0;
            yield return candidate;
            candidate[i] = (byte)(value[i] / 2);
            if (candidate[i] != 0) yield return candidate;
        }
    }

    private static IEnumerable<BlockPos> ShrinkBlockPos(BlockPos value, int min, int max, int dimension)
    {
        foreach (int x in ShrinkInt(value.X, min, max)) yield return new BlockPos(x, value.Y, value.Z, value.dimension);
        foreach (int y in ShrinkInt(value.Y, min, max)) yield return new BlockPos(value.X, y, value.Z, value.dimension);
        foreach (int z in ShrinkInt(value.Z, min, max)) yield return new BlockPos(value.X, value.Y, z, value.dimension);
        if (value.dimension != dimension) yield return new BlockPos(value.X, value.Y, value.Z, dimension);
    }

    private static IEnumerable<InventorySlice> ShrinkSlice(InventorySlice slice, Gen<ItemStack> items)
    {
        foreach (int startSlot in ShrinkInt(slice.StartSlot, 0, slice.StartSlot))
        {
            yield return new InventorySlice(startSlot, slice.Slots);
        }

        foreach (ItemStack?[] slots in ClearRanges(slice.Slots)) yield return new InventorySlice(slice.StartSlot, TrimTrailingEmptySlots(slots));
        for (int i = 0; i < slice.Slots.Count; i++)
        {
            if (slice.Slots[i] is not { } item) continue;
            foreach (ItemStack shrunk in items.Shrink(item))
            {
                ItemStack?[] slots = slice.Slots.ToArray();
                slots[i] = shrunk;
                yield return new InventorySlice(slice.StartSlot, slots);
            }
        }
    }

    private static IEnumerable<ItemStack?[]> ClearRanges(IReadOnlyList<ItemStack?> values)
    {
        for (int width = values.Count; width > 0; width /= 2)
        {
            for (int start = 0; start + width <= values.Count; start += width)
            {
                ItemStack?[] candidate = values.ToArray();
                Array.Clear(candidate, start, width);
                yield return candidate;
            }
        }
    }

    private static ItemStack?[] TrimTrailingEmptySlots(ItemStack?[] slots)
    {
        int length = slots.Length;
        while (length > 0 && slots[length - 1] is null) length--;
        return length == slots.Length ? slots : slots[..length];
    }

    private static IEnumerable<IReadOnlyList<T>> ShrinkList<T>(IReadOnlyList<T> values, Gen<T> elements)
    {
        foreach (T[] shorter in DeleteRanges(values)) yield return Array.AsReadOnly(shorter);
        for (int i = 0; i < values.Count; i++)
        {
            foreach (T shrunk in elements.Shrink(values[i]))
            {
                T[] candidate = values.ToArray();
                candidate[i] = shrunk;
                yield return Array.AsReadOnly(candidate);
            }
        }
    }

    private static IEnumerable<T[]> DeleteRanges<T>(IReadOnlyList<T> values)
    {
        for (int width = values.Count; width > 0; width /= 2)
        {
            for (int start = 0; start + width <= values.Count; start += width)
            {
                T[] candidate = new T[values.Count - width];
                for (int from = 0, to = 0; from < values.Count; from++)
                {
                    if (from < start || from >= start + width) candidate[to++] = values[from];
                }

                yield return candidate;
            }
        }
    }

    private static string SerializeSlice(InventorySlice slice, Gen<ItemStack> items)
    {
        JsonArray slots = [];
        foreach (ItemStack? item in slice.Slots)
        {
            slots.Add(item is null ? null : JsonNode.Parse(items.Serialize(item)));
        }

        return new JsonObject { ["startSlot"] = slice.StartSlot, ["slots"] = slots }.ToJsonString();
    }

    private static InventorySlice DeserializeSlice(string json, Gen<ItemStack> items, int maxSlots, int maxStartSlot)
    {
        JsonObject value = JsonNode.Parse(json)?.AsObject() ?? throw new JsonException("An inventory slice must be a JSON object.");
        JsonArray slots = value["slots"]?.AsArray() ?? throw new JsonException("An inventory slice must contain a slots array.");
        if (slots.Count > maxSlots) throw new JsonException($"An inventory slice may contain at most {maxSlots} slots.");
        int startSlot = value["startSlot"]!.GetValue<int>();
        if (startSlot < 0 || startSlot > maxStartSlot) throw new JsonException($"An inventory slice start slot must be from zero to {maxStartSlot}.");
        ItemStack?[] result = new ItemStack?[slots.Count];
        for (int i = 0; i < slots.Count; i++)
        {
            if (slots[i] is { } item) result[i] = items.Deserialize(item.ToJsonString());
        }

        return new InventorySlice(startSlot, result);
    }

    private static void ValidateCollectionLimit(int limit, string name)
    {
        if (limit < 0 || limit > MaxGeneratedCollectionLength) throw new ArgumentOutOfRangeException(name);
    }
}
