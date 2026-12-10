using System.Reflection;
using global::NUnit.Framework;
using global::NUnit.Framework.Interfaces;
using global::NUnit.Framework.Internal;
using global::NUnit.Framework.Internal.Builders;
using Zaldaryon.Pharos.Scenarios;
using NUnitTest = global::NUnit.Framework.Internal.Test;

namespace Zaldaryon.Pharos.NUnit;

/// <summary>
/// The base of the Pharos matrix attributes for NUnit: each builds one NUnit test case per row,
/// as <c>[TestCaseSource]</c> does, and a row the matrix skips is ignored with its reason.
/// </summary>
public abstract class ScenarioDataAttribute : NUnitAttribute, ITestBuilder, IImplyFixture
{
    private protected ScenarioDataAttribute()
    {
    }

    internal virtual bool CanSkip => false;

    internal abstract IReadOnlyList<ScenarioMatrixRow> Rows(MethodInfo method);

    /// <inheritdoc />
    public IEnumerable<TestMethod> BuildFrom(IMethodInfo method, NUnitTest? suite)
    {
        NUnitTestCaseBuilder builder = new();
        IReadOnlyList<ScenarioMatrixRow> rows;
        try
        {
            rows = Rows(method.MethodInfo);
        }
        catch (Exception ex)
        {
            // An invalid matrix is a test that cannot run, with the reason, as NUnit reports a bad source.
            return [builder.BuildTestMethod(method, suite, new TestCaseParameters(ex))];
        }

        List<TestMethod> tests = [];
        foreach (ScenarioMatrixRow row in rows)
        {
            TestCaseParameters parameters = new(row.Arguments);
            if (row.Skip != null)
            {
                parameters.RunState = RunState.Ignored;
                parameters.Properties.Set(PropertyNames.SkipReason, row.Skip);
            }

            tests.Add(builder.BuildTestMethod(method, suite, parameters));
        }

        return tests;
    }
}
