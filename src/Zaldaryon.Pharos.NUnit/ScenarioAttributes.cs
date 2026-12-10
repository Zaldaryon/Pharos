using global::NUnit.Framework;
using global::NUnit.Framework.Interfaces;
using global::NUnit.Framework.Internal;
using global::NUnit.Framework.Internal.Commands;
using Zaldaryon.Pharos.NUnit.Execution;
using Zaldaryon.Pharos.XUnit;
using NUnitTest = global::NUnit.Framework.Internal.Test;

namespace Zaldaryon.Pharos.NUnit;

/// <summary>
/// The base of the Pharos scenario attributes for NUnit. Each is an NUnit <c>[Test]</c> whose
/// method runs through the Pharos scenario engine: gates, attempts, the watchdog, failure
/// artifacts and isolation reports, as under xUnit. A <c>[TestCase]</c>, <c>[TestCaseSource]</c>
/// or Pharos matrix attribute next to it gives the rows.
/// </summary>
/// <remarks>
/// The engine builds a fresh instance of the test class for every attempt, so the instance NUnit
/// builds for the fixture never runs a scenario: an instance <c>[SetUp]</c>, <c>[TearDown]</c>,
/// <c>[OneTimeSetUp]</c> or <c>[OneTimeTearDown]</c> method would not see it, and the scenario
/// fails with a message naming the method. Scenarios do not run in parallel: the game keeps
/// process-wide static state.
/// </remarks>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = false, Inherited = true)]
public abstract class ScenarioTestAttribute : TestAttribute, IWrapTestMethod, IApplyToTest
{
    private protected ScenarioTestAttribute()
    {
    }

    /// <inheritdoc />
    public TestCommand Wrap(TestCommand command) => new ScenarioCommand(command);

    /// <summary>Adds <c>Category=Live</c>, which <c>pharos run</c> groups by, and keeps the test out of parallel runs.</summary>
    void IApplyToTest.ApplyToTest(NUnitTest test)
    {
        ApplyToTest(test);
        if (!test.Properties[PropertyNames.Category].Contains(PharosTraits.Live))
        {
            test.Properties.Add(PropertyNames.Category, PharosTraits.Live);
        }

        test.Properties.Set(PropertyNames.ParallelScope, ParallelScope.None);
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
