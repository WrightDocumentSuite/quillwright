using Quillwright.Model;

namespace Quillwright.Tests;

public class ModelIsolationTests
{
    [Fact]
    public void ClonedAnchorsAndNestedContentBelongToTheirOwnParagraph()
    {
        WordDocument document = WordDocument.Create();
        Paragraph source = document.Sections[0].AddParagraph("link");
        var link = new Hyperlink { Url = "https://example.com" };
        var mark = new BookmarkStart { Name = "old" };
        source.AddRange(link, 0, 4);
        source.AddMark(mark, 0);
        var box = new TextBox();
        box.AddParagraph("before");
        source.AppendObject(new Shape(["<w:drawing>", "</w:drawing>"], box));
        var equation = new MathObject();
        var fraction = new MathFraction();
        var run = new MathRun("x");
        fraction.Numerator.Nodes.Add(run);
        equation.Content.Nodes.Add(fraction);
        source.AppendObject(equation);

        Paragraph copy = Assert.IsType<Paragraph>(source.Clone());
        Assert.IsType<Hyperlink>(copy.Ranges.Single().Range).Url = "https://example.org";
        Assert.IsType<BookmarkStart>(copy.Marks.Single().Mark).Name = "new";
        TextBox clonedBox = Assert.IsType<Shape>(copy.Objects.First().Object).Content;
        clonedBox.Blocks.Paragraphs.Single().Text = "after";
        MathObject clonedEquation = Assert.IsType<MathObject>(copy.Objects.Last().Object);
        MathFraction clonedFraction = Assert.IsType<MathFraction>(clonedEquation.Content.Nodes.Single());
        Assert.IsType<MathRun>(clonedFraction.Numerator.Nodes.Single()).Text = "y";

        Assert.Equal("https://example.com", link.Url);
        Assert.Equal("old", mark.Name);
        Assert.Equal("before", box.GetText());
        Assert.Equal("x", run.Text);
        Assert.Same(document, box.Document);
        Assert.Null(clonedBox.Document);
    }

    [Fact]
    public void DuplicateOrInvalidInsertionLeavesOwnershipIntact()
    {
        WordDocument document = WordDocument.Create();
        Section section = document.Sections[0];
        Paragraph p = section.AddParagraph("first");
        Paragraph q = section.AddParagraph("second");
        Assert.Throws<InvalidOperationException>(() => section.Blocks.Add(p));
        Assert.Throws<InvalidOperationException>(() => section.Blocks[1] = p);
        Assert.Same(section, q.Parent);
        Assert.Throws<InvalidOperationException>(() => document.Sections.Add(section));
        Section next = document.Sections.Add();
        Assert.Throws<ArgumentOutOfRangeException>(() => next.Blocks.Insert(8, p));
        Assert.Same(section, p.Parent);
        next.Blocks.Add(p);
        Assert.Same(next, p.Parent);
        Assert.Same(q, Assert.Single(section.Blocks));
        Table table = next.AddTable(1, 1);
        Assert.Throws<InvalidOperationException>(() => table.Rows.Add(table.Rows[0]));
        Assert.Throws<InvalidOperationException>(() => table.Rows[0].Cells.Add(table[0, 0]));
        Assert.Same(document, table[0, 0].Document);
    }

    [Fact]
    public async Task RequiredParagraphsAreWrittenWithoutChangingTheLiveSectionOrHeader()
    {
        WordDocument document = WordDocument.Create();
        Section first = document.Sections[0];
        first.AddTable(1, 1)[0, 0].SetText("fee");
        HeaderFooter header = first.Headers.GetOrCreate();
        document.Sections.Add().AddParagraph("terms");
        string before = document.GetText();
        WordDocument saved = await DocumentFixture.RoundTripAsync(document, "section and empty header");
        Assert.Equal(2, saved.Sections.Count);
        Assert.Single(first.Blocks);
        Assert.Empty(header.Blocks);
        Assert.Equal(before, document.GetText());
    }
}
