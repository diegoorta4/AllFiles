using AllFiles.Mobile;
using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.OS;
using Android.Provider;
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
// Offers the app to open the documents of other apps, such as the file manager and the mail, and to receive shared files.
// It does not offer to open pictures: it would only get in the way of the gallery.
[IntentFilter([Intent.ActionView], Categories = [Intent.CategoryDefault], DataMimeTypes = [MimeTypes.Pdf, MimeTypes.Word], DataSchemes = ["content", "file"])]
[IntentFilter([Intent.ActionSend], Categories = [Intent.CategoryDefault], DataMimeTypes = [MimeTypes.Pdf, MimeTypes.Word, MimeTypes.AnyImage])]
[IntentFilter([Intent.ActionSendMultiple], Categories = [Intent.CategoryDefault], DataMimeTypes = [MimeTypes.AnyImage])]
public sealed class MainActivity : AvaloniaMainActivity
{
    protected override void OnCreate(Bundle? savedInstanceState)
    {
        // When Android brings the app back it repeats the intent that started it, whose files were already taken.
        if (savedInstanceState is null && Intent?.Flags.HasFlag(ActivityFlags.LaunchedFromHistory) == false) TakeShared(Intent);
        base.OnCreate(savedInstanceState);
        MainView.Leave = () => MoveTaskToBack(true);
    }

    protected override void OnNewIntent(Intent? intent)
    {
        base.OnNewIntent(intent);
        TakeShared(intent);
    }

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
            request.SetType(MimeTypes.Of(request.GetStringExtra(Intent.ExtraTitle) ?? ""));
            intent.PutExtra(Intent.ExtraIntent, request);
        }
        return intent;
    }

    /// <summary>Avalonia only knows about files that are opened, not about the ones that are shared.</summary>
    private void TakeShared(Intent? intent)
    {
        IEnumerable<Uri?> uris = intent?.Action switch
        {
            Intent.ActionSend => [Extra<Uri>(intent, Intent.ExtraStream)],
            Intent.ActionSendMultiple => IntentCompat.GetParcelableArrayListExtra(intent, Intent.ExtraStream, Java.Lang.Class.FromType(typeof(Uri)))?.Cast<Uri?>() ?? [],
            _ => [],
        };
        // Only what another app lends: a path could point to the files of this one.
        var files = uris.OfType<Uri>().Where(uri => uri.Scheme == ContentResolver.SchemeContent).Select(AsSource).ToList();
        if (files.Count > 0) MainView.Receive(files);
    }

    private SourceFile AsSource(Uri uri)
    {
        var resolver = ContentResolver!;
        return new(NameOf(uri), () => Task.Run(() => resolver.OpenInputStream(uri) ?? throw new FileNotFoundException(uri.ToString())));
    }

    private string NameOf(Uri uri)
    {
        try
        {
            using var row = ContentResolver!.Query(uri, [IOpenableColumns.DisplayName], null, null, null);
            if (row?.MoveToFirst() == true && row.GetString(0) is { Length: > 0 } name) return name;
        }
        catch (Java.Lang.Exception)
        {
            // Each app answers in its own way, and some do not.
        }
        return uri.LastPathSegment ?? "AllFiles";
    }

    private static T? Extra<T>(Intent intent, string name) where T : Java.Lang.Object =>
        IntentCompat.GetParcelableExtra(intent, name, Java.Lang.Class.FromType(typeof(T))) as T;
}
