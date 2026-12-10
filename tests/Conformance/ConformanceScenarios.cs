// The adapter conformance suite: these scenario bodies compile into one test project per framework,
// and scripts/check_adapter_conformance.py checks that pharos run reports the same outcomes,
// attempts, timeouts, skips, artifacts and isolation notes for each. Only the attributes differ.
#if CONFORMANCE_XUNIT
using Xunit;
#elif CONFORMANCE_NUNIT
using NUnit.Framework;
using Zaldaryon.Pharos.NUnit;
#elif CONFORMANCE_MSTEST
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Zaldaryon.Pharos.MSTest;
#elif CONFORMANCE_TUNIT
using Zaldaryon.Pharos.TUnit;
#endif
using Zaldaryon.Pharos.Assertions;
using Zaldaryon.Pharos.XUnit;

namespace Zaldaryon.Pharos.Conformance;

/// <summary>Outcomes, skips, attempts, rows and the isolation report, on one rolled-back server.</summary>
#if CONFORMANCE_MSTEST
[TestClass]
#endif
[ServerWorld(Isolation = Isolation.Rollback)]
public sealed class ServerProbes : ServerScenarioBase
{
    private static int s_attempts;

#if CONFORMANCE_TUNIT
    [Test]
#endif
    [ServerScenario]
    public void Passes()
    {
        if (Server.TickCount < 0) throw new InvalidOperationException("The server has not ticked.");
        Server.Ticks(5);
    }

#if CONFORMANCE_TUNIT
    [Test]
#endif
    [ServerScenario]
    public void PassesAgain() => Server.Ticks(5);

#if CONFORMANCE_TUNIT
    [Test]
#endif
    [ServerScenario]
    public void Fails() => throw new InvalidOperationException("conformance: the expected failure");

#if CONFORMANCE_TUNIT
    [Test]
#endif
    [ServerScenario]
    public void SkipsInTheBody() => PharosAssert.Skip("conformance: skipped in the body");

#if CONFORMANCE_TUNIT
    [Test]
#endif
    [ServerScenario]
    [RequireGameVersion(">=99.0", Reason = "conformance: skipped at the gate")]
    public void SkipsAtTheGate() => throw new InvalidOperationException("A gated scenario ran.");

#if CONFORMANCE_TUNIT
    [Test]
#endif
    [ServerScenario(Attempts = 2)]
    public void PassesOnTheSecondAttempt()
    {
        if (Interlocked.Increment(ref s_attempts) == 1) throw new InvalidOperationException("conformance: the first attempt fails");
    }

#if CONFORMANCE_XUNIT
    [ServerTheory]
    [InlineData("first")]
    [InlineData("second")]
#elif CONFORMANCE_NUNIT
    [ServerScenario]
    [TestCase("first")]
    [TestCase("second")]
#elif CONFORMANCE_MSTEST
    [ServerScenario]
    [DataRow("first")]
    [DataRow("second")]
#elif CONFORMANCE_TUNIT
    [Test]
    [ServerScenario]
    [Arguments("first")]
    [Arguments("second")]
#endif
    public void RunsEachRow(string row)
    {
        if (row is not ("first" or "second")) throw new InvalidOperationException($"Unexpected row {row}.");
    }
}

/// <summary>
/// A body that outlives its watchdog. It ticks the server, which stops at the abort, so the host is
/// torn down rather than abandoned; it has a class, and so a worker, of its own all the same.
/// </summary>
#if CONFORMANCE_MSTEST
[TestClass]
#endif
[ServerWorld(Isolation = Isolation.Restart)]
public sealed class TimeoutProbes : ServerScenarioBase
{
#if CONFORMANCE_TUNIT
    [Test]
#endif
    [ServerScenario(TimeoutMs = 5_000)]
    public void TimesOut()
    {
        while (true) Server.Ticks(1);
    }
}

/// <summary>A Pharos matrix attribute: one row per server configuration value, each on its own server.</summary>
#if CONFORMANCE_MSTEST
[TestClass]
#endif
public sealed class MatrixProbes : ServerScenarioBase
{
#if CONFORMANCE_XUNIT
    [ServerTheory]
#elif CONFORMANCE_TUNIT
    [Test]
    [ServerScenario]
#else
    [ServerScenario]
#endif
    [ServerConfigMatrix("MaxChunkRadius", "4", "8")]
    public void RunsEachServerConfig(string value)
    {
        int expected = int.Parse(value, System.Globalization.CultureInfo.InvariantCulture);
        if (Server.Config.MaxChunkRadius != expected)
            throw new InvalidOperationException($"MaxChunkRadius is {Server.Config.MaxChunkRadius}, the row is {expected}.");
    }
}

/// <summary>A scenario a class inherits, as a mod's smoke test inherits ModSmokeTest's.</summary>
public abstract class InheritedProbesBase : ServerScenarioBase
{
#if CONFORMANCE_TUNIT
    [Test]
#endif
    [ServerScenario]
    public void RunsFromTheBaseClass() => Server.Ticks(1);
}

/// <summary>Runs the scenario of <see cref="InheritedProbesBase"/>.</summary>
#if CONFORMANCE_MSTEST
[TestClass]
#elif CONFORMANCE_TUNIT
[InheritsTests]
#endif
public sealed class InheritedProbes : InheritedProbesBase;
