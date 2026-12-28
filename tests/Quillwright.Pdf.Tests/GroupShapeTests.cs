using System.Text;
using Quillwright.Model;
using Xunit;

namespace Quillwright.Pdf.Tests;

/// <summary>
/// Groups of shapes, whose members stand where the group's own coordinates put them, and the place
/// words take in a shape that is taller than they are.
/// </summary>
public sealed class GroupShapeTests
{
    /// <summary>The side inset Word gives a text box that states none.</summary>
    private const double Inset = 7.2;

    private const string Red = "<a:solidFill><a:srgbClr val=\"FF0000\"/></a:solidFill>";
    private const string Blue = "<a:solidFill><a:srgbClr val=\"0000FF\"/></a:solidFill>";

    [Fact]
    public void EveryMemberIsDrawnAtItsOwnPlace()
    {
        string group = Markup.Group(
            300, 100,
            Markup.Member(0, 0, 200, 100, Markup.Line("SAME"), Red),
            Markup.Member(400, 100, 200, 100, Markup.Line("SAME"), Blue));
        using Rendered rendered = Rendered.Of(Markup.Load(
            Markup.Paragraph(Markup.Floating(100, 200, 300, 100, group))));

        // The group is drawn at half the size of its own coordinates.
        double[] starts = [.. rendered.Letters().Where(static letter => letter.Text == "S").Select(static letter => letter.Origin.X).Order()];
        Assert.Equal(2, starts.Length);
        Assert.Equal(100 + Inset, starts[0], 0.1);
        Assert.Equal(100 + 200 + Inset, starts[1], 0.1);

        double[] lines = [.. rendered.Baselines()];
        Assert.Equal(50, lines[0] - lines[^1], 0.1);

        string content = Encoding.Latin1.GetString(rendered.Document.Pages[0].GetContent());
        Assert.Contains("1 0 0 rg", content, StringComparison.Ordinal);
        Assert.Contains("0 0 1 rg", content, StringComparison.Ordinal);
        Assert.DoesNotContain(rendered.Diagnostics, static warning => warning.Kind != PdfExportWarningKind.FontSubstituted);
    }

    [Fact]
    public void AGroupInsideAGroupIsScaledByBoth()
    {
        string inner =
            "<wpg:grpSp><wpg:cNvPr id=\"2\" name=\"G\"/><wpg:cNvGrpSpPr/><wpg:grpSpPr><a:xfrm><a:off x=\"2540000\" y=\"0\"/><a:ext cx=\"2540000\" cy=\"1270000\"/>" +
            "<a:chOff x=\"0\" y=\"0\"/><a:chExt cx=\"5080000\" cy=\"2540000\"/></a:xfrm></wpg:grpSpPr>" +
            Markup.Member(200, 0, 200, 200, Markup.Line("DEEP")) + "</wpg:grpSp>";
        using Rendered rendered = Rendered.Of(Markup.Load(
            Markup.Paragraph(Markup.Floating(100, 200, 200, 50, Markup.Group(200, 50, inner)))));

        // 200 of the inner group are 100 of the outer one, which starts it at 200; half of 300 is 150.
        Assert.Equal(100 + 150 + Inset, rendered.Find("DEEP").Left, 0.1);
    }

    [Fact]
    public void WhatAGroupHoldsAndCannotBeDrawnIsSaid()
    {
        string frame =
            "<wpg:graphicFrame><wpg:cNvPr id=\"3\" name=\"C\"/><wpg:cNvFrPr/><wpg:xfrm><a:off x=\"0\" y=\"0\"/><a:ext cx=\"100000\" cy=\"100000\"/></wpg:xfrm>" +
            "<a:graphic><a:graphicData uri=\"urn:something\"/></a:graphic></wpg:graphicFrame>";
        using Rendered rendered = Rendered.Of(Markup.Load(Markup.Paragraph(Markup.Floating(
            100, 200, 300, 100, Markup.Group(300, 100, Markup.Member(0, 0, 200, 100, Markup.Line("WORDS")), frame)))));

        Assert.Contains("WORDS", rendered.Text(), StringComparison.Ordinal);
        Assert.Contains(rendered.Diagnostics, static warning =>
            warning.Subject == "group-objects" && warning.Kind == PdfExportWarningKind.ContentSkipped);
    }

    [Theory]
    [InlineData("t", 171.4)]
    [InlineData("ctr", 197.5)]
    [InlineData("b", 222.5)]
    public void WordsStandWhereTheShapeAnchorsThem(string anchor, double expected)
    {
        string box = Markup.TextBox(140, 70.9, Markup.Line("INSIDE"), body: $"anchor=\"{anchor}\"");
        using Rendered rendered = Rendered.Of(Markup.Load(Markup.Paragraph(Markup.Floating(157.5, 157.5, 140, 70.9, box))));

        double baseline = Quillwright.Primitives.Length.FromTwips(16838).Points - rendered.Find("INSIDE").Baseline;
        Assert.Equal(expected, baseline, 3.0);
    }

    [Fact]
    public void ParagraphsOfATextBoxShareTheRoomBetweenThem()
    {
        double Distance(string first, string second)
        {
            string box = Markup.TextBox(150, 150, Markup.Line("UPPER", first) + Markup.Line("LOWER", second));
            using Rendered rendered = Rendered.Of(Markup.Load(Markup.Paragraph(Markup.Floating(100, 200, 150, 150, box))));
            return rendered.Find("UPPER").Baseline - rendered.Find("LOWER").Baseline;
        }

        double spaced = Distance("<w:spacing w:after=\"200\"/>", "<w:spacing w:before=\"300\"/>");
        Assert.Equal(15, spaced - Distance("", ""), 0.1);
    }

    /// <summary>
    /// The newer branch may only point at its words and leave them to the older one. The box still
    /// has the size it was given, and the words are still drawn.
    /// </summary>
    [Fact]
    public void WordsFoundOnlyInTheFallbackAreDrawnInTheBox()
    {
        string pointing = Markup.TextBox(150, 60, "@").Replace("<w:txbxContent>@</w:txbxContent>", "", StringComparison.Ordinal);
        string choice = Markup.Floating(100, 200, 150, 60, pointing)["<w:r>".Length..^"</w:r>".Length];
        string shape =
            $"<w:r><mc:AlternateContent><mc:Choice Requires=\"wps\">{choice}</mc:Choice><mc:Fallback><w:pict>" +
            "<v:shape style=\"position:absolute;width:150pt;height:60pt\"><v:textbox>" +
            $"<w:txbxContent>{Markup.Line("OLDER")}</w:txbxContent></v:textbox></v:shape></w:pict></mc:Fallback></mc:AlternateContent></w:r>";
        using Rendered rendered = Rendered.Of(Markup.Load(Markup.Paragraph(shape)));

        Assert.Equal(100 + Inset, rendered.Find("OLDER").Left, 0.1);
        Assert.DoesNotContain(rendered.Diagnostics, static warning => warning.Subject == "shape-overflow");
    }
}
