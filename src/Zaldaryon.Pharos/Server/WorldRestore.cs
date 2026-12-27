namespace Zaldaryon.Pharos.Server;

/// <summary>What a named state surface did during a rollback and how its state compared.</summary>
/// <param name="Name">Stable name of the state surface.</param>
/// <param name="Status">Whether it was restored, skipped, or still differed after restoration.</param>
/// <param name="BeforeHash">The state hash captured after boot, when available.</param>
/// <param name="AfterHash">The state hash measured after restoration, when available.</param>
/// <param name="Detail">Why a surface was skipped or failed, without exposing its state.</param>
public sealed record RollbackParticipantResult(string Name, string Status, string? BeforeHash, string? AfterHash, string? Detail = null);

/// <summary>
/// Which keys a <see cref="WorldSnapshot"/> restore puts back. A key the filter refuses keeps its
/// live value, whether or not the snapshot had it.
/// </summary>
/// <param name="ModData">
/// Whether to put back the mod data stored under a key: in the save game
/// (<c>SaveGame.StoreData</c>), a map chunk, a map region, or in a connected player's data
/// (<c>IServerPlayer.SetModdata</c>). Null puts back every key.
/// </param>
/// <param name="PlayerAttribute">
/// Whether to put back a top-level key of a connected player's entity <c>WatchedAttributes</c> or
/// <c>Attributes</c>, such as <c>health</c> or <c>hunger</c>. Null puts back every key.
/// </param>
/// <remarks>The filters run on the server's game thread, during the restore.</remarks>
public sealed record WorldRestoreFilter(Func<string, bool>? ModData = null, Func<string, bool>? PlayerAttribute = null)
{
    /// <summary>Whether to hash the complete captured snapshot projection after restore.</summary>
    public bool VerifyStateHash { get; init; }

    /// <summary>A filter that puts back every key.</summary>
    public static WorldRestoreFilter All { get; } = new();

    internal bool RestoresModData(string key) => ModData?.Invoke(key) ?? true;

    internal bool RestoresPlayerAttribute(string key) => PlayerAttribute?.Invoke(key) ?? true;
}

/// <summary>What a <see cref="WorldSnapshot"/> restore put back.</summary>
/// <param name="ChunksRestored">How many loaded chunks had changed and were restored.</param>
/// <param name="PlayersRestored">
/// How many connected players, connected when the snapshot was taken too, had their entity state,
/// player data and inventories put back, whether or not any of it had changed.
/// </param>
/// <param name="ModDataKeysRestored">How many save-game mod data keys were added back, changed back or removed.</param>
/// <param name="MapRegionsRestored">How many loaded map regions had their mod data put back.</param>
public sealed record WorldRestoreResult(int ChunksRestored, int PlayersRestored, int ModDataKeysRestored, int MapRegionsRestored)
{
    /// <summary>The named runtime state surfaces checked while restoring in-memory game systems.</summary>
    public IReadOnlyList<RollbackParticipantResult> Participants { get; init; } = [];

    /// <summary>The names of participants whose state still differed from the captured baseline.</summary>
    public IReadOnlyList<string> Mismatches => Participants.Where(participant => participant.Status is "mismatch" or "failed").Select(participant => participant.Name).ToArray();
}
