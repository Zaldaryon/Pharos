using System.Reflection;
using TUnit.Core;
using Zaldaryon.Pharos.Scenarios;

namespace Zaldaryon.Pharos.TUnit;

/// <summary>
/// The base of the Pharos matrix attributes for TUnit: each gives one row per value, as
/// <c>[Arguments]</c> does. A row the matrix skips is reported as skipped, with its reason, when
/// it runs.
/// </summary>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = true)]
public abstract class ScenarioDataAttribute : UntypedDataSourceGeneratorAttribute
{
    private protected ScenarioDataAttribute()
    {
    }

    internal virtual bool CanSkip => false;

    internal abstract IReadOnlyList<ScenarioMatrixRow> Rows(MethodInfo method);

    /// <inheritdoc />
    protected override IEnumerable<Func<object?[]?>> GenerateDataSources(DataGeneratorMetadata dataGeneratorMetadata)
    {
        MethodMetadata test = dataGeneratorMetadata.TestInformation
            ?? throw new InvalidOperationException("A Pharos matrix attribute goes on a test method.");
        MethodInfo method = test.Type.GetMethod(test.Name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
                test.Parameters.Select(parameter => parameter.Type).ToArray())
            ?? throw new InvalidOperationException($"{test.Type.Name}.{test.Name} was not found.");
        foreach (ScenarioMatrixRow row in Rows(method))
        {
            object?[] arguments = row.Arguments;
            yield return () => arguments;
        }
    }
}
