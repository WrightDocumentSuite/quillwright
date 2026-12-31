using System.Globalization;
using System.Text;
using Inkwright;
using Inkwright.Fonts;
using Quillwright.Pdf.Fonts;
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
    /// <summary>The font to draw with, and the ones that help it out.</summary>
    public required TextFace Face { get; init; }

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
    /// The text as it is drawn: capitals where the style asks for them, cut wherever the font or the
    /// size changes. Nobody would miss what is replaced on the way, such as the hyphen that does not
    /// break by a plain one or a mark that only steers the layout by nothing.
    /// </summary>
    /// <param name="text">The text as the document holds it.</param>
    public IReadOnlyList<StyledPiece> Pieces(string text)
    {
        if (text.Length == 0)
            return [];

        if (!SmallCaps)
            return [.. Sized(Caps ? text.ToUpperInvariant() : text, FontSize)];

        // Small capitals draw the lower-case letters as capitals of a smaller size.
        List<StyledPiece> pieces = [];
        int start = 0;
        bool small = false;
        for (int i = 0; i < text.Length;)
        {
            _ = Rune.DecodeFromUtf16(text.AsSpan(i), out Rune rune, out int length);

            // An accent belongs to the letter before it, whatever size that has.
            bool next = Rune.IsLower(rune) || (small && Rune.GetUnicodeCategory(rune) is
                UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark or UnicodeCategory.EnclosingMark);
            if (next != small)
            {
                Close(i);
                (start, small) = (i, next);
            }

            i += length;
        }

        Close(text.Length);
        return pieces;

        void Close(int end)
        {
            if (end > start)
                pieces.AddRange(Sized(text[start..end].ToUpperInvariant(), small ? SmallCapsSize : FontSize));
        }
    }

    /// <summary>The width of a string in points, spacing and scaling included.</summary>
    /// <param name="text">The text to measure.</param>
    public double Measure(ReadOnlySpan<char> text)
    {
        double width = 0;
        foreach (StyledPiece piece in Pieces(text.ToString()))
            width += Measure(piece);

        return width;
    }

    /// <summary>The width of one piece in points, spacing and scaling included.</summary>
    /// <param name="piece">A piece of the text of this style.</param>
    public double Measure(StyledPiece piece) =>
        (piece.Font.Measure(piece.Text, piece.Size) + (CharacterSpacing * piece.Font.CountCodes(piece.Text))) * HorizontalScale;

    /// <summary>The size small capitals are drawn at, which Word sets to four fifths of the text.</summary>
    public double SmallCapsSize => FontSize * 0.8;

    private IEnumerable<StyledPiece> Sized(string text, double size) =>
        Face.Pieces(text).Select(piece => new StyledPiece(piece.Font, size, piece.Text));
}

/// <summary>A stretch of text drawn with one font at one size.</summary>
/// <param name="Font">The font.</param>
/// <param name="Size">The size in points.</param>
/// <param name="Text">The characters to show.</param>
internal readonly record struct StyledPiece(PdfFont Font, double Size, string Text);
