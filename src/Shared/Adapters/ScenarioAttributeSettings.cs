// Compiled into Zaldaryon.Pharos.NUnit, Zaldaryon.Pharos.MSTest and Zaldaryon.Pharos.TUnit: the
// settings every scenario attribute has, with the same names and defaults as the xUnit packages.
// The scenario engine reads them by name. Each package declares the framework's base class in its
// own part of these classes.
#if PHAROS_NUNIT
namespace Zaldaryon.Pharos.NUnit;
#elif PHAROS_MSTEST
namespace Zaldaryon.Pharos.MSTest;
#elif PHAROS_TUNIT
namespace Zaldaryon.Pharos.TUnit;
#endif

public sealed partial class ServerScenarioAttribute
{
    /// <summary>The default timeout in milliseconds for server scenario tests (120 seconds).</summary>
    public const int DefaultTimeoutMs = 120_000;

    /// <summary>
    /// The watchdog timeout in milliseconds for the test body, 0 for none. A body that runs longer
    /// fails, and its failure artifacts are saved. Scaled by PHAROS_TIMEOUT_SCALE.
    /// </summary>
    public int TimeoutMs { get; set; } = DefaultTimeoutMs;

    /// <summary>How many fresh scenario lifecycles to run at most when a body attempt fails.</summary>
    public int Attempts { get; set; } = 1;

    /// <summary>How many successful attempts are required; the scenario passes as soon as this count is reached.</summary>
    public int RequiredSuccesses { get; set; } = 1;
}

public sealed partial class ClientScenarioAttribute
{
    /// <summary>The default timeout in milliseconds for client scenario tests (120 seconds).</summary>
    public const int DefaultTimeoutMs = 120_000;

    /// <summary>
    /// The watchdog timeout in milliseconds for the test body, 0 for none. A body that runs longer
    /// fails, and its failure artifacts are saved. Scaled by PHAROS_TIMEOUT_SCALE.
    /// </summary>
    public int TimeoutMs { get; set; } = DefaultTimeoutMs;

    /// <summary>How many fresh scenario lifecycles to run at most when a body attempt fails.</summary>
    public int Attempts { get; set; } = 1;

    /// <summary>How many successful attempts are required; the scenario passes as soon as this count is reached.</summary>
    public int RequiredSuccesses { get; set; } = 1;
}

public sealed partial class ClientServerScenarioAttribute
{
    /// <summary>The default timeout in milliseconds for client and server scenario tests (180 seconds).</summary>
    public const int DefaultTimeoutMs = 180_000;

    /// <summary>
    /// The watchdog timeout in milliseconds for the test body, 0 for none. A body that runs longer
    /// fails, and its failure artifacts are saved. Scaled by PHAROS_TIMEOUT_SCALE.
    /// </summary>
    public int TimeoutMs { get; set; } = DefaultTimeoutMs;

    /// <summary>How many fresh scenario lifecycles to run at most when a body attempt fails.</summary>
    public int Attempts { get; set; } = 1;

    /// <summary>How many successful attempts are required; the scenario passes as soon as this count is reached.</summary>
    public int RequiredSuccesses { get; set; } = 1;
}
