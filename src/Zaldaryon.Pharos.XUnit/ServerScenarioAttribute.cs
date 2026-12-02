using Xunit.Sdk;

namespace Zaldaryon.Pharos.XUnit;

/// <summary>
/// Marks a test method as a server scenario (Fact-based).
/// The test class should inherit from <see cref="ServerScenarioBase"/> for lifecycle management.
/// </summary>
/// <remarks>
/// <para>
/// Server scenarios run sequentially to avoid concurrent server access.
/// A watchdog timer enforces test timeout (default 120 seconds).
/// </para>
/// <para>
/// Use <see cref="ServerWorldAttribute"/> to configure world parameters.
/// Use <see cref="ServerModsAttribute"/> to stage mods before server bootstrap.
/// </para>
/// </remarks>
[XunitTestCaseDiscoverer(Execution.ScenarioFactDiscoverer.TypeName, Execution.ScenarioFactDiscoverer.AssemblyName)]
[TraitDiscoverer(LiveTraitDiscoverer.TypeName, LiveTraitDiscoverer.AssemblyName)]
[AttributeUsage(AttributeTargets.Method, AllowMultiple = false, Inherited = true)]
public sealed class ServerScenarioAttribute : Xunit.FactAttribute, ITraitAttribute
{
    /// <summary>Whether the scenario runs only through an explicit name filter or PHAROS_RUN_EXPLICIT=1.</summary>
    public bool Explicit { get; set; }
    /// <summary>How many fresh scenario lifecycles to run at most when a body attempt fails.</summary>
    public int Attempts { get; set; } = 1;
    /// <summary>How many successful attempts are required; the scenario passes as soon as this count is reached.</summary>
    public int RequiredSuccesses { get; set; } = 1;
    /// <summary>
    /// The default timeout in milliseconds for server scenario tests (120 seconds).
    /// </summary>
    public const int DefaultTimeoutMs = 120_000;

    /// <summary>
    /// Gets or sets the world isolation mode for this test.
    /// When not set, uses <see cref="Isolation.Rollback"/>.
    /// </summary>
    public Isolation Isolation { get; set; } = Isolation.Rollback;

    /// <summary>Legacy world isolation mode.</summary>
    [Obsolete("Use Isolation instead. Removed in Pharos 1.0.", DiagnosticId = "PHAROSOBS075", UrlFormat = "https://zaldaryon.github.io/Pharos/deprecations#{0}")]
    public WorldIsolation WorldIsolation
    {
        get => (WorldIsolation)Isolation;
        set => Isolation = (Isolation)value;
    }

    /// <summary>
    /// The watchdog timeout in milliseconds for the test body, 0 for none. A body that runs longer
    /// fails, and its failure artifacts are saved. Scaled by <c>PHAROS_TIMEOUT_SCALE</c>. xUnit's own
    /// <c>Timeout</c>, when set, takes its place.
    /// </summary>
    public int TimeoutMs { get; set; } = DefaultTimeoutMs;

    /// <summary>
    /// Initializes a new instance of the <see cref="ServerScenarioAttribute"/> class.
    /// </summary>
    public ServerScenarioAttribute()
    {
        // Timeout property is inherited from FactAttribute
        // but we expose TimeoutMs as the primary configuration point
    }
}
