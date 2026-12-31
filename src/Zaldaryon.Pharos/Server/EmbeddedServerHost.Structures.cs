namespace Zaldaryon.Pharos.Server;

public sealed partial class EmbeddedServerHost
{
    private StructureDriver? _structures;

    /// <summary>Inspects and drives native generated structures, settlements, dungeons and loot.</summary>
    public StructureDriver Structures => LazyInitializer.EnsureInitialized(ref _structures, () => new(this));
}
