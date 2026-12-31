using System.Buffers;
using System.Text;
using Inkwright.Fonts;

namespace Quillwright.Pdf.Fonts;

/// <summary>
/// The font text is set in, together with the fonts that draw what it lacks: an emoji in Calibri
/// comes from an emoji font, as it does in Word. Measuring and drawing both cut the text here, so
/// a line breaks where the letters that get printed run out of room.
/// </summary>
internal sealed class TextFace
{
    /// <summary>The blanks other than the plain space, narrow, wide and of the letter's own height.</summary>
    private static readonly SearchValues<char> Blanks = SearchValues.Create(
        "\u1680\u2000\u2001\u2002\u2003\u2004\u2005\u2006\u2007\u2008\u2009\u200A\u202F\u205F\u3000");

    private readonly PdfFontFallback _fallback;
    private readonly IReadOnlyList<string> _lookAlikes;
    private readonly bool _coversAscii;
    private readonly bool _hasNoBreakSpace;

    /// <param name="font">The font the text is set in.</param>
    /// <param name="fallback">Where the other fonts come from, one for the whole document.</param>
    /// <param name="lookAlikes">
    /// The families to try first. The same list for the same family: what was found is kept by it.
    /// </param>
    internal TextFace(PdfFont font, PdfFontFallback fallback, IReadOnlyList<string> lookAlikes)
    {
        Font = font;
        _fallback = fallback;
        _lookAlikes = lookAlikes;
        _coversAscii = Enumerable.Range(' ', '~' - ' ' + 1).All(font.Supports);
        _hasNoBreakSpace = font.Supports('\u00A0');
    }

    /// <summary>The font the text is set in, which decides how tall its lines are.</summary>
    public PdfFont Font { get; }

    /// <summary>Whether the text is to look bold.</summary>
    public bool Bold { get; init; }

    /// <summary>Whether the text is to look slanted.</summary>
    public bool Italic { get; init; }

    /// <summary>
    /// Whether a font has to be thickened, and whether it has to be slanted, to look as the text asks.
    /// SimSun and MS Gothic have no bold face, Tahoma has no italic one, and Word imitates them.
    /// </summary>
    /// <param name="font">The font of a piece of the text.</param>
    public (bool Bold, bool Italic) Imitate(PdfFont font)
    {
        if (!(Bold || Italic) || font is not EmbeddedTrueTypeFont { Program: { } program })
            return (false, false);

        string name = program.PostScriptName;
        return (
            Bold && program.Weight < 600 && !Says("Bold") && !Says("Black") && !Says("Heavy"),
            Italic && program.ItalicAngle == 0 && !Says("Italic") && !Says("Oblique"));

        bool Says(string style) => name.Contains(style, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>The text cut into pieces of one font each. There are none when it shows nothing.</summary>
    /// <param name="text">The text to draw.</param>
    public IReadOnlyList<PdfTextPiece> Pieces(string text)
    {
        // Almost all text is letters every text font has, and those need no second look.
        if (_coversAscii && !text.AsSpan().ContainsAnyExceptInRange(' ', '~'))
            return [new PdfTextPiece(Font, text)];

        return _fallback.Split(Font, Prepared(text), _lookAlikes);
    }

    /// <summary>
    /// The text with the two things only this renderer knows put right. A blank the font lacks is
    /// the no-break space rather than the plain one, because justification stretches plain spaces and
    /// has counted them already. And the built-in Symbol font has its signs under plain codes, where a
    /// document names the ones of the installed Symbol, U+F020 to U+F0FF.
    /// </summary>
    private string Prepared(string text)
    {
        bool builtInSymbol = Font is Standard14PdfFont { Metrics.Name: "Symbol" };
        if (!builtInSymbol && (!_hasNoBreakSpace || text.AsSpan().IndexOfAny(Blanks) < 0))
            return text;

        var prepared = new StringBuilder(text.Length);
        foreach (char c in text)
        {
            prepared.Append(
                builtInSymbol && c is >= '\uF020' and <= '\uF0FF' ? (char)(c - 0xF000) :
                _hasNoBreakSpace && Blanks.Contains(c) && !Font.Supports(c) ? '\u00A0' : c);
        }

        return prepared.ToString();
    }
}
