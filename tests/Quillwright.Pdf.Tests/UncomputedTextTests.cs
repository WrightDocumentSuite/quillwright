using System.Text;
using Quillwright.Model;
using Xunit;

namespace Quillwright.Pdf.Tests;

/// <summary>
/// Text a document leaves to the program that prints it: fields nobody has computed, characters the
/// font of the text has no shape for, tints given as a share, and fonts named by the theme.
/// </summary>
public sealed class UncomputedTextTests
{
    [Theory]
    [InlineData("PAGE")]
    [InlineData(" NUMPAGES ")]
    [InlineData(" SECTIONPAGES ")]
    public void ANumberWithoutASavedResultIsComputed(string instruction)
    {
        using Rendered rendered = Rendered.Of(Markup.Load(
            Markup.Paragraph(Markup.Text("A") + Markup.BareField(instruction) + Markup.Text("Z"))));

        Assert.Equal("A1Z", rendered.Lines()[0]);
    }

    [Fact]
    public void AnEmptySimpleFieldIsComputedEvenAtTheEndOfAParagraph()
    {
        using Rendered rendered = Rendered.Of(Markup.Load(
            Markup.Paragraph(Markup.Text("A") + "<w:fldSimple w:instr=\" PAGE \"/>")));

        Assert.Equal("A1", rendered.Lines()[0]);
    }

    /// <summary>A field inside the instruction of another feeds that instruction and prints nothing.</summary>
    [Fact]
    public void AFieldInsideAnInstructionIsNotPrinted()
    {
        string conditional =
            "<w:r><w:fldChar w:fldCharType=\"begin\"/></w:r><w:r><w:instrText xml:space=\"preserve\">IF </w:instrText></w:r>" +
            "<w:r><w:fldChar w:fldCharType=\"begin\"/></w:r><w:r><w:instrText>PAGE</w:instrText></w:r><w:r><w:fldChar w:fldCharType=\"separate\"/></w:r>" +
            Markup.Text("1") + "<w:r><w:fldChar w:fldCharType=\"end\"/></w:r>" +
            "<w:r><w:instrText xml:space=\"preserve\"> = 1 \"one\" \"many\"</w:instrText></w:r><w:r><w:fldChar w:fldCharType=\"separate\"/></w:r>" +
            Markup.Text("one") + "<w:r><w:fldChar w:fldCharType=\"end\"/></w:r>";
        using Rendered rendered = Rendered.Of(Markup.Load(Markup.Paragraph(Markup.Text("A") + conditional + Markup.Text("Z"))));

        Assert.Equal("AoneZ", rendered.Lines()[0]);
    }

    [Theory]
    [InlineData(" DATE ", "field-date")]
    [InlineData(" REF somewhere ", "field-ref")]
    [InlineData(" EQ \\f(1,2) ", "field-eq")]
    public void AFieldThatCannotBeComputedIsSaid(string instruction, string subject)
    {
        using Rendered rendered = Rendered.Of(Markup.Load(
            Markup.Paragraph(Markup.Text("A") + Markup.BareField(instruction) + Markup.Text("Z"))));

        Assert.Contains(rendered.Diagnostics, warning => warning.Subject == subject && warning.Kind == PdfExportWarningKind.ContentSkipped);
    }

    /// <summary>Marks for an index or a table of contents print nothing in Word either.</summary>
    [Theory]
    [InlineData(" XE \"entry\" ")]
    [InlineData(" TC \"entry\" ")]
    public void AFieldThatNeverPrintsIsNotReported(string instruction)
    {
        using Rendered rendered = Rendered.Of(Markup.Load(
            Markup.Paragraph(Markup.Text("A") + Markup.BareField(instruction) + Markup.Text("Z"))));

        Assert.Equal("AZ", rendered.Lines()[0]);
        Assert.DoesNotContain(rendered.Diagnostics, static warning => warning.Kind == PdfExportWarningKind.ContentSkipped);
    }

    [Fact]
    [Trait("RequiresMicrosoftFonts", "true")]
    public void ANonBreakingHyphenIsPrintedAsAHyphen()
    {
        using Rendered rendered = Rendered.Of(Markup.Load(
            Markup.Paragraph("<w:r><w:t>co</w:t><w:noBreakHyphen/><w:t>op</w:t></w:r>")));

        Assert.Equal("co-op", rendered.Lines()[0]);
        Assert.DoesNotContain(rendered.Diagnostics, static warning => warning.Kind == PdfExportWarningKind.ContentSkipped);
    }

    [Fact]
    public void ACharacterTheFontHasNoShapeForIsSaidOncePerFont()
    {
        using Rendered rendered = Rendered.Of(Markup.Load(
            Markup.Line("known \uE123\uE124 word") + Markup.Line("again \uE123")));

        PdfExportWarning warning = Assert.Single(rendered.Diagnostics, static warning => warning.Kind == PdfExportWarningKind.ContentSkipped);
        Assert.Contains("U+E123", warning.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("pct25", "auto", "auto", "0.74902 0.74902 0.74902 rg")]
    [InlineData("pct50", "FF0000", "FFFF00", "1 0.501961 0 rg")]
    [InlineData("solid", "00FFFF", "auto", "0 1 1 rg")]
    public void ATintIsTheShareOfItsTwoColours(string pattern, string color, string fill, string painted)
    {
        using Rendered rendered = Rendered.Of(Markup.Load(
            Markup.Line("TINT", $"<w:shd w:val=\"{pattern}\" w:color=\"{color}\" w:fill=\"{fill}\"/>")));

        string content = Encoding.Latin1.GetString(rendered.Document.Pages[0].GetContent());
        Assert.Contains(painted, content, StringComparison.Ordinal);
        Assert.DoesNotContain(rendered.Diagnostics, static warning => warning.Kind != PdfExportWarningKind.FontSubstituted);
    }

    [Theory]
    [InlineData("majorHAnsi", "Heading Face Nobody Has")]
    [InlineData("minorHAnsi", "Body Face Nobody Has")]
    public void AThemeFontIsTheOneTheThemeNames(string slot, string expected)
    {
        const string Fonts =
            "<a:majorFont><a:latin typeface=\"Heading Face Nobody Has\"/><a:ea typeface=\"\"/><a:cs typeface=\"\"/></a:majorFont>" +
            "<a:minorFont><a:latin typeface=\"Body Face Nobody Has\"/><a:ea typeface=\"\"/><a:cs typeface=\"\"/></a:minorFont>";
        WordDocument document = Markup.Load(
            Markup.Paragraph(Markup.Text("THEMED", $"<w:rFonts w:asciiTheme=\"{slot}\" w:hAnsiTheme=\"{slot}\"/>")), theme: Fonts);

        using Rendered rendered = Rendered.Of(document);

        Assert.Contains(rendered.Diagnostics, warning =>
            warning.Kind == PdfExportWarningKind.FontSubstituted && warning.Subject == expected);
    }
}
