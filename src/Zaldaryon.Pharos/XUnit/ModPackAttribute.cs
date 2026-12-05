namespace Zaldaryon.Pharos.XUnit;

/// <summary>Stages the resolved mods in a local, restored pack into both sides of a scenario.</summary>
/// <remarks>
/// The manifest path is relative to the test assembly. ModDB entries require a matching lock file
/// and a verified local cache entry; tests never restore packages or access the network.
/// </remarks>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Assembly, AllowMultiple = true)]
public sealed class ModPackAttribute : Attribute
{
    /// <summary>The pack manifest path.</summary>
    public string Path { get; }

    /// <summary>Declares a pack manifest relative to the test assembly or by an absolute path.</summary>
    public ModPackAttribute(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        Path = path;
    }
}
