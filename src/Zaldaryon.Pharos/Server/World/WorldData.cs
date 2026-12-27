using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.API.Util;
using Vintagestory.Server;
using Vintagestory.Common;

namespace Zaldaryon.Pharos.Server;

/// <summary>The four persistent world data layers, distinct even if they share a key.</summary>
public enum WorldDataKind
{
    /// <summary>Data stored in a three-dimensional chunk.</summary>
    Chunk,
    /// <summary>Data stored in a column's map chunk.</summary>
    MapChunk,
    /// <summary>Data stored in a map region.</summary>
    Region,
    /// <summary>Data stored in the game's save.</summary>
    Save
}

/// <summary>Identifies one persistent data key. Coordinates are layer indices, not block positions.</summary>
public sealed class WorldDataKey
{
    internal WorldDataKey(WorldDataKind kind, int x, int y, int z, string key)
    {
        Kind = kind;
        X = x;
        Y = y;
        Z = z;
        Key = key;
    }
    /// <summary>The storage layer.</summary>
    public WorldDataKind Kind { get; }
    /// <summary>Layer X index.</summary>
    public int X { get; }
    /// <summary>Layer Y index (including the dimension offset for a chunk).</summary>
    public int Y { get; }
    /// <summary>Layer Z index.</summary>
    public int Z { get; }
    /// <summary>The original mod data key.</summary>
    public string Key { get; }
}

/// <summary>An independent copy of persistent data, including empty values and layer identity.</summary>
public sealed class WorldDataSnapshot
{
    internal readonly Dictionary<(WorldDataKind Kind, int X, int Y, int Z, string Key), byte[]> Entries;
    internal WorldDataSnapshot(Dictionary<(WorldDataKind, int, int, int, string), byte[]> entries) => Entries = entries;

    /// <summary>Number of stored values.</summary>
    public int Count => Entries.Count;
}

/// <summary>Keys added, removed or changed between two snapshots.</summary>
public sealed class WorldDataDiff
{
    internal WorldDataDiff(IReadOnlyList<WorldDataKey> added, IReadOnlyList<WorldDataKey> removed, IReadOnlyList<WorldDataKey> changed)
    {
        Added = added;
        Removed = removed;
        Changed = changed;
        ChangedKeys = Array.AsReadOnly(added.Concat(removed).Concat(changed).Select(k => k.Key)
            .Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray());
    }

    /// <summary>Keys that were absent before.</summary>
    public IReadOnlyList<WorldDataKey> Added { get; }
    /// <summary>Keys that are absent afterwards.</summary>
    public IReadOnlyList<WorldDataKey> Removed { get; }
    /// <summary>Keys whose bytes differ.</summary>
    public IReadOnlyList<WorldDataKey> Changed { get; }
    /// <summary>Distinct names across all changed storage locations.</summary>
    public IReadOnlyList<string> ChangedKeys { get; }
}

/// <summary>Access to one persistent data layer. Resolves its live object for every operation.</summary>
/// <remarks>Operations run on the game thread. Quiesce world generation and external writers for
/// consistent enumeration and snapshots; native mod-data dictionaries are not transactional.</remarks>
public sealed class WorldDataLayer
{
    private readonly EmbeddedServerHost _host;
    private readonly WorldDataKind _kind;
    private readonly BlockPos? _position;

    internal WorldDataLayer(EmbeddedServerHost host, WorldDataKind kind, BlockPos? position)
    {
        _host = host;
        _kind = kind;
        _position = position?.Copy();
    }

    /// <summary>Reads a copy of stored bytes, or null for a missing key.</summary>
    public byte[]? GetBytes(string key)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        return _host.RunOnGameThread(() => Storage().Get(key)?.ToArray());
    }

    /// <summary>Reads a game-serialized typed value, or default if no key exists.</summary>
    public T? Get<T>(string key) => Get<T?>(key, default);

    /// <summary>Reads a game-serialized typed value, or the supplied fallback if no key exists.</summary>
    public T Get<T>(string key, T fallback)
    {
        byte[]? bytes = GetBytes(key);
        return bytes == null ? fallback : SerializerUtil.Deserialize<T>(bytes);
    }

    /// <summary>Writes a copy of the supplied bytes through the native persistence API.</summary>
    public void SetBytes(string key, byte[] data)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        ArgumentNullException.ThrowIfNull(data);
        byte[] copy = data.ToArray();
        _host.RunOnGameThread(() => Storage().Set(key, copy));
    }

    /// <summary>Serializes a typed value with the game's serializer.</summary>
    public void Set<T>(string key, T value) => SetBytes(key, SerializerUtil.Serialize(value));

    /// <summary>Removes a persistent key through its native storage layer.</summary>
    public void Remove(string key)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        _host.RunOnGameThread(() => Storage().Remove(key));
    }

    /// <summary>Returns the layer's non-null stored keys in ordinal order.</summary>
    public IReadOnlyList<string> Keys() =>
        _host.RunOnGameThread<IReadOnlyList<string>>(() => Array.AsReadOnly(Storage().Data.Where(pair => pair.Value != null).Select(pair => pair.Key).Order(StringComparer.Ordinal).ToArray()));

    internal DataStorage Storage()
    {
        var access = _host.Api.World.BlockAccessor;
        var world = _host.Api.WorldManager;
        BlockPos? pos = _position;
        if (pos != null && (pos.X < 0 || pos.Z < 0 || pos.Y < 0 || pos.Y >= access.MapSizeY ||
                            pos.X >= access.MapSizeX || pos.Z >= access.MapSizeZ))
            throw new ArgumentOutOfRangeException(nameof(pos), "Position is outside the world.");

        switch (_kind)
        {
            case WorldDataKind.Chunk:
                var chunk = access.GetChunkAtBlockPos(pos!) as ServerChunk
                    ?? throw new InvalidOperationException($"Chunk at {pos} is not loaded.");
                return new(chunk.ModData, chunk.GetModdata, chunk.SetModdata, chunk.RemoveModdata);
            case WorldDataKind.MapChunk:
                var map = access.GetMapChunkAtBlockPos(pos!) as ServerMapChunk
                    ?? throw new InvalidOperationException($"Map chunk at {pos} is not loaded.");
                return new(map.Moddata, map.GetModdata, map.SetModdata, map.RemoveModdata);
            case WorldDataKind.Region:
                var region = world.GetMapRegion(pos!.X / world.RegionSize, pos.Z / world.RegionSize)
                    ?? throw new InvalidOperationException($"Map region at {pos} is not loaded.");
                return new(region.ModData, region.GetModdata, region.SetModdata, region.RemoveModdata);
            case WorldDataKind.Save:
                var save = world.SaveGame as SaveGame
                    ?? throw new InvalidOperationException("The native save game is unavailable.");
                return new(save.ModData ?? new System.Collections.Concurrent.ConcurrentDictionary<string, byte[]>(), save.GetData, save.StoreData,
                    key => { save.ModData?.TryRemove(key, out _); });
            default:
                throw new ArgumentOutOfRangeException();
        }
    }

    internal sealed class DataStorage(
        IDictionary<string, byte[]> data, System.Func<string, byte[]?> get, Action<string, byte[]> set, Action<string> remove)
    {
        internal IDictionary<string, byte[]> Data { get; } = data;
        internal System.Func<string, byte[]?> Get { get; } = get;
        internal Action<string, byte[]> Set { get; } = set;
        internal Action<string> Remove { get; } = remove;
    }
}

/// <summary>Reads, writes and compares persistent world data using the native game's storage layers.</summary>
public sealed class WorldData
{
    private readonly EmbeddedServerHost _host;
    internal WorldData(EmbeddedServerHost host) => _host = host;

    /// <summary>The dimension-aware chunk at the position.</summary>
    public WorldDataLayer Chunk(BlockPos pos) => new(_host, WorldDataKind.Chunk, pos ?? throw new ArgumentNullException(nameof(pos)));
    /// <summary>The column's map chunk. Map columns are shared across dimensions.</summary>
    public WorldDataLayer MapChunk(BlockPos pos) => new(_host, WorldDataKind.MapChunk, pos ?? throw new ArgumentNullException(nameof(pos)));
    /// <summary>The world map region at the position.</summary>
    public WorldDataLayer Region(BlockPos pos) => new(_host, WorldDataKind.Region, pos ?? throw new ArgumentNullException(nameof(pos)));
    /// <summary>The save game's persistent data.</summary>
    public WorldDataLayer Save => new(_host, WorldDataKind.Save, null);

    /// <summary>Copies every stored key in the inclusive loaded region and the save game.</summary>
    /// <remarks>Quiesce generation and mod workers which may write these keys before calling.</remarks>
    public WorldDataSnapshot Snapshot(BlockPos min, BlockPos max) =>
        Snapshot(min, max, 64L * 1024 * 1024, 100_000);

    /// <summary>Copies persistent data with explicit limits on copied value bytes and key count.</summary>
    /// <remarks>The default overload caps values at 64 MiB and 100,000 keys. Quiesce external writers.</remarks>
    public WorldDataSnapshot Snapshot(BlockPos min, BlockPos max, long maxBytes, int maxKeys)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxBytes);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxKeys);
        BlockPos[] positions = AccessorContract.Positions(min, max);
        return _host.RunOnGameThread(() =>
        {
            var result = new Dictionary<(WorldDataKind, int, int, int, string), byte[]>();
            var visited = new HashSet<(WorldDataKind, int, int, int)>();
            var world = _host.Api.WorldManager;
            int chunkSize = world.ChunkSize;
            int regionSize = world.RegionSize;
            long bytes = 0;
            void Add(WorldDataKind kind, int x, int y, int z, WorldDataLayer layer)
            {
                if (!visited.Add((kind, x, y, z))) return;
                var storage = layer.Storage();
                foreach ((string key, byte[]? value) in storage.Data)
                {
                    // Native stores can contain a null entry; it has the same meaning as a missing key.
                    if (value == null) continue;
                    long size = value.LongLength + (long)key.Length * sizeof(char);
                    if (result.Count >= maxKeys || size > maxBytes - bytes)
                        throw new InvalidOperationException("World data snapshot exceeded its configured byte or key limit.");
                    bytes += size;
                    result.Add((kind, x, y, z, key), value.ToArray());
                }
            }
            foreach (BlockPos pos in positions)
            {
                Add(WorldDataKind.Chunk, pos.X / chunkSize, ChunkLayerY(pos, chunkSize), pos.Z / chunkSize, Chunk(pos));
                Add(WorldDataKind.MapChunk, pos.X / chunkSize, 0, pos.Z / chunkSize, MapChunk(pos));
                Add(WorldDataKind.Region, pos.X / regionSize, 0, pos.Z / regionSize, Region(pos));
            }
            Add(WorldDataKind.Save, 0, 0, 0, Save);
            return new WorldDataSnapshot(result);
        });
    }

    internal static int ChunkLayerY(BlockPos pos, int chunkSize)
    {
        int quotient = Math.DivRem(pos.InternalY, chunkSize, out int remainder);
        return remainder < 0 ? quotient - 1 : quotient;
    }

    /// <summary>Compares byte contents rather than reference identity, with stable layer and key ordering.</summary>
    public static WorldDataDiff Diff(WorldDataSnapshot before, WorldDataSnapshot after)
    {
        ArgumentNullException.ThrowIfNull(before);
        ArgumentNullException.ThrowIfNull(after);
        var order = before.Entries.Keys.Concat(after.Entries.Keys).Distinct().OrderBy(k => k.Kind)
            .ThenBy(k => k.X).ThenBy(k => k.Y).ThenBy(k => k.Z).ThenBy(k => k.Key, StringComparer.Ordinal);
        List<WorldDataKey> added = [], removed = [], changed = [];
        foreach (var id in order)
        {
            var key = new WorldDataKey(id.Kind, id.X, id.Y, id.Z, id.Key);
            bool had = before.Entries.TryGetValue(id, out byte[]? old);
            bool has = after.Entries.TryGetValue(id, out byte[]? current);
            if (!had) added.Add(key);
            else if (!has) removed.Add(key);
            else if (!old!.AsSpan().SequenceEqual(current)) changed.Add(key);
        }
        return new WorldDataDiff(added.AsReadOnly(), removed.AsReadOnly(), changed.AsReadOnly());
    }
}
