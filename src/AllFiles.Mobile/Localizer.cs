using System.ComponentModel;
using System.Globalization;
using System.Text.Json;
using Avalonia;
using Avalonia.Data;
using Avalonia.Data.Converters;
using Avalonia.Platform;

namespace AllFiles.Mobile;

/// <summary>A language of the app: its ISO code and its name in that same language.</summary>
public sealed record Language(string Code, string Name);

/// <summary>
/// The texts of the app. Each language is a file in <c>Assets/Languages</c>; everything shown through
/// <see cref="Bind"/> or <see cref="TExtension"/> changes at once when another one is chosen.
/// </summary>
public sealed class Localizer : INotifyPropertyChanged
{
    private const string Fallback = "en";
    private static readonly string[] Codes = ["es", "en", "ca", "fr", "de", "it", "pt"];

    private readonly Dictionary<string, Dictionary<string, string>> _texts = Codes.ToDictionary(code => code, Read);

    private Localizer() => Languages = [.. Codes.Select(code => new Language(code, _texts[code]["LanguageName"]))];

    public static Localizer Instance { get; } = new();

    public event PropertyChangedEventHandler? PropertyChanged;

    public IReadOnlyList<Language> Languages { get; }

    /// <summary>Code of the language in use.</summary>
    public string Current { get; private set; } = Fallback;

    /// <summary>The texts of one language, by key.</summary>
    public IReadOnlyDictionary<string, string> Texts(string code) => _texts[code];

    /// <summary>Changes the language. Without a known code it follows the system, or else English.</summary>
    public void Use(string? code)
    {
        if (code is null || !_texts.ContainsKey(code)) code = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;
        if (!_texts.ContainsKey(code)) code = Fallback;
        if (code == Current) return;
        Current = code;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Current)));
    }

    /// <summary>Keys that were asked for and do not exist. The tests check that it stays empty.</summary>
    internal static HashSet<string> Missing { get; } = [];

    /// <summary>The text in the current language, for things that are only shown once.</summary>
    public static string T(string key, params object[] args)
    {
        var texts = Instance._texts[Instance.Current];
        // A binding hides exceptions, so a missing text shows its key instead of leaving a gap.
        if (!texts.TryGetValue(key, out var text))
        {
            Missing.Add(key);
            return key;
        }
        return args.Length == 0 ? text : string.Format(CultureInfo.CurrentCulture, text, args);
    }

    /// <summary>Shows a text on a control and keeps it in the current language, until the result is disposed.</summary>
    public static IDisposable Bind(AvaloniaObject target, AvaloniaProperty property, string key, params object[] args) =>
        target.Bind(property, CreateBinding(key, args));

    internal static BindingBase CreateBinding(string key, params object[] args) => new Binding(nameof(Current))
    {
        Source = Instance,
        Mode = BindingMode.OneWay,
        Converter = new FuncValueConverter<string, string>(_ => T(key, args)),
    };

    private static Dictionary<string, string> Read(string code)
    {
        using var stream = AssetLoader.Open(new Uri($"avares://AllFiles.Mobile/Assets/Languages/{code}.json"));
        return JsonSerializer.Deserialize<Dictionary<string, string>>(stream)!;
    }
}

/// <summary>Writes a translated text in XAML: <c>{l:T OpenPdf}</c>.</summary>
public sealed class TExtension(string key)
{
    public BindingBase ProvideValue() => Localizer.CreateBinding(key);
}
