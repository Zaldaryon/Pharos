using System.Globalization;

namespace Zaldaryon.Pharos.XUnit;

/// <summary>
/// Specifies how scenario state isolation is handled between test runs.
/// </summary>
public enum Isolation
{
    /// <summary>
    /// State is rolled back to a snapshot between tests.
    /// This is the fastest isolation mode, reusing the instance.
    /// </summary>
    Rollback = 0,

    /// <summary>
    /// The instance is fully restarted between tests.
    /// This provides complete isolation but is the slowest option.
    /// </summary>
    Restart = 1,

    /// <summary>
    /// The instance is reused without rollback between tests in the same class.
    /// Tests may observe side effects from previous tests.
    /// </summary>
    Recycle = 2,

    /// <summary>Alias for <see cref="Recycle"/> (client scenario legacy naming).</summary>
    SharedClient = Recycle,

    /// <summary>Alias for <see cref="Rollback"/> (client scenario legacy naming).</summary>
    RollbackState = Rollback,

    /// <summary>Alias for <see cref="Restart"/> (client scenario legacy naming).</summary>
    FreshClient = Restart
}

internal static class IsolationConversions
{
    public static IsolationMode ToIsolationMode(this Isolation isolation) => isolation switch
    {
        Isolation.Rollback => IsolationMode.RollbackState,
        Isolation.Restart => IsolationMode.FreshClient,
        Isolation.Recycle => IsolationMode.SharedClient,
        _ => IsolationMode.SharedClient
    };

    public static Isolation ToIsolation(this IsolationMode mode) => mode switch
    {
        IsolationMode.RollbackState => Isolation.Rollback,
        IsolationMode.FreshClient => Isolation.Restart,
        IsolationMode.SharedClient => Isolation.Recycle,
        _ => Isolation.Recycle
    };
}

/// <summary>
/// The event-bus events Pharos fires on the server and on the client around a rollback, so a mod
/// can save and reload state of its own. Listen with <c>api.Event.RegisterEventBusListener</c>.
/// </summary>
/// <remarks>
/// The data is a <c>TreeAttribute</c> with <c>test</c>, the test whose world was captured or rolled
/// back, and, for <see cref="Restored"/>, <c>chunks</c>, how many chunks were restored. Each side's
/// event fires on that side's game thread. Do not step the game from a handler.
/// </remarks>
public static class RollbackEvents
{
    /// <summary>Fired once on each side when the world is captured, right after the hosts boot.</summary>
    public const string Captured = "pharos:rollback:captured";

    /// <summary>
    /// Fired on each side, the server first, after a rollback has put the world back and the client
    /// has it again, before the next test of the class starts.
    /// </summary>
    public const string Restored = "pharos:rollback:restored";
}

/// <summary>How a test's hosts were made ready for it.</summary>
public enum IsolationKind
{
    /// <summary>The class's first test booted them.</summary>
    FirstBoot,

    /// <summary>They were booted for this test, after an earlier test of the class.</summary>
    Restarted,

    /// <summary>The previous test's hosts were kept and its world rolled back.</summary>
    RolledBack,

    /// <summary>The previous test's server was kept as it was, under <see cref="WorldIsolation.Recycle"/>.</summary>
    Recycled,
}

/// <summary>How a test's hosts were made ready for it, and what it cost.</summary>
/// <param name="Kind">How they were made ready.</param>
/// <param name="Reason">
/// Why they were booted again instead of rolled back, when a rollback was expected: the previous
/// test disconnected the client, its rollback failed, another class took the pooled hosts. Null
/// otherwise.
/// </param>
/// <param name="ChunksRestored">How many chunks the rollback restored.</param>
/// <param name="ListenersRemoved">How many listeners and callbacks the previous test left that the rollback removed.</param>
/// <param name="Duration">How long the boot or the rollback took.</param>
public sealed record IsolationReport(IsolationKind Kind, string? Reason, int ChunksRestored, int ListenersRemoved, TimeSpan Duration)
{
    /// <summary>The named state surfaces that took part in this rollback and their verification result.</summary>
    public IReadOnlyList<Server.RollbackParticipantResult> Participants { get; init; } = [];

    /// <summary>How many seeded data files and mod configs the rollback put back. See <see cref="DataFilesAttribute"/>.</summary>
    public int DataFilesRestored { get; init; }

    /// <summary>
    /// How many connected players the rollback put back: their entity state (health, satiety, body
    /// temperature, stats), spawn point, role, privileges, mod data, game mode, inventories and
    /// position.
    /// </summary>
    public int PlayersRestored { get; init; }

    /// <summary>How many save-game mod data keys (<c>SaveGame.StoreData</c>) the rollback added back, changed back or removed.</summary>
    public int ModDataKeysRestored { get; init; }

    /// <summary>How many loaded map regions had their mod data put back by the rollback.</summary>
    public int MapRegionsRestored { get; init; }

    /// <inheritdoc />
    public override string ToString()
    {
        string ms = Duration.TotalMilliseconds.ToString("0", CultureInfo.InvariantCulture) + " ms";
        return Kind switch
        {
            IsolationKind.RolledBack => $"rolled back ({ChunksRestored} chunks, {Count(PlayersRestored, "player")}{Count(ModDataKeysRestored, "mod data key")}{Count(MapRegionsRestored, "map region")}{ListenersRemoved} listeners removed, {(DataFilesRestored > 0 ? $"{DataFilesRestored} data file{(DataFilesRestored == 1 ? "" : "s")} restored, " : "")}{Participants.Count} participants, {ms})",
            IsolationKind.Recycled => "recycled",
            IsolationKind.FirstBoot => $"booted ({ms})",
            _ => Reason != null ? $"booted again: {Reason} ({ms})" : $"booted again ({ms})",
        };
    }

    private static string Count(int count, string what) => count > 0 ? $"{count} {what}{(count == 1 ? "" : "s")}, " : "";
}

/// <summary>A test whose world could not be rolled back, in a class with <see cref="ServerWorldAttribute.StrictIsolation"/>.</summary>
public sealed class IsolationException(string message) : Exception(message);
