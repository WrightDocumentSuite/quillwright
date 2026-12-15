using Quillwright.Diagnostics;
using Quillwright.Model;

namespace Quillwright.Editing;

/// <summary>How a comparison is attributed and bounded.</summary>
public sealed record DocumentCompareOptions
{
    /// <summary>The options used when a caller passes none.</summary>
    public static DocumentCompareOptions Default { get; } = new();

    /// <summary>Who the recorded differences are attributed to.</summary>
    public string Author { get; init; } = "Quillwright";

    /// <summary>When they are recorded as having been made; the moment of comparing when unset.</summary>
    public DateTimeOffset? Date { get; init; }
}

/// <summary>What a comparison produced.</summary>
public sealed class ComparisonResult
{
    internal ComparisonResult(WordDocument document, IReadOnlyList<DocumentWarning> warnings, int insertions, int deletions)
    {
        Document = document;
        Warnings = warnings;
        Insertions = insertions;
        Deletions = deletions;
    }

    /// <summary>
    /// The original with the differences recorded over it as tracked changes: accepting them
    /// all yields the revised text, rejecting them all the original.
    /// </summary>
    public WordDocument Document { get; }

    /// <summary>What could not be carried from either input, one warning per thing.</summary>
    public IReadOnlyList<DocumentWarning> Warnings { get; }

    /// <summary>How many insertions were recorded.</summary>
    public int Insertions { get; }

    /// <summary>How many deletions were recorded.</summary>
    public int Deletions { get; }

    /// <summary>Whether the two documents read the same.</summary>
    public bool AreIdentical => Insertions == 0 && Deletions == 0;
}

/// <summary>
/// Compares two documents and produces a third: the original, with every difference recorded
/// as a tracked change — the blackline a lawyer calls a redline and Word calls Compare.
/// </summary>
/// <remarks>
/// <para>
/// The differences go through the same recording machinery an author's own tracked edits go
/// through, so what comes out is ordinary revisions: <c>w:ins</c> over what the revised
/// document added, the original text held in place under <c>w:del</c> where it removed, and
/// paragraph marks recorded so that accepting a deleted paragraph really joins its
/// neighbours. Blocks are aligned first; a changed paragraph is then diffed word by word.
/// </para>
/// <para>
/// The comparison is of content, not of appearance: text that reads the same is left alone
/// even where its formatting differs, and the original's section setup — page size, headers —
/// is kept as it is. A table that changed in any way is recorded whole, as a removal and an
/// insertion. Content that leans on the source package of either input — a chart, an OLE
/// object — cannot cross, and is named in the warnings exactly as
/// <see cref="WordDocument.Append"/> names it.
/// </para>
/// </remarks>
public static class DocumentComparer
{
    /// <summary>Compares two documents.</summary>
    /// <param name="original">The document the changes read as departures from.</param>
    /// <param name="revised">The document the changes lead to.</param>
    /// <param name="options">How the differences are attributed, or <see langword="null"/> for the defaults.</param>
    public static ComparisonResult Compare(
        WordDocument original, WordDocument revised, DocumentCompareOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(original);
        ArgumentNullException.ThrowIfNull(revised);

        DocumentCompareOptions settings = options ?? DocumentCompareOptions.Default;
        var warnings = new List<DocumentWarning>();

        WordDocument result = CopyOf(original, warnings);
        var importer = DocumentMerger.For(result, revised);

        int insertions = 0;
        int deletions = 0;
        using (RevisionTracking session = result.TrackChanges(settings.Author, settings.Date ?? DateTimeOffset.UtcNow))
        {
            var walker = new Comparison(result, revised, importer, session);
            walker.Run();
            insertions = walker.Insertions;
            deletions = walker.Deletions;
        }

        warnings.AddRange(importer.Warnings);
        return new ComparisonResult(result, warnings, insertions, deletions);
    }

    /// <summary>An independent copy of a document, made with the same machinery appending uses.</summary>
    private static WordDocument CopyOf(WordDocument original, List<DocumentWarning> warnings)
    {
        WordDocument copy = WordDocument.Create();
        warnings.AddRange(DocumentMerger.Append(copy, original, new DocumentAppendOptions { KeepSections = true }));
        copy.Sections.Remove(copy.Sections[0]);
        return copy;
    }

    private sealed class Comparison(
        WordDocument result, WordDocument revised, DocumentMerger importer, RevisionTracking session)
    {
        /// <summary>Beyond this many cells, the dynamic program gives way to replace-whole.</summary>
        private const int LargestAlignment = 4_000_000;
        private readonly HashSet<(Note, Note)> _comparedNotes = [];

        public int Insertions { get; private set; }

        public int Deletions { get; private set; }

        public void Run()
        {
            List<(BlockCollection List, Block Block)> left =
                [.. result.Sections.SelectMany(static s => s.Blocks.Select(b => (s.Blocks, b)))];
            List<Block> right = [.. revised.Sections.SelectMany(static s => s.Blocks)];
            CompareBlocks(left, right, result.Sections.Last.Blocks);
        }

        private void CompareContents(BlockCollection before, BlockCollection after) =>
            CompareBlocks([.. before.Select(b => (before, b))], [.. after], before);

        private void CompareBlocks(List<(BlockCollection List, Block Block)> left, List<Block> right, BlockCollection fallback)
        {
            string[] leftKeys = [.. left.Select(static entry => Signature(entry.Block))];
            string[] rightKeys = [.. right.Select(Signature)];

            foreach (Operation op in Align(leftKeys, rightKeys))
            {
                switch (op.Kind)
                {
                    case OperationKind.Match:
                        CompareNotes(left[op.Left].Block, right[op.Right]);
                        break;

                    case OperationKind.Replace:
                        ReplaceBlock(left[op.Left], right[op.Right]);
                        break;

                    case OperationKind.Delete:
                        DeleteBlock(left[op.Left].Block);
                        break;

                    case OperationKind.Insert:
                        {
                            // The insertion lands where the original's flow reaches it: before the
                            // next original block still to come, or at the very end.
                            (BlockCollection list, int index) = op.Before is { } anchor
                                ? (left[anchor].List, left[anchor].List.IndexOf(left[anchor].Block))
                                : (left.Count > 0 ? left[^1].List : fallback, -1);

                            InsertBlock(list, index, right[op.Right]);
                            break;
                        }

                    default:
                        break;
                }
            }
        }

        // A note reference occupies one object character regardless of the text in the note.
        // Pair references in reading order since ids are local to each package.
        private void CompareNotes(Block before, Block after)
        {
            if (result.Footnotes.Count + result.Endnotes.Count == 0)
                return;
            foreach ((NoteReference a, NoteReference b) in References(before).Zip(References(after)))
            {
                if (a.IsEndnote != b.IsEndnote)
                    continue;
                Note? originalNote = (a.IsEndnote ? result.Endnotes : result.Footnotes).FirstOrDefault(n => n.Id == a.Id);
                Note? revisedNote = (b.IsEndnote ? revised.Endnotes : revised.Footnotes).FirstOrDefault(n => n.Id == b.Id);
                if (originalNote != null && revisedNote != null && _comparedNotes.Add((originalNote, revisedNote)))
                    CompareContents(originalNote.Blocks, revisedNote.Blocks);
            }

            static IEnumerable<NoteReference> References(Block block) =>
                WordDocument.EnumerateParagraphs(block).SelectMany(static p => p.Objects)
                    .Select(static a => a.Object).OfType<NoteReference>();
        }

        /// <summary>What a block reads as, for alignment. Blocks that read alike align.</summary>
        private static string Signature(Block block) => block switch
        {
            Paragraph paragraph => "p\0" + paragraph.Text,
            Table table => "t\0" + table.GetText(),
            RawBlock raw => "r\0" + raw.Xml,
            _ => block.GetType().Name + "\0" + block.GetText(),
        };

        private void DeleteBlock(Block block)
        {
            switch (block)
            {
                case BlockContentControl control:
                    control.Change = RevisionRecorder.Control(RevisionKind.Deleted, session);
                    Deletions++;
                    foreach (Block child in control.Blocks.ToArray())
                    {
                        if (child is Paragraph or Table or BlockContentControl)
                            DeleteBlock(child);
                    }
                    break;

                case Paragraph paragraph:
                    paragraph.Delete();
                    Deletions++;
                    break;

                case Table table:
                    foreach (TableRow row in table.Rows)
                    {
                        row.Format = row.Format with
                        {
                            DeletedXml = RevisionRecorder.Mark(Model.RevisionKind.Deleted, session),
                        };

                        foreach (Paragraph paragraph in row.Cells.SelectMany(static c => c.Blocks.Paragraphs))
                            paragraph.Delete();
                    }

                    Deletions++;
                    break;

                default:
                    // A block with no text to hold in place — preserved markup — goes outright.
                    block.Parent?.Blocks.Remove(block);
                    Deletions++;
                    break;
            }
        }

        private void InsertBlock(BlockCollection list, int index, Block source)
        {
            if (importer.CopyBlock(source) is not { } copied)
                return;

            if (index < 0)
                list.Add(copied);
            else
                list.Insert(index, copied);

            MarkInserted(copied);
            // At the end the added break belongs between the two paragraphs. Marking
            // the last pilcrow instead makes Word leave a blank line on rejection.
            if (index < 0 && copied is Paragraph added && list.Count > 1 &&
                list[^2] is Paragraph previous && previous.MarkFormat.MarkRevisionXml is null)
            {
                previous.MarkFormat = previous.MarkFormat with { MarkRevisionXml = added.MarkFormat.MarkRevisionXml };
                added.MarkFormat = added.MarkFormat with { MarkRevisionXml = null };
            }

            Insertions++;
        }

        private void MarkInserted(Block block)
        {
            switch (block)
            {
                case BlockContentControl control:
                    control.Change = RevisionRecorder.Control(RevisionKind.Inserted, session);
                    foreach (Block child in control.Blocks)
                        MarkInserted(child);
                    break;

                case Paragraph paragraph:
                    if (paragraph.TextLength > 0)
                        paragraph.AddRange(session.Create(Model.RevisionKind.Inserted), 0, paragraph.TextLength);
                    paragraph.MarkFormat = paragraph.MarkFormat with
                    {
                        MarkRevisionXml = RevisionRecorder.Mark(Model.RevisionKind.Inserted, session),
                    };
                    break;

                case Table table:
                    foreach (TableRow row in table.Rows)
                    {
                        row.Format = row.Format with
                        {
                            InsertedXml = RevisionRecorder.Mark(Model.RevisionKind.Inserted, session),
                        };

                        foreach (Paragraph paragraph in row.Cells.SelectMany(static c => c.Blocks.Paragraphs))
                            MarkInserted(paragraph);
                    }

                    break;

                default:
                    break;
            }
        }

        /// <summary>Two paragraphs that read differently: the difference, word by word.</summary>
        private void ReplaceBlock((BlockCollection List, Block Block) left, Block right)
        {
            if (left.Block is BlockContentControl before && right is BlockContentControl after)
            {
                CompareContents(before.Blocks, after.Blocks);
                return;
            }

            if (left.Block is not Paragraph original || right is not Paragraph revisedParagraph)
            {
                // Anything but a pair of paragraphs is recorded whole: the old marked removed
                // where it stands, the new marked inserted just after it.
                int index = left.List.IndexOf(left.Block);
                InsertBlock(left.List, index + 1, right);
                DeleteBlock(left.Block);
                return;
            }

            CompareNotes(original, revisedParagraph);
            Token[] leftTokens = Tokenize(original.Text);
            Token[] rightTokens = Tokenize(revisedParagraph.Text);
            string[] leftKeys = [.. leftTokens.Select(t => original.Text.Substring(t.Start, t.Length))];
            string[] rightKeys = [.. rightTokens.Select(t => revisedParagraph.Text.Substring(t.Start, t.Length))];

            // Applied back to front, so each edit leaves the offsets before it untouched.
            List<Operation> ops = [.. Align(leftKeys, rightKeys)];
            int originalEnd = original.TextLength;
            for (int i = ops.Count - 1; i >= 0; i--)
            {
                Operation op = ops[i];

                // A replace is a delete and an insert at the same place; group runs of
                // inserts so the text arrives in one left-to-right sweep.
                switch (op.Kind)
                {
                    case OperationKind.Match:
                        continue;

                    case OperationKind.Delete or OperationKind.Replace:
                        {
                            Token token = leftTokens[op.Left];
                            original.RemoveText(token.Start, token.Length);
                            Deletions++;
                            if (op.Kind == OperationKind.Replace)
                            {
                                InsertTokens(original, token.Start + token.Length, revisedParagraph, rightTokens[op.Right], rightTokens[op.Right]);
                                Insertions++;
                            }

                            continue;
                        }

                    case OperationKind.Insert:
                        {
                            int at = op.Before is { } anchor ? leftTokens[anchor].Start : originalEnd;
                            InsertTokens(original, at, revisedParagraph, rightTokens[op.Right], rightTokens[op.Right]);
                            Insertions++;
                            continue;
                        }

                    default:
                        continue;
                }
            }
        }

        /// <summary>
        /// Inserts a stretch of the revised paragraph — its formatting and objects included —
        /// into the original at one position.
        /// </summary>
        private void InsertTokens(Paragraph into, int at, Paragraph from, Token first, Token last)
        {
            int start = first.Start;
            int end = last.Start + last.Length;
            int position = at;

            Dictionary<int, InlineObject> objects = from.Objects
                .Where(entry => entry.Offset >= start && entry.Offset < end)
                .ToDictionary(static entry => entry.Offset, static entry => entry.Object);

            foreach (Run run in from.Runs)
            {
                int overlapStart = Math.Max(run.Start, start);
                int overlapEnd = Math.Min(run.Start + run.Length, end);
                for (int offset = overlapStart; offset < overlapEnd; offset++)
                {
                    if (objects.TryGetValue(offset, out InlineObject? anchored))
                    {
                        if (importer.CopyInlineObject(anchored) is { } copied)
                        {
                            into.InsertObject(position, copied, run.Format);
                            position++;
                        }

                        continue;
                    }

                    int chunkEnd = offset;
                    while (chunkEnd < overlapEnd && !objects.ContainsKey(chunkEnd))
                        chunkEnd++;

                    into.InsertText(position, from.AsSpan()[offset..chunkEnd], run.Format);
                    position += chunkEnd - offset;
                    offset = chunkEnd - 1;
                }
            }
        }

        private readonly record struct Token(int Start, int Length);

        /// <summary>
        /// A word and the spaces after it are one token, and an anchored object is a token of
        /// its own, so a picture neither joins a word nor splits one.
        /// </summary>
        private static Token[] Tokenize(string text)
        {
            var tokens = new List<Token>();
            int i = 0;
            while (i < text.Length)
            {
                char c = text[i];
                if (c is InlineObject.Placeholder or '\t' or '\n')
                {
                    tokens.Add(new Token(i, 1));
                    i++;
                    continue;
                }

                int start = i;
                while (i < text.Length && text[i] is not (' ' or InlineObject.Placeholder or '\t' or '\n'))
                    i++;
                while (i < text.Length && text[i] == ' ')
                    i++;

                tokens.Add(new Token(start, i - start));
            }

            return tokens.ToArray();
        }

        private enum OperationKind : byte
        {
            Match,
            Replace,
            Delete,
            Insert,
        }

        /// <param name="Kind">What happens at this step.</param>
        /// <param name="Left">Index into the original sequence, when the step touches it.</param>
        /// <param name="Right">Index into the revised sequence, when the step touches it.</param>
        /// <param name="Before">
        /// For an insertion, the original index it lands in front of, or <see langword="null"/>
        /// for the end.
        /// </param>
        private readonly record struct Operation(OperationKind Kind, int Left, int Right, int? Before);

        /// <summary>
        /// Aligns two sequences: the longest common subsequence where it fits in memory, with
        /// the common head and tail peeled off first, and delete-all-insert-all beyond that.
        /// Adjacent delete-insert pairs come back as replacements, which is what pairs a
        /// changed paragraph with its successor.
        /// </summary>
        private static List<Operation> Align(string[] left, string[] right)
        {
            int prefix = 0;
            while (prefix < left.Length && prefix < right.Length && left[prefix] == right[prefix])
                prefix++;

            int suffix = 0;
            while (suffix < left.Length - prefix && suffix < right.Length - prefix &&
                   left[^(suffix + 1)] == right[^(suffix + 1)])
            {
                suffix++;
            }

            int n = left.Length - prefix - suffix;
            int m = right.Length - prefix - suffix;

            var ops = new List<Operation>(left.Length + Math.Abs(n - m));
            for (int i = 0; i < prefix; i++)
                ops.Add(new Operation(OperationKind.Match, i, i, null));

            if ((long)n * m <= LargestAlignment)
            {
                AlignMiddle(left, right, prefix, n, m, ops);
            }
            else
            {
                for (int i = 0; i < n; i++)
                    ops.Add(new Operation(OperationKind.Delete, prefix + i, -1, null));
                for (int j = 0; j < m; j++)
                    ops.Add(new Operation(OperationKind.Insert, -1, prefix + j, AnchorAfter(left.Length, prefix + n, suffix)));
            }

            for (int i = 0; i < suffix; i++)
            {
                ops.Add(new Operation(
                    OperationKind.Match, left.Length - suffix + i, right.Length - suffix + i, null));
            }

            PairReplacements(ops);
            return ops;
        }

        private static int? AnchorAfter(int leftLength, int at, int suffix) =>
            at < leftLength ? at : suffix > 0 ? leftLength - suffix : null;

        private static void AlignMiddle(string[] left, string[] right, int offset, int n, int m, List<Operation> ops)
        {
            // The classic dynamic program, kept simple: lengths[i, j] is the LCS of the first
            // i and j elements of the trimmed middles.
            var lengths = new int[n + 1, m + 1];
            for (int i = 1; i <= n; i++)
            {
                for (int j = 1; j <= m; j++)
                {
                    lengths[i, j] = left[offset + i - 1] == right[offset + j - 1]
                        ? lengths[i - 1, j - 1] + 1
                        : Math.Max(lengths[i - 1, j], lengths[i, j - 1]);
                }
            }

            var middle = new List<Operation>();
            int backI = n;
            int backJ = m;
            while (backI > 0 || backJ > 0)
            {
                if (backI > 0 && backJ > 0 && left[offset + backI - 1] == right[offset + backJ - 1])
                {
                    middle.Add(new Operation(OperationKind.Match, offset + backI - 1, offset + backJ - 1, null));
                    backI--;
                    backJ--;
                }
                else if (backJ > 0 && (backI == 0 || lengths[backI, backJ - 1] >= lengths[backI - 1, backJ]))
                {
                    middle.Add(new Operation(OperationKind.Insert, -1, offset + backJ - 1, null));
                    backJ--;
                }
                else
                {
                    middle.Add(new Operation(OperationKind.Delete, offset + backI - 1, -1, null));
                    backI--;
                }
            }

            middle.Reverse();

            // An insertion needs to know which original element it lands in front of.
            int? nextLeft = null;
            for (int i = middle.Count - 1; i >= 0; i--)
            {
                Operation op = middle[i];
                if (op.Kind == OperationKind.Insert)
                    middle[i] = op with { Before = nextLeft };
                else
                    nextLeft = op.Left;
            }

            if (middle.Count > 0 && middle[^1].Kind == OperationKind.Insert)
            {
                // Trailing insertions land before the suffix when there is one.
                int? anchor = offset + n < left.Length ? offset + n : null;
                for (int i = middle.Count - 1; i >= 0 && middle[i].Kind == OperationKind.Insert; i--)
                    middle[i] = middle[i] with { Before = middle[i].Before ?? anchor };
            }

            ops.AddRange(middle);
        }

        /// <summary>Pairs each run of deletions with the insertions that follow it, in order.</summary>
        private static void PairReplacements(List<Operation> ops)
        {
            for (int i = 0; i < ops.Count; i++)
            {
                if (ops[i].Kind != OperationKind.Delete)
                    continue;

                int deletes = 0;
                while (i + deletes < ops.Count && ops[i + deletes].Kind == OperationKind.Delete)
                    deletes++;

                int inserts = 0;
                while (i + deletes + inserts < ops.Count && ops[i + deletes + inserts].Kind == OperationKind.Insert)
                    inserts++;

                int paired = Math.Min(deletes, inserts);
                for (int k = 0; k < paired; k++)
                {
                    ops[i + k] = new Operation(
                        OperationKind.Replace, ops[i + k].Left, ops[i + deletes + k].Right, null);
                }

                if (paired > 0)
                    ops.RemoveRange(i + deletes, paired);

                i += deletes + inserts - paired - 1;
                if (i < -1)
                    i = -1;
            }
        }
    }
}
