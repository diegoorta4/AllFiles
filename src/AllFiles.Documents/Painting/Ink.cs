using Filee.Engines.Hwp.Hwpx;
using SkiaSharp;

namespace AllFiles.Documents.Painting;

/// <summary>Borders, colours and shapes.</summary>
internal static class Ink
{
    public static SKColor Color(string? hex) => SKColor.TryParse(hex, out var color) ? color : SKColors.Black;

    public static SKPaint Fill(string? hex) => new() { Color = Color(hex), IsAntialias = true };

    public static float Width(HBorder border) => border.Style == HBorderStyle.None ? 0 : Math.Max(0.25f, (float)(border.WidthMm * 72 / 25.4));

    public static void Line(SKCanvas canvas, HBorder border, float x1, float y1, float x2, float y2)
    {
        if (border.Style == HBorderStyle.None) return;
        using var paint = Pen(border);
        if (border.Style != HBorderStyle.Double)
        {
            canvas.DrawLine(x1, y1, x2, y2, paint);
            return;
        }
        var gap = paint.StrokeWidth;
        var (dx, dy) = Math.Abs(y2 - y1) < 0.01f ? (0f, gap) : (gap, 0f);
        canvas.DrawLine(x1 - dx, y1 - dy, x2 - dx, y2 - dy, paint);
        canvas.DrawLine(x1 + dx, y1 + dy, x2 + dx, y2 + dy, paint);
    }

    public static void Shape(SKCanvas canvas, SKRect box, HShapeKind kind, string? fill, HGradient? gradient, HBorder line, int cornerRatio)
    {
        var corner = Math.Min(box.Width, box.Height) * Math.Clamp(cornerRatio, 0, 100) / 200f;
        if (fill is not null || gradient is { Colors.Count: > 0 })
        {
            using var paint = Fill(fill ?? gradient!.Colors[0]);
            if (gradient is { Colors.Count: > 1 })
            {
                var angle = gradient.Angle * Math.PI / 180;
                var (dx, dy) = ((float)Math.Sin(angle) * box.Width / 2, (float)Math.Cos(angle) * box.Height / 2);
                paint.Shader = SKShader.CreateLinearGradient(new(box.MidX - dx, box.MidY - dy), new(box.MidX + dx, box.MidY + dy),
                    [.. gradient.Colors.Select(Color)], SKShaderTileMode.Clamp);
            }
            Draw(paint);
        }
        if (line.Style == HBorderStyle.None) return;
        using var pen = Pen(line);
        Draw(pen);

        void Draw(SKPaint paint)
        {
            if (kind == HShapeKind.Ellipse) canvas.DrawOval(box, paint);
            else canvas.DrawRoundRect(box, corner, corner, paint);
        }
    }

    private static SKPaint Pen(HBorder border)
    {
        var width = Width(border);
        return new SKPaint
        {
            Color = Color(border.Color),
            IsAntialias = true,
            IsStroke = true,
            StrokeWidth = width,
            PathEffect = border.Style switch
            {
                HBorderStyle.Dash => SKPathEffect.CreateDash([width * 4, width * 3], 0),
                HBorderStyle.Dot => SKPathEffect.CreateDash([width, width * 1.5f], 0),
                HBorderStyle.DashDot => SKPathEffect.CreateDash([width * 4, width * 2, width, width * 2], 0),
                _ => null,
            },
        };
    }
}
