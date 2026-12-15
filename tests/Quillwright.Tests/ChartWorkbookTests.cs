using System.IO.Compression;
using System.Text;
using System.Xml.Linq;
using Quillwright.Formats;
using Quillwright.IO;
using Quillwright.Model;

namespace Quillwright.Tests;

public sealed class ChartWorkbookTests
{
    private const string ChartPath = "/word/charts/chart2.xml";
    private const string BookPath = "/word/embeddings/Chart Data.xlsx";
    private const string Sheet = "xl/sheets/sales.xml";
    private const string Formula = "'Q1 O''Neil'!";
    private const string Relationship = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";

    [Fact]
    public void GrowthAndShrinkKeepFormulasFormattingAndUnrelatedParts()
    {
        WordDocument document = Fixture();
        var original = document.Charts[0];
        Chart grown = document.SetChartData(original, [new ChartSeries
        {
            Name = "Sales", Categories = ["001", "002", "003"], Values = [7.5, null, 12],
        }]);
        Assert.Equal([7.5, null, 12], grown.Series[0].Values);
        Assert.Equal(["001", "002", "003"], grown.Series[0].Categories);
        var chart = XDocument.Parse(Encoding.UTF8.GetString(document.Preserved!.Parts[ChartPath]));
        Assert.Contains(chart.Descendants(), e => e.Name.LocalName == "f" && e.Value == Formula + "$B$2:$B$4");
        Assert.Contains(chart.Descendants(), e => e.Name.LocalName == "formatCode" && e.Value == "0.00");
        Assert.Equal("001", Cell(document, "A2").Value);
        Assert.Equal("inlineStr", (string?)Cell(document, "A2").Attribute("t"));
        Assert.Equal("7.5", Cell(document, "B2").Value);
        Assert.Equal("", Cell(document, "B3").Value);
        Assert.Equal("12", Cell(document, "B4").Value);
        Assert.Equal("3", (string?)Cell(document, "B4").Attribute("s"));
        Assert.Equal("Sales", Cell(document, "B1").Value);
        Assert.Equal("A1:B4", (string?)Part(document, Sheet).Root!.Element("dimension")!.Attribute("ref"));
        Assert.Equal("unchanged", Part(document, "xl/first.xml").Root!.Value);

        Chart shrunk = document.SetChartData(grown, [new ChartSeries { Categories = ["New"], Values = [3] }],
            ChartDataMode.SynchronizeWorkbook);
        Assert.Equal("Sales", shrunk.Series[0].Name);
        Assert.Equal("", Cell(document, "B4").Value);
        Assert.Equal("", Cell(document, "A3").Value);
        Assert.Equal("New", Cell(document, "A2").Value);
        Assert.Equal("3", Cell(document, "B2").Value);
    }

    [Theory]
    [InlineData("<row r='4'><c r='B4'><v>999</v></c></row>")]
    [InlineData("<row r='4'><c r='B4'><f>B2+B3</f></c></row>")]
    public void GrowthCannotOverwriteDataOrFormulas(string tail)
    {
        WordDocument document = Fixture(tail);
        var original = document.Charts[0];
        var book = document.Preserved!.Parts[BookPath];
        var chart = document.Preserved.Parts[ChartPath];
        ChartSeries[] series = [new ChartSeries { Name = "new", Categories = ["a", "b", "c"], Values = [1, 2, 3] }];
        Assert.Throws<NotSupportedException>(() => document.SetChartData(original, series));
        Assert.Same(original, document.Charts[0]);
        Assert.Same(book, document.Preserved.Parts[BookPath]);
        Assert.Same(chart, document.Preserved.Parts[ChartPath]);
    }

    [Fact]
    public void ExternalTargetsAreNeverOpenedAndChartOnlyIsExplicit()
    {
        WordDocument document = Fixture();
        var original = document.Charts[0];
        var book = document.Preserved!.Parts[BookPath];
        var relationships = document.Preserved.Relationships[ChartPath];
        relationships[0] = relationships[0] with { IsExternal = true, Target = "https://example.invalid/data.xlsx" };
        ChartSeries[] series = [new ChartSeries { Categories = ["a", "b"], Values = [5, 6] }];
        Assert.Throws<NotSupportedException>(() => document.SetChartData(original, series, ChartDataMode.SynchronizeWorkbook));
        Assert.Same(original, document.Charts[0]);
        Chart updated = document.SetChartData(original, series, ChartDataMode.ChartOnly);
        Assert.Equal([5, 6], updated.Series[0].Values);
        Assert.Same(book, document.Preserved.Parts[BookPath]);
        Assert.DoesNotContain("numRef", Encoding.UTF8.GetString(document.Preserved.Parts[ChartPath]), StringComparison.Ordinal);
    }

    [Fact]
    public void BubbleChartUsesHorizontalRangesAndPreservesGaps()
    {
        WordDocument document = Fixture(bubble: true);
        Chart updated = document.SetChartData(document.Charts[0], [new ChartSeries
        {
            Categories = ["1", "3", "7"], Values = [null, 4, 8], BubbleSizes = [5, 3, null],
        }]);
        Assert.Equal([null, 4, 8], updated.Series[0].Values);
        Assert.Equal([5, 3, null], updated.Series[0].BubbleSizes);
        Assert.Equal("7", Cell(document, "D2").Value);
        Assert.Equal("8", Cell(document, "D3").Value);
        Assert.Equal("5", Cell(document, "B4").Value);
        Assert.Equal("3", Cell(document, "C4").Value);
        Assert.Contains("B3:D3", Encoding.UTF8.GetString(document.Preserved!.Parts[ChartPath]), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Sheet!A1:B2")]
    [InlineData("Sheet!$A$2:$A$1")]
    [InlineData("Sheet!$A$0")]
    [InlineData("[Book.xlsx]Sheet!A1")]
    [InlineData("Sheet!A1,A3")]
    [InlineData("Sheet!XFE1")]
    [InlineData("Sheet!A1048577")]
    [InlineData("DefinedName")]
    public void UnsupportedRangesAreRefused(string formula) =>
        Assert.Throws<NotSupportedException>(() => ChartRange.Parse(formula));

    private static XElement Cell(WordDocument document, string address) =>
        Part(document, Sheet).Descendants("c").Single(c => (string?)c.Attribute("r") == address);

    private static XDocument Part(WordDocument document, string name)
    {
        using var zip = new ZipArchive(new MemoryStream(document.Preserved!.Parts[BookPath]));
        using Stream stream = zip.GetEntry(name)!.Open();
        return XDocument.Load(stream);
    }

    private static WordDocument Fixture(string tail = "", bool bubble = false)
    {
        var document = WordDocument.Create();
        var package = new PreservedPackage();
        document.Preserved = package;
        document.ChartList.Add(new Chart { Location = ChartPath });
        package.Relationships[ChartPath] = [new OpcRelationship("source", DocxSchema.RelPackage, "../embeddings/Chart%20Data.xlsx")];
        string Ref(string tag, string type, string address) =>
            $"<{tag}><{type}Ref><f>{Formula}{address}</f><{type}Cache><formatCode>0.00</formatCode></{type}Cache></{type}Ref></{tag}>";
        string series = bubble
            ? Ref("xVal", "num", "B2:C2") + Ref("yVal", "num", "B3:C3") + Ref("bubbleSize", "num", "B4:C4")
            : Ref("tx", "str", "$B$1") + Ref("cat", "str", "$A$2:$A$3") + Ref("val", "num", "$B$2:$B$3");
        string group = bubble ? "bubbleChart" : "barChart";
        package.Parts[ChartPath] = Encoding.UTF8.GetBytes(
            $"<chartSpace xmlns:r='{Relationship}'><chart><{group}><ser>{series}</ser></{group}></chart><externalData r:id='source'/></chartSpace>");

        using var memory = new MemoryStream();
        using (var zip = new ZipArchive(memory, ZipArchiveMode.Create, leaveOpen: true))
        {
            void PartXml(string path, string content)
            {
                using var writer = new StreamWriter(zip.CreateEntry(path).Open());
                writer.Write(content);
            }
            PartXml("_rels/.rels",
                $"<Relationships><Relationship Id='root' Type='{Relationship}/officeDocument' Target='xl/book.xml'/></Relationships>");
            PartXml("xl/book.xml",
                $"<workbook xmlns:r='{Relationship}'><sheets><sheet name='Other' r:id='a'/><sheet name=\"Q1 O'Neil\" r:id='b'/></sheets></workbook>");
            PartXml("xl/_rels/book.xml.rels",
                $"<Relationships><Relationship Id='a' Type='{Relationship}/worksheet' Target='first.xml'/>" +
                $"<Relationship Id='b' Type='{Relationship}/worksheet' Target='sheets/sales.xml'/></Relationships>");
            PartXml("xl/first.xml", "<worksheet>unchanged</worksheet>");
            PartXml(Sheet, "<worksheet><dimension ref='A1:B3'/><sheetData>" +
                "<row r='2'><c r='B2'><v>4</v></c></row><row r='3'><c r='B3' s='3'><v>5</v></c></row>" +
                tail + "</sheetData></worksheet>");
        }
        package.Parts[BookPath] = memory.ToArray();
        return document;
    }
}
