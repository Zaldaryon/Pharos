namespace Zaldaryon.Pharos.XUnit;

/// <summary>
/// Declares mod paths to stage into the server's mod directory before test bootstrap.
/// Apply to a test class or assembly to ensure mods are available during test execution.
/// </summary>
/// <remarks>
/// <para>
/// Paths may be absolute or relative to the test assembly directory.
/// Supports directories, zip files, and individual mod files.
/// </para>
/// <para>
/// Multiple <see cref="ServerModsAttribute"/> instances can be applied to accumulate mod paths.
/// </para>
/// </remarks>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Assembly, AllowMultiple = true)]
public sealed class ServerModsAttribute : Attribute
{
    /// <summary>
    /// Gets the list of mod paths declared by this attribute.
    /// Paths may be absolute or relative to the test assembly directory.
    /// Supports directories, zip files, and individual mod files.
    /// </summary>
    public IReadOnlyList<string> ModPaths { get; }

    /// <summary>Builds the project and stages its output with PDBs, enabling Edit and Continue.</summary>
    public string? FromProject { get; set; }

    /// <summary>
    /// When true with <see cref="FromProject"/>, <c>HeadlessClient.ReloadModAsync</c> syncs changes from the project's root
    /// <c>assets/</c> directory and reloads client assets without a full rebuild or boot. Assets generated only in the build
    /// output are staged at boot but are not refreshed from this source directory.
    /// </summary>
    public bool HotReload { get; set; }

    /// <summary>
    /// Initializes a new instance declaring one or more mod paths to stage.
    /// </summary>
    /// <param name="modPaths">One or more paths to mods (directories, zips, or files).</param>
    public ServerModsAttribute(params string[] modPaths)
    {
        ModPaths = modPaths ?? Array.Empty<string>();
    }
}
