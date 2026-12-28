using System.Globalization;
using System.Xml;
using Quillwright.Model;
using Quillwright.Primitives;

namespace Quillwright.Formats;

/// <summary>
/// Reads the colour a DrawingML element holds, together with the adjustments made to it
/// (ECMA-376 part 1 §20.1.2.3).
/// </summary>
internal static class DrawingColorReader
{
    /// <summary>
    /// Reads the first colour inside the element the reader stands on and consumes the element.
    /// </summary>
    /// <param name="xml">The reader, on a fill, a style reference or a gradient stop.</param>
    /// <returns>
    /// The colour, or <see langword="null"/> when there is none or it is stated in a way that
    /// cannot be turned into a value here.
    /// </returns>
    public static WordColor? Read(XmlReader xml)
    {
        WordColor? found = null;
        bool met = false;

        XmlHelp.ForEachChild(xml, (reader, name) =>
        {
            if (met || !name.EndsWith("Clr", StringComparison.Ordinal))
            {
                reader.Skip();
                return;
            }

            met = true;
            string? value = reader.GetAttribute("val");
            string? last = reader.GetAttribute("lastClr");
            Adjustment adjustment = ReadAdjustment(reader);

            found = name switch
            {
                "srgbClr" => Literal(value, adjustment),
                "sysClr" => Literal(last, adjustment),
                "prstClr" => Named(value) is { } rgb ? Adjust(rgb, adjustment) : null,
                "schemeClr" when Slot(value) is var slot && slot != ThemeColorSlot.None =>
                    WordColor.FromTheme(slot, adjustment.Tint, adjustment.Shade),
                _ => null,
            };
        });

        return found;
    }

    /// <summary>
    /// The colour a VML attribute names: a hexadecimal value, a name, or either followed by the
    /// theme index it was computed from, as in <c>white [3212]</c>.
    /// </summary>
    /// <param name="value">The attribute.</param>
    public static WordColor? ReadVml(string? value)
    {
        ReadOnlySpan<char> text = value.AsSpan().Trim();
        int note = text.IndexOf(' ');
        if (note >= 0)
            text = text[..note];

        if (text.IsEmpty)
            return null;

        if (text[0] != '#')
            return Named(text.ToString()) is { } named ? WordColor.FromRgb(named) : null;

        // The short form doubles every digit, the way a style sheet reads it.
        if (text.Length == 4)
            return Literal(string.Concat(text[1], text[1], text[2]) + string.Concat(text[2], text[3], text[3]), default);

        return Literal(text[1..].ToString(), default);
    }

    /// <summary>
    /// Reads the children of a colour, which darken it, lighten it or make it see-through.
    /// </summary>
    /// <remarks>
    /// Word's own palette is written as a share of the lightness that is kept, with the rest given
    /// back as white or not at all, and that is precisely what a theme tint and a theme shade are.
    /// </remarks>
    private static Adjustment ReadAdjustment(XmlReader xml)
    {
        double kept = 1;
        double added = 0;
        double shade = 1;
        double tint = 1;

        XmlHelp.ForEachChild(xml, (reader, name) =>
        {
            double share = double.TryParse(
                reader.GetAttribute("val"), NumberStyles.Float, CultureInfo.InvariantCulture, out double raw)
                ? Math.Clamp(raw / 100000, 0, 1)
                : 1;

            switch (name)
            {
                case "lumMod":
                    kept = share;
                    break;
                case "lumOff":
                    added = share;
                    break;
                case "shade":
                    shade = share;
                    break;
                case "tint":
                    tint = share;
                    break;
                default:
                    break;
            }

            reader.Skip();
        });

        if (added > 0)
            tint *= kept;
        else
            shade *= kept;

        return new Adjustment(Raw(tint), Raw(shade));

        // Nought means that the attribute is absent, so the darkest shade there is stays at one.
        static byte Raw(double share) => share >= 1 ? (byte)0 : (byte)Math.Max(1, Math.Round(share * 255));
    }

    private static WordColor? Literal(string? value, Adjustment adjustment) =>
        value is { Length: 6 } &&
        uint.TryParse(value, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint rgb)
            ? Adjust(rgb, adjustment)
            : null;

    private static WordColor Adjust(uint rgb, Adjustment adjustment)
    {
        if (adjustment.Shade != 0)
            rgb = ThemeShading.Shade(rgb, adjustment.Shade);
        if (adjustment.Tint != 0)
            rgb = ThemeShading.Tint(rgb, adjustment.Tint);

        return WordColor.FromRgb(rgb);
    }

    private static ThemeColorSlot Slot(string? name) => name switch
    {
        "dk1" => ThemeColorSlot.Dark1,
        "lt1" => ThemeColorSlot.Light1,
        "dk2" => ThemeColorSlot.Dark2,
        "lt2" => ThemeColorSlot.Light2,
        "tx1" => ThemeColorSlot.Text1,
        "bg1" => ThemeColorSlot.Background1,
        "tx2" => ThemeColorSlot.Text2,
        "bg2" => ThemeColorSlot.Background2,
        "accent1" => ThemeColorSlot.Accent1,
        "accent2" => ThemeColorSlot.Accent2,
        "accent3" => ThemeColorSlot.Accent3,
        "accent4" => ThemeColorSlot.Accent4,
        "accent5" => ThemeColorSlot.Accent5,
        "accent6" => ThemeColorSlot.Accent6,
        "hlink" => ThemeColorSlot.Hyperlink,
        "folHlink" => ThemeColorSlot.FollowedHyperlink,
        _ => ThemeColorSlot.None,
    };

    /// <summary>The handful of names both drawing languages share.</summary>
    private static uint? Named(string? name) => name?.ToLowerInvariant() switch
    {
        "black" or "windowtext" => 0x000000,
        "white" or "window" => 0xFFFFFF,
        "red" => 0xFF0000,
        "lime" => 0x00FF00,
        "blue" => 0x0000FF,
        "yellow" => 0xFFFF00,
        "aqua" or "cyan" => 0x00FFFF,
        "fuchsia" or "magenta" => 0xFF00FF,
        "gray" or "grey" => 0x808080,
        "silver" => 0xC0C0C0,
        "green" => 0x008000,
        "maroon" => 0x800000,
        "navy" => 0x000080,
        "olive" => 0x808000,
        "purple" => 0x800080,
        "teal" => 0x008080,
        _ => null,
    };

    private readonly record struct Adjustment(byte Tint, byte Shade);
}
