namespace Zaldaryon.Pharos.XUnit;

/// <summary>
/// Specifies world configuration parameters for server scenario tests.
/// Apply to a test class or individual test methods to configure the server world.
/// </summary>
/// <remarks>
/// <para>
/// Method-level attributes override class-level attributes.
/// </para>
/// <para>
/// When not specified, the default values are:
/// <list type="bullet">
/// <item><see cref="Seed"/>: 0 (deterministic)</item>
/// <item><see cref="PlayStyle"/>: "creativebuilding"</item>
/// <item><see cref="WorldType"/>: "superflat"</item>
/// </list>
/// </para>
/// </remarks>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, AllowMultiple = false, Inherited = true)]
public sealed class ServerWorldAttribute : Attribute
{
    /// <summary>
    /// Gets the world seed for deterministic world generation.
    /// </summary>
    public int Seed { get; }

    /// <summary>
    /// Gets the play style identifier (e.g., "creativebuilding", "surviveandbuild").
    /// </summary>
    public string PlayStyle { get; }

    /// <summary>
    /// Gets the world type identifier (e.g., "superflat", "standard").
    /// </summary>
    public string WorldType { get; }

    /// <summary>TCP and UDP listen port for scenarios that use a separate network client; 0 picks a free port. The default -1 disables listening.</summary>
    public int ListenPort { get; set; } = -1;

    /// <summary>Optional cached world preset.</summary>
    public Server.WorldPreset Preset { get; set; }

    /// <summary>
    /// Gets or sets optional JSON configuration to merge with world settings.
    /// </summary>
    public string? WorldConfigurationJson { get; set; }

    /// <summary>
    /// Gets or sets a save to boot from (a <c>.vcdbs</c> file), relative to the working folder or
    /// to the test assembly's folder. Each test class boots into a copy of it in its own sandbox,
    /// so the file never changes. The save keeps its own seed, play style, world type and world
    /// configuration. Make one with <c>pharos fixture</c> or
    /// <see cref="Server.EmbeddedServerHost.SaveWorldAsync"/>.
    /// </summary>
    public string? SaveFile { get; set; }

    /// <summary>
    /// Gets or sets the world isolation mode for tests using this world configuration.
    /// When not set, uses <see cref="Isolation.Rollback"/>.
    /// </summary>
    public Isolation Isolation { get; set; } = Isolation.Rollback;

    /// <summary>Legacy world isolation mode.</summary>
    [Obsolete("Use Isolation instead. Removed in Pharos 1.0.", DiagnosticId = "PHAROSOBS071", UrlFormat = "https://zaldaryon.github.io/Pharos/deprecations#{0}")]
    public WorldIsolation WorldIsolation
    {
        get => (WorldIsolation)Isolation;
        set => Isolation = (Isolation)value;
    }

    /// <summary>
    /// Gets or sets whether a test whose world cannot be rolled back fails, under
    /// <see cref="WorldIsolation.Rollback"/>, instead of the next test quietly booting fresh hosts.
    /// </summary>
    public bool StrictIsolation { get; set; }

    /// <summary>
    /// Initializes a new instance with the specified world parameters.
    /// </summary>
    /// <param name="seed">The world seed for deterministic world generation.</param>
    /// <param name="playStyle">The play style identifier (e.g., "creativebuilding").</param>
    /// <param name="worldType">The world type identifier (e.g., "superflat").</param>
    public ServerWorldAttribute(int seed = 0, string playStyle = "creativebuilding", string worldType = "superflat")
    {
        Seed = seed;
        PlayStyle = playStyle ?? "creativebuilding";
        WorldType = worldType ?? "superflat";
    }
}
