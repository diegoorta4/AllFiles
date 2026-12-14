using System.IO.Compression;
using AllFiles.Core;
using PdfSharp.Pdf;
using PdfSharp.Pdf.IO;
using UglyToad.PdfPig.DocumentLayoutAnalysis.TextExtractor;

namespace AllFiles.Tests;

/// <summary>Converts real files with the real engines.</summary>
public sealed class FileConverterTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("AllFilesTests-").FullName;

    [Theory]
    [InlineData("a.pdf", "docx")]
    [InlineData("A.PDF", "docx")]
    [InlineData("a.docx", "pdf")]
    [InlineData("a.docm", "pdf")]
    [InlineData("a.doc", "pdf")]
    [InlineData("a.png", null)]
    [InlineData("a", null)]
    public void Knows_what_each_file_becomes(string file, string? target) => Assert.Equal(target, FileConverter.TargetFor(file));

    [Fact]
    public async Task Pdf_becomes_an_editable_word_document()
    {
        var source = Sample("presupuesto.pdf");
        await using var converter = new FileConverter();

        var result = await converter.ConvertAsync(source);

        Assert.Equal(ConversionOutcome.Done, result.Outcome);
        Assert.Equal(Path.Combine(_folder, "presupuesto.docx"), result.OutputPath);
        var text = DocxText(result.OutputPath!);
        Assert.Contains("María Muñoz Ibáñez", text);
        Assert.Contains("¿Dudas? ¡Escríbanos!", text);
        using var zip = ZipFile.OpenRead(result.OutputPath!);
        Assert.Contains(zip.Entries, e => e.FullName.StartsWith("word/media/"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Word_becomes_a_pdf_with_or_without_libreoffice(bool libreOffice)
    {
        var source = Sample("presupuesto.docx");
        await using var converter = new FileConverter(libreOffice);
        if (libreOffice && !converter.UsesLibreOffice) Assert.Skip("LibreOffice is not installed.");
        Assert.Equal(libreOffice, converter.UsesLibreOffice);

        var result = await converter.ConvertAsync(source);

        Assert.Equal(ConversionOutcome.Done, result.Outcome);
        var text = PdfText(result.OutputPath!);
        Assert.Contains("María Muñoz Ibáñez", text);
        Assert.Contains("4.284,00 €", text);
    }

    [Fact]
    public async Task Never_replaces_a_file_that_was_there()
    {
        var source = Sample("presupuesto.pdf");
        var existing = Path.Combine(_folder, "presupuesto.docx");
        File.WriteAllText(existing, "mío");
        await using var converter = new FileConverter();

        var result = await converter.ConvertAsync(source);

        Assert.Equal("mío", File.ReadAllText(existing));
        Assert.Equal(Path.Combine(_folder, "presupuesto (2).docx"), result.OutputPath);
    }

    [Fact]
    public async Task Saves_in_the_chosen_folder_and_reports_progress()
    {
        var source = Sample("presupuesto.pdf");
        var other = Directory.CreateDirectory(Path.Combine(_folder, "otra")).FullName;
        var progress = new List<double>();
        await using var converter = new FileConverter();

        var result = await converter.ConvertAsync(source, other, new Recorder(progress));

        Assert.Equal(Path.Combine(other, "presupuesto.docx"), result.OutputPath);
        Assert.Contains(progress, p => p is > 0 and < 1);
    }

    [Fact]
    public async Task A_scan_says_that_its_text_cannot_be_edited()
    {
        var path = Path.Combine(_folder, "escaneado.pdf");
        using (var pdf = new PdfDocument())
        {
            pdf.AddPage();
            pdf.Save(path);
        }
        await using var converter = new FileConverter();

        Assert.Equal(ConversionOutcome.DoneWithoutText, (await converter.ConvertAsync(path)).Outcome);
    }

    [Fact]
    public async Task A_password_is_told_apart_from_a_damaged_file()
    {
        var locked = Path.Combine(_folder, "clave.pdf");
        using (var pdf = PdfReader.Open(Sample("presupuesto.pdf"), PdfDocumentOpenMode.Modify))
        {
            pdf.SecuritySettings.UserPassword = "1234";
            pdf.Save(locked);
        }
        var damaged = Path.Combine(_folder, "roto.pdf");
        File.WriteAllText(damaged, "esto no es un PDF");
        var damagedWord = Path.Combine(_folder, "roto.docx");
        File.WriteAllText(damagedWord, "esto no es un Word");
        var lockedWord = Path.Combine(_folder, "clave.docx");
        File.WriteAllBytes(lockedWord, [0xD0, 0xCF, 0x11, 0xE0, .. new byte[64], .. System.Text.Encoding.Unicode.GetBytes("EncryptedPackage")]);
        await using var converter = new FileConverter();

        Assert.Equal(ConversionOutcome.PasswordProtected, (await converter.ConvertAsync(locked)).Outcome);
        Assert.Equal(ConversionOutcome.PasswordProtected, (await converter.ConvertAsync(lockedWord)).Outcome);
        Assert.Equal(ConversionOutcome.Failed, (await converter.ConvertAsync(damaged)).Outcome);
        Assert.Equal(ConversionOutcome.Failed, (await converter.ConvertAsync(damagedWord)).Outcome);
        Assert.Equal(ConversionOutcome.Failed, (await converter.ConvertAsync(Path.Combine(_folder, "no-existe.pdf"))).Outcome);
    }

    [Fact]
    public async Task An_old_word_file_asks_for_libreoffice()
    {
        var path = Path.Combine(_folder, "viejo.doc");
        File.WriteAllBytes(path, [0xD0, 0xCF, 0x11, 0xE0, 0xA1, 0xB1, 0x1A, 0xE1]);
        await using var converter = new FileConverter(allowLibreOffice: false);

        Assert.Equal(ConversionOutcome.NeedsLibreOffice, (await converter.ConvertAsync(path)).Outcome);
    }

    [Fact]
    public async Task Cancelling_leaves_nothing_behind()
    {
        var source = Sample("presupuesto.docx");
        using var cancel = new CancellationTokenSource();
        await using var converter = new FileConverter(allowLibreOffice: false);

        var running = converter.ConvertAsync(source, cancellationToken: cancel.Token);
        cancel.CancelAfter(300);

        Assert.Equal(ConversionOutcome.Cancelled, (await running).Outcome);
        Assert.Equal([source], Directory.GetFiles(_folder));
    }

    private string Sample(string name)
    {
        var path = Path.Combine(_folder, name);
        File.Copy(Path.Combine(AppContext.BaseDirectory, "Samples", name), path, overwrite: true);
        return path;
    }

    private static string DocxText(string path)
    {
        using var zip = ZipFile.OpenRead(path);
        using var reader = new StreamReader(zip.GetEntry("word/document.xml")!.Open());
        return string.Concat(System.Xml.Linq.XDocument.Load(reader).Descendants()
            .Where(e => e.Name.LocalName == "t").Select(e => e.Value));
    }

    private static string PdfText(string path)
    {
        using var pdf = UglyToad.PdfPig.PdfDocument.Open(path);
        return string.Join('\n', pdf.GetPages().Select(p => ContentOrderTextExtractor.GetText(p)));
    }

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private sealed class Recorder(List<double> values) : IProgress<double>
    {
        public void Report(double value) { lock (values) values.Add(value); }
    }
}
