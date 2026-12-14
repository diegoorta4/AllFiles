using AllFiles.Mobile;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;

[assembly: AvaloniaTestApplication(typeof(AllFiles.Mobile.Tests.TestApp))]

namespace AllFiles.Mobile.Tests;

public static class TestApp
{
    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>()
        .UseSkia()
        .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });
}

/// <summary>Drives the real interface at the size of a phone.</summary>
public sealed class InterfaceTests : IDisposable
{
    /// <summary>Set ALLFILES_SCREENSHOTS to a folder to keep a picture of every screen.</summary>
    private static readonly string? Screenshots = Environment.GetEnvironmentVariable("ALLFILES_SCREENSHOTS");

    private readonly string _folder = Directory.CreateTempSubdirectory("AllFilesTests").FullName;
    private readonly FakeApps _apps = new();

    public void Dispose()
    {
        MainView.Leave = null;
        Directory.Delete(_folder, recursive: true);
    }

    [AvaloniaTheory]
    [InlineData("presupuesto.pdf", "Convertir en Word", "presupuesto.docx")]
    [InlineData("presupuesto.docx", "Convertir en PDF", "presupuesto.pdf")]
    public async Task Converts_a_file_and_hands_it_over(string sample, string convert, string result)
    {
        var (window, view) = Show();
        Capture(window, "1-inicio");
        await LoadAsync(view, sample);
        Assert.Equal(convert, view.ConvertButton.Content);
        Capture(window, "2-" + sample);

        Click(window, view.ConvertButton);
        await WaitAsync(() => view.DonePage.IsVisible);

        Assert.Equal("Conversión terminada.", view.ShownMessage);
        Assert.Equal(result, view.FileName.Text);
        Assert.True(File.Exists(view.ResultPath));
        Capture(window, "3-" + result);

        Click(window, view.ShareButton);
        Assert.Equal(view.ResultPath, _apps.Shared);
        Click(window, view.OpenButton);
        Assert.Equal(view.ResultPath, _apps.Opened);
        Assert.Equal("Conversión terminada.", view.ShownMessage);
    }

    [AvaloniaFact]
    public async Task A_picture_can_become_several_formats()
    {
        var (window, view) = Show();
        await view.LoadAsync([Picture("jpg")]);
        Assert.Equal("Convertir en PDF", view.ConvertButton.Content);
        Assert.Equal(["PNG", "WebP"], view.MoreFormats.Children.Select(b => ((Button)b).Content));
        Capture(window, "6-imagen");

        Click(window, view.MoreFormats.Children[0]);
        await WaitAsync(() => view.DonePage.IsVisible);

        Assert.Equal("picture.png", view.FileName.Text);
        Assert.Equal("PNG", view.FileKind.Text);
        Assert.True(File.Exists(view.ResultPath));
        Capture(window, "7-imagen-convertida");
    }

    [AvaloniaFact]
    public async Task Several_shared_pictures_become_one_pdf()
    {
        MainView.Receive([Picture("jpg"), Picture("png"), Picture("webp")]); // before there is a window
        var (window, view) = Show();
        await WaitAsync(() => view.ReadyPage.IsVisible);
        Assert.Equal("3 imágenes", view.FileName.Text);
        Assert.Equal("IMG", view.FileKind.Text);
        Assert.False(view.MoreFormatsPanel.IsVisible);
        Capture(window, "8-varias-imagenes");
        view.ChooseLanguage("en");
        Assert.Equal("3 pictures", view.FileName.Text);

        Click(window, view.ConvertButton);
        await WaitAsync(() => view.DonePage.IsVisible);
        Assert.Equal("picture.pdf", view.FileName.Text);
        view.ChooseLanguage("es");
        Assert.Equal("picture.pdf", view.FileName.Text);

        MainView.Receive([Picture("jpg"), new SourceFile("a.pdf", () => Task.FromResult<Stream>(new MemoryStream("%PDF-1.7"u8.ToArray())))]);
        await WaitAsync(() => view.HomePage.IsVisible);
        Assert.StartsWith("Solo se pueden juntar imágenes", view.ShownMessage);
    }

    [AvaloniaFact]
    public async Task Says_when_no_app_opens_the_result()
    {
        _apps.CanOpen = false;
        var (window, view) = Show();
        await LoadAsync(view, "presupuesto.docx");
        Click(window, view.ConvertButton);
        await WaitAsync(() => view.DonePage.IsVisible);

        Click(window, view.OpenButton);

        Assert.StartsWith("No hay ninguna aplicación", view.ShownMessage);
    }

    [AvaloniaFact]
    public async Task Explains_why_a_file_cannot_be_converted()
    {
        var (window, view) = Show();
        await view.LoadAsync("notas.txt", () => Task.FromResult<Stream>(new MemoryStream("hola"u8.ToArray())));
        Assert.Equal("AllFiles todavía no convierte archivos como «notas.txt».", view.ShownMessage);
        Assert.True(view.HomePage.IsVisible);

        await view.LoadAsync("nube.pdf", () => throw new InvalidOperationException("offline"));
        Assert.Equal("No se ha podido abrir «nube.pdf».", view.ShownMessage);

        await view.LoadAsync("roto.pdf", () => Task.FromResult<Stream>(new MemoryStream("%PDF-1.7 nada"u8.ToArray())));
        Click(window, view.ConvertButton);
        await WaitAsync(() => view.ShownMessage is not null);
        Assert.Equal("No se puede leer el archivo. Puede que esté dañado.", view.ShownMessage);
        Assert.True(view.ReadyPage.IsVisible);
        Capture(window, "4-error");
    }

    [AvaloniaFact]
    public async Task A_name_with_odd_characters_cannot_leave_the_folder()
    {
        var (window, view) = Show();
        await view.LoadAsync("../../fuera: 1?.pdf", () => Task.FromResult<Stream>(File.OpenRead(ConversionTests.Sample("presupuesto.pdf"))));
        Click(window, view.ConvertButton);
        await WaitAsync(() => view.DonePage.IsVisible);

        Assert.StartsWith(Path.Combine(_folder, "conversions", "result") + Path.DirectorySeparatorChar, Path.GetFullPath(view.ResultPath));
        Assert.True(File.Exists(view.ResultPath));
    }

    [AvaloniaFact]
    public async Task The_back_button_goes_one_step_back_and_then_leaves()
    {
        var left = false;
        MainView.Leave = () => left = true;
        var (window, view) = Show();
        await LoadAsync(view, "presupuesto.pdf");
        Click(window, view.AboutButton);
        Click(window, view.LicensesButton);
        Assert.True(view.LicenseLines.IsVisible);
        Assert.True(view.LicenseLines.ItemCount > 1000);

        view.GoBack();
        Assert.True(view.PrivacyPage.IsVisible);
        Capture(window, "5-acerca-de");
        view.GoBack();
        Assert.False(view.AboutPage.IsVisible);
        view.GoBack();
        Assert.True(view.HomePage.IsVisible);
        Assert.False(left);
        view.GoBack();
        Assert.True(left);
    }

    [AvaloniaFact]
    public async Task Every_language_has_every_text_and_fits_on_a_small_phone()
    {
        var expected = Localizer.Instance.Texts("en").Keys.Order().ToList();
        var (window, view) = Show(width: 320, height: 568);
        foreach (var language in Localizer.Instance.Languages)
        {
            Assert.Equal(expected, Localizer.Instance.Texts(language.Code).Keys.Order());
            Assert.All(Localizer.Instance.Texts(language.Code), t => Assert.NotEmpty(t.Value));

            view.ChooseLanguage(language.Code);
            await view.LoadAsync([Picture("gif")]);
            foreach (var page in new Control[] { view.HomePage, view.ReadyPage, view.DonePage })
            {
                view.HomePage.IsVisible = view.ReadyPage.IsVisible = view.DonePage.IsVisible = false;
                page.IsVisible = true;
                Dispatcher.UIThread.RunJobs();
                foreach (var text in page.GetVisualDescendants().OfType<TextBlock>())
                    Assert.True(text.TextLayout.Width <= text.Bounds.Width + 0.5 && text.TextLayout.Height <= text.Bounds.Height + 0.5,
                        $"{language.Code}: «{text.Text}» does not fit");
                Capture(window, $"idioma-{language.Code}-{page.Name}");
            }
        }
        Assert.Empty(Localizer.Missing);
    }

    [AvaloniaFact]
    public void Remembers_the_language()
    {
        Show().View.ChooseLanguage("de");
        Localizer.Instance.Use("fr");

        var view = new MainView(_folder, _folder, _apps);

        Assert.Equal("DE", view.LanguageButton.Content);
    }

    private (Window Window, MainView View) Show(int width = 400, int height = 800)
    {
        var view = new MainView(_folder, _folder, _apps);
        view.ChooseLanguage("es");
        var window = new Window { Width = width, Height = height, Content = view };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return (window, view);
    }

    private SourceFile Picture(string format)
    {
        var path = ImageTests.Picture(_folder, format);
        return new(Path.GetFileName(path), () => Task.FromResult<Stream>(File.OpenRead(path)));
    }

    private static Task LoadAsync(MainView view, string sample) =>
        view.LoadAsync(sample, () => Task.FromResult<Stream>(File.OpenRead(ConversionTests.Sample(sample))));

    private static void Click(Window window, Control control)
    {
        Dispatcher.UIThread.RunJobs();
        var point = control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), window)!.Value;
        window.MouseDown(point, MouseButton.Left);
        window.MouseUp(point, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
    }

    private static async Task WaitAsync(Func<bool> isReady)
    {
        for (var i = 0; i < 300 && !isReady(); i++)
        {
            await Task.Delay(100);
            Dispatcher.UIThread.RunJobs();
        }
        Assert.True(isReady());
    }

    private static void Capture(Window window, string name)
    {
        if (Screenshots is null) return;
        Dispatcher.UIThread.RunJobs();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        window.CaptureRenderedFrame()?.Save(Path.Combine(Screenshots, name + ".png"), new PngBitmapEncoderOptions());
    }

    private sealed class FakeApps : IOtherApps
    {
        public bool CanOpen { get; set; } = true;
        public string? Opened { get; private set; }
        public string? Shared { get; private set; }

        public bool Open(string path, string mimeType)
        {
            Opened = path;
            return CanOpen;
        }

        public void Share(string path, string mimeType) => Shared = path;
    }
}
