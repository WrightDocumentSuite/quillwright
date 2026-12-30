using Inkwright;
using Inkwright.Fonts;
using Quillwright.Model;
using Quillwright.Pdf.Fonts;
using Quillwright.Styles;

namespace Quillwright.Pdf.Layout;

/// <summary>
/// Turns resolved character formatting into a <see cref="CharacterStyle"/>, and caches the answer.
/// </summary>
/// <remarks>
/// A document of any size has a handful of distinct appearances and hundreds of thousands of runs
/// wearing them, so the translation — which embeds a font among other things — is done once per
/// distinct formatting. <see cref="RunFormat"/> is a record, so value equality makes the key.
/// </remarks>
internal sealed class TextMeasurer
{
    /// <summary>How much smaller a superscript or subscript is drawn, as Word reduces it.</summary>
    private const double ScriptScale = 0.65;

    /// <summary>How far a superscript is raised, as a fraction of the unreduced size.</summary>
    private const double SuperscriptRise = 0.33;

    /// <summary>How far a subscript is lowered, as a fraction of the unreduced size.</summary>
    private const double SubscriptDrop = 0.14;

    /// <summary>The size a run gets when nothing in the chain states one.</summary>
    private const double DefaultFontSize = 11;

    private readonly PdfExportContext _context;
    private readonly Dictionary<(RunFormat Format, PdfColor? Text), CharacterStyle> _cache = [];

    internal TextMeasurer(PdfExportContext context) => _context = context;

    /// <summary>
    /// The colour of text that states none, where something other than the page decides it, or
    /// <see langword="null"/> for the ordinary black.
    /// </summary>
    public PdfColor? TextColor { get; set; }

    /// <summary>The appearance of a run whose formatting has already been resolved.</summary>
    /// <param name="resolved">Formatting after the whole style chain has been applied.</param>
    public CharacterStyle Style(RunFormat resolved)
    {
        ArgumentNullException.ThrowIfNull(resolved);

        if (_cache.TryGetValue((resolved, TextColor), out CharacterStyle? cached))
            return cached;

        CharacterStyle style = Build(resolved);
        _cache[(resolved, TextColor)] = style;
        return style;
    }

    /// <summary>The appearance of the paragraph mark, which decides how tall an empty line is.</summary>
    /// <param name="paragraph">The paragraph whose mark to measure.</param>
    public CharacterStyle MarkStyle(Paragraph paragraph) => Style(_context.Resolver.ResolveMarkFormat(paragraph));

    private CharacterStyle Build(RunFormat format)
    {
        TextFace face = _context.Fonts.Resolve(format);
        double size = format.RightToLeft == true
            ? (format.SizeComplexScript ?? format.Size)?.Points ?? DefaultFontSize
            : format.Size?.Points ?? DefaultFontSize;
        if (size <= 0)
            size = DefaultFontSize;

        VerticalTextAlignment placement = format.VerticalAlignment ?? VerticalTextAlignment.Baseline;
        double drawSize = placement == VerticalTextAlignment.Baseline ? size : size * ScriptScale;
        double rise = placement switch
        {
            VerticalTextAlignment.Superscript => size * SuperscriptRise,
            VerticalTextAlignment.Subscript => -size * SubscriptDrop,
            _ => 0,
        };

        // An explicit w:position offsets on top of whatever the vertical alignment already did.
        rise += format.Position?.Points ?? 0;

        (double ascent, double descent, double lineHeight) = Metrics(face.Font, size);
        PdfColor color = format.Color is null && TextColor is { } inherited
            ? inherited
            : _context.ColorOf(format.Color ?? Primitives.WordColor.Auto, PdfColor.Black);

        return new CharacterStyle
        {
            Face = face,
            FontSize = drawSize,
            LineFontSize = size,
            Color = color,
            Ascent = ascent + Math.Max(0, rise),
            Descent = descent + Math.Max(0, -rise),
            LineHeight = lineHeight,
            Rise = rise,
            CharacterSpacing = format.CharacterSpacing?.Points ?? 0,
            HorizontalScale = format.Scale is { } scale and > 0 ? scale / 100.0 : 1,
            Underline = format.Underline ?? UnderlineStyle.None,
            UnderlineColor = _context.ColorOf(format.UnderlineColor ?? Primitives.WordColor.Auto, color),
            Strike = format.Strike == true,
            DoubleStrike = format.DoubleStrike == true,
            Highlight = PdfExportContext.HighlightColorOf(format.Highlight ?? HighlightColor.None),
            Shading = _context.ShadingOf(format.Shading),
            Losses = LossesOf(format),
            Caps = format.Caps == true,
            SmallCaps = format.SmallCaps == true,
            Hidden = format.Hidden == true,
            Language = format.RightToLeft == true ? format.LanguageComplexScript ?? format.Language : format.Language,
        };
    }

    /// <summary>
    /// What the formatting asks for that will not be drawn. It is only noted here: whether it is a
    /// loss depends on whether any text ends up wearing it, which the painter knows.
    /// </summary>
    private static TextLoss LossesOf(RunFormat format)
    {
        TextLoss losses = TextLoss.None;
        if (format.Border is { IsEmpty: false })
            losses |= TextLoss.Border;
        if (format.EmphasisXml is { } emphasis && !emphasis.Contains("\"none\"", StringComparison.Ordinal))
            losses |= TextLoss.Emphasis;
        if (format.FitTextXml is not null)
            losses |= TextLoss.FitText;
        if (format.EastAsianLayoutXml is not null)
            losses |= TextLoss.EastAsianLayout;
        if (format.Outline == true || format.Shadow == true || format.Emboss == true || format.Imprint == true ||
            HasDrawnEffect(format.Extensions))
        {
            losses |= TextLoss.Effects;
        }

        if (format.Underline is UnderlineStyle.Wave or UnderlineStyle.WavyHeavy or UnderlineStyle.WavyDouble)
            losses |= TextLoss.WavyUnderline;

        return losses;
    }

    /// <summary>
    /// Whether the extension markup of a run holds one of the effects that change what the letters
    /// look like, as opposed to the ligature and number-form switches kept beside them.
    /// </summary>
    private static bool HasDrawnEffect(string? extensions) =>
        extensions is { Length: > 0 } && (
            Holds(extensions, "glow") ||
            Holds(extensions, "shadow") ||
            Holds(extensions, "reflection") ||

            // Word writes these three to say that there is no outline, a plain fill and a flat
            // letter as readily as to say the opposite, so what they hold decides.
            Holds(extensions, "textOutline", "solidFill", "gradFill") ||
            Holds(extensions, "textFill", "gradFill", "noFill", ":alpha") ||
            Holds(extensions, "props3d", "bevel", "extrusionH", "contourW"));

    private static bool Holds(string extensions, string element, params ReadOnlySpan<string> content)
    {
        int start = extensions.IndexOf(":" + element, StringComparison.Ordinal);
        if (start < 0)
            return false;

        if (content.IsEmpty)
            return true;

        int end = extensions.IndexOf(":" + element + ">", start + 1, StringComparison.Ordinal);
        ReadOnlySpan<char> held = end < 0 ? extensions.AsSpan(start) : extensions.AsSpan(start, end - start);
        foreach (string name in content)
        {
            if (held.Contains(name, StringComparison.Ordinal))
                return true;
        }

        return false;
    }

    /// <summary>
    /// The vertical metrics of a font at a size. Single line spacing is the font's own ascent,
    /// descent and line gap, which is how a word processor decides what "single" means; the
    /// built-in fonts carry no gap, so they get the conventional two tenths.
    /// </summary>
    private static (double Ascent, double Descent, double LineHeight) Metrics(PdfFont font, double size)
    {
        double ascent = font.Ascent * size / 1000;
        double descent = -font.Descent * size / 1000;

        double gap = font is EmbeddedTrueTypeFont embedded
            ? embedded.Program.ToPerMille(embedded.Program.LineGap) * size / 1000
            : (font.Ascent - font.Descent) * size / 1000 * 0.2;

        return (ascent, descent, ascent + descent + Math.Max(0, gap));
    }
}
