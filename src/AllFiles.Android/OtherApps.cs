using AllFiles.Mobile;
using Android.Content;
using Android.Content.PM;
using Android.OS;
using AndroidX.Core.Content;

namespace AllFiles.Android;

/// <summary>Opens and shares the converted document with other apps, which only get to read that file.</summary>
internal sealed class OtherApps(Context context) : IOtherApps
{
    public bool Open(string path, string mimeType)
    {
        var intent = new Intent(Intent.ActionView);
        intent.SetDataAndType(UriOf(path), mimeType);
        intent.AddFlags(ActivityFlags.GrantReadUriPermission | ActivityFlags.NewTask);
        var manager = context.PackageManager!;
        var others = manager.QueryIntentActivities(intent, PackageInfoFlags.MatchDefaultOnly).Where(a => a.ActivityInfo!.PackageName != context.PackageName).ToList();
        if (others.Count == 0) return false;
        // The app that the user chose for this kind of file, unless it is this one, which also opens them.
        var usual = manager.ResolveActivity(intent, PackageInfoFlags.MatchDefaultOnly)?.ActivityInfo?.PackageName;
        if (others.Count == 1) intent.SetPackage(others[0].ActivityInfo!.PackageName);
        else if (!others.Any(a => a.ActivityInfo!.PackageName == usual)) intent = ChooserFor(intent);
        try
        {
            context.StartActivity(intent);
            return true;
        }
        catch (ActivityNotFoundException)
        {
            return false; // it was uninstalled just now
        }
    }

    public void Share(string path, string mimeType)
    {
        var uri = UriOf(path);
        var intent = new Intent(Intent.ActionSend);
        intent.SetType(mimeType);
        intent.PutExtra(Intent.ExtraStream, uri);
        // The permission to read the file reaches the app that is picked thanks to this.
        intent.ClipData = ClipData.NewRawUri(Path.GetFileName(path), uri);
        intent.AddFlags(ActivityFlags.GrantReadUriPermission);
        context.StartActivity(ChooserFor(intent));
    }

    /// <summary>The list of apps of the system, without this one.</summary>
    private Intent ChooserFor(Intent intent)
    {
        var chooser = Intent.CreateChooser(intent, (string?)null)!;
        chooser.AddFlags(ActivityFlags.NewTask);
        chooser.PutExtra(Intent.ExtraExcludeComponents, new IParcelable[] { new ComponentName(context, Java.Lang.Class.FromType(typeof(MainActivity))) });
        return chooser;
    }

    private global::Android.Net.Uri UriOf(string path) =>
        FileProvider.GetUriForFile(context, context.PackageName + ".files", new Java.IO.File(path))!;
}
