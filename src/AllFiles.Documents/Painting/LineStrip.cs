using Filee.Engines.Hwp.Hwpx;
using SkiaSharp;

namespace AllFiles.Documents.Painting;

/// <summary>A line of text.</summary>
internal sealed class LineStrip : Strip
{
    public readonly record struct Item(Atom Atom, float X, float Width);

    /// <summary>The part of the colour and borders of the paragraph that falls on this line.</summary>
    public sealed record Surround(float Left, float Right, string? Fill, HBorders Borders);

    private readonly List<Item> _items;
    private readonly float _baseline;
    private float _padTop;
    private List<Floating> _floating = [];
    private Frame? _page;
    private float _width;

    public LineStrip(List<Item> items, float height, float baseline)
    {
        (_items, _baseline) = (items, baseline);
        Height = height;
    }

    public Surround? Box { get; set; }

    /// <summary>The text of the line, for the tests.</summary>
    public string Text => string.Concat(_items.Select(i => i.Atom.Kind == AtomKind.Tab ? "\t" : i.Atom.Text));

    public void Pad(float top, float bottom)
    {
        _padTop = top;
        Height += top + bottom;
    }

    /// <summary>Takes the pictures that are placed from this line.</summary>
    public void Attach(List<Floating> floating, Frame page, float width) => (_floating, _page, _width) = (floating, page, width);

    public override void DrawBack(SKCanvas canvas, float x, float y)
    {
        if (Box is { Fill: { } fill } box)
        {
            using var paint = Ink.Fill(fill);
            canvas.DrawRect(x + box.Left, y, box.Right - box.Left, Height, paint);
        }
        foreach (var item in _floating.Where(f => f.IsBehind)) item.Draw(canvas, _page!, x, _width, y);
    }

    public override void Draw(SKCanvas canvas, float x, float y)
    {
        foreach (var item in _floating.Where(f => f.PushesText)) item.Draw(canvas, _page!, x, _width, y);
        foreach (var (atom, at, width) in _items) atom.Draw(canvas, x + at, y + _padTop + _baseline, width);
        if (Box is { } box)
        {
            var (left, right, bottom) = (x + box.Left, x + box.Right, y + Height);
            Ink.Line(canvas, box.Borders.Left, left, y, left, bottom);
            Ink.Line(canvas, box.Borders.Right, right, y, right, bottom);
            Ink.Line(canvas, box.Borders.Top, left, y, right, y);
            Ink.Line(canvas, box.Borders.Bottom, left, bottom, right, bottom);
        }
        foreach (var item in _floating.Where(f => !f.IsBehind && !f.PushesText)) item.Draw(canvas, _page!, x, _width, y);
    }
}
