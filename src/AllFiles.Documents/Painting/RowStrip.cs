using Filee.Engines.Hwp.Hwpx;
using SkiaSharp;

namespace AllFiles.Documents.Painting;

/// <summary>A row of a table.</summary>
internal sealed class RowStrip : Strip
{
    /// <param name="RowSpan">How many rows it covers. It belongs to the first one.</param>
    /// <param name="SpanHeight">The height of those rows, when they are more than one.</param>
    public sealed record Cell(float X, float Width, List<Strip> Content, HInsets Margin, HVerticalAlign Align, string? Fill,
        HBorders Borders, int RowSpan = 1, float SpanHeight = 0)
    {
        public float ContentHeight => Strips.HeightOf(Content) + (Margin.Top + Margin.Bottom) / 100f;
    }

    private readonly List<Cell> _cells;

    public RowStrip(List<Cell> cells, float height)
    {
        _cells = cells;
        Height = height;
        foreach (var strip in cells.SelectMany(c => c.Content)) Notes.AddRange(strip.Notes);
    }

    /// <summary>Whether it is written again at the top of every page the table goes on.</summary>
    public bool IsHeader { get; init; }

    /// <summary>Whether a cell goes on from this row to the next one.</summary>
    public bool JoinsNext { get; init; }

    public override void DrawBack(SKCanvas canvas, float x, float y)
    {
        foreach (var cell in _cells)
        {
            if (cell.Fill is null) continue;
            using var paint = Ink.Fill(cell.Fill);
            canvas.DrawRect(x + cell.X, y, cell.Width, HeightOf(cell), paint);
        }
        DrawContent(canvas, x, y, back: true);
    }

    public override void Draw(SKCanvas canvas, float x, float y)
    {
        DrawContent(canvas, x, y, back: false);
        foreach (var cell in _cells)
        {
            var (left, right, bottom) = (x + cell.X, x + cell.X + cell.Width, y + HeightOf(cell));
            Ink.Line(canvas, cell.Borders.Left, left, y, left, bottom);
            Ink.Line(canvas, cell.Borders.Right, right, y, right, bottom);
            Ink.Line(canvas, cell.Borders.Top, left, y, right, y);
            Ink.Line(canvas, cell.Borders.Bottom, left, bottom, right, bottom);
        }
    }

    public override (Strip First, Strip Others)? Split(float height)
    {
        if (JoinsNext || _cells.Any(c => c.RowSpan > 1)) return null;
        List<Cell> first = [], rest = [];
        foreach (var cell in _cells)
        {
            var room = height - (cell.Margin.Top + cell.Margin.Bottom) / 100f;
            var count = 0;
            for (var used = 0f; count < cell.Content.Count; count++)
            {
                used += cell.Content[count].Before + cell.Content[count].Height;
                if (used > room) break;
                used += cell.Content[count].After;
            }
            // Nothing is gained from leaving a cell empty in the first part.
            if (count == 0 && cell.Content.Count > 0) return null;
            first.Add(cell with { Content = cell.Content[..count] });
            rest.Add(cell with { Content = cell.Content[count..] });
        }
        if (rest.All(c => c.Content.Count == 0)) return null;
        return (new RowStrip(first, height), new RowStrip(rest, Math.Max(1, rest.Max(c => c.ContentHeight))));
    }

    private float HeightOf(Cell cell) => cell.RowSpan > 1 ? cell.SpanHeight : Height;

    private void DrawContent(SKCanvas canvas, float x, float y, bool back)
    {
        foreach (var cell in _cells)
        {
            var free = HeightOf(cell) - cell.ContentHeight;
            var down = cell.Align switch { HVerticalAlign.Center => free / 2, HVerticalAlign.Bottom => free, _ => 0 };
            Strips.Draw(cell.Content, canvas, x + cell.X + cell.Margin.Left / 100f, y + cell.Margin.Top / 100f + Math.Max(0, down), back);
        }
    }
}
