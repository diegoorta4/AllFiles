using AllFiles.Core;

namespace AllFiles.Tests;

public sealed class MeasuredFontsTests
{
    private static readonly Dictionary<string, string> Families = new() { ["Aptos"] = "swiss", ["Liberation Serif"] = "roman", ["Cascadia Code"] = "modern" };

    [Theory]
    [InlineData("Calibri", null)]
    [InlineData("Times New Roman", null)]
    [InlineData("맑은 고딕", null)]
    [InlineData("Aptos", "Arial")]
    [InlineData("Liberation Serif", "Times New Roman")]
    [InlineData("Cascadia Code", "Courier New")]
    [InlineData("Desconocida", "Arial")]
    public void Changes_only_the_fonts_that_cannot_be_measured(string face, string? expected) =>
        Assert.Equal(expected, MeasuredFonts.Replacement(face, Families, _ => true));

    [Fact]
    public void Changes_a_font_that_is_not_installed() =>
        Assert.Equal("Arial", MeasuredFonts.Replacement("Calibri", Families, _ => false));

    [Fact]
    public async Task A_document_in_aptos_is_drawn_with_a_font_that_fits()
    {
        var folder = Directory.CreateTempSubdirectory("AllFilesTests-");
        try
        {
            await using var converter = new FileConverter(allowLibreOffice: false);
            var source = Path.Combine(AppContext.BaseDirectory, "Samples", "aptos.docx");

            var result = await converter.ConvertAsync(source, folder.FullName);

            using var pdf = UglyToad.PdfPig.PdfDocument.Open(result.OutputPath!);
            var letters = pdf.GetPages().SelectMany(p => p.Letters).Where(l => l.Value is "i" or "m").ToList();
            Assert.All(letters, l => Assert.Contains("Arial", l.FontName));
            // Drawn with the wrong widths, both letters took the same room.
            Assert.True(letters.Where(l => l.Value == "m").Average(l => l.Width / l.PointSize)
                > 2.5 * letters.Where(l => l.Value == "i").Average(l => l.Width / l.PointSize));
            if (Environment.GetEnvironmentVariable("ALLFILES_SCREENSHOTS") is { } copies)
                File.Copy(result.OutputPath!, Path.Combine(copies, "aptos.pdf"), overwrite: true);
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }
}
