using Inkwright;
using Inkwright.Fonts;
using Inkwright.Text;
using Quillwright.Pdf.Fonts;
using Quillwright.Styles;
using Xunit;

namespace Quillwright.Pdf.Tests;

/// <summary>
/// What becomes of a character the text's font does not have. Word takes it from another font, so the
/// page has to as well, and the line has to break and stretch as if that had always been the plan.
/// </summary>
public sealed class FontFallbackTests : IDisposable
{
    private const string Latin = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789 .,:;-";
    private const string Body = "<w:rFonts w:ascii=\"Body\" w:hAnsi=\"Body\"/>";
    private const string Emoji = "Segoe UI Emoji";

    private readonly TestFont _fonts = new();
    private readonly PdfExportOptions _options = new();

    /// <summary>Arial is what a paragraph's mark is set in here, and a machine without it would have that to report.</summary>
    public FontFallbackTests() => _fonts
        .Install(_options, "Body", Latin + "\u00A0")
        .Install(_options, "Arial", Latin)
        .Install(_options, Emoji, Latin + "😀👍", width: 1200);

    public void Dispose() => _fonts.Dispose();

    /// <summary>Letters of the body font are 6.6 points wide at eleven points, and an emoji twice that.</summary>
    [Theory]
    [InlineData("", 1, 0, 1)]
    [InlineData("<w:caps/>", 1, 0, 1)]
    [InlineData("<w:smallCaps/>", 0.8, 0, 1)]
    [InlineData("<w:spacing w:val=\"40\"/>", 1, 2, 1)]
    [InlineData("<w:w w:val=\"150\"/>", 1, 0, 1.5)]
    public void AnEmojiIsDrawnWithTheFontThatHasItAndTheTextGoesOnBehindIt(
        string properties, double small, double spacing, double scale)
    {
        using Rendered rendered = Render(Line("ab😀👍cd", Body + properties));

        IReadOnlyList<PdfLetter> letters = rendered.Letters();
        Assert.Equal(["Body", "Body", "SegoeUIEmoji", "SegoeUIEmoji", "Body", "Body"], letters.Select(Family));
        Assert.True(rendered.Diagnostics.IsEmpty, rendered.Diagnostics.ToString());

        double letter = ((6.6 * small) + spacing) * scale, emoji = (13.2 + spacing) * scale;
        Assert.Equal(
            new[] { letter, letter, emoji, emoji, letter },
            letters.Zip(letters.Skip(1), (left, right) => right.Origin.X - left.Origin.X),
            (expected, actual) => Math.Abs(expected - actual) < 0.02);
    }

    /// <summary>What Word writes for SimSun in bold: the outline drawn as well, 1/35 of the size wide.</summary>
    [Theory]
    [InlineData("", false, false)]
    [InlineData("<w:b/>", true, false)]
    [InlineData("<w:i/>", false, true)]
    [InlineData("<w:b/><w:i/>", true, true)]
    public void AFontWithoutABoldOrItalicFaceIsMadeToLookIt(string properties, bool bold, bool italic)
    {
        using Rendered rendered = Render(Line("Plain", Body + properties + "<w:sz w:val=\"28\"/>"));

        Assert.Equal(bold, rendered.Content().Contains("0.4 w", StringComparison.Ordinal));
        Assert.Equal(bold, rendered.Content().Contains("2 Tr", StringComparison.Ordinal));
        Assert.Equal(italic, rendered.Content().Contains("1 0 0.333333 1 ", StringComparison.Ordinal));
        Assert.Equal("Plain", rendered.Text().Trim());
    }

    [Theory]
    [InlineData("Body Bold", "<w:b/>")]
    [InlineData("Body Italic", "<w:i/>")]
    [InlineData("Body Bold Italic", "<w:b/><w:i/>")]
    public void AFontThatHasTheFaceIsDrawnAsItIs(string face, string properties)
    {
        _fonts.Install(_options, face, Latin);

        using Rendered rendered = Render(Line("Plain", Body + properties));

        Assert.DoesNotContain("Tr", rendered.Content(), StringComparison.Ordinal);
        Assert.DoesNotContain("0.333333", rendered.Content(), StringComparison.Ordinal);
    }

    /// <summary>The emoji font has one face, so the emoji alone is slanted, and nothing moves for it.</summary>
    [Theory]
    [InlineData("", 1, 0, 1)]
    [InlineData("<w:smallCaps/>", 0.8, 0, 1)]
    [InlineData("<w:spacing w:val=\"40\"/>", 1, 2, 1)]
    [InlineData("<w:w w:val=\"150\"/>", 1, 0, 1.5)]
    public void OnlyThePiecesThatNeedItAreImitated(string properties, double small, double spacing, double scale)
    {
        _fonts.Install(_options, "Body Bold Italic", Latin);

        using Rendered rendered = Render(Line("ab😀👍cd", Body + "<w:b/><w:i/>" + properties));

        string[] drawing =
        [
            .. rendered.Content().Split('\n').Where(line => line.EndsWith("Tr", StringComparison.Ordinal) || line.EndsWith("Tm", StringComparison.Ordinal))
                .Select(line => line.StartsWith("1 0 0.333333 1 ", StringComparison.Ordinal) ? "slant" : line.StartsWith("1 0 0 1 ", StringComparison.Ordinal) ? "upright" : line),
        ];
        Assert.Equal(["upright", "slant", "2 Tr", "upright", "0 Tr"], drawing);

        double letter = ((6.6 * small) + spacing) * scale, emoji = (13.2 + spacing) * scale;
        IReadOnlyList<PdfLetter> letters = rendered.Letters();
        Assert.Equal(
            new[] { letter, letter, emoji, emoji, letter },
            letters.Zip(letters.Skip(1), (left, right) => right.Origin.X - left.Origin.X),
            (expected, actual) => Math.Abs(expected - actual) < 0.02);
    }

    /// <summary>The last word of a justified line ends at the margin, whatever was drawn before it.</summary>
    [Theory]
    [InlineData("")]
    [InlineData("<w:smallCaps/>")]
    [InlineData("<w:i/>")]
    public void AJustifiedLineReachesTheMarginAroundAnEmoji(string properties)
    {
        _fonts.Install(_options, "Body Italic", Latin);
        string text = string.Concat(Enumerable.Repeat("words and 😀 more ", 12));

        using Rendered rendered = Render(Markup.Paragraph(Markup.Text(text, Body + properties), "<w:jc w:val=\"both\"/>"));

        double[] ends =
        [
            .. rendered.Letters().Where(letter => letter.Text != " ").GroupBy(letter => Math.Round(letter.Origin.Y))
                .OrderByDescending(line => line.Key).SkipLast(1).Select(line => line.Max(End)),
        ];

        Assert.True(ends.Length >= 2);
        Assert.All(ends, end => Assert.Equal(523.3, end, 0.5));

        static double End(PdfLetter letter) => letter.Origin.X + letter.Width;
    }

    [Fact]
    public void AnAccentIsAsSmallAsItsLetter()
    {
        _fonts.Install(_options, "Accents", Latin + "\u0301");

        using Rendered rendered = Render(Line("Ae\u0301e", Body.Replace("Body", "Accents", StringComparison.Ordinal) + "<w:smallCaps/>"));

        Assert.Equal([11, 8.8, 8.8, 8.8], rendered.Letters().Select(letter => Math.Round(letter.FontSize, 2)));
    }

    [Fact]
    public void TheFamiliesAreTriedFromTheClosestToTheMostGeneral()
    {
        _fonts.Install(_options, "Georgia", Latin)
            .Install(_options, "Gelasio", Latin + "Ж")
            .Install(_options, "House", Latin + "Ж漢")
            .Install(_options, "Mincho", Latin + "Ж漢字")
            .Install(_options, "Arial", Latin + "Ж漢字");
        _options.FallbackFontFamily = "House";

        using Rendered rendered = Render(Line(
            "aЖ漢字", "<w:rFonts w:ascii=\"Georgia\" w:hAnsi=\"Georgia\" w:eastAsia=\"Mincho\"/>"));

        // The table of look-alikes, the caller's fallback, the font the run names for East Asian text.
        Assert.Equal(["Georgia", "Gelasio", "House", "Mincho"], rendered.Letters().Select(Family));
    }

    [Fact]
    public void WhatShowsNothingLeavesNothing()
    {
        using Rendered rendered = Render(Line("a\u2011b\u200Bc\uFE0F", Body) + Line("\u200E\u200B", Body));

        Assert.Equal("a-bc", string.Concat(rendered.Letters().Select(letter => letter.Text)));
        Assert.True(rendered.Diagnostics.IsEmpty, rendered.Diagnostics.ToString());
    }

    [Fact]
    public void OnlyWhatNoFontHasIsReported()
    {
        using Rendered rendered = Render(Line("a😀\uE123", Body));

        PdfExportWarning warning = Assert.Single(rendered.Diagnostics);
        Assert.Equal(PdfExportWarningKind.ContentSkipped, warning.Kind);
        Assert.Equal("Body", warning.Subject);
        Assert.Equal(
            "No available font has a glyph for 1 character of the text in 'Body', which prints as an empty box: U+E123.",
            warning.Message);
    }

    [Fact]
    public void ASymbolFontDrawsItsSignsForTheLettersTheyAreTypedWith()
    {
        _fonts.Install(_options, "Wingdings", "\uF020\uF06C\uF0FC", symbols: true);

        using Rendered rendered = Render(Line("l \uF0FC", "<w:rFonts w:ascii=\"Wingdings\" w:hAnsi=\"Wingdings\"/>"));

        Assert.Equal(["Wingdings", "Wingdings", "Wingdings"], rendered.Letters().Select(Family));
        Assert.True(rendered.Diagnostics.IsEmpty, rendered.Diagnostics.ToString());
    }

    /// <summary>
    /// A document names the signs of Symbol by the codes of the installed font, and the built-in one,
    /// which stands in for it on a server, has them under others.
    /// </summary>
    [Fact]
    public void TheBuiltInSymbolFontKnowsTheCodesOfTheInstalledOne()
    {
        using var pdf = PdfDocument.Create();
        PdfFont symbol = pdf.Fonts.Standard(Standard14Font.Symbol);
        var face = new TextFace(symbol, new PdfFontFallback(pdf), []);

        Assert.Equal([new PdfTextPiece(symbol, "\u00B7 a")], face.Pieces("\uF0B7 \uF061"));
    }

    /// <summary>Justification has counted the plain spaces, so a blank that becomes one would push the line out.</summary>
    [Fact]
    public void ABlankTheFontLacksDoesNotBecomeAPlainSpace()
    {
        using var pdf = PdfDocument.Create();
        TextFace face = new FontMap(pdf, _options, new PdfExportDiagnostics()).Resolve(RunFormat.Default with { FontAscii = "Body" });

        Assert.Equal([new PdfTextPiece(face.Font, "5\u00A0km a b")], face.Pieces("5\u202Fkm a b"));
    }

    [Theory]
    [InlineData("Calibri")]
    [InlineData("Arial")]
    [InlineData("Times New Roman")]
    public void TheFontsOfWindowsNeedNoOptions(string family)
    {
        const string Text = "Готово 😀 ✓";
        Assert.SkipWhen(SystemFonts.Find(family) is null || SystemFonts.Find(Emoji) is null, $"{family} or {Emoji} is not installed.");

        using Rendered rendered = Rendered.Of(Markup.Load(Line(Text, $"<w:rFonts w:ascii=\"{family}\" w:hAnsi=\"{family}\" w:cs=\"{family}\"/>")));

        Assert.Equal(Text, string.Concat(rendered.Letters().Select(letter => letter.Text)));
        Assert.True(rendered.Diagnostics.IsEmpty, rendered.Diagnostics.ToString());
    }

    private static string Line(string text, string properties) => Markup.Paragraph(Markup.Text(text, properties));

    private Rendered Render(string body) => Rendered.Of(Markup.Load(body), _options);

    private static string Family(PdfLetter letter) => letter.FontName[(letter.FontName.IndexOf('+', StringComparison.Ordinal) + 1)..];
}
