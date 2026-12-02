namespace Zaldaryon.Pharos.XUnit;

/// <summary>
/// Declares the exact mods to stage into the client of a scenario. When omitted from a
/// <see cref="ClientServerScenarioBase"/>, server mods are also staged into the client for
/// backwards compatibility.
/// </summary>
/// <remarks>
/// If any class, base class or assembly declares this attribute, its paths replace the legacy
/// <see cref="PharosModsAttribute"/> paths for that scenario. An empty declaration explicitly
/// starts the client without scenario mods. Multiple declarations accumulate.
/// </remarks>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Assembly, AllowMultiple = true)]
public sealed class ClientModsAttribute : Attribute
{
    /// <summary>The mod paths to stage into the client.</summary>
    public IReadOnlyList<string> ModPaths { get; }

    /// <summary>Declares client mod paths. Paths may be directories, zip files or individual files.</summary>
    public ClientModsAttribute(params string[] modPaths) => ModPaths = modPaths ?? Array.Empty<string>();
}
