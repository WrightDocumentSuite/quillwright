using Quillwright.Editing;
using Quillwright.Model;

namespace Quillwright.Tests;

public class SearchAndControlTests
{
    [Fact]
    public async Task KnownPropertyChangesPreserveControlTypesAndBindings()
    {
        WordDocument document = WordDocument.Create();
        document.Sections[0].Blocks.Add(new RawBlock("""
            <w:sdt><w:sdtPr><w:tag w:val="old"/><w:id w:val="123"/>
            <w:dataBinding w:xpath="/test" w:storeItemID="{55AF091B-3C7A-41E3-B477-F2FDAA23CFDA}"/>
            </w:sdtPr><w:sdtContent><w:p><w:sdt><w:sdtPr><w:alias w:val="title"/>
            <w:tag w:val="inline"/><w:id w:val="456"/><w:text/></w:sdtPr>
            <w:sdtContent><w:r><w:t>fee</w:t></w:r></w:sdtContent></w:sdt></w:p></w:sdtContent></w:sdt>
            """));
        WordDocument loaded = await DocumentFixture.RoundTripAsync(document);
        BlockContentControl block = Assert.IsType<BlockContentControl>(loaded.Blocks.Single());
        InlineContentControl inline = Assert.IsType<InlineContentControl>(loaded.Paragraphs.Single().Ranges.Single().Range);
        (block.Tag, block.Alias, block.Id) = ("A&B", "title", 1);
        (inline.Tag, inline.Alias, inline.Id) = ("line", null, 2);
        WordDocument saved = await DocumentFixture.RoundTripAsync(loaded);
        block = Assert.IsType<BlockContentControl>(saved.Blocks.Single());
        inline = Assert.IsType<InlineContentControl>(saved.Paragraphs.Single().Ranges.Single().Range);
        Assert.Equal(("A&B", "title", (int?)1), (block.Tag, block.Alias, block.Id));
        Assert.Equal(("line", (string?)null, (int?)2), (inline.Tag, inline.Alias, inline.Id));
        Assert.Contains("/test", block.PropertiesXml, StringComparison.Ordinal);
        Assert.Contains("w:text", inline.PropertiesXml, StringComparison.Ordinal);
    }

    [Fact]
    public void LiteralPricesAndRegexGroupsUseDifferentReplacementRules()
    {
        WordDocument document = WordDocument.Create();
        Paragraph p = document.Sections[0].AddParagraph("{{price}} plus tax");
        Assert.Equal(1, document.Replace("{{price}}", "$0.50"));
        Assert.Equal(1, p.Replace("tax", "$$ $&"));
        Assert.Equal("$0.50 plus $$ $&", p.Text);
        Assert.Equal(1, p.Replace("(plus)", "[$1]", new SearchOptions { IsRegex = true }));
        Assert.Equal("$0.50 [plus] $$ $&", p.Text);
    }

    [Fact]
    public async Task ReplacingCurrentValuesLeavesTheRejectedVersionAlone()
    {
        WordDocument document = WordDocument.Create();
        document.Sections[0].AddParagraph("100");
        using (document.TrackChanges("Author"))
            document.Replace("100", "120");
        Assert.Equal(0, document.Replace("100", "999"));
        WordDocument loaded = await DocumentFixture.RoundTripAsync(document);
        Assert.Empty(loaded.Find("100"));
        Assert.Single(loaded.Find("100", new SearchOptions { IncludeDeletedText = true }));
        Assert.Equal(0, loaded.Replace("100", "999"));
        loaded.RejectAllRevisions();
        Assert.Equal("100", loaded.GetText());
    }
}
