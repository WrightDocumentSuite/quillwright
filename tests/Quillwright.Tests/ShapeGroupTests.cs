using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using Quillwright.Editing;
using Quillwright.Model;

namespace Quillwright.Tests;

/// <summary>
/// A group of shapes is one drawing with several text boxes in it, each of them a container of its
/// own, however alike their words are.
/// </summary>
/// <remarks>
/// The group is written twice, as Word writes it: once as a drawing and once as the VML an older
/// reader falls back to. An edit to one text box has to reach that box's own copy in the fallback
/// and no other.
/// </remarks>
public class ShapeGroupTests
{
    [Fact]
    public async Task EveryMemberOfAGroup_IsATextBoxOfItsOwn()
    {
        WordDocument document = await GroupAsync(["SAME", "SAME"], ["SAME", "SAME"]);

        Shape shape = ShapeOf(document);
        Assert.Equal(2, shape.TextBoxes.Count);
        Assert.Same(shape.TextBoxes[0], shape.Content);
        Assert.Equal(["SAME", "SAME"], shape.TextBoxes.Select(static box => box.GetText()));
        Assert.Equal(2, document.AllContainers.OfType<TextBox>().Count());
    }

    [Fact]
    public async Task AnEditToOneMember_LeavesTheOthersAlone()
    {
        WordDocument document = await GroupAsync(["SAME", "SAME"], ["SAME", "SAME"]);
        ShapeOf(document).TextBoxes[1].Paragraphs.First().ReplaceText(0, 4, "EDITED");

        string part = await SavedPartAsync(document);

        // Once in the drawing and once in the fallback, each time in second place.
        Assert.Equal(["SAME", "EDITED", "SAME", "EDITED"], Texts(part));
    }

    [Fact]
    public async Task ReplacingText_ReachesEveryMember()
    {
        WordDocument document = await GroupAsync(["ONE", "TWO"], ["ONE", "TWO"]);

        Assert.Equal(1, document.Replace("TWO", "SECOND"));

        Assert.Equal(["ONE", "SECOND", "ONE", "SECOND"], Texts(await SavedPartAsync(document)));
        Assert.Contains("ONE", document.GetText(), StringComparison.Ordinal);
        Assert.Contains("SECOND", document.GetText(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task AFallbackThatSaysSomethingElse_IsNotRewritten()
    {
        WordDocument document = await GroupAsync(["ONE", "TWO"], ["ONE", "OLDER"]);
        ShapeOf(document).TextBoxes[0].Paragraphs.First().ReplaceText(0, 3, "FIRST");
        ShapeOf(document).TextBoxes[1].Paragraphs.First().ReplaceText(0, 3, "SECOND");

        Assert.Equal(["FIRST", "SECOND", "FIRST", "OLDER"], Texts(await SavedPartAsync(document)));
    }

    [Fact]
    public async Task AGroupLeftAlone_IsSavedTheSameTwice()
    {
        WordDocument document = await GroupAsync(["ONE", "TWO"], ["ONE", "TWO"]);
        using MemoryStream once = await DocumentFixture.SaveAsync(document);
        using MemoryStream twice = await DocumentFixture.SaveAsync(await LoadAsync(once));

        string part = OpenXmlAssert.ReadPart(once, "word/document.xml");
        Assert.Contains("<wpg:wgp", part, StringComparison.Ordinal);
        Assert.Contains("<v:group", part, StringComparison.Ordinal);
        Assert.Equal(part, OpenXmlAssert.ReadPart(twice, "word/document.xml"));
    }

    [Fact]
    public async Task AGroupCopiedIntoAnotherDocument_KeepsEveryMember()
    {
        WordDocument target = WordDocument.Create();
        target.Sections[0].AddParagraph("Before");

        target.Append(await GroupAsync(["ONE", "TWO"], ["ONE", "TWO"]));

        Assert.Equal(["ONE", "TWO"], ShapeOf(target).TextBoxes.Select(static box => box.GetText()));
        Assert.All(ShapeOf(target).TextBoxes, box => Assert.Same(target, box.Document));
    }

    private static Shape ShapeOf(WordDocument document) =>
        document.Paragraphs.SelectMany(static paragraph => paragraph.Objects).Select(static anchored => anchored.Object).OfType<Shape>().Single();

    private static IEnumerable<string> Texts(string part) =>
        Regex.Matches(part, "<w:t(?: [^>]*)?>([^<]*)</w:t>").Select(static match => match.Groups[1].Value);

    private static async Task<string> SavedPartAsync(WordDocument document)
    {
        using MemoryStream saved = await DocumentFixture.SaveAsync(document);
        string part = OpenXmlAssert.ReadPart(saved, "word/document.xml");
        OpenXmlAssert.Valid(saved, "a group of shapes");
        return part;
    }

    private static async Task<WordDocument> LoadAsync(MemoryStream package)
    {
        package.Position = 0;
        return await WordDocument.LoadAsync(package, cancellationToken: TestContext.Current.CancellationToken);
    }

    private static async Task<WordDocument> GroupAsync(string[] words, string[] fallback)
    {
        const string Namespaces =
            "xmlns:mc=\"http://schemas.openxmlformats.org/markup-compatibility/2006\" " +
            "xmlns:wp=\"http://schemas.openxmlformats.org/drawingml/2006/wordprocessingDrawing\" " +
            "xmlns:a=\"http://schemas.openxmlformats.org/drawingml/2006/main\" " +
            "xmlns:wpg=\"http://schemas.microsoft.com/office/word/2010/wordprocessingGroup\" " +
            "xmlns:wps=\"http://schemas.microsoft.com/office/word/2010/wordprocessingShape\" " +
            "xmlns:v=\"urn:schemas-microsoft-com:vml\"";

        static string Content(string text) => $"<w:txbxContent><w:p><w:r><w:t>{text}</w:t></w:r></w:p></w:txbxContent>";

        string members = string.Concat(words.Select(static (text, i) =>
            $"<wps:wsp><wps:cNvPr id=\"{i + 2}\" name=\"Box {i}\"/><wps:cNvSpPr/><wps:spPr><a:xfrm><a:off x=\"{i * 1200000}\" y=\"0\"/>" +
            "<a:ext cx=\"1000000\" cy=\"600000\"/></a:xfrm><a:prstGeom prst=\"rect\"><a:avLst/></a:prstGeom></wps:spPr>" +
            $"<wps:txbx>{Content(text)}</wps:txbx><wps:bodyPr/></wps:wsp>"));
        string older = string.Concat(fallback.Select(static (text, i) =>
            $"<v:rect style=\"position:absolute;left:{i * 1200};top:0;width:1000;height:600\"><v:textbox>{Content(text)}</v:textbox></v:rect>"));
        string paragraph =
            $"<w:p><w:r><mc:AlternateContent {Namespaces}><mc:Choice Requires=\"wpg\"><w:drawing>" +
            "<wp:inline><wp:extent cx=\"2200000\" cy=\"600000\"/><wp:docPr id=\"1\" name=\"Group\"/><wp:cNvGraphicFramePr/><a:graphic>" +
            "<a:graphicData uri=\"http://schemas.microsoft.com/office/word/2010/wordprocessingGroup\"><wpg:wgp><wpg:cNvGrpSpPr/><wpg:grpSpPr>" +
            "<a:xfrm><a:off x=\"0\" y=\"0\"/><a:ext cx=\"2200000\" cy=\"600000\"/><a:chOff x=\"0\" y=\"0\"/><a:chExt cx=\"2200000\" cy=\"600000\"/></a:xfrm>" +
            $"</wpg:grpSpPr>{members}</wpg:wgp></a:graphicData></a:graphic></wp:inline></w:drawing></mc:Choice>" +
            $"<mc:Fallback><w:pict><v:group style=\"width:173pt;height:47pt\" coordsize=\"2200,600\">{older}</v:group></w:pict></mc:Fallback>" +
            "</mc:AlternateContent></w:r></w:p>";

        using MemoryStream package = await DocumentFixture.SaveAsync(WordDocument.Create());
        using (var archive = new ZipArchive(package, ZipArchiveMode.Update, leaveOpen: true))
        {
            ZipArchiveEntry entry = archive.GetEntry("word/document.xml")!;
            string part;
            using (var reader = new StreamReader(entry.Open(), Encoding.UTF8))
                part = await reader.ReadToEndAsync(TestContext.Current.CancellationToken);

            entry.Delete();
            using var writer = new StreamWriter(archive.CreateEntry("word/document.xml").Open(), new UTF8Encoding(false));
            await writer.WriteAsync(part.Insert(part.IndexOf("<w:sectPr", StringComparison.Ordinal), paragraph));
        }

        return await LoadAsync(package);
    }
}
