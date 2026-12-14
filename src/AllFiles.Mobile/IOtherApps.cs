namespace AllFiles.Mobile;

/// <summary>Hands a file over to the other apps of the phone.</summary>
public interface IOtherApps
{
    /// <summary>Shows the file in the app that opens its kind. False when there is none.</summary>
    bool Open(string path, string mimeType);

    void Share(string path, string mimeType);
}
