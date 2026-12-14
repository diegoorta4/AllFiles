using System.Globalization;
using System.Text;
using Filee.Engines.Hwp.Hwpx;

namespace AllFiles.Documents.Painting;

/// <summary>Counts the items of the lists and writes their numbers: "1.", "b)", "iv.", "•".</summary>
internal sealed class ListNumbers
{
    private readonly Dictionary<HNumbering, int[]> _counters = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<HParagraph, string> _known = new(ReferenceEqualityComparer.Instance);

    /// <summary>The marker of an item. Asking again for the same one does not count it twice.</summary>
    public string MarkerOf(HParagraph paragraph)
    {
        if (!_known.TryGetValue(paragraph, out var marker)) _known[paragraph] = marker = Next(paragraph.List!);
        return marker;
    }

    private string Next(HListRef item)
    {
        var levels = item.Numbering.Levels;
        if (levels.Count == 0) return "•";
        var level = Math.Clamp(item.Level, 0, levels.Count - 1);
        if (levels[level].Bullet) return levels[level].Text is { Length: > 0 } bullet ? bullet : "•";

        // They start one before the first number, so the first item counts up to it.
        if (!_counters.TryGetValue(item.Numbering, out var counters))
            _counters[item.Numbering] = counters = [.. levels.Select(l => l.Start - 1)];
        counters[level]++;
        for (var i = 0; i < level; i++) counters[i] = Math.Max(counters[i], levels[i].Start);
        for (var i = level + 1; i < counters.Length; i++) counters[i] = levels[i].Start - 1;

        var text = levels[level].Text;
        for (var i = Math.Min(9, levels.Count); i >= 1; i--)
            text = text.Replace($"^{i}", Format(counters[i - 1], levels[i - 1].Format), StringComparison.Ordinal);
        return text;
    }

    private static string Format(int value, string format) => format switch
    {
        "LATIN_SMALL" when value > 0 => Letters(value, 'a'),
        "LATIN_CAPITAL" when value > 0 => Letters(value, 'A'),
        "ROMAN_SMALL" when value is > 0 and < 4000 => Roman(value).ToLowerInvariant(),
        "ROMAN_CAPITAL" when value is > 0 and < 4000 => Roman(value),
        "CIRCLED_DIGIT" when value is > 0 and <= 20 => ((char)('①' + value - 1)).ToString(),
        _ => value.ToString(CultureInfo.InvariantCulture),
    };

    // Word repeats the letter after the z: aa, bb, cc.
    private static string Letters(int value, char first) => new((char)(first + (value - 1) % 26), (value - 1) / 26 + 1);

    private static string Roman(int value)
    {
        (int Value, string Text)[] numerals =
        [
            (1000, "M"), (900, "CM"), (500, "D"), (400, "CD"), (100, "C"), (90, "XC"), (50, "L"), (40, "XL"), (10, "X"), (9, "IX"),
            (5, "V"), (4, "IV"), (1, "I"),
        ];
        var text = new StringBuilder();
        foreach (var (number, letters) in numerals)
            for (; value >= number; value -= number) text.Append(letters);
        return text.ToString();
    }
}
