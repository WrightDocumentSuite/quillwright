using Quillwright.Model;
using Quillwright.Styles;

namespace Quillwright.Pdf.Layout;

/// <summary>
/// Blocks that stand one under another in a place that has already been found for them: a header,
/// a footer, a note. They are drawn by the same steps as the body, so whatever a paragraph
/// can carry there it can carry here; the only thing that never happens to them is a page break.
/// </summary>
internal sealed partial class PageComposer
{
    /// <summary>A measured block and where its content starts, in points down from the top of the page.</summary>
    private readonly record struct PlacedBlock(BlockBox Box, double Top);

    /// <summary>
    /// Lays out a run of blocks against a width, without placing any of them. Wrappers are opened
    /// here, so no caller has to remember to.
    /// </summary>
    private List<BlockBox> MeasureBlocks(IEnumerable<Block> blocks, double width)
    {
        List<BlockBox> boxes = [];

        foreach (Block block in Expand(blocks))
        {
            switch (block)
            {
                case Paragraph paragraph:
                    boxes.Add(_layouter.Layout(paragraph, width));
                    break;

                case Table table:
                    boxes.Add(_tables.Measure(table, width));
                    break;

                default:
                    ReportSkipped();
                    break;
            }
        }

        return boxes;
    }

    /// <summary>Says that a block the model keeps as markup was left out.</summary>
    private void ReportSkipped() => _context.Diagnostics.Add(
        PdfExportWarningKind.ContentSkipped,
        "Block-level content the model keeps verbatim is not drawn.",
        "raw-block");

    /// <summary>
    /// The room between two blocks: the larger of the space after the one and the space before the
    /// other. Between neighbours of one style, contextual spacing drops the share of whichever of
    /// the two asks for it.
    /// </summary>
    /// <remarks>
    /// The shares are Word's, measured: the space after counts whole, and the space before only by
    /// what it adds to that. So a paragraph that gives its own space up still takes it off the next.
    /// </remarks>
    private static double Gap(BlockBox? previous, BlockBox next)
    {
        if (previous is null)
            return next.SpacingBefore;

        double after = previous.SpacingAfter;
        double before = Math.Max(0, next.SpacingBefore - after);

        if (previous is ParagraphBox above && next is ParagraphBox below &&
            string.Equals(above.Format.StyleId, below.Format.StyleId, StringComparison.Ordinal))
        {
            after = above.ContextualSpacing ? 0 : after;
            before = below.ContextualSpacing ? 0 : before;
        }

        return after + before;
    }

    /// <summary>How tall a run of blocks is when it is stacked, the spacing at both ends included.</summary>
    private static double HeightOf(List<BlockBox> blocks)
    {
        double height = 0;
        BlockBox? previous = null;

        foreach (BlockBox block in blocks)
        {
            height += Gap(previous, block) + block.ContentHeight;
            previous = block;
        }

        return height + (previous?.SpacingAfter ?? 0);
    }

    /// <summary>Draws a run of blocks from a given point down and answers where it ended.</summary>
    private double DrawBlocks(List<BlockBox> blocks, double left, double top)
    {
        double y = top;
        BlockBox? previous = null;

        foreach (BlockBox block in blocks)
        {
            y += Gap(previous, block);
            DrawBlock(new PlacedBlock(block, y), left);
            y += block.ContentHeight;
            previous = block;
        }

        return y + (previous?.SpacingAfter ?? 0);
    }

    /// <summary>Draws one block whole, where it was put.</summary>
    private void DrawBlock(PlacedBlock block, double left)
    {
        if (block.Box is TableBox table)
        {
            DrawNested(table, left, block.Top);
            return;
        }

        if (block.Box is not ParagraphBox paragraph)
            return;

        RecordBookmarks(paragraph.Source, left, block.Top);
        Decorate(paragraph, 0, paragraph.Lines.Count, left, block.Top, paragraph.ContentHeight);

        // A header was laid out round what floats in it; a note was not.
        Room room = _frame is null ? Room.Ignored : Room.Left;
        PlaceFloats(paragraph, left, block.Top, room);
        PlaceFloatingShapes(paragraph, left, block.Top, room);
        PlaceRows(paragraph, 0, paragraph.Lines.Count, left, block.Top, leads: true);
    }
}
