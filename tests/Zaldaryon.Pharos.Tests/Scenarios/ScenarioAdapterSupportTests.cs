using Xunit;
using Zaldaryon.Pharos.Scenarios;

namespace Zaldaryon.Pharos.Tests.Scenarios;

/// <summary>
/// The NUnit, MSTest and TUnit adapters fail a scenario whose class has a per-test hook or an
/// injected property: those reach the framework's instance, never the one the engine runs.
/// </summary>
public sealed class ScenarioAdapterSupportTests
{
    private const string Hook = "Zaldaryon.Pharos.Tests.Scenarios.ScenarioAdapterSupportTests+SetUpAttribute";
    private const string Injected = "System.IO.TextWriter";

    [AttributeUsage(AttributeTargets.Method)]
    private sealed class SetUpAttribute : Attribute;

    private class WithInstanceHook
    {
        [SetUp]
        public void Prepare()
        {
        }
    }

    private sealed class InheritsTheHook : WithInstanceHook;

    private sealed class WithStaticHook
    {
        [SetUp]
        public static void PrepareOnce()
        {
        }
    }

    private sealed class WithInjectedProperty
    {
        public TextWriter? Output { get; set; }
    }

    private sealed class Plain
    {
        public void Body()
        {
        }
    }

    [Fact]
    public void Conflict_NamesAnInstanceHook_AndWhereToMoveIt()
    {
        string? conflict = ScenarioAdapterSupport.Conflict(typeof(WithInstanceHook), "NUnit", [Hook], []);

        Assert.NotNull(conflict);
        Assert.Contains("WithInstanceHook.Prepare has [SetUp]", conflict, StringComparison.Ordinal);
        Assert.Contains("NUnit runs on its own instance", conflict, StringComparison.Ordinal);
        Assert.Contains("InitializeAsync or DisposeAsync", conflict, StringComparison.Ordinal);
    }

    [Fact]
    public void Conflict_FindsAHookInABaseClass()
    {
        Assert.Contains("WithInstanceHook.Prepare", ScenarioAdapterSupport.Conflict(typeof(InheritsTheHook), "TUnit", [Hook], []), StringComparison.Ordinal);
    }

    [Fact]
    public void Conflict_AllowsAStaticHook_WhoseStateIsShared()
    {
        Assert.Null(ScenarioAdapterSupport.Conflict(typeof(WithStaticHook), "NUnit", [Hook], []));
    }

    [Fact]
    public void Conflict_NamesAnInjectedProperty()
    {
        string? conflict = ScenarioAdapterSupport.Conflict(typeof(WithInjectedProperty), "MSTest", [], [Injected]);

        Assert.NotNull(conflict);
        Assert.Contains("WithInjectedProperty.Output is a TextWriter that MSTest sets", conflict, StringComparison.Ordinal);
    }

    [Fact]
    public void Conflict_IsNullForAPlainClass()
    {
        Assert.Null(ScenarioAdapterSupport.Conflict(typeof(Plain), "MSTest", [Hook], [Injected]));
    }
}
