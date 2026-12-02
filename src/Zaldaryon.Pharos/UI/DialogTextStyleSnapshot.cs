namespace Zaldaryon.Pharos.UI;

/// <summary>
/// The configured text styles of an open dialog, sampled from its actual GUI elements.
/// </summary>
public sealed class DialogTextStyleSnapshot
{
    /// <summary>Creates a snapshot of the text styles in an open dialog.</summary>
    /// <param name="dialog">The dialog's class name.</param>
    /// <param name="colorPresetId">The game's numeric <c>guiColorsPreset</c> setting.</param>
    /// <param name="fontSizeSetting">The game's <c>fontSize</c> setting.</param>
    /// <param name="guiScale">The GUI scale at the time of capture.</param>
    /// <param name="styles">The text font styles found in the dialog.</param>
    public DialogTextStyleSnapshot(
        string dialog,
        int colorPresetId,
        float fontSizeSetting,
        float guiScale,
        IReadOnlyList<DialogTextStyle> styles)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(dialog);
        ArgumentNullException.ThrowIfNull(styles);
        if (styles.Any(style => style is null))
        {
            throw new ArgumentException("Text styles cannot contain null entries.", nameof(styles));
        }

        Dialog = dialog;
        ColorPresetId = colorPresetId;
        FontSizeSetting = fontSizeSetting;
        GuiScale = guiScale;
        Styles = Array.AsReadOnly(styles.ToArray());
    }

    /// <summary>The dialog's class name.</summary>
    public string Dialog { get; }

    /// <summary>The game's numeric <c>guiColorsPreset</c> setting.</summary>
    public int ColorPresetId { get; }

    /// <summary>The game's <c>fontSize</c> setting.</summary>
    public float FontSizeSetting { get; }

    /// <summary>The GUI scale at the time of capture.</summary>
    public float GuiScale { get; }

    /// <summary>The text font styles found in the dialog.</summary>
    public IReadOnlyList<DialogTextStyle> Styles { get; }
}

/// <summary>A single font used to render text in a dialog element.</summary>
public sealed class DialogTextStyle
{
    /// <summary>Creates a captured font style.</summary>
    /// <param name="composer">The composer that owns the element.</param>
    /// <param name="elementKey">The element key within the composer.</param>
    /// <param name="part">The font part, such as <c>text</c>, <c>normal</c>, <c>pressed</c> or <c>richText[0]</c>.</param>
    /// <param name="unscaledFontSize">The font's configured size before the game's GUI scale is applied.</param>
    /// <param name="color">The font's configured RGBA color components.</param>
    public DialogTextStyle(
        string composer,
        string elementKey,
        string part,
        double unscaledFontSize,
        IReadOnlyList<double> color)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(composer);
        ArgumentException.ThrowIfNullOrWhiteSpace(elementKey);
        ArgumentException.ThrowIfNullOrWhiteSpace(part);
        ArgumentNullException.ThrowIfNull(color);
        if (color.Count != 4)
        {
            throw new ArgumentException("Text style color must contain RGBA components.", nameof(color));
        }
        if (color.Any(component => !double.IsFinite(component)))
        {
            throw new ArgumentException("Text style color components must be finite.", nameof(color));
        }

        Composer = composer;
        ElementKey = elementKey;
        Part = part;
        UnscaledFontSize = unscaledFontSize;
        Color = Array.AsReadOnly(color.ToArray());
    }

    /// <summary>The composer that owns the element.</summary>
    public string Composer { get; }

    /// <summary>The element key within the composer.</summary>
    public string ElementKey { get; }

    /// <summary>The font part, such as <c>text</c>, <c>normal</c>, <c>pressed</c> or <c>richText[0]</c>.</summary>
    public string Part { get; }

    /// <summary>The font's configured size before the game's GUI scale is applied.</summary>
    public double UnscaledFontSize { get; }

    /// <summary>The font's configured RGBA color components.</summary>
    public IReadOnlyList<double> Color { get; }

    /// <summary>A stable display identifier for this captured text style.</summary>
    public string StyleId => $"{Composer}/{ElementKey}/{Part}";
}
