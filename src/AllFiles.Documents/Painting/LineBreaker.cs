using Filee.Engines.Hwp.Hwpx;

namespace AllFiles.Documents.Painting;

/// <summary>Decides which words go on each line and how wide its tabs are.</summary>
/// <param name="indent">Where the lines after the first one start.</param>
/// <param name="tabs">The stops of the paragraph, measured like the indent from the edge of the column.</param>
internal sealed class LineBreaker(List<Atom> atoms, FontSubset fonts, float indent, IReadOnlyList<HTabStop>? tabs)
{
    /// <summary>Word's distance between stops where the paragraph has none of its own.</summary>
    private const float DefaultTab = 36;

    /// <summary>Fills one line between two positions and returns the atom the next one starts with.</summary>
    /// <param name="hangs">Whether the line starts to the left of the others, as in lists: then the indent is a stop too.</param>
    public int Fill(int start, float left, float limit, bool hangs)
    {
        var x = left;
        for (var i = start; i < atoms.Count; i++)
        {
            var atom = atoms[i];
            if (atom.Kind == AtomKind.Break) return i + 1;
            if (atom.Kind == AtomKind.Tab) Stretch(atom, i, x, limit, hangs);
            x += atom.Width;
            if (atom.Kind == AtomKind.Space || x <= limit + 0.05f) continue;

            for (var back = i; back > start; back--)
                if (atoms[back].CanBreakBefore) return back;
            if (atom.Kind != AtomKind.Word || atom.Text.Length < 2) return Math.Max(i, start + 1);
            Cut(i, limit - (x - atom.Width));
            return i + 1;
        }
        return atoms.Count;
    }

    private void Stretch(Atom tab, int index, float x, float limit, bool hangs)
    {
        tab.Leader = "NONE";
        var stops = (tabs ?? []).Select(t => (At: t.Position / 100f, t.Kind, t.Leader));
        if (hangs) stops = stops.Append((indent, HTabKind.Left, "NONE"));
        var next = stops.Where(s => s.At > x + 0.1f).OrderBy(s => s.At).FirstOrDefault();
        if (next.At <= 0)
        {
            var stop = (MathF.Floor((x + 0.1f) / DefaultTab) + 1) * DefaultTab;
            tab.Width = stop <= limit ? stop - x : Math.Clamp(limit - x, 0, DefaultTab);
            return;
        }
        tab.Leader = next.Leader;
        tab.Width = Math.Max(0, Math.Min(next.At, limit) - x - WidthBeforeStop(index + 1, next.Kind));
    }

    /// <summary>How much of what follows a tab goes before its stop.</summary>
    private float WidthBeforeStop(int from, HTabKind kind)
    {
        if (kind == HTabKind.Left) return 0;
        var width = 0f;
        for (var i = from; i < atoms.Count && atoms[i].Kind is not (AtomKind.Tab or AtomKind.Break); i++)
        {
            if (kind == HTabKind.Decimal && atoms[i].Text.LastIndexOfAny([',', '.']) is >= 0 and var point)
                return width + Atom.ForText(atoms[i].Text[..point], atoms[i].Format).Width;
            width += atoms[i].Width;
        }
        return kind == HTabKind.Center ? width / 2 : width;
    }

    /// <summary>A word longer than the line, such as an address, is cut where the line ends.</summary>
    private void Cut(int index, float room)
    {
        var atom = atoms[index];
        var length = 1;
        while (length < atom.Text.Length - 1 && Atom.ForText(atom.Text[..(length + 1)], atom.Format).Width <= room) length++;
        if (char.IsHighSurrogate(atom.Text[length - 1])) length++;
        if (length >= atom.Text.Length) return;
        var rest = Atom.ForText(atom.Text[length..], atom.Format, fonts, atom.Link);
        rest.CanBreakBefore = true;
        atoms[index] = Atom.ForText(atom.Text[..length], atom.Format, fonts, atom.Link, atom.Note);
        atoms.Insert(index + 1, rest);
    }
}
