using Quillwright.Model;
using Xunit;

namespace Quillwright.Pdf.Tests;

/// <summary>
/// Everything the renderer reads and does nothing about is said, because a caller that refuses
/// documents with something missing has nothing else to go by.
/// </summary>
public sealed class LossTests
{
    private const string Border = "w:val=\"single\" w:sz=\"8\" w:space=\"4\" w:color=\"FF0000\"";

    private static string Box(string shape = "", string geometry = "rect", string transform = "") =>
        Markup.Paragraph(Markup.Floating(
            100, 200, 150, 60,
            Markup.TextBox(150, 60, Markup.Line("INSIDE"), shape, geometry: geometry, transform: transform)));

    private static string Picture(string crop = "", string effects = "", string shape = "") =>
        Markup.Paragraph(Markup.Floating(100, 200, 150, 60, Markup.Image(150, 60, crop, effects, shape)));

    private static string Table(string table = "", string row = "", string cell = "") =>
        $"<w:tbl><w:tblPr>{table}</w:tblPr><w:tblGrid><w:gridCol w:w=\"4000\"/></w:tblGrid>" +
        $"<w:tr><w:trPr>{row}</w:trPr><w:tc><w:tcPr><w:tcW w:w=\"4000\" w:type=\"dxa\"/>{cell}</w:tcPr>{Markup.Line("CELL")}</w:tc></w:tr></w:tbl>" +
        Markup.Line("AFTER");

    /// <summary>What a section asks for beyond its size and its margins.</summary>
    public static TheoryData<string, PdfExportWarningKind, string, string> Sections => new()
    {
        { "page-borders", PdfExportWarningKind.ContentSkipped, $"<w:pgBorders><w:top {Border}/></w:pgBorders>", "" },
        { "line-numbers", PdfExportWarningKind.ContentSkipped, "<w:lnNumType w:countBy=\"1\"/>", "" },
        { "chapter-numbers", PdfExportWarningKind.ContentSkipped, "<w:pgNumType w:chapStyle=\"1\"/>", "" },
        { "section-alignment", PdfExportWarningKind.LayoutApproximated, "<w:vAlign w:val=\"center\"/>", "" },
        { "document-grid", PdfExportWarningKind.LayoutApproximated, "<w:docGrid w:type=\"lines\" w:linePitch=\"312\"/>", "" },
        { "column-order", PdfExportWarningKind.LayoutApproximated, "<w:cols w:num=\"2\" w:space=\"720\"/><w:bidi/>", "" },
    };

    /// <summary>What a paragraph, its text or a table asks for.</summary>
    public static TheoryData<string, PdfExportWarningKind, string> Blocks => new()
    {
        { "drop-cap", PdfExportWarningKind.LayoutApproximated, Markup.Line("D", "<w:framePr w:dropCap=\"drop\" w:lines=\"3\" w:wrap=\"around\" w:vAnchor=\"text\" w:hAnchor=\"text\"/>") },
        { "frames", PdfExportWarningKind.LayoutApproximated, Markup.Line("F", "<w:framePr w:w=\"2000\" w:hAnchor=\"page\" w:x=\"3000\" w:y=\"3000\"/>") },
        { "mirror-indents", PdfExportWarningKind.LayoutApproximated, Markup.Line("M", "<w:ind w:left=\"720\"/><w:mirrorIndents/>") },
        { "text-alignment", PdfExportWarningKind.LayoutApproximated, Markup.Line("T", "<w:textAlignment w:val=\"top\"/>") },
        { "text-borders", PdfExportWarningKind.ContentSkipped, Markup.Paragraph(Markup.Text("B", $"<w:bdr {Border}/>")) },
        { "emphasis-marks", PdfExportWarningKind.ContentSkipped, Markup.Paragraph(Markup.Text("E", "<w:em w:val=\"dot\"/>")) },
        { "fit-text", PdfExportWarningKind.LayoutApproximated, Markup.Paragraph(Markup.Text("FIT", "<w:fitText w:val=\"2000\" w:id=\"1\"/>")) },
        { "east-asian-layout", PdfExportWarningKind.LayoutApproximated, Markup.Paragraph(Markup.Text("TWO", "<w:eastAsianLayout w:id=\"1\" w:combine=\"1\"/>")) },
        { "text-effects", PdfExportWarningKind.LayoutApproximated, Markup.Paragraph(Markup.Text("O", "<w:outline/>")) },
        { "wavy-underline", PdfExportWarningKind.LayoutApproximated, Markup.Paragraph(Markup.Text("W", "<w:u w:val=\"wave\"/>")) },
        { "shading-pattern", PdfExportWarningKind.LayoutApproximated, Markup.Line("S", "<w:shd w:val=\"diagStripe\" w:color=\"000000\" w:fill=\"FFFFFF\"/>") },
        { "floating-tables", PdfExportWarningKind.LayoutApproximated, Table("<w:tblpPr w:vertAnchor=\"page\" w:horzAnchor=\"page\" w:tblpX=\"3000\" w:tblpY=\"3000\"/>") },
        { "cell-spacing", PdfExportWarningKind.LayoutApproximated, Table("<w:tblCellSpacing w:w=\"100\" w:type=\"dxa\"/>") },
        { "legacy-merge", PdfExportWarningKind.LayoutApproximated, Table(cell: "<w:hMerge w:val=\"restart\"/>") },
        { "fit-text", PdfExportWarningKind.LayoutApproximated, Table(cell: "<w:tcFitText/>") },
        { "deleted-rows", PdfExportWarningKind.LayoutApproximated, Table(row: "<w:del w:id=\"1\" w:author=\"A\" w:date=\"2026-01-01T00:00:00Z\"/>") },
    };

    /// <summary>What the markup of a picture or a shape asks for.</summary>
    public static TheoryData<string, PdfExportWarningKind, string> Drawings => new()
    {
        { "shape-fill", PdfExportWarningKind.ContentSkipped, Box("<a:pattFill prst=\"pct20\"/>") },
        { "shape-geometry", PdfExportWarningKind.LayoutApproximated, Box(geometry: "ellipse") },
        { "drawing-rotation", PdfExportWarningKind.LayoutApproximated, Box(transform: "rot=\"2700000\"") },
        { "drawing-flip", PdfExportWarningKind.LayoutApproximated, Box(transform: "flipH=\"1\"") },
        { "drawing-effects", PdfExportWarningKind.LayoutApproximated, Box("<a:effectLst><a:glow rad=\"100\"/></a:effectLst>") },
        { "picture-crop", PdfExportWarningKind.LayoutApproximated, Picture(crop: "<a:srcRect l=\"25000\"/>") },
        { "drawing-effects", PdfExportWarningKind.LayoutApproximated, Picture(effects: "<a:grayscl/>") },
        { "shape-outline", PdfExportWarningKind.ContentSkipped, Picture(shape: "<a:ln w=\"12700\"><a:solidFill><a:srgbClr val=\"FF0000\"/></a:solidFill></a:ln>") },
    };

    [Theory]
    [MemberData(nameof(Sections))]
    public void WhatASectionLosesIsSaid(string subject, PdfExportWarningKind kind, string setup, string settings) =>
        AssertSaid(Markup.Load(Markup.Line("BODY"), Markup.Page + setup, settings), subject, kind);

    [Theory]
    [MemberData(nameof(Blocks))]
    [MemberData(nameof(Drawings))]
    public void WhatABlockLosesIsSaid(string subject, PdfExportWarningKind kind, string block) =>
        AssertSaid(Markup.Load(block), subject, kind);

    [Fact]
    public void AGutterThatIsNotOnTheLeftIsSaid()
    {
        string page = Markup.Page.Replace("w:gutter=\"0\"", "w:gutter=\"567\"", StringComparison.Ordinal);

        AssertSaid(Markup.Load(Markup.Line("BODY"), page, "<w:gutterAtTop/>"), "gutter", PdfExportWarningKind.LayoutApproximated);
        AssertQuiet(Markup.Load(Markup.Line("BODY"), page));
    }

    [Fact]
    public void AnObjectTheTextOfACellRunsIntoIsSaid()
    {
        string Cell(string wrap) => Table().Replace(
            Markup.Line("CELL"),
            Markup.Paragraph(Markup.Text("CELL") + Markup.Floating(80, 75, 40, 20, Markup.Image(40, 20), wrap)), StringComparison.Ordinal);

        AssertSaid(Markup.Load(Cell(Markup.Square)), "wrap-inside", PdfExportWarningKind.LayoutApproximated);
        AssertQuiet(Markup.Load(Cell("<wp:wrapNone/>")));
    }

    /// <summary>A header makes room for its objects, so it has nothing to say about them.</summary>
    [Fact]
    public void AnObjectTheTextOfAHeaderFlowsRoundIsNotSaid()
    {
        string logo = Markup.Paragraph(Markup.Text("HEAD") + Markup.Floating(72, 36, 60, 30, Markup.Image(60, 30), Markup.Square));

        AssertQuiet(Markup.Load(Markup.Line("BODY"), Markup.PageWith(("default", "header1")), furniture: ("header1", logo)));
    }

    [Theory]
    [InlineData("vertical-objects", "")]
    [InlineData("vertical-decoration", "<w:shd w:val=\"clear\" w:color=\"auto\" w:fill=\"FFFF00\"/>")]
    public void WhatTurnedTextLeavesBehindIsSaid(string subject, string properties)
    {
        string runs = Markup.Text("CELL") +
            (properties.Length == 0 ? Markup.Floating(80, 75, 40, 20, Markup.Image(40, 20)) : "");
        string table = Table(row: "<w:trHeight w:val=\"2000\" w:hRule=\"exact\"/>", cell: "<w:textDirection w:val=\"tbRl\"/>");

        AssertSaid(
            Markup.Load(table.Replace(Markup.Line("CELL"), Markup.Paragraph(runs, properties), StringComparison.Ordinal)),
            subject, PdfExportWarningKind.ContentSkipped);
        AssertQuiet(Markup.Load(table));
    }

    [Fact]
    public void ColumnsLeftUnevenAreSaid()
    {
        string Columns(string blocks) =>
            blocks + Markup.Paragraph("", $"<w:sectPr>{Markup.Page}<w:cols w:num=\"2\" w:space=\"720\"/></w:sectPr>") + Markup.Line("BELOW");
        string section = "<w:type w:val=\"continuous\"/>" + Markup.Page;
        string lines = string.Concat(Enumerable.Range(0, 6).Select(static i => Markup.Line("L" + i)));

        AssertSaid(Markup.Load(Columns(lines + Table()), section), "column-balance", PdfExportWarningKind.LayoutApproximated);
        AssertQuiet(Markup.Load(Columns(lines), section));
    }

    /// <summary>
    /// A paragraph that starts beside an object and ends on the next page is worse off only when
    /// the object reached past the end of the page.
    /// </summary>
    [Theory]
    [InlineData(130, true)]
    [InlineData(40, false)]
    public void LinesKeptNarrowOnTheNextPageAreSaid(double height, bool narrow)
    {
        string image = Markup.Floating(72, 700, 200, height, Markup.Image(200, height), Markup.Square);
        string words = string.Join(' ', Enumerable.Repeat("word", 400));
        WordDocument document = Markup.Load(
            Markup.Line("TOP", "<w:spacing w:after=\"12000\"/>") +
            Markup.Paragraph(image + Markup.Text(words), "<w:widowControl w:val=\"0\"/>"));

        if (narrow)
            AssertSaid(document, "wrap-carried", PdfExportWarningKind.LayoutApproximated);
        else
            AssertQuiet(document);
    }

    [Fact]
    public void ANoteTallerThanAPageIsSaid()
    {
        WordDocument document = Markup.Load(Markup.Line("BODY"));
        document.AddFootnote(
            document.Sections[0].Blocks.OfType<Paragraph>().First(), string.Join(' ', Enumerable.Repeat("evidence", 3000)));

        AssertSaid(document, "line-height", PdfExportWarningKind.LayoutApproximated);
    }

    /// <summary>Without patterns no word is broken, so the limits on breaking them change nothing.</summary>
    [Theory]
    [InlineData("<w:autoHyphenation/><w:hyphenationZone w:val=\"425\"/>", true)]
    [InlineData("<w:autoHyphenation/><w:consecutiveHyphenLimit w:val=\"2\"/>", true)]
    [InlineData("<w:autoHyphenation/><w:consecutiveHyphenLimit w:val=\"0\"/>", false)]
    [InlineData("<w:hyphenationZone w:val=\"425\"/>", false)]
    public void LimitsOnHyphensAreSaid(string settings, bool said)
    {
        var options = new PdfExportOptions();
        options.HyphenationPatterns["en"] = HyphenationPatterns.Parse("1na");

        using Rendered rendered = Rendered.Of(Markup.Load(Markup.Line("BODY"), settings: settings), options);
        using Rendered without = Rendered.Of(Markup.Load(Markup.Line("BODY"), settings: settings));

        Assert.Equal(said, rendered.Diagnostics.Any(static warning => warning.Subject == "hyphenation-limits"));
        Assert.DoesNotContain(without.Diagnostics, static warning => warning.Subject == "hyphenation-limits");
    }

    /// <summary>
    /// What Word writes into every other document without it showing must not be reported, or the
    /// report stops meaning anything.
    /// </summary>
    [Fact]
    public void AnOrdinaryDocumentIsReportedAsComplete()
    {
        string body =
            Markup.Paragraph(
                "<w:proofErr w:type=\"spellStart\"/><w:r><w:lastRenderedPageBreak/><w:t>Plain</w:t></w:r><w:proofErr w:type=\"spellEnd\"/>",
                "<w:mirrorIndents w:val=\"0\"/><w:textAlignment w:val=\"auto\"/>") +
            Markup.Paragraph(Markup.Text("Text", "<w:outline w:val=\"0\"/><w:u w:val=\"single\"/><w:em w:val=\"none\"/><w:bdr w:val=\"nil\"/>")) +
            Markup.Line("Tinted", "<w:shd w:val=\"pct25\" w:color=\"auto\" w:fill=\"auto\"/>") +
            Box("<a:solidFill><a:srgbClr val=\"FFFF00\"/></a:solidFill><a:ln w=\"9525\"><a:solidFill><a:srgbClr val=\"000000\"/></a:solidFill></a:ln><a:effectLst/>") +
            Picture(crop: "<a:srcRect/>") + Table();
        string section = Markup.Page + "<w:pgBorders/><w:cols w:space=\"708\"/><w:docGrid w:linePitch=\"360\"/>";

        AssertQuiet(Markup.Load(body, section));
    }

    private static void AssertSaid(WordDocument document, string subject, PdfExportWarningKind kind)
    {
        using Rendered rendered = Rendered.Of(document);

        PdfExportWarning warning = Assert.Single(rendered.Diagnostics, warning => warning.Subject == subject);
        Assert.Equal(kind, warning.Kind);
        if (kind == PdfExportWarningKind.ContentSkipped)
        {
            Assert.Throws<PdfExportRefusedException>(
                () => PdfExporter.Render(document, new PdfExportOptions { RefuseWhen = PdfExportRefusal.Omissions }));
        }
    }

    private static void AssertQuiet(WordDocument document)
    {
        using Rendered rendered = Rendered.Of(document);
        Assert.DoesNotContain(rendered.Diagnostics, static warning => warning.Kind != PdfExportWarningKind.FontSubstituted);
    }
}
