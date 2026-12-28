using System.Xml;
using Quillwright.Model;
using Quillwright.Primitives;
using Quillwright.Styles;

namespace Quillwright.Formats;

/// <summary>
/// The legacy half: the same parts, read from VML. A document converted out of the binary format
/// has nothing else.
/// </summary>
internal sealed partial class ShapePartReader
{
    private void VisitVml(XmlReader xml, string name, Placement placement)
    {
        switch (name)
        {
            case "group":
                ReadVmlGroup(xml, placement);
                break;

            case "shape" or "rect" or "roundrect" or "oval" or "line" or "polyline" or "arc" or "curve" or "image":
                ReadVmlShape(xml, name, placement);
                break;

            default:
                Pass(xml);
                break;
        }
    }

    private void ReadVmlGroup(XmlReader xml, Placement placement)
    {
        _isGroup = true;

        Dictionary<string, string> style = VmlStyle(xml.GetAttribute("style"));
        (double left, double top) = Pair(xml.GetAttribute("coordorigin"), 0, 0);
        (double width, double height) = Pair(xml.GetAttribute("coordsize"), 1000, 1000);

        Box own = placement.IsWhole ? new Box(0, 0, _width, _height) : VmlBox(style);
        Placement inside = placement.Inside(own, new Box(left, top, width, height));

        DrawingLoss turned = Turned(style);
        if (turned != DrawingLoss.None)
            _parts.Add(new ShapePart { Losses = turned });

        XmlHelp.ForEachChild(xml, (reader, name) => Visit(reader, name, inside));
    }

    private void ReadVmlShape(XmlReader xml, string name, Placement placement)
    {
        string? type = xml.GetAttribute("type");
        bool picture = name == "image" || IsType(type, 75);
        bool connector = name == "line" || IsType(type, 32) || IsType(type, 20);
        Dictionary<string, string> style = VmlStyle(xml.GetAttribute("style"));

        var draft = new Draft { Box = VmlBox(style), Losses = Turned(style) };
        draft.FlipsHorizontally = style.GetValueOrDefault("flip")?.Contains('x') == true;
        draft.FlipsVertically = style.GetValueOrDefault("flip")?.Contains('y') == true;

        if (name == "line")
            ReadVmlEnds(xml, draft);
        else if (name is not ("rect" or "image") && !picture && !connector && !IsType(type, 202) && !IsType(type, 1))
            draft.Losses |= DrawingLoss.Silhouette;

        // Unlike the modern language this one paints what nobody mentioned: white inside, a thin
        // black line round it. Only a picture frame starts out bare.
        if (!picture && !connector && IsOn(xml.GetAttribute("filled")))
        {
            string? fill = xml.GetAttribute("fillcolor");
            SetFill(draft, fill is null ? WordColor.White : DrawingColorReader.ReadVml(fill));
        }

        if (IsOn(xml.GetAttribute("stroked"), unstated: !picture))
        {
            string? stroke = xml.GetAttribute("strokecolor");
            if ((stroke is null ? WordColor.Black : DrawingColorReader.ReadVml(stroke)) is { } color)
                draft.Part = draft.Part with { Outline = BorderLine.Single(Length.Zero, color) };
            else
                draft.Losses |= DrawingLoss.Line;

            draft.LineWidth = DrawingGeometry.VmlLength(xml.GetAttribute("strokeweight"))?.Emu ?? 9525;
        }

        draft.Part = draft.Part with
        {
            IsLine = connector,
            Placement = style.GetValueOrDefault("v-text-anchor") switch
            {
                "middle" => VerticalCellAlignment.Center,
                "bottom" => VerticalCellAlignment.Bottom,
                _ => VerticalCellAlignment.Top,
            },
        };

        XmlHelp.ForEachChild(xml, (reader, child) => ReadVmlDetail(reader, child, draft));
        Add(draft, placement);
    }

    private void ReadVmlDetail(XmlReader xml, string name, Draft draft)
    {
        switch (name)
        {
            case "textbox":
                ReadVmlTextBox(xml, draft);
                return;

            case "imagedata":
                if (IsCut(xml.GetAttribute("cropleft")) || IsCut(xml.GetAttribute("croptop")) ||
                    IsCut(xml.GetAttribute("cropright")) || IsCut(xml.GetAttribute("cropbottom")))
                {
                    draft.Losses |= DrawingLoss.Cropped;
                }

                if (xml.GetAttribute("gain") is not null || xml.GetAttribute("blacklevel") is not null ||
                    xml.GetAttribute("grayscale") is "t" or "true")
                {
                    draft.Losses |= DrawingLoss.Effects;
                }

                ShowImage(draft, XmlHelp.RelAttr(xml));
                break;

            case "fill" when xml.GetAttribute("type") is { } fill and not "solid":
                draft.Losses |= DrawingLoss.Fill;
                break;

            case "stroke":
                draft.Dash = xml.GetAttribute("dashstyle") switch
                {
                    null or "solid" => draft.Dash,
                    "dot" or "1 1" => BorderStyle.Dotted,
                    "dashDot" or "dashdot" or "longDashDot" or "longdashdot" => BorderStyle.DotDash,
                    "longDashDotDot" or "longdashdotdot" => BorderStyle.DotDotDash,
                    _ => BorderStyle.Dashed,
                };

                if (xml.GetAttribute("startarrow") is { } start and not "none" ||
                    xml.GetAttribute("endarrow") is { } end and not "none")
                {
                    draft.Losses |= DrawingLoss.Arrowheads;
                }

                break;

            case "shadow" when IsOn(xml.GetAttribute("on"), unstated: false):
                draft.Losses |= DrawingLoss.Effects;
                break;

            case "textpath" when IsOn(xml.GetAttribute("on"), unstated: false):
                draft.Losses |= DrawingLoss.Object;
                break;

            default:
                break;
        }

        Pass(xml);
    }

    private void ReadVmlTextBox(XmlReader xml, Draft draft)
    {
        Dictionary<string, string> style = VmlStyle(xml.GetAttribute("style"));
        string[] insets = (xml.GetAttribute("inset") ?? string.Empty).Split(',');
        ShapePart part = draft.Part;

        draft.Part = part with
        {
            InsetLeft = Side(0, part.InsetLeft),
            InsetTop = Side(1, part.InsetTop),
            InsetRight = Side(2, part.InsetRight),
            InsetBottom = Side(3, part.InsetBottom),
            Direction =
                style.GetValueOrDefault("mso-layout-flow-alt") == "bottom-to-top" ? TextDirection.BottomToTopLeftToRight :
                style.GetValueOrDefault("layout-flow") is "vertical" or "vertical-ideographic" ? TextDirection.TopToBottomRightToLeft :
                part.Direction,
        };

        XmlHelp.ForEachChild(xml, (reader, _) => ReadWords(reader, draft));

        Length Side(int index, Length unstated) =>
            index < insets.Length ? DrawingGeometry.VmlLength(insets[index].Trim()) ?? unstated : unstated;
    }

    /// <summary>A line names its two ends instead of a box.</summary>
    private static void ReadVmlEnds(XmlReader xml, Draft draft)
    {
        (double x1, double y1) = Pair(xml.GetAttribute("from"), 0, 0);
        (double x2, double y2) = Pair(xml.GetAttribute("to"), 10, 10);
        draft.Box = new Box(Math.Min(x1, x2), Math.Min(y1, y2), Math.Abs(x2 - x1), Math.Abs(y2 - y1));
        draft.FlipsVertically = (x2 - x1) * (y2 - y1) < 0;
    }

    private static bool IsType(string? type, int number) =>
        type is not null && type.EndsWith("_t" + number.ToString(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal);

    private static bool IsOn(string? value, bool unstated = true) =>
        value is null ? unstated : value is "t" or "true" or "1" or "on";

    private static DrawingLoss Turned(Dictionary<string, string> style)
    {
        DrawingLoss losses = DrawingLoss.None;
        if (style.GetValueOrDefault("rotation") is { } angle && LeadingNumber(angle) != 0)
            losses |= DrawingLoss.Rotated;
        if (style.GetValueOrDefault("flip") is { Length: > 0 })
            losses |= DrawingLoss.Flipped;

        return losses;
    }

    private static Box VmlBox(Dictionary<string, string> style) => new(
        LeadingNumber(style.GetValueOrDefault("left") ?? style.GetValueOrDefault("margin-left")),
        LeadingNumber(style.GetValueOrDefault("top") ?? style.GetValueOrDefault("margin-top")),
        LeadingNumber(style.GetValueOrDefault("width")),
        LeadingNumber(style.GetValueOrDefault("height")));

    private static Dictionary<string, string> VmlStyle(string? style)
    {
        Dictionary<string, string> declarations = new(StringComparer.OrdinalIgnoreCase);
        foreach (string declaration in (style ?? string.Empty).Split(';'))
        {
            int colon = declaration.IndexOf(':', StringComparison.Ordinal);
            if (colon > 0)
                declarations[declaration[..colon].Trim()] = declaration[(colon + 1)..].Trim();
        }

        return declarations;
    }

    private static (double First, double Second) Pair(string? value, double first, double second)
    {
        string[] parts = (value ?? string.Empty).Split(',');
        return (
            parts[0].Trim().Length > 0 ? LeadingNumber(parts[0]) : first,
            parts.Length > 1 && parts[1].Trim().Length > 0 ? LeadingNumber(parts[1]) : second);
    }

    /// <summary>
    /// The number a value opens with. Members of a group state theirs in the units of the group,
    /// so there is nothing behind it to convert by.
    /// </summary>
    private static double LeadingNumber(string? value)
    {
        ReadOnlySpan<char> text = value.AsSpan().Trim();
        int end = 0;
        while (end < text.Length && (char.IsAsciiDigit(text[end]) || text[end] is '.' or '-' or '+'))
            end++;

        return Number(text[..end].ToString());
    }
}
