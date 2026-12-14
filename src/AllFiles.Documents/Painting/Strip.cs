using SkiaSharp;

namespace AllFiles.Documents.Painting;

/// <summary>
/// A horizontal slice of a page: a line of text or a row of a table. Pages, table cells and headers are all strips one
/// under another. Lengths are in points.
/// </summary>
internal abstract class Strip
{
    public float Height { get; protected set; }

    /// <summary>Space above it, which is left out at the top of a page.</summary>
    public float Before { get; set; }

    /// <summary>Space below it, which may fall outside the page.</summary>
    public float After { get; set; }

    /// <summary>The footnotes that have to be at the bottom of the page this is on.</summary>
    public List<List<Strip>> Notes { get; } = [];

    /// <summary>What goes under the text: the colour of the cells and of the paragraphs.</summary>
    public abstract void DrawBack(SKCanvas canvas, float x, float y);

    public abstract void Draw(SKCanvas canvas, float x, float y);

    /// <summary>Cuts it so that the first part fits in <paramref name="height"/>. Null when it cannot be cut there.</summary>
    public virtual (Strip First, Strip Others)? Split(float height) => null;
}

internal static class Strips
{
    /// <summary>How tall they are together, without the space before the first one unless <paramref name="withFirst"/>.</summary>
    public static float HeightOf(IReadOnlyList<Strip> strips, bool withFirst = true)
    {
        var height = 0f;
        for (var i = 0; i < strips.Count; i++)
            height += (i > 0 || withFirst ? strips[i].Before : 0) + strips[i].Height + strips[i].After;
        return height;
    }

    public static void Draw(IReadOnlyList<Strip> strips, SKCanvas canvas, float x, float y, bool back)
    {
        foreach (var strip in strips)
        {
            y += strip.Before;
            if (back) strip.DrawBack(canvas, x, y);
            else strip.Draw(canvas, x, y);
            y += strip.Height + strip.After;
        }
    }
}
