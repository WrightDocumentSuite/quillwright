using System.Globalization;
using System.Xml.Linq;
using Quillwright.Model;
using Quillwright.Primitives;
using Quillwright.Styles;
using Quillwright.Xml;

namespace Quillwright.Formats;

/// <summary>What the body writer needs from the package layer to turn model references into markup.</summary>
internal sealed class BodyWriteContext
{
    /// <summary>Returns the relationship id of the part holding a picture's image.</summary>
    public required Func<Picture, string?> ResolvePicture { get; init; }

    /// <summary>Returns the relationship id of a hyperlink's external target.</summary>
    public required Func<Hyperlink, string?> ResolveHyperlink { get; init; }

    /// <summary>Supplies the section properties of the paragraph currently being written.</summary>
    public Func<Paragraph, (SectionProperties Properties, SectionWriteContext Context)?>? SectionBreakAt { get; init; }
}

/// <summary>
/// Writes blocks — paragraphs and tables — into a part.
/// </summary>
/// <remarks>
/// Turning a paragraph back into markup is the inverse of how it is stored: the text is one
/// buffer, and runs, wrappers and marks are offsets over it, so writing walks the offsets in
/// order and opens or closes elements at every boundary. Wrappers are kept on a stack, which
/// is what re-creates the nesting WordprocessingML requires from a flat set of ranges.
/// </remarks>
internal static class BodyWriter
{
    /// <summary>The width a table with no stated one is laid out across: a page less its margins.</summary>
    private static readonly Length DefaultTableWidth = Length.FromTwips(9360);

    /// <summary>Writes a sequence of blocks.</summary>
    public static void WriteBlocks(Utf8XmlWriter writer, IEnumerable<Block> blocks, BodyWriteContext context)
    {
        foreach (Block block in blocks)
        {
            switch (block)
            {
                case Paragraph paragraph:
                    WriteParagraph(writer, paragraph, context);
                    break;
                case Table table:
                    WriteTable(writer, table, context);
                    break;
                case BlockContentControl control:
                    WriteContentControl(writer, control, context);
                    break;
                case AlternateContentBlock alternate:
                    // The branches that were not selected come back as the bytes they arrived
                    // as, so only the one this version modelled reflects an edit.
                    writer.WriteRawXml(alternate.Prefix);
                    WriteBlocks(writer, alternate.Blocks, context);
                    writer.WriteRawXml(alternate.Suffix);
                    break;
                case RawBlock raw:
                    writer.WriteRawXml(raw.Xml);
                    break;
            }
        }
    }

    /// <summary>Writes a block-level structured document tag around its content.</summary>
    public static void WriteContentControl(Utf8XmlWriter writer, BlockContentControl control, BodyWriteContext context)
    {
        RawXml.Write(writer, control.Change?.Before);
        writer.WriteRaw("<w:sdt>"u8);
        WriteControlProperties(writer, control.PropertiesXml, control.LoadedProperties, control.Tag, control.Alias, control.Id);
        RawXml.Write(writer, control.EndPropertiesXml);
        writer.WriteRaw("<w:sdtContent>"u8);
        RawXml.Write(writer, control.Change?.InsideStart);
        WriteBlocks(writer, control.Blocks, context);
        RawXml.Write(writer, control.Change?.InsideEnd);
        writer.WriteRaw("</w:sdtContent></w:sdt>"u8);
        RawXml.Write(writer, control.Change?.After);
    }

    internal static void WriteControlProperties(Utf8XmlWriter writer, string? xml,
        (string? Tag, string? Alias, int? Id) original, string? tag, string? alias, int? id)
    {
        if (xml == null)
        {
            writer.WriteRaw("<w:sdtPr>"u8);
            WordXml.Value(writer, "alias"u8, alias);
            WordXml.Value(writer, "tag"u8, tag);
            WordXml.Value(writer, "id"u8, id);
            writer.WriteRaw("</w:sdtPr>"u8);
            return;
        }
        if (original == (tag, alias, id))
        {
            writer.WriteRawXml(xml);
            return;
        }

        // Raw properties supplied by callers can inherit the w prefix from the document.
        XElement root = XElement.Parse($"<root xmlns:w=\"{DocxSchema.NsWord}\">{xml}</root>",
            LoadOptions.PreserveWhitespace).Elements().Single();
        XNamespace w = root.Name.Namespace;
        if (original.Tag != tag)
            Set("tag", tag);
        if (original.Alias != alias)
            Set("alias", alias);
        if (original.Id != id)
            Set("id", id?.ToString(CultureInfo.InvariantCulture));
        writer.WriteRawXml(root.ToString(SaveOptions.DisableFormatting));

        void Set(string name, string? value)
        {
            XElement? property = root.Element(w + name);
            if (value == null)
                property?.Remove();
            else if (property == null)
                root.Add(new XElement(w + name, new XAttribute(w + "val", value)));
            else
                property.SetAttributeValue(w + "val", value);
        }
    }

    /// <summary>Writes one paragraph, including its properties and any section break it carries.</summary>
    public static void WriteParagraph(Utf8XmlWriter writer, Paragraph paragraph, BodyWriteContext context)
    {
        writer.WriteRaw("<w:p"u8);
        if (paragraph.Attributes is { } attributes)
            writer.WriteRawXml(attributes);
        writer.WriteRaw(">"u8);

        (SectionProperties Properties, SectionWriteContext Context)? section = context.SectionBreakAt?.Invoke(paragraph);
        ParagraphFormatWriter.Write(writer, paragraph.Format, paragraph.MarkFormat, section?.Properties, section?.Context);
        WriteContent(writer, paragraph, context);
        writer.WriteRaw("</w:p>"u8);
    }

    /// <summary>Writes one table.</summary>
    public static void WriteTable(Utf8XmlWriter writer, Table table, BodyWriteContext context)
    {
        writer.WriteRaw("<w:tbl"u8);
        if (table.Attributes is { } attributes)
            writer.WriteRawXml(attributes);
        writer.WriteRaw(">"u8);
        TableFormatWriter.WriteTable(writer, table.Format);

        writer.WriteRaw("<w:tblGrid>"u8);
        foreach (Length width in GridColumns(table))
        {
            writer.WriteRaw("<w:gridCol"u8);
            WordXml.AttributeTwips(writer, "w:w"u8, width);
            writer.WriteRaw("/>"u8);
        }

        RawXml.Write(writer, table.GridChangeXml);
        writer.WriteRaw("</w:tblGrid>"u8);

        int rowFragment = 0;
        for (int r = 0; r < table.Rows.Count; r++)
        {
            TableRow row = table.Rows[r];
            WriteFragments(writer, table.Markup, ref rowFragment, r);
            RawXml.Write(writer, row.Wrapper?.Prefix);
            writer.WriteRaw("<w:tr"u8);
            if (row.Attributes is { } rowAttributes)
                writer.WriteRawXml(rowAttributes);
            writer.WriteRaw(">"u8);

            // The schema puts a row's overrides of the table's formatting before its own.
            RawXml.Write(writer, row.PropertyExceptionsXml);
            TableFormatWriter.WriteRow(writer, row.Format);

            int cellFragment = 0;
            for (int c = 0; c < row.Cells.Count; c++)
            {
                TableCell cell = row.Cells[c];
                WriteFragments(writer, row.Markup, ref cellFragment, c);
                RawXml.Write(writer, cell.Wrapper?.Prefix);
                writer.WriteRaw("<w:tc"u8);
                if (cell.Attributes is { } cellAttributes)
                    writer.WriteRawXml(cellAttributes);
                writer.WriteRaw(">"u8);
                TableFormatWriter.WriteCell(writer, cell.Format);

                // A wrapped paragraph already terminates the cell. Appending a second one
                // outside the wrapper creates a visible blank line on every round trip.
                WriteBlocks(writer, cell.Blocks, context);
                if (!HasTerminalParagraph(cell.Blocks))
                    writer.WriteRaw("<w:p/>"u8);
                writer.WriteRaw("</w:tc>"u8);
                RawXml.Write(writer, cell.Wrapper?.Suffix);
            }

            WriteFragments(writer, row.Markup, ref cellFragment, int.MaxValue);
            writer.WriteRaw("</w:tr>"u8);
            RawXml.Write(writer, row.Wrapper?.Suffix);
        }

        WriteFragments(writer, table.Markup, ref rowFragment, int.MaxValue);
        writer.WriteRaw("</w:tbl>"u8);
    }

    private static bool HasTerminalParagraph(BlockCollection blocks)
    {
        for (int i = blocks.Count - 1; i >= 0; i--)
        {
            switch (blocks[i])
            {
                case Paragraph:
                    return true;
                case Table:
                    return false;
                case BlockContentControl control:
                    return HasTerminalParagraph(control.Blocks);
                case AlternateContentBlock alternate:
                    return HasTerminalParagraph(alternate.Blocks);
            }
        }
        return false;
    }

    private static void WriteFragments(Utf8XmlWriter writer, TableMarkup? markup, ref int index, int before)
    {
        if (markup is null)
            return;
        while (index < markup.Fragments.Count && markup.Fragments[index].Before <= before)
            writer.WriteRawXml(markup.Fragments[index++].Xml);
    }

    /// <summary>
    /// The column widths to declare before the rows.
    /// </summary>
    /// <remarks>
    /// The schema requires a grid, and a table built through the API often has none of its
    /// own. Declaring the columns unsized is legal but useless: Word lays the table out from
    /// the grid, and a grid of zero-width columns draws as a hairline. The widths are
    /// therefore taken from the cells of the widest row where they are known, and the rest of
    /// a page's usable width is split evenly between the columns that are not.
    /// </remarks>
    internal static IEnumerable<Length> GridColumns(Table table)
    {
        if (table.Grid.Count > 0)
            return table.Grid;

        int columns = table.ColumnCount;
        if (columns == 0)
            return [];

        List<Length?> declared = DeclaredWidths(table, columns);
        int known = declared.Count(static width => width is not null);
        Length remaining = DefaultTableWidth - declared.Aggregate(Length.Zero, static (total, width) => total + (width ?? Length.Zero));
        Length share = known == columns ? Length.Zero : remaining / (columns - known);

        return declared.Select(width => width ?? Length.FromTwips(Math.Max(share.Twips, 0)));
    }

    /// <summary>The width each grid column is given by a cell, where a cell declares one.</summary>
    private static List<Length?> DeclaredWidths(Table table, int columns)
    {
        var widths = new List<Length?>(new Length?[columns]);
        TableRow? widest = table.Rows.MaxBy(static row => row.Cells.Sum(static cell => cell.Format.GridSpan ?? 1));
        if (widest is null)
            return widths;

        int index = 0;
        foreach (TableCell cell in widest.Cells)
        {
            int span = Math.Max(1, cell.Format.GridSpan ?? 1);
            if (cell.Format.Width is { Unit: WidthUnit.Twips } width && index + span <= columns)
            {
                for (int i = 0; i < span; i++)
                    widths[index + i] = width.Length / span;
            }

            index += span;
        }

        return widths;
    }

    private static void WriteContent(Utf8XmlWriter writer, Paragraph paragraph, BodyWriteContext context)
    {
        var emitter = new ParagraphEmitter(writer, paragraph, context);
        emitter.Emit();
    }
}
