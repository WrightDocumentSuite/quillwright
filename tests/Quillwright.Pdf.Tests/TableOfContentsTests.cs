using Inkwright.Annotations;
using Quillwright.Model;
using Quillwright.Styles;
using Xunit;

namespace Quillwright.Pdf.Tests;

public sealed class TableOfContentsTests
{
    [Fact]
    public void ExportBuildsLinkedEntriesWithoutEditingTheInput()
    {
        WordDocument document = WordDocument.Create();
        Section section = document.Sections[0];
        Paragraph toc = section.AddParagraph().AppendTableOfContents("1-2");
        Paragraph heading = section.AddParagraph("Section A", "Heading1");
        heading.Format = heading.Format with { PageBreakBefore = true };
        section.AddParagraph("Excluded", "Heading3");
        section.AddParagraph("Details", "Heading2");
        using var rendered = Rendered.Of(document, new PdfExportOptions { RefuseWhen = PdfExportRefusal.Omissions });
        Assert.Equal(2, rendered.PageCount);
        Assert.Contains("Section A", rendered.Text(0), StringComparison.Ordinal);
        Assert.Contains("Details", rendered.Text(0), StringComparison.Ordinal);
        Assert.Contains("2", rendered.Text(0), StringComparison.Ordinal);
        Assert.DoesNotContain("Excluded", rendered.Text(0), StringComparison.Ordinal);
        Assert.DoesNotContain("Right-click", rendered.Text(0), StringComparison.Ordinal);
        var links = rendered.Document.Pages[0].Annotations.OfType<PdfLinkAnnotation>().ToList();
        Assert.NotEmpty(links);
        Assert.All(links, link => Assert.Equal(1, link.DestinationPageIndex));
        Assert.Empty(heading.Marks);
        Assert.True(toc.Fields().Single().IsDirty);
        Assert.Equal(4, section.Blocks.Count);
    }

    [Fact]
    public async Task RebuildSurvivesSavingAndUsesTheDestinationSectionNumbering()
    {
        WordDocument document = WordDocument.Create();
        var control = new BlockContentControl();
        document.Sections[0].Blocks.Add(control);
        control.Content.AddParagraph("Contents", "TOCHeading");
        control.Content.AddParagraph().AppendTableOfContents();
        Section body = document.Sections.Add();
        body.Properties.PageNumbering.Start = 14;
        body.Properties.PageNumbering.Format = ListNumberFormat.LowerRoman;
        body.AddParagraph("Start", "Heading1");
        Paragraph second = body.AddParagraph("More");
        second.Format = second.Format with { OutlineLevel = 1, PageBreakBefore = true };
        Assert.Equal(2, document.UpdateTableOfContents());
        Assert.Equal(0, document.Styles.Find("Heading1")?.ParagraphFormat.OutlineLevel);
        Assert.Equal(["xiv", "xv"], Pages(document));
        Assert.Equal(["TOCHeading", "TOC1", "TOC2"], control.Blocks.Paragraphs.Select(p => p.Format.StyleId));

        using var stream = new MemoryStream();
        await document.SaveAsync(stream, cancellationToken: TestContext.Current.CancellationToken);
        stream.Position = 0;
        WordDocument loaded = await WordDocument.LoadAsync(stream, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(["xiv", "xv"], Pages(loaded));
        loaded.Sections.Last.AddParagraph("Last", "Heading1");
        Assert.Equal(3, loaded.UpdateTableOfContents());
        Assert.Equal(3, loaded.UpdateTableOfContents());
        Assert.Equal(["xiv", "xv", "xv"], Pages(loaded));
        Assert.Equal(3, loaded.Paragraphs.SelectMany(p => p.Marks).Count(m => m.Mark is BookmarkStart));
        Assert.Equal(3, loaded.Paragraphs.SelectMany(p => p.Ranges).Count(r => r.Range is Hyperlink));
    }

    [Fact]
    public void MultipleTablesRespectStylesSuppressionAndVisibleFieldResults()
    {
        WordDocument document = WordDocument.Create();
        Section section = document.Sections[0];
        section.AddParagraph().AppendField("TOC \\t \"Chapter title,2\" \\n", "old");
        section.AddParagraph().AppendField("TOC \\o \"1-1\" \\p \" -- \"", "old");
        document.Styles.GetOrAdd("Special").Name = "Chapter title";
        section.AddParagraph("Part ", "Special").AppendField("SEQ Part", "A").AppendText("hidden", new RunFormat { Hidden = true });
        section.AddParagraph("One", "Heading1");
        Assert.Equal(2, document.UpdateTableOfContents());
        Assert.Contains("Part A", section.Blocks[0].GetText(), StringComparison.Ordinal);
        Assert.DoesNotContain("hidden", section.Blocks[0].GetText(), StringComparison.Ordinal);
        Assert.Contains("One -- ", section.Blocks[1].GetText(), StringComparison.Ordinal);
        Assert.Equal(["1"], Pages(document));
    }

    [Fact]
    public void UnrelatedLockedAndInlineFieldsRetainTheirContents()
    {
        WordDocument document = WordDocument.Create();
        Section section = document.Sections[0];
        Paragraph locked = section.AddParagraph().AppendField("TOC", "manual");
        Assert.IsType<FieldCharacter>(locked.Objects.First().Object).Locked = true;
        section.AddParagraph("prefix ").AppendField("TOC", "inline");
        section.AddParagraph().AppendField("TOC \\c \"Figure\"", "Figures");
        section.AddParagraph().AppendField("TOC", "inline").AppendText(" suffix");
        section.AddParagraph("Chapter", "Heading1");
        Assert.Equal(0, document.UpdateTableOfContents());
        Assert.Equal(["manual", "inline", "Figures", "inline"], document.Fields().Select(f => f.Result));
    }

    [Fact]
    public void RemovingAllHeadingsClearsGeneratedEntriesAndLeavesTheTocReusable()
    {
        WordDocument document = WordDocument.Create();
        Section section = document.Sections[0];
        section.AddParagraph().AppendTableOfContents();
        Paragraph heading = section.AddParagraph("Old heading", "Heading1");
        Assert.Equal(1, document.UpdateTableOfContents());
        section.Blocks.Remove(heading);
        Assert.Equal(0, document.UpdateTableOfContents());
        Assert.Empty(Pages(document));
        Assert.DoesNotContain("Old heading", section.GetText(), StringComparison.Ordinal);
        section.AddParagraph("New heading", "Heading1");
        Assert.Equal(1, document.UpdateTableOfContents());
        Assert.Contains("New heading", section.Blocks[0].GetText(), StringComparison.Ordinal);
    }

    [Fact]
    public void ClosingFieldInTheFollowingHeadingKeepsThatHeadingAndItsPageBreak()
    {
        WordDocument document = WordDocument.Create();
        Section section = document.Sections[0];
        Paragraph toc = section.AddParagraph().AppendTableOfContents();
        toc.RemoveText(toc.TextLength - 1, 1);
        Paragraph heading = section.AddParagraph();
        heading.Format = heading.Format with { StyleId = "Heading1", PageBreakBefore = true };
        heading.AppendObject(new RenderedPageBreak()).AppendObject(new FieldCharacter { Kind = FieldCharKind.End })
            .AppendText("Survivor");
        Assert.Equal(1, document.UpdateTableOfContents());
        Assert.Equal("Survivor", section.Blocks[1].GetText());
        Assert.Equal(["2"], Pages(document));
        Assert.Equal(1, document.UpdateTableOfContents());
        Assert.Equal(2, section.Blocks.Count);
    }

    [Fact]
    public void RightMarginPageReferencesShareTheTitleLine()
    {
        WordDocument document = WordDocument.Create();
        Section section = document.Sections[0];
        section.AddParagraph().AppendTableOfContents();
        for (int i = 0; i < 30; i++)
        {
            Paragraph heading = section.AddParagraph($"Chapter {i}", "Heading1");
            heading.Format = heading.Format with { PageBreakBefore = i == 0 };
        }
        Assert.Equal(30, document.UpdateTableOfContents());
        Assert.All(Pages(document), page => Assert.Equal("2", page));
        using var rendered = Rendered.Of(document, new PdfExportOptions { UpdatePageFields = false });
        Assert.Equal(2, rendered.PageCount);
    }

    [Fact]
    public void LongContentsShiftTheirOwnHeadingsAndHandleTableCells()
    {
        WordDocument document = WordDocument.Create();
        Section section = document.Sections[0];
        section.AddParagraph().AppendTableOfContents();
        for (int i = 0; i < 100; i++)
            section.AddParagraph($"Chapter {i}", "Heading1");
        TableCell cell = section.AddTable(1, 1)[0, 0];
        cell.AddParagraph("Appendix", "Heading2");
        Assert.Equal(101, document.UpdateTableOfContents());
        using var rendered = Rendered.Of(document, new PdfExportOptions { UpdatePageFields = false });
        string[] pages = Pages(document);
        Assert.True(int.Parse(pages[0], System.Globalization.CultureInfo.InvariantCulture) > 1);
        Assert.Equal(rendered.PageCount.ToString(System.Globalization.CultureInfo.InvariantCulture), pages[^1]);
    }

    private static string[] Pages(WordDocument document) =>
        [.. document.Fields().Where(f => f.Name == "PAGEREF").Select(f => f.Result)];
}
