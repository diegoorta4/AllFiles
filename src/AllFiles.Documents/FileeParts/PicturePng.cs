using Microsoft.Extensions.Logging;
using SkiaSharp;

namespace Filee.Engines.Hwp.Hwpx;

/// <summary>Filee's class of the same name, with Skia: pictures that Word may not show become PNG.</summary>
internal static class PicturePng
{
    /// <summary>Writes the picture as PNG, or a grey dot that the document stretches over its place, and returns false.</summary>
    public static bool Write(string path, Stream target, ILogger logger)
    {
        using var picture = SKBitmap.Decode(path);
        if (picture is not null) return picture.Encode(target, SKEncodedImageFormat.Png, 100);

        logger.LogWarning("The picture {Picture} can't be decoded here: a grey box takes its place", Path.GetFileName(path));
        using var box = new SKBitmap(1, 1);
        box.Erase(new SKColor(0xE6, 0xE6, 0xE6));
        box.Encode(target, SKEncodedImageFormat.Png, 100);
        return false;
    }
}
