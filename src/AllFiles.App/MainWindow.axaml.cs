using System.Collections.ObjectModel;
using System.Diagnostics;
using AllFiles.Core;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;

namespace AllFiles.App;

/// <summary>The list of files and its conversion.</summary>
public sealed partial class MainWindow : Window
{
    private readonly ObservableCollection<FileItem> _files = [];
    private readonly FileConverter _converter;
    private readonly SettingsStore _settings;
    private string? _folder;
    private bool _converting;

    public MainWindow() : this(new FileConverter(), new SettingsStore(SettingsStore.DefaultFolder)) { }

    internal MainWindow(FileConverter converter, SettingsStore settings)
    {
        _converter = converter;
        _settings = settings;
        Localizer.Instance.Use(settings.Load().Language);
        InitializeComponent();

        FileList.ItemsSource = _files;
        AddButton.Click += async (_, _) => await ChooseFilesAsync();
        WelcomeAddButton.Click += async (_, _) => await ChooseFilesAsync();
        ClearButton.Click += (_, _) =>
        {
            foreach (var file in _files.Where(f => !f.IsRunning).ToList()) _files.Remove(file);
            Refresh();
        };
        FolderButton.Click += async (_, _) => await ChooseFolderAsync();
        ConvertButton.Click += async (_, _) => await ConvertAsync();
        AddHandler(DragDrop.DragOverEvent, (_, e) => e.DragEffects = Dropped(e).Any(CanConvert) ? DragDropEffects.Copy : DragDropEffects.None);
        AddHandler(DragDrop.DropEvent, (_, e) => AddFiles(Dropped(e)));
        Refresh();
    }

    internal IReadOnlyList<FileItem> Files => _files;

    /// <summary>Adds the files the app can convert and leaves out the rest and the repeated ones.</summary>
    public void AddFiles(IEnumerable<string> paths)
    {
        foreach (var path in paths.Where(CanConvert).Select(Path.GetFullPath))
        {
            // A file that already ended can be added again, for instance after changing it.
            if (_files.FirstOrDefault(f => string.Equals(f.FullPath, path, StringComparison.OrdinalIgnoreCase)) is { } known)
            {
                if (known.Result is null) continue;
                _files.Remove(known);
            }
            _files.Add(new FileItem(path));
        }
        Refresh();
    }

    /// <summary>Converts the files that are waiting, one after another, also those added meanwhile.</summary>
    internal async Task ConvertAsync()
    {
        if (_converting) return;
        _converting = true;
        try
        {
            while (_files.FirstOrDefault(f => f.IsWaiting) is { } file)
            {
                file.Start();
                Refresh();
                file.Finish(await _converter.ConvertAsync(file.FullPath, _folder, new Progress<double>(file.Report), file.CancellationToken));
            }
        }
        finally
        {
            _converting = false;
            Refresh();
        }
    }

    protected override void OnClosing(WindowClosingEventArgs e)
    {
        // Stops the engine, which is another program, and deletes what it left half done.
        foreach (var file in _files.Where(f => f.IsRunning)) file.Cancel();
        base.OnClosing(e);
    }

    private static bool CanConvert(string path) => FileConverter.TargetFor(path) is not null && File.Exists(path);

    private static IEnumerable<string> Dropped(DragEventArgs e) =>
        e.DataTransfer.TryGetFiles()?.Select(f => f.TryGetLocalPath()).OfType<string>() ?? [];

    private void Refresh()
    {
        Welcome.IsVisible = _files.Count == 0;
        Scroller.IsVisible = _files.Count > 0;
        ClearButton.IsEnabled = _files.Any(f => !f.IsRunning);
        ConvertButton.IsEnabled = !_converting && _files.Any(f => f.IsWaiting);
        FolderText.Text = _folder is null ? Localizer.T("NextToOriginal") : Localizer.T("SaveIn", _folder);
        EngineText.Text = Localizer.T(_converter.UsesLibreOffice ? "WithLibreOffice" : "WithoutLibreOffice");
        ShowLanguages();
    }

    private void ShowLanguages()
    {
        var localizer = Localizer.Instance;
        LanguageButton.Content = "🌐 " + localizer.Languages.First(l => l.Code == localizer.Current).Name;
        var menu = new MenuFlyout();
        foreach (var language in localizer.Languages)
        {
            var item = new MenuItem
            {
                Header = language.Name,
                Icon = language.Code == localizer.Current ? new TextBlock { Text = "✓" } : null,
            };
            item.Click += (_, _) => ChooseLanguage(language.Code);
            menu.Items.Add(item);
        }
        LanguageButton.Flyout = menu;
    }

    internal void ChooseLanguage(string code)
    {
        Localizer.Instance.Use(code);
        _settings.Save(_settings.Load() with { Language = code });
        foreach (var file in _files) file.Changed();
        Refresh();
    }

    private async Task ChooseFilesAsync()
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = Localizer.T("AddFiles"),
            AllowMultiple = true,
            FileTypeFilter = [new FilePickerFileType(Localizer.T("PdfAndWord")) { Patterns = [.. FileConverter.Extensions.Select(e => "*" + e)] }],
        });
        AddFiles(files.Select(f => f.TryGetLocalPath()).OfType<string>());
    }

    private async Task ChooseFolderAsync()
    {
        var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = Localizer.T("ChooseFolder") });
        if (folders.Count == 0) return;
        _folder = folders[0].TryGetLocalPath();
        Refresh();
    }

    private static FileItem ItemOf(object? sender) => (FileItem)((Control)sender!).DataContext!;

    private void OnOpen(object? sender, RoutedEventArgs e) => Run(new ProcessStartInfo(ItemOf(sender).Result!.OutputPath!) { UseShellExecute = true });

    private void OnShowInFolder(object? sender, RoutedEventArgs e) =>
        Run(new ProcessStartInfo("explorer.exe", $"/select,\"{ItemOf(sender).Result!.OutputPath}\""));

    private void OnCancel(object? sender, RoutedEventArgs e) => ItemOf(sender).Cancel();

    private void OnRemove(object? sender, RoutedEventArgs e)
    {
        _files.Remove(ItemOf(sender));
        Refresh();
    }

    private static void Run(ProcessStartInfo start)
    {
        try
        {
            using var _ = Process.Start(start);
        }
        catch (System.ComponentModel.Win32Exception)
        {
            // Windows already says it when no program opens the file, and the person may cancel that window.
        }
    }
}
