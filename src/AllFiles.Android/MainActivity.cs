using AllFiles.Mobile;
using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.OS;
using Android.Views;
using AndroidX.Core.Content;
using Avalonia.Android;
using Uri = Android.Net.Uri;

namespace AllFiles.Android;

[Activity(
    Label = "AllFiles",
    Theme = "@style/AllFilesTheme",
    MainLauncher = true,
    Exported = true,
    LaunchMode = LaunchMode.SingleTask,
    // Without these Android closes the screen, and the work on it, when the phone is turned.
    ConfigurationChanges = ConfigChanges.Orientation | ConfigChanges.ScreenSize | ConfigChanges.SmallestScreenSize
        | ConfigChanges.ScreenLayout | ConfigChanges.Density | ConfigChanges.UiMode | ConfigChanges.Keyboard
        | ConfigChanges.KeyboardHidden | ConfigChanges.Navigation | ConfigChanges.Locale | ConfigChanges.LayoutDirection
        | ConfigChanges.FontScale)]
// Offers the app to open the documents of other apps, such as the file manager and the mail, and to receive shared ones.
[IntentFilter([Intent.ActionView], Categories = [Intent.CategoryDefault], DataMimeTypes = [Pdf, Word], DataSchemes = ["content", "file"])]
[IntentFilter([Intent.ActionSend], Categories = [Intent.CategoryDefault], DataMimeTypes = [Pdf, Word])]
public sealed class MainActivity : AvaloniaMainActivity
{
    private const string Pdf = "application/pdf";
    private const string Word = "application/vnd.openxmlformats-officedocument.wordprocessingml.document";

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        Intent = AsOpened(Intent);
        base.OnCreate(savedInstanceState);
        MainView.Leave = () => MoveTaskToBack(true);
    }

    protected override void OnNewIntent(Intent? intent) => base.OnNewIntent(AsOpened(intent));

    // Avalonia takes the key as one step back and then Android asks for another. Only Android's is kept.
    public override bool DispatchKeyEvent(KeyEvent? e) =>
        e?.KeyCode == Keycode.Back
            ? e.Dispatch(this, Window?.DecorView.KeyDispatcherState, this)
            : base.DispatchKeyEvent(e);

    public override void StartActivityForResult(Intent? intent, int requestCode, Bundle? options) =>
        base.StartActivityForResult(WithKind(intent), requestCode, options);

    /// <summary>
    /// Avalonia asks for a new file without saying its kind. Then Android calls the second one "name.pdf (1)", which no
    /// app opens, instead of "name (1).pdf".
    /// </summary>
    private static Intent? WithKind(Intent? intent)
    {
        // It comes inside the request to choose an app.
        if (intent?.Action == Intent.ActionChooser && Extra<Intent>(intent, Intent.ExtraIntent) is { Action: Intent.ActionCreateDocument } request)
        {
            var isPdf = request.GetStringExtra(Intent.ExtraTitle)?.EndsWith(".pdf", StringComparison.Ordinal) == true;
            request.SetType(isPdf ? Pdf : Word);
            intent.PutExtra(Intent.ExtraIntent, request);
        }
        return intent;
    }

    /// <summary>Avalonia only knows about files that are opened, so a shared one is passed on as if it were.</summary>
    private static Intent? AsOpened(Intent? intent)
    {
        if (intent?.Action != Intent.ActionSend || Extra<Uri>(intent, Intent.ExtraStream) is not { } uri) return intent;
        var opened = new Intent(Intent.ActionView);
        opened.SetDataAndType(uri, intent.Type);
        opened.AddFlags(intent.Flags & ActivityFlags.GrantReadUriPermission);
        return opened;
    }

    private static T? Extra<T>(Intent intent, string name) where T : Java.Lang.Object =>
        IntentCompat.GetParcelableExtra(intent, name, Java.Lang.Class.FromType(typeof(T))) as T;
}
