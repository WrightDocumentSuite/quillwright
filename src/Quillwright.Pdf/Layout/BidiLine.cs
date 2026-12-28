using Inkwright.Text;

namespace Quillwright.Pdf.Layout;

/// <summary>
/// Puts the fragments of a laid-out line into the order they are painted.
/// </summary>
/// <remarks>
/// The algorithm itself lives in Inkwright, which both this and the spreadsheet renderer share.
/// What belongs here is the part that knows about lines: which fragments are text, which are
/// tabs, and what happens to their positions once they have moved.
/// </remarks>
internal static class BidiLine
{
    /// <summary>
    /// Rearranges a line's fragments into visual order. Tabs pin their surroundings: only the
    /// stretches between them are rearranged. In a right-to-left paragraph the tabs lead leftwards,
    /// so the stretches themselves follow one another from the right.
    /// </summary>
    /// <param name="line">The line to rearrange, fragments in logical order.</param>
    /// <param name="baseRightToLeft">Whether the paragraph reads right-to-left.</param>
    public static void Reorder(LineBox line, bool baseRightToLeft)
    {
        ArgumentNullException.ThrowIfNull(line);

        ResolveCommentDirections(line.Fragments, baseRightToLeft);

        bool any = baseRightToLeft;
        foreach (InlineFragment fragment in line.Fragments)
            any |= fragment is TextFragment { RightToLeft: true };

        if (!any || line.Fragments.Count == 0)
            return;

        // A bar stands where its stop is and has no place in the order of the line.
        List<TabFragment> bars = [.. line.Fragments.OfType<TabFragment>().Where(static tab => tab.IsBar)];
        line.Fragments.RemoveAll(static fragment => fragment is TabFragment { IsBar: true });

        line.RightToLeft = baseRightToLeft;
        if (baseRightToLeft)
        {
            BidiLayout.ReorderRuns(
                line.Fragments,
                0,
                line.Fragments.Count,
                static fragment => fragment is TabFragment || IsRightToLeft(fragment),
                baseRightToLeft);
        }

        int start = 0;
        for (int i = 0; i <= line.Fragments.Count && !baseRightToLeft; i++)
        {
            if (i == line.Fragments.Count || line.Fragments[i] is TabFragment)
            {
                BidiLayout.ReorderRuns(line.Fragments, start, i, IsRightToLeft, baseRightToLeft);
                start = i + 1;
            }
        }

        foreach (InlineFragment fragment in line.Fragments)
        {
            if (fragment is TextFragment { RightToLeft: true } text)
                text.Visual = BidiLayout.ToVisual(text.Text);
        }

        // The fragments moved; their positions walk the new order, starting where the old did. The
        // spaces a line ends with are no part of its width, and from the right they hang off its left.
        double x = baseRightToLeft
            ? line.Width - line.Fragments.Sum(static fragment => fragment.Width)
            : line.Fragments.Select(static fragment => fragment.X).DefaultIfEmpty().Min();
        foreach (InlineFragment fragment in line.Fragments)
        {
            fragment.X = x;
            x += fragment.Width;
        }

        foreach (TabFragment bar in bars)
        {
            bar.X = baseRightToLeft ? line.Width - bar.X : bar.X;
            line.Fragments.Insert(0, bar);
        }
    }

    private static bool IsRightToLeft(InlineFragment fragment) => fragment is
        TextFragment { RightToLeft: true } or CommentFragment { RightToLeft: true };

    /// <summary>
    /// A Word comment reference is the logical end of the range before it. Giving the zero-width
    /// marker that run's direction keeps an RTL range's endpoint at its visual left edge rather
    /// than at the paragraph base direction's side. At the start of a line the next text run is
    /// the best available neighbour; a line containing no text falls back to its base direction.
    /// </summary>
    private static void ResolveCommentDirections(IReadOnlyList<InlineFragment> fragments, bool baseRightToLeft)
    {
        bool? preceding = null;
        for (int i = 0; i < fragments.Count; i++)
        {
            switch (fragments[i])
            {
                case TextFragment text:
                    preceding = text.RightToLeft;
                    break;

                case CommentFragment comment:
                    comment.RightToLeft = preceding ?? FollowingTextDirection(fragments, i + 1) ?? baseRightToLeft;
                    break;
            }
        }
    }

    private static bool? FollowingTextDirection(IReadOnlyList<InlineFragment> fragments, int from)
    {
        for (int i = from; i < fragments.Count; i++)
        {
            if (fragments[i] is TextFragment text)
                return text.RightToLeft;
        }

        return null;
    }
}
