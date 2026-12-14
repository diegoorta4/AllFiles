namespace AllFiles.Mobile;

/// <summary>The only thing the app remembers: the language that was chosen.</summary>
internal sealed class Settings(string folder)
{
    private readonly string _path = Path.Combine(folder, "language.txt");

    /// <summary>Null until one is chosen.</summary>
    public string? Language
    {
        get => File.Exists(_path) ? File.ReadAllText(_path).Trim() : null;
        set
        {
            Directory.CreateDirectory(folder);
            File.WriteAllText(_path, value);
        }
    }
}
