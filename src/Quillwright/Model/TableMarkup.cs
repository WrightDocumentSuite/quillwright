namespace Quillwright.Model;

/// <summary>Opaque siblings retain their slots between the editable rows or cells.</summary>
internal sealed class TableMarkup
{
    internal List<(int Before, string Xml)> Fragments { get; } = [];

    internal void ShiftAfter(int position, int delta)
    {
        for (int i = 0; i < Fragments.Count; i++)
        {
            (int before, string xml) = Fragments[i];
            if (before > position && before != int.MaxValue)
                Fragments[i] = (before + delta, xml);
        }
    }

    internal string? Xml
    {
        get => Fragments.Count == 0 ? null : string.Concat(Fragments.Select(static item => item.Xml));
        set
        {
            Fragments.Clear();
            if (value is not null)
                Fragments.Add((int.MaxValue, value));
        }
    }

    internal TableMarkup Clone()
    {
        var copy = new TableMarkup();
        copy.Fragments.AddRange(Fragments);
        return copy;
    }
}

internal sealed record TableWrapper(string Prefix, string Suffix);
