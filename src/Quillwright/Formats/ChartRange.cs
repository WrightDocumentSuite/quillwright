using System.Globalization;

namespace Quillwright.Formats;

internal readonly record struct CellAddress(int Row, int Column)
{
    internal const int Rows = 1_048_576;
    internal const int Columns = 16_384;

    internal static CellAddress Parse(ReadOnlySpan<char> text)
    {
        ReadOnlySpan<char> part = text;
        if (part.StartsWith('$'))
            part = part[1..];
        int column = 0;
        while (!part.IsEmpty && char.IsAsciiLetter(part[0]) && column <= Columns)
        {
            column = (26 * column) + char.ToUpperInvariant(part[0]) - 'A' + 1;
            part = part[1..];
        }
        if (part.StartsWith('$'))
            part = part[1..];
        if (column is < 1 or > Columns ||
            !int.TryParse(part, NumberStyles.None, CultureInfo.InvariantCulture, out int row) || row is < 1 or > Rows)
            throw new NotSupportedException($"Expected an A1 worksheet address, found '{text}'.");
        return new CellAddress(row, column);
    }

    public override string ToString() => Format(false, false);

    internal string Format(bool absoluteColumn, bool absoluteRow)
    {
        string letters = "";
        for (int n = Column; n > 0; n = (n - 1) / 26)
            letters = (char)('A' + ((n - 1) % 26)) + letters;
        return (absoluteColumn ? "$" : "") + letters + (absoluteRow ? "$" : "") +
            Row.ToString(CultureInfo.InvariantCulture);
    }
}

/// <summary>One contiguous row or column on a named worksheet. Never evaluates a formula.</summary>
internal readonly record struct ChartRange(string Formula, string Sheet, CellAddress Start, CellAddress End)
{
    public bool Horizontal => Start.Column != End.Column;
    public int Count => 1 + End.Column - Start.Column + End.Row - Start.Row;

    public static ChartRange Parse(string formula)
    {
        int bang = formula.LastIndexOf('!');
        if (bang < 1)
            throw new NotSupportedException($"The chart formula '{formula}' does not name a worksheet.");
        string sheet = formula[..bang];
        if (sheet.StartsWith('\'') && sheet.EndsWith('\'') && sheet.Length > 1)
            sheet = sheet[1..^1].Replace("''", "'", StringComparison.Ordinal);
        if (sheet.Contains('[') || sheet.Contains(']') || sheet.Contains(':'))
            throw new NotSupportedException("External and three-dimensional chart references cannot be updated.");
        string[] bounds = formula[(bang + 1)..].Split(':');
        CellAddress start = CellAddress.Parse(bounds[0]);
        CellAddress end = CellAddress.Parse(bounds[^1]);
        if (bounds.Length > 2 || start.Row > end.Row || start.Column > end.Column ||
            (start.Row != end.Row && start.Column != end.Column))
            throw new NotSupportedException($"The chart formula '{formula}' is not one row or column.");
        return new ChartRange(formula, sheet, start, end);
    }

    public CellAddress At(int index)
    {
        var address = Horizontal ? Start with { Column = Start.Column + index } : Start with { Row = Start.Row + index };
        if (index < 0 || address.Row is < 1 or > CellAddress.Rows || address.Column is < 1 or > CellAddress.Columns)
            throw new ArgumentOutOfRangeException(nameof(index), "The chart series would extend beyond the worksheet.");
        return address;
    }

    public string Resize(int count)
    {
        if (count == Count)
            return Formula;
        int split = Formula.LastIndexOf(':');
        string pattern = Formula[(split >= 0 ? split + 1 : Formula.LastIndexOf('!') + 1)..];
        string prefix = split >= 0 ? Formula[..split] : Formula;
        return prefix + ":" + At(count - 1).Format(pattern.StartsWith('$'), pattern.AsSpan(1).Contains('$'));
    }
}
