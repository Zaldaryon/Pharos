using TUnit.Core;
using TUnit.Core.Interfaces;
using Zaldaryon.Pharos.TUnit.Execution;
using Zaldaryon.Pharos.XUnit;

namespace Zaldaryon.Pharos.TUnit;

/// <summary>
/// The base of the Pharos scenario attributes for TUnit. Put one next to <c>[Test]</c>: the test
/// then runs through the Pharos scenario engine (gates, attempts, the watchdog, failure artifacts
/// and isolation reports, as under xUnit) in place of TUnit's own call of the method. An
/// <c>[Arguments]</c>, <c>[MethodDataSource]</c> or Pharos matrix attribute gives the rows.
/// </summary>
/// <remarks>
/// The engine builds a fresh instance of the test class for every attempt, and the instance TUnit
/// builds never runs a scenario: an instance <c>[Before(Test)]</c> or <c>[After(Test)]</c> method
/// would not see the instance that runs, and the scenario fails with a message naming it. The
/// scenarios share the <c>pharos</c> <c>[NotInParallel]</c> key, because the game keeps
/// process-wide static state, and get the <c>Live</c> category. A class inherits the scenarios of
/// a base class, such as <see cref="ModSmokeTest"/>, only when marked <c>[InheritsTests]</c>.
/// </remarks>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = false, Inherited = true)]
public abstract class ScenarioTestAttribute : Attribute, ITestRegisteredEventReceiver, ITestDiscoveryEventReceiver
{
    private protected ScenarioTestAttribute()
    {
    }

    /// <inheritdoc />
    public int Order => 0;

    /// <summary>Runs the test through the scenario engine.</summary>
    /// <param name="context">The test TUnit registered.</param>
    public ValueTask OnTestRegistered(TestRegisteredContext context)
    {
        context.SetTestExecutor(ScenarioExecutor.Instance);
        return default;
    }

    /// <summary>Gives the test the <c>Live</c> category and keeps it out of parallel runs.</summary>
    /// <param name="context">The test TUnit discovered.</param>
    public ValueTask OnTestDiscovered(DiscoveredTestContext context)
    {
        context.AddParallelConstraint(new NotInParallelConstraint([ScenarioExecutor.NotInParallelKey]));
        context.AddCategory(PharosTraits.Live);
        return default;
    }
}

/// <summary>
/// Marks a test method as a server scenario. The test class should inherit from
/// <see cref="ServerScenarioBase"/>.
/// </summary>
public sealed partial class ServerScenarioAttribute : ScenarioTestAttribute;

/// <summary>
/// Marks a test method as a client scenario. The test class should inherit from
/// <see cref="ClientScenarioBase"/>.
/// </summary>
public sealed partial class ClientScenarioAttribute : ScenarioTestAttribute;

/// <summary>
/// Marks a test method as a client and server scenario. The test class should inherit from
/// <see cref="ClientServerScenarioBase"/>.
/// </summary>
public sealed partial class ClientServerScenarioAttribute : ScenarioTestAttribute;
