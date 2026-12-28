# Quillwright

[![CI](https://github.com/WrightDocumentSuite/quillwright/actions/workflows/ci.yml/badge.svg)](https://github.com/WrightDocumentSuite/quillwright/actions/workflows/ci.yml)

[Website](https://wrightsuite.com/) · [Documentation](https://github.com/WrightDocumentSuite/quillwright/tree/main/docs) · [NuGet](https://www.nuget.org/packages/Quillwright)

A .NET library for Word documents (Apache-2.0). Layered the way `System.Text.Json` is —
primitives, streaming, document model, typed templating — with a paragraph representation
built for the way Word actually stores text.

```csharp
using Quillwright.Model;

var doc = WordDocument.Create();
doc.Sections[0].AddParagraph("Supply agreement", "Heading1");
doc.Sections[0].AddParagraph("Signed today.");
await doc.SaveAsync("agreement.docx");
```

## What it does

- **Edits real documents without breaking their copy-through content.** Charts, SmartArt,
  embedded objects, custom XML, themes and VBA are carried through byte for byte. In the
  current 934-file Open XML SDK 3.5.1/Telerik reference snapshot, 932 unencrypted packages
  save and reload with identical extracted text, every original relationship record and every
  non-relationship OPC part still present, and every copy-through part hash-identical. The two
  password-protected fixtures are separate expected-refusal tests; validator-clean inputs must
  remain validator-clean after save.
- **Data-oriented paragraphs.** A paragraph is one text buffer with runs, hyperlinks,
  bookmarks and comment ranges laid over it as offset ranges. `paragraph.Text` is free, and
  find-and-replace across run boundaries is an ordinary splice rather than a stitching job.
- **Constant-memory streaming** in both directions: `DocxWriter` generates reports without
  building a model, `DocxReader` yields one block at a time.
- **An honest style resolver.** Document defaults, table styles with their conditional
  regions, numbering, the `basedOn` chain and direct formatting, layered in the order
  ISO-29500 specifies, with the exclusive-or semantics that makes bold-inside-bold come out
  unbold.
- **Typed templating with no reflection.** `[WordTemplate]` on a record, and an incremental
  source generator writes the binder. Content controls, `{{placeholders}}` and MERGEFIELDs
  all fill the same way; table rows repeat over collections; regions switch on conditions.
- **Tracked changes you can record.** `using (document.TrackChanges("Ada"))` turns every
  ordinary edit into a marked one: insertions wrapped, deleted text left in place under a
  `w:del`, formatting changes carrying what the formatting was. Accept or reject afterwards to
  get either of the two documents the author was choosing between.
- **A redline from two documents.** `DocumentComparer.Compare(original, revised)` produces the
  original with every difference recorded over it as ordinary tracked changes — word-by-word
  inside changed paragraphs, row marks on changed tables — so accepting them all yields the
  revised text and rejecting them all the original, in Word exactly as here.
- **Documents that assemble.** `contract.Append(annex)` copies another document's content to
  the end, carrying what it leans on — styles with their chains, numbering as fresh instances,
  images, notes, comments with their threading, bookmarks shifted clear — and naming what
  cannot cross a package boundary instead of dangling it.
- **Fields that compute.** `document.UpdateFields()` parses the instruction and works out the
  ones that follow from the document: `=` formulas with the operators and functions of §17.16.3
  (`SUM(ABOVE)` over a table column included), dates, document properties, `IF`, `REF`, with
  the `\#`, `\@` and `\*` picture switches applied. What needs a layout is left dirty for Word.
- **Equations as a tree.** An `m:oMath` is a `MathObject` of fractions, radicals, scripts, sums
  and matrices rather than an opaque blob, so `document.GetText()` reads `x=1/2` and
  find-and-replace reaches inside. Untouched equations still come back byte for byte.
- **Legacy `.doc` both ways.** The compound file, the piece table and the formatting pages are
  read and written directly, with no Office dependency, so a Word 97 document converts to
  `.docx` and back. Floating pictures come out of the OfficeArt drawing layer and chart data
  out of the Microsoft Graph object it is buried in. Files the writer produces are checked by
  opening them in Word itself.
- **PDF, laid out properly.** `document.SaveAsPdf("report.pdf")` paginates the document with
  real font metrics: wrapping and justification, hyphenation from caller-supplied Liang
  patterns with soft hyphens shown only at the break, tabs and their leaders, list counters,
  tables with merged cells and repeating headers, sections with their own page setup and
  balanced columns, footnotes at the foot of the right page, headers and footers that hold
  whatever the body can, with working page numbers — `PAGEREF` included, so a table of contents
  shows where headings actually landed — text flowing round floating pictures and text boxes —
  down both sides, and along a wrapping polygon — vertical table cells, Hebrew and shaped Arabic
  laid right-to-left. Optionally tagged, in which case the structure tree passes
  Inkwright's PDF/UA-1 validator. Nothing is shelled out to and no font is guessed at silently —
  every substitution, and whatever could not be drawn, is named in the diagnostics.
- **Markdown with explicit fidelity, both ways.** `document.ToMarkdown()` projects headings,
  formatting, links, bookmarks, tracked-change views, lists, tables, pictures and notes into
  deterministic GitHub Markdown or CommonMark; `MarkdownImporter.Import` reads CommonMark and
  the GitHub extensions back into a real document, onto the same styles the exporter
  recognises. The two directions share a documented semantic subset rather than promising a
  lossless round trip; export-only fallbacks are called out in the format guides. Every fallback
  emitted by the exporter is named in diagnostics. See the [export](docs/markdown-export.md) and
  [import](docs/markdown-import.md) guides.
- **HTML both ways, parsed to the standard.** `document.ToHtml()` writes one self-contained
  page for a web preview — semantic elements first, CSS only for what HTML has no element for,
  tables with their merges, real nested lists, footnotes linked both ways, tracked changes as
  `ins`/`del` on request. `HtmlImporter.Import` reads the supported semantic subset back, and
  reads the HTML that editors and language models produce: the parser behind it is WHATWG §13.2
  itself — all 84 tokenizer
  states, all 21 insertion modes, the adoption agency algorithm, foster parenting, the 2229
  named character references — so `<p>1<b>2<i>3</b>4</i>5` comes out the way a browser makes
  it, which is checked against one. See the [export](docs/html-export.md) and
  [import](docs/html-import.md) guides.
- **RTF as an explicit semantic conversion.** `Quillwright.Rtf` reads the RTF 1.9.1 group and
  destination grammar directly, including Unicode fallbacks, per-font code pages, font and
  colour tables, `\stylesheet` styles, lists, tables (with borders, shading, merges and nested
  blocks), hyperlinks, bookmarks, notes, comments, headers/footers, inline PNG/JPEG pictures,
  direct character and paragraph formatting and tab stops. Its deterministic
  writer emits the same supported subset, and both directions return diagnostics for every
  deliberate approximation. See the [import](docs/rtf-import.md) and
  [export](docs/rtf-export.md) guides.
- **Macros you can read.** `document.Macros` decodes the VBA project of a `.docm` or a `.doc`
  into module names, source, the libraries it references and whether it was locked. Useful for
  auditing a document you did not write; a password on the project does not hide any of it.
  Checked against the byte arrays [MS-OVBA] prints for its own algorithms.
- **Async-first I/O** on the .NET 10 asynchronous `ZipArchive` APIs, AOT- and trim-safe.

## Examples

```csharp
// Edit a real document; everything the model does not represent survives
WordDocument report = await WordDocument.LoadAsync("quarterly.docx");
report.Replace("{{Quarter}}", "Q1 2026");
report.Highlight("overdue", f => f with { Bold = true, Highlight = HighlightColor.Yellow });
await report.SaveAsync("quarterly-filled.docx");
```

```csharp
// Build with a cursor
var editor = new DocumentEditor(WordDocument.Create());
editor.WriteHeading("Report", 1)
      .WriteLine("Introduction.")
      .WithFormat(f => f with { Bold = true })
      .WriteLine("Conclusion.");
editor.MoveToFooter().Write("Page ").CurrentParagraph.AppendPageNumber();
```

```csharp
// Stream a hundred thousand rows without a model
await using DocxWriter writer = await DocxWriter.CreateAsync("ledger.docx");
for (int i = 0; i < 100_000; i++)
{
    writer.WriteParagraph($"{i:D6}\tAccount {i % 997:D3}");
    await writer.FlushIfNeededAsync();
}
```

```csharp
// Typed templates, no reflection
[WordTemplate]
public partial record Invoice
{
    public required string Customer { get; init; }
    [TemplateRows("Lines")] public IReadOnlyList<Line> Lines { get; init; } = [];
    [TemplateCondition("ShowTerms")] public bool HasTerms { get; init; }
}

await WordTemplateEngine.RenderAsync("invoice-template.docx", invoice, "invoice.docx");
```

```csharp
// Convert a Word 97 document, and go back the other way
WordDocument legacy = await DocReader.LoadAsync("archive.doc");
await legacy.SaveAsync("archive.docx");
await DocWriter.SaveAsync(legacy, "archive-resaved.doc");
```

```csharp
// Print it: pagination, fonts and all
PdfExportDiagnostics diagnostics = report.SaveAsPdf("quarterly.pdf");
foreach (PdfExportWarning warning in diagnostics)
    Console.WriteLine(warning);
```

```csharp
// Publish the semantic document with deterministic sidecar media
MarkdownDocument markdown = report.ToMarkdown();
await markdown.SaveAsync("quarterly-markdown");
```

## Performance

We measured Quillwright 0.3.0 on 15 December 2026 using .NET SDK 10.0.404 and runtime 10.0.15 on a shared 12th Gen Intel Core i3-12100F running Ubuntu 24.04.4 LTS. See [the full report](docs/benchmarks.md) for confidence margins, sample counts, assembly versions and the source commit.

20,000 paragraphs.

| Method | Write time | Allocated | Read time | Allocated |
| --- | ---: | ---: | ---: | ---: |
| QuillwrightStreaming | 9.581 ± 0.435 ms | 17.824 MiB | 14.225 ± 0.223 ms | unavailable |
| QuillwrightModel | 16.022 ± 1.106 ms | 18.329 MiB | 19.723 ± 0.209 ms | unavailable |
| OpenXmlSdk | 19.674 ± 0.723 ms | 18.721 MiB | 29.940 ± 0.617 ms | 15.773 MiB |

Times are means ± the reported confidence margin. Allocations cover managed memory per operation. Compare methods on the same input. The November measurements used different hardware and a different OS.

An unavailable allocation means the exporter reported zero bytes while recording garbage collections. See the report for the counters.

## Packages

| Package | What it adds |
| --- | --- |
| `Quillwright` | The model, reader/writer, streaming, editing, Markdown and HTML |
| `Quillwright.Templates` | Typed templating and its incremental source generator |
| `Quillwright.Doc` | Reading and writing Word 97-2003 `.doc` files |
| `Quillwright.Pdf` | Rendering to PDF on top of Inkwright: pagination, tables, tagging |
| `Quillwright.Rtf` | Semantic import and export of the supported RTF 1.9.1 subset |

## Documentation

- [Getting started](docs/getting-started.md)
- [Architecture](docs/architecture.md)
- [Conformance matrix](docs/conformance.md) — what is read, written, preserved and evaluated,
  format by format, with the boundary of each
- [The document model](docs/model.md)
- [Styles and numbering](docs/styles.md)
- [Streaming](docs/streaming.md)
- [Loading untrusted input](docs/loading-untrusted-input.md)
- [Editing, search and revisions](docs/editing.md)
- [Fields](docs/fields.md)
- [Equations](docs/math.md)
- [Digital signatures](docs/signatures.md)
- [Templates](docs/templates.md)
- [Legacy .doc import](docs/doc-import.md)
- [Legacy .doc export](docs/doc-export.md)
- [Rendering to PDF](docs/pdf-export.md)
- [Exporting to Markdown](docs/markdown-export.md)
- [Importing Markdown](docs/markdown-import.md)
- [Exporting HTML](docs/html-export.md)
- [Importing HTML](docs/html-import.md)
- [Importing RTF](docs/rtf-import.md)
- [Exporting RTF](docs/rtf-export.md)
- [Macros](docs/macros.md)
- [Benchmarks](docs/benchmarks.md)
- [Running the tests](docs/testing.md)
- [Release process](docs/releasing.md)
- [Security policy](SECURITY.md)
- [Contributing](CONTRIBUTING.md)
- [Changelog](CHANGELOG.md)

## Building

Requires the .NET 10 SDK.

```bash
dotnet build Quillwright.slnx
dotnet test Quillwright.slnx
dotnet run -c Release --project benchmarks/Quillwright.Benchmarks -- --filter *
dotnet run --project samples/Quillwright.Samples
```

A clone runs green. Some tests skip: they read a corpus of real Word documents that belongs to
other projects and is not shipped here, and each skip names the collection and where to get it.
[docs/testing.md](docs/testing.md) has the details.

## Deliberate limits

The core leaves `AutoFit` unresolved. `Quillwright.Pdf` computes page fields and builds linked
heading-based tables of contents while rendering. Call [`UpdateTableOfContents()`](docs/fields.md#a-table-of-contents-with-page-numbers)
before saving a DOCX to persist the entries. SmartArt survives a round trip but has no API.
Embedded objects, web extensions and macros can be read. [`SetChartData`](docs/architecture.md)
updates an existing chart and its supported embedded XLSX. Chart creation is outside the API.
A digital signature is verified — the value against the
signer's key, each covered part against its digest — and `DocumentSigner` signs a saved
package the same way Word does; whether to trust a certificate stays a policy the caller
supplies, and no XAdES qualifying properties are written. Encryption is
read four ways and written one: a package is locked with AES-256 and a `.doc` with the RC4 the
format has. RTF, Markdown and HTML are semantic conversions in both directions; ODT is not
read or written. Writing `.doc`
is a conversion rather than a round trip:
the format has no revisions and no content controls, so those are written as their accepted or
unwrapped form, with a warning naming what changed. Two formats that never appear inside a
document are read standalone and never written: a co-authoring lock file ([MS-WORDLFF]), whose
whole structure is read but whose protocol is not spoken, and an Office add-in manifest
([MS-OWEMXML]), as the metadata its two base namespaces share.

Which of these is read, written, preserved or evaluated — and where each one stops — is in
[conformance.md](docs/conformance.md). The reasoning behind the boundaries is in
[architecture.md](docs/architecture.md), and what §17 says against what this reads is in
[wordprocessingml-coverage.md](docs/wordprocessingml-coverage.md).

## Licence

Apache License 2.0 — see [LICENSE](LICENSE). No code from other projects is vendored here;
what is implemented from published specifications, and what is deliberately left out because
it carries someone else's licence, is listed in
[THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).
