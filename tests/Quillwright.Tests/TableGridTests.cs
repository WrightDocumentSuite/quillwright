using Quillwright.Model;
using Quillwright.Primitives;

namespace Quillwright.Tests;

public class TableGridTests
{
    [Theory]
    [InlineData(0, false)]
    [InlineData(2, true)]
    [InlineData(3, false)]
    public async Task UnsizedGridRetainsAllColumns(int index, bool explicitWidth)
    {
        WordDocument document = WordDocument.Create();
        Table table = document.Sections[0].AddTable(2, 3);
        table.InsertColumn(index, explicitWidth ? Length.FromInches(1) : null);
        table.AddRow();
        Assert.Equal(4, table.ColumnCount);
        Assert.All(table.Rows, row => Assert.Equal(4, row.Cells.Count));
        WordDocument loaded = await DocumentFixture.RoundTripAsync(document, "inserted grid column");
        Assert.Equal(4, Assert.Single(loaded.Blocks.OfType<Table>()).ColumnCount);
    }

    [Fact]
    public async Task EditingASpanKeepsEveryNeighbourAndTheOriginalParagraphs()
    {
        WordDocument document = WordDocument.Create();
        Table table = Table.Create(1, 3, Length.FromInches(6));
        document.Sections[0].Blocks.Add(table);
        table[0, 0].SetText("A");
        table[0, 1].SetText("B");
        table[0, 2].SetText("C");
        Paragraph moved = table[0, 1].Blocks.Paragraphs.Single();
        table.MergeCells(0, 0, 1, 2);
        Assert.Same(table[0, 0], moved.Parent);
        Assert.Equal("A\nB\tC", table.GetText());
        table.InsertColumn(1);
        Assert.Equal(3, table[0, 0].Format.GridSpan);
        table.RemoveColumn(1);
        table.RemoveColumn(1);
        Assert.Null(table[0, 0].Format.GridSpan);
        Assert.Equal("C", table[0, 1].GetText());
        WordDocument loaded = await DocumentFixture.RoundTripAsync(document, "edited span");
        Assert.Equal("A\nB\tC", loaded.GetText());
    }

    [Fact]
    public void VerticalMergesCollectBlocksAndPartialMergesFailBeforeMovingAny()
    {
        var table = new Table();
        table.AddRow("one", "two", "three");
        table.AddRow("four", "five", "six");
        table.MergeCells(1, 0, 1, 2);
        string before = table.GetText();
        Assert.Throws<InvalidOperationException>(() => table.MergeCells(0, 1, 2, 2));
        Assert.Equal(before, table.GetText());
        table.MergeCells(0, 0, 2, 2);
        Assert.Equal("one\ntwo\nfour\nfive", table[0, 0].GetText());
        Assert.Equal("six", table[1, 1].GetText());
    }
}
