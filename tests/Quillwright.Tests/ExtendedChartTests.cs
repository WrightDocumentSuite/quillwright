using System.IO.Compression;
using System.Xml.Linq;
using Quillwright.IO;
using Quillwright.Model;

namespace Quillwright.Tests;

public sealed class ExtendedChartTests
{
    [Theory]
    [InlineData("Of16-01.docx", ChartKind.Waterfall, "A2")]
    [InlineData("Of16-02.docx", ChartKind.BoxWhisker, "B2")]
    [InlineData("Of16-03.docx", ChartKind.Sunburst, "D2")]
    [InlineData("Of16-04.docx", ChartKind.Treemap, "D2")]
    public async Task ValuesAndLeafLabelsSurviveTheRoundTrip(string name, ChartKind kind, string first)
    {
        string? path = ReferenceCorpus.Roots.Where(Directory.Exists)
            .SelectMany(root => Directory.EnumerateFiles(root, name, SearchOption.AllDirectories)).FirstOrDefault();
        Assert.SkipWhen(path is null, ReferenceCorpus.Absent);
        WordDocument document = await WordDocument.LoadAsync(path!, cancellationToken: TestContext.Current.CancellationToken);
        Chart chart = Assert.Single(document.Charts);
        Assert.Equal(kind, chart.Kind);
        ChartSeries[] series = [.. chart.Series.Select((s, i) => new ChartSeries
        {
            Name = "Updated " + i,
            Values = [.. s.Values.Select((v, index) => index == 0 ? 123.5 : v)],
            Categories = [.. s.Categories.Select(label => label + " new")],
        })];
        var package = document.Preserved!;
        var link = package.Relationships[chart.Location].Single(r => r.Type.EndsWith("/package", StringComparison.Ordinal));
        string part = OpcPath.Resolve(chart.Location, link.Target);
        byte[] before = package.Parts[part];
        Assert.Throws<NotSupportedException>(() => document.SetChartData(chart,
            series.Select(s => new ChartSeries { Name = s.Name, Categories = s.Categories, Values = [5] }).ToList()));
        Assert.Same(before, package.Parts[part]);

        document.SetChartData(chart, series, ChartDataMode.SynchronizeWorkbook);
        using var buffer = await DocumentFixture.SaveAsync(document);
        WordDocument loaded = await WordDocument.LoadAsync(buffer, cancellationToken: TestContext.Current.CancellationToken);
        var saved = Assert.Single(loaded.Charts);
        Assert.Equal("Updated 0", saved.Series[0].Name);
        Assert.Equal(123.5, saved.Series[0].Values[0]);
        Assert.Equal(series[0].Categories, saved.Series[0].Categories);
        using var workbook = new ZipArchive(new MemoryStream(loaded.Preserved!.Parts[part]));
        using var stream = workbook.GetEntry("xl/worksheets/sheet1.xml")!.Open();
        var cells = XElement.Load(stream).Descendants().Where(e => e.Name.LocalName == "c")
            .ToDictionary(e => (string)e.Attribute("r")!, e => e.Value);
        Assert.Equal("123.5", cells[first]);
        if (kind is ChartKind.Sunburst or ChartKind.Treemap)
        {
            Assert.Equal("Leaf 1 new", cells["C2"]);
            Assert.Equal("1", cells["A2"]);
        }
    }
}
