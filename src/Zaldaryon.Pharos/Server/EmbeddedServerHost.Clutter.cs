namespace Zaldaryon.Pharos.Server;

/// <summary>Decorative clutter, cluttered bookshelves and ordinary bookshelf variants.</summary>
public sealed partial class EmbeddedServerHost
{
    private ClutterDriver? _clutter;

    /// <summary>Lists and places loaded clutter and bookshelf variants.</summary>
    public ClutterDriver Clutter => _clutter ??= new ClutterDriver(this);
}
