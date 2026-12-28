using Quillwright.Formats;
using Quillwright.Model;
using Quillwright.Styles;

namespace Quillwright.Pdf.Layout;

/// <summary>
/// The pieces of a line that are not text: the jump a tab makes, the room a picture takes and the
/// space left for a number nobody knows yet.
/// </summary>
internal sealed partial class LineBreaker
{
    private void AddTab(InlineItem item)
    {
        ResolveTab();

        double absolute = LineStart + _x;
        TabStop stop = _metrics.NextStop(absolute);
        double target = stop.Position.Points - LineStart;

        if (stop.Alignment == TabAlignment.Bar)
        {
            _line.Fragments.Add(new TabFragment
            {
                Style = item.Style,
                X = target,
                Width = 0,
                Ascent = item.Style.Ascent,
                Descent = item.Style.Descent,
                LineHeight = item.Style.LineHeight,
                IsBar = true,
                Link = item.Link,
            });
            return;
        }

        // A float has taken the end of this line, and the stop is under it. Word lines the text up
        // against the float instead, which is what keeps a page number beside a logo.
        if (stop.Alignment == TabAlignment.Right && target > _line.AvailableWidth && IsWithinIndents(absolute, stop))
            target = _line.AvailableWidth;

        // A stop is rounded to a twip. The content width is calculated in floating
        // point from separate page and margin lengths and may be half a twip smaller.
        if (target > _line.AvailableWidth + 0.0251)
        {
            // No stop is left on this line, so the tab acts as the break Word makes it.
            BreakLine();
            return;
        }

        _line.Fragments.Add(new TabFragment
        {
            Style = item.Style,
            Leader = stop.Leader,
            Alignment = stop.Alignment,
            X = _x,
            Width = Math.Max(0, target - _x),
            Ascent = item.Style.Ascent,
            Descent = item.Style.Descent,
            LineHeight = item.Style.LineHeight,
            Link = item.Link,
        });

        if (stop.Alignment is not TabAlignment.Left)
            _pending = new PendingTab(_line.Fragments.Count - 1, _x, target, stop.Alignment);

        _x = target;
    }

    /// <summary>
    /// Whether a stop is one the paragraph's own width would have held, had nothing narrowed the
    /// line, and lies ahead of the pen.
    /// </summary>
    private bool IsWithinIndents(double pen, TabStop stop)
    {
        double end = _metrics.IndentOf(_lines.Count) + _metrics.WidthOf(_lines.Count);
        return stop.Position.Points <= end + 0.0251 && pen < LineStart + _line.AvailableWidth;
    }

    /// <summary>
    /// Makes the jump of a <c>w:ptab</c>, which names its own destination: the start, the middle or
    /// the end of the margins or of the indents. The stops of the paragraph have no say in it, and
    /// that is what a header relies on when its page changes size.
    /// </summary>
    /// <remarks>
    /// The rules are Word's own, measured: the destination is held inside the line, so a tab to the
    /// right margin stops at the right indent or at a float, and a tab whose destination the text
    /// has already passed carries on to that same place on the next line. The middle of the indents
    /// is the middle between the leading indent and the far margin; the far indent has no part in it.
    /// </remarks>
    private void AddPositionalTab(InlineItem item)
    {
        ResolveTab();

        double target = PlaceOf(item.Position);
        if (_x > target + 0.01 && !_line.IsEmpty)
        {
            BreakLine();
            target = Math.Max(_x, PlaceOf(item.Position));
        }

        _line.Fragments.Add(new TabFragment
        {
            Style = item.Style,
            Leader = item.Position.Leader,
            Alignment = item.Position.Alignment,
            X = _x,
            Width = Math.Max(0, target - _x),
            Ascent = item.Style.Ascent,
            Descent = item.Style.Descent,
            LineHeight = item.Style.LineHeight,
            Link = item.Link,
        });

        if (item.Position.Alignment is not TabAlignment.Left)
            _pending = new PendingTab(_line.Fragments.Count - 1, _x, target, item.Position.Alignment);

        _x = target;
    }

    /// <summary>The destination of a positional tab, measured from the start of the line.</summary>
    private double PlaceOf(PositionalTabStop stop)
    {
        double start = stop.FromIndents ? _metrics.IndentLeft : 0;
        double end = _metrics.ContainerWidth;
        double place = stop.Alignment switch
        {
            TabAlignment.Center => (start + end) / 2,
            TabAlignment.Right => end,
            _ => start,
        };

        return Math.Clamp(place - LineStart, 0, Math.Max(0, _line.AvailableWidth));
    }

    private void AddPicture(InlineItem item)
    {
        Picture picture = item.Picture!;
        double width = picture.Width.Points;
        double height = picture.Height.Points;

        if (width <= 0 || height <= 0)
            return;

        if (Overflows(width) && !_line.IsEmpty)
            BreakLine();

        _line.Fragments.Add(new ImageFragment
        {
            Picture = picture,
            X = _x,
            Width = width,

            // An inline picture stands on the baseline, so all of it is above.
            Ascent = height,
            Descent = 0,
            LineHeight = height,
            Link = item.Link,
        });

        _x += width;
    }

    /// <summary>Reserves the room an inline text box takes; the box is drawn where the line lands.</summary>
    private void AddShape(InlineItem item)
    {
        Shape shape = item.Shape!;
        double width = shape.Width.Points;
        double height = shape.Height.Points;

        if (width <= 0 || height <= 0)
            return;

        if (Overflows(width) && !_line.IsEmpty)
            BreakLine();

        _line.Fragments.Add(new ShapeFragment
        {
            Shape = shape,
            X = _x,
            Width = width,

            // An inline text box stands on the baseline the way a picture does.
            Ascent = height,
            Descent = 0,
            LineHeight = height,
            Link = item.Link,
        });

        _x += width;
    }

    /// <summary>
    /// Reserves the room an equation takes. An equation is one piece: it is broken across lines
    /// by nobody, here or in Word, so it goes on a line of its own when it will not fit.
    /// </summary>
    private void AddEquation(InlineItem item)
    {
        EquationLayout equation = item.Equation!;
        if (equation.Width <= 0 && equation.Height <= 0)
            return;

        if (Overflows(equation.Width) && !_line.IsEmpty)
            BreakLine();

        _line.Fragments.Add(new EquationFragment
        {
            Layout = equation,
            X = _x,
            Width = equation.Width,
            Ascent = equation.Ascent,
            Descent = equation.Descent,

            // An equation raises the line it is on the way a tall glyph would, rather than the
            // way a picture does: it is text, and the leading round it should follow the text.
            LineHeight = Math.Max(item.Style.LineHeight, equation.Height),
            Link = item.Link,
        });

        _x += equation.Width;
    }

    /// <summary>Reserves the frame a chart was given, which is a fixed box like a picture's.</summary>
    private void AddChart(InlineItem item)
    {
        ChartLayout chart = item.Chart!;
        if (chart.Width <= 0 || chart.Height <= 0)
            return;

        if (Overflows(chart.Width) && !_line.IsEmpty)
            BreakLine();

        _line.Fragments.Add(new ChartFragment
        {
            Layout = chart,
            X = _x,
            Width = chart.Width,
            Ascent = chart.Height,
            Descent = 0,
            LineHeight = chart.Height,
            Link = item.Link,
        });

        _x += chart.Width;
    }

    /// <summary>
    /// Places the mark that stands for a note, and puts the note on whichever line the mark ended
    /// up on. Which line that is matters: the note has to be printed on the page that line lands
    /// on, and a mark at the very end of a line may have pushed itself onto the next one.
    /// </summary>
    private void AddNoteReference(InlineItem item)
    {
        if (item.Note is not { } note)
            return;

        if (note.Number.Length > 0)
            AddText(item with { Kind = InlineKind.Text, Text = note.Number });

        _line.Notes.Add(note);
    }

    /// <summary>
    /// Keeps an invisible Word comment reference at the current pen position. It contributes no
    /// width, but remaining inside the fragment list means alignment, justification and bidi
    /// reordering move the eventual annotation with the text around it.
    /// </summary>
    private void AddCommentReference(InlineItem item)
    {
        if (item.Comment is not { } comment)
            return;

        _line.Fragments.Add(new CommentFragment
        {
            Comment = comment,
            RightToLeft = item.RightToLeft,
            X = _x,
            Width = 0,
            Ascent = 0,
            Descent = 0,
            LineHeight = 0,
            Link = item.Link,
        });
    }

    private void AddPageField(InlineItem item)
    {
        string estimate = EstimateField(item.Field, item.FieldFormat, item.FieldBookmark, item.FieldFormatStated);
        double width = item.Style.Measure(estimate);

        if (Overflows(width) && !_line.IsEmpty)
            BreakLine();

        _line.Fragments.Add(new PageFieldFragment
        {
            Kind = item.Field,
            Format = item.FieldFormat,
            FormatStated = item.FieldFormatStated,
            Bookmark = item.FieldBookmark,
            Style = item.Style,
            Estimate = estimate,
            X = _x,
            Width = width,
            Ascent = item.Style.Ascent,
            Descent = item.Style.Descent,
            LineHeight = item.Style.LineHeight,
            Link = item.Link,
        });

        _x += width;
    }
}
