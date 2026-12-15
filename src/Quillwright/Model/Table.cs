using System.Text;
using Quillwright.Primitives;
using Quillwright.Styles;

namespace Quillwright.Model;

/// <summary>A table: a grid definition and a list of rows, each holding cells of blocks.</summary>
public sealed class Table : Block
{
    /// <summary>Creates an empty table.</summary>
    public Table() => Rows = new OwnedList<TableRow>(row => row.Table = this, row => row.Table = null);

    /// <summary>Table-level formatting (<c>w:tblPr</c>).</summary>
    public TableFormat Format { get; set; } = TableFormat.Default;

    /// <summary>Widths of the grid columns (<c>w:tblGrid</c>).</summary>
    public List<Length> Grid { get; } = [];

    /// <summary>The rows of the table, in order.</summary>
    public OwnedList<TableRow> Rows { get; }

    /// <summary>Attributes of <c>w:tbl</c> this version does not model, kept verbatim.</summary>
    public string? Attributes { get; set; }

    /// <summary>The grid-change revision record, kept verbatim (<c>w:tblGridChange</c>).</summary>
    public string? GridChangeXml { get; set; }

    /// <summary>
    /// Children of <c>w:tbl</c> this version does not model — a bookmark spanning rows, a
    /// structured tag around them. Replacing this XML places the new fragment after the rows.
    /// </summary>
    public string? PreservedXml { get => Markup?.Xml; set => (Markup ??= new()).Xml = value; }

    internal TableMarkup? Markup { get; set; }

    /// <summary>The cell at the given row and position within that row.</summary>
    /// <param name="row">Zero-based row index.</param>
    /// <param name="column">Zero-based position of the cell in the row.</param>
    public TableCell this[int row, int column] => Rows[row].Cells[column];

    /// <summary>Number of grid columns, taken from the grid or from the widest row.</summary>
    public int ColumnCount => Grid.Count > 0
        ? Grid.Count
        : Rows.Count == 0 ? 0 : Rows.Max(static row => (row.Format.GridBefore ?? 0) +
            row.Cells.Sum(static cell => SpanOf(cell)) + (row.Format.GridAfter ?? 0));

    /// <summary>Creates a table of the given shape, every cell holding one empty paragraph.</summary>
    /// <param name="rows">Number of rows.</param>
    /// <param name="columns">Number of columns.</param>
    /// <param name="totalWidth">Width to split between the columns, or <see langword="null"/> to leave the grid unsized.</param>
    public static Table Create(int rows, int columns, Length? totalWidth = null)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(rows);
        ArgumentOutOfRangeException.ThrowIfNegative(columns);

        var table = new Table
        {
            Format = TableFormat.Default with
            {
                Borders = BorderSet.AllWithInside(BorderLine.Single(Length.FromEighthPoints(4), WordColor.Auto)),
                StyleOptions = TableStyleOptions.Default,
                Width = totalWidth is { } width ? TableWidth.FromLength(width) : TableWidth.FromPercent(100),
            },
        };

        if (columns > 0 && totalWidth is { } total)
        {
            Length columnWidth = total / columns;
            for (int i = 0; i < columns; i++)
                table.Grid.Add(columnWidth);
        }

        for (int r = 0; r < rows; r++)
        {
            var row = new TableRow();
            for (int c = 0; c < columns; c++)
            {
                var cell = new TableCell();
                cell.AddParagraph();
                row.Cells.Add(cell);
            }

            table.Rows.Add(row);
        }

        return table;
    }

    /// <summary>Appends a row of empty cells matching the current column count.</summary>
    public TableRow AddRow()
    {
        var row = new TableRow();
        int columns = Math.Max(ColumnCount, 1);
        for (int c = 0; c < columns; c++)
        {
            var cell = new TableCell();
            cell.AddParagraph();
            row.Cells.Add(cell);
        }

        Rows.Add(row);
        return row;
    }

    /// <summary>Appends a row whose cells hold the given texts.</summary>
    /// <param name="values">One text per cell.</param>
    public TableRow AddRow(params ReadOnlySpan<string> values)
    {
        var row = new TableRow();
        foreach (string value in values)
        {
            var cell = new TableCell();
            cell.AddParagraph(value);
            row.Cells.Add(cell);
        }

        Rows.Add(row);
        return row;
    }

    /// <summary>Inserts a column of empty cells at the given position in every row.</summary>
    /// <param name="index">Zero-based position, or the column count to append.</param>
    /// <param name="width">Width of the new grid column.</param>
    public void InsertColumn(int index, Length? width = null)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        int columns = ColumnCount;
        ArgumentOutOfRangeException.ThrowIfGreaterThan(index, columns);
        if (Grid.Count != 0 || width.HasValue || Rows.Count == 0)
        {
            if (Grid.Count == 0)
                Grid.AddRange(Formats.BodyWriter.GridColumns(this));
            Grid.Insert(index, width ?? (Grid.Count > 0 ? Grid[Math.Min(index, Grid.Count - 1)] : Length.FromInches(1)));
        }

        foreach (TableRow row in Rows)
        {
            (int position, int start) = Locate(row, index);
            if (index < start)
            {
                row.Format = row.Format with { GridBefore = start + 1 };
                continue;
            }
            if (index > start && position < row.Cells.Count)
            {
                TableCell spanning = row.Cells[position];
                spanning.Format = spanning.Format with { GridSpan = SpanOf(spanning) + 1 };
                continue;
            }
            if (index > start && row.Format.GridAfter is > 0)
            {
                row.Format = row.Format with { GridAfter = row.Format.GridAfter + 1 };
                continue;
            }
            var cell = new TableCell();
            cell.AddParagraph();
            row.Cells.Insert(position, cell);
            row.Markup?.ShiftAfter(position, 1);
        }
    }

    /// <summary>Removes a column from every row.</summary>
    /// <param name="index">Zero-based position.</param>
    public void RemoveColumn(int index)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, ColumnCount);
        foreach (TableRow row in Rows)
        {
            (int position, int start) = Locate(row, index);
            if (index < start)
                row.Format = row.Format with { GridBefore = start - 1 };
            else if (position == row.Cells.Count)
            {
                if (row.Format.GridAfter is > 0)
                    row.Format = row.Format with { GridAfter = row.Format.GridAfter - 1 };
            }
            else if (SpanOf(row.Cells[position]) is > 1 and var span)
            {
                TableCell cell = row.Cells[position];
                cell.Format = cell.Format with { GridSpan = span == 2 ? null : span - 1 };
            }
            else
            {
                row.Cells.RemoveAt(position);
                row.Markup?.ShiftAfter(position, -1);
            }
        }

        if (index < Grid.Count)
            Grid.RemoveAt(index);
    }

    private static int SpanOf(TableCell cell) => Math.Max(1, cell.Format.GridSpan ?? 1);

    private static (int Position, int Start) Locate(TableRow row, int column)
    {
        int start = row.Format.GridBefore ?? 0;
        for (int i = 0; i < row.Cells.Count; i++)
        {
            int end = start + SpanOf(row.Cells[i]);
            if (column < end)
                return (i, start);
            start = end;
        }
        return (row.Cells.Count, start);
    }

    /// <summary>
    /// Merges a rectangle of cells, moving the content in reading order into the top left
    /// cell. The cells to the right collapse into the first one of
    /// each row through <c>w:gridSpan</c>, and the rows below join it through <c>w:vMerge</c>.
    /// </summary>
    /// <param name="firstRow">Zero-based index of the top row.</param>
    /// <param name="firstColumn">Zero-based index of the leading column.</param>
    /// <param name="rowCount">How many rows the merged region covers.</param>
    /// <param name="columnCount">How many columns the merged region covers.</param>
    public void MergeCells(int firstRow, int firstColumn, int rowCount, int columnCount)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(rowCount, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(columnCount, 1);

        ArgumentOutOfRangeException.ThrowIfNegative(firstRow);
        ArgumentOutOfRangeException.ThrowIfNegative(firstColumn);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(firstRow, Rows.Count - rowCount);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(firstColumn, ColumnCount - columnCount);

        // Validate the entire rectangle before moving even the first block.
        var ranges = new List<(TableRow Row, int First, int End)>();
        for (int r = firstRow; r < firstRow + rowCount; r++)
        {
            TableRow row = Rows[r];
            (int first, int start) = Locate(row, firstColumn);
            (int end, int stop) = Locate(row, firstColumn + columnCount);
            if (start != firstColumn || stop != firstColumn + columnCount || first >= end)
                throw new InvalidOperationException("The merge must cover complete cells in every row.");
            for (int c = first; c < end; c++)
            {
                TableCell cell = row.Cells[c];
                if (cell.Format.VerticalMerge is VerticalMerge.Restart or VerticalMerge.Continue ||
                    (c != first && cell.Wrapper != null))
                    throw new InvalidOperationException("The merge would split a vertical merge or discard a cell control.");
            }
            ranges.Add((row, first, end));
        }

        TableCell destination = ranges[0].Row.Cells[ranges[0].First];
        foreach ((TableRow row, int first, int end) in ranges)
        {
            TableCell anchor = row.Cells[first];
            for (int c = first; c < end; c++)
            {
                TableCell source = row.Cells[c];
                if (source == destination || IsBlank(source))
                    continue;
                if (IsBlank(destination))
                    destination.Blocks.Clear();
                destination.Blocks.AddRange(source.Blocks.ToArray());
            }
            for (int c = end - 1; c > first; c--)
            {
                row.Cells.RemoveAt(c);
                row.Markup?.ShiftAfter(c, -1);
            }
            if (anchor.Blocks.Count == 0)
                anchor.AddParagraph();
            anchor.Format = anchor.Format with
            {
                GridSpan = columnCount > 1 ? columnCount : null,
                VerticalMerge = rowCount > 1 ? (anchor == destination ? VerticalMerge.Restart : VerticalMerge.Continue) : anchor.Format.VerticalMerge,
            };
        }

        static bool IsBlank(TableCell cell) => cell.Blocks is [Paragraph { IsEmpty: true } p] &&
            !p.Marks.Any() && !p.Ranges.Any() && p.Format == ParagraphFormat.Default && p.MarkFormat == RunFormat.Default;
    }

    /// <inheritdoc />
    public override string GetText()
    {
        var builder = new StringBuilder();
        foreach (TableRow row in Rows)
        {
            if (builder.Length > 0)
                builder.Append('\n');
            for (int i = 0; i < row.Cells.Count; i++)
            {
                if (i > 0)
                    builder.Append('\t');
                builder.Append(row.Cells[i].GetText());
            }
        }

        return builder.ToString();
    }

    /// <inheritdoc />
    public override Block Clone()
    {
        var clone = new Table
        {
            Format = Format,
            Attributes = Attributes,
            GridChangeXml = GridChangeXml,
            Markup = Markup?.Clone(),
        };

        clone.Grid.AddRange(Grid);
        foreach (TableRow row in Rows)
            clone.Rows.Add(row.Clone());
        return clone;
    }
}
