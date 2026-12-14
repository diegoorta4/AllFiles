using Filee.Engines.Hwp.Hwpx;
using Filee.Engines.Infrastructure;
using SkiaSharp;
using SkiaSharp.HarfBuzz;

namespace AllFiles.Documents.Painting;

internal enum AtomKind { Word, Space, Tab, Break, Object }

/// <summary>The smallest piece of a line: a word, a space, a tab or something drawn, such as a picture.</summary>
internal sealed class Atom
{
    private readonly record struct Glyphs(SKFont Font, ushort[] Ids, SKPoint[] Positions);

    private readonly List<Glyphs> _glyphs = [];
    private FontSubset? _fonts;
    private Action<SKCanvas, float, float>? _draw;
    private float _rise;

    public AtomKind Kind { get; private init; }
    public HCharFormat Format { get; private init; }
    public string Text { get; private init; } = "";

    /// <summary>Address, or "#" and the name of a bookmark.</summary>
    public string? Link { get; init; }

    /// <summary>Name of a bookmark that points here.</summary>
    public string? Bookmark { get; init; }

    public HNote? Note { get; init; }
    public float Width { get; set; }

    /// <summary>Size of the letters in points, which decides the height of the line. 0 for pictures.</summary>
    public float Size { get; private init; }
    public float Ascent { get; private set; }
    public float Descent { get; private set; }

    /// <summary>Whether a line can end just before this one.</summary>
    public bool CanBreakBefore { get; set; }

    /// <summary>-1 from right to left, 1 from left to right, 0 either way (spaces).</summary>
    public int Direction { get; private set; }

    /// <summary>The character that fills a tab up to its stop, if any.</summary>
    public string Leader { get; set; } = "NONE";

    public static float SizeOf(HCharFormat format) => (format.Size ?? 1000) / 100f;

    /// <param name="fonts">Keeps count of the letters used. Without it the text can only be measured.</param>
    public static Atom ForText(string text, HCharFormat format, FontSubset? fonts = null, string? link = null, HNote? note = null)
    {
        var size = SizeOf(format);
        var raised = format.Superscript == true || format.Subscript == true;
        var atom = new Atom
        {
            Kind = text.All(c => c is ' ' or '\u3000') ? AtomKind.Space : AtomKind.Word,
            Text = text,
            Format = format,
            Link = link,
            Note = note,
            _fonts = fonts,
            Size = size,
            Direction = ComplexScripts.Direction(text),
            _rise = format.Superscript == true ? size * 0.35f : format.Subscript == true ? -size * 0.14f : 0,
        };
        atom.Measure(raised ? size * 0.65f : size);
        return atom;
    }

    public static Atom ForTab(HCharFormat format, FontSubset? fonts = null)
    {
        // The dots or dashes that may fill it.
        if (fonts is not null) _ = ForText(".-", format, fonts);
        var tab = WithHeight(AtomKind.Tab, format);
        tab._fonts = fonts;
        return tab;
    }

    public static Atom ForBreak(HCharFormat format) => WithHeight(AtomKind.Break, format);

    /// <summary>Something that stands on the line like a letter. The bookmark of an empty one marks a place.</summary>
    public static Atom ForObject(float width, float height, Action<SKCanvas, float, float>? draw, string? link = null, string? bookmark = null) =>
        new() { Kind = AtomKind.Object, Width = width, Ascent = height, _draw = draw, Link = link, Bookmark = bookmark };

    private static Atom WithHeight(AtomKind kind, HCharFormat format)
    {
        var (bold, italic) = (format.Bold == true, format.Italic == true);
        var (ascent, descent) = HeightOf(FontBook.Find(format.Font, bold, italic), SizeOf(format));
        return new Atom { Kind = kind, Format = format, Size = SizeOf(format), Ascent = ascent, Descent = descent };
    }

    private static (float Ascent, float Descent) HeightOf(SKTypeface face, float size)
    {
        using var font = new SKFont(face, size);
        return (-font.Metrics.Ascent, font.Metrics.Descent);
    }

    private void Measure(float size)
    {
        var (bold, italic) = (Format.Bold == true, Format.Italic == true);
        var first = FontBook.Find(Format.Font, bold, italic);
        (Ascent, Descent) = HeightOf(first, Size);
        // Word's spacing is a percentage of the letter size here.
        var spacing = (Format.Spacing ?? 0) / 100f * Size;
        var x = 0f;
        foreach (var (text, face) in FontBook.Split(Text, first, bold, italic))
        {
            var font = new SKFont(face, size)
            {
                Subpixel = true,
                LinearMetrics = true,
                Hinting = SKFontHinting.None,
                Embolden = bold && !face.IsBold,
                SkewX = italic && !face.IsItalic ? -0.2f : 0,
            };
            if (ComplexScripts.Contains(text))
            {
                using var shaper = new SKShaper(face);
                var shaped = shaper.Shape(text, x, 0, font);
                _glyphs.Add(new(font, [.. shaped.Codepoints.Select(c => (ushort)c)], shaped.Points));
                x += shaped.Width;
                continue;
            }
            var ids = font.GetGlyphs(text);
            var widths = font.GetGlyphWidths(ids);
            var positions = new SKPoint[ids.Length];
            for (var i = 0; i < ids.Length; i++)
            {
                positions[i] = new(x, 0);
                x += widths[i] + spacing;
            }
            _glyphs.Add(new(font, ids, positions));
        }
        Width = x;
        if (_fonts is null) return;
        foreach (var (font, ids, _) in _glyphs) _fonts.Use(font.Typeface, ids);
    }

    /// <summary>Draws it with its left end at <paramref name="x"/> on the line's base.</summary>
    /// <param name="width">Its width on the line, which is more than its own for the spaces of a justified line.</param>
    public void Draw(SKCanvas canvas, float x, float baseline, float width)
    {
        if (Bookmark is not null)
        {
            using var name = SKData.CreateCopy(System.Text.Encoding.UTF8.GetBytes(Bookmark + "\0"));
            canvas.DrawNamedDestinationAnnotation(new(x, baseline - 12), name);
        }
        if (Format.Shade is { } shade && Kind is not AtomKind.Break)
        {
            using var paint = Ink.Fill(shade);
            canvas.DrawRect(x, baseline - Ascent, width, Ascent + Descent, paint);
        }
        _draw?.Invoke(canvas, x, baseline - Ascent);

        using var ink = Ink.Fill(Format.Color ?? "#000000");
        foreach (var (whole, ids, positions) in _glyphs)
        {
            if (ids.Length == 0 || _fonts is null) continue;
            if (_fonts.For(whole.Typeface) is not { } face)
            {
                DrawShapes(canvas, whole, ids, positions, x, baseline - _rise, ink);
                continue;
            }
            using var font = new SKFont(face, whole.Size)
            {
                Subpixel = true, LinearMetrics = true, Hinting = SKFontHinting.None, Embolden = whole.Embolden, SkewX = whole.SkewX,
            };
            using var builder = new SKTextBlobBuilder();
            builder.AddPositionedRun(ids, font, positions);
            using var blob = builder.Build();
            if (blob is not null) canvas.DrawText(blob, x, baseline - _rise, ink);
        }
        if (Kind == AtomKind.Tab && Leader != "NONE") DrawLeader(canvas, x, baseline, width, ink);

        var thickness = Math.Max(0.4f, Size * 0.05f);
        if (Format.Underline == true && Kind is not AtomKind.Break) canvas.DrawRect(x, baseline + Size * 0.1f, width, thickness, ink);
        if (Format.Strike == true && Kind is not AtomKind.Break) canvas.DrawRect(x, baseline - Size * 0.28f, width, thickness, ink);

        if (Link is null) return;
        var area = new SKRect(x, baseline - Ascent, x + width, baseline + Descent);
        using var target = SKData.CreateCopy(System.Text.Encoding.UTF8.GetBytes((Link.StartsWith('#') ? Link[1..] : Link) + "\0"));
        if (Link.StartsWith('#')) canvas.DrawLinkDestinationAnnotation(area, target);
        else canvas.DrawUrlAnnotation(area, target);
    }

    private static void DrawShapes(SKCanvas canvas, SKFont font, ushort[] ids, SKPoint[] positions, float x, float y, SKPaint ink)
    {
        for (var i = 0; i < ids.Length; i++)
        {
            using var shape = font.GetGlyphPath(ids[i]);
            if (shape is null) continue;
            shape.Transform(SKMatrix.CreateTranslation(x + positions[i].X, y + positions[i].Y));
            canvas.DrawPath(shape, ink);
        }
    }

    private void DrawLeader(SKCanvas canvas, float x, float baseline, float width, SKPaint ink)
    {
        if (Leader == "SOLID")
        {
            canvas.DrawRect(x, baseline + Size * 0.1f, width, Math.Max(0.4f, Size * 0.05f), ink);
            return;
        }
        var mark = ForText(Leader == "DASH" ? "-" : ".", Format with { Underline = false, Strike = false, Shade = null }, _fonts);
        // Counted from the edge of the page, so the dots of one line are under those of the line above.
        for (var at = MathF.Ceiling((x + 1) / mark.Width) * mark.Width; at + mark.Width <= x + width - 1; at += mark.Width)
            mark.Draw(canvas, at, baseline, mark.Width);
    }
}
