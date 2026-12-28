using System.Globalization;
using Inkwright;
using Quillwright.Formats;
using Quillwright.Model;
using Quillwright.Pdf.Fonts;
using Quillwright.Primitives;
using Quillwright.Styles;

namespace Quillwright.Pdf;

/// <summary>
/// Everything one render needs to reach: where it reads from, where it writes to, and the
/// services — fonts, colours, diagnostics — that both halves share.
/// </summary>
internal sealed class PdfExportContext
{
    internal PdfExportContext(
        WordDocument source, PdfDocument pdf, PdfExportOptions options, PdfExportDiagnostics diagnostics)
    {
        Source = source;
        Pdf = pdf;
        Options = options;
        Diagnostics = diagnostics;
        Contents = new Layout.ContentsPlan(source, options.UpdatePageFields && options.UpdateTableOfContents);
        Fonts = new FontMap(pdf, options, diagnostics, source.Theme);
        Hyphenation = Layout.Hyphenator.Create(source, options, diagnostics);
    }

    /// <summary>The document being rendered.</summary>
    public WordDocument Source { get; }

    internal Layout.ContentsPlan Contents { get; }

    /// <summary>The document being produced.</summary>
    public PdfDocument Pdf { get; }

    /// <summary>How the caller wants it rendered.</summary>
    public PdfExportOptions Options { get; }

    /// <summary>What had to be worked around.</summary>
    public PdfExportDiagnostics Diagnostics { get; }

    /// <summary>Fonts, already substituted and embedded.</summary>
    public FontMap Fonts { get; }

    /// <summary>
    /// What the markup of a picture asks for that is not drawn. A picture whose markup is about to
    /// be written anew asks for nothing any more.
    /// </summary>
    /// <param name="picture">The picture about to be drawn.</param>
    public DrawingLoss LossesOf(Picture picture)
    {
        if (picture.OriginalXml is not { } markup || picture.IsDirty)
            return DrawingLoss.None;

        if (!_pictures.TryGetValue(picture, out DrawingLoss losses))
        {
            losses = ShapePartReader.LossesOf(markup);
            _pictures[picture] = losses;
        }

        return losses;
    }

    private readonly Dictionary<Picture, DrawingLoss> _pictures = new(ReferenceEqualityComparer.Instance);

    /// <summary>The characters no font at hand could draw.</summary>
    public Render.GlyphGaps Glyphs { get; } = new();

    /// <summary>Where words may break, or <see langword="null"/> when the document does not hyphenate.</summary>
    public Layout.Hyphenator? Hyphenation { get; }

    /// <summary>The formatting that actually applies, after the whole style chain.</summary>
    public StyleResolver Resolver => Source.Resolver;

    /// <summary>
    /// The colour to paint with. The automatic colour is not a colour but an instruction to pick
    /// one from context, so the caller says what context means here.
    /// </summary>
    /// <param name="color">The colour as the document states it.</param>
    /// <param name="fallback">What the automatic colour, or an unresolvable theme slot, means.</param>
    public PdfColor ColorOf(WordColor color, PdfColor fallback) =>
        Source.ResolveColor(color) is { } rgb ? PdfColor.FromRgb(rgb) : fallback;

    /// <summary>The colour a shading paints, or <see langword="null"/> when it paints nothing.</summary>
    /// <remarks>
    /// A pattern lays its own colour over the fill, and a percentage pattern is exactly that share
    /// of it: Word prints a quarter of black over white as the grey half-way between the two
    /// quarters, not as dots. The stripes and the grids keep their average tone and lose their
    /// lines, which is said.
    /// </remarks>
    /// <param name="shading">The shading as the document states it.</param>
    public PdfColor? ShadingOf(Shading? shading)
    {
        if (shading is null || shading.IsEmpty || shading.Pattern == ShadingPattern.Nil)
            return null;

        if (shading.Pattern == ShadingPattern.Solid)
            return shading.Color.IsAuto ? null : ColorOf(shading.Color, PdfColor.White);

        if (shading.Pattern == ShadingPattern.Clear)
            return shading.Fill.IsAuto ? null : ColorOf(shading.Fill, PdfColor.White);

        if (Coverage(shading.CustomPattern) is not { } share)
        {
            // What Word's own patterns cover, measured on its output.
            share = shading.CustomPattern switch
            {
                "diagCross" => 0.75,
                "thinHorzCross" or "thinDiagCross" => 0.4375,
                "thinHorzStripe" or "thinVertStripe" or "thinDiagStripe" or "thinReverseDiagStripe" => 0.25,
                _ => 0.5,
            };

            Diagnostics.Add(
                PdfExportWarningKind.LayoutApproximated,
                "A striped or crossed shading is painted in its average colour rather than as lines.",
                "shading-pattern");
        }

        uint over = Source.ResolveColor(shading.Color) ?? 0x000000;
        uint under = Source.ResolveColor(shading.Fill) ?? 0xFFFFFF;
        return PdfColor.FromRgb((Mix(16) << 16) | (Mix(8) << 8) | Mix(0));

        uint Mix(int shift)
        {
            double above = (over >> shift) & 0xFF;
            double below = (under >> shift) & 0xFF;
            return (uint)Math.Round((above * share) + (below * (1 - share)));
        }
    }

    /// <summary>
    /// The share of a percentage pattern, such as a quarter for <c>pct25</c>. The names drop the
    /// half that four of the shares have.
    /// </summary>
    private static double? Coverage(string? pattern) =>
        pattern is { Length: > 3 } && pattern.StartsWith("pct", StringComparison.Ordinal) &&
        int.TryParse(pattern.AsSpan(3), NumberStyles.None, CultureInfo.InvariantCulture, out int percent)
            ? (percent is 12 or 37 or 62 or 87 ? percent + 0.5 : Math.Min(percent, 100)) / 100
            : null;

    /// <summary>The colour of a highlighter, which comes from a fixed palette rather than a value.</summary>
    /// <param name="highlight">The palette entry.</param>
    /// <returns>The colour, or <see langword="null"/> when nothing is highlighted.</returns>
    public static PdfColor? HighlightColorOf(HighlightColor highlight) => highlight switch
    {
        HighlightColor.None => null,
        HighlightColor.Black => PdfColor.FromRgb(0x000000),
        HighlightColor.Blue => PdfColor.FromRgb(0x0000FF),
        HighlightColor.Cyan => PdfColor.FromRgb(0x00FFFF),
        HighlightColor.Green => PdfColor.FromRgb(0x00FF00),
        HighlightColor.Magenta => PdfColor.FromRgb(0xFF00FF),
        HighlightColor.Red => PdfColor.FromRgb(0xFF0000),
        HighlightColor.Yellow => PdfColor.FromRgb(0xFFFF00),
        HighlightColor.White => PdfColor.FromRgb(0xFFFFFF),
        HighlightColor.DarkBlue => PdfColor.FromRgb(0x000080),
        HighlightColor.DarkCyan => PdfColor.FromRgb(0x008080),
        HighlightColor.DarkGreen => PdfColor.FromRgb(0x008000),
        HighlightColor.DarkMagenta => PdfColor.FromRgb(0x800080),
        HighlightColor.DarkRed => PdfColor.FromRgb(0x800000),
        HighlightColor.DarkYellow => PdfColor.FromRgb(0x808000),
        HighlightColor.DarkGray => PdfColor.FromRgb(0x808080),
        HighlightColor.LightGray => PdfColor.FromRgb(0xC0C0C0),
        _ => null,
    };
}
