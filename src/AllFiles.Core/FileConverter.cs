using System.Text;
using Filee.Core.Conversion;
using Filee.Core.Presets;
using Filee.Engines.Hwp;
using Filee.Engines.Infrastructure;
using Filee.Engines.Office;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Exceptions;

namespace AllFiles.Core;

/// <summary>How a conversion ended.</summary>
public enum ConversionOutcome
{
    Done,
    /// <summary>It was saved, but the PDF has no text (a scan): the Word document only has pictures.</summary>
    DoneWithoutText,
    Cancelled,
    PasswordProtected,
    /// <summary>Only LibreOffice reads this file, and it is not installed.</summary>
    NeedsLibreOffice,
    Failed,
}

/// <param name="OutputPath">The new file, when there is one.</param>
/// <param name="Detail">What the engine said when it failed, not translated.</param>
public sealed record ConversionResult(ConversionOutcome Outcome, string? OutputPath = null, string? Detail = null);

/// <summary>
/// Converts files on this computer with the engines of Filee (<c>vendor/Filee</c>). To add a conversion, add its
/// engine to the catalog and its formats to <see cref="Targets"/>.
/// </summary>
public sealed class FileConverter : IAsyncDisposable
{
    private static readonly Dictionary<string, string> Targets = new(StringComparer.OrdinalIgnoreCase)
    {
        [".pdf"] = "docx",
        [".docx"] = "pdf",
        [".docm"] = "pdf",
        [".doc"] = "pdf",
    };

    private static readonly byte[] OleHeader = [0xD0, 0xCF, 0x11, 0xE0];

    private readonly ConverterCatalog _catalog;
    private readonly LibreOfficeConverter _libreOffice;
    private readonly JobQueue _queue;

    /// <param name="allowLibreOffice">False to use only the engines that come with the app.</param>
    public FileConverter(bool allowLibreOffice = true)
    {
        var data = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AllFiles");
        // Without this it would also use the engines of a Filee installed on the same computer.
        EngineEnvironment.DownloadRoot = Path.Combine(data, "engines");
        // LibreOffice draws Word documents much better than rhwp, so it goes first when it is installed.
        EngineEnvironment.LibreOfficeForDocuments = true;

        _libreOffice = new LibreOfficeConverter(new EngineEnvironment(data));
        List<IConverter> engines = [new DocxWriterConverter(), new MeasuredFontsConverter(), new RhwpConverter()];
        if (allowLibreOffice) engines.Insert(0, _libreOffice);
        _catalog = new ConverterCatalog(engines) { Priority = [.. engines.Select(e => e.Id)] };
        _queue = new JobQueue(_catalog);
    }

    /// <summary>The extensions it opens, with their dot.</summary>
    public static IReadOnlyCollection<string> Extensions => Targets.Keys;

    /// <summary>Whether Word documents go through the LibreOffice of this computer.</summary>
    public bool UsesLibreOffice => _catalog.All.Contains(_libreOffice) && _catalog.StatusOf(_libreOffice).IsAvailable;

    /// <summary>The format a file becomes, or null when the app does not convert it.</summary>
    public static string? TargetFor(string path) => Targets.GetValueOrDefault(Path.GetExtension(path));

    /// <summary>Converts a file. The original is never touched, and a file that was already there is never replaced.</summary>
    /// <param name="folder">Where to save it, or null for the folder of the original.</param>
    public async Task<ConversionResult> ConvertAsync(string path, string? folder = null, IProgress<double>? progress = null,
        CancellationToken cancellationToken = default)
    {
        if (TargetFor(path) is not { } target) return new(ConversionOutcome.Failed);

        var hasText = true;
        if (target == "pdf")
        {
            if (await Task.Run(() => CheckWord(path), CancellationToken.None) is { } problem) return new(problem);
        }
        else
        {
            try
            {
                hasText = await Task.Run(() => HasText(path), cancellationToken);
            }
            catch (PdfDocumentEncryptedException)
            {
                return new(ConversionOutcome.PasswordProtected);
            }
            catch (OperationCanceledException)
            {
                return new(ConversionOutcome.Cancelled);
            }
            catch (Exception)
            {
                // The engine reads more damaged files than this check: let it try.
            }
        }

        var job = new ConversionJob([path], new Preset
        {
            TargetFormat = target,
            Output = new OutputRule
            {
                Location = folder is null ? OutputLocation.SameFolder : OutputLocation.CustomFolder,
                CustomFolder = folder ?? "",
            },
        }, target);

        void Report(object? sender, ConversionJob updated)
        {
            if (ReferenceEquals(updated, job)) progress?.Report(job.Progress);
        }
        _queue.JobUpdated += Report;
        try
        {
            await using var cancellation = cancellationToken.Register(job.Cancel);
            await _queue.RunAsync(job);
        }
        finally
        {
            _queue.JobUpdated -= Report;
        }

        var file = job.Files[0];
        return file.State switch
        {
            FileState.Done when file.Outputs is [var output, ..] =>
                new(hasText ? ConversionOutcome.Done : ConversionOutcome.DoneWithoutText, output),
            FileState.Cancelled => new(ConversionOutcome.Cancelled),
            _ when file.ErrorKey is "error.no_route" or "error.needs_shaping" => new(ConversionOutcome.NeedsLibreOffice),
            _ => new(ConversionOutcome.Failed, Detail: file.ErrorDetail ?? file.ErrorKey),
        };
    }

    /// <summary>
    /// What keeps a Word file from being converted, if anything. LibreOffice takes any file it does not know for plain
    /// text, so a damaged one would become a PDF full of rubbish.
    /// </summary>
    private static ConversionOutcome? CheckWord(string path)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var start = new byte[4];
            var read = stream.ReadAtLeast(start, start.Length, throwOnEndOfStream: false);
            if (read < start.Length) return ConversionOutcome.Failed;
            if (start.AsSpan().StartsWith("PK"u8)) return null;

            var isOld = Path.GetExtension(path).Equals(".doc", StringComparison.OrdinalIgnoreCase);
            if (start.AsSpan().SequenceEqual(OleHeader))
            {
                if (isOld) return null;
                // Word wraps a document with a password in this older container.
                stream.Position = 0;
                var all = new byte[stream.Length];
                stream.ReadExactly(all);
                return all.AsSpan().IndexOf(Encoding.Unicode.GetBytes("EncryptedPackage")) >= 0
                    ? ConversionOutcome.PasswordProtected
                    : ConversionOutcome.Failed;
            }
            return isOld && start.AsSpan().SequenceEqual("{\\rtf"u8[..4]) ? null : ConversionOutcome.Failed;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return ConversionOutcome.Failed;
        }
    }

    private static bool HasText(string path)
    {
        using var pdf = PdfDocument.Open(path, new ParsingOptions { UseLenientParsing = true, SkipMissingFonts = true });
        return pdf.GetPages().Any(page => page.Letters.Any(letter => !string.IsNullOrWhiteSpace(letter.Value)));
    }

    public ValueTask DisposeAsync() => _queue.DisposeAsync();
}
