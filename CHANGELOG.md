# Changelog

Notable changes to Quillwright are recorded here. The format follows
[Keep a Changelog](https://keepachangelog.com/en/1.1.0/), and versions follow
[Semantic Versioning](https://semver.org/spec/v2.0.0.html) within the limits of the pre-1.0 API.

## [0.3.6] - 2026-12-31

### Changed

- **Bold and italic are imitated in PDF where the font has no such face**, as in Word: bold SimSun, MS Gothic
  or Impact, italic Tahoma, a bold `✓`. They printed as plain text. See
  [Bold and italic without a face](docs/pdf-export.md#bold-and-italic-without-a-face).
- Fonts are found by their names in Chinese, Japanese and Korean, such as 宋体 or ＭＳ Ｐゴシック, and so is every
  font of a `.ttc` file. The text printed in Arial, and its Chinese characters in SimSun.
- PDF export now requires Inkwright 0.3.3. When an application also uses `Cellwright.Pdf`, upgrade
  that to 0.5.5 together with this package.

## [0.3.5] - 2026-12-31

### Changed

- **PDF export draws a character the text's font lacks with another font**, as Word does: emoji, `✓` or
  Chinese in Calibri and Arial. They came out as boxes, with a warning. The
  [warning](docs/pdf-export.md#characters-the-font-lacks) now names only what no font has.
- Text typed in Wingdings, Webdings and Symbol can be searched and copied from the PDF as it was typed.
- PDF export now requires Inkwright 0.3.2. When an application also uses `Cellwright.Pdf`, upgrade
  that to 0.5.4 together with this package. `System.Security.Cryptography.Pkcs` must be 10.0.16 or later.

### Fixed

- Small capitals in a justified paragraph are spread over the line like the rest of it. The space
  went after them in one piece.
- An accent in small capitals is as small as its letter.

## [0.3.4] - 2026-12-30

### Fixed

- A document that `PdfExporter.Render` returned can be joined, redacted and searched before it is
  saved. Its text came out as other characters, or was not found, with Inkwright 0.3.0.

### Changed

- PDF export now requires Inkwright 0.3.1. When an application also uses `Cellwright.Pdf`, upgrade
  that to 0.5.3 together with this package.

## [0.3.3] - 2026-12-29

### Changed

- PDF export now requires Inkwright 0.3.0. An application can again install it next to the reports,
  forms and signatures of that version. When an application also uses `Cellwright.Pdf`, upgrade
  that to 0.5.2 together with this package.

## [0.3.2] - 2026-12-28

### Added

- `Shape.TextBoxes` lists every text box of a group of shapes. `Content` is the first of them.
- `DocumentSettings.MirrorMargins`, which PDF export honours on even pages.
- PDF export places positional tabs (`w:ptab`), draws the members of a group of shapes, and stands
  the words of a text box at its top, in its middle or at its foot.
- PDF export reports everything it reads and does not draw, each under a stable `Subject`: page
  borders, line numbers, frames, drop caps, rotated and cropped drawings, chart labels, characters
  the font has no glyph for, and others. The [table](docs/pdf-export.md#what-the-diagnostics-say)
  lists them all.

### Changed

- **Strict exports may refuse documents that passed before**, because losses that went unreported
  are now warnings. `PdfExportRefusal.Omissions` stops only on ink missing from the page.
- `RunFormat.Merge` treats a font name and a theme font as one property for each slot: the layer
  above that states either replaces both, as in Word.
- PDF export draws a right-to-left run in its complex-script font even when the run names only a
  Latin one, as Word does. Set `FontComplexScript` next to `FontAscii`; otherwise the theme decides,
  which is Arial unless the document says otherwise.
- `Chart.Title` no longer returns the title of an axis when the chart has none.

### Fixed

- **A section starts the way its own properties say.** Since 0.2.3 the `w:type` of a section was
  applied to the one after it, on loading and on saving. `Sections.Add(SectionStart.Continuous)`
  opened a new page in Word, and saving a loaded document lost the start of its last section.
  The files keep the mistake: ones created by those versions have every start one section too
  early, and ones they loaded and saved lack the last. Create them again, or set
  `Section.Properties.Start` and save.
- In PDF export, a continuous section keeps the header and the number of the page it shares, uses
  its own side margins there, and opens a page when its paper differs. Pages left empty before an
  odd or even section have no header.
- Headers, footers and notes are laid out in PDF by the steps of the body. Floating pictures and
  text boxes, links, content controls, and the borders and shading of paragraphs used to be missing
  from headers and footers without a warning. Text now flows round what floats in a header, and
  first-page and even-page headers follow Word's rules on inheritance.
- Text boxes of one group that hold the same words are edited one by one instead of together.
- U+FFFE and U+FFFF, and control characters in the author of a revision, no longer produce XML that
  Word cannot open.
- PDF export takes theme fonts from the document's own theme, computes page fields that have no
  saved result, and draws non-breaking hyphens, letters typed in a symbol font such as Wingdings,
  and shading percentages.
- Lines of right-to-left paragraphs are mirrored in PDF together with their tab stops and indents.

## [0.3.1] - 2026-12-23

### Changed

- PDF export now requires Inkwright 0.2.1. An application can again install it next to the reports,
  signatures and stamps of that version. When an application also uses `Cellwright.Pdf`, upgrade
  that to 0.2.2 together with this package.

## [0.3.0] - 2026-12-15

### Added

- `Quillwright.Pdf` builds linked heading-based tables of contents during export.
  `document.UpdateTableOfContents()` writes editable entries and page numbers to DOCX.
- `ChartDataMode.SynchronizeWorkbook` requires synchronized updates of worksheet cells,
  chart caches and A1 ranges. `ChartOnly` retains the earlier literal-only behavior.
- Fixed-size edits for ChartEx waterfall, box and whisker, treemap and sunburst charts
  preserve their parent groups and subtotal positions.

### Changed

- PDF export now requires Inkwright 0.2.0. Upgrade the Word and Excel PDF adapters together when an application uses both.
- `SetChartData` now synchronizes an embedded XLSX by default. Unsupported linked edits
  fail before changing either part. Standalone charts still use literals.
- Chart series retain gaps and bubble sizes when read. PDF export distinguishes clustered,
  stacked and percentage-stacked columns. Right-aligned page fields stay on the title line
  when the tab stop lies on the margin.

- File saves infer document or template kind from the extension. `SaveOptions.AsTemplate`
  selects it for streams. Rendering a template to a stream defaults to a document.
  File names that conflict with the output kind or macro status are rejected.
- Search excludes matches touching tracked deletions by default. Set
  `SearchOptions.IncludeDeletedText` to include them. Only regex replacements expand groups.
- Table column edits use grid coordinates. Merges retain the contents of the covered
  cells and reject rectangles that cut through existing cells or vertical merges.
- Inserting a block twice in the same container or reusing an attached section, row or cell
  throws. Clone or detach it first.

### Fixed

- File replacement waits for a successful, closed save. Reduced packages retain model
  pictures and remove relationships to omitted parts.
- Round trips keep wrapped rows and cells in order. Saving no longer adds paragraphs
  to live cells, headers, footers or sections. Paragraph clones have independent anchors.
- Comparing documents keeps consecutive insertions in order and tracks changes to
  final paragraphs, block controls and referenced note text. Search, field updates and
  revision resolution visit nested block controls.
- Rendering fills coincident template anchors once, rejects conflicting overlaps and
  keeps repeated values literal. Changes to loaded control tags, titles and ids survive.
- Locked fields keep their cached results. Bookmark references span paragraphs, and
  appending a document remaps conflicting bookmark names and their direct references.
- PDF export lays out controls in table cells and reports skipped cell blocks and
  an unbuilt table of contents to strict export policies.

## [0.2.6] - 2026-11-09

### Added

- `PdfExportOptions.RefuseWhen` stops a render with `PdfExportRefusedException` on the compromises
  it selects, using the existing diagnostics. `PdfExportRefusal` has ready-made policies.
- `SaveSanitizedAsync` writes a copy without the chosen `ContentCategories` (macros, embedded
  objects, external links, custom XML, signatures) and reports what was removed and what was kept.

### Fixed

- Template generator output names use bounded hashes of complete type identities, so long or
  nested model names do not exceed filesystem file-name limits.
- Saving a document again after adding an image, header or footer no longer reuses a part name that
  is already taken. The later part used to replace the earlier one, and two pictures or sections
  showed the same content. Writing a package part twice now raises `InvalidOperationException`.
- Tracked formatting changes count as revisions and are resolved by `AcceptAllRevisions` and
  `RejectAllRevisions`, which restore the previous formatting on rejection. `ApplyFormat(Func)`
  records them like `ApplyFormat(start, length, ...)`, and a run changed twice rejects to its
  original look.
- Tracked paragraph-property changes are resolved the same way. Tracked table, row and section
  property changes are now detected and can be accepted; rejecting them is not supported and
  leaves them in place, reported by `HasRevisions`.
- Accepting a deleted paragraph mark keeps the next paragraph's runs, pictures, links and bookmarks.
  The merged paragraph takes the formatting of the mark that survives.
- Headers and footers are identified by their relationship type, so a footer in a part with any
  name loads as a footer. A root element that disagrees with the relationship raises a warning.
- Removing the last custom property no longer leaves a root relationship pointing at a missing
  part. An application properties part the model cannot read is copied through unchanged instead
  of being lost.

### Deprecated

- `LoadOptions.PreserveUnknownContent` never had any effect and is now marked obsolete. Package
  parts the model does not represent are always preserved, so it cannot remove macros, embedded
  objects or custom XML.

### Changed

- PDF export uses Inkwright 0.1.5 through exact package ranges.

## [0.2.5] - 2026-11-08

### Added

- Cross-platform CI and an opt-in, verified NuGet release workflow.
- A repeatable coverage gate, package-consumer smoke tests, and contributor/security guidance.
- Explicit load budgets and cancellation for standalone Office add-in manifest parsing.
- RTF 1.9.1 stylesheet (`\stylesheet`), hyperlinks (`HYPERLINK`), bookmarks (`\bkmkstart`/`\bkmkend`),
  table and cell borders (`\trbrdr*`/`\clbrdr*`), multi-paragraph/nested table cell blocks, and
  inline picture `DocumentLoadBudget` enforcement (`MaxMediaParts`, `MaxPartBytes`, `MaxTotalPartBytes`).
- PDF chart rendering for `Radar` (polygonal spider-web grid and radial axes), `Scatter` point
  markers, and `Area` polygon fills in `Quillwright.Pdf`.
- NuGet lock-file support (`RestorePackagesWithLockFile`) and a `Quillwright.Fuzz` SharpFuzz
  harness for DOCX, DOC, RTF, HTML, and Markdown parsers.

### Changed

- PDF export now consumes the matching Inkwright 0.1.4 release through exact package ranges.
- Pin SDK 10.0.403 exactly and refresh SDK-owned linker dependencies in the committed lock files;
  servicing SDK selection must not silently change a locked restore.
- Real-document corpus checks now distinguish supported round trips, expected refusals, schema
  validation, and preservation evidence instead of treating every parser refusal as success.
- Office add-in `VersionOverrides` remains standalone equivalent XML, but insignificant lexical
  details can be normalized by the new bounded iterative serializer.
- Repository formatting, line-ending, package-validation, and release checks are enforced by the
  same commands locally and in CI.

### Fixed

- Linux chart tests check the expected Calibri-to-Carlito substitution, and Arabic shaping tests
  select a face with the required glyphs even when Liberation Sans is preinstalled on the runner.

- Cancellation regressions no longer depend on millisecond timers that can be starved by parallel
  test execution.
- NUL separators in `DocumentComparer` are expressed as C# escapes, so Git and Source Link treat
  the source as text without changing its runtime signatures.
- HTML import: the space that survives whitespace collapsing keeps the formatting of the text it
  came from (`a <u>word</u>` no longer underlines the space), a space before a link stays outside
  the hyperlink, and a space before an image or a note reference is no longer dropped.
- RTF and DOC round trips keep a picture's name and alternative text: RTF reads and writes the
  `wzName`/`wzDescription` shape properties of `{\*\picprop}`, and DOC writes them into the
  picture's shape and reads them from inline and floating pictures. The DOC writer no longer
  shares one data-stream record between equal images of different size or alternative text.
- `Quillwright.Pdf` declares `System.Security.Cryptography.Pkcs` 10.0.13 as a package
  dependency. Inkwright 0.1.3 accepts the vulnerable 10.0.0 (GHSA-2fmv-rv2c-59x7,
  GHSA-846f-f764-76mx), and the earlier private reference protected only this repository's build.

## [0.2.4] - 2026-08-10

### Added

- RTF parser load-budget limits and deterministic cancellation coverage.
- RTF and HTML import support for notes, with Word-backed integration coverage where available.

## [0.2.3] - 2026-08-09

### Added

- Explicit RTF 1.9.1 import and export packages with conversion diagnostics.
- Document load budgets and PDF comment rendering.

### Fixed

- The template source generator is included reliably in the published package.
- Hardened OPC resource scanning, media path resolution, digital-signature reference handling,
  comment threading, and export diagnostics.

## [0.2.2] - 2026-08-01

### Changed

- Prepared the first standalone public snapshot and NuGet packages under Apache-2.0.
- Re-measured published benchmarks and corrected package metadata and documentation.

[Unreleased]: https://github.com/WrightDocumentSuite/quillwright/compare/v0.3.6...HEAD
[0.3.6]: https://github.com/WrightDocumentSuite/quillwright/compare/v0.3.5...v0.3.6
[0.3.5]: https://github.com/WrightDocumentSuite/quillwright/compare/v0.3.4...v0.3.5
[0.3.4]: https://github.com/WrightDocumentSuite/quillwright/compare/v0.3.3...v0.3.4
[0.3.3]: https://github.com/WrightDocumentSuite/quillwright/compare/v0.3.2...v0.3.3
[0.3.2]: https://github.com/WrightDocumentSuite/quillwright/compare/v0.3.1...v0.3.2
[0.3.1]: https://github.com/WrightDocumentSuite/quillwright/compare/v0.3.0...v0.3.1
[0.3.0]: https://github.com/WrightDocumentSuite/quillwright/compare/v0.2.6...v0.3.0
[0.2.6]: https://github.com/WrightDocumentSuite/quillwright/compare/v0.2.5...v0.2.6
[0.2.5]: https://github.com/WrightDocumentSuite/quillwright/compare/v0.2.4...v0.2.5
[0.2.4]: https://github.com/WrightDocumentSuite/quillwright/compare/v0.2.3...v0.2.4
[0.2.3]: https://github.com/WrightDocumentSuite/quillwright/compare/v0.2.2...v0.2.3
[0.2.2]: https://github.com/WrightDocumentSuite/quillwright/releases/tag/v0.2.2
