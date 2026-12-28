using Quillwright.Model;
using Quillwright.Primitives;

namespace Quillwright.Pdf.Layout;

/// <summary>
/// The measurements of one page in points, with the origin at the top-left corner and the vertical
/// axis pointing down.
/// </summary>
/// <remarks>
/// Word measures in twips from the top of the page; PDF measures in points from the bottom. Rather
/// than flipping in a dozen places, the whole layout runs in this top-down space and the renderer
/// flips once, at the moment it writes a coordinate. <see cref="ToPdfY"/> is that one place.
/// </remarks>
internal readonly record struct PageGeometry
{
    private PageGeometry(
        double width,
        double height,
        double marginTop,
        double marginRight,
        double marginBottom,
        double marginLeft,
        double headerDistance,
        double footerDistance,
        double headerHeight,
        double footerHeight)
    {
        Width = width;
        Height = height;
        MarginTop = marginTop;
        MarginRight = marginRight;
        MarginBottom = marginBottom;
        MarginLeft = marginLeft;
        HeaderDistance = headerDistance;
        FooterDistance = footerDistance;
        HeaderHeight = headerHeight;
        FooterHeight = footerHeight;
    }

    /// <summary>The page width in points.</summary>
    public double Width { get; }

    /// <summary>The page height in points.</summary>
    public double Height { get; }

    /// <summary>Space above the body.</summary>
    public double MarginTop { get; }

    /// <summary>Space to the right of the body.</summary>
    public double MarginRight { get; }

    /// <summary>Space below the body.</summary>
    public double MarginBottom { get; }

    /// <summary>Space to the left of the body, gutter included.</summary>
    public double MarginLeft { get; }

    /// <summary>Distance from the top of the page to the top of the header.</summary>
    public double HeaderDistance { get; }

    /// <summary>Distance from the bottom of the page to the bottom of the footer.</summary>
    public double FooterDistance { get; }

    /// <summary>How tall the header of this page is.</summary>
    public double HeaderHeight { get; }

    /// <summary>How tall the footer of this page is.</summary>
    public double FooterHeight { get; }

    /// <summary>The left edge of the body.</summary>
    public double ContentLeft => MarginLeft;

    /// <summary>The right edge of the body.</summary>
    public double ContentRight => Width - MarginRight;

    /// <summary>How wide the body is.</summary>
    public double ContentWidth => Math.Max(0, ContentRight - ContentLeft);

    /// <summary>
    /// The top edge of the body, measured downwards from the top of the page. A header taller
    /// than the top margin pushes the body down rather than being drawn over it.
    /// </summary>
    public double ContentTop => Math.Max(MarginTop, HeaderDistance + HeaderHeight);

    /// <summary>The bottom edge of the body, measured downwards from the top of the page.</summary>
    public double ContentBottom => Height - Math.Max(MarginBottom, FooterDistance + FooterHeight);

    /// <summary>How tall the body is.</summary>
    public double ContentHeight => Math.Max(0, ContentBottom - ContentTop);

    /// <summary>The size to give the PDF page.</summary>
    public Inkwright.PageSize Size => new(Width, Height);

    /// <summary>Converts a distance measured down from the top of the page into a PDF coordinate.</summary>
    /// <param name="y">The distance from the top of the page, in points.</param>
    public double ToPdfY(double y) => Height - y;

    /// <summary>The same page with a header and a footer of the given heights on it.</summary>
    /// <param name="header">How tall the header is.</param>
    /// <param name="footer">How tall the footer is.</param>
    public PageGeometry WithFurniture(double header, double footer) => new(
        Width,
        Height,
        MarginTop,
        MarginRight,
        MarginBottom,
        MarginLeft,
        HeaderDistance,
        FooterDistance,
        Math.Max(0, header),
        Math.Max(0, footer));

    /// <summary>
    /// The same page with the side margins of another setup, which is what a section that starts in
    /// the middle of the page brings to it. Everything above and below stays as the page has it.
    /// </summary>
    /// <param name="other">The setup to take the sides from.</param>
    public PageGeometry WithSidesOf(PageGeometry other) => new(
        Width,
        Height,
        MarginTop,
        other.MarginRight,
        MarginBottom,
        other.MarginLeft,
        HeaderDistance,
        FooterDistance,
        HeaderHeight,
        FooterHeight);

    /// <summary>Whether both are printed on the same paper, turned the same way.</summary>
    /// <param name="other">The other page.</param>
    public bool SamePaper(PageGeometry other) =>
        Math.Abs(Width - other.Width) < 0.5 && Math.Abs(Height - other.Height) < 0.5;

    /// <summary>The same page with neither, which is what the header itself is laid out against.</summary>
    public PageGeometry WithoutFurniture => WithFurniture(0, 0);

    /// <summary>
    /// Reads the geometry of a section. The gutter widens the binding edge, which for a
    /// left-to-right section is the left margin.
    /// </summary>
    /// <param name="properties">The section's page setup.</param>
    /// <param name="mirrored">
    /// Whether this is the left-hand page of a document with mirrored margins. Its two side
    /// margins trade places and the gutter moves with the inner one, because left and right then
    /// mean inside and outside.
    /// </param>
    public static PageGeometry From(SectionProperties properties, bool mirrored = false)
    {
        ArgumentNullException.ThrowIfNull(properties);

        PageMargins margins = properties.Margins;
        double gutter = Points(margins.Gutter);
        bool gutterOnRight = mirrored != properties.RightToLeftGutter;
        Length left = mirrored ? margins.Right : margins.Left;
        Length right = mirrored ? margins.Left : margins.Right;

        return new PageGeometry(
            width: Points(properties.PageWidth),
            height: Points(properties.PageHeight),
            marginTop: Points(margins.Top),
            marginRight: Points(right) + (gutterOnRight ? gutter : 0),
            marginBottom: Points(margins.Bottom),
            marginLeft: Points(left) + (gutterOnRight ? 0 : gutter),
            headerDistance: Points(margins.Header),
            footerDistance: Points(margins.Footer),
            headerHeight: 0,
            footerHeight: 0);
    }

    /// <summary>A length in points, which is the unit the whole layout works in.</summary>
    public static double Points(Length length) => length.Points;
}
