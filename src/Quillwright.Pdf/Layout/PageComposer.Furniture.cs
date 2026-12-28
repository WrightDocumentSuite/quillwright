using Quillwright.Model;
using Quillwright.Styles;

namespace Quillwright.Pdf.Layout;

/// <summary>
/// Headers and footers: which one a page gets, how much room it takes and where it is drawn.
/// </summary>
/// <remarks>
/// They are drawn after the body rather than with it, because a header usually prints the page
/// number and the page number is the one thing the body cannot know until it has finished
/// falling into pages. What the body does need in advance is how tall they are and what in them
/// the text has to flow round, so each is laid out once as its page opens and again when it is drawn.
/// </remarks>
internal sealed partial class PageComposer
{
    private readonly Dictionary<(HeaderFooter Container, PageGeometry Page), FurnitureStack> _furniture = [];

    /// <summary>
    /// What a header or a footer measures itself against while it is being laid out: the page
    /// without its furniture, and the full width between the margins however many columns the body
    /// has. <see langword="null"/> while the body is being laid out.
    /// </summary>
    private (PageGeometry Page, double Width)? _frame;

    /// <summary>
    /// Set while something is drawn that is not part of the document's own reading order. Nothing
    /// drawn then is tagged, and no comment is anchored to it.
    /// </summary>
    private bool _decorative;

    /// <summary>A header or a footer laid out: its blocks, its height and what the text keeps out of.</summary>
    private sealed record FurnitureStack(List<PlacedBlock> Blocks, double Height, List<WrapObstacle> Obstacles);

    /// <summary>
    /// The header or footer a section uses for a slot, following "link to previous" back through
    /// the sections before it. Each slot is linked by itself: a section that brings only its own
    /// ordinary header still opens with the first-page header of the section before.
    /// </summary>
    private HeaderFooter? Slot(Section section, HeaderFooterKind kind, bool footer)
    {
        IReadOnlyList<Section> sections = _context.Source.Sections;
        int index = -1;
        for (int i = 0; i < sections.Count; i++)
        {
            if (ReferenceEquals(sections[i], section))
            {
                index = i;
                break;
            }
        }

        for (int i = index; i >= 0; i--)
        {
            HeaderFooterSlots slots = footer ? sections[i].Footers : sections[i].Headers;
            if (slots[kind] is { } defined)
                return defined;
        }

        return null;
    }

    /// <summary>
    /// The header or footer a page uses. A page that asks for a first or an even one nobody
    /// defined has none at all; it does not fall back to the ordinary one.
    /// </summary>
    private HeaderFooter? FurnitureOf(Section section, int number, bool sectionStart, bool footer)
    {
        if (section.Properties.DifferentFirstPage && sectionStart)
            return Slot(section, HeaderFooterKind.First, footer);

        if (_context.Source.Settings.EvenAndOddHeaders && number % 2 == 0)
            return Slot(section, HeaderFooterKind.Even, footer);

        return Slot(section, HeaderFooterKind.Default, footer);
    }

    /// <summary>
    /// Lays a header or a footer out to learn how much room it takes. The pages of a section share
    /// the answer, since the number a page prints does not change how tall its header is.
    /// </summary>
    private FurnitureStack? MeasureFurniture(HeaderFooter? container, PageGeometry page)
    {
        if (container is null)
            return null;

        if (_furniture.TryGetValue((container, page), out FurnitureStack? cached))
            return cached;

        FurnitureStack stack = LayOut(container, page);
        _furniture[(container, page)] = stack;
        return stack;
    }

    /// <summary>Lays a header out from its distance to the top of the page, or a footer up from the bottom.</summary>
    private FurnitureStack LayOut(HeaderFooter container, PageGeometry page)
    {
        (PageGeometry, double)? outerFrame = _frame;
        NumberingCounter outerNumbering = _numbering;
        _frame = (page, page.ContentWidth);

        try
        {
            if (!container.IsFooter)
                return Stack(container, page, page.HeaderDistance);

            // A footer stands on its bottom edge, so where it starts depends on how tall it is, and
            // how tall it is depends on where it starts only when text in it flows round something.
            double bottom = page.Height - page.FooterDistance;
            FurnitureStack stack = Stack(container, page, bottom);
            if (stack.Obstacles.Count == 0)
                return Raise(stack);

            const int MostRounds = 3;
            for (int round = 0; round < MostRounds; round++)
            {
                double height = stack.Height;
                stack = Stack(container, page, bottom - height);
                if (Math.Abs(stack.Height - height) < 0.01)
                    break;
            }

            return stack;
        }
        finally
        {
            _frame = outerFrame;
            _numbering = outerNumbering;
        }

        static FurnitureStack Raise(FurnitureStack stack) => stack with
        {
            Blocks = [.. stack.Blocks.Select(placed => placed with { Top = placed.Top - stack.Height })],
        };
    }

    /// <summary>
    /// Stacks the blocks of a header or a footer from a given point down, its text flowing round
    /// what floats in it. Its lists count by themselves and start again on every page: they
    /// neither continue the body's nor move them on.
    /// </summary>
    private FurnitureStack Stack(HeaderFooter container, PageGeometry page, double top)
    {
        _numbering = new NumberingCounter(_context.Source.Numbering);

        double left = page.ContentLeft;
        double width = page.ContentWidth;
        List<PlacedBlock> placed = [];
        List<WrapObstacle> obstacles = [];
        BlockBox? previous = null;
        double y = top;

        foreach (BlockBox measured in MeasureBlocks(container.Blocks, width))
        {
            BlockBox box = measured;
            y += Gap(previous, box);

            if (box is ParagraphBox paragraph)
            {
                if (ShapeFor(paragraph, left, width, y, obstacles) is { } shape)
                    box = paragraph = _layouter.Layout(paragraph.Source, width, shape, paragraph);

                AddObstacles(paragraph, left, y, obstacles);
            }

            placed.Add(new PlacedBlock(box, y));
            y += box.ContentHeight;
            previous = box;
        }

        y += previous?.SpacingAfter ?? 0;
        return new FurnitureStack(placed, y - top, obstacles);
    }

    /// <summary>
    /// Draws the header and the footer of every page, now that the numbers are known. They form a
    /// layer of their own under the body, and under whatever the body puts behind its text as well.
    /// </summary>
    private void FinishPages()
    {
        foreach (ComposedPage page in _pages)
        {
            if (page.IsBlank)
                continue;

            _page = page;

            List<PageItem> behindBody = [.. page.Furniture];
            page.Furniture.Clear();
            int before = page.Items.Count;

            DrawFurniture(page, footer: false);
            DrawFurniture(page, footer: true);

            MoveToFurniture(before);
            page.Furniture.AddRange(behindBody);
        }
    }

    private void DrawFurniture(ComposedPage page, bool footer)
    {
        if (FurnitureOf(page.Section, page.Number, page.IsSectionStart, footer) is not { } container)
            return;

        PageGeometry bare = page.Geometry.WithoutFurniture;
        FurnitureStack stack = LayOut(container, bare);
        bool outer = _decorative;
        NumberingCounter outerNumbering = _numbering;
        _decorative = true;
        _frame = (bare, bare.ContentWidth);
        _numbering = new NumberingCounter(_context.Source.Numbering);

        try
        {
            foreach (PlacedBlock block in stack.Blocks)
                DrawBlock(block, bare.ContentLeft);
        }
        finally
        {
            _decorative = outer;
            _frame = null;
            _numbering = outerNumbering;
        }
    }

    /// <summary>Puts what was drawn since a given point under the text instead of among it.</summary>
    private void MoveToFurniture(int from)
    {
        List<PageItem> items = Current.Items;
        for (int i = from; i < items.Count; i++)
            Current.Furniture.Add(items[i]);

        items.RemoveRange(from, items.Count - from);
    }
}
