using System.Runtime.CompilerServices;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Zaldaryon.Pharos.MSTest.Execution;
using Zaldaryon.Pharos.XUnit;

namespace Zaldaryon.Pharos.MSTest;

/// <summary>
/// The base of the Pharos scenario attributes for MSTest. Each is an MSTest <c>[TestMethod]</c>
/// whose method runs through the Pharos scenario engine: gates, attempts, the watchdog, failure
/// artifacts and isolation reports, as under xUnit. A <c>[DataRow]</c>, <c>[DynamicData]</c> or
/// Pharos matrix attribute next to it gives the rows.
/// </summary>
/// <remarks>
/// The engine builds a fresh instance of the test class for every attempt, and MSTest's own
/// instance never runs a scenario: an instance <c>[TestInitialize]</c> or <c>[TestCleanup]</c>
/// method, or a <c>TestContext</c> property, would not see the instance that runs, and the
/// scenario fails with a message naming it. Scenarios do not run in parallel, because the game
/// keeps process-wide static state: a scenario in an assembly marked <c>[Parallelize]</c> fails
/// unless its class or method is marked <c>[DoNotParallelize]</c>. MSTest reads categories from
/// category attributes only, so add <see cref="LiveAttribute"/> to filter scenarios with
/// <c>TestCategory=Live</c>; <c>pharos run</c> finds them without it.
/// </remarks>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = false, Inherited = true)]
public abstract class ScenarioTestAttribute : TestMethodAttribute
{
    private protected ScenarioTestAttribute(string callerFilePath, int callerLineNumber)
        : base(callerFilePath, callerLineNumber)
    {
    }

    /// <inheritdoc />
    public override async Task<TestResult[]> ExecuteAsync(ITestMethod testMethod) =>
        [await ScenarioRun.ExecuteAsync(testMethod).ConfigureAwait(false)];
}

/// <summary>
/// Marks a test method as a server scenario. The test class should inherit from
/// <see cref="ServerScenarioBase"/>.
/// </summary>
/// <param name="callerFilePath">The source file, which MSTest fills in.</param>
/// <param name="callerLineNumber">The source line, which MSTest fills in.</param>
public sealed partial class ServerScenarioAttribute([CallerFilePath] string callerFilePath = "", [CallerLineNumber] int callerLineNumber = -1)
    : ScenarioTestAttribute(callerFilePath, callerLineNumber);

/// <summary>
/// Marks a test method as a client scenario. The test class should inherit from
/// <see cref="ClientScenarioBase"/>.
/// </summary>
/// <param name="callerFilePath">The source file, which MSTest fills in.</param>
/// <param name="callerLineNumber">The source line, which MSTest fills in.</param>
public sealed partial class ClientScenarioAttribute([CallerFilePath] string callerFilePath = "", [CallerLineNumber] int callerLineNumber = -1)
    : ScenarioTestAttribute(callerFilePath, callerLineNumber);

/// <summary>
/// Marks a test method as a client and server scenario. The test class should inherit from
/// <see cref="ClientServerScenarioBase"/>.
/// </summary>
/// <param name="callerFilePath">The source file, which MSTest fills in.</param>
/// <param name="callerLineNumber">The source line, which MSTest fills in.</param>
public sealed partial class ClientServerScenarioAttribute([CallerFilePath] string callerFilePath = "", [CallerLineNumber] int callerLineNumber = -1)
    : ScenarioTestAttribute(callerFilePath, callerLineNumber);

/// <summary>
/// Gives a test the <c>Live</c> category, as the xUnit and NUnit scenario attributes do, so that
/// <c>dotnet test --filter TestCategory=Live</c> selects it.
/// </summary>
[AttributeUsage(AttributeTargets.Method | AttributeTargets.Class, AllowMultiple = false, Inherited = true)]
public sealed class LiveAttribute : TestCategoryBaseAttribute
{
    /// <inheritdoc />
    public override IList<string> TestCategories { get; } = [PharosTraits.Live];
}
