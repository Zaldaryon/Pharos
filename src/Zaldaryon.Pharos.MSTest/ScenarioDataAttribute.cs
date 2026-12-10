using System.Reflection;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Zaldaryon.Pharos.MSTest.Execution;
using Zaldaryon.Pharos.Scenarios;

namespace Zaldaryon.Pharos.MSTest;

/// <summary>
/// The base of the Pharos matrix attributes for MSTest: each gives one data row per value, as
/// <c>[DataRow]</c> does. A row the matrix skips is reported as ignored, with its reason, when it
/// runs.
/// </summary>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = true)]
public abstract class ScenarioDataAttribute : Attribute, ITestDataSource
{
    private protected ScenarioDataAttribute()
    {
    }

    internal virtual bool CanSkip => false;

    internal abstract IReadOnlyList<ScenarioMatrixRow> Rows(MethodInfo method);

    /// <inheritdoc />
    public IEnumerable<object?[]> GetData(MethodInfo methodInfo) => Rows(methodInfo).Select(row => row.Arguments);

    /// <inheritdoc />
    public string? GetDisplayName(MethodInfo methodInfo, object?[]? data) => MSTestNames.DisplayName(methodInfo.Name, data);
}
