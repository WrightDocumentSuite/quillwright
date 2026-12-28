using Quillwright.Model;
using Xunit;

namespace Quillwright.Pdf.Tests;

/// <summary>
/// The tabs of the header gallery (<c>w:ptab</c>), which name their own destination, and the
/// ordinary ones where they meet a float or a paragraph that reads from the right. The expected
/// places are measured on Word's own output.
/// </summary>
public sealed class PositionalTabTests
{
    private const double Left = 72;
    private const double Right = 523.3;
    private const double Middle = (Left + Right) / 2;

    private const string CentreAndRight =
        "<w:tabs><w:tab w:val=\"center\" w:pos=\"4513\"/><w:tab w:val=\"right\" w:pos=\"9026\"/></w:tabs>";

    private static string Three(string relativeTo = "margin") =>
        Markup.Text("LFT") + Markup.PositionalTab("center", relativeTo) + Markup.Text("MID") +
        Markup.PositionalTab("right", relativeTo) + Markup.Text("RGT");

    private static double Centre((double Left, double Right, double Baseline) word) => (word.Left + word.Right) / 2;

    [Fact]
    public void TheTextGoesToTheStartTheMiddleAndTheEndOfTheMargins()
    {
        WordDocument document = Markup.Load(
            Markup.Line("BODY"),
            Markup.PageWith(("default", "header1")),
            furniture: [("header1", Markup.Paragraph(Three()))]);

        using Rendered rendered = Rendered.Of(document);

        Assert.Equal(Left, rendered.Find("LFT").Left, 0.5);
        Assert.Equal(Middle, Centre(rendered.Find("MID")), 0.5);
        Assert.Equal(Right, rendered.Find("RGT").Right, 0.5);
        Assert.DoesNotContain(rendered.Diagnostics, static warning => warning.Kind == PdfExportWarningKind.ContentSkipped);
    }

    [Theory]
    [InlineData("w:left=\"1440\"", "margin", 144, Middle, Right)]
    [InlineData("w:right=\"1440\"", "margin", Left, Middle, 451.3)]
    [InlineData("w:left=\"1440\"", "indent", 144, 333.6, Right)]
    [InlineData("w:right=\"1440\"", "indent", Left, Middle, 451.3)]
    [InlineData("w:left=\"720\" w:right=\"2160\"", "indent", 108, 315.6, 415.3)]
    [InlineData("w:left=\"1440\" w:hanging=\"720\"", "indent", 108, 333.6, Right)]
    public void IndentsHoldTheTabsInsideTheLine(string indent, string relativeTo, double start, double middle, double end)
    {
        using Rendered rendered = Rendered.Of(Markup.Load(Markup.Paragraph(Three(relativeTo), $"<w:ind {indent}/>")));

        Assert.Equal(start, rendered.Find("LFT").Left, 0.5);
        Assert.Equal(middle, Centre(rendered.Find("MID")), 0.5);
        Assert.Equal(end, rendered.Find("RGT").Right, 0.5);
    }

    [Fact]
    public void ADestinationAlreadyPassedIsReachedOnTheNextLine()
    {
        string wide = string.Concat(Enumerable.Repeat("WIDE", 9));
        using Rendered rendered = Rendered.Of(Markup.Load(
            Markup.Paragraph(Markup.Text(wide) + Markup.PositionalTab("center") + Markup.Text("MID"))));

        Assert.True(rendered.Find("MID").Baseline < rendered.Find(wide).Baseline - 5);
        Assert.Equal(Middle, Centre(rendered.Find("MID")), 0.5);
    }

    [Fact]
    public void ALeaderFillsTheJump()
    {
        using Rendered rendered = Rendered.Of(Markup.Load(
            Markup.Paragraph(Markup.Text("LFT") + Markup.PositionalTab("right", leader: "dot") + Markup.Text("RGT"))));

        Assert.Contains("......", rendered.Text(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ARightTabStopsAtALogoStandingOnItsStop(bool positional)
    {
        string logo = Markup.Floating(351.3, 0, 100, 30, Markup.Image(100, 30), Markup.Square, "margin", "paragraph");
        string text = positional ? Three() : Markup.Text("LFT") + Markup.Tab + Markup.Text("MID") + Markup.Tab + Markup.Text("RGT");
        using Rendered rendered = Rendered.Of(Markup.Load(Markup.Paragraph(logo + text, CentreAndRight)));

        Assert.Equal(Middle, Centre(rendered.Find("MID")), 0.5);
        Assert.Equal(423.3, rendered.Find("RGT").Right, 0.5);
        Assert.Equal(rendered.Find("LFT").Baseline, rendered.Find("RGT").Baseline, 0.01);
    }

    [Fact]
    public void ACentredTextWrapsOnlyWhenItsRealEndPassesTheLine()
    {
        const string Title = "Thiscentredtitleislongenoughtobewiderthanhalfoftheline";
        using Rendered rendered = Rendered.Of(Markup.Load(
            Markup.Paragraph(Markup.Text("L") + Markup.Tab + Markup.Text(Title) + Markup.Tab + Markup.Text("RGT"), CentreAndRight)));

        Assert.Equal(Middle, Centre(rendered.Find(Title)), 0.5);
        Assert.Equal(rendered.Find(Title).Baseline, rendered.Find("RGT").Baseline, 0.01);
    }

    [Fact]
    public void APictureAfterARightTabEndsAtTheStop()
    {
        string picture = "<w:r><w:drawing><wp:inline><wp:extent cx=\"1270000\" cy=\"381000\"/><wp:docPr id=\"1\" name=\"P\"/><a:graphic>" +
            Markup.Image(100, 30) + "</a:graphic></wp:inline></w:drawing></w:r>";
        using Rendered rendered = Rendered.Of(Markup.Load(
            Markup.Paragraph(Markup.Text("LFT") + Markup.PositionalTab("right") + Markup.Text("NEXT") + picture)));

        Assert.Equal(Right - 100, rendered.Find("NEXT").Right, 0.5);
    }

    /// <summary>
    /// In a paragraph that reads from the right the stops count from the right margin and the text
    /// between the tabs follows from right to left.
    /// </summary>
    [Fact]
    public void APositionalTabIsMirroredWhenTheTextReadsFromTheRight()
    {
        using Rendered rendered = Rendered.Of(Markup.Load(Markup.Paragraph(Three(), "<w:bidi/>")));

        Assert.Equal(Right, rendered.Find("LFT").Right, 0.5);
        Assert.Equal(Middle, Centre(rendered.Find("MID")), 0.5);
        Assert.Equal(Left, rendered.Find("RGT").Left, 0.5);
    }

    [Fact]
    public void OrdinaryStopsCountFromTheRightWhenTheTextDoes()
    {
        const string Stops =
            "<w:tabs><w:tab w:val=\"left\" w:pos=\"1440\"/><w:tab w:val=\"center\" w:pos=\"4320\"/><w:tab w:val=\"right\" w:pos=\"8640\"/></w:tabs>";
        using Rendered rendered = Rendered.Of(Markup.Load(Markup.Paragraph(
            Markup.Text("AAA") + Markup.Tab + Markup.Text("BBB") + Markup.Tab + Markup.Text("CCC") + Markup.Tab + Markup.Text("DDD"),
            Stops + "<w:bidi/>")));

        Assert.Equal(Right, rendered.Find("AAA").Right, 0.5);
        Assert.Equal(Right - 72, rendered.Find("BBB").Right, 0.5);
        Assert.Equal(Right - 216, Centre(rendered.Find("CCC")), 0.5);
        Assert.Equal(Right - 432, rendered.Find("DDD").Left, 0.5);
    }

    [Fact]
    public void TheIndentsOfAParagraphThatReadsFromTheRightChangeSides()
    {
        string prose = string.Concat(Enumerable.Repeat("word ", 60));
        using Rendered rendered = Rendered.Of(Markup.Load(Markup.Paragraph(
            Markup.Text("NUM") + Markup.Tab + Markup.Text(prose),
            "<w:bidi/><w:ind w:left=\"1440\" w:right=\"720\" w:hanging=\"720\"/>")));

        // The number hangs out to the right of the text, and the far indent is on the left.
        Assert.Equal(Right - 36, rendered.Find("NUM").Right, 0.5);
        Assert.True(rendered.LeftEdge() >= Left + 36 - 0.5);

        double second = rendered.Baselines()[1];
        double end = rendered.Letters()
            .Where(letter => Math.Abs(letter.Origin.Y - second) < 0.1 && letter.Text != " ")
            .Max(static letter => letter.Origin.X + letter.Width);
        Assert.Equal(Right - 72, end, 4.0);
    }
}
