using System.Globalization;
using System.Xml;
using Quillwright.Model;

namespace Quillwright.Formats;

/// <summary>
/// Reads a chart part (<c>word/charts/chart1.xml</c>, ISO/IEC 29500-1 §21.2) into what it
/// draws: a kind, a title, and the series with the numbers the file cached for them.
/// </summary>
/// <remarks>
/// Elements are matched by local name alone. A chart part is a vocabulary of its own with
/// nothing to confuse it with, and both spellings of the namespace — the Transitional one and
/// the Strict one a package from an ISO-conformant producer uses — appear in the wild.
/// </remarks>
internal static class ChartPartReader
{
    /// <summary>Reads the whole part.</summary>
    /// <param name="xml">A reader over the part.</param>
    /// <param name="partPath">Absolute name of the part, for the caller to find it again.</param>
    public static Chart Read(XmlReader xml, string partPath)
    {
        if (xml.MoveToContent() == XmlNodeType.Element && xml.NamespaceURI == ExtendedChartData.Namespace)
            return ExtendedChartData.Read(System.Xml.Linq.XElement.Load(xml), partPath);

        var kind = ChartKind.Unknown;
        string? title = null;
        var series = new List<ChartSeries>();
        int remaining = CellAddress.Rows;
        var grouping = ChartGrouping.Clustered;
        var losses = ChartLoss.None;

        while (xml.Read())
        {
            if (xml.NodeType != XmlNodeType.Element)
                continue;

            losses |= LossOf(xml);

            // The chart's own title comes before the plot; any later one belongs to an axis.
            if (xml.LocalName == "title" && kind == ChartKind.Unknown)
                title ??= ReadTitle(xml);
            else if (xml.LocalName == "title")
                losses |= ReadTitle(xml) is null ? ChartLoss.None : ChartLoss.Details;
            else if (xml.LocalName == "ser")
                series.Add(ReadSeries(xml, ref remaining, ref losses));
            else if (kind == ChartKind.Bar && xml.LocalName == "grouping")
                grouping = xml.GetAttribute("val") switch
                {
                    "stacked" => ChartGrouping.Stacked,
                    "percentStacked" => ChartGrouping.PercentStacked,
                    _ => ChartGrouping.Clustered,
                };
            else if (ParseKind(xml.LocalName) is { } found)
            {
                if (kind == ChartKind.Unknown)
                    kind = found;
                else if (kind != found)
                    losses |= ChartLoss.Style;
            }
        }

        return new Chart
        {
            Location = partPath,
            Kind = kind,
            Title = title,
            Series = series,
            Grouping = grouping,
            Losses = losses,
        };
    }

    /// <summary>What an element adds to a chart that the model has no place for.</summary>
    private static ChartLoss LossOf(XmlReader xml) => xml.LocalName switch
    {
        "showVal" or "showCatName" or "showSerName" or "showPercent" or "showBubbleSize"
            when xml.GetAttribute("val") is not ("0" or "false") => ChartLoss.Details,
        "trendline" or "errBars" or "dTable" => ChartLoss.Details,
        "barDir" when xml.GetAttribute("val") == "bar" => ChartLoss.Style,
        "bar3DChart" or "line3DChart" or "pie3DChart" or "area3DChart" or "ofPieChart" => ChartLoss.Style,
        _ => ChartLoss.None,
    };

    /// <summary>The words of a title, wherever in its rich text they sit.</summary>
    private static string? ReadTitle(XmlReader xml)
    {
        var text = new System.Text.StringBuilder();
        using XmlReader subtree = xml.ReadSubtree();
        bool advance = true;
        while (!advance || subtree.Read())
        {
            advance = true;
            if (subtree.NodeType == XmlNodeType.Element && subtree.LocalName is "t" or "v")
            {
                // Reading the content leaves the reader on the node after the element, which
                // the loop must see rather than step over.
                text.Append(subtree.ReadElementContentAsString());
                advance = false;
            }
        }

        return text.Length == 0 ? null : text.ToString();
    }

    /// <summary>
    /// One series: its name, its categories and its values, each of which is a cache of
    /// points under a reference to where they came from.
    /// </summary>
    private static ChartSeries ReadSeries(XmlReader xml, ref int remaining, ref ChartLoss losses)
    {
        string? name = null;
        var categories = new List<string>();
        var values = new List<double?>();
        var bubbles = new List<double?>();
        int position = 0;
        int count = 0;
        string section = string.Empty;
        int depth = -1;

        using XmlReader subtree = xml.ReadSubtree();
        bool advance = true;
        while (!advance || subtree.Read())
        {
            advance = true;
            if (subtree.NodeType == XmlNodeType.EndElement && depth >= 0 && subtree.Depth <= depth)
            {
                if (section is "val" or "yVal" or "bubbleSize")
                    Pad(section == "bubbleSize" ? bubbles : values, count, ref remaining);
                section = string.Empty;
                depth = -1;
                continue;
            }

            if (subtree.NodeType != XmlNodeType.Element)
                continue;

            // How a series looks is stated on the series itself or on single points of it.
            losses |= subtree.LocalName == "spPr" ? ChartLoss.Style : LossOf(subtree);

            if (depth < 0 && subtree.LocalName is "tx" or "cat" or "val" or "xVal" or "yVal" or "bubbleSize")
            {
                section = subtree.LocalName;
                depth = subtree.Depth;
                position = count = 0;
            }
            else if (subtree.LocalName == "ptCount")
                int.TryParse(subtree.GetAttribute("val"), NumberStyles.None, CultureInfo.InvariantCulture, out count);
            else if (subtree.LocalName == "pt" &&
                int.TryParse(subtree.GetAttribute("idx"), NumberStyles.None, CultureInfo.InvariantCulture, out int index))
            {
                position = index;
            }
            else if (subtree.LocalName is "v" or "t")
            {
                // Reading the content leaves the reader on the node after the element — often
                // the end of the section itself, which the loop must see rather than step over.
                string text = subtree.ReadElementContentAsString();
                if (section == "tx")
                    name ??= text;
                else if (section is "cat" or "xVal")
                    categories.Add(text);
                else if (section is "val" or "yVal" or "bubbleSize")
                {
                    List<double?> points = section == "bubbleSize" ? bubbles : values;
                    if (position >= CellAddress.Rows)
                        throw new XmlException("The chart point index extends beyond a worksheet.");
                    Pad(points, position + 1, ref remaining);
                    points[position++] = double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double value)
                        && double.IsFinite(value) ? value : null;
                }
                advance = false;
            }
        }

        return new ChartSeries { Name = name, Categories = categories, Values = values, BubbleSizes = bubbles };
    }

    private static void Pad(List<double?> points, int size, ref int remaining)
    {
        // A missing c:pt is a gap. Bound the total expansion of sparse caches per part.
        if (size - points.Count > remaining)
            throw new XmlException("The chart point cache exceeds the supported size.");
        remaining -= Math.Max(0, size - points.Count);
        while (points.Count < size)
            points.Add(null);
    }

    /// <summary>The kind a plot-area element names, or nothing when it names something else.</summary>
    private static ChartKind? ParseKind(string element) => element switch
    {
        "barChart" or "bar3DChart" => ChartKind.Bar,
        "lineChart" or "line3DChart" => ChartKind.Line,
        "pieChart" or "pie3DChart" or "ofPieChart" => ChartKind.Pie,
        "doughnutChart" => ChartKind.Doughnut,
        "areaChart" or "area3DChart" => ChartKind.Area,
        "scatterChart" => ChartKind.Scatter,
        "bubbleChart" => ChartKind.Bubble,
        "radarChart" => ChartKind.Radar,
        "surfaceChart" or "surface3DChart" => ChartKind.Surface,
        "stockChart" => ChartKind.Stock,
        _ => null,
    };
}
