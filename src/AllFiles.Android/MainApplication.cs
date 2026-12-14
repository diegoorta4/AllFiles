using AllFiles.Documents;
using AllFiles.Mobile;
using Android.App;
using Android.Runtime;
using Avalonia.Android;

namespace AllFiles.Android;

[Application]
public sealed class MainApplication(nint reference, JniHandleOwnership transfer)
    : AvaloniaAndroidApplication<App>(reference, transfer)
{
    public override void OnCreate()
    {
        if (OperatingSystem.IsAndroidVersionAtLeast(28)) ImageConverter.SystemDecoder = SystemPictures.Decode;
        App.CreateMainView = () => new MainView(FilesDir!.AbsolutePath, CacheDir!.AbsolutePath, new OtherApps(this));
        base.OnCreate();
    }
}
