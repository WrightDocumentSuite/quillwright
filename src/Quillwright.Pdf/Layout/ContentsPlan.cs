using System.Globalization;
using System.Text;
using Quillwright.Model;
using Quillwright.Primitives;
using Quillwright.Styles;
using Counter = Quillwright.Rendering.NumberingCounter;

namespace Quillwright.Pdf.Layout;

/// <summary>
/// Projects the TOC before measuring the first page. Export uses these detached paragraphs
/// directly. Only an explicit update commits them, once every page reference has a destination.
/// </summary>
internal sealed class ContentsPlan
{
    private readonly List<ContentsField> _fields = [];
    private readonly Dictionary<Paragraph, IReadOnlyList<Paragraph>> _replacement = [];
    private readonly Dictionary<Paragraph, BookmarkStart> _created = [];
    private readonly List<(Paragraph Entry, string Anchor)> _references = [];
    private readonly HashSet<string> _names = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<int> _ids = [];
    private readonly Dictionary<string, int> _missingStyles = new(StringComparer.OrdinalIgnoreCase);
    private int _next = 1;

    public int Count => _fields.Sum(f => f.EmptyResult ? 0 : f.Entries.Count);

    public bool HasUpdates => _replacement.Count != 0;

    public ContentsPlan(WordDocument document, bool enabled)
    {
        if (!enabled)
            return;
        foreach (Section section in document.Sections)
            _fields.AddRange(ContentsField.Find(section, section.Blocks));
        if (_fields.Count == 0)
            return;

        foreach (BlockContainer container in document.AllContainers)
        {
            foreach (Paragraph p in container.Blocks.Paragraphs)
            {
                foreach ((_, InlineMark mark) in p.Marks)
                {
                    if (mark is BookmarkStart start)
                    {
                        _names.Add(start.Name);
                        _ids.Add(start.Id);
                    }
                    else if (mark is BookmarkEnd end)
                        _ids.Add(end.Id);
                }
            }
        }

        HashSet<Paragraph> old = [.. _fields.SelectMany(f => f.Original)];
        var numbering = new Counter(document.Numbering);
        var following = _fields.Where(f => f.Following is not null).ToDictionary(f => f.Original[^1], f => f.Following!);
        foreach (Paragraph source in document.Paragraphs)
        {
            Paragraph paragraph = following.GetValueOrDefault(source, source);
            if (old.Contains(paragraph))
                continue;
            ParagraphFormat format = document.Resolver.ResolveParagraphFormat(paragraph);
            string? label = numbering.Next(format)?.Text;
            string? id = paragraph.Format.StyleId;
            string? name = document.Styles.Find(id)?.Name;
            if (string.Equals(id, "TOCHeading", StringComparison.OrdinalIgnoreCase))
                continue;
            string? anchor = null;
            foreach (ContentsField field in _fields)
            {
                if (field.Level(id, name, format) is not { } level)
                    continue;
                string title = Title(document, paragraph);
                if (title.Length == 0)
                    continue;
                if (id is not null && document.Styles.Find(id) is null && ContentsField.HeadingLevel(id) is { } depth)
                    _missingStyles[id] = depth;
                if (!string.IsNullOrWhiteSpace(label))
                    title = label.Trim() + " " + title;
                if (field.ShowPage(level) || field.Instruction.Has("h"))
                    anchor ??= Anchor(paragraph);
                field.Entries.Add(Entry(document, field, title, level, anchor));
            }
        }

        foreach (ContentsField field in _fields)
        {
            if (field.Entries.Count == 0)
            {
                // When the last heading was deleted, an earlier generated list would
                // otherwise survive with dangling page references. Leave hand-built
                // caches alone when there is no evidence of a previous generation.
                if (!field.Original.Any(p => p.Fields().Any(f =>
                    f.Instruction.StartsWith("PAGEREF _TocQ", StringComparison.Ordinal))))
                    continue;
                field.EmptyResult = true;
                field.Entries.Add(new Paragraph().AppendField(field.Instruction.Raw, "No table of contents entries found."));
            }
            Paragraph last = field.Entries[^1];
            if (!field.EmptyResult)
                last.AppendObject(new FieldCharacter { Kind = FieldCharKind.End });
            if (field.Following is null)
            {
                last.SectionBreak = field.Original[^1].SectionBreak;
                last.IsSectionBreakCarrier = field.Original[^1].IsSectionBreakCarrier;
            }
            foreach (Paragraph paragraph in field.Original)
                _replacement.Add(paragraph, paragraph == field.Original[0] ? field.Entries :
                    paragraph == field.Original[^1] && field.Following is not null ? [field.Following] : []);
        }
    }

    private static string Title(WordDocument document, Paragraph paragraph)
    {
        var text = new StringBuilder();
        bool space = false;
        foreach (Run run in paragraph.Runs)
        {
            if (run.Kind != RunKind.Text || document.Resolver.ResolveRunFormat(run).Hidden == true)
                continue;
            for (int i = 0; i < run.Length; i++)
            {
                char c = run.Span[i];
                if (c == InlineObject.Placeholder)
                {
                    if (paragraph.ObjectAt(run.Start + i) is Break)
                        space = text.Length > 0;
                    continue;
                }
                if (char.IsWhiteSpace(c))
                {
                    space = text.Length > 0;
                    continue;
                }
                if (space)
                    text.Append(' ');
                space = false;
                text.Append(c);
            }
        }
        return text.ToString();
    }

    private string Anchor(Paragraph paragraph)
    {
        foreach ((int offset, InlineMark mark) in paragraph.Marks)
        {
            if (offset == 0 && mark is BookmarkStart existing && existing.Name.StartsWith("_Toc", StringComparison.Ordinal))
                return existing.Name;
        }

        while (_ids.Contains(_next) || _names.Contains("_TocQ" + _next.ToString(CultureInfo.InvariantCulture)))
            _next++;
        string name = "_TocQ" + _next.ToString(CultureInfo.InvariantCulture);
        _created.Add(paragraph, new BookmarkStart { Name = name, Id = _next++ });
        return name;
    }

    private Paragraph Entry(WordDocument document, ContentsField field, string title, int level, string? anchor)
    {
        string style = "TOC" + level.ToString(CultureInfo.InvariantCulture);
        SectionProperties section = field.Section.Properties;
        int columns = Math.Max(1, section.Columns.Count);
        double width = (section.ContentWidth.Points - (columns - 1) * section.Columns.Space.Points) / columns;
        var paragraph = new Paragraph { Format = new ParagraphFormat { StyleId = style } };
        ParagraphFormat existing = document.Resolver.ResolveParagraphFormat(paragraph);
        if (field.ShowPage(level) && !field.Instruction.Has("p") && !existing.Tabs.Any(t => t.Alignment == TabAlignment.Right))
        {
            var stop = new TabStop(Length.FromPoints(Math.Max(1, width)), TabAlignment.Right, TabLeader.Dot);
            paragraph.Format = paragraph.Format with { Tabs = new EquatableArray<TabStop>([stop]) };
        }
        if (existing.IndentLeft is null && level > 1)
            paragraph.Format = paragraph.Format with { IndentLeft = Length.FromPoints(12 * (level - 1)) };

        FieldInstruction code = field.Instruction;
        if (field.Entries.Count == 0)
        {
            paragraph.Format = paragraph.Format with { PageBreakBefore = field.Original[0].Format.PageBreakBefore };
            paragraph.AppendObject(new FieldCharacter { Kind = FieldCharKind.Begin });
            paragraph.AppendRunText(" " + code.Raw + " ", RunFormat.Default, RunKind.FieldInstruction, null);
            paragraph.AppendObject(new FieldCharacter { Kind = FieldCharKind.Separate });
        }
        int start = paragraph.TextLength;
        paragraph.AppendText(title);
        if (field.ShowPage(level))
        {
            paragraph.AppendText(code.Argument("p") ?? "\t");
            paragraph.AppendField("PAGEREF " + anchor + (code.Has("h") ? " \\h" : ""), "1");
            _references.Add((paragraph, anchor!));
        }
        if (code.Has("h"))
            paragraph.AddRange(new Hyperlink { Anchor = anchor }, start, paragraph.TextLength - start);
        return paragraph;
    }

    public bool Replaces(Paragraph paragraph) => _replacement.ContainsKey(paragraph);

    public string? Target(Paragraph paragraph) => _created.GetValueOrDefault(paragraph)?.Name;

    public IEnumerable<Block> Project(IEnumerable<Block> blocks)
    {
        foreach (Block block in blocks)
        {
            if (block is Paragraph paragraph && _replacement.TryGetValue(paragraph, out var entries))
            {
                foreach (Paragraph entry in entries)
                    yield return entry;
            }
            else
                yield return block;
        }
    }

    public void Commit(WordDocument document, Func<string, string> number)
    {
        foreach ((Paragraph entry, string anchor) in _references)
            entry.Fields().Single(f => f.Name == "PAGEREF").SetResult(number(anchor));

        // A bare pStyle reference is ignored by Word on F9. Supply the missing outline
        // semantics without changing the metrics used during the preceding pagination.
        foreach ((string id, int depth) in _missingStyles)
            document.Styles.Add(new Style(id, StyleKind.Paragraph)
            {
                Name = "heading " + depth.ToString(CultureInfo.InvariantCulture),
                ParagraphFormat = new ParagraphFormat { OutlineLevel = depth - 1 },
            });

        foreach ((Paragraph heading, BookmarkStart mark) in _created)
        {
            heading.AddMark(mark, 0);
            heading.AddMark(new BookmarkEnd { Id = mark.Id }, heading.TextLength);
        }
        foreach (ContentsField field in _fields)
        {
            if (field.Entries.Count == 0)
                continue;
            BlockCollection blocks = field.Original[0].Parent!.Blocks;
            int index = blocks.IndexOf(field.Original[0]);
            foreach (Paragraph original in field.Original)
                blocks.RemoveAt(index);
            foreach (Paragraph entry in field.Entries)
            {
                if (entry.Format.StyleId is { } style)
                    _ = document.Styles.GetOrAdd(style);
                blocks.Insert(index++, entry);
            }
            if (field.Following is not null)
                blocks.Insert(index, field.Following);
        }
    }
}
