using System.Runtime.Versioning;
using Android.Graphics;
using SkiaSharp;

namespace AllFiles.Android;

/// <summary>Reads the pictures that Android knows and Skia does not: HEIC and AVIF.</summary>
[SupportedOSPlatform("android28.0")]
internal static class SystemPictures
{
    public static SKBitmap? Decode(string path)
    {
        Bitmap? picture = null;
        try
        {
            picture = ImageDecoder.DecodeBitmap(ImageDecoder.CreateSource(new Java.IO.File(path)), new InMemory());
            // Pictures with more colours than usual come in another layout.
            if (picture.GetConfig() != Bitmap.Config.Argb8888)
            {
                var usual = picture.Copy(Bitmap.Config.Argb8888!, false);
                picture.Recycle();
                picture = usual;
            }
            return picture is null ? null : Copy(picture);
        }
        catch (Java.Lang.OutOfMemoryError)
        {
            throw new OutOfMemoryException();
        }
        catch (Java.IO.IOException)
        {
            return null; // damaged, or this phone does not know the format
        }
        finally
        {
            picture?.Recycle();
        }
    }

    private static SKBitmap Copy(Bitmap picture)
    {
        var alpha = picture.HasAlpha ? SKAlphaType.Premul : SKAlphaType.Opaque;
        var info = new SKImageInfo(picture.Width, picture.Height, SKColorType.Rgba8888, alpha, SKColorSpace.CreateSrgb());
        var pixels = picture.LockPixels();
        try
        {
            using var source = new SKPixmap(info, pixels, picture.RowBytes);
            var copy = new SKBitmap();
            if (!copy.TryAllocPixels(info)) throw new OutOfMemoryException();
            source.ReadPixels(info, copy.GetPixels(), copy.RowBytes);
            return copy;
        }
        finally
        {
            picture.UnlockPixels();
        }
    }

    /// <summary>In the memory of the app, where its pixels can be read, and with the colours of the rest of the pictures.</summary>
    private sealed class InMemory : Java.Lang.Object, ImageDecoder.IOnHeaderDecodedListener
    {
        public void OnHeaderDecoded(ImageDecoder decoder, ImageDecoder.ImageInfo info, ImageDecoder.Source source)
        {
            decoder.Allocator = ImageDecoderAllocator.Software;
            decoder.SetTargetColorSpace(ColorSpace.Get(ColorSpace.Named.Srgb!));
        }
    }
}
