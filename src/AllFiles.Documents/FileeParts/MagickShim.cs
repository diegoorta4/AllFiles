// The few members of Magick.NET that the linked files of Filee use, done with Skia. Magick.NET has no Android version.
// Same names, so those files compile without changes.

using SkiaSharp;

namespace ImageMagick;

/// <summary>The file is not a picture that can be read here.</summary>
internal class MagickException(string message) : Exception(message);

/// <summary>Size of a picture, without decoding it.</summary>
internal sealed class MagickImageInfo
{
    public MagickImageInfo(string path)
    {
        using var codec = SKCodec.Create(path) ?? throw new MagickException($"{Path.GetFileName(path)} is not a known picture.");
        (Width, Height) = ((uint)codec.Info.Width, (uint)codec.Info.Height);
    }

    public uint Width { get; }
    public uint Height { get; }
}

internal readonly record struct MagickGeometry(int X, int Y, uint Width, uint Height);

/// <summary>A picture that can be cropped and saved.</summary>
internal sealed class MagickImage : IDisposable
{
    private SKBitmap _bitmap;

    public MagickImage(string path) =>
        _bitmap = SKBitmap.Decode(path) ?? throw new MagickException($"{Path.GetFileName(path)} is not a known picture.");

    public uint Width => (uint)_bitmap.Width;
    public uint Height => (uint)_bitmap.Height;

    public void Crop(MagickGeometry area)
    {
        var part = SKRectI.Create(area.X, area.Y, (int)area.Width, (int)area.Height);
        part.Intersect(_bitmap.Info.Rect);
        var cropped = new SKBitmap(_bitmap.Info.WithSize(Math.Max(1, part.Width), Math.Max(1, part.Height)));
        using (var canvas = new SKCanvas(cropped)) canvas.DrawBitmap(_bitmap, -part.Left, -part.Top);
        _bitmap.Dispose();
        _bitmap = cropped;
    }

    public void ResetPage() { }

    /// <summary>Saves it as JPEG or PNG. Any other extension also gets a PNG: what reads it looks at the content.</summary>
    public void Write(string path)
    {
        var isJpeg = Path.GetExtension(path).ToLowerInvariant() is ".jpg" or ".jpeg";
        using var file = File.Create(path);
        if (!_bitmap.Encode(file, isJpeg ? SKEncodedImageFormat.Jpeg : SKEncodedImageFormat.Png, 92))
            throw new MagickException($"{Path.GetFileName(path)} could not be written.");
    }

    public void Dispose() => _bitmap.Dispose();
}
