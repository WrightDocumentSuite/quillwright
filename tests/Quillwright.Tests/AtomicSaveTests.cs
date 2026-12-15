using Quillwright.IO;
using Quillwright.Model;

namespace Quillwright.Tests;

public sealed class AtomicSaveTests : IDisposable
{
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("quillwright-save-");

    private string Target => Path.Combine(_root.FullName, "contract.docx");

    [Fact]
    public async Task MacroTemplatesKeepTheirProjectAndRequireAMatchingExtension()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        WordDocument document = await WordDocument.LoadAsync(VbaFixtures.Path("macros.docm"), cancellationToken: ct);
        await Assert.ThrowsAsync<ArgumentException>(() => document.SaveAsync(Target, cancellationToken: ct).AsTask());
        Assert.False(File.Exists(Target));
        string path = Path.ChangeExtension(Target, ".dotm");
        await document.SaveAsync(path, cancellationToken: ct);
        WordDocument loaded = await WordDocument.LoadAsync(path, cancellationToken: ct);
        Assert.NotNull(loaded.Macros);
        Assert.Equal(Formats.DocxSchema.ContentTypeMacroTemplate, loaded.Preserved!.MainContentType);
        await loaded.SaveAsync(Target, new Diagnostics.SaveOptions { WritePreservedContent = false }, ct);
        Assert.False((await WordDocument.LoadAsync(Target, cancellationToken: ct)).IsMacroEnabled);
    }

    public void Dispose() => _root.Delete(recursive: true);

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task PartialWriteIsNeverPublished(bool cancel)
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(token);
        await File.WriteAllTextAsync(Target, "original", token);
        async ValueTask Partial(Stream stream, CancellationToken ct)
        {
            await stream.WriteAsync("partial"u8.ToArray(), ct);
            if (!cancel)
                throw new IOException("Synthetic failure");
            cancellation.Cancel();
        }

        Task Save() => AtomicFile.WriteAsync(Target, Partial, cancellation.Token).AsTask();
        if (cancel)
            await Assert.ThrowsAnyAsync<OperationCanceledException>(Save);
        else
            await Assert.ThrowsAsync<IOException>(Save);
        Assert.Equal("original", await File.ReadAllTextAsync(Target, token));
        Assert.Single(_root.GetFiles());
    }

    [Fact]
    public async Task AlreadyCancelledSaveLeavesOriginalIntact()
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        WordDocument document = WordDocument.Create();
        document.Sections[0].AddParagraph("original");
        await document.SaveAsync(Target, cancellationToken: token);
        byte[] before = await File.ReadAllBytesAsync(Target, token);
        document.Sections[0].AddParagraph("uncommitted");

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            document.SaveAsync(Target, cancellationToken: new CancellationToken(true)).AsTask());

        Assert.Equal(before, await File.ReadAllBytesAsync(Target, token));
        Assert.Single(_root.GetFiles());
        await document.SaveAsync(Target, cancellationToken: token);
        Assert.Equal(document.GetText(), (await WordDocument.LoadAsync(Target, cancellationToken: token)).GetText());
        Assert.Single(_root.GetFiles());
    }
}
