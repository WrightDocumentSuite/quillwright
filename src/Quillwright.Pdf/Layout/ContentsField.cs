using Quillwright.Model;
using Quillwright.Styles;

namespace Quillwright.Pdf.Layout;

/// <summary>A standalone TOC can span several sibling paragraphs, with fields nested in its result.</summary>
internal sealed class ContentsField
{
    private readonly Dictionary<string, int> _styles = new(StringComparer.OrdinalIgnoreCase);
    private (int First, int Last) _levels;
    private (int First, int Last) _omit;

    private ContentsField(FieldInstruction instruction, Section section, Paragraph[] original)
    {
        Instruction = instruction;
        Section = section;
        Original = original;
    }

    public FieldInstruction Instruction { get; }
    public Section Section { get; }
    public Paragraph[] Original { get; }
    public Paragraph? Following { get; private init; }
    public List<Paragraph> Entries { get; } = [];
    public bool EmptyResult { get; set; }

    public bool ShowPage(int level) => level < _omit.First || level > _omit.Last;

    public int? Level(string? id, string? name, ParagraphFormat format)
    {
        if (_styles.TryGetValue(name ?? "", out int custom) || _styles.TryGetValue(id ?? "", out custom))
            return custom;

        if (_styles.Count > 0 && !Instruction.Has("o") && !Instruction.Has("u"))
            return null;

        int? level = HeadingLevel(id) ?? HeadingLevel(name);
        if (Instruction.Has("u") && format.OutlineLevel is >= 0 and <= 8)
            level = format.OutlineLevel + 1;
        return level >= _levels.First && level <= _levels.Last ? level : null;
    }

    internal static int? HeadingLevel(string? name)
    {
        if (name is null || !name.StartsWith("Heading", StringComparison.OrdinalIgnoreCase))
            return null;
        ReadOnlySpan<char> suffix = name.AsSpan(7).Trim();
        return suffix is [>= '1' and <= '9'] ? suffix[0] - '0' : null;
    }

    private static bool Range(string? value, out (int First, int Last) range)
    {
        range = (1, 9);
        if (value is null)
            return true;
        if (value is [>= '1' and <= '9', '-', >= '1' and <= '9'] && value[0] <= value[2])
        {
            range = (value[0] - '0', value[2] - '0');
            return true;
        }
        return false;
    }

    private bool Supported()
    {
        if (Instruction.Arguments.Count != 0 ||
            Instruction.Switches.Any(s => s.Name is not ("o" or "h" or "z" or "u" or "n" or "p" or "t" or "*")) ||
            (Instruction.Has("p") && Instruction.Argument("p") is null) ||
            !Range(Instruction.Argument("o"), out _levels) ||
            (Instruction.Has("n") && !Range(Instruction.Argument("n"), out _omit)))
            return false;

        if (!Instruction.Has("t"))
            return true;
        string[] pairs = (Instruction.Argument("t") ?? "").Split([',', ';'], StringSplitOptions.TrimEntries);
        if (pairs.Length % 2 != 0)
            return false;
        for (int i = 0; i < pairs.Length; i += 2)
        {
            if (pairs[i].Length == 0 || pairs[i + 1] is not [>= '1' and <= '9'])
                return false;
            _styles[pairs[i]] = pairs[i + 1][0] - '0';
        }
        return true;
    }

    public static IEnumerable<ContentsField> Find(Section section, BlockCollection blocks)
    {
        for (int index = 0; index < blocks.Count; index++)
        {
            BlockCollection? inner = blocks[index] switch
            {
                BlockContentControl control => control.Blocks,
                AlternateContentBlock alternate => alternate.Blocks,
                _ => null,
            };
            if (inner is not null)
            {
                foreach (ContentsField field in Find(section, inner))
                    yield return field;
                continue;
            }

            if (blocks[index] is not Paragraph first || (first.ObjectList is null && first.RangeList is null))
                continue;

            if (Read(blocks, index, first, section) is { } result)
            {
                index += result.Original.Length - 1;
                if (result.Supported())
                    yield return result;
            }
        }
    }

    private static ContentsField? Read(BlockCollection blocks, int index, Paragraph first, Section section)
    {
        foreach ((int start, int length, InlineRange range) in first.Ranges)
        {
            if (start == 0 && length == first.TextLength && range is SimpleField { Locked: false } simple &&
                FieldInstruction.Parse(simple.Instruction) is { Name: "TOC" } single)
                return new ContentsField(single, section, [first]);
        }

        if (first.ObjectAt(0) is not FieldCharacter { Kind: FieldCharKind.Begin, Locked: false })
            return null;

        int depth = 0;
        FieldInstruction? instruction = null;
        List<Paragraph> paragraphs = [];
        for (; index < blocks.Count && blocks[index] is Paragraph paragraph; index++)
        {
            paragraphs.Add(paragraph);
            foreach ((int offset, InlineObject item) in paragraph.Objects)
            {
                if (item is not FieldCharacter boundary)
                    continue;
                switch (boundary.Kind)
                {
                    case FieldCharKind.Begin:
                        depth++;
                        break;
                    case FieldCharKind.Separate when depth == 1:
                        if (instruction is not null || paragraph != first)
                            return null;
                        instruction = FieldInstruction.Parse(first.AsSpan()[1..offset].ToString());
                        if (instruction.Name != "TOC")
                            return null;
                        break;
                    case FieldCharKind.End:
                        if (--depth != 0)
                            break;
                        instruction ??= FieldInstruction.Parse(first.AsSpan()[1..offset].ToString());
                        if (instruction.Name != "TOC")
                            return null;
                        Paragraph? following = null;
                        if (offset != paragraph.TextLength - 1)
                        {
                            // Word can put the closing mark at the start of the next heading,
                            // or immediately before a page break. Keep that paragraph intact.
                            if (paragraph == first)
                                return null;
                            for (int i = 0; i < offset; i++)
                            {
                                if (!char.IsWhiteSpace(paragraph.AsSpan()[i]) && paragraph.ObjectAt(i) is not RenderedPageBreak)
                                    return null;
                            }
                            following = ((Paragraph)paragraph.Clone()).RemoveText(0, offset + 1);
                        }
                        return new ContentsField(instruction, section, [.. paragraphs]) { Following = following };
                }
            }
            if (instruction is null)
                return null;
        }
        return null;
    }
}
