// Compiled into Zaldaryon.Pharos.MSTest and Zaldaryon.Pharos.TUnit, whose data sources cannot mark
// one row as skipped: the adapter finds the row's reason when it runs the row.
using System.Reflection;
using Zaldaryon.Pharos.Scenarios;

#if PHAROS_MSTEST
namespace Zaldaryon.Pharos.MSTest.Execution;
#elif PHAROS_TUNIT
namespace Zaldaryon.Pharos.TUnit.Execution;
#endif

internal static class ScenarioRowSkips
{
    /// <summary>Why the row of <paramref name="method"/> with <paramref name="arguments"/> is skipped, or null.</summary>
    public static string? Reason(MethodInfo method, object?[]? arguments)
    {
        if (arguments is not { Length: > 0 }) return null;
        foreach (ScenarioDataAttribute data in method.GetCustomAttributes<ScenarioDataAttribute>(inherit: true))
        {
            if (!data.CanSkip) continue;
            foreach (ScenarioMatrixRow row in data.Rows(method))
            {
                if (row.Skip != null && Same(row.Arguments, arguments)) return row.Skip;
            }
        }

        return null;
    }

    // A framework may build the rows again before it runs one, so the values are new objects: a
    // settings profile compares by its name, the way the test is named.
    private static bool Same(object?[] row, object?[] arguments) =>
        row.Length == arguments.Length &&
        row.Zip(arguments).All(pair => Equals(pair.First, pair.Second) || string.Equals(pair.First?.ToString(), pair.Second?.ToString(), StringComparison.Ordinal));
}
