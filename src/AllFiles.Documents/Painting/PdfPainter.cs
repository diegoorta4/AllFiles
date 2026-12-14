using Filee.Engines.Hwp.Hwpx;
using SkiaSharp;

namespace AllFiles.Documents.Painting;

/// <summary>
/// Draws a document as PDF: shares its content out among pages and draws them. The text stays text, so it can be
/// searched and copied.
/// </summary>
internal sealed class PdfPainter
{
    private const float NotesGap = 10;
    private static readonly HPage A4 = new(59528, 84189, 8504, 8504, 3543, 3543, 3543, 3543, 0);

    /// <summary>A page with everything on it already in its place.</summary>
    private sealed class Page(Frame frame)
    {
        public Frame Frame { get; } = frame;
        public List<(Strip Strip, float X, float Y)> Items { get; } = [];
        public List<List<Strip>> Notes { get; } = [];
        public float NotesHeight => Notes.Count == 0 ? 0 : NotesGap + Notes.Sum(n => Strips.HeightOf(n));

        /// <summary>Places on this page that the text has to go around.</summary>
        public List<SKRect> Taken { get; } = [];
    }

    private readonly Layout _layout;
    private readonly List<Page> _pages = [];

    /// <summary>Paragraphs already on a page: some headers start at one of them.</summary>
    private readonly HashSet<HParagraph> _placed = new(ReferenceEqualityComparer.Instance);

    private HSection _section = null!;
    private Page _page = null!;
    private int _pageOfSection;
    private HColumns _columns = HColumns.Single;
    private int _column;
    private float _columnTop, _columnBottom, _lowest, _y;

    private PdfPainter(Layout layout) => _layout = layout;

    /// <summary>Writes <paramref name="document"/> as PDF.</summary>
    public static void Paint(HDocument document, Stream output, IProgress<double>? progress, CancellationToken cancellationToken)
    {
        Nesting.Limit(document);
        var painter = Arrange(document, totalPages: 1, cancellationToken);
        // "Page 1 of 9" can only be written once it is known how many there are.
        if (painter._layout.UsesTotalPages && painter._pages.Count > 1) painter = Arrange(document, painter._pages.Count, cancellationToken);
        progress?.Report(0.6);

        using var pdf = SKDocument.CreatePdf(output, new SKDocumentPdfMetadata
        {
            Title = document.Title ?? "",
            Creator = "AllFiles",
            Creation = DateTime.Now,
            Modified = DateTime.Now,
            RasterDpi = 200,
            EncodingQuality = 90,
        });
        for (var i = 0; i < painter._pages.Count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var page = painter._pages[i];
            Draw(page, pdf.BeginPage(page.Frame.Width, page.Frame.Height));
            pdf.EndPage();
            progress?.Report(0.6 + 0.4 * (i + 1) / painter._pages.Count);
        }
        pdf.Close();
    }

    private static PdfPainter Arrange(HDocument document, int totalPages, CancellationToken cancellationToken)
    {
        var painter = new PdfPainter(new Layout(cancellationToken) { TotalPages = totalPages });
        foreach (var section in document.Sections) painter.Place(section);
        if (painter._pages.Count == 0) painter.Place(new HSection());
        // Some notes are found while placing others.
        for (var i = 0; i < painter._layout.Endnotes.Count; i++)
            foreach (var strip in painter._layout.NoteStrips(painter._layout.Endnotes[i])) painter.Place(strip);
        return painter;
    }

    private static void Draw(Page page, SKCanvas canvas)
    {
        foreach (var (strip, x, y) in page.Items) strip.DrawBack(canvas, x, y);
        foreach (var (strip, x, y) in page.Items) strip.Draw(canvas, x, y);
        if (page.Notes.Count == 0) return;

        var top = page.Frame.BodyBottom - page.NotesHeight;
        Ink.Line(canvas, new HBorder(HBorderStyle.Solid, 0.18, "#000000"), page.Frame.Left, top + NotesGap / 2,
            page.Frame.Left + (page.Frame.Right - page.Frame.Left) / 3, top + NotesGap / 2);
        top += NotesGap;
        foreach (var note in page.Notes)
        {
            Strips.Draw(note, canvas, page.Frame.Left, top, back: true);
            Strips.Draw(note, canvas, page.Frame.Left, top, back: false);
            top += Strips.HeightOf(note);
        }
    }

    // ───────────────────────── Pages and columns ─────────────────────────

    private float ColumnWidth => (_page.Frame.Right - _page.Frame.Left - _columns.Gap / 100f * (_columns.Count - 1)) / _columns.Count;
    private float ColumnX => _page.Frame.Left + _column * (ColumnWidth + _columns.Gap / 100f);
    private bool IsAtTop => _y <= _columnTop;
    private float Bottom => Math.Min(_columnBottom, _page.Frame.BodyBottom - _page.NotesHeight);

    private void Place(HSection section)
    {
        _section = section;
        _pageOfSection = 0;
        _columns = section.Columns;
        _layout.PageNumber = section.StartPageNumber ?? (_pages.Count == 0 ? 1 : _layout.PageNumber + 1);
        StartPage();
        var starts = section.Blocks.FindIndex(b => b is HParagraph { ColumnsChange: not null });
        Balance(0, starts);

        for (var i = 0; i < section.Blocks.Count; i++)
        {
            var block = section.Blocks[i];
            if (block is HParagraph { ColumnsChange: { } columns })
            {
                _columns = columns;
                _column = 0;
                _y = _columnTop = Math.Max(_lowest, _y);
                _columnBottom = _page.Frame.BodyBottom;
                Balance(i, section.Blocks.FindIndex(i + 1, b => b is HParagraph { ColumnsChange: not null }));
            }
            if (block is HParagraph paragraph) Place(paragraph, section.Blocks, i);
            else if (block is HTable table) Place(table);
        }
    }

    /// <summary>Word makes the columns before a change of columns equally tall.</summary>
    private void Balance(int start, int end)
    {
        if (_columns.Count == 1 || end < 0) return;
        var height = Strips.HeightOf(_layout.Blocks(_section.Blocks[start..end], ColumnWidth)) / _columns.Count + 14;
        _columnBottom = Math.Min(_page.Frame.BodyBottom, _y + height);
    }

    private void StartPage()
    {
        var frame = new Frame(_section.Page ?? A4);
        _page = new Page(frame);
        _pages.Add(_page);
        _layout.Frame = frame;
        var isFirst = _pageOfSection++ == 0;

        var width = frame.Right - frame.Left;
        if (!(isFirst && _section.HideFirstHeader)
            && (isFirst && _section.FirstPageHeader is { } own ? own : Current(_section.Headers)) is { } header)
        {
            var strips = _layout.Blocks(header, width);
            Add(strips, frame.HeaderTop);
            if (_section.HeaderMovesBody) frame.BodyTop = Math.Max(frame.BodyTop, frame.HeaderTop + Strips.HeightOf(strips));
        }
        if (!(isFirst && _section.HideFirstFooter) && Current(_section.Footers) is { } footer)
        {
            var strips = _layout.Blocks(footer, width);
            var top = frame.FooterBottom - Strips.HeightOf(strips);
            Add(strips, top);
            frame.BodyBottom = Math.Max(frame.BodyTop + 20, Math.Min(frame.BodyBottom, top));
        }

        _column = 0;
        _y = _columnTop = _lowest = frame.BodyTop;
        _columnBottom = frame.BodyBottom;

        void Add(List<Strip> strips, float y)
        {
            foreach (var strip in strips)
            {
                _page.Items.Add((strip, frame.Left, y + strip.Before));
                y += strip.Before + strip.Height + strip.After;
            }
        }
    }

    /// <summary>The header or footer for this page: there can be one for even pages, and one that starts later on.</summary>
    private List<HBlock>? Current(List<HHeaderFooter> all) => all
        .LastOrDefault(h => h.Pages != (_layout.PageNumber % 2 == 0 ? HPageType.Odd : HPageType.Even) && (h.StartsAt is null || _placed.Contains(h.StartsAt)))
        ?.Blocks;

    private void NextPage()
    {
        _layout.PageNumber++;
        StartPage();
    }

    private void NextColumn()
    {
        _lowest = Math.Max(_lowest, _y);
        if (++_column >= _columns.Count)
        {
            NextPage();
            return;
        }
        _y = _columnTop;
    }

    // ───────────────────────── Strips ─────────────────────────

    private bool Fits(float height, IEnumerable<List<Strip>> notes)
    {
        var taken = notes.Sum(n => Strips.HeightOf(n));
        if (taken > 0 && _page.Notes.Count == 0) taken += NotesGap;
        return _y + height <= Math.Min(_columnBottom, _page.Frame.BodyBottom - _page.NotesHeight - taken) + 0.5f;
    }

    private bool Fits(Strip strip) => Fits((IsAtTop ? 0 : strip.Before) + strip.Height, strip.Notes);

    /// <summary>Puts it under the last one, whether it fits or not.</summary>
    private void Put(Strip strip, bool keepsSpace = false)
    {
        // Only the first paragraph of all keeps its space above at the top of a page.
        if (!IsAtTop || keepsSpace) _y += strip.Before;
        _page.Items.Add((strip, ColumnX, _y));
        _page.Notes.AddRange(strip.Notes);
        _y += strip.Height + strip.After;
        _lowest = Math.Max(_lowest, _y);
    }

    private void Place(Strip strip)
    {
        if (!Fits(strip) && !IsAtTop) NextColumn();
        Put(strip);
    }

    // ───────────────────────── Paragraphs ─────────────────────────

    private void Place(HParagraph paragraph, List<HBlock> blocks, int index)
    {
        if (paragraph.PageBreakBefore && (_page.Items.Any(i => i.Y >= _columnTop) && !IsAtTop || _column > 0)) NextPage();
        else if (paragraph.ColumnBreakBefore && !(IsAtTop && _column == 0)) NextColumn();
        _placed.Add(paragraph);

        var keepsSpace = IsAtTop && _pageOfSection == 1 && _column == 0;
        var lines = Arrange(paragraph);
        // A heading goes to the next page with what it is the heading of.
        if (!IsAtTop && (paragraph.Format.KeepWithNext == true || paragraph.Format.KeepLines == true))
        {
            var height = Strips.HeightOf(lines) + (paragraph.Format.KeepWithNext == true ? StartOf(blocks, index + 1, depth: 0) : 0);
            if (!Fits(height, []) && height <= _page.Frame.BodyBottom - _page.Frame.BodyTop)
            {
                NextColumn();
                lines = Arrange(paragraph);
            }
        }

        while (lines.Count > 0)
        {
            var count = CountThatFit(lines);
            if (count < lines.Count && paragraph.Format.WidowOrphan != false)
            {
                // Neither the first line alone at the bottom of a page nor the last one alone at the top of the next.
                if (lines.Count - count == 1) count--;
                if (count == 1) count = 0;
            }
            if (count <= 0)
            {
                if (!IsAtTop)
                {
                    NextColumn();
                    if (lines[0].Before > 0 || _page.Taken.Count > 0) lines = Remaining(paragraph, lines);
                    continue;
                }
                count = Math.Max(1, CountThatFit(lines));
            }
            foreach (var line in lines[..count])
            {
                Put(line, keepsSpace);
                keepsSpace = false;
            }
            lines = lines[count..];
            if (lines.Count > 0) NextColumn();
        }
    }

    /// <summary>The whole paragraph again when none of it is on a page yet, since the page may have other room.</summary>
    private List<LineStrip> Remaining(HParagraph paragraph, List<LineStrip> lines)
    {
        var all = Arrange(paragraph);
        return all.Count == lines.Count ? all : lines;
    }

    /// <summary>The lines of a paragraph from where the page goes, around the pictures that are there.</summary>
    private List<LineStrip> Arrange(HParagraph paragraph)
    {
        var (lines, floating) = _layout.Paragraph(paragraph, ColumnWidth, _page.Taken.Count > 0 ? Room : null);
        var pushing = floating.Where(f => f.PushesText).ToList();
        if (pushing.Count == 0) return lines;

        var top = Top();
        foreach (var item in pushing)
        {
            var place = item.Place(_page.Frame, ColumnX, ColumnWidth, top);
            place.Inflate(item.TakesWholeWidth ? _page.Frame.Width : 9, item.TakesWholeWidth ? 0 : 2);
            // A picture that does not fit under the text goes to the next page with its paragraph.
            if (!IsAtTop && place.Bottom > Bottom + 5 && place.Top >= top) return lines;
            if (!_page.Taken.Contains(place)) _page.Taken.Add(place);
        }
        return _layout.Paragraph(paragraph, ColumnWidth, Room).Lines;

        float Top() => _y + (IsAtTop ? 0 : (paragraph.Format.Before ?? 0) / 100f);

        Room Room(float down, float height)
        {
            var (left, right) = (ColumnX, ColumnX + ColumnWidth);
            var y = Top() + down;
            for (var tries = 0; ; tries++)
            {
                var (from, to) = (left, right);
                var lowest = float.MaxValue;
                foreach (var place in _page.Taken.Where(p => p.Top < y + height && p.Bottom > y && p.Left < right && p.Right > left))
                {
                    if (place.Left - left > right - place.Right) to = Math.Min(to, place.Left);
                    else from = Math.Max(from, place.Right);
                    lowest = Math.Min(lowest, place.Bottom);
                }
                // With less than half an inch left, Word goes on under the picture.
                if (to - from >= 36 || lowest == float.MaxValue || tries > 20) return new(from - left, right - to, y - Top() - down);
                y = lowest + 0.1f;
            }
        }
    }

    private int CountThatFit(List<LineStrip> lines)
    {
        var height = 0f;
        List<List<Strip>> notes = [];
        for (var i = 0; i < lines.Count; i++)
        {
            height += (i == 0 && IsAtTop ? 0 : lines[i].Before) + lines[i].Height;
            notes.AddRange(lines[i].Notes);
            if (!Fits(height, notes)) return i;
        }
        return lines.Count;
    }

    /// <summary>The height that has to be on the same page as the paragraph before: two lines, or a row of a table.</summary>
    private float StartOf(List<HBlock> blocks, int index, int depth)
    {
        if (index >= blocks.Count || depth > 8) return 0;
        if (blocks[index] is HTable table) return _layout.Table(table, ColumnWidth).FirstOrDefault()?.Height ?? 0;
        if (blocks[index] is not HParagraph { PageBreakBefore: false } paragraph) return 0;
        var lines = _layout.Paragraph(paragraph, ColumnWidth).Lines;
        return paragraph.Format.KeepWithNext == true
            ? Strips.HeightOf(lines) + StartOf(blocks, index + 1, depth + 1)
            : Strips.HeightOf(lines[..Math.Min(lines.Count == 3 ? 3 : 2, lines.Count)]) - lines[0].After;
    }

    // ───────────────────────── Tables ─────────────────────────

    private void Place(HTable table)
    {
        if (table.PageBreakBefore && !IsAtTop) NextPage();
        var rows = _layout.Table(table, ColumnWidth);
        List<RowStrip> header = [.. rows.TakeWhile(r => r.IsHeader)];
        // A table that is all header has nothing to repeat it over.
        if (header.Count == rows.Count) header = [];

        for (var i = 0; i < rows.Count;)
        {
            // Rows joined by a tall cell go together.
            var end = i;
            while (end < rows.Count - 1 && rows[end].JoinsNext) end++;
            var group = rows[i..(end + 1)];
            if (!Fits(Strips.HeightOf(group), group.SelectMany(r => r.Notes)) && !IsAtTop && Strips.HeightOf(group) <= _page.Frame.BodyBottom - _page.Frame.BodyTop
                && (group.Count > 1 || Cut(group[0], out _) is null))
                GoOn(i);
            foreach (var row in group) PlaceRow(row, i);
            i = end + 1;
        }

        void PlaceRow(RowStrip row, int index)
        {
            while (!Fits(row))
            {
                if (Cut(row, out var rest) is { } first)
                {
                    Put(first);
                    row = rest!;
                    GoOn(index);
                }
                else if (IsAtTop || _page.Items.Count > 0 && header.Contains(_page.Items[^1].Strip))
                {
                    break; // Taller than a page and impossible to cut: what does not fit is lost at the bottom.
                }
                else
                {
                    GoOn(index);
                }
            }
            Put(row);
        }

        void GoOn(int index)
        {
            NextColumn();
            if (index >= header.Count)
                foreach (var row in header) Put(row);
        }

        RowStrip? Cut(RowStrip row, out RowStrip? rest)
        {
            var parts = row.Split(Bottom - _y);
            rest = parts?.Others as RowStrip;
            return parts?.First as RowStrip;
        }
    }
}
