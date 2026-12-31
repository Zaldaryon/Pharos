namespace Zaldaryon.Pharos.Server;

public sealed partial class EmbeddedServerHost
{
    private TeleportDriver? _teleport;
    private MiniDimensionDriver? _miniDimensions;

    /// <summary>Configures and observes native teleporters and translocators.</summary>
    public TeleportDriver Teleport => _teleport ??= new(this);

    /// <summary>Creates, moves and reads native movable block dimensions.</summary>
    public MiniDimensionDriver MiniDimensions => _miniDimensions ??= new(this);
}
