using System.Buffers;
using System.Globalization;
using System.Text;
using Inkwright;
using Inkwright.Fonts;
using Quillwright.Styles;

namespace Quillwright.Pdf.Layout;

/// <summary>What a run asks for that the renderer does not draw.</summary>
[Flags]
internal enum TextLoss
{
    /// <summary>Everything is drawn.</summary>
    None = 0,

    /// <summary>A border round the characters.</summary>
    Border = 1,

    /// <summary>Emphasis marks over or under the characters.</summary>
    Emphasis = 2,

    /// <summary>Text stretched or squeezed to a stated width.</summary>
    FitText = 4,

    /// <summary>Two lines in one, or characters set upright in a vertical line.</summary>
    EastAsianLayout = 8,

    /// <summary>Outlined, shadowed, embossed, engraved or otherwise decorated letters.</summary>
    Effects = 16,

    /// <summary>The wave of a wavy underline.</summary>
    WavyUnderline = 32,
}

/// <summary>
/// The appearance of one stretch of text once every question has been answered: which font file,
/// what size in points, what colour, how far off the baseline.
/// </summary>
/// <remarks>
/// Resolved formatting still speaks WordprocessingML — half-points, twips, toggles that may be
/// <see langword="null"/>. Layout and rendering want points and plain values, and want them
/// without asking twice, so the translation happens once here and both phases read the result.
/// </remarks>
internal sealed class CharacterStyle
{
    /// <summary>The font to draw with.</summary>
    public required PdfFont Font { get; init; }

    /// <summary>The size in points, already reduced for a superscript or a subscript.</summary>
    public required double FontSize { get; init; }

    /// <summary>The size in points before any superscript reduction, which sizes the line.</summary>
    public required double LineFontSize { get; init; }

    /// <summary>The glyph colour.</summary>
    public required PdfColor Color { get; init; }

    /// <summary>Height above the baseline in points.</summary>
    public required double Ascent { get; init; }

    /// <summary>Depth below the baseline in points, as a positive number.</summary>
    public required double Descent { get; init; }

    /// <summary>The distance between baselines of consecutive single-spaced lines, in points.</summary>
    public required double LineHeight { get; init; }

    /// <summary>How far the baseline is raised, in points; negative lowers it.</summary>
    public double Rise { get; init; }

    /// <summary>Extra space after every glyph, in points.</summary>
    public double CharacterSpacing { get; init; }

    /// <summary>Horizontal glyph scaling, where 1 is unscaled.</summary>
    public double HorizontalScale { get; init; } = 1;

    /// <summary>The underline decoration.</summary>
    public UnderlineStyle Underline { get; init; }

    /// <summary>The colour of the underline.</summary>
    public PdfColor UnderlineColor { get; init; }

    /// <summary>Whether a line is struck through the text.</summary>
    public bool Strike { get; init; }

    /// <summary>Whether two lines are struck through the text.</summary>
    public bool DoubleStrike { get; init; }

    /// <summary>The highlighter colour behind the text, or <see langword="null"/>.</summary>
    public PdfColor? Highlight { get; init; }

    /// <summary>The character shading behind the text, or <see langword="null"/>.</summary>
    public PdfColor? Shading { get; init; }

    /// <summary>Whether the text is drawn in capitals.</summary>
    public bool Caps { get; init; }

    /// <summary>Whether lower-case letters are drawn as small capitals.</summary>
    public bool SmallCaps { get; init; }

    /// <summary>Whether the text is hidden and normally not printed.</summary>
    public bool Hidden { get; init; }

    /// <summary>The language of the text as a BCP 47 tag, which picks its hyphenation patterns.</summary>
    public string? Language { get; init; }

    /// <summary>What the formatting asks for that will not be drawn.</summary>
    public TextLoss Losses { get; init; }

    /// <summary>
    /// The characters that stand in for the ones the font lacks and nobody would miss: a hyphen for
    /// the hyphen that does not break, a plain space for a thin one, nothing for a mark that only
    /// steers the layout. Word does the same, so none of this is a substitution to report.
    /// </summary>
    /// <remarks>
    /// Calibri and Arial have no glyph for U+2011, which is what <c>w:noBreakHyphen</c> stands for,
    /// and a font answers a character it lacks with an empty box.
    /// </remarks>
    /// <param name="text">The text as the document holds it.</param>
    public string Printable(string text)
    {
        bool symbols = _symbols ??= Font.Supports(0xF061) && !Font.Supports('a');
        if (!symbols && text.AsSpan().IndexOfAny(Replaceable) < 0 && text.AsSpan().IndexOfAnyInRange('\uD800', '\uF0FF') < 0)
            return text;

        var printable = new StringBuilder(text.Length);
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (char.IsHighSurrogate(c) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]))
            {
                printable.Append(c).Append(text[++i]);
                continue;
            }

            // Half of a surrogate pair is not a character, and no font can be asked for one.
            if (char.IsSurrogate(c))
                printable.Append('\uFFFD');
            else if (Font.Supports(c))
                printable.Append(c);
            else
                printable.Append(StandIn(c));
        }

        return printable.ToString();
    }

    private ReadOnlySpan<char> StandIn(char c)
    {
        // A symbol font keeps its glyphs in the private use area, and text typed in it may be
        // stored as the plain letters instead. The built-in Symbol font has them the other way round.
        if (c is '\u00A0')
            return Font.Supports(' ') ? " " : Font.Supports(0xF020) ? "\uF020" : "\u00A0";
        if (c is >= ' ' and < '\u0100' && Font.Supports(0xF000 + c))
            return new[] { (char)(0xF000 + c) };
        if (c is >= '\uF020' and <= '\uF0FF' && Font is Standard14PdfFont { Metrics.Name: "Symbol" } && Font.Supports(c - 0xF000))
            return new[] { (char)(c - 0xF000) };

        return c switch
        {
            '\u2010' or '\u2011' => "-",
            _ when char.GetUnicodeCategory(c) == UnicodeCategory.SpaceSeparator && Font.Supports('\u00A0') => "\u00A0",
            _ when char.GetUnicodeCategory(c) is UnicodeCategory.Format or UnicodeCategory.LineSeparator
                or UnicodeCategory.ParagraphSeparator => default,
            _ => new[] { c },
        };
    }

    /// <summary>
    /// The characters worth asking the font about before they are drawn, beside the surrogates and
    /// the private use area, which are looked for as a range.
    /// </summary>
    private static readonly SearchValues<char> Replaceable = SearchValues.Create(
        "\u061C\u180E\u2000\u2001\u2002\u2003\u2004\u2005\u2006\u2007\u2008\u2009\u200A\u200B\u200C" +
        "\u200D\u200E\u200F\u2010\u2011\u2028\u2029\u202A\u202B\u202C\u202D\u202E\u202F\u205F\u2060\u2061\u2062\u2063" +
        "\u2064\u2066\u2067\u2068\u2069\u3000\uFEFF");

    private bool? _symbols;

    /// <summary>The width of a string in points, spacing and scaling included.</summary>
    /// <param name="text">The text to measure.</param>
    public double Measure(ReadOnlySpan<char> text)
    {
        if (text.IsEmpty)
            return 0;

        // Small capitals draw lower-case letters as capitals at a reduced size, so their advances
        // come from a different size than the rest of the run and cannot be measured in one go.
        string printable = Printable(text.ToString());
        if (SmallCaps)
            return MeasureSmallCaps(printable);

        string shaped = Caps ? printable.ToUpperInvariant() : printable;
        double width = Font.Measure(shaped, FontSize) + (CharacterSpacing * CountGlyphs(shaped));
        return width * HorizontalScale;
    }

    /// <summary>The size small capitals are drawn at, which Word sets to four fifths of the text.</summary>
    public double SmallCapsSize => FontSize * 0.8;

    private double MeasureSmallCaps(ReadOnlySpan<char> text)
    {
        double width = 0;
        foreach (char c in text)
        {
            char upper = char.ToUpperInvariant(c);
            double size = char.IsLower(c) ? SmallCapsSize : FontSize;
            width += Font.Measure(upper.ToString(), size) + CharacterSpacing;
        }

        return width * HorizontalScale;
    }

    private static int CountGlyphs(string text)
    {
        int count = 0;
        for (int i = 0; i < text.Length; i++)
        {
            if (!char.IsLowSurrogate(text[i]))
                count++;
        }

        return count;
    }
}
