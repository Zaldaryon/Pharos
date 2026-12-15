namespace Zaldaryon.Pharos.Server;

/// <summary>Text-bearing server content: books, signs, journals and lore.</summary>
public sealed partial class EmbeddedServerHost
{
    private TextDriver? _text;

    /// <summary>Reads and writes book and sign text through the server's real handlers.</summary>
    public TextDriver Text => _text ??= new TextDriver(this);
}
