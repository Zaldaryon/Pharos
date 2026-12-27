using Vintagestory.Server;

namespace Zaldaryon.Pharos.Server;

public sealed partial class EmbeddedServerHost
{
    private WorldData? _worldData;
    private BlockHistory? _history;
    internal SemaphoreSlim AccessorComparisonGate { get; } = new(1, 1);

    /// <summary>Reads, writes and snapshots persistent world data.</summary>
    public WorldData WorldData => LazyInitializer.EnsureInitialized(ref _worldData, () => new(this));

    /// <summary>Native undo and redo history, reset when the world is restored.</summary>
    public BlockHistory History => LazyInitializer.EnsureInitialized(ref _history, () => new(this));

    internal BlockAccessorWorldGen CreateWorldgenAccessor()
    {
        var chunkThread = s_chunkThread?.GetValue(Server) as ChunkServerThread
            ?? throw new InvalidOperationException("The server's world generation thread is unavailable.");
        return new BlockAccessorWorldGen(Server, Server.WorldMap, chunkThread);
    }
}
