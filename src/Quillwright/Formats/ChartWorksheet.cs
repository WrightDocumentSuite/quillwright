using System.Xml.Linq;

namespace Quillwright.Formats;

/// <summary>Stages overlapping series before touching any cells, notably a shared category axis.</summary>
internal sealed class ChartWorksheet
{
    private readonly record struct Change(string? Text, bool Numeric, bool Growing);

    private readonly ChartWorkbook _book;
    private readonly string _path;
    private readonly XElement _sheet;
    private readonly XNamespace _ns;
    private readonly XElement _data;
    private readonly Dictionary<int, XElement> _rows = [];
    private readonly Dictionary<CellAddress, XElement> _cells = [];
    private readonly Dictionary<CellAddress, Change> _changes = [];
    private readonly Dictionary<ChartRange, int> _ranges = [];

    public ChartWorksheet(ChartWorkbook book, string path)
    {
        _book = book;
        _path = path;
        _sheet = book.Read(path, edit: true);
        _ns = _sheet.Name.Namespace;
        _data = _sheet.Element(_ns + "sheetData") ?? throw new InvalidDataException("Missing sheetData.");
        foreach (XElement row in _data.Elements(_ns + "row"))
        {
            _rows.Add((int?)row.Attribute("r") ?? throw new NotSupportedException("Unnumbered worksheet row."), row);
            foreach (XElement cell in row.Elements(_ns + "c"))
                _cells.Add(CellAddress.Parse((string?)cell.Attribute("r")), cell);
        }
    }

    public void Write(ChartRange range, IReadOnlyList<string?> values, bool numeric)
    {
        if (values.Count == 0)
            throw new NotSupportedException("A linked series must have at least one point.");
        if (_ranges.TryGetValue(range, out int previous) && previous != values.Count)
            throw new ArgumentException("Series sharing a worksheet range must have the same size.");
        _ranges[range] = values.Count;
        for (int i = 0; i < Math.Max(values.Count, range.Count); i++)
        {
            CellAddress address = range.At(i);
            string? text = i < values.Count ? values[i] : null;
            var change = new Change(text, numeric, i >= range.Count);
            if (_changes.TryGetValue(address, out Change existing) && existing != change)
                throw new ArgumentException($"Chart series disagree about '{range.Sheet}'!{address}.");
            _changes[address] = change;
        }
    }

    public void Finish()
    {
        foreach (XElement table in _sheet.Descendants(_ns + "tablePart"))
            UpdateTable(_book.Related(_path, "table", ChartWorkbook.RelationshipId(table)));

        HashSet<int> extended = [];
        bool newRows = false;
        foreach ((CellAddress address, Change change) in _changes)
        {
            if (!_cells.TryGetValue(address, out XElement? cell))
            {
                if (change.Text is null)
                    continue;
                if (!_rows.TryGetValue(address.Row, out XElement? row))
                {
                    row = new XElement(_ns + "row", new XAttribute("r", address.Row));
                    _rows.Add(address.Row, row);
                    newRows = true;
                }
                cell = new XElement(_ns + "c", new XAttribute("r", address.ToString()));
                if (_cells.GetValueOrDefault(address with { Row = address.Row - 1 })?.Attribute("s") is { } style)
                    cell.SetAttributeValue("s", style.Value);
                row.Add(cell);
                extended.Add(address.Row);
                _cells.Add(address, cell);
            }
            if (cell.Element(_ns + "f") is not null ||
                (change.Growing && (cell.Element(_ns + "v") is not null || cell.Element(_ns + "is") is not null)))
                throw new NotSupportedException($"Updating the chart would overwrite a formula or unrelated data at {address}.");

            cell.Elements(_ns + "v").Remove();
            cell.Elements(_ns + "is").Remove();
            cell.SetAttributeValue("t", null);
            if (change.Text is null)
                continue;
            if (change.Numeric)
                cell.AddFirst(new XElement(_ns + "v", change.Text));
            else
            {
                cell.SetAttributeValue("t", "inlineStr");
                cell.AddFirst(new XElement(_ns + "is",
                    new XElement(_ns + "t", new XAttribute(XNamespace.Xml + "space", "preserve"), change.Text)));
            }
        }

        foreach (int number in extended)
        {
            XElement row = _rows[number];
            XElement[] cells = [.. row.Elements(_ns + "c").OrderBy(c => CellAddress.Parse((string?)c.Attribute("r")).Column)];
            row.Elements(_ns + "c").Remove();
            row.AddFirst(cells);
            row.SetAttributeValue("spans", null);
        }
        if (newRows)
        {
            _data.Elements(_ns + "row").Remove();
            _data.AddFirst(_rows.OrderBy(r => r.Key).Select(r => r.Value));
        }
        if (extended.Count > 0 && _sheet.Element(_ns + "dimension") is { } dimension)
        {
            int left = _cells.Keys.Min(c => c.Column), right = _cells.Keys.Max(c => c.Column);
            int top = _cells.Keys.Min(c => c.Row), bottom = _cells.Keys.Max(c => c.Row);
            dimension.SetAttributeValue("ref", $"{new CellAddress(top, left)}:{new CellAddress(bottom, right)}");
        }
    }

    private void UpdateTable(string path)
    {
        XElement table = _book.Read(path);
        string[] bounds = ((string?)table.Attribute("ref") ?? "").Split(':');
        CellAddress start = CellAddress.Parse(bounds[0]);
        CellAddress end = CellAddress.Parse(bounds[^1]);
        var columns = table.Descendants(table.Name.Namespace + "tableColumn").ToList();
        bool renamed = false;
        for (int index = 0; index < columns.Count; index++)
        {
            CellAddress header = start with { Column = start.Column + index };
            if (!_changes.TryGetValue(header, out Change change))
                continue;
            if (change.Numeric || string.IsNullOrEmpty(change.Text))
                throw new NotSupportedException("A chart table requires non-empty text column names.");
            columns[index].SetAttributeValue("name", change.Text);
            renamed = true;
        }
        if (renamed && columns.Select(c => (string?)c.Attribute("name")).Distinct(StringComparer.OrdinalIgnoreCase).Count() != columns.Count)
            throw new ArgumentException("Excel table column names must be distinct.");

        var sizes = _ranges.Where(pair => !pair.Key.Horizontal &&
            pair.Key.Start.Row == start.Row + 1 && pair.Key.End.Row == end.Row &&
            pair.Key.Start.Column >= start.Column && pair.Key.Start.Column <= end.Column).ToArray();
        if (sizes.Any(pair => pair.Value != pair.Key.Count))
        {
            if (sizes.Select(pair => pair.Key.Start.Column).Distinct().Count() != columns.Count ||
                sizes.Any(pair => pair.Value != sizes[0].Value) || (int?)table.Attribute("totalsRowCount") > 0)
                throw new NotSupportedException("Resize the entire chart table with equally sized series.");
            string reference = $"{start}:{end with { Row = start.Row + sizes[0].Value }}";
            table.SetAttributeValue("ref", reference);
            table.Element(table.Name.Namespace + "autoFilter")?.SetAttributeValue("ref", reference);
        }
        else if (!renamed)
            return;
        _book.Read(path, edit: true);
    }
}
