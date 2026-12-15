using System.IO.Compression;
using System.Xml;
using System.Xml.Linq;
using Quillwright.IO;

namespace Quillwright.Formats;

/// <summary>
/// A private copy of the workbook for one chart update. Resolve relationships throughout:
/// the first worksheet in the workbook need not be sheet1.xml, or the one the chart uses.
/// </summary>
internal sealed class ChartWorkbook : IDisposable
{
    private readonly MemoryStream _copy;
    private readonly ZipArchive _zip;
    private readonly Dictionary<string, ZipArchiveEntry> _parts = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, XDocument> _xml = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, ChartWorksheet> _sheets = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _changed = new(StringComparer.OrdinalIgnoreCase);

    private ChartWorkbook(string path, MemoryStream copy, ZipArchive zip)
    {
        Path = path;
        _copy = copy;
        _zip = zip;
    }

    public string Path { get; }

    internal static ChartWorkbook? Open(PreservedPackage package, string chart, XElement root)
    {
        XNamespace ns = root.Name.Namespace;
        XElement? source = (root.Element(ns + "chartData") ?? root).Element(ns + "externalData");
        if (source is null)
            return null;
        string id = RelationshipId(source);
        OpcRelationship link = package.Relationships.GetValueOrDefault(chart)?.FirstOrDefault(r => r.Id == id) ?? default;
        if (link.IsExternal || link.Id is null || !link.Is(DocxSchema.RelPackage))
            throw new NotSupportedException("The chart does not target an embedded package.");
        string path = OpcPath.Resolve(chart, link.Target);
        if (!path.EndsWith(".xlsx", StringComparison.OrdinalIgnoreCase) || !package.Parts.TryGetValue(path, out byte[]? bytes))
            throw new NotSupportedException("Only embedded XLSX chart workbooks can be synchronized.");

        foreach ((string part, List<OpcRelationship> links) in package.Relationships)
        {
            if (!part.Equals(chart, StringComparison.OrdinalIgnoreCase) &&
                links.Any(r => !r.IsExternal && r.Is(DocxSchema.RelPackage) &&
                    OpcPath.Resolve(part, r.Target).Equals(path, StringComparison.OrdinalIgnoreCase)))
                throw new NotSupportedException("The chart workbook is shared by other parts.");
        }

        if (bytes.Length > 64 * 1024 * 1024)
            throw new InvalidDataException("The embedded chart workbook exceeds the update budget.");
        var copy = new MemoryStream();
        copy.Write(bytes);
        copy.Position = 0;
        var book = new ChartWorkbook(path, copy, new ZipArchive(copy, ZipArchiveMode.Update, leaveOpen: true));
        try
        {
            long remaining = 128 * 1024 * 1024;
            foreach (ZipArchiveEntry entry in book._zip.Entries)
            {
                if (book._parts.Count >= 4096 || entry.Length > 32 * 1024 * 1024 || (remaining -= entry.Length) < 0)
                    throw new InvalidDataException("The embedded chart workbook exceeds the update budget.");
                string name = OpcPath.Unescape(OpcPath.ToPartPath(entry.FullName));
                if (!book._parts.TryAdd(name, entry))
                    throw new InvalidDataException($"Ambiguous workbook part '{name}'.");
            }
            return book;
        }
        catch
        {
            book.Dispose();
            throw;
        }
    }

    internal static string RelationshipId(XElement element) =>
        element.Attributes().FirstOrDefault(a => a.Name.LocalName == "id" && a.Name.Namespace != XNamespace.None)?.Value
            ?? throw new InvalidDataException("Missing relationship id in chart or embedded workbook.");

    internal string Related(string source, string type, string? id = null)
    {
        XElement links = Read(OpcPath.GetRelsPath(source));
        XElement? link = links.Elements().FirstOrDefault(e =>
            (id is null || (string?)e.Attribute("Id") == id) &&
            ((string?)e.Attribute("Type"))?.EndsWith("/" + type, StringComparison.Ordinal) == true);
        if (link?.Attribute("Target") is not { } target ||
            string.Equals((string?)link.Attribute("TargetMode"), "External", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException($"Missing internal {type} relationship in '{source}'.");
        return OpcPath.Resolve(source, target.Value);
    }

    internal XElement Read(string path, bool edit = false)
    {
        if (edit)
            _changed.Add(path);
        if (!_xml.TryGetValue(path, out XDocument? document))
        {
            if (!_parts.TryGetValue(path, out ZipArchiveEntry? part))
                throw new InvalidDataException($"Workbook part '{path}' is missing.");
            using Stream stream = part.Open();
            using var reader = XmlReader.Create(stream, Xml.XmlDefaults.ReaderSettings);
            document = XDocument.Load(reader, LoadOptions.PreserveWhitespace);
            _xml.Add(path, document);
        }
        return document.Root ?? throw new InvalidDataException($"Workbook part '{path}' is empty.");
    }

    public void Write(ChartRange range, IReadOnlyList<string?> values, bool numeric)
    {
        if (!_sheets.TryGetValue(range.Sheet, out ChartWorksheet? sheet))
        {
            string workbook = Related("/", "officeDocument");
            XElement root = Read(workbook);
            XElement? target = root.Descendants(root.Name.Namespace + "sheet").FirstOrDefault(s =>
                string.Equals((string?)s.Attribute("name"), range.Sheet, StringComparison.OrdinalIgnoreCase));
            if (target is null)
                throw new InvalidDataException($"The workbook has no worksheet '{range.Sheet}'.");
            string part = Related(workbook, "worksheet", RelationshipId(target));
            sheet = new ChartWorksheet(this, part);
            _sheets.Add(range.Sheet, sheet);
        }
        sheet.Write(range, values, numeric);
    }

    public byte[] Finish()
    {
        foreach (ChartWorksheet sheet in _sheets.Values)
            sheet.Finish();
        foreach (string path in _changed)
        {
            using Stream stream = _parts[path].Open();
            stream.SetLength(0);
            _xml[path].Save(stream, SaveOptions.DisableFormatting);
        }
        _zip.Dispose();
        return _copy.ToArray();
    }

    public void Dispose()
    {
        _zip.Dispose();
        _copy.Dispose();
    }
}
