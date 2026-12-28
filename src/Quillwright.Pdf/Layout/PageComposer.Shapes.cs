using Inkwright;
using Quillwright.Model;
using Quillwright.Styles;

namespace Quillwright.Pdf.Layout;

/// <summary>
/// Text boxes: the fill, the frame and the words inside, drawn from the geometry the model read
/// off the shape's own markup.
/// </summary>
/// <remarks>
/// A box is a small page that never turns: content that does not fit is cut off at its bottom
/// edge, which is what Word does with a box that is not allowed to grow. A group of shapes is drawn
/// member by member, each at its own place. The words are measured once per box and cached — a
/// paragraph re-measured because of a float replays the same shape, and its content must not be
/// counted twice.
/// </remarks>
internal sealed partial class PageComposer
{
    private readonly Dictionary<TextBox, List<BlockBox>> _shapeContent = [];

    /// <summary>How many text boxes deep the drawing is, which is nought outside all of them.</summary>
    private int _boxDepth;

    /// <summary>Whether the words of a shape run down a turned box rather than across it.</summary>
    private static bool IsTurned(ShapePart part) =>
        part.Direction is TextDirection.TopToBottomRightToLeft or TextDirection.BottomToTopLeftToRight;

    /// <summary>
    /// The measured content of a box — its paragraphs and its tables. Measured against the
    /// box's own width — or its height, when the words run down a turned box — which nothing
    /// outside the shape can change; that is what makes the cache safe wherever the box lands.
    /// </summary>
    private List<BlockBox> ShapeContent(TextBox words, ShapePart part)
    {
        if (_shapeContent.TryGetValue(words, out List<BlockBox>? cached))
            return cached;

        double inner = IsTurned(part)
            ? Math.Max(1, part.Height.Points - part.InsetTop.Points - part.InsetBottom.Points)
            : Math.Max(1, part.Width.Points - part.InsetLeft.Points - part.InsetRight.Points);

        // A shape style names the colour of the words that name none, which is how the caption of
        // an ordinary blue rectangle comes out white.
        PdfColor? outer = _measurer.TextColor;
        _measurer.TextColor = part.TextColor is { } color ? _context.ColorOf(color, PdfColor.Black) : null;
        List<BlockBox> content = MeasureBlocks(words.Blocks, inner);
        _measurer.TextColor = outer;

        _shapeContent[words] = content;
        return content;
    }

    /// <summary>Draws a shape: every box, line and picture it is made of.</summary>
    /// <param name="shape">The shape to draw.</param>
    /// <param name="x">Its left edge, in points from the left of the page.</param>
    /// <param name="y">Its top edge, in points down from the top of the page.</param>
    /// <param name="behind">Whether it belongs under the text rather than over it.</param>
    private void DrawShape(Shape shape, double x, double y, bool behind = false)
    {
        if (!behind)
        {
            DrawParts(shape, x, y);
            return;
        }

        // What lies under the text is decoration, and all of it goes under together.
        bool outer = _decorative;
        int before = Current.Items.Count;
        _decorative = true;
        DrawParts(shape, x, y);
        _decorative = outer;
        MoveToFurniture(before);
    }

    private void DrawParts(Shape shape, double x, double y)
    {
        foreach (ShapePart part in shape.Parts)
        {
            Losses.OfDrawing(_context.Diagnostics, part.Losses);
            DrawPart(shape, part, x + part.X.Points, y + part.Y.Points);
        }
    }

    private void DrawPart(Shape shape, ShapePart part, double x, double y)
    {
        List<PageItem> target = Current.Items;
        double width = part.Width.Points;
        double height = part.Height.Points;

        if (part.IsLine)
        {
            if (part.Outline is { IsEmpty: false } line)
            {
                target.Add(new StrokeItem
                {
                    X = x,
                    Y = part.Rises ? y + height : y,
                    X2 = x + width,
                    Y2 = part.Rises ? y : y + height,
                    Thickness = Math.Max(0.25, line.Width.Points),
                    Color = _context.ColorOf(line.Color, PdfColor.Black),
                    Style = line.Style,
                });
            }

            return;
        }

        if (part.Fill is { } fill && !fill.IsAuto)
        {
            target.Add(new FillItem
            {
                X = x,
                Y = y,
                Width = width,
                Height = height,
                Color = _context.ColorOf(fill, PdfColor.White),
            });
        }

        if (part.Image is { } image && width > 0 && height > 0)
        {
            target.Add(new ImageItem
            {
                Picture = new Picture { Image = image, Width = part.Width, Height = part.Height },
                X = x,
                Y = y,
                Width = width,
                Height = height,
            });
        }

        Frame(part, x, y, width, height, target);
        if (part.Box < 0)
            return;

        _boxDepth++;
        DrawShapeContent(shape.TextBoxes[part.Box], part, x, y);
        _boxDepth--;
    }

    private void Frame(ShapePart part, double x, double y, double width, double height, List<PageItem> target)
    {
        if (part.Outline is not { } outline || outline.IsEmpty)
            return;

        double thickness = Math.Max(0.25, outline.Width.Points);
        PdfColor color = _context.ColorOf(outline.Color, PdfColor.Black);

        Span<(double X, double Y, double X2, double Y2)> edges =
        [
            (x, y, x + width, y),
            (x, y + height, x + width, y + height),
            (x, y, x, y + height),
            (x + width, y, x + width, y + height),
        ];

        foreach ((double ax, double ay, double bx, double by) in edges)
        {
            target.Add(new StrokeItem
            {
                X = ax,
                Y = ay,
                X2 = bx,
                Y2 = by,
                Thickness = thickness,
                Color = color,
                Style = outline.Style,
            });
        }
    }

    private void DrawShapeContent(TextBox words, ShapePart part, double x, double y)
    {
        if (IsTurned(part))
        {
            DrawTurnedShapeContent(words, part, x, y);
            return;
        }

        List<BlockBox> content = ShapeContent(words, part);
        double left = x + part.InsetLeft.Points;
        double top = y + part.InsetTop.Points;
        double limit = y + part.Height.Points - part.InsetBottom.Points;

        // Words that do not fill the box may stand in its middle or at its foot. Ones that do not
        // fit in it start at the top all the same, so that it is their end that is cut off.
        double spare = Math.Max(0, limit - top - HeightOf(content));
        double cursor = part.Placement switch
        {
            VerticalCellAlignment.Center => top + (spare / 2),
            VerticalCellAlignment.Bottom => top + spare,
            _ => top,
        };

        BlockBox? previous = null;
        foreach (BlockBox block in content)
        {
            cursor += Gap(previous, block);

            bool fits = block switch
            {
                TableBox table => DrawShapeTable(table, left, ref cursor, limit),
                ParagraphBox paragraph => DrawShapeParagraph(paragraph, left, ref cursor, limit),
                _ => true,
            };

            if (!fits)
            {
                _context.Diagnostics.Add(
                    PdfExportWarningKind.LayoutApproximated,
                    "The content of a text box is taller than the box and was cut off at its bottom edge.",
                    "shape-overflow");
                return;
            }

            previous = block;
        }
    }

    /// <summary>
    /// Draws the words of a turned box: the lines run along its height and stack across its
    /// width — towards the left when the text reads downwards, towards the right when it reads
    /// upwards. Lines that stack past the box's width are cut off and said.
    /// </summary>
    private void DrawTurnedShapeContent(TextBox words, ShapePart part, double x, double y)
    {
        bool downwards = part.Direction == TextDirection.TopToBottomRightToLeft;
        double width = part.Width.Points;
        double length = Math.Max(1, part.Height.Points - part.InsetTop.Points - part.InsetBottom.Points);
        double room = width - part.InsetLeft.Points - part.InsetRight.Points;
        double offset = 0;
        BlockBox? previous = null;

        foreach (BlockBox block in ShapeContent(words, part))
        {
            if (block is not ParagraphBox paragraph)
            {
                _context.Diagnostics.Add(
                    PdfExportWarningKind.ContentSkipped,
                    "A table inside a turned text box is not drawn.",
                    "vertical-table");
                continue;
            }

            offset += Gap(previous, paragraph);
            previous = paragraph;
            Losses.OfTurned(_context.Diagnostics, paragraph);

            foreach (LineBox line in paragraph.Lines)
            {
                if (offset + line.Height > room + 0.01)
                {
                    _context.Diagnostics.Add(
                        PdfExportWarningKind.LayoutApproximated,
                        "The lines of a turned text box stack wider than the box and were cut off.",
                        "vertical-overflow");
                    return;
                }

                double stripLeft = downwards
                    ? x + width - part.InsetRight.Points - offset - line.Height
                    : x + part.InsetLeft.Points + offset;

                Current.Items.Add(new TextLineItem
                {
                    Line = line,
                    X = stripLeft,
                    Y = y + part.InsetTop.Points,
                    Length = length,
                    Rotation = downwards ? 90 : 270,
                    Tag = TagOf(paragraph),
                });

                offset += line.Height;
            }
        }
    }

    /// <summary>Draws a paragraph inside a box, stopping at the line that would cross its bottom.</summary>
    private bool DrawShapeParagraph(ParagraphBox paragraph, double left, ref double cursor, double limit)
    {
        for (int index = 0; index < paragraph.Lines.Count; index++)
        {
            LineBox line = paragraph.Lines[index];
            if (cursor + line.Height > limit + 0.01)
                return false;

            Decorate(paragraph, index, 1, left, cursor, line.Height);
            if (index == 0)
            {
                RecordBookmarks(paragraph.Source, left, cursor);
                PlaceFloats(paragraph, left, cursor, Room.Ignored);
                PlaceFloatingShapes(paragraph, left, cursor, Room.Ignored);
            }

            // A box inside a box: the inner one is drawn where its line landed, like any other.
            PlaceLine(paragraph, line, left, cursor);
            cursor += line.Height;
        }

        return true;
    }

    /// <summary>
    /// Draws a table inside a box, row by row, stopping at the row that would cross its bottom.
    /// The row machinery draws through the cursor, so it is borrowed and put back.
    /// </summary>
    private bool DrawShapeTable(TableBox table, double left, ref double cursor, double limit)
    {
        double x = left + table.Offset;
        double saved = _cursor;
        bool fits = true;

        for (int index = 0; index < table.Rows.Count; index++)
        {
            RowBox row = table.Rows[index];
            if (cursor + row.Height > limit + 0.01)
            {
                fits = false;
                break;
            }

            _cursor = cursor;
            DrawRow(table, index, x, row.Height);
            cursor += row.Height;
        }

        _cursor = saved;
        return fits;
    }

    /// <summary>Draws the text boxes standing in a line, now that the line's place is known.</summary>
    /// <param name="line">The line just placed.</param>
    /// <param name="x">Where its text area starts, in points from the left of the page.</param>
    /// <param name="y">The top of the line box, in points down from the top of the page.</param>
    private void DrawInlineShapes(LineBox line, double x, double y)
    {
        foreach (InlineFragment fragment in line.Fragments)
        {
            if (fragment is not ShapeFragment shape)
                continue;

            // The box stands on the baseline, so its top is its whole height above it.
            double top = y + line.BaselineFromTop - shape.Ascent;
            DrawShape(shape.Shape, x + fragment.X, top);
        }
    }

    /// <summary>Places a paragraph's floating text boxes and makes them obstacles to the text.</summary>
    /// <param name="box">The paragraph whose shapes these are.</param>
    /// <param name="left">The left edge of the column the paragraph sits in.</param>
    /// <param name="top">Where the paragraph starts, in points down from the top of the page.</param>
    /// <param name="room">What the text round them does about them.</param>
    private void PlaceFloatingShapes(ParagraphBox box, double left, double top, Room room = Room.Claimed)
    {
        foreach (Shape shape in box.FloatingShapes)
        {
            double width = shape.Width.Points;
            double height = shape.Height.Points;
            if (width <= 0 || height <= 0)
                continue;

            PictureAnchor anchor = shape.Anchor ?? new PictureAnchor();
            double x = Horizontal(anchor, left, width);
            double y = Vertical(anchor, top, height);

            DrawShape(shape, x, y, behind: GoesBehind(anchor));

            MakeRoom(room, anchor, width, height, left, top);
        }
    }
}
