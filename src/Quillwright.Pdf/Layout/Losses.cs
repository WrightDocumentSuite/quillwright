using System.Globalization;
using System.Xml;
using Quillwright.Formats;
using Quillwright.Model;
using Quillwright.Styles;

namespace Quillwright.Pdf.Layout;

/// <summary>
/// Says what a page will be missing: every property the document states, the renderer reads and
/// does nothing about.
/// </summary>
/// <remarks>
/// <para>
/// A caller that refuses documents with something missing can only trust the refusal if nothing is
/// ever dropped in silence, so this is the one place that knows what is dropped. A property the
/// renderer learns to honour leaves this list in the same change.
/// </para>
/// <para>
/// The kind follows from what a reader of the page would notice. Ink that is not on the page is
/// <see cref="PdfExportWarningKind.ContentSkipped"/>; ink that is there but elsewhere, or of another
/// shape, is <see cref="PdfExportWarningKind.LayoutApproximated"/>.
/// </para>
/// </remarks>
internal static class Losses
{
    /// <summary>Reports what the page setup of a section asks for.</summary>
    /// <param name="diagnostics">Where to report it.</param>
    /// <param name="section">The section about to be laid out.</param>
    /// <param name="settings">The settings of the document it belongs to.</param>
    public static void OfSection(PdfExportDiagnostics diagnostics, SectionProperties section, DocumentSettings settings)
    {
        if (section.PageBorders is { } borders &&
            (IsDrawn(borders.Top) || IsDrawn(borders.Left) || IsDrawn(borders.Bottom) || IsDrawn(borders.Right)))
        {
            Skipped(diagnostics, "page-borders", "The border round the page is not drawn.");
        }

        if (section.LineNumberingXml is { } numbering && Number(numbering, "countBy") > 0)
            Skipped(diagnostics, "line-numbers", "The line numbers beside the text are not drawn.");

        if (section.PageNumbering.ChapterStyleLevel is > 0)
            Skipped(diagnostics, "chapter-numbers", "Page numbers are printed without the number of their chapter.");

        if (section.VerticalAlignment is { } alignment && alignment != VerticalCellAlignment.Top)
        {
            Approximated(diagnostics, "section-alignment",
                "A section whose text is centred on the page, or set against its foot, is laid out from the top.");
        }

        if (section.Margins.Gutter.Twips > 0 && (section.RightToLeftGutter || IsOn(settings.GetRaw("gutterAtTop"))))
            Approximated(diagnostics, "gutter", "The room for the binding is left at the left edge rather than at the right one or at the top.");

        if (section.RightToLeft && section.Columns.Count > 1)
            Approximated(diagnostics, "column-order", "Columns that read from right to left are filled from left to right.");

        if (section.DocumentGridXml is { } grid && Attribute(grid, "type") is { } type and not "default" && type.Length > 0)
            Approximated(diagnostics, "document-grid", "Lines are spaced by their font rather than snapped to the document grid.");
    }

    /// <summary>Reports what the formatting of a paragraph asks for.</summary>
    /// <param name="diagnostics">Where to report it.</param>
    /// <param name="format">The formatting after the whole style chain has been applied.</param>
    public static void OfParagraph(PdfExportDiagnostics diagnostics, ParagraphFormat format)
    {
        if (format.FrameXml is { } frame)
        {
            if (Attribute(frame, "dropCap") is "drop" or "margin")
                Approximated(diagnostics, "drop-cap", "A drop cap is set as a paragraph of its own above the text it belongs beside.");
            else
                Approximated(diagnostics, "frames", "A paragraph in a frame is laid out in the text rather than where the frame puts it.");
        }

        if (format.MirrorIndents == true && (format.IndentLeft?.Twips ?? 0) != (format.IndentRight?.Twips ?? 0))
        {
            Approximated(diagnostics, "mirror-indents",
                "Indents that swap sides on facing pages keep the sides they have on a right-hand page.");
        }

        if (format.LineTextAlignment is LineTextAlignment.Top or LineTextAlignment.Center or LineTextAlignment.Bottom)
        {
            Approximated(diagnostics, "text-alignment",
                "Characters of different heights stand on one baseline rather than lined up by their tops, middles or feet.");
        }
    }

    /// <summary>Reports what text turned on its side leaves behind: only its lines are drawn.</summary>
    /// <param name="diagnostics">Where to report it.</param>
    /// <param name="box">The turned paragraph.</param>
    public static void OfTurned(PdfExportDiagnostics diagnostics, ParagraphBox box)
    {
        if (box.Floats.Count > 0 || box.FloatingShapes.Count > 0 ||
            box.Lines.Any(static line => line.Fragments.Any(static fragment => fragment is ShapeFragment)))
        {
            Skipped(diagnostics, "vertical-objects", "An object floating in turned text, or a text box standing in it, is not drawn.");
        }

        if (box.Shading is { IsEmpty: false } || box.Borders is { IsEmpty: false })
            Skipped(diagnostics, "vertical-decoration", "The shading and the borders of a paragraph turned on its side are not drawn.");
    }

    /// <summary>Reports a float whose neighbours do not make room for it.</summary>
    /// <param name="diagnostics">Where to report it.</param>
    /// <param name="wrapping">What the text was asked to do about it.</param>
    public static void OfUnwrapped(PdfExportDiagnostics diagnostics, TextWrapping wrapping)
    {
        if (wrapping != TextWrapping.None)
        {
            Approximated(diagnostics, "wrap-inside",
                "Text in a table cell, a text box or a note does not flow round an object that floats in it.");
        }
    }

    /// <summary>Reports what the document says about hyphens beyond where a word may break.</summary>
    /// <param name="diagnostics">Where to report it.</param>
    /// <param name="settings">The settings of the document.</param>
    public static void OfHyphenation(PdfExportDiagnostics diagnostics, DocumentSettings settings)
    {
        if (settings.GetRaw("hyphenationZone") is not null ||
            (settings.GetRaw("consecutiveHyphenLimit") is { } limit && Number(limit, "val") > 0))
        {
            Approximated(diagnostics, "hyphenation-limits",
                "Words are hyphenated wherever that fills a line, whatever zone or number of hyphens in a row the document allows.");
        }
    }

    /// <summary>Reports what the formatting of text that has just been drawn asked for.</summary>
    /// <param name="diagnostics">Where to report it.</param>
    /// <param name="losses">What was not drawn.</param>
    public static void OfText(PdfExportDiagnostics diagnostics, TextLoss losses)
    {
        if ((losses & TextLoss.Border) != 0)
            Skipped(diagnostics, "text-borders", "The border round a run of text is not drawn.");
        if ((losses & TextLoss.Emphasis) != 0)
            Skipped(diagnostics, "emphasis-marks", "The emphasis marks over or under a run of text are not drawn.");
        if ((losses & TextLoss.FitText) != 0)
            Approximated(diagnostics, "fit-text", "Text meant to fill a stated width is drawn at its own.");
        if ((losses & TextLoss.EastAsianLayout) != 0)
        {
            Approximated(diagnostics, "east-asian-layout",
                "Text set as two lines in one, or upright in a vertical line, is drawn as ordinary text.");
        }

        if ((losses & TextLoss.Effects) != 0)
        {
            Approximated(diagnostics, "text-effects",
                "Outlined, shadowed, embossed, engraved, glowing or gradient letters are drawn plain.");
        }

        if ((losses & TextLoss.WavyUnderline) != 0)
            Approximated(diagnostics, "wavy-underline", "A wavy underline is drawn straight.");
    }

    /// <summary>Reports what a table asks for as a whole.</summary>
    /// <param name="diagnostics">Where to report it.</param>
    /// <param name="table">The table being measured.</param>
    /// <param name="format">Its formatting after its style has been applied.</param>
    public static void OfTable(PdfExportDiagnostics diagnostics, Table table, TableFormat format)
    {
        if (format.FloatingPositionXml is not null)
        {
            Approximated(diagnostics, "floating-tables",
                "A floating table is laid out where it is anchored, and the text does not flow round it.");
        }

        bool spaced = format.CellSpacing is { Value: > 0 };
        foreach (TableRow row in table.Rows)
        {
            spaced |= row.Format.CellSpacing is { Value: > 0 };
            if (row.Format.DeletedXml is not null)
            {
                Approximated(diagnostics, "deleted-rows",
                    "A table row whose deletion is tracked keeps its place, although the deleted text in it is not printed.");
            }

            foreach (TableCell cell in row.Cells)
            {
                if (cell.Format.HorizontalMergeXml is not null)
                {
                    Approximated(diagnostics, "legacy-merge",
                        "Cells merged the way the binary format merged them (w:hMerge) are drawn one by one.");
                }

                if (cell.Format.FitText == true)
                    OfText(diagnostics, TextLoss.FitText);
            }
        }

        if (spaced)
            Approximated(diagnostics, "cell-spacing", "The space between the cells of a table is not kept.");
    }

    /// <summary>Reports what the markup of a picture or a shape that has just been drawn asked for.</summary>
    /// <param name="diagnostics">Where to report it.</param>
    /// <param name="losses">What was not drawn.</param>
    public static void OfDrawing(PdfExportDiagnostics diagnostics, DrawingLoss losses)
    {
        if (losses == DrawingLoss.None)
            return;

        if ((losses & DrawingLoss.Object) != 0)
        {
            Skipped(diagnostics, "group-objects",
                "A group holds something other than shapes, lines and images, such as a chart or word art, and it is not drawn.");
        }

        if ((losses & DrawingLoss.Fill) != 0)
        {
            Skipped(diagnostics, "shape-fill",
                "The gradient, pattern or picture that fills a shape is not drawn; a gradient is painted in its first colour.");
        }

        if ((losses & DrawingLoss.Line) != 0)
            Skipped(diagnostics, "shape-outline", "The line round a picture or a shape is not drawn.");
        if ((losses & DrawingLoss.Arrowheads) != 0)
            Skipped(diagnostics, "arrowheads", "The arrowheads of a line are not drawn.");
        if ((losses & DrawingLoss.Rotated) != 0)
            Approximated(diagnostics, "drawing-rotation", "A rotated picture or shape is drawn upright.");
        if ((losses & DrawingLoss.Flipped) != 0)
            Approximated(diagnostics, "drawing-flip", "A mirrored picture or shape is drawn unmirrored.");
        if ((losses & DrawingLoss.Cropped) != 0)
            Approximated(diagnostics, "picture-crop", "A cropped picture is drawn whole, squeezed into the room its visible part was given.");
        if ((losses & DrawingLoss.Silhouette) != 0)
            Approximated(diagnostics, "shape-geometry", "A shape that is not a rectangle is drawn as the rectangle that bounds it.");
        if ((losses & DrawingLoss.Effects) != 0)
            Approximated(diagnostics, "drawing-effects", "The shadow, glow or recolouring of a picture or a shape is left out.");
    }

    /// <summary>Reports what a chart that has just been drawn says about its looks.</summary>
    /// <param name="diagnostics">Where to report it.</param>
    /// <param name="losses">What was not drawn.</param>
    public static void OfChart(PdfExportDiagnostics diagnostics, ChartLoss losses)
    {
        if ((losses & ChartLoss.Details) != 0)
            Skipped(diagnostics, "chart-details", "The data labels, axis titles, trend lines, error bars or data table of a chart are not drawn.");

        if ((losses & ChartLoss.Style) != 0)
        {
            Approximated(diagnostics, "chart-style",
                "A chart is drawn flat, upright and as one kind in the standard colours, whatever it says about them itself.");
        }
    }

    private static bool IsOn(string? toggle) => toggle is not null && Attribute(toggle, "val") is not ("0" or "false" or "off");

    private static bool IsDrawn(BorderLine? line) => line is { IsEmpty: false };

    private static void Skipped(PdfExportDiagnostics diagnostics, string subject, string message) =>
        diagnostics.Add(PdfExportWarningKind.ContentSkipped, message, subject);

    private static void Approximated(PdfExportDiagnostics diagnostics, string subject, string message) =>
        diagnostics.Add(PdfExportWarningKind.LayoutApproximated, message, subject);

    private static int Number(string xml, string attribute) =>
        int.TryParse(Attribute(xml, attribute), NumberStyles.Integer, CultureInfo.InvariantCulture, out int value) ? value : 0;

    /// <summary>
    /// One attribute of an element the model keeps as markup. The element was cut out of a document
    /// whose root declared its prefixes, so it is read under a root that declares the one it needs.
    /// </summary>
    private static string? Attribute(string xml, string name)
    {
        try
        {
            using var reader = XmlReader.Create(
                new StringReader($"<q:root xmlns:q=\"{DocxSchema.NsWord}\" xmlns:w=\"{DocxSchema.NsWord}\">{xml}</q:root>"),
                Xml.XmlDefaults.ReaderSettings);

            return reader.MoveToContent() == XmlNodeType.Element && reader.Read() && reader.MoveToContent() == XmlNodeType.Element
                ? XmlHelp.Attr(reader, name)
                : null;
        }
        catch (XmlException)
        {
            return null;
        }
    }
}
