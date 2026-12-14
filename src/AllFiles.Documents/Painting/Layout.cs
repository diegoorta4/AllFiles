using System.Globalization;
using Filee.Engines.Hwp.Hwpx;
using SkiaSharp;

namespace AllFiles.Documents.Painting;

/// <summary>How much narrower a line has to be because of the pictures beside it.</summary>
/// <param name="Skip">How far down it has to go to find room.</param>
internal readonly record struct Room(float Left, float Right, float Skip);

/// <summary>Turns the blocks of a document (paragraphs, tables, notes) into strips of a given width.</summary>
internal sealed partial class Layout(CancellationToken cancellationToken)
{
    private static readonly HLineSpacing Single = new(HLineSpacingKind.Percent, 117);

    private readonly FontSubset _fonts = new();
    private readonly ListNumbers _numbers = new();
    private readonly Dictionary<HNote, string> _noteNumbers = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<string, SKImage?> _pictures = [];
    private int _footnotes, _endnotes;

    /// <summary>The page that is being filled.</summary>
    public Frame Frame { get; set; } = null!;
    public int PageNumber { get; set; } = 1;
    public int TotalPages { get; init; } = 1;

    /// <summary>Whether the total of pages is written anywhere, which needs a second round to be right.</summary>
    public bool UsesTotalPages { get; private set; }

    /// <summary>The notes that go at the end of the document.</summary>
    public List<HNote> Endnotes { get; } = [];

    public List<Strip> Blocks(IEnumerable<HBlock> blocks, float width)
    {
        List<Strip> strips = [];
        foreach (var block in blocks)
        {
            if (block is HParagraph paragraph) strips.AddRange(Paragraph(paragraph, width).Lines);
            else if (block is HTable table) strips.AddRange(Table(table, width));
        }
        return strips;
    }

    // ───────────────────────── Paragraphs ─────────────────────────

    /// <param name="room">Room of a line, given how far down the paragraph it is and its height.</param>
    /// <param name="prefix">Goes before the text: the number of a note.</param>
    public (List<LineStrip> Lines, List<Floating> Floating) Paragraph(HParagraph paragraph, float width,
        Func<float, float, Room>? room = null, HText? prefix = null)
    {
        cancellationToken.ThrowIfCancellationRequested();
        List<Floating> floating = [];
        var atoms = new AtomReader(this, paragraph, width, floating).Read(prefix);
        var format = paragraph.Format;
        // Arabic and Hebrew start at the right, where everything else ends.
        var isRightToLeft = format.RightToLeft == true || atoms.Where(a => a.Kind == AtomKind.Word).Sum(a => a.Direction * a.Text.Length) < 0;
        float left = (format.Left ?? 0) / 100f, right = (format.Right ?? 0) / 100f, firstLine = (format.FirstLine ?? 0) / 100f;
        if (isRightToLeft) (left, right) = (right, left);

        var breaker = new LineBreaker(atoms, _fonts, left, format.Tabs);
        List<LineStrip> lines = [];
        var down = 0f;
        for (var start = 0; start < atoms.Count;)
        {
            var isFirst = lines.Count == 0;
            var space = room?.Invoke(down, LineHeight(format, atoms[start].Size, atoms[start].Ascent, atoms[start].Descent, 0)) ?? default;
            var x = left + space.Left + (isFirst && !isRightToLeft ? firstLine : 0);
            var limit = Math.Max(x + 10, width - right - space.Right - (isFirst && isRightToLeft ? firstLine : 0));

            var end = breaker.Fill(start, x, limit, isFirst && firstLine < 0);
            var line = Line(atoms[start..end], x, limit, format, isRightToLeft, isLast: end >= atoms.Count, paragraph.MarkFormat);
            line.Before = space.Skip;
            lines.Add(line);
            down += space.Skip + line.Height;
            start = end;
        }
        // An empty paragraph is an empty line, and so is what follows a break at the very end.
        if (atoms is [] or [.., { Kind: AtomKind.Break }])
            lines.Add(Line([], left, width - right, format, isRightToLeft, isLast: true, paragraph.MarkFormat));

        lines[0].Before += (format.Before ?? 0) / 100f;
        lines[^1].After = (format.After ?? 0) / 100f;
        lines[0].Attach(floating, Frame, width);
        Surround(lines, format, left + Math.Min(0, firstLine), width - right);
        return (lines, floating);
    }

    /// <summary>Colour and borders of the paragraph, which go around all its lines.</summary>
    private static void Surround(List<LineStrip> lines, HParaFormat format, float left, float right)
    {
        var borders = format.Borders ?? HBorders.Empty;
        if (format.LeftBar is { } bar) borders = borders with { Left = bar };
        if (format.Fill is null && borders == HBorders.Empty) return;
        var offsets = format.BorderOffsets ?? default;
        for (var i = 0; i < lines.Count; i++)
        {
            var (isFirst, isLast) = (i == 0, i == lines.Count - 1);
            lines[i].Box = new(left - offsets.Left / 100f, right + offsets.Right / 100f, format.Fill, borders with
            {
                Top = isFirst ? borders.Top : HBorder.None,
                Bottom = isLast ? borders.Bottom : HBorder.None,
            });
            lines[i].Pad(isFirst ? offsets.Top / 100f + Ink.Width(borders.Top) : 0, isLast ? offsets.Bottom / 100f + Ink.Width(borders.Bottom) : 0);
        }
    }

    private LineStrip Line(List<Atom> atoms, float left, float limit, HParaFormat format, bool isRightToLeft, bool isLast, HCharFormat mark)
    {
        // The spaces at the end of a line hang outside it.
        var count = atoms.Count;
        while (count > 0 && atoms[count - 1].Kind is AtomKind.Space or AtomKind.Break) count--;
        var free = limit - left - atoms.Take(count).Sum(a => a.Width);

        var align = format.Align ?? HAlign.Left;
        if (isRightToLeft) align = align switch { HAlign.Left => HAlign.Right, HAlign.Right => HAlign.Left, _ => align };
        var endsHere = isLast || atoms is [.., { Kind: AtomKind.Break }];
        var isStretched = align == HAlign.Distribute || align == HAlign.Justify && !endsHere;
        var lastTab = atoms.FindLastIndex(a => a.Kind == AtomKind.Tab);
        var spaces = atoms.Take(count).Where((a, i) => i > lastTab && a.Kind == AtomKind.Space).Count();
        var stretch = isStretched && spaces > 0 && free > 0 ? free / spaces : 0;
        var x = align switch
        {
            HAlign.Center => left + free / 2,
            HAlign.Right => left + free,
            HAlign.Justify or HAlign.Distribute when isRightToLeft && stretch == 0 => left + free,
            _ => left,
        };

        List<LineStrip.Item> items = [];
        for (var i = 0; i < count; i++)
        {
            var width = atoms[i].Width + (i > lastTab && atoms[i].Kind == AtomKind.Space ? stretch : 0);
            items.Add(new(atoms[i], x, width));
            x += width;
        }
        if (atoms.Any(a => a.Direction < 0)) Reorder(items, isRightToLeft);

        // Letters decide the height. An empty line is as tall as its mark.
        var objects = atoms.Where(a => a.Kind == AtomKind.Object).Select(a => a.Ascent).DefaultIfEmpty().Max();
        var letters = atoms.Where(a => a.Size > 0).ToList();
        if (letters.Count == 0 && objects == 0) letters.Add(Atom.ForTab(mark));
        var descent = letters.Select(a => a.Descent).DefaultIfEmpty().Max();
        var height = LineHeight(format, letters.Select(a => a.Size).DefaultIfEmpty().Max(),
            letters.Select(a => a.Ascent).DefaultIfEmpty().Max(), descent, objects);

        var strip = new LineStrip(items, height, height - Math.Min(descent, height * 0.25f));
        foreach (var note in atoms.Select(a => a.Note).OfType<HNote>()) strip.Notes.Add(NoteStrips(note));
        return strip;
    }

    /// <param name="size">Size of the letters, or 0 for a line with only a picture.</param>
    /// <param name="objects">Height of the tallest picture on the line.</param>
    private static float LineHeight(HParaFormat format, float size, float ascent, float descent, float objects)
    {
        var spacing = format.LineSpacing ?? Single;
        if (spacing.Kind == HLineSpacingKind.Fixed) return Math.Max(1, spacing.Value / 100f);
        // The percentage has the height of the letters in it, so it only says something of a picture that is alone.
        if (spacing.Kind == HLineSpacingKind.Percent)
            return Math.Max(1, size == 0 ? objects * spacing.Value / 100f : Math.Max(size * spacing.Value / 100f, objects > 0 ? objects + descent : 0));
        return Math.Max(spacing.Value / 100f, Math.Max(ascent, objects) + descent);
    }

    /// <summary>Puts Arabic and Hebrew words in the order they are read.</summary>
    private static void Reorder(List<LineStrip.Item> items, bool isRightToLeft)
    {
        if (items.Count == 0) return;
        var main = isRightToLeft ? -1 : 1;
        var directions = items.Select(i => i.Atom.Direction).ToArray();
        for (var i = 0; i < directions.Length; i++)
        {
            if (directions[i] != 0) continue;
            var before = directions.Take(i).LastOrDefault(d => d != 0);
            var after = directions.Skip(i + 1).FirstOrDefault(d => d != 0);
            directions[i] = before != 0 && before == after ? before : main;
        }

        List<LineStrip.Item> ordered = [];
        for (var i = 0; i < items.Count;)
        {
            var end = i;
            while (end < items.Count && directions[end] == directions[i]) end++;
            var run = items[i..end];
            if (directions[i] < 0) run.Reverse();
            ordered.InsertRange(isRightToLeft ? 0 : ordered.Count, run);
            i = end;
        }
        var x = items[0].X;
        items.Clear();
        foreach (var item in ordered)
        {
            items.Add(item with { X = x });
            x += item.Width;
        }
    }

    // ───────────────────────── Notes and fields ─────────────────────────

    private string NumberOf(HNote note)
    {
        if (_noteNumbers.TryGetValue(note, out var number)) return number;
        number = (note.Endnote ? ++_endnotes : ++_footnotes).ToString(CultureInfo.InvariantCulture);
        if (note.Endnote) Endnotes.Add(note);
        return _noteNumbers[note] = number;
    }

    public List<Strip> NoteStrips(HNote note)
    {
        var width = Frame.Right - Frame.Left;
        List<Strip> strips = [];
        foreach (var block in note.Blocks)
        {
            if (block is HParagraph paragraph && strips.Count == 0)
            {
                var number = new HText(NumberOf(note) + " ", paragraph.MarkFormat with { Superscript = true, Underline = false });
                strips.AddRange(Paragraph(paragraph, width, prefix: number).Lines);
            }
            else
            {
                strips.AddRange(Blocks([block], width));
            }
        }
        return strips;
    }

    private string NumberOf(HFieldKind kind)
    {
        if (kind == HFieldKind.TotalPages) UsesTotalPages = true;
        return (kind == HFieldKind.TotalPages ? TotalPages : PageNumber).ToString(CultureInfo.InvariantCulture);
    }

    private SKImage? Load(string path)
    {
        if (_pictures.TryGetValue(path, out var known)) return known;
        using var data = File.Exists(path) ? SKData.Create(path) : null;
        return _pictures[path] = data is null ? null : SKImage.FromEncodedData(data);
    }

    // ───────────────────────── Tables ─────────────────────────

    public List<RowStrip> Table(HTable table, float width)
    {
        var (placed, columns) = HwpxWriter.PlaceCells(table);
        var widths = HwpxWriter.ColumnWidths(table, columns, (int)(width * 100));
        var edges = new float[columns + 1];
        for (var i = 0; i < columns; i++) edges[i + 1] = edges[i] + widths[i] / 100f;
        var shift = table.Align switch
        {
            HAlign.Center => (width - edges[^1]) / 2,
            HAlign.Right => width - edges[^1],
            _ => table.Indent / 100f,
        };

        var heights = table.Rows.Select(r => Math.Max(1, (r.Height ?? 0) / 100f)).ToArray();
        List<List<RowStrip.Cell>> rows = [];
        foreach (var row in placed)
        {
            List<RowStrip.Cell> cells = [];
            foreach (var (cell, column) in row)
            {
                var margin = cell.CellMargin ?? table.CellMargin ?? new HInsets(540, 540, 0, 0);
                var cellWidth = edges[Math.Min(columns, column + cell.ColSpan)] - edges[column];
                var content = Blocks(cell.Blocks, Math.Max(4, cellWidth - (margin.Left + margin.Right) / 100f));
                var strip = new RowStrip.Cell(shift + edges[column], cellWidth, content, margin, cell.VerticalAlign, cell.Fill,
                    cell.Borders ?? table.Borders ?? HBorders.Grid, cell.RowSpan);
                if (strip.RowSpan == 1) heights[rows.Count] = Math.Max(heights[rows.Count], strip.ContentHeight);
                cells.Add(strip);
            }
            rows.Add(cells);
        }

        // What does not fit in the rows a cell covers makes the last of them taller.
        for (var r = 0; r < rows.Count; r++)
            foreach (var cell in rows[r].Where(c => c.RowSpan > 1))
                heights[r + cell.RowSpan - 1] += Math.Max(0, cell.ContentHeight - heights[r..(r + cell.RowSpan)].Sum());

        List<RowStrip> strips = [];
        var lastJoined = 0;
        for (var r = 0; r < rows.Count; r++)
        {
            var row = r;
            lastJoined = Math.Max(lastJoined, rows[r].Select(c => row + c.RowSpan - 1).DefaultIfEmpty(r).Max());
            List<RowStrip.Cell> cells = [.. rows[r].Select(c => c.RowSpan > 1 ? c with { SpanHeight = heights[row..(row + c.RowSpan)].Sum() } : c)];
            strips.Add(new(cells, heights[r]) { IsHeader = table.Rows[r].Header, JoinsNext = lastJoined > r });
        }
        return strips;
    }
}
