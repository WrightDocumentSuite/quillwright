using System.Globalization;
using System.Runtime.Versioning;
using Quillwright.Editing;
using Quillwright.Model;

namespace Quillwright.Doc.Tests;

/// <summary>
/// Puts a comparison result in front of Word itself: the redline must be revisions Word
/// counts and can accept, not merely markup this library's own reader likes.
/// </summary>
[Trait("Category", "word-oracle")]
[SupportedOSPlatform("windows")]
public class WordOracleCompareTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ResolvingAWholeControlRemovalInWordAlsoResolvesTheWrapper(bool accept)
    {
        Assert.SkipUnless(WordOracle.Enabled, "Set QUILLWRIGHT_WORD_ORACLE=1 and install Word to run the oracle tests.");
        WordDocument original = WordDocument.Create();
        var control = new BlockContentControl { Id = 123 };
        control.Content.AddParagraph("old fee");
        original.Sections[0].Blocks.Add(control);
        WordDocument comparison = DocumentComparer.Compare(original, WordDocument.Create()).Document;
        string path = Path.Combine(Path.GetTempPath(), $"quillwright-oracle-{Guid.NewGuid():N}.docx");
        await comparison.SaveAsync(path, cancellationToken: TestContext.Current.CancellationToken);
        object count = WordOracle.Inspect(path, opened =>
        {
            WordOracle.Invoke(opened, accept ? "AcceptAllRevisions" : "RejectAllRevisions");
            string text = (string?)WordOracle.Get(WordOracle.Get(opened, "Content")!, "Text") ?? "";
            Assert.Equal(accept ? "" : "old fee", text.TrimEnd('\r'));
            return WordOracle.Get(WordOracle.Get(opened, "ContentControls")!, "Count")!;
        });
        Assert.Equal(accept ? 0 : 1, Convert.ToInt32(count, CultureInfo.InvariantCulture));
    }

    [Theory]
    [InlineData(true, "Pay within 30 days\rnew fee\r")]
    [InlineData(false, "Pay\rold fee\r")]
    public async Task WordResolvesTheTextOfAComparisonInBothDirections(bool accept, string expected)
    {
        Assert.SkipUnless(WordOracle.Enabled, "Set QUILLWRIGHT_WORD_ORACLE=1 and install Word to run the oracle tests.");
        static WordDocument Build(string text, string fee)
        {
            WordDocument document = WordDocument.Create();
            document.Sections[0].AddParagraph(text);
            var control = new BlockContentControl { Tag = "Fee", Id = 17 };
            control.Content.AddParagraph(fee);
            document.Sections[0].Blocks.Add(control);
            return document;
        }

        ComparisonResult result = DocumentComparer.Compare(Build("Pay", "old fee"), Build("Pay within 30 days", "new fee"));
        string path = Path.Combine(Path.GetTempPath(), $"quillwright-oracle-{Guid.NewGuid():N}.docx");
        await result.Document.SaveAsync(path, cancellationToken: TestContext.Current.CancellationToken);
        object text = WordOracle.Inspect(path, opened =>
        {
            WordOracle.Invoke(opened, accept ? "AcceptAllRevisions" : "RejectAllRevisions");
            return WordOracle.Get(WordOracle.Get(opened, "Content")!, "Text")!;
        });
        Assert.Equal(expected, text);
    }

    [Fact]
    public async Task ARedline_ShowsItsRevisionsInWord()
    {
        Assert.SkipUnless(WordOracle.Enabled, "Set QUILLWRIGHT_WORD_ORACLE=1 and install Word to run the oracle tests.");

        WordDocument original = WordDocument.Create();
        original.Sections[0].AddParagraph("The quick brown fox jumps over the lazy dog.");
        original.Sections[0].AddParagraph("A paragraph that will go.");

        WordDocument revised = WordDocument.Create();
        revised.Sections[0].AddParagraph("The quick red fox jumps over the lazy dog.");
        revised.Sections[0].AddParagraph("A paragraph that arrived.");

        ComparisonResult result = DocumentComparer.Compare(original, revised, new DocumentCompareOptions { Author = "Oracle" });

        string path = Path.Combine(Path.GetTempPath(), $"quillwright-oracle-{Guid.NewGuid():N}.docx");
        await result.Document.SaveAsync(path, cancellationToken: TestContext.Current.CancellationToken);

        object count = WordOracle.Inspect(path, opened => WordOracle.Get(WordOracle.Get(opened, "Revisions")!, "Count")!);

        Assert.True(Convert.ToInt32(count, CultureInfo.InvariantCulture) >= 2, $"Word counted {count} revisions.");
    }
}
