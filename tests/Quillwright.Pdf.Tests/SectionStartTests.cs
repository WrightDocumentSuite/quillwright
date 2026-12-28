using Quillwright.Model;
using Xunit;

namespace Quillwright.Pdf.Tests;

/// <summary>
/// Where a section begins, for documents as Word writes them: the kind of break is stated by the
/// section it opens, and what a section brings to a page that is already open is only its side
/// margins and its columns. Every expectation here was measured on Word's own output.
/// </summary>
public sealed class SectionStartTests
{
    private const string Continuous = "<w:type w:val=\"continuous\"/>";
    private const string Even = "<w:type w:val=\"evenPage\"/>";
    private const string Odd = "<w:type w:val=\"oddPage\"/>";
    private const string NextColumn = "<w:type w:val=\"nextColumn\"/>";
    private const string TwoColumns = "<w:cols w:num=\"2\" w:space=\"720\"/>";

    private static readonly string PageNumber = Markup.Paragraph(Markup.BareField("PAGE"));

    /// <summary>The end of a section: a paragraph that carries its properties.</summary>
    private static string End(string section) => Markup.Paragraph("", $"<w:sectPr>{section}</w:sectPr>");

    [Fact]
    public void ASectionStartsTheWayItsOwnPropertiesSay()
    {
        string first = Markup.Line("ONE") + End(Markup.Page) + Markup.Line("TWO");
        using Rendered joined = Rendered.Of(Markup.Load(first, Continuous + Markup.Page));
        using Rendered parted = Rendered.Of(Markup.Load(
            Markup.Line("ONE") + End(Continuous + Markup.Page) + Markup.Line("TWO")));

        Assert.Equal(1, joined.PageCount);
        Assert.Equal(2, parted.PageCount);
    }

    [Fact]
    public void AContinuousSectionOnOtherPaperOpensAPage()
    {
        string landscape = Markup.Page.Replace("w:w=\"11906\" w:h=\"16838\"", "w:w=\"16838\" w:h=\"11906\"", StringComparison.Ordinal);
        using Rendered rendered = Rendered.Of(Markup.Load(
            Markup.Line("ONE") + End(Markup.Page) + Markup.Line("TWO"), Continuous + landscape));

        Assert.Equal(2, rendered.PageCount);
        Assert.Equal(["ONE"], rendered.Lines(0));
        Assert.Equal(["TWO"], rendered.Lines(1));
        Assert.Equal(841.9, rendered.Document.Pages[1].MediaBox.Width, 1);
    }

    /// <summary>Only the sides change on the open page; its top and its foot are there already.</summary>
    [Fact]
    public void AContinuousSectionBringsItsSideMargins()
    {
        string narrow = Markup.Page
            .Replace("w:left=\"1440\"", "w:left=\"2880\"", StringComparison.Ordinal)
            .Replace("w:top=\"1440\"", "w:top=\"2880\"", StringComparison.Ordinal);
        using Rendered rendered = Rendered.Of(Markup.Load(
            Markup.Line("ONE") + End(Markup.Page) + Markup.Line("TWO") + Markup.Line("NEXT", "<w:pageBreakBefore/>"),
            Continuous + narrow));

        Assert.Equal(72, rendered.Find("ONE").Left, 1);
        Assert.Equal(144, rendered.Find("TWO").Left, 1);
        Assert.InRange(rendered.Find("ONE").Baseline - rendered.Find("TWO").Baseline, 5, 20);
        Assert.InRange(rendered.Find("ONE").Baseline - rendered.Find("NEXT", 1).Baseline, 71, 73);
    }

    /// <summary>
    /// The page a continuous section starts on keeps the header and the number it has, and counts
    /// as the first of the section all the same.
    /// </summary>
    [Fact]
    public void NumbersThatStartAgainCountTheSharedPage()
    {
        using Rendered rendered = Rendered.Of(Markup.Load(
            Markup.Line("ONE") + End(Markup.PageWith(("default", "header1"))) +
            Markup.Line("TWO") + Markup.Line("THREE", "<w:pageBreakBefore/>"),
            Continuous + Markup.Page + "<w:pgNumType w:start=\"9\"/>",
            furniture: ("header1", PageNumber)));

        Assert.Equal(["1", "ONE", "TWO"], rendered.Lines(0));
        Assert.Equal(["10", "THREE"], rendered.Lines(1));
    }

    [Fact]
    public void AContinuousSectionWithNoRoomLeftStartsOnTheNextPageInFull()
    {
        using Rendered rendered = Rendered.Of(Markup.Load(
            Markup.Line("ONE") + End(Markup.PageWith(("default", "header1"))) +
            Markup.Line("TWO", "<w:pageBreakBefore/>") + Markup.Line("THREE", "<w:pageBreakBefore/>"),
            Continuous + Markup.PageWith(("first", "header2")) + "<w:pgNumType w:start=\"9\"/><w:titlePg/>",
            furniture: [("header1", PageNumber), ("header2", Markup.Line("OPENING"))]));

        Assert.Equal(["1", "ONE"], rendered.Lines(0));
        Assert.Equal(["OPENING", "TWO"], rendered.Lines(1));
        Assert.Equal(["10", "THREE"], rendered.Lines(2));
    }

    [Fact]
    public void APageLeftEmptyHasNoHeaderAndItsSectionDoesNotCountIt()
    {
        using Rendered rendered = Rendered.Of(Markup.Load(
            Markup.Line("ONE") + End(Markup.PageWith(("default", "header1"))) +
            Markup.Paragraph(Markup.BareField("NUMPAGES") + Markup.Text("of") + Markup.BareField("SECTIONPAGES")),
            Odd + Markup.Page,
            furniture: ("header1", PageNumber)));

        Assert.Equal(3, rendered.PageCount);
        Assert.Equal("", rendered.Text(1).Trim());
        Assert.Equal(["3", "3of1"], rendered.Lines(2));
    }

    [Theory]
    [InlineData(Odd, 4, "5")]
    [InlineData(Even, 4, "4")]
    public void NumbersThatStartAgainFitTheKindOfPage(string type, int start, string expected)
    {
        using Rendered rendered = Rendered.Of(Markup.Load(
            Markup.Line("ONE") + End(Markup.Page) + PageNumber,
            type + Markup.Page + $"<w:pgNumType w:start=\"{start}\"/>"));

        Assert.Equal(2, rendered.PageCount);
        Assert.Equal([expected], rendered.Lines(1));
    }

    [Fact]
    public void ADocumentThatOpensOnAnEvenPageIsNumberedFromTwo()
    {
        using Rendered rendered = Rendered.Of(Markup.Load(PageNumber, Even + Markup.Page));

        Assert.Equal(1, rendered.PageCount);
        Assert.Equal(["2"], rendered.Lines(0));
    }

    /// <summary>
    /// A section in the next column shares the columns with the one before, so the one after it
    /// must not pull them level: that would take the text of both apart.
    /// </summary>
    [Fact]
    public void ASectionInTheNextColumnLeavesTheOneBeforeWhereItIs()
    {
        using Rendered rendered = Rendered.Of(Markup.Load(
            Markup.Line("ONE") + End(Markup.Page + TwoColumns) +
            Markup.Line("RED") + Markup.Line("GREEN") + Markup.Line("BLUE") + End(NextColumn + Markup.Page + TwoColumns) +
            Markup.Line("LAST"),
            Continuous + Markup.Page));

        Assert.Equal(1, rendered.PageCount);
        Assert.Equal(72, rendered.Find("ONE").Left, 1);
        Assert.Equal(rendered.Find("ONE").Baseline, rendered.Find("RED").Baseline, 1);
        Assert.Equal(315.65, rendered.Find("RED").Left, 1);
        Assert.Equal(315.65, rendered.Find("BLUE").Left, 1);
        Assert.Equal(72, rendered.Find("LAST").Left, 1);
        Assert.True(rendered.Find("LAST").Baseline < rendered.Find("BLUE").Baseline);
    }
}
