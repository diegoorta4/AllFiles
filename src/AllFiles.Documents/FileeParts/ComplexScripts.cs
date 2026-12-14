using System.Text;

namespace Filee.Engines.Infrastructure;

/// <summary>
/// The part of Filee's class of the same name that the PDF reader and the DOCX writer use. The whole one also searches
/// inside spreadsheets, mails and e-books, and would bring all their readers with it.
/// </summary>
internal static class ComplexScripts
{
    /// <summary>Whether the text has letters that join, run from right to left or stack (Arabic, Hebrew, Hindi, Thai...).</summary>
    public static bool Contains(string text) => text.EnumerateRunes().Any(rune => rune.Value
        is >= 0x0590 and <= 0x109F or >= 0x1780 and <= 0x18AF or >= 0x1900 and <= 0x1C4F
        or >= 0xA800 and <= 0xA82F or >= 0xA880 and <= 0xA95F or >= 0xA980 and <= 0xAAFF or >= 0xABC0 and <= 0xABFF
        or >= 0xFB1D and <= 0xFDFF or >= 0xFE70 and <= 0xFEFF or >= 0x10800 and <= 0x11FFF);

    private static bool IsRightToLeft(int codePoint) =>
        codePoint is >= 0x0590 and <= 0x08FF or >= 0xFB1D and <= 0xFDFF or >= 0xFE70 and <= 0xFEFF
            or >= 0x10800 and <= 0x10FFF or >= 0x1E800 and <= 0x1EFFF;

    /// <summary>-1 for mostly right-to-left letters, 1 for left-to-right letters or digits, 0 without either.</summary>
    public static int Direction(string text)
    {
        int rightToLeft = 0, leftToRight = 0, digits = 0;
        foreach (var rune in text.EnumerateRunes())
        {
            if (Rune.IsDigit(rune)) digits++;
            else if (!Rune.IsLetter(rune)) continue;
            else if (IsRightToLeft(rune.Value)) rightToLeft++;
            else leftToRight++;
        }
        return rightToLeft > 0 && rightToLeft >= leftToRight ? -1 : leftToRight + digits > 0 ? 1 : 0;
    }
}
