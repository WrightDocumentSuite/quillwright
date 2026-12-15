using Inkwright;
using Quillwright.Model;
using Quillwright.Pdf.Layout;
using Quillwright.Primitives;
using Quillwright.Styles;
using Xunit;

namespace Quillwright.Pdf.Tests;

public sealed class ChartGroupingTests
{
    [Theory]
    [InlineData(ChartGrouping.Clustered)]
    [InlineData(ChartGrouping.Stacked)]
    [InlineData(ChartGrouping.PercentStacked)]
    public void StacksShareAColumnAndGrowInBothDirections(ChartGrouping grouping)
    {
        using var pdf = PdfDocument.Create();
        var context = new PdfExportContext(WordDocument.Create(), pdf, new PdfExportOptions(), new PdfExportDiagnostics());
        var layouter = new ChartLayouter(new TextMeasurer(context), context.Diagnostics);
        var chart = new Chart
        {
            Kind = ChartKind.Bar,
            Location = "sample",
            Grouping = grouping,
            Series = [new ChartSeries { Values = [3] }, new ChartSeries { Values = [6] }, new ChartSeries { Values = [-2] }],
        };
        var frame = new ChartFrame("", chart.Location) { Width = Length.FromPoints(340), Height = Length.FromPoints(210) };
        var layout = layouter.Layout(frame, chart, RunFormat.Default)!;
        var bars = layout.Shapes.TakeLast(3).Select(shape => new
        {
            X = shape.Points.Min(p => p.X),
            Top = shape.Points.Min(p => p.Y),
            Bottom = shape.Points.Max(p => p.Y),
        }).ToArray();
        Assert.Equal(3, bars.Length);
        if (grouping == ChartGrouping.Clustered)
        {
            Assert.True(bars[0].X < bars[1].X);
            Assert.Equal(bars[0].Bottom, bars[1].Bottom, 4);
        }
        else
        {
            Assert.Equal(bars[0].X, bars[1].X);
            Assert.Equal(bars[0].Top, bars[1].Bottom, 4);
            Assert.Equal(bars[0].Bottom, bars[2].Top, 4);
            Assert.True(bars[2].Bottom > bars[0].Bottom);
        }
        Assert.Equal(grouping == ChartGrouping.PercentStacked, layout.Labels.Any(label => label.Text == "100%"));
    }
}
