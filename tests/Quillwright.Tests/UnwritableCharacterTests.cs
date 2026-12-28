using System.IO.Compression;
using System.Xml;
using Quillwright.Editing;
using Quillwright.Model;

namespace Quillwright.Tests;

/// <summary>
/// XML 1.0 has no way to write some characters, not even as a reference (§2.2). Text that holds one
/// is saved without it, because a package no parser reads back is worse than a character lost.
/// </summary>
public class UnwritableCharacterTests
{
    public static TheoryData<int> Characters => [0x0000, 0x0001, 0x0008, 0x000B, 0x000C, 0x001F, 0xFFFE, 0xFFFF];

    [Theory]
    [MemberData(nameof(Characters))]
    public async Task ACharacterXmlCannotCarry_IsLeftOut(int character)
    {
        string text = $"before{(char)character}after";
        WordDocument document = WordDocument.Create();
        document.Properties.Title = text;
        document.Sections[0].AddParagraph(text);
        document.Sections[0].Headers.GetOrCreate().AddParagraph(text);
        document.AddComment(document.Paragraphs.First(), 0, 3, text, text, "AB");

        using MemoryStream saved = await DocumentFixture.SaveAsync(document);

        AssertWellFormed(saved);
        saved.Position = 0;
        WordDocument reloaded = await WordDocument.LoadAsync(saved, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Contains("beforeafter", reloaded.Sections[0].Headers.GetOrCreate().GetText(), StringComparison.Ordinal);
        Assert.Contains("oreafter", reloaded.GetText(), StringComparison.Ordinal);
        Assert.Equal("beforeafter", reloaded.Properties.Title);
    }

    [Theory]
    [MemberData(nameof(Characters))]
    public async Task TheAuthorOfATrackedChange_IsWrittenWithoutIt(int character)
    {
        WordDocument document = WordDocument.Create();
        Paragraph paragraph = document.Sections[0].AddParagraph("Kept and removed");
        using (document.TrackChanges($"Ada{(char)character} <L>"))
        {
            paragraph.ReplaceText(0, 4, "Left");
            document.Sections[0].AddParagraph("Added, which marks the paragraph itself");
        }

        using MemoryStream saved = await DocumentFixture.SaveAsync(document);

        AssertWellFormed(saved);
        string part = OpenXmlAssert.ReadPart(saved, "word/document.xml");
        Assert.Equal(part.Split("w:author=").Length, part.Split("w:author=\"Ada &lt;L&gt;\"").Length);
        Assert.Contains("<w:rPr><w:ins ", part, StringComparison.Ordinal);
    }

    private static void AssertWellFormed(MemoryStream package)
    {
        package.Position = 0;
        using var archive = new ZipArchive(package, ZipArchiveMode.Read, leaveOpen: true);
        foreach (ZipArchiveEntry entry in archive.Entries.Where(static entry => entry.Name.EndsWith(".xml", StringComparison.Ordinal)))
        {
            using var reader = XmlReader.Create(entry.Open());
            while (reader.Read())
            {
                // Reading to the end is the whole test: a stray character throws.
            }
        }
    }
}
