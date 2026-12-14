using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;

namespace AllFiles.Mobile;

public sealed partial class App : Application
{
    /// <summary>Creates the interface. The Android project sets it.</summary>
    public static Func<MainView>? CreateMainView { get; set; }

    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IActivityApplicationLifetime activity) activity.MainViewFactory = CreateMainView;
        base.OnFrameworkInitializationCompleted();
    }
}
