namespace AllFiles.Mobile;

/// <summary>What Android calls each kind of file.</summary>
public static class MimeTypes
{
    public const string Pdf = "application/pdf";
    public const string Word = "application/vnd.openxmlformats-officedocument.wordprocessingml.document";
    public const string AnyImage = "image/*";

    /// <summary>The type of a file that the app writes, by its extension.</summary>
    public static string Of(string path) => Path.GetExtension(path) switch
    {
        ".pdf" => Pdf,
        ".docx" => Word,
        ".jpg" => "image/jpeg",
        ".png" => "image/png",
        ".webp" => "image/webp",
        _ => "application/octet-stream",
    };
}
