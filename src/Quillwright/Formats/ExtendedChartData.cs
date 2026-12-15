using System.Globalization;
using System.Xml;
using System.Xml.Linq;
using Quillwright.Model;

namespace Quillwright.Formats;

/// <summary>
/// ChartEx stores data separately from its series. A dataId joins the two. A hierarchy
/// caches the leaves first, although they occupy the last column of the sheet range.
/// </summary>
internal static class ExtendedChartData
{
    internal const string Namespace = "http://schemas.microsoft.com/office/drawing/2014/chartex";
    private static readonly XNamespace Cx = Namespace;

    private sealed record Source(XElement Series, XElement Data, ChartKind Kind)
    {
        public XElement? Name => Series.Element(Cx + "tx")?.Element(Cx + "txData");
        public XElement? Categories => Data.Elements(Cx + "strDim").FirstOrDefault(d => (string?)d.Attribute("type") == "cat");
        public XElement? Values => Data.Elements(Cx + "numDim").FirstOrDefault(d => (string?)d.Attribute("type") is "val" or "size");
    }

    private static IEnumerable<Source> Sources(XElement root)
    {
        if (root.Element(Cx + "chartData") is not { } chartData)
            yield break;
        foreach (XElement series in root.Descendants(Cx + "series"))
        {
            string? id = (string?)series.Element(Cx + "dataId")?.Attribute("val");
            XElement? data = chartData.Elements(Cx + "data").FirstOrDefault(d => (string?)d.Attribute("id") == id);
            if (id is null || data is null)
                continue;
            ChartKind kind = (string?)series.Attribute("layoutId") switch
            {
                "waterfall" => ChartKind.Waterfall,
                "boxWhisker" => ChartKind.BoxWhisker,
                "treemap" => ChartKind.Treemap,
                "sunburst" => ChartKind.Sunburst,
                _ => ChartKind.Unknown,
            };
            yield return new Source(series, data, kind);
        }
    }

    internal static Chart Read(XElement root, string path)
    {
        int remaining = CellAddress.Rows;
        List<ChartSeries> series = [];
        foreach (Source source in Sources(root))
        {
            string?[] categories = Points(source.Categories, ref remaining);
            string?[] values = Points(source.Values, ref remaining);
            series.Add(new ChartSeries
            {
                Name = source.Name?.Element(Cx + "v")?.Value,
                Kind = source.Kind,
                Categories = [.. categories.Select(t => t ?? "")],
                Values = [.. values.Select(t => double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture,
                    out double value) && double.IsFinite(value) ? (double?)value : null)],
            });
        }
        return new Chart { Location = path, Kind = series.FirstOrDefault()?.Kind ?? ChartKind.Unknown, Series = series };
    }

    private static string?[] Points(XElement? dimension, ref int remaining)
    {
        if (dimension?.Element(Cx + "lvl") is not { } level)
            return [];
        if (!int.TryParse((string?)level.Attribute("ptCount"), NumberStyles.None, CultureInfo.InvariantCulture, out int count)
            || count > remaining)
            throw new XmlException("Invalid ChartEx cache size.");
        remaining -= count;
        var points = new string?[count];
        foreach (XElement point in level.Elements(Cx + "pt"))
        {
            if (int.TryParse((string?)point.Attribute("idx"), NumberStyles.None, CultureInfo.InvariantCulture, out int index)
                && index < count)
                points[index] = point.Value;
        }
        return points;
    }

    internal static void Rewrite(XElement root, IReadOnlyList<ChartSeries> series, ChartWorkbook? book)
    {
        Source[] sources = [.. Sources(root)];
        if (sources.Length != series.Count)
            throw new ArgumentException("Supply one entry per ChartEx series.", nameof(series));
        for (int i = 0; i < sources.Length; i++)
        {
            Source source = sources[i];
            ChartSeries data = series[i];
            if (source.Kind == ChartKind.Unknown || data.BubbleSizes.Count != 0)
                throw new NotSupportedException("This ChartEx layout cannot be updated.");
            if (data.Name is not null)
            {
                XElement title = source.Name ?? throw new NotSupportedException("The ChartEx series has no title source.");
                if (book is not null)
                {
                    ChartRange range = ChartRange.Parse(Formula(title).Value);
                    if (range.Count != 1)
                        throw new NotSupportedException("A ChartEx name must reference a single cell.");
                    book.Write(range, [data.Name], numeric: false);
                }
                else
                    title.Element(Cx + "f")?.Remove();
                title.SetElementValue(Cx + "v", data.Name);
            }
            if (data.Categories.Count != 0 || source.Categories is not null)
                Replace(source.Categories, data.Categories, book, numeric: false);
            if (data.Values.Any(v => v.HasValue && !double.IsFinite(v.Value)))
                throw new ArgumentException("Chart values must be finite.", nameof(series));
            Replace(source.Values, data.Values.Select(x => x?.ToString("R", CultureInfo.InvariantCulture)).ToArray(), book, numeric: true);
        }
    }

    private static XElement Formula(XElement parent) =>
        parent.Element(Cx + "f") ?? throw new NotSupportedException("The ChartEx dimension has no worksheet reference.");

    private static void Replace(XElement? dimension, IReadOnlyList<string?> values, ChartWorkbook? book, bool numeric)
    {
        // Subtotal indices and parent categories refer to row positions. Keep their shape.
        if (dimension?.Element(Cx + "lvl") is not { } level || (int?)level.Attribute("ptCount") != values.Count)
            throw new NotSupportedException("A ChartEx update must retain its point count and category hierarchy.");
        if (book is not null)
        {
            string formula = Formula(dimension).Value;
            int levels = dimension.Elements(Cx + "lvl").Count();
            if (levels > 1)
            {
                int bang = formula.LastIndexOf('!');
                string[] bounds = formula[(bang + 1)..].Split(':');
                if (bang < 1 || bounds.Length != 2 || numeric)
                    throw new NotSupportedException("Expected a sheet range for the ChartEx category hierarchy.");
                CellAddress first = CellAddress.Parse(bounds[0]);
                CellAddress last = CellAddress.Parse(bounds[1]);
                if (last.Column - first.Column + 1 != levels)
                    throw new NotSupportedException("Each ChartEx category level needs its own worksheet column.");
                formula = formula[..(bang + 1)] + (first with { Column = last.Column }) + ":" + last;
            }
            ChartRange range = ChartRange.Parse(formula);
            if (range.Count != values.Count)
                throw new NotSupportedException("The ChartEx cache and source range must have matching sizes.");
            book.Write(range, values, numeric);
        }
        else
            dimension.Element(Cx + "f")?.Remove();

        level.Elements(Cx + "pt").Remove();
        for (int i = values.Count - 1; i >= 0; i--)
        {
            if (values[i] is { } value)
                level.AddFirst(new XElement(Cx + "pt", new XAttribute("idx", i), value));
        }
    }
}
