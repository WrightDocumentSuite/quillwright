using Inkwright.Annotations;
using Quillwright.Model;
using Quillwright.Primitives;
using Xunit;

namespace Quillwright.Pdf.Tests;

/// <summary>
/// Headers and footers laid out the way the body is: what floats in them, what they are inherited
/// from, and how much of the page they take. The expected places are Word's own.
/// </summary>
public sealed class HeaderLayoutTests
{
    private const string FloatingLogo = "HEADLOGO";

    private const string List =
        "<w:abstractNum w:abstractNumId=\"0\"><w:lvl w:ilvl=\"0\"><w:start w:val=\"1\"/><w:numFmt w:val=\"decimal\"/><w:lvlText w:val=\"%1)\"/>" +
        "<w:lvlJc w:val=\"left\"/><w:pPr><w:ind w:left=\"720\" w:hanging=\"360\"/></w:pPr></w:lvl></w:abstractNum>" +
        "<w:num w:numId=\"1\"><w:abstractNumId w:val=\"0\"/></w:num>";

    private const string Item = "<w:numPr><w:ilvl w:val=\"0\"/><w:numId w:val=\"1\"/></w:numPr>";

    private static double FromTop(double baseline) => Length.FromTwips(16838).Points - baseline;

    private static string Logo(double x, double width, double height, string wrap) =>
        Markup.Floating(x, 0, width, height, Markup.Image(width, height), wrap, "margin", "paragraph");

    [Fact]
    public void EverySlotIsInheritedOnItsOwn()
    {
        const string TitlePage = "<w:titlePg/>";
        string Section(string text, string references) =>
            $"<w:p><w:pPr><w:sectPr>{references}{TitlePage}</w:sectPr></w:pPr>{Markup.Text(text)}</w:p>";

        WordDocument document = Markup.Load(
            Section("S1", Markup.PageWith(("default", "header1"), ("first", "header2"), ("even", "header3"))) +
            Markup.Line("S2A") + Markup.PageBreak + Markup.Line("S2B") + Markup.PageBreak +
            Section("S2C", Markup.PageWith(("default", "header4"))) + Markup.Line("S3"),
            Markup.PageWith(("first", "header5")) + TitlePage,
            "<w:evenAndOddHeaders/>",
            furniture:
            [
                ("header1", Markup.Line("DEFAULTONE")), ("header2", Markup.Line("FIRSTONE")), ("header3", Markup.Line("EVENONE")),
                ("header4", Markup.Line("DEFAULTTWO")), ("header5", Markup.Line("FIRSTTHREE")),
            ]);

        using Rendered rendered = Rendered.Of(document);

        string[] expected = ["FIRSTONE", "FIRSTONE", "DEFAULTTWO", "EVENONE", "FIRSTTHREE"];
        Assert.Equal(expected, Enumerable.Range(0, rendered.PageCount).Select(page => rendered.Lines(page)[0]));
    }

    [Fact]
    public void ASlotDefinedNowhereLeavesThePageWithoutAHeader()
    {
        WordDocument document = Markup.Load(
            Markup.Line("ONE") + Markup.PageBreak + Markup.Line("TWO") + Markup.PageBreak + Markup.Line("THREE"),
            Markup.PageWith(("default", "header1")) + "<w:titlePg/>",
            "<w:evenAndOddHeaders/>",
            furniture: [("header1", Markup.Line("RUNNING"))]);

        using Rendered rendered = Rendered.Of(document);

        Assert.DoesNotContain("RUNNING", rendered.Text(0), StringComparison.Ordinal);
        Assert.DoesNotContain("RUNNING", rendered.Text(1), StringComparison.Ordinal);
        Assert.Contains("RUNNING", rendered.Text(2), StringComparison.Ordinal);
    }

    [Fact]
    public void ATallHeaderPushesDownOnlyThePageItIsOn()
    {
        WordDocument document = Markup.Load(
            Markup.Line("ONE") + Markup.PageBreak + Markup.Line("TWO") + Markup.Line("REST"),
            Markup.PageWith(("default", "header1"), ("first", "header2")) + "<w:titlePg/>",
            furniture:
            [
                ("header1", Markup.Line("SHORT")),
                ("header2", string.Concat(Enumerable.Range(0, 12).Select(static i => Markup.Line("TALL" + i)))),
            ]);

        using Rendered rendered = Rendered.Of(document);

        Assert.True(rendered.Find("ONE").Baseline < rendered.Find("TALL11").Baseline, "the body ran into the header");
        Assert.True(FromTop(rendered.Find("ONE").Baseline) > 120, "the tall header did not push the body down");
        Assert.True(FromTop(rendered.Find("TWO", 1).Baseline) < 95, "the second page made room for the first page's header");
    }

    [Fact]
    public void TextFlowsRoundALogoInTheHeaderAndInTheBody()
    {
        WordDocument document = Markup.Load(
            Markup.Line("BODYONE"),
            Markup.PageWith(("default", "header1")),
            furniture: [("header1", Markup.Paragraph(Logo(0, 100, 80, Markup.Square) + Markup.Text(FloatingLogo)))]);

        using Rendered rendered = Rendered.Of(document);

        Assert.Equal(172, rendered.Find(FloatingLogo).Left, 0.5);
        Assert.Equal(172, rendered.Find("BODYONE").Left, 0.5);
    }

    [Fact]
    public void ALogoWithTextAboveAndBelowPushesTheHeaderAndTheBodyDown()
    {
        WordDocument document = Markup.Load(
            Markup.Line("BODYONE"),
            Markup.PageWith(("default", "header1")),
            furniture: [("header1", Markup.Paragraph(Logo(0, 100, 80, "<wp:wrapTopAndBottom/>") + Markup.Text(FloatingLogo)))]);

        using Rendered rendered = Rendered.Of(document);

        // The header starts at 35.4 points and the logo is 80 tall.
        Assert.True(FromTop(rendered.Find(FloatingLogo).Baseline) > 115.4);
        Assert.True(rendered.Find("BODYONE").Baseline < rendered.Find(FloatingLogo).Baseline);
    }

    [Fact]
    public void AListInTheHeaderCountsByItselfOnEveryPage()
    {
        WordDocument document = Markup.Load(
            Markup.Line("BODYA", Item) + Markup.PageBreak + Markup.Line("BODYB", Item),
            Markup.PageWith(("default", "header1")),
            numbering: List,
            furniture: [("header1", Markup.Line("HEADA", Item) + Markup.Line("HEADB", Item))]);

        using Rendered rendered = Rendered.Of(document);

        static string Packed(Rendered from, int page) => string.Concat(from.Lines(page)).Replace(" ", "", StringComparison.Ordinal);
        Assert.Equal("1)HEADA2)HEADB1)BODYA", Packed(rendered, 0));
        Assert.Equal("1)HEADA2)HEADB2)BODYB", Packed(rendered, 1));
    }

    [Fact]
    public void ALinkInTheHeaderCanBeClicked()
    {
        WordDocument document = Markup.Load(
            Markup.Line("BODY"),
            Markup.PageWith(("default", "header1")),
            furniture: [("header1", Markup.Paragraph($"<w:hyperlink r:id=\"site\">{Markup.Text("SITE")}</w:hyperlink>"))]);

        using Rendered rendered = Rendered.Of(document);

        var link = Assert.IsType<PdfLinkAnnotation>(Assert.Single(rendered.Document.Pages[0].Annotations));
        Assert.Equal("https://example.org/", link.Uri);
    }

    [Fact]
    public void AContentControlInTheFooterIsPrinted()
    {
        WordDocument document = Markup.Load(
            Markup.Line("BODY"),
            Markup.PageWith(("default", "footer1")),
            furniture: [("footer1", $"<w:sdt><w:sdtContent>{Markup.Paragraph(Markup.Text("PAGE") + Markup.BareField("PAGE"))}</w:sdtContent></w:sdt>")]);

        using Rendered rendered = Rendered.Of(document);

        Assert.Contains("PAGE1", rendered.Text().Replace(" ", "", StringComparison.Ordinal), StringComparison.Ordinal);
    }

    [Fact]
    public void ATableInTheHeaderPushesTheBodyDown()
    {
        string cell = "<w:tc><w:tcPr><w:tcW w:w=\"4000\" w:type=\"dxa\"/></w:tcPr>" + string.Concat(Enumerable.Repeat(Markup.Line("CELL"), 8)) + "</w:tc>";
        WordDocument document = Markup.Load(
            Markup.Line("BODY"),
            Markup.PageWith(("default", "header1")),
            furniture: [("header1", $"<w:tbl><w:tblPr/><w:tblGrid><w:gridCol w:w=\"4000\"/></w:tblGrid><w:tr>{cell}</w:tr></w:tbl>{Markup.Line("AFTER")}")]);

        using Rendered rendered = Rendered.Of(document);

        Assert.True(rendered.Find("BODY").Baseline < rendered.Find("AFTER").Baseline);
        Assert.True(rendered.Find("AFTER").Baseline < rendered.Letters().Where(static letter => letter.Text == "C").Min(static letter => letter.Origin.Y));
    }

    /// <summary>
    /// The room between two paragraphs is the larger of what each asks for. Contextual spacing gives
    /// up the share of the paragraph that states it, and only what the other adds to it is left.
    /// </summary>
    [Theory]
    [InlineData(10, false, 15, false, 15)]
    [InlineData(20, false, 5, false, 20)]
    [InlineData(10, true, 10, false, 0)]
    [InlineData(10, true, 15, false, 5)]
    [InlineData(15, true, 10, false, 0)]
    [InlineData(10, false, 15, true, 10)]
    [InlineData(10, true, 15, true, 0)]
    public void ParagraphsOfAHeaderShareTheRoomBetweenThem(double after, bool upper, double before, bool lower, double expected)
    {
        static string Spacing(double above, double below, bool contextual) =>
            $"<w:spacing w:before=\"{above * 20}\" w:after=\"{below * 20}\"/>" + (contextual ? "<w:contextualSpacing/>" : "");

        double Distance(string first, string second)
        {
            using Rendered rendered = Rendered.Of(Markup.Load(
                Markup.Line("BODY"),
                Markup.PageWith(("default", "header1")),
                furniture: [("header1", Markup.Line("UPPER", first) + Markup.Line("LOWER", second))]));
            return rendered.Find("UPPER").Baseline - rendered.Find("LOWER").Baseline;
        }

        double tight = Distance("", "");
        Assert.Equal(expected, Distance(Spacing(0, after, upper), Spacing(before, 0, lower)) - tight, 0.1);
    }

    [Fact]
    public void MirroredMarginsSwapOnEvenPages()
    {
        const string Uneven =
            "<w:pgSz w:w=\"11906\" w:h=\"16838\"/>" +
            "<w:pgMar w:top=\"1440\" w:right=\"720\" w:bottom=\"1440\" w:left=\"2880\" w:header=\"708\" w:footer=\"708\" w:gutter=\"0\"/>";
        WordDocument document = Markup.Load(
            Markup.Line("ONE") + Markup.PageBreak + Markup.Line("TWO"),
            "<w:headerReference w:type=\"default\" r:id=\"header1\"/>" + Uneven,
            "<w:mirrorMargins/>",
            furniture: [("header1", Markup.Line("HEAD"))]);

        Assert.True(document.Settings.MirrorMargins);
        using Rendered rendered = Rendered.Of(document);

        Assert.Equal(144, rendered.Find("ONE").Left, 0.1);
        Assert.Equal(144, rendered.Find("HEAD").Left, 0.1);
        Assert.Equal(36, rendered.Find("TWO", 1).Left, 0.1);
        Assert.Equal(36, rendered.Find("HEAD", 1).Left, 0.1);
    }

    [Fact]
    public void WhatAHeaderDrawsStaysOutOfTheStructureOfATaggedFile()
    {
        string table = "<w:tbl><w:tblPr/><w:tblGrid><w:gridCol w:w=\"4000\"/></w:tblGrid><w:tr><w:tc><w:tcPr/>" + Markup.Line("CELL") + "</w:tc></w:tr></w:tbl>";
        WordDocument document = Markup.Load(
            Markup.Line("BODY"),
            Markup.PageWith(("default", "header1")),
            furniture:
            [
                ("header1", table + Markup.Paragraph(
                    Logo(0, 60, 20, Markup.Square) + $"<w:hyperlink r:id=\"site\">{Markup.Text("SITE")}</w:hyperlink>")),
            ]);

        using Rendered rendered = Rendered.Of(document, new PdfExportOptions { Tagged = true, Language = "en" });

        List<string> tags = [];
        Collect(rendered.Document.Structure);
        Assert.DoesNotContain("Table", tags);
        Assert.DoesNotContain("Figure", tags);
        Assert.Single(tags, static tag => tag == "P");

        void Collect(IReadOnlyList<Inkwright.Tagging.PdfStructureNode> nodes)
        {
            foreach (Inkwright.Tagging.PdfStructureNode node in nodes)
            {
                tags.Add(node.Tag);
                Collect(node.Children);
            }
        }
    }
}
