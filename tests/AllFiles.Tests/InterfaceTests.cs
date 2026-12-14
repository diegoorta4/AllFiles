using AllFiles.App;
using AllFiles.Core;
using Avalonia;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Media.Imaging;
using Avalonia.Threading;

[assembly: AvaloniaTestApplication(typeof(AllFiles.Tests.TestApp))]

namespace AllFiles.Tests;

public static class TestApp
{
    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<AllFiles.App.App>()
        .UseSkia()
        .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });
}

/// <summary>Drives the real window. With ALLFILES_SCREENSHOTS set, it saves pictures of it in that folder.</summary>
public sealed class InterfaceTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("AllFilesTests-").FullName;

    [AvaloniaFact]
    public async Task Converts_the_files_of_the_list_and_explains_the_ones_that_fail()
    {
        var pdf = Sample("presupuesto.pdf");
        var word = Path.Combine(_folder, "roto.docx");
        File.WriteAllText(word, "esto no es un Word");
        var other = Path.Combine(_folder, "foto.png");
        File.WriteAllText(other, "");
        new SettingsStore(_folder).Save(new("es"));
        var window = new MainWindow(new FileConverter(), new SettingsStore(_folder));
        window.Show();
        Capture(window, "1-vacia");
        Assert.True(window.Welcome.IsVisible);
        Assert.False(window.ConvertButton.IsEnabled);

        window.AddFiles([pdf, word, other, pdf]);
        Assert.Equal(["presupuesto.pdf", "roto.docx"], window.Files.Select(f => f.Name));
        Assert.True(window.ConvertButton.IsEnabled);
        Capture(window, "2-lista");

        await window.ConvertAsync();
        Capture(window, "3-resultado");

        Assert.Equal("Listo: presupuesto.docx", window.Files[0].Status);
        Assert.True(window.Files[0].IsDone);
        Assert.True(window.Files[1].IsError);
        Assert.False(window.ConvertButton.IsEnabled);

        window.ChooseLanguage("en");
        Assert.Equal("Done: presupuesto.docx", window.Files[0].Status);
        Assert.Equal("en", new SettingsStore(_folder).Load().Language);
        Capture(window, "4-ingles");

        window.AddFiles([pdf]);
        Assert.True(window.ConvertButton.IsEnabled);
        window.Close();
    }

    [AvaloniaFact]
    public void Every_language_has_every_text()
    {
        var localizer = Localizer.Instance;
        var reference = localizer.Texts("es");
        foreach (var language in localizer.Languages)
        {
            var texts = localizer.Texts(language.Code);
            Assert.Equal(reference.Keys.Order(), texts.Keys.Order());
            Assert.All(texts, t => Assert.False(string.IsNullOrWhiteSpace(t.Value)));
            Assert.All(texts, t => Assert.Equal(reference[t.Key].Contains("{0}"), t.Value.Contains("{0}")));
        }
        Assert.All(Enum.GetNames<ConversionOutcome>(), name => Assert.Contains(name, reference.Keys));
    }

    private string Sample(string name)
    {
        var path = Path.Combine(_folder, name);
        File.Copy(Path.Combine(AppContext.BaseDirectory, "Samples", name), path);
        return path;
    }

    private static void Capture(MainWindow window, string name)
    {
        Dispatcher.UIThread.RunJobs();
        if (Environment.GetEnvironmentVariable("ALLFILES_SCREENSHOTS") is { } folder)
            window.CaptureRenderedFrame()?.Save(Path.Combine(folder, name + ".png"), new PngBitmapEncoderOptions());
    }

    public void Dispose() => Directory.Delete(_folder, recursive: true);
}
