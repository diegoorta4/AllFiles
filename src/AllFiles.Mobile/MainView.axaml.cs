using AllFiles.Documents;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Platform.Storage;

namespace AllFiles.Mobile;

/// <summary>The whole app: choose a file, convert it and save, open or share the result.</summary>
public sealed partial class MainView : UserControl
{
    private const string PdfMime = "application/pdf";
    private const string WordMime = "application/vnd.openxmlformats-officedocument.wordprocessingml.document";

    private static readonly IBrush Good = Brush.Parse("#6FD58F");
    private static readonly IBrush Warning = Brush.Parse("#FFC26B");
    private static readonly IBrush Bad = Brush.Parse("#FF9C9C");

    private enum Page { Home, Ready, Working, Done }

    private readonly string _work;
    private readonly Settings _settings;
    private readonly IOtherApps? _otherApps;
    private TopLevel? _topLevel;
    private CancellationTokenSource? _cancel;
    private Task _conversion = Task.CompletedTask;
    private IDisposable? _messageText;
    private Page _page;
    private string _input = "";
    private string _output = "";

    /// <param name="settingsFolder">Where the language is kept.</param>
    /// <param name="cacheFolder">Where the files are while they are converted. They are deleted the next time.</param>
    /// <param name="otherApps">Null where files cannot be handed over to other apps.</param>
    public MainView(string settingsFolder, string cacheFolder, IOtherApps? otherApps)
    {
        _settings = new Settings(settingsFolder);
        _work = Path.Combine(cacheFolder, "conversions");
        _otherApps = otherApps;
        Localizer.Instance.Use(_settings.Language);
        InitializeComponent();
        ClearWork();
        BuildLanguages();
        BuildAbout();
        OtherAppsRow.IsVisible = otherApps is not null;

        ChooseButton.Click += async (_, _) => await ChooseAsync();
        ChangeButton.Click += async (_, _) => await ChooseAsync();
        AgainButton.Click += async (_, _) => await ChooseAsync();
        ConvertButton.Click += async (_, _) => await ConvertAsync();
        CancelButton.Click += (_, _) => _cancel?.Cancel();
        SaveButton.Click += async (_, _) => await SaveAsync();
        OpenButton.Click += (_, _) =>
        {
            if (!_otherApps!.Open(_output, MimeOf(_output))) Show("NoApp", Warning);
        };
        ShareButton.Click += (_, _) => _otherApps!.Share(_output, MimeOf(_output));

        if (Application.Current?.TryGetFeature<IActivatableLifetime>() is { } lifetime)
            lifetime.Activated += async (_, e) =>
            {
                // A file opened or shared from another app, such as the mail or the file manager.
                if (e is FileActivatedEventArgs { Files: var files } && files.OfType<IStorageFile>().FirstOrDefault() is { } file)
                    await LoadAsync(file.Name, file.OpenReadAsync);
            };
    }

    /// <summary>Sends the app to the background. Set where the system has a back button.</summary>
    public static Action? Leave { get; set; }

    /// <summary>The text above the buttons, or null when there is none.</summary>
    internal string? ShownMessage => Message.IsVisible ? Message.Text : null;

    /// <summary>The converted file.</summary>
    internal string ResultPath => _output;

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _topLevel = TopLevel.GetTopLevel(this);
        if (_topLevel is not null) _topLevel.BackRequested += OnBackRequested;
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        if (_topLevel is not null) _topLevel.BackRequested -= OnBackRequested;
        _topLevel = null;
    }

    private void OnBackRequested(object? sender, RoutedEventArgs e) => e.Handled = GoBack();

    /// <summary>One step back. False when there is nowhere to go.</summary>
    internal bool GoBack()
    {
        if (LanguageButton.Flyout is { IsOpen: true } menu) menu.Hide();
        else if (AboutPage.IsVisible && LicenseLines.IsVisible) ShowLicenses(false);
        else if (AboutPage.IsVisible) AboutPage.IsVisible = false;
        else if (_page is Page.Ready or Page.Done) GoTo(Page.Home);
        else if (Leave is { } leave) leave(); // a conversion goes on meanwhile
        else return false;
        return true;
    }

    // Conversion --------------------------------------------------------------------------------

    private async Task ChooseAsync()
    {
        if (_topLevel is null) return;
        var files = await _topLevel.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = Localizer.T("ChooseFile"),
            FileTypeFilter =
            [
                new FilePickerFileType("PDF, Word")
                {
                    Patterns = ["*.pdf", "*.docx", "*.docm", "*.doc"],
                    // Old documents cannot be converted, but the app explains why instead of showing them greyed out.
                    MimeTypes = [PdfMime, WordMime, "application/vnd.ms-word.document.macroEnabled.12", "application/msword"],
                },
            ],
        });
        if (files.Count > 0) await LoadAsync(files[0].Name, files[0].OpenReadAsync);
    }

    /// <summary>Takes a copy of the file, because its own app may take back the permission to read it.</summary>
    internal async Task LoadAsync(string name, Func<Task<Stream>> open)
    {
        _cancel?.Cancel();
        await _conversion;
        AboutPage.IsVisible = false;
        string? target;
        try
        {
            ClearWork();
            Directory.CreateDirectory(_work);
            _input = Path.Combine(_work, "input" + Path.GetExtension(SafeName(name)));
            await using (var source = await open())
            await using (var copy = File.Create(_input))
                await source.CopyToAsync(copy);
            target = DocumentConverter.TargetFor(_input);
        }
        catch (Exception)
        {
            // Each app that keeps files, such as a cloud drive, fails in its own way.
            GoTo(Page.Home);
            Show("OpenFailed", Bad, name);
            return;
        }
        if (target is null)
        {
            GoTo(Page.Home);
            Show("NotSupported", Bad, name);
            return;
        }
        _output = Path.Combine(_work, "result", SafeName(Path.GetFileNameWithoutExtension(name)) + "." + target);
        Localizer.Bind(ConvertButton, ContentProperty, target == DocumentConverter.Word ? "ToWord" : "ToPdf");
        GoTo(Page.Ready);
        ShowFile(name, _input, isPdf: target == DocumentConverter.Word);
    }

    private Task ConvertAsync() => _conversion = RunConversionAsync();

    private async Task RunConversionAsync()
    {
        GoTo(Page.Working);
        Progress.Value = 0;
        using var cancel = _cancel = new CancellationTokenSource();
        Directory.CreateDirectory(Path.GetDirectoryName(_output)!);
        var result = await DocumentConverter.ConvertAsync(_input, _output, _work, new Progress<double>(value => Progress.Value = value), cancel.Token);
        _cancel = null;
        if (!result.IsDone)
        {
            GoTo(Page.Ready);
            Show(result.Outcome.ToString(), result.Outcome == ConversionOutcome.Cancelled ? Warning : Bad);
            return;
        }
        GoTo(Page.Done);
        ShowFile(Path.GetFileName(_output), _output, isPdf: MimeOf(_output) == PdfMime);
        Show(result.Outcome.ToString(), result.Outcome == ConversionOutcome.Done ? Good : Warning);
    }

    private async Task SaveAsync()
    {
        if (_topLevel is null) return;
        var extension = Path.GetExtension(_output);
        var file = await _topLevel.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = Localizer.T("Save"),
            // Android adds the extension by itself, even if the name already has it.
            SuggestedFileName = Path.GetFileNameWithoutExtension(_output) + (OperatingSystem.IsAndroid() ? "" : extension),
            DefaultExtension = extension[1..],
            FileTypeChoices = [new FilePickerFileType(extension[1..].ToUpperInvariant()) { Patterns = ["*" + extension], MimeTypes = [MimeOf(_output)] }],
        });
        if (file is null) return;
        try
        {
            await using var source = File.OpenRead(_output);
            await using var copy = await file.OpenWriteAsync();
            await source.CopyToAsync(copy);
        }
        catch (Exception)
        {
            Show("SaveFailed", Bad);
            return;
        }
        Show("Saved", Good, file.Name);
    }

    private static string MimeOf(string path) => path.EndsWith(".pdf", StringComparison.Ordinal) ? PdfMime : WordMime;

    private static string SafeName(string name)
    {
        foreach (var c in "/\\:*?\"<>|") name = name.Replace(c, '_');
        name = name.Trim().TrimStart('.');
        return name.Length switch { 0 => "AllFiles", > 80 => name[..80], _ => name };
    }

    private void ClearWork()
    {
        try
        {
            if (Directory.Exists(_work)) Directory.Delete(_work, recursive: true);
        }
        catch (IOException)
        {
            // Another app is still reading the last result.
        }
    }

    // What is shown -----------------------------------------------------------------------------

    private void GoTo(Page page)
    {
        _page = page;
        HomePage.IsVisible = page == Page.Home;
        FileCard.IsVisible = page != Page.Home;
        ReadyPage.IsVisible = page == Page.Ready;
        WorkingPage.IsVisible = page == Page.Working;
        DonePage.IsVisible = page == Page.Done;
        Message.IsVisible = false;
    }

    private void ShowFile(string name, string path, bool isPdf)
    {
        FileName.Text = name;
        FileKind.Text = isPdf ? "PDF" : "DOCX";
        FileBadge.Background = Brush.Parse(isPdf ? "#D7373F" : "#0265DC");
        var size = new FileInfo(path).Length;
        FileSize.Text = size < 1_000_000 ? $"{Math.Max(1, size / 1000)} KB" : $"{size / 1_000_000.0:0.0} MB";
    }

    private void Show(string key, IBrush color, params object[] args)
    {
        _messageText?.Dispose();
        _messageText = Localizer.Bind(Message, TextBlock.TextProperty, key, args);
        Message.Foreground = color;
        Message.IsVisible = true;
    }

    private void BuildLanguages()
    {
        var menu = new MenuFlyout { Placement = PlacementMode.BottomEdgeAlignedRight };
        foreach (var language in Localizer.Instance.Languages)
        {
            var item = new MenuItem { Header = language.Name, MinHeight = 48 };
            item.Click += (_, _) => ChooseLanguage(language.Code);
            menu.Items.Add(item);
        }
        LanguageButton.Flyout = menu;
        LanguageButton.Content = Localizer.Instance.Current.ToUpperInvariant();
    }

    internal void ChooseLanguage(string code)
    {
        Localizer.Instance.Use(code);
        _settings.Language = code;
        LanguageButton.Content = code.ToUpperInvariant();
    }
}
