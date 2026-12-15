using System.Text;
using System.Xml;
using System.Xml.Linq;
using Quillwright.Model;
using Quillwright.Primitives;
using Quillwright.Styles;

namespace Quillwright.Formats;

/// <summary>Reads block-level content — paragraphs, tables and block content controls — into a container.</summary>
internal sealed partial class BodyReader
{
    private readonly LoadContext _context;

    /// <summary>Creates a reader bound to a load in progress.</summary>
    public BodyReader(LoadContext context) => _context = context;

    /// <summary>Reads the children of a container element such as <c>w:body</c> or <c>w:tc</c>.</summary>
    public void ReadBlocks(XmlReader xml, BlockContainer container) =>
        XmlHelp.ForEachChild(xml, (reader, name) => ReadBlock(reader, name, container));

    /// <summary>Reads one block element, consuming it, and returns it without attaching it anywhere.</summary>
    public Block? ReadBlockElement(XmlReader xml, string name) => name switch
    {
        "p" => ReadParagraph(xml),
        "tbl" => ReadTable(xml),
        "sdt" => ReadBlockContentControl(xml),
        "AlternateContent" when xml.NamespaceURI == DocxSchema.NsMarkupCompatibility => ReadAlternateBlock(xml),
        _ => new RawBlock(xml.ReadOuterXml()),
    };

    private void ReadBlock(XmlReader xml, string name, BlockContainer container)
    {
        switch (name)
        {
            case "p":
                container.Blocks.Add(ReadParagraph(xml));
                return;
            case "tbl":
                container.Blocks.Add(ReadTable(xml));
                return;
            case "sdt":
                container.Blocks.Add(ReadBlockContentControl(xml));
                return;
            case "AlternateContent" when xml.NamespaceURI == DocxSchema.NsMarkupCompatibility:
                container.Blocks.Add(ReadAlternateBlock(xml));
                return;
            case "sectPr":
                // Handled by the caller, which owns the section split.
                xml.Skip();
                return;
            default:
                container.Blocks.Add(new RawBlock(xml.ReadOuterXml()));
                return;
        }
    }

    /// <summary>Reads a <c>w:p</c> element, consuming it.</summary>
    public Paragraph ReadParagraph(XmlReader xml)
    {
        var paragraph = new Paragraph { Attributes = XmlHelp.CaptureAttributes(xml) };
        XmlHelp.ForEachChild(xml, (reader, name) =>
        {
            if (name == "pPr")
            {
                ParagraphProperties properties = ParagraphFormatReader.Read(reader);
                paragraph.Format = properties.Format;
                paragraph.MarkFormat = properties.MarkFormat;
                paragraph.SectionBreak = properties.Section;
                return;
            }

            ReadInline(reader, name, paragraph);
        });

        return paragraph;
    }

    // Only consume the two complete pairs immediately straddling a control. Unrelated
    // custom XML range marks must remain untouched, even when they surround an SDT.
    internal static void RestoreControlChanges(BlockCollection blocks)
    {
        for (int i = blocks.Count - 2; i > 0; i--)
        {
            if (blocks[i] is not BlockContentControl control || control.Blocks.Count < 2 ||
                blocks[i - 1] is not RawBlock before || blocks[i + 1] is not RawBlock after ||
                control.Blocks[0] is not RawBlock start || control.Blocks[^1] is not RawBlock end ||
                !before.Xml.Contains("customXml", StringComparison.Ordinal))
                continue;

            XElement first = XElement.Parse(before.Xml);
            XNamespace w = first.Name.Namespace;
            if (first.Name.LocalName is not ("customXmlDelRangeStart" or "customXmlInsRangeStart") ||
                w.NamespaceName is not (DocxSchema.NsWord or DocxSchema.NsWordStrict))
                continue;
            string prefix = first.Name.LocalName[..^5];
            XElement last = XElement.Parse(end.Xml);
            if (last.Name != first.Name || !Pair(first, start, out int a) || !Pair(last, after, out int b) || a == b)
                continue;

            RevisionKind kind = prefix == "customXmlDelRange" ? RevisionKind.Deleted : RevisionKind.Inserted;
            control.Change = new ControlChange(kind, Math.Max(a, b), before.Xml, start.Xml, end.Xml, after.Xml);
            control.Blocks.RemoveAt(control.Blocks.Count - 1);
            control.Blocks.RemoveAt(0);
            blocks.RemoveAt(i + 1);
            blocks.RemoveAt(i - 1);
            i--;

            bool Pair(XElement opening, RawBlock closing, out int id)
            {
                XElement element = XElement.Parse(closing.Xml);
                return int.TryParse((string?)opening.Attribute(w + "id"), out id) &&
                    element.Name == w + (prefix + "End") &&
                    int.TryParse((string?)element.Attribute(w + "id"), out int other) && other == id;
            }
        }
    }

    private BlockContentControl ReadBlockContentControl(XmlReader xml)
    {
        var control = new BlockContentControl();
        XmlHelp.ForEachChild(xml, (reader, name) =>
        {
            switch (name)
            {
                case "sdtPr":
                    control.PropertiesXml = reader.ReadOuterXml();
                    ReadControlProperties(control.PropertiesXml, out string? tag, out string? alias, out int? id);
                    (control.Tag, control.Alias, control.Id) = (tag, alias, id);
                    control.LoadedProperties = (tag, alias, id);
                    return;
                case "sdtEndPr":
                    control.EndPropertiesXml = reader.ReadOuterXml();
                    return;
                case "sdtContent":
                    ReadBlocks(reader, control.Content);
                    return;
                default:
                    reader.Skip();
                    return;
            }
        });

        return control;
    }

    /// <summary>Reads a <c>w:tbl</c> element, consuming it.</summary>
    public Table ReadTable(XmlReader xml)
    {
        var table = new Table { Attributes = XmlHelp.CaptureAttributes(xml) };
        XmlHelp.ForEachChild(xml, (reader, name) =>
        {
            switch (name)
            {
                case "tblPr":
                    table.Format = TableFormatReader.ReadTable(reader);
                    return;
                case "tblGrid":
                    ReadGrid(reader, table);
                    return;
                case "tr":
                    table.Rows.Add(ReadRow(reader));
                    return;
                default:
                    string xml = reader.ReadOuterXml();
                    if (name == "sdt" && ReadWrapped(xml, "tr", ReadRow, out TableWrapper? wrapper) is { } row)
                    {
                        row.Wrapper = wrapper;
                        table.Rows.Add(row);
                    }
                    else
                    {
                        (table.Markup ??= new()).Fragments.Add((table.Rows.Count, xml));
                    }
                    return;
            }
        });

        return table;
    }

    private static void ReadGrid(XmlReader xml, Table table) =>
        XmlHelp.ForEachChild(xml, (reader, name) =>
        {
            if (name == "gridCol")
                table.Grid.Add(XmlHelp.AttrTwips(reader, "w") ?? Length.Zero);
            else if (name == "tblGridChange")
            {
                table.GridChangeXml = reader.ReadOuterXml();
                return;
            }

            reader.Skip();
        });

    private TableRow ReadRow(XmlReader xml)
    {
        var row = new TableRow { Attributes = XmlHelp.CaptureAttributes(xml) };
        XmlHelp.ForEachChild(xml, (reader, name) =>
        {
            switch (name)
            {
                case "tblPrEx":
                    row.PropertyExceptionsXml = reader.ReadOuterXml();
                    return;
                case "trPr":
                    row.Format = TableFormatReader.ReadRow(reader);
                    return;
                case "tc":
                    row.Cells.Add(ReadCell(reader));
                    return;
                default:
                    string xml = reader.ReadOuterXml();
                    if (name == "sdt" && ReadWrapped(xml, "tc", ReadCell, out TableWrapper? wrapper) is { } cell)
                    {
                        cell.Wrapper = wrapper;
                        row.Cells.Add(cell);
                    }
                    else
                    {
                        (row.Markup ??= new()).Fragments.Add((row.Cells.Count, xml));
                    }
                    return;
            }
        });

        return row;
    }

    private static T? ReadWrapped<T>(string markup, string name, Func<XmlReader, T> read, out TableWrapper? wrapper)
        where T : class
    {
        wrapper = null;
        // XmlHelp uses line and column to check that a handler consumed its child.
        XElement root = XElement.Parse(markup, LoadOptions.PreserveWhitespace | LoadOptions.SetLineInfo);
        XNamespace w = root.Name.Namespace;
        if (root.Element(w + "sdtContent")?.Elements().Take(2).ToArray() is not [XElement child] ||
            child.Name != w + name)
            return null;

        using XmlReader reader = child.CreateReader();
        reader.MoveToContent();
        T item = read(reader);
        // Keep all wrapper metadata and namespaces, substituting only the modelled child.
        string marker = Guid.NewGuid().ToString("N");
        child.ReplaceWith(new XComment(marker));
        string shell = root.ToString(SaveOptions.DisableFormatting);
        string separator = $"<!--{marker}-->";
        int at = shell.IndexOf(separator, StringComparison.Ordinal);
        wrapper = new TableWrapper(shell[..at], shell[(at + separator.Length)..]);
        return item;
    }

    private TableCell ReadCell(XmlReader xml)
    {
        var cell = new TableCell { Attributes = XmlHelp.CaptureAttributes(xml) };
        XmlHelp.ForEachChild(xml, (reader, name) =>
        {
            if (name == "tcPr")
            {
                cell.Format = TableFormatReader.ReadCell(reader);
                return;
            }

            ReadBlock(reader, name, cell);
        });

        return cell;
    }

    private static void ReadControlProperties(string propertiesXml, out string? tag, out string? alias, out int? id)
    {
        tag = null;
        alias = null;
        id = null;

        using var reader = XmlReader.Create(new StringReader(propertiesXml), Xml.XmlDefaults.ReaderSettings);
        while (reader.Read())
        {
            if (reader.NodeType != XmlNodeType.Element || reader.Depth != 1)
                continue;
            switch (reader.LocalName)
            {
                case "tag":
                    tag = XmlHelp.Val(reader);
                    break;
                case "alias":
                    alias = XmlHelp.Val(reader);
                    break;
                case "id":
                    id ??= XmlHelp.ValInt(reader);
                    break;
            }
        }
    }

    private static string BuildStartTag(XmlReader xml)
    {
        var builder = new StringBuilder("<").Append(xml.Name);
        if (xml.HasAttributes && xml.MoveToFirstAttribute())
        {
            do
            {
                builder.Append(' ').Append(xml.Name).Append("=\"")
                    .Append(System.Security.SecurityElement.Escape(xml.Value)).Append('"');
            }
            while (xml.MoveToNextAttribute());

            xml.MoveToElement();
        }

        return builder.Append('>').ToString();
    }
}
