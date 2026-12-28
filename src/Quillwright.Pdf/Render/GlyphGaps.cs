using System.Globalization;
using System.Text;
using Inkwright.Fonts;

namespace Quillwright.Pdf.Render;

/// <summary>
/// The characters the text drew and its font did not have.
/// </summary>
/// <remarks>
/// A font answers a character it lacks with an empty box, and the page then looks finished while a
/// word on it cannot be read. Word finds another font for such a character; this renderer does not,
/// so it says which characters they were. They are gathered over the whole render because one line
/// naming all of them is worth more than one line naming the first.
/// </remarks>
internal sealed class GlyphGaps
{
    /// <summary>How many characters a warning spells out before it only counts them.</summary>
    private const int Shown = 8;

    private readonly Dictionary<PdfFont, Coverage> _fonts = [];

    /// <summary>Notes what is missing from a piece of text about to be drawn.</summary>
    /// <param name="font">The font it is drawn with.</param>
    /// <param name="text">The characters, after the ones with a stand-in have been replaced.</param>
    public void Note(PdfFont font, string text)
    {
        if (!_fonts.TryGetValue(font, out Coverage? coverage))
            _fonts[font] = coverage = new Coverage(CoversAscii(font));

        // Almost all text is letters every text font has, and those need no second look.
        int start = coverage.Ascii ? text.AsSpan().IndexOfAnyExceptInRange(' ', '~') : 0;
        if (start < 0)
            return;

        for (int i = start; i < text.Length; i++)
        {
            int codePoint = char.IsHighSurrogate(text[i]) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1])
                ? char.ConvertToUtf32(text[i], text[++i])
                : text[i];

            if (coverage.Seen.Add(codePoint) && IsVisible(codePoint) && !font.Supports(codePoint))
                coverage.Missing.Add(codePoint);
        }
    }

    /// <summary>Says what was missing, one warning for each font.</summary>
    /// <param name="diagnostics">Where to say it.</param>
    public void Report(PdfExportDiagnostics diagnostics)
    {
        foreach ((PdfFont font, Coverage coverage) in _fonts)
        {
            if (coverage.Missing.Count == 0)
                continue;

            var message = new StringBuilder()
                .Append(CultureInfo.InvariantCulture, $"The font '{font.BaseFont}' has no glyph for {coverage.Missing.Count} ")
                .Append(coverage.Missing.Count == 1 ? "character of the text, which prints as an empty box: "
                    : "characters of the text, which print as empty boxes: ")
                .AppendJoin(", ", coverage.Missing.Take(Shown).Select(Name));

            if (coverage.Missing.Count > Shown)
                message.Append(", \u2026");

            diagnostics.Add(PdfExportWarningKind.ContentSkipped, message.Append('.').ToString(), font.BaseFont);
        }
    }

    private static string Name(int codePoint) =>
        string.Create(CultureInfo.InvariantCulture, $"U+{codePoint:X4}");

    private static bool CoversAscii(PdfFont font)
    {
        for (int c = '!'; c <= '~'; c++)
        {
            if (!font.Supports(c))
                return false;
        }

        return true;
    }

    /// <summary>Whether a character is one a reader would look for on the page.</summary>
    private static bool IsVisible(int codePoint) =>
        codePoint is not (>= 0xFE00 and <= 0xFE0F) and not (>= 0xE0100 and <= 0xE01EF) &&
        CharUnicodeInfo.GetUnicodeCategory(codePoint) is not (
            UnicodeCategory.Control or
            UnicodeCategory.Format or
            UnicodeCategory.SpaceSeparator or
            UnicodeCategory.LineSeparator or
            UnicodeCategory.ParagraphSeparator);

    private sealed class Coverage(bool ascii)
    {
        public bool Ascii { get; } = ascii;

        public HashSet<int> Seen { get; } = [];

        public SortedSet<int> Missing { get; } = [];
    }
}
