using System.Reflection;
using System.Runtime.ExceptionServices;
using TUnit.Core;
using TUnit.Core.Exceptions;
using TUnit.Core.Interfaces;
using Zaldaryon.Pharos.Scenarios;

namespace Zaldaryon.Pharos.TUnit.Execution;

/// <summary>
/// Runs a scenario test, or one of its rows, through <see cref="ScenarioEngine"/> in place of
/// TUnit's own call of the method, and reports the engine's result the way a TUnit test does:
/// returning passes, <see cref="SkipTestException"/> skips, and the failure is thrown.
/// </summary>
internal sealed class ScenarioExecutor : ITestExecutor
{
    public const string NotInParallelKey = "pharos";

    public static readonly ScenarioExecutor Instance = new();

    private static readonly string[] s_hooks = ["TUnit.Core.BeforeAttribute", "TUnit.Core.AfterAttribute"];

    public async ValueTask ExecuteTest(TestContext context, Func<ValueTask> action)
    {
        TestDetails details = context.Metadata.TestDetails;
        Type testClass = details.ClassType;
        MethodInfo method = testClass.GetMethod(details.MethodName, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
                details.MethodMetadata.Parameters.Select(parameter => parameter.Type).ToArray())
            ?? throw new InvalidOperationException($"{testClass.Name}.{details.MethodName} was not found.");

        if (ScenarioAdapterSupport.Conflict(testClass, "TUnit", s_hooks, []) is { } conflict)
        {
            throw new InvalidOperationException(conflict);
        }

        object?[] arguments = details.TestMethodArguments;
        if (ScenarioRowSkips.Reason(method, arguments) is { } skip)
        {
            throw new SkipTestException(skip);
        }

        ScenarioExecutionRequest request = new()
        {
            DisplayName = context.Metadata.DisplayName,
            FullyQualifiedName = testClass.FullName + "." + details.MethodName,
            TestClass = testClass,
            Method = method,
            Arguments = arguments,
            ConstructorArguments = details.TestClassArguments,
            OnArtifact = (name, path) =>
            {
                if (File.Exists(path)) context.Output.AttachArtifact(new Artifact { File = new FileInfo(path), DisplayName = name });
            },
            CancellationToken = context.Execution.CancellationToken,
        };

        ScenarioExecutionResult outcome = await ScenarioEngine.ExecuteAsync(request).ConfigureAwait(false);
        if (outcome.Output.Length > 0) context.Output.WriteLine(outcome.Output.TrimEnd());
        switch (outcome.Outcome)
        {
            case ScenarioOutcome.Passed:
                return;
            case ScenarioOutcome.Skipped:
                throw new SkipTestException(outcome.SkipReason ?? "Skipped");
            default:
                ExceptionDispatchInfo.Throw(outcome.Exception ?? new InvalidOperationException("The scenario failed without an exception."));
                return;
        }
    }
}
