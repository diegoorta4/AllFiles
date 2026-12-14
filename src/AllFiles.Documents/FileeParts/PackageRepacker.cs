namespace Filee.Engines.Office;

/// <summary>How much a Word document may unpack to. Filee allows 2 GB; a phone has much less room.</summary>
internal static class PackageRepacker
{
    private const long MaxUnpackedBytes = 512L * 1024 * 1024;

    public static long MaxUnpacked(string path) => Math.Max(MaxUnpackedBytes, 2 * new FileInfo(path).Length);
}
