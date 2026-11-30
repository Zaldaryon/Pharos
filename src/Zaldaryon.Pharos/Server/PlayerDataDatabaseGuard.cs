using System.Reflection;
using HarmonyLib;
using Vintagestory.Common.Database;

namespace Zaldaryon.Pharos.Server;

/// <summary>Serializes player-data database calls with the world database's active transactions.</summary>
/// <remarks>
/// The game's chunk database thread and player joins share one SQLite connection. Chunk transactions
/// use <c>transactionLock</c>, but the player-data methods do not.
/// Guarding both methods avoids issuing player-data commands inside another thread's transaction.
/// </remarks>
internal static class PlayerDataDatabaseGuard
{
    private const string HarmonyId = "zaldaryon.pharos.player-data-database-guard";
    private static readonly object s_lock = new();
    private static readonly Harmony s_harmony = new(HarmonyId);
    private static bool s_installed;

    /// <summary>Installs the guard before an embedded server starts its database threads.</summary>
    internal static void Install()
    {
        lock (s_lock)
        {
            if (s_installed) return;

            Patch(nameof(SQLiteDbConnectionv2.GetPlayerData));
            Patch(nameof(SQLiteDbConnectionv2.SetPlayerData));
            s_installed = true;
        }
    }

    private static void Patch(string name)
    {
        MethodInfo target = AccessTools.Method(typeof(SQLiteDbConnectionv2), name)
            ?? throw new MissingMethodException(typeof(SQLiteDbConnectionv2).FullName, name);
        s_harmony.Patch(target,
            prefix: new HarmonyMethod(typeof(PlayerDataDatabaseGuard), nameof(EnterTransactionLock)),
            finalizer: new HarmonyMethod(typeof(PlayerDataDatabaseGuard), nameof(ExitTransactionLock)));
    }

    private static void EnterTransactionLock(SQLiteDbConnectionv2 __instance, out object? __state)
    {
        object transactionLock = __instance.transactionLock;
        __state = transactionLock;
        Monitor.Enter(transactionLock);
    }

    private static Exception? ExitTransactionLock(Exception? __exception, object? __state)
    {
        if (__state is { } transactionLock) Monitor.Exit(transactionLock);
        return __exception;
    }
}
