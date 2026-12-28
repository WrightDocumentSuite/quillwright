using Quillwright.Primitives;
using Quillwright.Styles;

namespace Quillwright.Model;

/// <summary>What the markup of a drawing asks for that nothing here models.</summary>
/// <remarks>
/// The bytes keep all of it, so a document that is saved again loses nothing. A renderer reads
/// these to be able to say what the page it drew is missing.
/// </remarks>
[Flags]
internal enum DrawingLoss
{
    /// <summary>Nothing is lost.</summary>
    None = 0,

    /// <summary>The drawing is turned by an angle.</summary>
    Rotated = 1,

    /// <summary>The drawing is mirrored.</summary>
    Flipped = 2,

    /// <summary>Only a part of the image is meant to show.</summary>
    Cropped = 4,

    /// <summary>The outline is something other than a rectangle or a straight line.</summary>
    Silhouette = 8,

    /// <summary>The fill is a gradient, a pattern, a picture or a colour that cannot be resolved.</summary>
    Fill = 16,

    /// <summary>The line round it is one whose colour cannot be resolved.</summary>
    Line = 32,

    /// <summary>Shadows, glows, recolouring and the like.</summary>
    Effects = 64,

    /// <summary>The ends of a line carry arrowheads.</summary>
    Arrowheads = 128,

    /// <summary>A chart, a word art or another object a group holds.</summary>
    Object = 256,
}

/// <summary>
/// One thing a shape draws: the shape itself, or one member of a group of them.
/// </summary>
/// <remarks>
/// Everything here is a reading of the markup the shape keeps, never a second copy of it. The place
/// and the size are already in the coordinates of the outermost drawing, whatever scaling the
/// groups in between apply.
/// </remarks>
internal sealed record ShapePart
{
    /// <summary>The left edge, from the left edge of the whole drawing.</summary>
    public Length X { get; init; }

    /// <summary>The top edge, from the top edge of the whole drawing.</summary>
    public Length Y { get; init; }

    /// <summary>How wide the part is.</summary>
    public Length Width { get; init; }

    /// <summary>How tall the part is.</summary>
    public Length Height { get; init; }

    /// <summary>The background, or <see langword="null"/> when it has none.</summary>
    public WordColor? Fill { get; init; }

    /// <summary>The line round it, or along it for a connector.</summary>
    public BorderLine? Outline { get; init; }

    /// <summary>The colour of the text that states none, which a shape style may name.</summary>
    public WordColor? TextColor { get; init; }

    /// <summary>Whether this is a straight line rather than a box.</summary>
    public bool IsLine { get; init; }

    /// <summary>Whether that line runs from the bottom left to the top right.</summary>
    public bool Rises { get; init; }

    /// <summary>Which way the words inside flow.</summary>
    public TextDirection Direction { get; init; }

    /// <summary>Where the words sit between the top and the bottom.</summary>
    public VerticalCellAlignment Placement { get; init; }

    /// <summary>Space between the left edge and the text.</summary>
    public Length InsetLeft { get; init; } = Length.FromPoints(7.2);

    /// <summary>Space between the top edge and the text.</summary>
    public Length InsetTop { get; init; } = Length.FromPoints(3.6);

    /// <summary>Space between the right edge and the text.</summary>
    public Length InsetRight { get; init; } = Length.FromPoints(7.2);

    /// <summary>Space between the bottom edge and the text.</summary>
    public Length InsetBottom { get; init; } = Length.FromPoints(3.6);

    /// <summary>The image a picture of a group shows.</summary>
    public ImageData? Image { get; init; }

    /// <summary>
    /// Which text box holds the words: while reading, its place among the content elements of the
    /// markup; once in a <see cref="Shape"/>, its place in <see cref="Shape.TextBoxes"/>. Below
    /// nought when there are no words.
    /// </summary>
    public int Box { get; init; } = -1;

    /// <summary>What the markup asks for that is not carried here.</summary>
    public DrawingLoss Losses { get; init; }
}
