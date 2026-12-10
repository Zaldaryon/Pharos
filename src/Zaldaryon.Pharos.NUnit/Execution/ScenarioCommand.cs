using System.Reflection;
using global::NUnit.Framework.Interfaces;
using global::NUnit.Framework.Internal;
using global::NUnit.Framework.Internal.Commands;
using Zaldaryon.Pharos.Scenarios;
using NUnitTest = global::NUnit.Framework.Internal.Test;

namespace Zaldaryon.Pharos.NUnit.Execution;

/// <summary>
/// Runs a scenario test case through <see cref="ScenarioEngine"/> in place of NUnit's own call of
/// the method, and turns the engine's result into the NUnit result.
/// </summary>
internal sealed class ScenarioCommand(TestCommand inner) : DelegatingTestCommand(inner)
{
    private static readonly string[] s_hooks =
    [
        "NUnit.Framework.SetUpAttribute",
        "NUnit.Framework.TearDownAttribute",
        "NUnit.Framework.OneTimeSetUpAttribute",
        "NUnit.Framework.OneTimeTearDownAttribute",
    ];

    public override TestResult Execute(TestExecutionContext context)
    {
        NUnitTest test = context.CurrentTest;
        TestResult result = context.CurrentResult;
        MethodInfo method = test.Method?.MethodInfo
            ?? throw new InvalidOperationException($"{test.FullName} has no method to run.");
        Type testClass = test.TypeInfo?.Type ?? method.ReflectedType ?? method.DeclaringType!;

        if (ScenarioAdapterSupport.Conflict(testClass, "NUnit", s_hooks, []) is { } conflict)
        {
            result.SetResult(ResultState.Failure, conflict);
            return result;
        }

        List<(string Name, string Path)> artifacts = [];
        ScenarioExecutionRequest request = new()
        {
            DisplayName = test.Name,
            FullyQualifiedName = test.FullName,
            TestClass = testClass,
            Method = method,
            Arguments = test.Arguments,
            ConstructorArguments = (test.Parent as TestFixture)?.Arguments,
            OnArtifact = (name, path) => artifacts.Add((name, path)),
            CancellationToken = context.CancellationToken,
        };

        // The engine pumps the body on this thread, as NUnit would have called it.
        ScenarioExecutionResult outcome = ScenarioEngine.ExecuteAsync(request).AsTask().GetAwaiter().GetResult();
        if (outcome.Output.Length > 0) result.OutWriter.Write(outcome.Output);
        foreach ((string name, string path) in artifacts)
        {
            if (File.Exists(path)) global::NUnit.Framework.TestContext.AddTestAttachment(path, name);
        }

        switch (outcome.Outcome)
        {
            case ScenarioOutcome.Passed:
                result.SetResult(ResultState.Success);
                break;
            case ScenarioOutcome.Skipped:
                result.SetResult(ResultState.Ignored, outcome.SkipReason ?? "Skipped");
                break;
            default:
                Exception failure = outcome.Exception ?? new InvalidOperationException("The scenario failed without an exception.");
                result.SetResult(ResultState.Failure, ScenarioAdapterSupport.FailureMessage(failure), failure.ToString());
                break;
        }

        return result;
    }
}
