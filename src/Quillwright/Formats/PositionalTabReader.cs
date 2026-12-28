using System.Xml;
using Quillwright.Styles;

namespace Quillwright.Formats;

/// <summary>Where a positional tab lands and how the text after it lines up there.</summary>
/// <param name="Alignment">Left, centre or right: both the place and the way the text meets it.</param>
/// <param name="FromIndents">Whether the place is measured between the indents rather than the margins.</param>
/// <param name="Leader">The filler drawn across the jump.</param>
internal readonly record struct PositionalTabStop(TabAlignment Alignment, bool FromIndents, TabLeader Leader);

/// <summary>
/// Reads the attributes of a <c>w:ptab</c> element out of the markup it was kept as.
/// </summary>
/// <remarks>
/// The element is written back as the bytes it arrived as, so nothing here has to be complete. Only
/// a renderer asks, and it asks once per tab.
/// </remarks>
internal static class PositionalTabReader
{
    /// <summary>Reads the tab, or answers a jump to the leading margin when the markup is unreadable.</summary>
    /// <param name="xml">The preserved element.</param>
    public static PositionalTabStop Parse(string xml)
    {
        try
        {
            // The element was cut out of a document whose root declared the prefix.
            using var reader = XmlReader.Create(
                new StringReader($"<q:root xmlns:q=\"{DocxSchema.NsWord}\" xmlns:w=\"{DocxSchema.NsWord}\">{xml}</q:root>"),
                Xml.XmlDefaults.ReaderSettings);

            while (reader.Read())
            {
                if (reader.NodeType != XmlNodeType.Element || reader.LocalName != "ptab")
                    continue;

                TabAlignment alignment = XmlHelp.Attr(reader, "alignment") switch
                {
                    "center" => TabAlignment.Center,
                    "right" => TabAlignment.Right,
                    _ => TabAlignment.Left,
                };

                return new PositionalTabStop(
                    alignment,
                    XmlHelp.Attr(reader, "relativeTo") == "indent",
                    OoxmlEnums.ParseTabLeader(XmlHelp.Attr(reader, "leader")));
            }
        }
        catch (XmlException)
        {
            // Markup this cannot read is still written back; a jump to the margin draws nothing wrong.
        }

        return new PositionalTabStop(TabAlignment.Left, FromIndents: false, TabLeader.None);
    }
}
