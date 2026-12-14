using System.Collections.Concurrent;
using SkiaSharp;

namespace AllFiles.Documents.Painting;

/// <summary>
/// The fonts the PDF is drawn with. A phone does not have the ones of Word, so the app brings free ones with the same
/// letter widths: the lines break where they did in Word. Letters they lack are looked for in the system.
/// </summary>
internal static class FontBook
{
    private const string Sans = "LiberationSans", Serif = "LiberationSerif", Mono = "LiberationMono", Calibri = "Carlito", Cambria = "Caladea";

    private static readonly Dictionary<string, string> Families = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Calibri"] = Calibri, ["Calibri Light"] = Calibri, ["Carlito"] = Calibri, ["Candara"] = Calibri, ["Corbel"] = Calibri,
        ["Cambria"] = Cambria, ["Cambria Math"] = Cambria, ["Caladea"] = Cambria, ["Constantia"] = Cambria,
        ["Courier New"] = Mono, ["Courier"] = Mono, ["Consolas"] = Mono, ["Lucida Console"] = Mono, ["Liberation Mono"] = Mono,
        ["Cascadia Mono"] = Mono, ["Cascadia Code"] = Mono, ["Menlo"] = Mono, ["Monaco"] = Mono, ["Roboto Mono"] = Mono,
        ["Times New Roman"] = Serif, ["Times"] = Serif, ["Liberation Serif"] = Serif, ["Georgia"] = Serif, ["Garamond"] = Serif,
        ["Book Antiqua"] = Serif, ["Palatino Linotype"] = Serif, ["Bookman Old Style"] = Serif, ["Century"] = Serif,
        ["Century Schoolbook"] = Serif, ["Baskerville Old Face"] = Serif, ["Baskerville"] = Serif, ["Didot"] = Serif,
        ["Merriweather"] = Serif, ["Playfair Display"] = Serif, ["EB Garamond"] = Serif, ["Noto Serif"] = Serif,
    };

    private static readonly ConcurrentDictionary<string, SKTypeface> Loaded = new();
    private static readonly ConcurrentDictionary<(int Letter, bool Bold, bool Italic), SKTypeface?> Substitutes = new();

    /// <summary>The font for a name in a Word document. Names it does not know become the one like Arial.</summary>
    public static SKTypeface Find(string? name, bool bold, bool italic)
    {
        var family = name is not null && Families.TryGetValue(name, out var known) ? known
            : name is not null && name.Contains("Mono", StringComparison.OrdinalIgnoreCase) ? Mono
            : name is not null && name.Contains("Serif", StringComparison.OrdinalIgnoreCase)
                && !name.Contains("Sans", StringComparison.OrdinalIgnoreCase) ? Serif
            : Sans;
        return Load($"{family}-{(bold, italic) switch { (true, true) => "BoldItalic", (true, false) => "Bold", (false, true) => "Italic", _ => "Regular" }}");
    }

    /// <summary>
    /// The text cut into pieces that each have a font with their letters: <paramref name="first"/> wherever it can.
    /// </summary>
    public static IEnumerable<(string Text, SKTypeface Font)> Split(string text, SKTypeface first, bool bold, bool italic)
    {
        if (first.ContainsGlyphs(text))
        {
            yield return (text, first);
            yield break;
        }
        var start = 0;
        SKTypeface? current = null;
        for (var i = 0; i < text.Length;)
        {
            var letter = char.IsSurrogatePair(text, i) ? char.ConvertToUtf32(text, i) : text[i];
            var length = letter > 0xFFFF ? 2 : 1;
            // Marks and joiners stay with the letter they belong to.
            var font = current is not null && (char.GetUnicodeCategory(text, i) is System.Globalization.UnicodeCategory.NonSpacingMark
                    or System.Globalization.UnicodeCategory.Format || current != first && letter == ' ')
                ? current
                : first.ContainsGlyph(letter) ? first : Substitute(letter, bold, italic) ?? first;
            if (current is not null && font != current)
            {
                yield return (text[start..i], current);
                start = i;
            }
            current = font;
            i += length;
        }
        if (current is not null) yield return (text[start..], current);
    }

    private static SKTypeface? Substitute(int letter, bool bold, bool italic) =>
        Substitutes.GetOrAdd((letter, bold, italic), key =>
        {
            // The other fonts of the app go first: they are the same on every phone.
            foreach (var family in (string[])[Sans, Serif, Calibri])
            {
                var own = Load($"{family}-{(key.Bold ? "Bold" : "Regular")}");
                if (own.ContainsGlyph(key.Letter)) return own;
            }
            return SKFontManager.Default.MatchCharacter(null, key.Bold ? SKFontStyle.Bold : SKFontStyle.Normal, null, key.Letter);
        });

    private static SKTypeface Load(string file) => Loaded.GetOrAdd(file, name =>
    {
        using var stream = typeof(FontBook).Assembly.GetManifestResourceStream("Fonts/" + name)!;
        using var data = SKData.Create(stream);
        return SKTypeface.FromData(data);
    });
}
