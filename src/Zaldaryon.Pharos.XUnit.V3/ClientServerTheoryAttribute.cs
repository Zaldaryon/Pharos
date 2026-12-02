using System.Runtime.CompilerServices;
using Xunit.v3;
using Zaldaryon.Pharos.Core;
using Zaldaryon.Pharos.XUnit;
using Zaldaryon.Pharos.XUnit.V3.Execution;

namespace Zaldaryon.Pharos.XUnit.V3;

/// <summary>
/// Marks a test method as a client-server theory (Theory-based, data-driven).
/// The test class should inherit from ClientServerScenarioBase for lifecycle management.
/// </summary>
[XunitTestCaseDiscoverer(typeof(ScenarioTheoryDiscovererV3))]
[AttributeUsage(AttributeTargets.Method, AllowMultiple = false, Inherited = true)]
public sealed class ClientServerTheoryAttribute : Xunit.TheoryAttribute, ITraitAttribute
{
    /// <summary>How many fresh scenario lifecycles to run at most when a body attempt fails.</summary>
    public int Attempts { get; set; } = 1;

    /// <summary>How many successful attempts are required; the scenario passes as soon as this count is reached.</summary>
    public int RequiredSuccesses { get; set; } = 1;

    /// <summary>The default timeout in milliseconds for client-server scenario tests (180 seconds).</summary>
    public const int DefaultTimeoutMs = 180_000;

    /// <summary>Gets or sets the world isolation mode for this test.</summary>
    public Isolation Isolation { get; set; } = Isolation.Rollback;

    /// <summary>Legacy world isolation mode.</summary>
    [Obsolete("Use Isolation instead. Removed in Pharos 1.0.", DiagnosticId = "PHAROSOBS078", UrlFormat = "https://zaldaryon.github.io/Pharos/deprecations#{0}")]
    public WorldIsolation WorldIsolation
    {
        get => (WorldIsolation)Isolation;
        set => Isolation = (Isolation)value;
    }

    /// <summary>
    /// The watchdog timeout in milliseconds for the test body, 0 for none. A body that runs longer
    /// fails, and its failure artifacts are saved. Scaled by PHAROS_TIMEOUT_SCALE.
    /// </summary>
    public int TimeoutMs { get; set; } = DefaultTimeoutMs;

    /// <summary>
    /// Gets or sets whether to wait for the player to fully join before the test starts.
    /// </summary>
    public bool WaitForPlayerJoin { get; set; } = true;

    /// <summary>Initializes a new instance of the ClientServerTheoryAttribute class.</summary>
    public ClientServerTheoryAttribute(
        [CallerFilePath] string? sourceFilePath = null,
        [CallerLineNumber] int sourceLineNumber = 0)
        : base(sourceFilePath, sourceLineNumber)
    {
    }

    /// <inheritdoc />
    public IReadOnlyCollection<KeyValuePair<string, string>> GetTraits() =>
        [new(PharosTraits.Category, PharosTraits.Live)];
}
