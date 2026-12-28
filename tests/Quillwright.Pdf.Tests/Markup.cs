using System.Globalization;
using System.IO.Compression;
using System.Text;
using Inkwright.Text;
using Quillwright.Model;
using Xunit;

namespace Quillwright.Pdf.Tests;

/// <summary>
/// Builds a document out of WordprocessingML, for what a file can say and the model cannot author:
/// positional tabs, groups of shapes, frames, art borders.
/// </summary>
/// <remarks>
/// The stage is an A4 page with inch margins, so the text runs from 72 to 523.3 points, set in
/// eleven-point Arial with no spacing. An image is always there under the relationship
/// <c>image</c>, both for the body and for every header and footer.
/// </remarks>
internal static class Markup
{
    public const string Page =
        "<w:pgSz w:w=\"11906\" w:h=\"16838\"/>" +
        "<w:pgMar w:top=\"1440\" w:right=\"1440\" w:bottom=\"1440\" w:left=\"1440\" w:header=\"708\" w:footer=\"708\" w:gutter=\"0\"/>";

    public const string PageBreak = "<w:p><w:r><w:br w:type=\"page\"/></w:r></w:p>";

    public const string Square = "<wp:wrapSquare wrapText=\"bothSides\"/>";

    private const string Word = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    private const string Office = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private const string Package = "http://schemas.openxmlformats.org/package/2006";

    private const string Namespaces =
        "xmlns:w=\"" + Word + "\" xmlns:r=\"" + Office + "\" " +
        "xmlns:wp=\"http://schemas.openxmlformats.org/drawingml/2006/wordprocessingDrawing\" " +
        "xmlns:a=\"http://schemas.openxmlformats.org/drawingml/2006/main\" " +
        "xmlns:pic=\"http://schemas.openxmlformats.org/drawingml/2006/picture\" " +
        "xmlns:wps=\"http://schemas.microsoft.com/office/word/2010/wordprocessingShape\" " +
        "xmlns:wpg=\"http://schemas.microsoft.com/office/word/2010/wordprocessingGroup\" " +
        "xmlns:mc=\"http://schemas.openxmlformats.org/markup-compatibility/2006\" " +
        "xmlns:w14=\"http://schemas.microsoft.com/office/word/2010/wordml\" " +
        "xmlns:v=\"urn:schemas-microsoft-com:vml\" xmlns:o=\"urn:schemas-microsoft-com:office:office\"";

    /// <summary>A run of text.</summary>
    public static string Text(string text, string properties = "") =>
        $"<w:r><w:rPr>{properties}</w:rPr><w:t xml:space=\"preserve\">{text}</w:t></w:r>";

    /// <summary>A paragraph holding the given runs.</summary>
    public static string Paragraph(string runs, string properties = "") =>
        $"<w:p><w:pPr>{properties}</w:pPr>{runs}</w:p>";

    /// <summary>A paragraph holding plain text.</summary>
    public static string Line(string text, string properties = "") => Paragraph(Text(text), properties);

    public static string Tab => "<w:r><w:tab/></w:r>";

    public static string PositionalTab(string alignment, string relativeTo = "margin", string leader = "none") =>
        $"<w:r><w:ptab w:relativeTo=\"{relativeTo}\" w:alignment=\"{alignment}\" w:leader=\"{leader}\"/></w:r>";

    /// <summary>A field that nobody has computed: it has neither a separator nor a result.</summary>
    public static string BareField(string instruction) =>
        "<w:r><w:fldChar w:fldCharType=\"begin\"/></w:r>" +
        $"<w:r><w:instrText xml:space=\"preserve\">{instruction}</w:instrText></w:r>" +
        "<w:r><w:fldChar w:fldCharType=\"end\"/></w:r>";

    /// <summary>A floating object, placed in points.</summary>
    public static string Floating(
        double x, double y, double width, double height, string graphic,
        string wrap = "<wp:wrapNone/>", string horizontal = "page", string vertical = "page") =>
        "<w:r><w:drawing><wp:anchor distT=\"0\" distB=\"0\" distL=\"0\" distR=\"0\" simplePos=\"0\" relativeHeight=\"2\" " +
        "behindDoc=\"0\" locked=\"0\" layoutInCell=\"1\" allowOverlap=\"1\"><wp:simplePos x=\"0\" y=\"0\"/>" +
        $"<wp:positionH relativeFrom=\"{horizontal}\"><wp:posOffset>{Emu(x)}</wp:posOffset></wp:positionH>" +
        $"<wp:positionV relativeFrom=\"{vertical}\"><wp:posOffset>{Emu(y)}</wp:posOffset></wp:positionV>" +
        $"<wp:extent cx=\"{Emu(width)}\" cy=\"{Emu(height)}\"/>{wrap}<wp:docPr id=\"1\" name=\"Drawing\"/>" +
        $"<wp:cNvGraphicFramePr/><a:graphic>{graphic}</a:graphic></wp:anchor></w:drawing></w:r>";

    /// <summary>The image that is always there, for <see cref="Floating"/>.</summary>
    public static string Image(double width, double height, string crop = "", string effects = "", string shape = "") =>
        "<a:graphicData uri=\"http://schemas.openxmlformats.org/drawingml/2006/picture\"><pic:pic>" +
        "<pic:nvPicPr><pic:cNvPr id=\"0\" name=\"logo\"/><pic:cNvPicPr/></pic:nvPicPr>" +
        $"<pic:blipFill><a:blip r:embed=\"image\">{effects}</a:blip>{crop}<a:stretch><a:fillRect/></a:stretch></pic:blipFill>" +
        $"<pic:spPr><a:xfrm><a:off x=\"0\" y=\"0\"/><a:ext cx=\"{Emu(width)}\" cy=\"{Emu(height)}\"/></a:xfrm>" +
        $"<a:prstGeom prst=\"rect\"><a:avLst/></a:prstGeom>{shape}</pic:spPr></pic:pic></a:graphicData>";

    /// <summary>A text box on its own, for <see cref="Floating"/>.</summary>
    public static string TextBox(
        double width, double height, string content, string shape = "", string body = "", string geometry = "rect", string transform = "") =>
        "<a:graphicData uri=\"http://schemas.microsoft.com/office/word/2010/wordprocessingShape\">" +
        Member(0, 0, width, height, content, shape, body, geometry, transform) + "</a:graphicData>";

    /// <summary>One shape of a group, in the group's own coordinates.</summary>
    public static string Member(
        double x, double y, double width, double height, string content,
        string shape = "", string body = "", string geometry = "rect", string transform = "") =>
        $"<wps:wsp><wps:cNvSpPr/><wps:spPr><a:xfrm {transform}><a:off x=\"{Emu(x)}\" y=\"{Emu(y)}\"/>" +
        $"<a:ext cx=\"{Emu(width)}\" cy=\"{Emu(height)}\"/></a:xfrm><a:prstGeom prst=\"{geometry}\"><a:avLst/></a:prstGeom>{shape}</wps:spPr>" +
        $"<wps:txbx><w:txbxContent>{content}</w:txbxContent></wps:txbx><wps:bodyPr {body}/></wps:wsp>";

    /// <summary>A group whose own coordinates are twice the size of the room it is given.</summary>
    public static string Group(double width, double height, params string[] members) =>
        "<a:graphicData uri=\"http://schemas.microsoft.com/office/word/2010/wordprocessingGroup\"><wpg:wgp><wpg:cNvGrpSpPr/><wpg:grpSpPr>" +
        $"<a:xfrm><a:off x=\"0\" y=\"0\"/><a:ext cx=\"{Emu(width)}\" cy=\"{Emu(height)}\"/><a:chOff x=\"0\" y=\"0\"/>" +
        $"<a:chExt cx=\"{Emu(width * 2)}\" cy=\"{Emu(height * 2)}\"/></a:xfrm></wpg:grpSpPr>{string.Concat(members)}</wpg:wgp></a:graphicData>";

    /// <summary>Loads a document made of the given markup.</summary>
    /// <param name="body">The blocks of the body.</param>
    /// <param name="section">The last section's properties, the page size and the margins included.</param>
    /// <param name="settings">The document settings.</param>
    /// <param name="numbering">The content of the numbering part.</param>
    /// <param name="theme">The font scheme of the theme part.</param>
    /// <param name="furniture">
    /// Headers and footers by name, which starts with the kind and is also the relationship id.
    /// </param>
    public static WordDocument Load(
        string body, string section = Page, string settings = "", string? numbering = null, string? theme = null,
        params (string Name, string Blocks)[] furniture)
    {
        var types = new StringBuilder(
            "<Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/>" +
            "<Default Extension=\"xml\" ContentType=\"application/xml\"/><Default Extension=\"png\" ContentType=\"image/png\"/>");
        var links = new StringBuilder(Link("image", "image", "media/image1.png"));
        var parts = new Dictionary<string, byte[]>(StringComparer.Ordinal)
        {
            ["word/media/image1.png"] = Pixels.Png(60, 20),
        };

        Add("document.xml", "document.main", $"<w:document {Namespaces}><w:body>{body}<w:sectPr>{section}</w:sectPr></w:body></w:document>", null);
        Add("settings.xml", "settings", $"<w:settings {Namespaces}>{settings}</w:settings>", "settings");
        Add(
            "styles.xml", "styles",
            $"<w:styles {Namespaces}><w:docDefaults><w:rPrDefault><w:rPr>" +
            "<w:rFonts w:ascii=\"Arial\" w:hAnsi=\"Arial\" w:cs=\"Arial\" w:eastAsia=\"Arial\"/><w:sz w:val=\"22\"/><w:szCs w:val=\"22\"/>" +
            "</w:rPr></w:rPrDefault><w:pPrDefault/></w:docDefaults>" +
            "<w:style w:type=\"paragraph\" w:default=\"1\" w:styleId=\"Normal\"><w:name w:val=\"Normal\"/></w:style></w:styles>",
            "styles");

        if (numbering is not null)
            Add("numbering.xml", "numbering", $"<w:numbering {Namespaces}>{numbering}</w:numbering>", "numbering");

        if (theme is not null)
        {
            parts["word/theme/theme1.xml"] = Bytes(
                "<a:theme xmlns:a=\"http://schemas.openxmlformats.org/drawingml/2006/main\" name=\"T\"><a:themeElements>" +
                $"<a:fontScheme name=\"F\">{theme}</a:fontScheme></a:themeElements></a:theme>");
            types.Append("<Override PartName=\"/word/theme/theme1.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.theme+xml\"/>");
            links.Append(Link("theme", "theme", "theme/theme1.xml"));
        }

        foreach ((string name, string blocks) in furniture)
        {
            string kind = name.StartsWith("header", StringComparison.Ordinal) ? "header" : "footer";
            string root = kind == "header" ? "hdr" : "ftr";
            Add(name + ".xml", kind, $"<w:{root} {Namespaces}>{blocks}</w:{root}>", kind, name);
            parts[$"word/_rels/{name}.xml.rels"] = Relationships(
                Link("image", "image", "media/image1.png") +
                $"<Relationship Id=\"site\" Type=\"{Office}/hyperlink\" Target=\"https://example.org/\" TargetMode=\"External\"/>");
        }

        parts["[Content_Types].xml"] = Bytes($"<Types xmlns=\"{Package}/content-types\">{types}</Types>");
        parts["_rels/.rels"] = Relationships(Link("rId1", "officeDocument", "word/document.xml"));
        parts["word/_rels/document.xml.rels"] = Relationships(links.ToString());

        return Open(parts);

        void Add(string name, string type, string xml, string? relationship, string? id = null)
        {
            parts["word/" + name] = Bytes(xml);
            types.Append(CultureInfo.InvariantCulture,
                $"<Override PartName=\"/word/{name}\" ContentType=\"application/vnd.openxmlformats-officedocument.wordprocessingml.{type}+xml\"/>");
            if (relationship is not null)
                links.Append(Link(id ?? relationship, relationship, name));
        }
    }

    /// <summary>The page setup with references to headers and footers in front of it.</summary>
    /// <param name="references">Pairs of a slot, such as <c>first</c>, and the name of the part.</param>
    public static string PageWith(params (string Slot, string Name)[] references) =>
        string.Concat(references.Select(static reference =>
            $"<w:{reference.Name[..6]}Reference w:type=\"{reference.Slot}\" r:id=\"{reference.Name}\"/>")) + Page;

    /// <summary>Where a word starts and where it ends, for a word the page holds in one piece.</summary>
    /// <param name="rendered">The rendered document.</param>
    /// <param name="word">The word, which no other word of the page contains.</param>
    /// <param name="page">The page, counted from zero.</param>
    public static (double Left, double Right, double Baseline) Find(this Rendered rendered, string word, int page = 0)
    {
        IReadOnlyList<PdfLetter> letters = rendered.Letters(page);
        for (int at = 0; at + word.Length <= letters.Count; at++)
        {
            if (string.Concat(letters.Skip(at).Take(word.Length).Select(static letter => letter.Text)) != word)
                continue;

            PdfLetter last = letters[at + word.Length - 1];
            return (letters[at].Origin.X, last.Origin.X + last.Width, letters[at].Origin.Y);
        }

        Assert.Fail($"'{word}' is not on page {page + 1}, which reads: {rendered.Text(page)}");
        return default;
    }

    private static string Emu(double points) =>
        ((long)Math.Round(points * 12700)).ToString(CultureInfo.InvariantCulture);

    private static string Link(string id, string type, string target) =>
        $"<Relationship Id=\"{id}\" Type=\"{Office}/{type}\" Target=\"{target}\"/>";

    private static byte[] Relationships(string links) =>
        Bytes($"<Relationships xmlns=\"{Package}/relationships\">{links}</Relationships>");

    private static byte[] Bytes(string xml) =>
        Encoding.UTF8.GetBytes("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>" + xml);

    private static WordDocument Open(Dictionary<string, byte[]> parts)
    {
        var buffer = new MemoryStream();
        using (var archive = new ZipArchive(buffer, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach ((string name, byte[] content) in parts)
            {
                using Stream stream = archive.CreateEntry(name, CompressionLevel.Fastest).Open();
                stream.Write(content);
            }
        }

        buffer.Position = 0;
        return WordDocument.LoadAsync(buffer).AsTask().GetAwaiter().GetResult();
    }
}
