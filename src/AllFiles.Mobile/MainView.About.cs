using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Media;
using Avalonia.Platform;

namespace AllFiles.Mobile;

// The version, the privacy policy and the licences of the app and of what it includes.
public sealed partial class MainView
{
    private void BuildAbout()
    {
        Localizer.Bind(VersionText, TextBlock.TextProperty, "Version", typeof(MainView).Assembly.GetName().Version!.ToString(3));
        LicenseLines.ItemTemplate = new FuncDataTemplate<string>((line, _) =>
            new TextBlock { Text = line, FontSize = 11, TextWrapping = TextWrapping.Wrap });
        ShowLicenses(false);
        AboutButton.Click += (_, _) =>
        {
            ShowLicenses(false);
            AboutPage.IsVisible = true;
        };
        LicensesButton.Click += (_, _) => ShowLicenses(!LicenseLines.IsVisible);
        CloseAboutButton.Click += (_, _) => AboutPage.IsVisible = false;
    }

    private void ShowLicenses(bool show)
    {
        if (show) LicenseLines.ItemsSource ??= ReadLines("LICENSE").Append("").Concat(ReadLines("THIRD-PARTY-NOTICES.txt")).ToList();
        LicenseLines.IsVisible = show;
        PrivacyPage.IsVisible = !show;
        Localizer.Bind(LicensesButton, ContentProperty, show ? "PrivacyTitle" : "Licenses");
    }

    private static IEnumerable<string> ReadLines(string name)
    {
        using var reader = new StreamReader(AssetLoader.Open(new Uri($"avares://AllFiles.Mobile/Assets/{name}")));
        while (reader.ReadLine() is { } line) yield return line;
    }
}
