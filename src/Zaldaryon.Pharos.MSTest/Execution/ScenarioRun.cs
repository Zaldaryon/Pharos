using System.Diagnostics;
using System.Reflection;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Zaldaryon.Pharos.Scenarios;

namespace Zaldaryon.Pharos.MSTest.Execution;

/// <summary>
/// Runs a scenario test method, or one of its rows, through <see cref="ScenarioEngine"/> in place
/// of MSTest's own call, and turns the engine's result into the MSTest result.
/// </summary>
internal static class ScenarioRun
{
    private static readonly string[] s_hooks =
    [
        "Microsoft.VisualStudio.TestTools.UnitTesting.TestInitializeAttribute",
        "Microsoft.VisualStudio.TestTools.UnitTesting.TestCleanupAttribute",
    ];

    private static readonly string[] s_injected = ["Microsoft.VisualStudio.TestTools.UnitTesting.TestContext"];

    public static async Task<TestResult> ExecuteAsync(ITestMethod testMethod)
    {
        Stopwatch watch = Stopwatch.StartNew();
        MethodInfo method = testMethod.MethodInfo;
        Type testClass = method.ReflectedType ?? method.DeclaringType!;
        object?[]? arguments = testMethod.Arguments;
        string displayName = MSTestNames.DisplayName(testMethod.TestMethodName, arguments);
        TestResult result = new() { DisplayName = arguments is { Length: > 0 } ? displayName : null };

        string? problem = ScenarioAdapterSupport.Conflict(testClass, "MSTest", s_hooks, s_injected) ?? Parallel(method, testClass);
        if (problem != null)
        {
            result.Outcome = UnitTestOutcome.Failed;
            result.TestFailureException = new InvalidOperationException(problem);
            return result;
        }

        if (ScenarioRowSkips.Reason(method, arguments) is { } skip)
        {
            return Ignored(result, skip);
        }

        List<string> artifacts = [];
        ScenarioExecutionRequest request = new()
        {
            DisplayName = displayName,
            FullyQualifiedName = testMethod.TestClassName + "." + testMethod.TestMethodName,
            TestClass = testClass,
            Method = method,
            Arguments = arguments,
            OnArtifact = (_, path) => artifacts.Add(path),
        };

        ScenarioExecutionResult outcome = await ScenarioEngine.ExecuteAsync(request).ConfigureAwait(false);
        result.LogOutput = outcome.Output;
        result.ResultFiles = artifacts.Where(File.Exists).Distinct(StringComparer.Ordinal).ToList();
        result.Duration = watch.Elapsed;
        switch (outcome.Outcome)
        {
            case ScenarioOutcome.Passed:
                result.Outcome = UnitTestOutcome.Passed;
                break;
            case ScenarioOutcome.Skipped:
                Ignored(result, outcome.SkipReason ?? "Skipped");
                break;
            default:
                result.Outcome = UnitTestOutcome.Failed;
                result.TestFailureException = outcome.Exception ?? new InvalidOperationException("The scenario failed without an exception.");
                break;
        }

        return result;
    }

    // MSTest reports an ignored test's reason from its exception: the reason cannot be set itself.
    private static TestResult Ignored(TestResult result, string reason)
    {
        result.Outcome = UnitTestOutcome.Ignored;
        result.TestFailureException = new AssertInconclusiveException(reason);
        return result;
    }

    // The game keeps process-wide static state, so two scenarios cannot share the process at once.
    private static string? Parallel(MethodInfo method, Type testClass)
    {
        const string DoNotParallelize = "Microsoft.VisualStudio.TestTools.UnitTesting.DoNotParallelizeAttribute";
        bool parallel = testClass.Assembly.GetCustomAttributes()
            .Any(attribute => attribute.GetType().FullName == "Microsoft.VisualStudio.TestTools.UnitTesting.ParallelizeAttribute");
        if (!parallel) return null;
        if (method.GetCustomAttributes(inherit: true).Concat(testClass.GetCustomAttributes(inherit: true))
            .Any(attribute => attribute.GetType().FullName == DoNotParallelize)) return null;
        return $"{testClass.Name}.{method.Name} is a Pharos scenario in an assembly marked [Parallelize], and scenarios cannot run " +
            "in parallel: the game keeps process-wide state. Mark the class or the method [DoNotParallelize].";
    }
}
