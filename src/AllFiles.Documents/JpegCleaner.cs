namespace AllFiles.Documents;

/// <summary>
/// Takes out of a JPEG what is not the picture: the place and the date, and what phones add after the end, such as the
/// video of a moving photo. The picture itself does not change.
/// </summary>
internal static class JpegCleaner
{
    private const byte End = 0xD9;
    private const byte Scan = 0xDA;

    public static byte[] Clean(byte[] jpeg)
    {
        using var clean = new MemoryStream(jpeg.Length);
        clean.Write(jpeg, 0, 2);
        var at = 2;
        while (at + 4 <= jpeg.Length)
        {
            if (jpeg[at] != 0xFF) return jpeg; // it is damaged: whoever reads it will know better
            var marker = jpeg[at + 1];
            if (marker == 0xFF) // filling
            {
                at++;
                continue;
            }
            if (marker == End) break;
            var next = at + 2 + (jpeg[at + 2] << 8 | jpeg[at + 3]);
            if (next > jpeg.Length) return jpeg;
            if (marker == Scan) next = EndOfScan(jpeg, next);
            if (!IsExtra(marker, jpeg.AsSpan(at + 4, next - at - 4))) clean.Write(jpeg, at, next - at);
            at = next;
        }
        clean.Write([0xFF, End]);
        return clean.ToArray();
    }

    /// <summary>The data of the picture goes on until a marker that is not one of those that it may have inside.</summary>
    private static int EndOfScan(byte[] jpeg, int at)
    {
        while (at + 1 < jpeg.Length)
        {
            var found = Array.IndexOf(jpeg, (byte)0xFF, at);
            if (found < 0 || found + 1 >= jpeg.Length) break;
            if (jpeg[found + 1] is not (0x00 or 0xFF or >= 0xD0 and <= 0xD7)) return found;
            at = found + (jpeg[found + 1] == 0xFF ? 1 : 2);
        }
        return jpeg.Length;
    }

    private static bool IsExtra(byte marker, ReadOnlySpan<byte> content) => marker switch
    {
        0xE1 or 0xED or 0xFE => true, // Exif and XMP, IPTC and comments
        0xE2 => content.StartsWith("MPF"u8), // where the other pictures of the file are; the rest are colours
        _ => false,
    };
}
