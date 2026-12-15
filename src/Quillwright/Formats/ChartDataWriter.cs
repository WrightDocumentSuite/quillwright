using System.Globalization;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using Quillwright.IO;
using Quillwright.Model;

namespace Quillwright.Formats;

/// <summary>
/// Rewrites the data of a chart part (ISO/IEC 29500-1 §21.2): each series' name, categories,
/// values and bubble sizes, in place, leaving everything about how the chart looks alone.
/// </summary>
/// <remarks>
/// A workbook-backed edit keeps formulas and updates their caches. Chart-only edits use
/// literals, as do standalone charts without a worksheet.
/// </remarks>
internal static class ChartDataWriter
{
    /// <summary>Chart groups whose series plot against two value axes rather than categories.</summary>
    private static readonly string[] TwoValueAxes = ["scatterChart", "bubbleChart"];

    /// <summary>Rewrites the part.</summary>
    /// <param name="content">The chart part as loaded.</param>
    /// <param name="series">One entry per series the chart draws, in document order.</param>
    public static byte[] Rewrite(byte[] content, IReadOnlyList<ChartSeries> series) =>
        Rewrite(content, series, null, "", ChartDataMode.ChartOnly).Chart;

    internal static (byte[] Chart, string? Path, byte[]? Workbook) Rewrite(
        byte[] content, IReadOnlyList<ChartSeries> series, PreservedPackage? package, string path, ChartDataMode mode)
    {
        XDocument document;
        using (var reader = XmlReader.Create(new MemoryStream(content), Xml.XmlDefaults.ReaderSettings))
        {
            document = XDocument.Load(reader, LoadOptions.PreserveWhitespace);
        }

        XNamespace ns = document.Root?.Name.Namespace ?? XNamespace.None;
        List<XElement> existing = [.. document.Descendants(ns + "ser")];
        bool extended = ns.NamespaceName == ExtendedChartData.Namespace;
        if (!extended && existing.Count != series.Count)
        {
            throw new ArgumentException(
                $"The chart draws {existing.Count} series and {series.Count} were given; adding or removing " +
                "a series changes the chart's structure, which stays the author's job.",
                nameof(series));
        }

        using ChartWorkbook? workbook = mode == ChartDataMode.ChartOnly ? null :
            ChartWorkbook.Open(package!, path, document.Root!);
        if (workbook is null && mode == ChartDataMode.SynchronizeWorkbook)
            throw new NotSupportedException("The chart does not contain a workbook reference.");
        if (extended)
            ExtendedChartData.Rewrite(document.Root!, series, workbook);
        for (int i = 0; !extended && i < existing.Count; i++)
        {
            if (workbook is null)
                RewriteSeries(existing[i], series[i], ns);
            else
                SynchronizeSeries(workbook, existing[i], series[i], ns);
        }

        var buffer = new MemoryStream();
        var settings = new XmlWriterSettings { Encoding = new UTF8Encoding(false), CloseOutput = false };
        using (var writer = XmlWriter.Create(buffer, settings))
        {
            document.Save(writer);
        }

        return (buffer.ToArray(), workbook?.Path, workbook?.Finish());
    }

    private static void SynchronizeSeries(ChartWorkbook book, XElement ser, ChartSeries data, XNamespace ns)
    {
        XElement? categories = ser.Element(ns + "cat") ?? ser.Element(ns + "xVal");
        XElement? values = ser.Element(ns + "val") ?? ser.Element(ns + "yVal");
        XElement? sizes = ser.Element(ns + "bubbleSize");
        if (data.Name is not null)
        {
            XElement? title = ser.Element(ns + "tx");
            if (title?.Element(ns + "strRef") is not null)
                WriteReference(book, title, ns, [data.Name], numeric: false);
            else if (title?.Element(ns + "v") is { } literal)
                literal.Value = data.Name;
            else
                throw new NotSupportedException("A linked chart series needs a source cell or literal for its name.");
        }

        if (categories is not null || data.Categories.Count != 0)
        {
            bool numeric = categories?.Element(ns + "numRef") is not null;
            WriteReference(book, categories, ns, data.Categories, numeric);
        }
        WriteReference(book, values, ns, Numbers(data.Values), numeric: true);
        if (sizes is not null || data.BubbleSizes.Count != 0)
            WriteReference(book, sizes, ns, Numbers(data.BubbleSizes), numeric: true);
    }

    private static string?[] Numbers(IReadOnlyList<double?> values) =>
        [.. values.Select(value => value?.ToString("R", CultureInfo.InvariantCulture))];

    private static void WriteReference(ChartWorkbook book, XElement? source, XNamespace ns,
        IReadOnlyList<string?> values, bool numeric)
    {
        XElement? reference = source?.Element(ns + (numeric ? "numRef" : "strRef"));
        if (reference?.Element(ns + "f") is not { } formula)
            throw new NotSupportedException("A chart series is missing a supported worksheet reference.");
        ChartRange range = ChartRange.Parse(formula.Value);
        if (source!.Name.LocalName == "tx" && range.Count != 1)
            throw new NotSupportedException("A chart series name must occupy a single cell.");
        if (numeric && values.Any(text => text is not null &&
            (!double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double value) || !double.IsFinite(value))))
            throw new ArgumentException("A numeric chart axis must contain finite values.");
        book.Write(range, values, numeric);
        formula.Value = range.Resize(values.Count);

        XName cacheName = ns + (numeric ? "numCache" : "strCache");
        XElement? cache = reference.Element(cacheName);
        if (cache is null)
        {
            cache = new XElement(cacheName);
            formula.AddAfterSelf(cache);
        }
        cache.Elements(ns + "ptCount").Remove();
        cache.Elements(ns + "pt").Remove();
        XElement? extensions = cache.Element(ns + "extLst");
        extensions?.Remove();
        cache.Add(new XElement(ns + "ptCount", new XAttribute("val", values.Count)));
        for (int i = 0; i < values.Count; i++)
        {
            if (values[i] is { } value)
                cache.Add(new XElement(ns + "pt", new XAttribute("idx", i), new XElement(ns + "v", value)));
        }
        cache.Add(extensions);
    }

    private static void RewriteSeries(XElement ser, ChartSeries data, XNamespace ns)
    {
        bool twoAxes = TwoValueAxes.Contains(ser.Parent?.Name.LocalName);

        if (data.Name is not null)
        {
            XElement tx = Ensure(ser, ns + "tx", after: [ns + "order", ns + "idx"]);
            tx.RemoveNodes();
            tx.Add(new XElement(ns + "v", data.Name));
        }

        XName catName = twoAxes ? ns + "xVal" : ns + "cat";
        XName valName = twoAxes ? ns + "yVal" : ns + "val";

        XElement? categories = ser.Element(ns + "cat") ?? ser.Element(ns + "xVal");
        if (data.Categories.Count == 0)
        {
            // No categories means the default ones — 1, 2, 3 — which is what an absent element says.
            categories?.Remove();
        }
        else
        {
            categories ??= EnsureBefore(ser, catName, before: [ns + "val", ns + "yVal"]);
            categories.RemoveNodes();
            categories.Add(CategoryLiteral(ns, data.Categories));
        }

        XElement values = ser.Element(ns + "val") ?? ser.Element(ns + "yVal")
            ?? Ensure(ser, valName, after: [ns + "cat", ns + "xVal", ns + "tx", ns + "order", ns + "idx"]);
        values.RemoveNodes();
        values.Add(NumberLiteral(ns, data.Values));

        if (data.BubbleSizes.Count > 0)
        {
            XElement sizes = Ensure(ser, ns + "bubbleSize", after: [ns + "yVal", ns + "val"]);
            sizes.RemoveNodes();
            sizes.Add(NumberLiteral(ns, data.BubbleSizes));
        }
    }

    /// <summary>
    /// Categories go back as strings unless every one of them is a number, which keeps a value
    /// x-axis — a scatter's, a date axis fed serial numbers — a value axis.
    /// </summary>
    private static XElement CategoryLiteral(XNamespace ns, IReadOnlyList<string> categories)
    {
        var numbers = new double?[categories.Count];
        bool numeric = true;
        for (int i = 0; i < categories.Count && numeric; i++)
        {
            if (double.TryParse(categories[i], NumberStyles.Float, CultureInfo.InvariantCulture, out double number))
                numbers[i] = number;
            else
                numeric = false;
        }

        if (numeric)
            return NumberLiteral(ns, numbers);

        var literal = new XElement(
            ns + "strLit",
            new XElement(ns + "ptCount", new XAttribute("val", categories.Count)));
        for (int i = 0; i < categories.Count; i++)
            literal.Add(new XElement(ns + "pt", new XAttribute("idx", i), new XElement(ns + "v", categories[i])));

        return literal;
    }

    private static XElement NumberLiteral(XNamespace ns, IReadOnlyList<double?> values)
    {
        var literal = new XElement(
            ns + "numLit",
            new XElement(ns + "formatCode", "General"),
            new XElement(ns + "ptCount", new XAttribute("val", values.Count)));
        for (int i = 0; i < values.Count; i++)
        {
            // A gap in the data is a point that is not there, which is how a cache says it too.
            if (values[i] is { } value)
            {
                literal.Add(new XElement(
                    ns + "pt",
                    new XAttribute("idx", i),
                    new XElement(ns + "v", value.ToString("R", CultureInfo.InvariantCulture))));
            }
        }

        return literal;
    }

    /// <summary>The child, created behind the last of the named anchors present if it was missing.</summary>
    private static XElement Ensure(XElement parent, XName name, XName[] after)
    {
        if (parent.Element(name) is { } present)
            return present;

        var created = new XElement(name);
        foreach (XName anchor in after)
        {
            if (parent.Element(anchor) is { } sibling)
            {
                sibling.AddAfterSelf(created);
                return created;
            }
        }

        parent.AddFirst(created);
        return created;
    }

    /// <summary>The child, created ahead of the first of the named followers present if it was missing.</summary>
    private static XElement EnsureBefore(XElement parent, XName name, XName[] before)
    {
        if (parent.Element(name) is { } present)
            return present;

        var created = new XElement(name);
        foreach (XName follower in before)
        {
            if (parent.Element(follower) is { } sibling)
            {
                sibling.AddBeforeSelf(created);
                return created;
            }
        }

        parent.Add(created);
        return created;
    }
}
