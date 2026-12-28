using System.Globalization;
using System.Xml;
using Quillwright.Model;
using Quillwright.Primitives;
using Quillwright.Styles;

namespace Quillwright.Formats;

/// <summary>
/// Takes a drawing apart into the things it draws: one for an ordinary shape, one for every member
/// of a group, each at its own place.
/// </summary>
/// <remarks>
/// <para>
/// A group states its members in coordinates of its own and says how those map onto the box it was
/// given, and groups nest, so a place is only known once every scale above it has been applied.
/// </para>
/// <para>
/// A drawing written twice — for this reader and for an older one — is read once, from the first
/// branch that draws anything. The text boxes of the other branches are counted all the same,
/// because the caller finds text boxes by their place in the whole markup.
/// </para>
/// </remarks>
internal sealed partial class ShapePartReader
{
    private readonly List<ShapePart> _parts = [];
    private readonly Func<string, ImageData?>? _images;
    private readonly double _width;
    private readonly double _height;
    private int _boxes;
    private bool _isGroup;

    private ShapePartReader(DrawingGeometry whole, Func<string, ImageData?>? images)
    {
        _width = whole.Width;
        _height = whole.Height;
        _images = images;
    }

    /// <summary>Reads the parts of a drawing.</summary>
    /// <param name="markup">The whole element: a drawing, a VML picture, or a compatibility block.</param>
    /// <param name="whole">What is known of the drawing as a whole, its size above all.</param>
    /// <param name="images">Finds the image a relationship names, or nothing to leave images out.</param>
    /// <returns>The parts in the order they are painted, and whether they are members of a group.</returns>
    public static (IReadOnlyList<ShapePart> Parts, bool IsGroup) Read(
        string markup, DrawingGeometry whole, Func<string, ImageData?>? images = null)
    {
        var reader = new ShapePartReader(whole, images);
        using var xml = XmlReader.Create(new StringReader(markup), Xml.XmlDefaults.ReaderSettings);
        if (xml.MoveToContent() == XmlNodeType.Element)
            reader.Visit(xml, xml.LocalName, Placement.Whole);

        return (reader._parts, reader._isGroup);
    }

    /// <summary>What the markup of a picture asks for beyond the image, its size and its place.</summary>
    /// <param name="markup">The whole element the picture was read from.</param>
    public static DrawingLoss LossesOf(string markup)
    {
        (IReadOnlyList<ShapePart> parts, _) = Read(markup, DrawingGeometry.Read(markup));
        DrawingLoss losses = DrawingLoss.None;
        foreach (ShapePart part in parts)
        {
            losses |= part.Losses;
            if (part.Outline is not null)
                losses |= DrawingLoss.Line;
        }

        // The image is a part of the picture itself, which knows where to find it.
        return losses & ~(DrawingLoss.Object | DrawingLoss.Fill);
    }

    /// <summary>Maps the coordinates of a group onto those of the whole drawing.</summary>
    private readonly record struct Placement(double ScaleX, double ScaleY, double Left, double Top, bool IsWhole)
    {
        /// <summary>Outside every group: a shape found here takes up the whole drawing.</summary>
        public static Placement Whole => new(1, 1, 0, 0, IsWhole: true);

        /// <summary>The mapping of a group standing inside this one.</summary>
        public Placement Inside(Box own, Box child)
        {
            double x = child.Width > 0 ? own.Width / child.Width : 1;
            double y = child.Height > 0 ? own.Height / child.Height : 1;
            return new Placement(
                ScaleX * x,
                ScaleY * y,
                Left + (ScaleX * (own.X - (child.X * x))),
                Top + (ScaleY * (own.Y - (child.Y * y))),
                IsWhole: false);
        }
    }

    private readonly record struct Box(double X, double Y, double Width, double Height);

    /// <summary>What has been read of a part whose element is still open.</summary>
    private sealed class Draft
    {
        public Box Box { get; set; }

        public Box Child { get; set; }

        public ShapePart Part { get; set; } = new();

        public DrawingLoss Losses { get; set; }

        public bool FillStated { get; set; }

        public bool LineStated { get; set; }

        public double? LineWidth { get; set; }

        public BorderStyle Dash { get; set; } = BorderStyle.Single;

        public bool FlipsVertically { get; set; }

        public bool FlipsHorizontally { get; set; }
    }

    private void Visit(XmlReader xml, string name, Placement placement)
    {
        switch (name)
        {
            case "AlternateContent" when xml.NamespaceURI == DocxSchema.NsMarkupCompatibility:
                ReadAlternatives(xml, placement);
                break;

            case "drawing" or "pict" or "object" or "inline" or "anchor" or "graphic" or "graphicData":
                XmlHelp.ForEachChild(xml, (reader, child) => Visit(reader, child, placement));
                break;

            case "wgp" or "grpSp" or "wpc":
                ReadGroup(xml, placement);
                break;

            case "wsp":
                ReadShape(xml, placement);
                break;

            case "pic" when xml.NamespaceURI == DocxSchema.NsPicture:
                ReadPicture(xml, placement);
                break;

            case "graphicFrame":
                ReadFrame(xml, placement);
                break;

            default:
                if (xml.NamespaceURI == DocxSchema.NsVml)
                    VisitVml(xml, name, placement);
                else
                    Pass(xml);
                break;
        }
    }

    /// <summary>Reads the first branch that draws something and steps over the rest.</summary>
    private void ReadAlternatives(XmlReader xml, Placement placement)
    {
        int before = _parts.Count;
        XmlHelp.ForEachChild(xml, (reader, name) =>
        {
            if (_parts.Count == before && (name is "Choice" or "Fallback"))
                XmlHelp.ForEachChild(reader, (inner, child) => Visit(inner, child, placement));
            else
                Pass(reader);
        });
    }

    /// <summary>Steps over an element, counting the text boxes it holds.</summary>
    private void Pass(XmlReader xml)
    {
        if (xml.IsEmptyElement)
        {
            xml.Read();
            return;
        }

        int depth = xml.Depth;
        do
        {
            if (IsTextBox(xml))
                _boxes++;
        }
        while (xml.Read() && xml.Depth > depth);

        xml.Read();
    }

    private static bool IsTextBox(XmlReader xml) =>
        xml.NodeType == XmlNodeType.Element && !xml.IsEmptyElement &&
        xml.LocalName == "txbxContent" && DocxSchema.IsWordNamespace(xml.NamespaceURI);

    private void ReadGroup(XmlReader xml, Placement placement)
    {
        _isGroup = true;
        Placement inside = placement with { IsWhole = false };

        XmlHelp.ForEachChild(xml, (reader, name) =>
        {
            if (name != "grpSpPr")
            {
                Visit(reader, name, inside);
                return;
            }

            // The properties come first, so the mapping is in place before any member is met.
            var draft = new Draft();
            ReadProperties(reader, draft);
            Box own = placement.IsWhole ? new Box(0, 0, _width, _height) : draft.Box;
            if (draft.Child is { Width: > 0, Height: > 0 })
                inside = placement.Inside(own, draft.Child);
            else if (!placement.IsWhole)
                inside = placement.Inside(own, new Box(0, 0, own.Width, own.Height));

            if ((draft.Losses & (DrawingLoss.Rotated | DrawingLoss.Flipped)) != 0)
                _parts.Add(new ShapePart { Losses = draft.Losses & (DrawingLoss.Rotated | DrawingLoss.Flipped) });
        });
    }

    private void ReadShape(XmlReader xml, Placement placement)
    {
        var draft = new Draft();
        XmlHelp.ForEachChild(xml, (reader, name) =>
        {
            switch (name)
            {
                case "spPr":
                    ReadProperties(reader, draft);
                    break;
                case "style":
                    ReadStyle(reader, draft);
                    break;
                case "txbx":
                    XmlHelp.ForEachChild(reader, (inner, _) => ReadWords(inner, draft));
                    break;
                case "bodyPr":
                    ReadBody(reader, draft);
                    break;
                default:
                    Pass(reader);
                    break;
            }
        });

        Add(draft, placement);
    }

    /// <summary>Notes which text box the words of a part are in, and steps over them.</summary>
    private void ReadWords(XmlReader xml, Draft draft)
    {
        if (IsTextBox(xml))
            draft.Part = draft.Part with { Box = _boxes };

        Pass(xml);
    }

    private void ReadPicture(XmlReader xml, Placement placement)
    {
        var draft = new Draft { FillStated = true, LineStated = true };
        string? image = null;

        XmlHelp.ForEachChild(xml, (reader, name) =>
        {
            if (name == "spPr")
            {
                ReadProperties(reader, draft);
                return;
            }

            if (name != "blipFill")
            {
                Pass(reader);
                return;
            }

            XmlHelp.ForEachChild(reader, (fill, part) =>
            {
                if (part == "blip")
                {
                    image = XmlHelp.RelAttr(fill, "embed");
                    XmlHelp.ForEachChild(fill, (effect, kind) =>
                    {
                        if (kind != "extLst")
                            draft.Losses |= DrawingLoss.Effects;
                        effect.Skip();
                    });
                    return;
                }

                if (part == "srcRect" && Crops(fill))
                    draft.Losses |= DrawingLoss.Cropped;
                fill.Skip();
            });
        });

        ShowImage(draft, image);
        Add(draft, placement);
    }

    private void ShowImage(Draft draft, string? relationshipId)
    {
        ImageData? found = relationshipId is null ? null : _images?.Invoke(relationshipId);
        draft.Part = draft.Part with { Image = found };
        if (found is null)
            draft.Losses |= DrawingLoss.Object;
    }

    private static bool Crops(XmlReader xml) =>
        IsCut(xml.GetAttribute("l")) || IsCut(xml.GetAttribute("t")) ||
        IsCut(xml.GetAttribute("r")) || IsCut(xml.GetAttribute("b"));

    private static bool IsCut(string? value) => value is { Length: > 0 } and not ("0" or "0%");

    /// <summary>Reads an object a group holds in a frame, such as a chart, which is not drawn.</summary>
    private void ReadFrame(XmlReader xml, Placement placement)
    {
        var draft = new Draft { FillStated = true, LineStated = true, Losses = DrawingLoss.Object };
        XmlHelp.ForEachChild(xml, (reader, name) =>
        {
            if (name == "xfrm")
                ReadTransform(reader, draft);
            else
                Pass(reader);
        });

        Add(draft, placement);
    }

    private static void ReadProperties(XmlReader xml, Draft draft) =>
        XmlHelp.ForEachChild(xml, (reader, name) =>
        {
            switch (name)
            {
                case "xfrm":
                    ReadTransform(reader, draft);
                    return;

                case "prstGeom":
                    string? preset = reader.GetAttribute("prst");
                    if (preset is "line" or "straightConnector1")
                        draft.Part = draft.Part with { IsLine = true };
                    else if (preset is not (null or "rect" or "flowChartProcess"))
                        draft.Losses |= DrawingLoss.Silhouette;
                    break;

                case "custGeom":
                    draft.Losses |= DrawingLoss.Silhouette;
                    break;

                case "noFill":
                    draft.FillStated = true;
                    break;

                case "solidFill":
                    draft.FillStated = true;
                    SetFill(draft, DrawingColorReader.Read(reader));
                    return;

                case "gradFill":
                    // One of its colours is a better background for the words than none, and the
                    // first is the one the eye meets first.
                    draft.FillStated = true;
                    draft.Losses |= DrawingLoss.Fill;
                    draft.Part = draft.Part with { Fill = ReadFirstStop(reader) };
                    return;

                case "blipFill" or "pattFill" or "grpFill":
                    draft.FillStated = true;
                    draft.Losses |= DrawingLoss.Fill;
                    break;

                case "ln":
                    ReadLine(reader, draft);
                    return;

                case "effectLst" or "effectDag" or "sp3d":
                    if (HoldsElements(reader))
                        draft.Losses |= DrawingLoss.Effects;
                    return;

                default:
                    break;
            }

            reader.Skip();
        });

    private static void SetFill(Draft draft, WordColor? color)
    {
        draft.Part = draft.Part with { Fill = color };
        if (color is null)
            draft.Losses |= DrawingLoss.Fill;
    }

    private static WordColor? ReadFirstStop(XmlReader xml)
    {
        WordColor? first = null;
        XmlHelp.ForEachChild(xml, (reader, name) =>
        {
            if (name != "gsLst")
            {
                reader.Skip();
                return;
            }

            XmlHelp.ForEachChild(reader, (stop, _) =>
            {
                if (first is null)
                    first = DrawingColorReader.Read(stop);
                else
                    stop.Skip();
            });
        });

        return first;
    }

    private static bool HoldsElements(XmlReader xml)
    {
        bool any = false;
        XmlHelp.ForEachChild(xml, (reader, _) =>
        {
            any = true;
            reader.Skip();
        });

        return any;
    }

    private static void ReadTransform(XmlReader xml, Draft draft)
    {
        if (Number(xml.GetAttribute("rot")) % 21600000 != 0)
            draft.Losses |= DrawingLoss.Rotated;

        draft.FlipsHorizontally = xml.GetAttribute("flipH") is "1" or "true";
        draft.FlipsVertically = xml.GetAttribute("flipV") is "1" or "true";
        if (draft.FlipsHorizontally || draft.FlipsVertically)
            draft.Losses |= DrawingLoss.Flipped;

        XmlHelp.ForEachChild(xml, (reader, name) =>
        {
            switch (name)
            {
                case "off":
                    draft.Box = draft.Box with { X = Number(reader.GetAttribute("x")), Y = Number(reader.GetAttribute("y")) };
                    break;
                case "ext":
                    draft.Box = draft.Box with { Width = Number(reader.GetAttribute("cx")), Height = Number(reader.GetAttribute("cy")) };
                    break;
                case "chOff":
                    draft.Child = draft.Child with { X = Number(reader.GetAttribute("x")), Y = Number(reader.GetAttribute("y")) };
                    break;
                case "chExt":
                    draft.Child = draft.Child with { Width = Number(reader.GetAttribute("cx")), Height = Number(reader.GetAttribute("cy")) };
                    break;
                default:
                    break;
            }

            reader.Skip();
        });
    }

    private static void ReadLine(XmlReader xml, Draft draft)
    {
        if (xml.GetAttribute("w") is { Length: > 0 } width)
            draft.LineWidth = Number(width);

        XmlHelp.ForEachChild(xml, (reader, name) =>
        {
            switch (name)
            {
                case "noFill":
                    draft.LineStated = true;
                    draft.Part = draft.Part with { Outline = null };
                    break;

                case "solidFill":
                    draft.LineStated = true;
                    if (DrawingColorReader.Read(reader) is { } color)
                        draft.Part = draft.Part with { Outline = BorderLine.Single(Length.Zero, color) };
                    else
                        draft.Losses |= DrawingLoss.Line;
                    return;

                case "gradFill" or "pattFill":
                    draft.LineStated = true;
                    draft.Losses |= DrawingLoss.Line;
                    break;

                case "prstDash":
                    draft.Dash = reader.GetAttribute("val") switch
                    {
                        "dash" or "lgDash" or "sysDash" => BorderStyle.Dashed,
                        "dot" or "sysDot" => BorderStyle.Dotted,
                        "dashDot" or "lgDashDot" or "sysDashDot" => BorderStyle.DotDash,
                        "lgDashDotDot" or "sysDashDotDot" => BorderStyle.DotDotDash,
                        _ => BorderStyle.Single,
                    };
                    break;

                case "headEnd" or "tailEnd" when reader.GetAttribute("type") is { } end and not "none":
                    draft.Losses |= DrawingLoss.Arrowheads;
                    break;

                default:
                    break;
            }

            reader.Skip();
        });
    }

    /// <summary>
    /// Reads the style a shape falls back on for whatever its own properties leave unsaid. A shape
    /// drawn in Word and never recoloured states nothing else.
    /// </summary>
    private static void ReadStyle(XmlReader xml, Draft draft) =>
        XmlHelp.ForEachChild(xml, (reader, name) =>
        {
            int index = (int)Number(reader.GetAttribute("idx"));
            WordColor? color = DrawingColorReader.Read(reader);

            switch (name)
            {
                case "lnRef" when !draft.LineStated && index > 0:
                    if (color is { } line)
                        draft.Part = draft.Part with { Outline = BorderLine.Single(Length.Zero, line) };
                    else
                        draft.Losses |= DrawingLoss.Line;

                    // The three widths of the theme Word has shipped since 2013.
                    draft.LineWidth ??= index switch { 1 => 6350, 2 => 12700, _ => 19050 };
                    break;

                case "fillRef" when !draft.FillStated && index > 0:
                    SetFill(draft, color);
                    break;

                case "fontRef":
                    draft.Part = draft.Part with { TextColor = color };
                    break;

                default:
                    break;
            }
        });

    private static void ReadBody(XmlReader xml, Draft draft)
    {
        ShapePart part = draft.Part;
        draft.Part = part with
        {
            InsetLeft = Inset(xml.GetAttribute("lIns"), part.InsetLeft),
            InsetTop = Inset(xml.GetAttribute("tIns"), part.InsetTop),
            InsetRight = Inset(xml.GetAttribute("rIns"), part.InsetRight),
            InsetBottom = Inset(xml.GetAttribute("bIns"), part.InsetBottom),
            Placement = xml.GetAttribute("anchor") switch
            {
                "ctr" => VerticalCellAlignment.Center,
                "b" => VerticalCellAlignment.Bottom,
                _ => VerticalCellAlignment.Top,
            },
            Direction = xml.GetAttribute("vert") switch
            {
                "vert" or "eaVert" => TextDirection.TopToBottomRightToLeft,
                "vert270" => TextDirection.BottomToTopLeftToRight,
                "mongolianVert" => TextDirection.TopToBottomLeftToRight,
                _ => part.Direction,
            },
        };

        xml.Skip();
    }

    private static Length Inset(string? value, Length unstated) =>
        value is { Length: > 0 } ? Length.FromEmu((long)Number(value)) : unstated;

    /// <summary>Finishes a part and puts it where it belongs in the whole drawing.</summary>
    private void Add(Draft draft, Placement placement)
    {
        Box box = placement.IsWhole ? new Box(0, 0, _width, _height) : draft.Box;
        BorderLine? outline = draft.Part.Outline is { } line
            ? line with { Width = Length.FromEmu((long)(draft.LineWidth ?? 9525)), Style = draft.Dash }
            : null;

        // A straight line has no left and right to swap; being mirrored once is what makes it rise.
        DrawingLoss losses = draft.Losses;
        if (draft.Part.IsLine)
            losses &= ~DrawingLoss.Flipped;

        _parts.Add(draft.Part with
        {
            X = Scaled(placement.Left + (box.X * placement.ScaleX)),
            Y = Scaled(placement.Top + (box.Y * placement.ScaleY)),
            Width = Scaled(box.Width * placement.ScaleX),
            Height = Scaled(box.Height * placement.ScaleY),
            Outline = outline,
            Rises = draft.Part.IsLine && draft.FlipsHorizontally != draft.FlipsVertically,
            Losses = losses,
        });

        static Length Scaled(double emu) => Length.FromEmu((long)Math.Round(emu));
    }

    private static double Number(string? value) =>
        double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out double parsed) &&
        double.IsFinite(parsed)
            ? parsed
            : 0;
}
