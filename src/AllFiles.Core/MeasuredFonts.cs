using System.IO.Compression;
using System.Xml.Linq;
using Filee.Core.Conversion;
using Filee.Engines.Hwp.Hwpx;
using SkiaSharp;

namespace AllFiles.Core;

/// <summary>
/// Filee's first step from Word to PDF without LibreOffice, with fonts that rhwp (the second step) can draw. rhwp has
/// its own table of letter widths. With any other font, such as Aptos, the default one in Word since 2023, or with one
/// that is not installed, it stretches and squeezes every letter. Those are changed for one of the same kind.
/// </summary>
internal sealed class MeasuredFontsConverter : IConverter
{
    private readonly HwpxConverter _inner = new();

    public string Id => _inner.Id;
    public string DisplayName => _inner.DisplayName;
    public IReadOnlyList<ConversionEdge> Edges => _inner.Edges;
    public int MaxParallelism => _inner.MaxParallelism;
    public EngineStatus GetStatus() => _inner.GetStatus();

    public async Task<IReadOnlyList<string>> ConvertAsync(ConversionStep step, IProgress<double>? progress, CancellationToken cancellationToken)
    {
        var outputs = await _inner.ConvertAsync(step, progress, cancellationToken);
        var families = MeasuredFonts.Families(step.InputPath);
        foreach (var output in outputs) MeasuredFonts.Apply(output, families, MeasuredFonts.IsInstalled);
        return outputs;
    }
}

internal static class MeasuredFonts
{
    private static readonly XNamespace Hh = "http://www.hancom.co.kr/hwpml/2011/head";
    private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";

    /// <summary>Common fonts in rhwp 0.8.7's table. Check it again when rhwp is updated.</summary>
    private static readonly HashSet<string> Measured = new(StringComparer.OrdinalIgnoreCase)
    {
        "Arial", "Arial Black", "Arial Narrow", "Book Antiqua", "Bookman Old Style", "Calibri", "Calibri Light", "Cambria",
        "Cambria Math", "Candara", "Century Gothic", "Comic Sans MS", "Consolas", "Constantia", "Corbel", "Courier New",
        "Franklin Gothic Book", "Garamond", "Georgia", "Impact", "Lucida Console", "Palatino Linotype", "Segoe UI",
        "Tahoma", "Times New Roman", "Trebuchet MS", "Verdana",
    };

    /// <summary>The kind of each font (roman, swiss, modern...), as the Word document itself says.</summary>
    public static Dictionary<string, string> Families(string docx)
    {
        var families = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            using var zip = ZipFile.OpenRead(docx);
            if (zip.GetEntry("word/fontTable.xml") is not { } entry) return families;
            using var stream = entry.Open();
            foreach (var font in XDocument.Load(stream).Descendants(W + "font"))
                if ((string?)font.Attribute(W + "name") is { } name && (string?)font.Element(W + "family")?.Attribute(W + "val") is { } family)
                    families[name] = family;
        }
        catch (Exception e) when (e is InvalidDataException or System.Xml.XmlException)
        {
            // Without the kinds, the fonts that have to change become Arial.
        }
        return families;
    }

    /// <summary>Changes the fonts of an HWPX file that rhwp would draw badly.</summary>
    public static void Apply(string hwpx, IReadOnlyDictionary<string, string> families, Func<string, bool> isInstalled)
    {
        using var zip = ZipFile.Open(hwpx, ZipArchiveMode.Update);
        if (zip.GetEntry("Contents/header.xml") is not { } entry) return;
        using var stream = entry.Open();
        var header = XDocument.Load(stream, LoadOptions.PreserveWhitespace);

        var changed = false;
        foreach (var font in header.Descendants(Hh + "font"))
        {
            if ((string?)font.Attribute("face") is not { } face || Replacement(face, families, isInstalled) is not { } other) continue;
            font.SetAttributeValue("face", other);
            changed = true;
        }
        if (!changed) return;
        stream.SetLength(0);
        header.Save(stream, SaveOptions.DisableFormatting);
    }

    /// <summary>The font to use instead, or null to keep it.</summary>
    internal static string? Replacement(string face, IReadOnlyDictionary<string, string> families, Func<string, bool> isInstalled)
    {
        // The Asian fonts have rules of their own in Filee.
        if (face.Any(c => c > 0x7F) || HasAsianLetters(face)) return null;
        if (Measured.Contains(face) && isInstalled(face)) return null;
        return families.GetValueOrDefault(face) switch
        {
            "roman" => "Times New Roman",
            "modern" => "Courier New",
            _ => "Arial",
        };
    }

    public static bool IsInstalled(string face)
    {
        using var typeface = SKFontManager.Default.MatchFamily(face);
        if (typeface is not null) return true;
        // Windows lists Calibri Light as a weight of Calibri.
        return face.EndsWith(" Light", StringComparison.OrdinalIgnoreCase) && IsInstalled(face[..^6]);
    }

    private static bool HasAsianLetters(string face)
    {
        using var typeface = SKFontManager.Default.MatchFamily(face);
        return typeface is not null && (typeface.GetGlyph('中') != 0 || typeface.GetGlyph('가') != 0);
    }
}
