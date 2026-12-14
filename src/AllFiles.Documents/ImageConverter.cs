using SkiaSharp;

namespace AllFiles.Documents;

/// <summary>Converts pictures to other formats, and one or several of them to a PDF.</summary>
public static class ImageConverter
{
    /// <summary>Four bytes each: more than these do not fit in the memory of most phones.</summary>
    private const long MaxPixels = 120_000_000;
    private const int Quality = 90;

    // In points: A4 with a margin of one centimetre.
    private const float PageShort = 595;
    private const float PageLong = 842;
    private const float Margin = 28;
    /// <summary>A pixel of a screen, 1/96 of an inch. Small pictures are not stretched beyond it.</summary>
    private const float LargestPixel = 0.75f;

    /// <summary>
    /// Reads the formats that Skia does not know, HEIC and AVIF, already upright. Null where the system does not read them.
    /// It returns null when the picture cannot be read.
    /// </summary>
    public static Func<string, SKBitmap?>? SystemDecoder { get; set; }

    /// <summary>The format of a picture by its first bytes, or null when it is not one.</summary>
    internal static string? FormatOf(ReadOnlySpan<byte> start)
    {
        if (start.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xD8, 0xFF])) return "jpg";
        if (start.StartsWith((ReadOnlySpan<byte>)[0x89, (byte)'P', (byte)'N', (byte)'G'])) return "png";
        if (start.StartsWith("GIF8"u8)) return "gif";
        if (start.Length < 12) return null;
        if (start.StartsWith("RIFF"u8) && start[8..].StartsWith("WEBP"u8)) return "webp";
        // Two letters are not enough: a text may start with them too. These four bytes are always zero.
        if (start.StartsWith("BM"u8) && start[6..10].IndexOfAnyExcept((byte)0) < 0) return "bmp";
        if (!start[4..].StartsWith("ftyp"u8)) return null;
        var brand = start[8..12];
        if (brand.SequenceEqual("avif"u8) || brand.SequenceEqual("avis"u8)) return "avif";
        return brand.StartsWith("hei"u8) || brand.StartsWith("hev"u8) || brand.SequenceEqual("mif1"u8) || brand.SequenceEqual("msf1"u8) ? "heic" : null;
    }

    /// <summary>Writes the picture in another format. Its metadata, such as the place where it was taken, is left out.</summary>
    internal static ConversionResult ToImage(string input, string output, string format, IProgress<double>? progress, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        progress?.Report(0.1);
        using var picture = Upright(input, opaque: format == "jpg");
        cancellationToken.ThrowIfCancellationRequested();
        progress?.Report(0.6);
        using (var file = File.Create(output))
        {
            var encoded = picture.Encode(file, format switch
            {
                "jpg" => SKEncodedImageFormat.Jpeg,
                "png" => SKEncodedImageFormat.Png,
                "webp" => SKEncodedImageFormat.Webp,
                _ => throw new ArgumentOutOfRangeException(nameof(format), format, null),
            }, Quality);
            // WebP does not go beyond 16383 pixels a side.
            if (!encoded) throw new PictureTooLargeException();
        }
        cancellationToken.ThrowIfCancellationRequested();
        progress?.Report(1);
        return new(ConversionOutcome.Done);
    }

    /// <summary>Writes a PDF with a picture on each page.</summary>
    internal static ConversionResult ToPdf(IReadOnlyList<string> inputs, string output, IProgress<double>? progress, CancellationToken cancellationToken)
    {
        using var file = File.Create(output);
        using var pdf = SKDocument.CreatePdf(file, new SKDocumentPdfMetadata
        {
            Creator = "AllFiles",
            Creation = DateTime.Now,
            Modified = DateTime.Now,
            RasterDpi = 300,
            EncodingQuality = 101, // without loss: the photos are already JPEG
        });
        for (var i = 0; i < inputs.Count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            using var picture = ForPdf(inputs[i], out var origin);
            var turned = IsTurned(origin);
            float width = turned ? picture.Height : picture.Width, height = turned ? picture.Width : picture.Height;
            var (pageWidth, pageHeight) = width > height ? (PageLong, PageShort) : (PageShort, PageLong);
            var scale = Math.Min(LargestPixel, Math.Min((pageWidth - 2 * Margin) / width, (pageHeight - 2 * Margin) / height));

            var canvas = pdf.BeginPage(pageWidth, pageHeight);
            canvas.Translate((pageWidth - width * scale) / 2, (pageHeight - height * scale) / 2);
            canvas.Scale(scale);
            canvas.Concat(ToUpright(origin, width, height));
            canvas.DrawImage(picture, 0, 0);
            pdf.EndPage();
            progress?.Report((i + 1.0) / inputs.Count);
        }
        pdf.Close();
        return new(ConversionOutcome.Done);
    }

    /// <summary>The picture as the PDF keeps it: photos as JPEG, the original one if possible, and the rest without any loss.</summary>
    private static SKImage ForPdf(string path, out SKEncodedOrigin origin)
    {
        var format = DocumentConverter.FormatOf(path);
        if (format == "jpg")
        {
            // Skia copies it as it is, without decoding it. The page turns it, because the PDF ignores its metadata.
            using (var codec = Open(path)) origin = codec.EncodedOrigin;
            using var original = SKData.CreateCopy(JpegCleaner.Clean(File.ReadAllBytes(path)));
            return SKImage.FromEncodedData(original) ?? throw new InvalidDataException("The JPEG cannot be read");
        }
        using var picture = Decode(path, out origin);
        if (format is "webp" or "heic" or "avif" && picture.AlphaType == SKAlphaType.Opaque)
        {
            using var photo = picture.Encode(SKEncodedImageFormat.Jpeg, Quality);
            if (photo is not null) return SKImage.FromEncodedData(photo);
        }
        picture.SetImmutable(); // so that the image shares its pixels
        return SKImage.FromBitmap(picture);
    }

    /// <summary>The pixels as they are seen, with the turn that cameras only write down already applied.</summary>
    private static SKBitmap Upright(string path, bool opaque)
    {
        var picture = Decode(path, out var origin);
        var fill = opaque && picture.AlphaType != SKAlphaType.Opaque;
        if (origin == SKEncodedOrigin.TopLeft && !fill) return picture;
        using (picture)
        {
            var turned = IsTurned(origin);
            var info = picture.Info.WithSize(turned ? picture.Height : picture.Width, turned ? picture.Width : picture.Height);
            if (opaque) info = info.WithAlphaType(SKAlphaType.Opaque);
            var upright = Allocate(info);
            using var canvas = new SKCanvas(upright);
            canvas.Clear(opaque ? SKColors.White : SKColors.Transparent);
            canvas.Concat(ToUpright(origin, info.Width, info.Height));
            canvas.DrawBitmap(picture, 0, 0);
            return upright;
        }
    }

    /// <summary>The pixels as the file keeps them. Only the first picture of an animation.</summary>
    private static SKBitmap Decode(string path, out SKEncodedOrigin origin)
    {
        if (DocumentConverter.FormatOf(path) is "heic" or "avif")
        {
            origin = SKEncodedOrigin.TopLeft;
            return SystemDecoder?.Invoke(path) ?? throw new InvalidDataException("The system cannot read this picture");
        }
        using var codec = Open(path);
        origin = codec.EncodedOrigin;
        var alpha = codec.Info.AlphaType == SKAlphaType.Opaque ? SKAlphaType.Opaque : SKAlphaType.Premul;
        var picture = Allocate(new SKImageInfo(codec.Info.Width, codec.Info.Height, SKImageInfo.PlatformColorType, alpha, SKColorSpace.CreateSrgb()));
        // A file that was cut short shows the part that it has, as everywhere else.
        if (codec.GetPixels(picture.Info, picture.GetPixels()) is SKCodecResult.Success or SKCodecResult.IncompleteInput) return picture;
        picture.Dispose();
        throw new InvalidDataException("The picture cannot be decoded");
    }

    private static SKCodec Open(string path) => SKCodec.Create(path) ?? throw new InvalidDataException("The picture cannot be read");

    private static SKBitmap Allocate(SKImageInfo info)
    {
        var picture = new SKBitmap();
        if ((long)info.Width * info.Height <= MaxPixels && picture.TryAllocPixels(info)) return picture;
        picture.Dispose();
        throw new PictureTooLargeException();
    }

    private static bool IsTurned(SKEncodedOrigin origin) => origin >= SKEncodedOrigin.LeftTop;

    /// <param name="width">Of the upright picture.</param>
    /// <param name="height">Of the upright picture.</param>
    private static SKMatrix ToUpright(SKEncodedOrigin origin, float width, float height) => origin switch
    {
        SKEncodedOrigin.TopRight => new(-1, 0, width, 0, 1, 0, 0, 0, 1),
        SKEncodedOrigin.BottomRight => new(-1, 0, width, 0, -1, height, 0, 0, 1),
        SKEncodedOrigin.BottomLeft => new(1, 0, 0, 0, -1, height, 0, 0, 1),
        SKEncodedOrigin.LeftTop => new(0, 1, 0, 1, 0, 0, 0, 0, 1),
        SKEncodedOrigin.RightTop => new(0, -1, width, 1, 0, 0, 0, 0, 1),
        SKEncodedOrigin.RightBottom => new(0, -1, width, -1, 0, height, 0, 0, 1),
        SKEncodedOrigin.LeftBottom => new(0, 1, 0, -1, 0, height, 0, 0, 1),
        _ => SKMatrix.Identity,
    };
}

internal sealed class PictureTooLargeException : Exception;
