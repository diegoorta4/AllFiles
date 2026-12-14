using System.Buffers.Binary;
using AllFiles.Documents;
using SkiaSharp;
using UglyToad.PdfPig;

namespace AllFiles.Mobile.Tests;

/// <summary>Converts pictures, without the interface. They are red on the left and blue on the right.</summary>
public sealed class ImageTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("AllFilesTests").FullName;

    public void Dispose()
    {
        ImageConverter.SystemDecoder = null;
        Directory.Delete(_folder, recursive: true);
    }

    [Theory]
    [InlineData("jpg", "png")]
    [InlineData("jpg", "webp")]
    [InlineData("png", "jpg")]
    [InlineData("webp", "jpg")]
    [InlineData("gif", "png")]
    [InlineData("bmp", "jpg")]
    public async Task Pictures_change_format(string from, string to)
    {
        var input = Picture(from);
        Assert.Equal(from, DocumentConverter.FormatOf(input));
        Assert.Contains(to, DocumentConverter.TargetsFor(from));
        Assert.DoesNotContain(from, DocumentConverter.TargetsFor(from));

        var output = await ConvertAsync([input], to);

        Assert.Equal(to, DocumentConverter.FormatOf(output));
        using var result = SKBitmap.Decode(output);
        Assert.Equal((60, 40), (result.Width, result.Height));
        AssertClose(SKColors.Red, result.GetPixel(10, 20));
        AssertClose(SKColors.Blue, result.GetPixel(50, 20));
    }

    [Fact]
    public async Task What_was_transparent_becomes_white_in_a_jpg()
    {
        var input = Path.Combine(_folder, "a.png");
        using (var picture = new SKBitmap(20, 20))
        {
            picture.Erase(SKColors.Transparent);
            Save(picture, input, SKEncodedImageFormat.Png);
        }

        using var jpg = SKBitmap.Decode(await ConvertAsync([input], "jpg"));
        using var webp = SKBitmap.Decode(await ConvertAsync([input], "webp"));

        AssertClose(SKColors.White, jpg.GetPixel(10, 10));
        Assert.Equal(0, webp.GetPixel(10, 10).Alpha);
    }

    /// <summary>The eight ways to hold the camera. Red is at the left of the file: where does it have to be seen?</summary>
    [Theory]
    [InlineData(1, "left")]
    [InlineData(2, "right")]
    [InlineData(3, "right")]
    [InlineData(4, "left")]
    [InlineData(5, "top")]
    [InlineData(6, "top")]
    [InlineData(7, "bottom")]
    [InlineData(8, "bottom")]
    public async Task Photos_taken_with_the_phone_turned_come_out_upright(byte orientation, string red)
    {
        var input = WithExif(Picture("jpg"), orientation);

        using var png = SKBitmap.Decode(await ConvertAsync([input], "png"));
        AssertRedAt(png);

        var pdf = await ConvertAsync([input], "pdf");
#pragma warning disable CA1416 // the tests only run on a computer
        using var page = PDFtoImage.Conversion.ToImage(File.OpenRead(pdf), options: new(Dpi: 96));
#pragma warning restore CA1416
        // 60 × 40 pixels at their size, in the middle of the sheet.
        var (width, height) = orientation >= 5 ? (40, 60) : (60, 40);
        using var drawn = new SKBitmap(width, height);
        Assert.True(page.ExtractSubset(drawn, SKRectI.Create((page.Width - width) / 2, (page.Height - height) / 2, width, height)));
        AssertRedAt(drawn);

        void AssertRedAt(SKBitmap picture)
        {
            Assert.Equal(orientation >= 5, picture.Height > picture.Width);
            int w = picture.Width, h = picture.Height;
            var points = new Dictionary<string, SKPointI> { ["left"] = new(8, h / 2), ["right"] = new(w - 8, h / 2), ["top"] = new(w / 2, 8), ["bottom"] = new(w / 2, h - 8) };
            var opposite = red switch { "left" => "right", "right" => "left", "top" => "bottom", _ => "top" };
            AssertClose(SKColors.Red, picture.GetPixel(points[red].X, points[red].Y));
            AssertClose(SKColors.Blue, picture.GetPixel(points[opposite].X, points[opposite].Y));
        }
    }

    [Fact]
    public async Task Several_pictures_become_the_pages_of_a_pdf()
    {
        var tall = Path.Combine(_folder, "tall.png");
        using (var picture = new SKBitmap(1000, 3000)) Save(picture, tall, SKEncodedImageFormat.Png);

        var output = await ConvertAsync([Picture("jpg"), tall, Picture("webp"), Picture("gif")], "pdf");

        using var pdf = PdfDocument.Open(output);
        Assert.Equal(4, pdf.NumberOfPages);
        Assert.True(pdf.GetPage(1).Width > pdf.GetPage(1).Height);
        Assert.True(pdf.GetPage(2).Width < pdf.GetPage(2).Height);
        // The small one keeps its size and the big one fits.
        Assert.Equal(45, Assert.Single(pdf.GetPage(1).GetImages()).BoundingBox.Width, 1.0);
        Assert.Equal(842 - 56, Assert.Single(pdf.GetPage(2).GetImages()).BoundingBox.Height, 1.0);
    }

    [Fact]
    public async Task A_pdf_keeps_the_photo_untouched_but_not_its_metadata_nor_its_video()
    {
        var plain = File.ReadAllBytes(Picture("jpg"));
        var input = WithExif(Picture("jpg"), 1);
        File.AppendAllText(input, "the video of a moving photo");

        var pdf = File.ReadAllBytes(await ConvertAsync([input], "pdf")).AsSpan();

        Assert.True(pdf.IndexOf(plain) > 0);
        Assert.True(pdf.IndexOf("Exif"u8) < 0);
        Assert.True(pdf.IndexOf("moving photo"u8) < 0);
    }

    [Fact]
    public async Task Heic_photos_are_read_by_the_system()
    {
        var input = Path.Combine(_folder, "a.heic");
        File.WriteAllBytes(input, [0, 0, 0, 24, .. "ftypheic"u8, 0, 0, 0, 0]);
        Assert.Equal("heic", DocumentConverter.FormatOf(input));
        Assert.Equal(ConversionOutcome.Unreadable, (await TryAsync([input], "jpg")).Outcome);

        ImageConverter.SystemDecoder = _ => TwoColours();

        using var jpg = SKBitmap.Decode(await ConvertAsync([input], "jpg"));
        AssertClose(SKColors.Blue, jpg.GetPixel(50, 20));
        Assert.True((await TryAsync([input], "pdf")).IsDone);
    }

    [Fact]
    public async Task Pictures_that_cannot_be_converted_say_why_and_leave_nothing_behind()
    {
        var broken = Path.Combine(_folder, "broken.jpg");
        File.WriteAllBytes(broken, [0xFF, 0xD8, 0xFF, 0xE0, 1, 2, 3]);
        Assert.Equal(ConversionOutcome.Unreadable, (await TryAsync([broken], "png")).Outcome);
        Assert.Equal(ConversionOutcome.Unreadable, (await TryAsync([Picture("jpg"), broken], "pdf")).Outcome);

        var wide = Path.Combine(_folder, "wide.png");
        using (var picture = new SKBitmap(17_000, 2)) Save(picture, wide, SKEncodedImageFormat.Png);
        Assert.Equal(ConversionOutcome.TooLarge, (await TryAsync([wide], "webp")).Outcome);

        var huge = Path.Combine(_folder, "huge.bmp");
        File.WriteAllBytes(huge, Bmp(20_000, 20_000, []));
        Assert.Equal(ConversionOutcome.TooLarge, (await TryAsync([huge], "png")).Outcome);

        using var cancel = new CancellationTokenSource();
        cancel.Cancel();
        var cancelled = await DocumentConverter.ConvertAsync([Picture("jpg")], Path.Combine(_folder, "result.pdf"), _folder, null, cancel.Token);
        Assert.Equal(ConversionOutcome.Cancelled, cancelled.Outcome);

        Assert.Empty(Directory.GetFiles(_folder, "result.*"));
    }

    private Task<ConversionResult> TryAsync(string[] inputs, string target) =>
        DocumentConverter.ConvertAsync(inputs, Path.Combine(_folder, "result." + target), _folder, null, TestContext.Current.CancellationToken);

    private async Task<string> ConvertAsync(string[] inputs, string target)
    {
        var result = await TryAsync(inputs, target);
        Assert.True(result.IsDone, result.Detail);
        return Path.Combine(_folder, "result." + target);
    }

    private string Picture(string format) => Picture(_folder, format);

    internal static string Picture(string folder, string format)
    {
        var path = Path.Combine(folder, "picture." + format);
        using var picture = TwoColours();
        switch (format)
        {
            case "jpg": Save(picture, path, SKEncodedImageFormat.Jpeg); break;
            case "png": Save(picture, path, SKEncodedImageFormat.Png); break;
            case "webp": Save(picture, path, SKEncodedImageFormat.Webp); break;
            case "bmp":
                // From the bottom up, blue first, and each row a multiple of four bytes.
                var row = Enumerable.Range(0, 60).SelectMany(x => x < 30 ? new byte[] { 0, 0, 255 } : [255, 0, 0]);
                File.WriteAllBytes(path, Bmp(60, 40, [.. Enumerable.Repeat(row, 40).SelectMany(r => r)]));
                break;
            case "gif": File.WriteAllBytes(path, Gif()); break;
        }
        return path;
    }

    private static SKBitmap TwoColours()
    {
        var picture = new SKBitmap(new SKImageInfo(60, 40, SKImageInfo.PlatformColorType, SKAlphaType.Opaque));
        picture.Erase(SKColors.Red);
        picture.Erase(SKColors.Blue, SKRectI.Create(30, 0, 30, 40));
        return picture;
    }

    private static void Save(SKBitmap picture, string path, SKEncodedImageFormat format)
    {
        using var file = File.Create(path);
        Assert.True(picture.Encode(file, format, 95));
    }

    private static byte[] Bmp(int width, int height, byte[] pixels)
    {
        var header = new byte[54];
        "BM"u8.CopyTo(header);
        BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(2), 54 + pixels.Length);
        BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(10), 54);
        BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(14), 40);
        BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(18), width);
        BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(22), height);
        header[26] = 1;
        header[28] = 24;
        return [.. header, .. pixels];
    }

    /// <summary>Uncompressed: the table of codes is emptied before it grows, so every code takes three bits.</summary>
    private static byte[] Gif()
    {
        List<int> codes = [];
        for (var i = 0; i < 60 * 40; i++)
        {
            if (i % 2 == 0) codes.Add(4);
            codes.Add(i % 60 < 30 ? 0 : 1);
        }
        codes.Add(5);
        var data = new byte[(codes.Count * 3 + 7) / 8];
        for (var i = 0; i < codes.Count * 3; i++)
            if ((codes[i / 3] >> (i % 3) & 1) == 1) data[i / 8] |= (byte)(1 << (i % 8));
        return
        [
            .. "GIF89a"u8, 60, 0, 40, 0, 0x80, 0, 0, 255, 0, 0, 0, 0, 255,
            0x2C, 0, 0, 0, 0, 60, 0, 40, 0, 0, 2,
            .. data.Chunk(255).SelectMany(block => block.Prepend((byte)block.Length)), 0, 0x3B,
        ];
    }

    /// <summary>The same JPEG with how the camera was held.</summary>
    private static string WithExif(string path, byte orientation)
    {
        var jpeg = File.ReadAllBytes(path);
        byte[] exif = [.. "Exif\0\0MM\0*"u8, 0, 0, 0, 8, 0, 1, 0x01, 0x12, 0, 3, 0, 0, 0, 1, 0, orientation, 0, 0, 0, 0, 0, 0];
        File.WriteAllBytes(path, [0xFF, 0xD8, 0xFF, 0xE1, 0, (byte)(exif.Length + 2), .. exif, .. jpeg[2..]]);
        return path;
    }

    private static void AssertClose(SKColor expected, SKColor actual) =>
        Assert.True(Math.Abs(expected.Red - actual.Red) + Math.Abs(expected.Green - actual.Green) + Math.Abs(expected.Blue - actual.Blue) < 40, $"{actual} is not {expected}");
}
