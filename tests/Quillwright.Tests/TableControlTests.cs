using System.IO.Compression;
using System.Xml.Linq;
using Quillwright.Editing;
using Quillwright.Model;

namespace Quillwright.Tests;

public sealed class TableControlTests
{
    [Fact]
    public async Task WrappedCellParagraphDoesNotGainABlankLine()
    {
        WordDocument document = WordDocument.Create();
        TableCell cell = document.Sections[0].AddTable(1, 1)[0, 0];
        cell.Blocks.Clear();
        var control = new BlockContentControl { Id = 123 };
        control.Content.AddParagraph("Only line");
        cell.Blocks.Add(control);
        WordDocument loaded = await DocumentFixture.RoundTripAsync(document, "wrapped terminal paragraph");
        Assert.Equal("Only line", loaded.GetText());
        Assert.Equal("Only line", (await DocumentFixture.RoundTripAsync(loaded)).GetText());
    }

    [Fact]
    public async Task RowAndCellWrappersKeepTheirSlotsAndAllowEditing()
    {
        WordDocument document = WordDocument.Create();
        document.Sections[0].Blocks.Add(new RawBlock("""
            <w:tbl><w:tblPr/><w:tblGrid><w:gridCol/><w:gridCol/></w:tblGrid>
            <w:sdt><w:sdtPr><w:id w:val="1"/></w:sdtPr><w:sdtContent><w:tr>
            <w:sdt><w:sdtPr><w:id w:val="2"/></w:sdtPr><w:sdtContent>
            <w:tc><w:tcPr/><w:p><w:pPr/><w:r><w:rPr><w:b/></w:rPr><w:t>LEFT</w:t></w:r></w:p></w:tc></w:sdtContent></w:sdt>
            <w:tc><w:p><w:r><w:t>RIGHT</w:t></w:r></w:p></w:tc></w:tr></w:sdtContent></w:sdt>
            <w:tr><w:tc><w:p><w:r><w:t>LAST</w:t></w:r></w:p></w:tc><w:tc><w:p/></w:tc></w:tr></w:tbl>
            """));

        WordDocument loaded = await DocumentFixture.RoundTripAsync(document);
        Assert.Equal("LEFT\tRIGHT\nLAST\t", loaded.GetText());
        Assert.Equal(1, loaded.Replace("LEFT", "FIRST"));
        using MemoryStream saved = await DocumentFixture.SaveAsync(loaded);
        OpenXmlAssert.Valid(saved, "wrapped row and cell");
        saved.Position = 0;
        using var archive = new ZipArchive(saved, ZipArchiveMode.Read);
        using Stream part = archive.GetEntry("word/document.xml")!.Open();
        XElement root = XElement.Load(part);
        XNamespace w = root.Name.Namespace;
        Assert.Equal(["FIRST", "RIGHT", "LAST"], root.Descendants(w + "t").Select(t => t.Value));
        Assert.Equal(2, root.Descendants(w + "sdt").Count());
    }

    [Fact]
    public async Task WritingNestedTableDoesNotMutateTheCell()
    {
        WordDocument document = WordDocument.Create();
        TableCell cell = document.Sections[0].AddTable(1, 1)[0, 0];
        cell.Blocks.Clear();
        cell.AddTable(1, 1)[0, 0].SetText("nested");
        using MemoryStream saved = await DocumentFixture.SaveAsync(document);
        OpenXmlAssert.Valid(saved, "nested table");
        Assert.Single(cell.Blocks);
        Assert.Equal("nested", document.GetText());
    }
}
