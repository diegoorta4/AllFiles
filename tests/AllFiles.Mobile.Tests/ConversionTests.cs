using System.IO.Compression;
using System.Text;
using System.Xml.Linq;
using AllFiles.Documents;
using SkiaSharp;
using UglyToad.PdfPig;

namespace AllFiles.Mobile.Tests;

/// <summary>Converts real files, without the interface.</summary>
public sealed class ConversionTests : IDisposable
{
    private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";

    private readonly string _folder = Directory.CreateTempSubdirectory("AllFilesTests").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    internal static string Sample(string name) => Path.Combine(AppContext.BaseDirectory, "Samples", name);

    [Fact]
    public async Task Word_becomes_a_pdf_whose_text_can_be_copied()
    {
        var output = Path.Combine(_folder, "a.pdf");

        var result = await ConvertAsync(Sample("presupuesto.docx"), output);

        Assert.Equal(ConversionOutcome.Done, result.Outcome);
        var text = TextOf(output);
        Assert.Contains("Presupuesto de reforma nº 2026/147", text);
        Assert.Contains("María Muñoz Ibáñez", text);
        Assert.Contains("4.284,00 €", text);
    }

    [Fact]
    public async Task Pdfs_only_carry_the_letters_they_use()
    {
        var output = Path.Combine(_folder, "a.pdf");

        await ConvertAsync(Word(Paragraph("Hola, mundo")), output);

        Assert.InRange(new FileInfo(output).Length, 1, 60_000);
    }

    [Fact]
    public async Task A_long_document_gets_the_pages_it_needs()
    {
        var output = Path.Combine(_folder, "a.pdf");
        var body = string.Concat(Enumerable.Range(1, 300).Select(i => Paragraph($"Párrafo número {i}.")));

        await ConvertAsync(Word(body), output);

        using var pdf = PdfDocument.Open(output);
        Assert.InRange(pdf.NumberOfPages, 5, 12);
        Assert.Contains("300.", pdf.GetPage(pdf.NumberOfPages).Text);
    }

    [Fact]
    public async Task Letters_from_other_alphabets_do_not_stop_the_conversion()
    {
        var output = Path.Combine(_folder, "a.pdf");

        var result = await ConvertAsync(Word(Paragraph("Ελληνικά Русский שלום مرحبا 日本語 😀")), output);

        Assert.True(result.IsDone, result.Detail);
        Assert.Contains("Русский", TextOf(output));
    }

    [Fact]
    public async Task Pdf_becomes_a_word_document_with_text_and_a_table()
    {
        var output = Path.Combine(_folder, "a.docx");

        var result = await ConvertAsync(Sample("presupuesto.pdf"), output);

        Assert.Equal(ConversionOutcome.Done, result.Outcome);
        var body = BodyOf(output);
        Assert.Contains("Presupuesto de reforma nº 2026/147", body.Value);
        // The table has no lines in the PDF, only columns.
        var rows = Assert.Single(body.Descendants(W + "tbl")).Elements(W + "tr").Select(r => r.Elements(W + "tc").Select(c => c.Value.Trim()).ToArray()).ToList();
        Assert.Equal(["Concepto", "Uds.", "Precio", "Total"], rows[0]);
        Assert.Equal(["Azulejo porcelánico 60×60", "24", "18,50 €", "444,00 €"], rows[1]);
        Assert.Equal(["Total (IVA no incluido)", "", "", "4.284,00 €"], rows[^1]);
    }

    [Fact]
    public async Task Text_in_two_columns_is_not_taken_for_a_table()
    {
        var pdf = Path.Combine(_folder, "a.pdf");
        const string line = "Texto corrido de una revista que";
        Draw(pdf, (canvas, font, paint) =>
        {
            for (var i = 0; i < 20; i++)
            {
                canvas.DrawText($"{line} {i:00}a", 60, 80 + i * 14, font, paint);
                canvas.DrawText($"{line} {i:00}b", 320, 80 + i * 14, font, paint);
            }
        });

        await ConvertAsync(pdf, Path.Combine(_folder, "a.docx"));

        var body = BodyOf(Path.Combine(_folder, "a.docx"));
        Assert.Empty(body.Descendants(W + "tbl"));
        Assert.True(body.Value.IndexOf("19a", StringComparison.Ordinal) < body.Value.IndexOf("00b", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Raised_figures_stay_with_their_word()
    {
        var pdf = Path.Combine(_folder, "a.pdf");
        Draw(pdf, (canvas, font, paint) =>
        {
            const string before = "Una superficie de 40 m";
            using var small = new SKFont(font.Typeface, 7);
            canvas.DrawText(before, 60, 80, font, paint);
            var x = 60 + font.MeasureText(before);
            canvas.DrawText("2", x, 76, small, paint);
            canvas.DrawText(" en total.", x + small.MeasureText("2"), 80, font, paint);
        });

        await ConvertAsync(pdf, Path.Combine(_folder, "a.docx"));

        Assert.Contains("Una superficie de 40 m² en total.", BodyOf(Path.Combine(_folder, "a.docx")).Value);
    }

    [Fact]
    public async Task A_scan_becomes_pictures_and_says_so()
    {
        var pdf = Path.Combine(_folder, "a.pdf");
        Draw(pdf, (canvas, _, paint) => canvas.DrawOval(200, 200, 90, 60, paint));

        var result = await ConvertAsync(pdf, Path.Combine(_folder, "a.docx"));

        Assert.Equal(ConversionOutcome.DoneWithoutText, result.Outcome);
        using var word = ZipFile.OpenRead(Path.Combine(_folder, "a.docx"));
        Assert.Contains(word.Entries, e => e.FullName.StartsWith("word/media/", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("%PDF-1.7\nnothing else", ConversionOutcome.Unreadable)]
    [InlineData("PK\u0003\u0004 not a package", ConversionOutcome.Unreadable)]
    [InlineData("just text", ConversionOutcome.Unreadable)]
    public async Task Damaged_files_are_refused_and_leave_nothing_behind(string content, ConversionOutcome expected)
    {
        var input = Path.Combine(_folder, "a.bin");
        File.WriteAllText(input, content);
        var output = Path.Combine(_folder, "out");

        var result = await ConvertAsync(input, output);

        Assert.Equal(expected, result.Outcome);
        Assert.False(File.Exists(output));
    }

    [Theory]
    [InlineData("WordDocument", ConversionOutcome.TooOld)]
    [InlineData("EncryptedPackage", ConversionOutcome.PasswordProtected)]
    public async Task Old_and_protected_word_documents_are_told_apart(string stream, ConversionOutcome expected)
    {
        var input = Path.Combine(_folder, "a.doc");
        File.WriteAllBytes(input, [0xD0, 0xCF, 0x11, 0xE0, 0xA1, 0xB1, 0x1A, 0xE1, .. new byte[600], .. Encoding.Unicode.GetBytes(stream)]);

        Assert.Equal(expected, (await ConvertAsync(input, Path.Combine(_folder, "a.pdf"))).Outcome);
    }

    [Fact]
    public async Task Cancelling_leaves_no_file()
    {
        using var cancel = new CancellationTokenSource();
        cancel.Cancel();
        var output = Path.Combine(_folder, "a.pdf");

        var result = await DocumentConverter.ConvertAsync(Sample("presupuesto.docx"), output, _folder, null, cancel.Token);

        Assert.Equal(ConversionOutcome.Cancelled, result.Outcome);
        Assert.False(File.Exists(output));
    }

    [Theory]
    [InlineData("%PDF-1.4", "x.docx", "pdf")]
    [InlineData("PK\u0003\u0004", "x", "docx")]
    [InlineData("GIF89a", "x.pdf", "gif")]
    [InlineData("BMW y otros coches", "x.txt", null)]
    [InlineData("hello", "x.txt", null)]
    public void The_content_decides_the_format_and_not_the_name(string content, string name, string? expected)
    {
        var path = Path.Combine(_folder, name);
        File.WriteAllText(path, content);

        Assert.Equal(expected, DocumentConverter.FormatOf(path));
    }

    private Task<ConversionResult> ConvertAsync(string input, string output) =>
        DocumentConverter.ConvertAsync(input, output, _folder, null, TestContext.Current.CancellationToken);

    private static string TextOf(string pdf)
    {
        using var document = PdfDocument.Open(pdf);
        return string.Join('\n', document.GetPages().Select(p => string.Join(' ', p.GetWords().Select(w => w.Text))));
    }

    private static XElement BodyOf(string docx)
    {
        using var word = ZipFile.OpenRead(docx);
        using var stream = word.GetEntry("word/document.xml")!.Open();
        return XDocument.Load(stream).Root!.Element(W + "body")!;
    }

    private static void Draw(string path, Action<SKCanvas, SKFont, SKPaint> draw)
    {
        using var pdf = SKDocument.CreatePdf(path);
        using var font = new SKFont(SKTypeface.FromFamilyName("Arial"), 11);
        using var paint = new SKPaint { Color = SKColors.Black };
        draw(pdf.BeginPage(595, 842), font, paint);
        pdf.EndPage();
        pdf.Close();
    }

    private static string Paragraph(string text) => $"<w:p><w:r><w:t>{text}</w:t></w:r></w:p>";

    /// <summary>The smallest document that Word opens.</summary>
    private string Word(string body)
    {
        var path = Path.Combine(_folder, Guid.NewGuid() + ".docx");
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        Add("[Content_Types].xml", """<Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types"><Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/><Override PartName="/word/document.xml" ContentType="application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml"/></Types>""");
        Add("_rels/.rels", """<Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" Target="word/document.xml"/></Relationships>""");
        Add("word/document.xml", $"""<w:document xmlns:w="{W}"><w:body>{body}</w:body></w:document>""");
        return path;

        void Add(string name, string content)
        {
            using var writer = new StreamWriter(zip.CreateEntry(name).Open());
            writer.Write("""<?xml version="1.0" encoding="UTF-8" standalone="yes"?>""" + content);
        }
    }
}
