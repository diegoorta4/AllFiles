using Filee.Engines.Hwp.Hwpx;
using SkiaSharp;

namespace AllFiles.Documents.Painting;

/// <summary>The measures of one page, in points from its top left corner.</summary>
internal sealed class Frame(HPage page)
{
    public float Width { get; } = page.Width / 100f;
    public float Height { get; } = page.Height / 100f;
    public float Left { get; } = (page.Left + page.Gutter) / 100f;
    public float Right { get; } = (page.Width - page.Right) / 100f;

    /// <summary>Where the text starts and ends. A tall header or footer takes room from it.</summary>
    public float BodyTop { get; set; } = (page.Top + page.Header) / 100f;
    public float BodyBottom { get; set; } = (page.Height - page.Bottom - page.Footer) / 100f;

    /// <summary>Where the header starts and the footer ends.</summary>
    public float HeaderTop { get; } = page.Top / 100f;
    public float FooterBottom { get; } = (page.Height - page.Bottom) / 100f;
}

/// <summary>A picture, a box or a drawing that is not on a line but at some place of the page.</summary>
internal sealed class Floating(HAnchor anchor, float width, float height, Action<SKCanvas, float, float> draw)
{
    public bool IsBehind => anchor.Wrap == "BEHIND_TEXT";

    /// <summary>Whether the text has to keep away from it.</summary>
    public bool PushesText => anchor.Wrap is "SQUARE" or "TOP_AND_BOTTOM";
    public bool TakesWholeWidth => anchor.Wrap == "TOP_AND_BOTTOM";

    /// <summary>Its place on the page, for a paragraph that starts at <paramref name="y"/> in a column.</summary>
    public SKRect Place(Frame frame, float columnX, float columnWidth, float y)
    {
        var (left, right) = anchor.HorizontalRelativeTo switch
        {
            "PAPER" => (0, frame.Width),
            "PAGE" => (frame.Left, frame.Right),
            _ => (columnX, columnX + columnWidth),
        };
        var offset = anchor.HorizontalOffset / 100f;
        var x = anchor.HorizontalAlign switch
        {
            "CENTER" => (left + right - width) / 2 + offset,
            "RIGHT" or "OUTSIDE" => right - width - offset,
            _ => left + offset,
        };

        var (top, bottom) = anchor.VerticalRelativeTo switch
        {
            "PAPER" => (0, frame.Height),
            "PAGE" => (frame.BodyTop, frame.BodyBottom),
            _ => (y, y + height),
        };
        offset = anchor.VerticalOffset / 100f;
        var at = anchor.VerticalAlign switch
        {
            "CENTER" => (top + bottom - height) / 2 + offset,
            "BOTTOM" or "OUTSIDE" => bottom - height - offset,
            _ => top + offset,
        };
        // Word does not let what hangs from a paragraph fall off the page.
        if (anchor.VerticalRelativeTo is not ("PAPER" or "PAGE") && at + height > frame.Height) at = Math.Max(0, frame.Height - height);
        return SKRect.Create(x, at, width, height);
    }

    public void Draw(SKCanvas canvas, Frame frame, float columnX, float columnWidth, float y)
    {
        var place = Place(frame, columnX, columnWidth, y);
        draw(canvas, place.Left, place.Top);
    }
}
