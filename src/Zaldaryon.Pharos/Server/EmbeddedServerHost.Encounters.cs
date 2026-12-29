namespace Zaldaryon.Pharos.Server;

public sealed partial class EmbeddedServerHost
{
    private EncounterDriver? _encounters;

    /// <summary>Inspects and drives survival encounters on the server.</summary>
    public EncounterDriver Encounters => _encounters ??= new EncounterDriver(this);
}
