# Rendering to PDF

`Quillwright.Pdf` turns a `WordDocument` into a PDF: it paginates the text with real font
metrics and draws the result through [Inkwright](https://github.com/WrightDocumentSuite/inkwright). No
external tool is shelled out to, so it runs the same on a build agent as on a desktop.

```csharp
using Quillwright.Model;
using Quillwright.Pdf;

WordDocument document = await WordDocument.LoadAsync("contract.docx");
PdfExportDiagnostics diagnostics = document.SaveAsPdf("contract.pdf");

foreach (PdfExportWarning warning in diagnostics)
    Console.WriteLine(warning);
```

The render never throws for content it cannot draw. It draws what it can and says in the
diagnostics what it left out, so a batch job can go on and a person can see afterwards which
files need looking at.

Where a document with something missing is worse than no document, say which compromises stop the
render. The diagnostics are the single source for this: `RefuseWhen` sees every `PdfExportWarning`,
and if it accepts none of the ones it is shown nothing changes.

```csharp
var options = new PdfExportOptions { RefuseWhen = PdfExportRefusal.Omissions };

try
{
    document.SaveAsPdf("contract.pdf", options);
}
catch (PdfExportRefusedException refused)
{
    foreach (PdfExportWarning warning in refused.Refused)
        Console.WriteLine(warning);
}
```

| Policy | Refuses |
| --- | --- |
| `PdfExportRefusal.Omissions` | Skipped images and content the renderer does not draw |
| `PdfExportRefusal.OmissionsAndFontSubstitutions` | The above, and any font drawn with another face |
| `PdfExportRefusal.AnyCompromise` | Every warning, including approximated layout |
| Your own `Func<PdfExportWarning, bool>` | Whatever it selects, for example one font family through `Subject` |

The whole render runs before the decision, so the exception lists every refused compromise at once.
No document is returned and a file named in `SaveAsPdf` is left as it was. A metric-compatible face
such as Carlito for Calibri still counts as a substitution, because a different font was drawn; a
policy that accepts those can test `Subject`.

A refusal is only worth as much as the diagnostics behind it, so nothing the renderer reads and
does not draw is passed over: [every compromise has a subject](#what-the-diagnostics-say). Ink that
is missing from the page is `ContentSkipped`; ink that is there but elsewhere, or of another shape,
is `LayoutApproximated`. That is why `Omissions` stops a document with a page border and lets one
with a drop cap through.

## Composing rather than saving

`SaveAsPdf` is the short way round. When the result has to be signed, encrypted or made
archival, render it and keep the document:

```csharp
using Inkwright;
using Inkwright.Layout;

PdfExportResult result = PdfExporter.Render(document, new PdfExportOptions { Tagged = true });
using PdfDocument pdf = result.Document;

PdfUaProfile.Declare(pdf, PdfUaConformance.Ua1, "Quarterly report");
pdf.Save("report.pdf");
```

## Fonts

A document names families; a machine has files. The lookup is a chain, and every step past the
family the document asked for is recorded as a `FontSubstituted` warning:

1. the files the caller registered in `PdfExportOptions.FontFiles`,
2. the fonts installed on the machine,
3. a table of faces that are metrically or visually close — Carlito for Calibri, Liberation
   Serif for Times New Roman, and so on,
4. `PdfExportOptions.FallbackFontFamily`,
5. one of the fourteen fonts every reader carries, chosen by what the family name suggests.

Which family that is follows Word. A font is named outright or through a slot of the theme, and the
two are one property: the nearest layer that states either wins, and within one layer the theme
does. A slot is looked up in the document's own theme part; without one, or with the slot left
open, it means what the stock Office theme puts there — Calibri and Calibri Light, Arial and Times
New Roman for complex scripts. Aptos, which newer versions of Word start from and few servers have,
is drawn in Calibri or Carlito.

A character the font lacks, such as an emoji, a `✓` or Chinese in Calibri, is drawn with another font,
as Word does. See [Characters the font lacks](#characters-the-font-lacks).

On a server with no fonts installed, register the faces you ship:

```csharp
var options = new PdfExportOptions();
options.FontFiles["Calibri"] = "/srv/fonts/Carlito-Regular.ttf";
options.FontFiles["Calibri Bold"] = "/srv/fonts/Carlito-Bold.ttf";
```

Faces are embedded once per document and, unless `SubsetFonts` is turned off, carry only the
glyphs the document actually used.

Installed TrueType/OpenType faces are matched by the family and PostScript metadata inside the
font file, not by the filename alone. Legacy Word/PDF names (`Times New Roman CYR`, `Times-Roman`,
subset-prefixed PostScript names) therefore select the installed Times New Roman face and keep the
requested bold/italic variant instead of falling through to a substitute. A Windows compatibility
fallback also recognises the abbreviated Office filenames (`times*.ttf`, `cour*.ttf`, `arial*.ttf`)
when Quillwright is consumed with an older pinned Inkwright package.

A font is found by its name in any language: 宋体 is SimSun, ＭＳ Ｐゴシック is MS PGothic. All fonts of a `.ttc`
file are found when it is installed; one registered in `FontFiles` gives its first font.

### Bold and italic without a face

SimSun, MS Gothic and Gulim have no bold face, and Tahoma has no italic one. Word imitates what is missing,
and so does the export: bold letters get a line of their own colour along the outline, 1/35 of the size
wide, and italic ones lean by a third. These are the figures Word writes into its own PDF files. A piece
drawn with [another font](#characters-the-font-lacks), such as an emoji in bold Calibri, is treated the same way.
To have a real face used instead, register it under a name such as `Tahoma Italic` in `FontFiles`.

### Characters the font lacks

Only the missing character changes its font; the words around it keep theirs. The search goes through
the close faces of the table above, then `FallbackFontFamily`, then the East Asian font the run or the
theme names, then the
[general list](https://github.com/WrightDocumentSuite/inkwright/blob/main/docs/layout.md#text-the-font-does-not-cover)
of Inkwright, where emoji come from Segoe UI Emoji or Noto Emoji. The East Asian font is no earlier
because it draws Russian and Greek too, as wide as its own signs. Each family is looked for in
`FontFiles` first, so a server without fonts needs one more line:

```csharp
options.FontFiles["Noto Emoji"] = "/srv/fonts/NotoEmoji-Regular.ttf";
```

- **Line breaks and justification** count the letters that get printed.
- **A line keeps the height of its own font.** Word makes a line taller for a tall emoji, so a page full of
  them can end elsewhere.
- **Emoji print in the colour of the text.** A font that holds them only as coloured pictures, such as Noto
  Color Emoji, is passed over: the text of a PDF page cannot show those.
- **Skin tones, flags and families** print as their separate parts.

A character drawn with another font is not reported, since the reader sees what the document says. One
that no font has prints as an empty box, and that is a `ContentSkipped` warning with the font as its
`Subject` and the code points in its message.

## What is laid out

**Text.** Line breaking at spaces, hyphens and slashes, with a word too long for any line split
by character. Left, centre, right and justified alignment; left, right, first-line and hanging
indents; the four line-spacing rules; space before and after, including the contextual spacing
that keeps list items from drifting apart. A non-breaking hyphen and the characters of a symbol
font are drawn as what they stand for.

**Hyphenation.** A soft hyphen (`w:softHyphen`) is invisible except at the break it marks,
where it draws as a hyphen — including the width reservation, so the hyphen that may be needed
is never the thing that does not fit. When the document asks for automatic hyphenation
(`w:autoHyphenation`), words break at the points a Liang pattern set allows, chosen per run by
its `w:lang` — the whole tag first, then the primary subtag, so one set under `en` serves
`en-US` and `en-GB` alike. The library ships no patterns, because the standard files — TeX's
`hyphen.tex`, the `hyph-*.dic` dictionaries LibreOffice uses — carry licences of their own;
load one into `HyphenationPatterns.Parse` (both the TeX form and the one-per-line dictionary
form are read, exceptions included) and register it:

```csharp
var options = new PdfExportOptions();
options.HyphenationPatterns["en"] = HyphenationPatterns.Load("hyph-en-us.dic");
document.SaveAsPdf("report.pdf", options);
```

`w:suppressAutoHyphens` exempts a paragraph and `w:doNotHyphenateCaps` exempts words in
capitals, both honoured. A language no set covers wraps whole and is named once in the
diagnostics. The hyphenation zone and `w:consecutiveHyphenLimit` are not honoured: the zone
trades raggedness against hyphens in ways that differ by justification, and neither changes
what a break means, only how often one is taken. A document that sets either is told so.

**Characters.** Bold and italic through the font, plus colour, underline in every style the
format defines, single and double strikethrough, highlighting, character shading, superscript
and subscript, capitals and small capitals, character spacing and horizontal scaling. Hidden
text is left out unless `IncludeHiddenText` says otherwise, and text deleted under revision
tracking is never printed.

A shading pattern paints the mixture of its two colours. For the percentages (`pct25`) that is
exactly what Word prints. Stripes and grids keep the average tone they have in Word and lose their
lines, which is said.

**Tabs.** Left, centre, right, decimal and bar stops, the implicit stop a hanging indent
creates, the default grid from `w:defaultTabStop`, and dot, hyphen and rule leaders. A positional
tab (`w:ptab`), which is how Word's own header gallery sets a title in the middle and a page number
at the edge, goes to the start, the middle or the end of the text area or of the indents, whatever
stops the paragraph has. When the text is already past that point it goes there on the next line.

**Lists.** Counters per list instance and level, with start overrides, restart rules and the
`%1` templates that print the levels above. Bullets are drawn in the font the level names — and
only the bullet is, which is why the text beside it stays in the body font.

**Tables.** Column widths from the grid, from the table's preferred width, from cell
preferences, or measured from the content when the table brought no grid at all. Horizontal and
vertical merges, cell padding, shading, vertical alignment and the border conflicts between
neighbours. Header rows repeat at the top of every page; a row that will not fit moves whole or
is broken, depending on whether it allows it. Tables nest. Named table styles and their conditional
first/last-row, first/last-column and banded regions are resolved into the table, row and cell
formats used by layout, not only into the text inside the cells.

**Sections.** Page size, orientation, margins and gutter per section; next-page, even-page,
odd-page, next-column and continuous starts; page numbering that restarts and counts in the scheme
the section chose. With `w:mirrorMargins` the side margins trade places on even pages.

A continuous section shares its first page with the section before it, and the page stays the way it
was opened: its header, its number, its top and its foot. The newcomer brings only its columns and
its side margins, and everything else from the next page on; numbers that start again count the
shared page as the first. Printed on other paper, it starts on a page of its own whatever it asks
for. Where an odd or an even page has to be reached, the page left empty has no header and
`SECTIONPAGES` does not count it — and none is left when the numbers start again there, because
Word takes the next number of the right kind instead.

The `w:type` of a `sectPr` is about the section that `sectPr` closes, like everything else in it: it
says how that section starts, not the one after. An empty paragraph that is there only to carry a
`sectPr` stays in the model, marked as such, and PDF pagination does not charge its mark as an
extra body line. Saved `w:lastRenderedPageBreak` hints are honoured by default,
including hints inside table cells where the whole row moves. Set
`PdfExportOptions.HonorLastRenderedPageBreaks = false` after substantial editing when reflow is
preferred over matching the pagination of the last Word render.

**Headers and footers.** They are laid out by the same steps as the body, so whatever a paragraph
can carry there it can carry here: tables, lists, pictures, text boxes, fields, links. There is one
for the first page, one for even pages and one for the rest, and each of the three is linked to the
section before by itself. A page that asks for a first or an even header nobody defined has none; it
does not fall back on the ordinary one. A header taller than the top margin pushes the body down on
the pages that show it, and an object floating in it is wrapped by the text of the header and of the
body alike. The whole layer lies under the body, and its lists start again on every page.

Between two paragraphs of a header, a note or a text box the larger of the two spacings counts, not
the sum. Contextual spacing drops the share of the paragraph that asks for it, and the space after
the upper one still comes off the space before the lower.

**Columns.** Text fills the first column to the bottom, then the next, then the next page.
Equal columns split by count and gap; explicit ones sit at the widths the section states. A
column break moves to the top of the next column — in a one-column section that is the next
page, which is what Word does with it too. The separator, when asked for, is ruled down the
middle of each gap for the height the content reached. Footnotes stay full-width under the
columns, and headers and footers never column at all. Between columns of unequal width a
paragraph moves whole, because its lines were measured against the column it started in.

A continuous section stacks a new band of columns below the old one on the same page, and
balances the section it ends (ISO/IEC 29500-1 §17.18.5): the placement — never the measuring,
so no counter moves — is rewound to the top of the band and played again against an even share
of the content's height. A section that spilled past one page, or that carries footnotes or a
table, keeps the columns it filled, which is never wrong, only uneven.

**Notes.** A footnote prints a superscript mark in the text and its body at the foot of the page
that mark landed on, under a rule. That is circular — the room left for the text depends on how
much the notes took, and which notes those are depends on how much text fitted — so the page is
filled a line at a time, and a line that owes a note has to find room for the note as well as for
itself. One that cannot takes its note to the next page. Endnotes are collected after everything
else. Numbering follows `w:footnotePr` and `w:endnotePr`, from the settings part or from a section
that overrides it: the scheme, the number to start at, and whether the count restarts each section.

**Equations.** An `m:oMath` is laid out in two dimensions against the same font metrics as the
text around it: a fraction stacks its numerator over a ruled bar, a script sits at the corner of
its base at two-thirds of the size, a radical grows its sign to cover the radicand and draws a
vinculum over it,
brackets grow to the height of what they hold, a matrix and an array line up in a grid, and a
sum carries its limits over and under while an integral carries them at its corners. Letters
lean and digits do not, which is the convention mathematics has always used and what a run's
`m:sty` or `m:nor` overrides. A phantom takes up its room without being drawn. A display
paragraph holding several equations stacks them.

A mathematical font carries stretchy variants of every bracket and a table of how far to raise
each script; none of that can be assumed of the fonts a document names, so a bracket that has to
grow is drawn at a larger size and the offsets are the proportions Word uses.

**Charts.** A chart is drawn from the numbers the document cached for it: bars, lines, filled areas
and scatters (with point markers) against a value axis ruled and labelled at round numbers, radar
spider-web polygons with radial axes, and pies and doughnuts as
wedges, in the accent colours Office uses, with the title over the plot and a legend under it.
Every other kind keeps its space and says in the diagnostics that it was not drawn — a surface
plot drawn as a bar chart would be worse than nothing. The chart part's own styling is not drawn,
and a chart that brings some says so: colours, depth, bars that lie down and several kinds in one
plot as `chart-style`; data labels, axis titles, trend lines, error bars and a data table as
`chart-details`. Column charts distinguish clustered, stacked and percentage-stacked groups.
Missing values keep their category positions. Bubble charts use the cached size of each point.
Extended charts (ChartEx) require a supported fallback image. A successful workbook update
does not create a new fallback image.

**Fields.** `PAGE`, `NUMPAGES`, `SECTIONPAGES` and `PAGEREF` use the export's pagination.
Heading-based tables of contents are built before measuring the body. The temporary entries
and bookmarks are discarded after export. Set `PdfExportOptions.UpdateTableOfContents` to
`false` to keep the saved entries while updating their page numbers. To save the entries to
DOCX, use [UpdateTableOfContents](fields.md#a-table-of-contents-with-page-numbers).
Other fields print their saved result. Instructions never print, those of a field nested in another
field's instruction included. A `PAGE`, `NUMPAGES` or `SECTIONPAGES` nobody has computed yet is
computed; any other field without a result leaves nothing on the page and is reported by name, such
as `field-ref`. A missing `PAGEREF` target
prints Word's error and produces a diagnostic. The `\p` form ("above", "below") keeps its cache.
`PdfExportOptions.UpdatePageFields` turns all of this off, printing every cache as Word left
it. A blind first estimate of a `PAGEREF` triggers the same single recomposition an unstable
`NUMPAGES` does, so the widths the lines were measured with match what is printed.

**Links.** A link out of the document becomes a URI annotation. A link wrapping across several
lines uses one annotation per page with a quadrilateral for each visual segment, rather than
duplicating the link in the review/accessibility structure. A link to a bookmark becomes a
destination pointing at the place the bookmark landed, resolved after pagination; one whose
bookmark is nowhere is left inert rather than pointed at the wrong page. Links in headers and
footers work on every page, except in a tagged document: there an annotation has to belong to the
structure, and a header has no place in it.

**Pictures.** JPEG and PNG are embedded without being re-encoded. A bitmap, a GIF or a TIFF is
decoded and written back out deflated, which loses nothing but is no longer the bytes the
document held, so it is named in the diagnostics as `ImageTranscoded`. A metafile is not drawn —
that would need a graphics device this converter does not have — but the very common metafile
that wraps a bitmap rather than drawing anything has the bitmap taken out of it and embedded;
one that really draws is reported and its space left blank. Inline pictures take room on
the line; floating ones are placed against the page, the margin or their paragraph, at the offset
or the edge their anchor names. The anchor is read from either of the two ways a document can
state it, so a file converted out of `.doc` positions its pictures as exactly as one Word saved.

| Format | What happens |
| --- | --- |
| JPEG, PNG | Embedded untouched, compression and palette intact |
| BMP | Decoded: 1 to 32 bits, palette, bit fields, both run-length encodings, either way up |
| GIF | First frame decoded, its interlace undone and its transparent index kept as a mask |
| TIFF | First image decoded: uncompressed, LZW, PackBits and deflate, in grey, palette or RGB |
| EMF, WMF | The bitmap inside is taken out; a metafile that draws is reported, not approximated |
| Anything else | Reported as `ImageSkipped` |

**Wrapping.** Text keeps out of a floating object, grown by the clearances the anchor asks for.
Square wrapping narrows the lines beside the object; tight and through wrapping follow the
object's own wrapping polygon (`wp:wrapPolygon`), each line fitted against the polygon's extent
at its own height — which is why text steps in under a slanted edge. Text allowed on both sides
of a float runs down both: the line continues on the far side of the object at the same height,
each side aligned and justified on its own. Top-and-bottom wrapping empties the whole band and
the text continues below. A paragraph is measured a second time once the composer knows
something floats over the spot it starts at — and only measured, never recounted: its list
marker and its footnotes are replayed from the first measurement, so nothing is numbered twice.

**Vertical text.** A table cell whose text flows `tbRl` or `btLr` turns its words on their side:
the lines run along the cell's height — which the row grows to fit — and stack across its
width. A text box does the same under `bodyPr@vert`. What stacks past the width is cut off at
the edge, and the cut is said in the diagnostics.

**Right-to-left.** A `w:bidi` paragraph is laid out from the right: text travels the pipeline
in logical order and is broken into lines that way, and only a finished line is rearranged into
visual order — Hebrew and Arabic runs reversed with their brackets mirrored, Latin and numbers
keeping their own direction inside them. Arabic is joined into its letterforms — initial,
medial, final, and the lam-alef ligature — using the Unicode presentation forms, so any font
that carries Arabic carries them. A right-to-left run takes the complex-script font, weight and
size the format names for it, and a `bidiVisual` table draws its first column at its right edge.
Naming only `FontAscii` on right-to-left text therefore changes nothing: the theme's complex-script
slot still answers, which is Arial by default, and a server that stands Liberation Sans in for Arial
has no Arabic in it. Set `FontComplexScript` as well.
The whole line is mirrored, not only its words: tab stops count from the right edge, and the left
and the right indent change sides.

**Text boxes.** A shape with words in it is drawn from the geometry the model reads off its
markup: the fill, the frame, and the content — paragraphs and tables alike — laid out against
the box's own width, behind the `wps:bodyPr` insets (or Word's usual defaults when they are
omitted). Generated zero-inset fixed-layout boxes therefore use their whole frame instead of
being measured against an invented margin. An inline box stands on the baseline and takes
room on its line; a floating one is placed by its anchor and the text wraps round it like round
a picture. Boxes nest. The words stand at the top, in the middle or at the foot of the box, as
`bodyPr@anchor` says. A box is a small page that never turns: content taller than it is cut off
at its bottom edge, and the cut is said in the diagnostics — as is a shape whose markup states
no size, which cannot be drawn at all.

A group is drawn member by member, each where the group's own coordinates put it: boxes with words,
rectangles, lines and pictures, and groups inside groups. A gradient is painted in its first colour.

WordprocessingShape straight connectors, including the modern branch of a legacy VML fallback,
are read as line primitives rather than opaque raw markup. Generated fixed-layout text boxes and
lines use Word-compatible anchored DrawingML, so they survive a save/load round trip and render in
desktop Word as well as in Quillwright.Pdf.

## Interactive comments

An ordinary PDF export matches printing and omits review balloons, reporting one `ContentSkipped`
warning. Opt in when the PDF is meant to remain a review document:

```csharp
var options = new PdfExportOptions { IncludeComments = true };
document.SaveAsPdf("review.pdf", options);
```

Each top-level Word comment becomes a sticky-note annotation at its laid-out comment reference.
The body, author, UTC date and durable id are retained; Word replies become PDF replies, and the
`done` flag is retained on each individual message as an ordinary informational reply. Word does
not record who resolved a message or when, while ISO 32000-1 §12.5.6.3 requires the `/T` entry of
a `/State` reply to identify that user. The exporter therefore does not fabricate a resolver or
write an anonymous machine-readable `Completed` state: the informational reply has no author,
timestamp, `/State` or `/StateModel`, and a `comment-resolved-state` diagnostic reports the loss.
A top-level intelligent-placeholder follow-up is labelled `Follow-up` instead of exposing the
producer prompt that [MS-DOCX] says to ignore.

The icon is interactive viewer content, not page text, so it has zero layout metrics and does not
change wrapping, empty-line height or pagination. Its bidi direction follows the logical run whose
range ends there. A model comment with no printable anchor is skipped with a `comment-anchors`
diagnostic; a reference whose comment body is missing uses `comment-references`.
References inside repeated header/footer furniture or rotated text are not duplicated onto pages;
their model messages remain un-emitted and are reported by the same `comment-anchors` diagnostic.

When `Tagged` is also enabled, every note, reply and review-state annotation is owned by an `Annot`
structure element through the full `OBJR`/`StructParent`/`ParentTree` chain. The `Annot` is inserted
in `/K` where the zero-width comment reference occurs, between the marked-content sequences before
and after it; this preserves assistive reading order rather than merely linking the object in both
directions. Hyperlinks likewise use a `Link` element that owns both their marked text and their link
annotation. This is built before any caller declares PDF/UA; pop-up helper annotations are
intentionally excluded, as ISO 14289 does not treat them as page content.

## Tagged PDF

`PdfExportOptions.Tagged` builds a structure tree as the pages are drawn:

| Word | PDF |
| --- | --- |
| Paragraph | `P` |
| Outline level 1–9 | `H1` to `H6` |
| List item | `L` > `LI` > `LBody` |
| Table | `Table` > `TR` > `TH` or `TD` |
| Picture | `Figure`, with the description as `/Alt` |

Header cells are given a column scope. Interactive comments use `Annot`; hyperlinks use `Link`.
Headers, footers, shading, rules and borders are marked as artifacts, so every mark on the page
either belongs to the tree or says that it belongs to nobody. The document language comes from
`PdfExportOptions.Language`, the document properties or the default run formatting, and a tagged
document with a title asks readers to show it.

A document built this way passes Inkwright's PDF/UA-1 validator without violations, but the
converter does not claim conformance on its own: alt text, reading order and colour contrast are
the author's to get right. Claim it explicitly when you have checked:

```csharp
PdfUaProfile.Declare(pdf, PdfUaConformance.Ua1, title);
```

## What the diagnostics say

Every warning carries a `Subject` that does not change with the wording of its message, so a
policy or a log filter can rely on it. Each subject is reported once per document.

| Kind | Subject | What it is about |
| --- | --- | --- |
| `FontSubstituted` | the family | Another face was drawn |
| `ImageSkipped`, `ImageTranscoded` | the part or the type | See [the formats](#what-is-laid-out) |
| `ContentSkipped` | `page-borders`, `line-numbers`, `chapter-numbers` | Page setup that prints |
| | `text-borders`, `emphasis-marks` | Decoration of a run |
| | the font | Characters of the text in that font that no available font has |
| | `field-<name>`, `toc` | A field nobody has computed |
| | `shapes`, `shape-fill`, `shape-outline`, `arrowheads`, `group-objects` | Parts of a drawing, or one without a size |
| | the kind of the chart, or `chart`; `chart-details` | A chart that cannot be drawn; labels and lines left off one that can |
| | `vertical-table`, `vertical-objects`, `vertical-decoration` | Text turned on its side: tables, floats and boxes in it, its shading and borders |
| | `nesting`, `cell-block`, `raw`, `raw-block`, `inline-content` | Content the renderer does not know, or tables nested too deep |
| | `comments`, `comment-anchors`, `comment-references`, `comment-resolved-state` | See [interactive comments](#interactive-comments) |
| `LayoutApproximated` | `section-alignment`, `gutter`, `column-order`, `document-grid`, `vertical-section` | Page setup that moves the text |
| | `column-balance`, `column-widths` | Columns left uneven, or lines that do not fit the next column |
| | `drop-cap`, `frames`, `mirror-indents`, `text-alignment` | Placing of a paragraph |
| | `fit-text`, `east-asian-layout`, `text-effects`, `wavy-underline`, `shading-pattern` | Look of a run |
| | the language, `hyphenation-limits` | Words that wrapped whole, limits not kept |
| | `floating-tables`, `deleted-rows`, `legacy-merge`, `cell-spacing`, `vertical-flow` | Tables |
| | `drawing-rotation`, `drawing-flip`, `picture-crop`, `shape-geometry`, `drawing-effects` | Drawings |
| | `chart-style`, `chart` | A chart drawn in a plainer way, or where it is anchored rather than where it floats |
| | `wrap-tight`, `wrap-through`, `wrap-inside`, `wrap-carried` | Text round a float |
| | `row-height`, `line-height`, `shape-overflow`, `vertical-overflow` | Content larger than its room |
| | `note-restart`, `endnote-position` | Notes |

`document-grid` is common in documents that come from an East Asian edition of Word: their lines are
snapped to a grid there and spaced by the font here.

## What is not laid out

The renderer expands content controls and selected compatibility branches in ordinary
and rotated table cells. Unsupported cell blocks and tables beyond the nesting limit
raise `ContentSkipped`. The update prompt created by `AppendTableOfContents()` also
counts as an omission until the field has entries. With `RefuseWhen = PdfExportRefusal.Omissions`
these cases stop export before a file is written.

Everything here is reported under one of the subjects above rather than being approximated into
something that looks right and is not. The two exceptions say so where they stand.

- **Wrapping through an outline's hollows.** Through wrapping keeps text out of the polygon's
  full extent at each height, as tight wrapping does, rather than letting it into concavities.
- **A tight wrap without a polygon** — the VML branch carries none — keeps clear of the
  object's rectangle instead.
- **Wrapping inside table cells.** A float anchored in a cell is drawn where it belongs, but the
  cell's text does not flow round it.
- **A wrapped paragraph carried to another page.** The lines keep the widths they were measured
  with beside floats that stayed behind, which errs towards narrower, never wider.
- **Balancing a section that spilled past one page**, or one carrying footnotes or a table: it
  keeps the columns it filled. One that shares its columns with a section started in the next column
  is not balanced either, but that is what Word does with it.
- **Notes numbered afresh on every page**, which is circular in a way the rest is not: the number
  is measured before the page it lands on is known. Such notes are numbered straight through.
- **Endnotes collected per section.** They are collected at the end of the document instead.
- **Splitting a single note across pages.** A note moves whole; one taller than a page of its own
  runs past the margin.
- **A note first referenced inside a table row** reserves its room for the whole row rather than
  for the part of the row that fits, so a split row leaves a little more space than it needed. This
  is not reported, since nothing on the page is missing or out of place.
- **Content taller than its text box.** The box does not grow; the content is cut off at its
  bottom edge, the way Word cuts it when the box is not allowed to grow.
- **Shapes whose markup states no size**, and shapes of any outline but a rectangle or a line: an
  ellipse with words in it is drawn as the rectangle round it. A shape without words that stands
  outside a group is not drawn at all.
- **The turning, mirroring and cropping of pictures and shapes**, and their shadows and glows.
- **Borders round the page, round a run of text, and line numbers in the margin.**
- **Paragraphs in frames and drop caps**, which stay in the text, and tables that float, which stay
  where they are anchored.
- **The document grid** of East Asian documents.
- **A chart of a kind that cannot be drawn from cached values** — surface and
  stock — and every chart's own styling: its fills, its gradients, its data labels.
- **A floating chart**, which is drawn where it is anchored rather than where it floats.
- **SmartArt.**
- **Metafiles that draw rather than wrap a bitmap.** Lines, curves and text in an EMF or a WMF
  would need a graphics device to execute; only an embedded bitmap is recovered.
- **The fax encodings and JPEG-in-TIFF**, and a TIFF whose planes are stored one after another
  rather than interleaved.
- **The stylistic shaping a font's own substitution table carries.** Arabic joins through the
  Unicode presentation forms — the classical shapes — rather than through `GSUB`, so a font's
  stylistic alternates stay unused, and a font without the presentation forms shows the
  unjoined letters. Neither is reported: the letters are all there.
- **Rotated East Asian flows** (`tbRlV`, `tbLrV`, `lrTbV`) and whole vertical sections are laid
  out the ordinary way; tables inside turned cells are not drawn.

## Costs

BenchmarkDotNet 0.15.8, .NET 10, Windows Server 2022, Intel Core i7-8700; three warmup and ten
measured iterations.

| | Pages | Mean | Allocated |
| --- | ---: | ---: | ---: |
| Justified prose, 2 000 paragraphs | 80 | 188 ms | 96.8 MB |
| The same, tagged | 80 | 197 ms | 103.6 MB |
| A table of 500 rows by 4 columns | 10 | 66 ms | 34.7 MB |

That is a little over two milliseconds a page, and tagging costs about five per cent. The
allocation is measurement rather than output: every line is measured against real font metrics,
and a paragraph is measured once however many pages it ends up spanning.

```bash
dotnet run -c Release --project benchmarks/Quillwright.Benchmarks -- --filter *PdfBenchmarks*
```

## How it is put together

Rendering is two passes over a seam. Composition walks the model, measures it and decides what
lands where; rendering turns that decision into content streams. Keeping them apart is what lets
a page be thrown away and laid out again, which is what a document with a `NUMPAGES` field needs:
the count of pages is not known until the pages exist, so the document is composed, counted, and
composed once more if the count it assumed while measuring turned out to be a different width.

```
InlineWalker      a paragraph → what actually prints, fields and tracked deletions resolved
LineBreaker       those pieces → lines, with tabs settled, kept out of whatever floats over them
ParagraphLayouter lines → heights, indents, alignment, the spacing around the paragraph
TableLayouter     a table → column widths, cell content, row heights
PageComposer      measured blocks → columns and pages, honouring breaks, keeps and widow control
PageRenderer      pages → content streams, annotations and the structure tree
Losses            what a document asks for and the steps above do not do, in one place
```

A property the renderer learns to honour leaves `Losses` in the same change; one that is read and
then ignored has to enter it, or `RefuseWhen` starts to lie.

Everything above the composer works in points with the origin at the top-left corner, the way
Word thinks. The flip to PDF's bottom-left origin happens in one place, `PageGeometry.ToPdfY`.
