using System.Text;
using AllFiles.Documents.Painting;
using Filee.Core.Conversion;
using Filee.Engines.Hwp.Hwpx;
using Filee.Engines.Hwp.Hwpx.Docx;
using Filee.Engines.Pdf;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Exceptions;

namespace AllFiles.Documents;

/// <summary>How a conversion ended.</summary>
public enum ConversionOutcome
{
    Done,
    /// <summary>It was saved, but the PDF has no text (a scan): the Word document only has pictures.</summary>
    DoneWithoutText,
    Cancelled,
    PasswordProtected,
    /// <summary>A Word document from before 2007 (.doc).</summary>
    TooOld,
    /// <summary>It is damaged or it is not what its name says.</summary>
    Unreadable,
    Failed,
}

/// <param name="Detail">What went wrong, not translated. Only to find the cause of a failure.</param>
public sealed record ConversionResult(ConversionOutcome Outcome, string? Detail = null)
{
    public bool IsDone => Outcome is ConversionOutcome.Done or ConversionOutcome.DoneWithoutText;
}

/// <summary>Converts between PDF and Word without leaving the device or using any other program.</summary>
public static class DocumentConverter
{
    public const string Pdf = "pdf";
    public const string Word = "docx";

    private static readonly byte[] OleHeader = [0xD0, 0xCF, 0x11, 0xE0];

    /// <summary>The format a file becomes, or null when it is none of the ones the app converts. The content decides, not the name.</summary>
    public static string? TargetFor(string path)
    {
        var start = Start(path, 1024);
        if (start.AsSpan().IndexOf("%PDF-"u8) >= 0) return Word;
        if (start.AsSpan().StartsWith("PK"u8) || start.AsSpan().StartsWith(OleHeader)) return Pdf;
        return Path.GetExtension(path).ToLowerInvariant() switch { ".pdf" => Word, ".docx" or ".docm" or ".doc" => Pdf, _ => null };
    }

    /// <summary>Converts <paramref name="input"/> into a new file at <paramref name="output"/>.</summary>
    /// <param name="workFolder">Where the pictures of the document are kept in the meantime. It is left empty.</param>
    public static async Task<ConversionResult> ConvertAsync(string input, string output, string workFolder,
        IProgress<double>? progress = null, CancellationToken cancellationToken = default)
    {
        var pictures = Path.Combine(workFolder, Guid.NewGuid().ToString("N"));
        try
        {
            return await Task.Run(() => Nesting.OnLargeStack(() => TargetFor(input) switch
            {
                Word => PdfToWord(input, output, pictures, progress, cancellationToken),
                Pdf => WordToPdf(input, output, pictures, progress, cancellationToken),
                _ => new ConversionResult(ConversionOutcome.Unreadable),
            }), CancellationToken.None);
        }
        catch (OperationCanceledException)
        {
            File.Delete(output);
            return new(ConversionOutcome.Cancelled);
        }
        catch (Exception e)
        {
            File.Delete(output);
            return new(e switch
            {
                PdfDocumentEncryptedException => ConversionOutcome.PasswordProtected,
                InvalidDataException or System.Xml.XmlException or PdfDocumentFormatException => ConversionOutcome.Unreadable,
                _ => ConversionOutcome.Failed,
            }, e is ConversionRefusedException refused ? refused.Message : $"{e.GetType().Name}: {e.Message}");
        }
        finally
        {
            if (Directory.Exists(pictures)) Directory.Delete(pictures, recursive: true);
        }
    }

    private static ConversionResult PdfToWord(string input, string output, string pictures, IProgress<double>? progress, CancellationToken cancellationToken)
    {
        progress?.Report(0.05);
        var hasText = HasText(input, cancellationToken);
        progress?.Report(0.3);
        var document = PdfDocumentReader.Read(input, pictures);
        cancellationToken.ThrowIfCancellationRequested();
        progress?.Report(0.8);
        DocxWriter.Write(document, output);
        progress?.Report(1);
        return new(hasText ? ConversionOutcome.Done : ConversionOutcome.DoneWithoutText);
    }

    private static ConversionResult WordToPdf(string input, string output, string pictures, IProgress<double>? progress, CancellationToken cancellationToken)
    {
        if (CheckWord(input) is { } problem) return new(problem);
        progress?.Report(0.05);
        var document = DocxReader.Read(input, pictures);
        cancellationToken.ThrowIfCancellationRequested();
        progress?.Report(0.3);
        using var file = File.Create(output);
        PdfPainter.Paint(document, file, progress is null ? null : new Part(progress, 0.3), cancellationToken);
        return new(ConversionOutcome.Done);
    }

    private static bool HasText(string path, CancellationToken cancellationToken)
    {
        using var pdf = PdfDocument.Open(path, new ParsingOptions { UseLenientParsing = true, SkipMissingFonts = true });
        foreach (var page in pdf.GetPages())
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (page.Letters.Any(letter => !string.IsNullOrWhiteSpace(letter.Value))) return true;
        }
        return false;
    }

    /// <summary>What keeps a Word file from being read, if anything.</summary>
    private static ConversionOutcome? CheckWord(string path)
    {
        if (!Start(path, 4).AsSpan().SequenceEqual(OleHeader)) return null;
        // Word wraps a new document with a password in the container of the old ones.
        return File.ReadAllBytes(path).AsSpan().IndexOf(Encoding.Unicode.GetBytes("EncryptedPackage")) >= 0
            ? ConversionOutcome.PasswordProtected
            : ConversionOutcome.TooOld;
    }

    private static byte[] Start(string path, int length)
    {
        using var stream = File.OpenRead(path);
        var start = new byte[length];
        return start[..stream.ReadAtLeast(start, length, throwOnEndOfStream: false)];
    }

    /// <summary>The second stretch of a progress that another step started.</summary>
    private sealed class Part(IProgress<double> whole, double start) : IProgress<double>
    {
        public void Report(double value) => whole.Report(start + (1 - start) * value);
    }
}
