using System.Buffers.Binary;
using System.Text;
using SkiaSharp;

namespace AllFiles.Documents.Painting;

/// <summary>
/// Makes small copies of the fonts, with only the letters a document uses. Skia puts whole fonts in the PDF, which made
/// a one-page letter weigh more than a megabyte. The letters keep their numbers, so nothing already measured changes.
/// </summary>
internal sealed class FontSubset
{
    /// <summary>Fonts that cannot be cut and are bigger than this are drawn as shapes instead of going into the PDF.</summary>
    private const int MaxWholeFont = 1_500_000;

    private static readonly string[] Tables = ["cmap", "cvt ", "fpgm", "head", "hhea", "hmtx", "maxp", "name", "OS/2", "post", "prep"];

    private readonly Dictionary<SKTypeface, HashSet<ushort>> _used = [];
    private readonly Dictionary<SKTypeface, SKTypeface?> _cut = [];

    public void Use(SKTypeface face, IEnumerable<ushort> letters)
    {
        if (!_used.TryGetValue(face, out var used)) _used[face] = used = [];
        used.UnionWith(letters);
    }

    /// <summary>The font to draw with, or null when it is better to draw the shapes of the letters.</summary>
    public SKTypeface? For(SKTypeface face)
    {
        if (_cut.TryGetValue(face, out var cut)) return cut;
        using var stream = face.OpenStream(out var index);
        if (stream is null || !stream.HasLength) return _cut[face] = face;
        var font = new byte[stream.Length];
        var read = stream.Read(font, font.Length);
        if (read == font.Length && index == 0 && Cut(font, _used.GetValueOrDefault(face, [])) is { } small)
        {
            using var data = SKData.CreateCopy(small);
            cut = SKTypeface.FromData(data);
        }
        return _cut[face] = cut ?? (font.Length <= MaxWholeFont ? face : null);
    }

    /// <summary>The font file without the drawings of the other letters. Null for kinds of font it does not know.</summary>
    internal static byte[]? Cut(byte[] font, IReadOnlyCollection<ushort> letters)
    {
        try
        {
            if (U32(font, 0) is not (0x00010000 or 0x74727565)) return null;
            Dictionary<string, (int Offset, int Length)> tables = [];
            for (var i = 0; i < U16(font, 4); i++)
            {
                var entry = 12 + i * 16;
                tables[Encoding.ASCII.GetString(font, entry, 4)] = ((int)U32(font, entry + 8), (int)U32(font, entry + 12));
            }
            if (!tables.TryGetValue("glyf", out var glyf) || !tables.TryGetValue("loca", out var loca) || tables.ContainsKey("gvar")) return null;

            var head = tables["head"].Offset;
            var isLong = U16(font, head + 50) != 0;
            var count = U16(font, tables["maxp"].Offset + 4);
            int Start(int letter) => isLong ? (int)U32(font, loca.Offset + letter * 4) : U16(font, loca.Offset + letter * 2) * 2;

            // Some letters are made of others, such as the accented ones.
            var kept = new HashSet<int> { 0 };
            var pending = new Stack<int>(letters.Select(l => (int)l).Append(0));
            while (pending.TryPop(out var letter))
            {
                if (letter >= count) continue;
                kept.Add(letter);
                var at = glyf.Offset + Start(letter);
                if (Start(letter + 1) == Start(letter) || (short)U16(font, at) >= 0) continue;
                int flags;
                at += 10;
                do
                {
                    flags = U16(font, at);
                    var part = U16(font, at + 2);
                    if (!kept.Contains(part)) pending.Push(part);
                    at += 4 + ((flags & 0x0001) != 0 ? 4 : 2)
                        + ((flags & 0x0008) != 0 ? 2 : (flags & 0x0040) != 0 ? 4 : (flags & 0x0080) != 0 ? 8 : 0);
                } while ((flags & 0x0020) != 0);
            }

            using var drawings = new MemoryStream();
            var starts = new byte[(count + 1) * 4];
            for (var letter = 0; letter < count; letter++)
            {
                BinaryPrimitives.WriteUInt32BigEndian(starts.AsSpan(letter * 4), (uint)drawings.Length);
                if (!kept.Contains(letter)) continue;
                drawings.Write(font, glyf.Offset + Start(letter), Start(letter + 1) - Start(letter));
                while (drawings.Length % 4 != 0) drawings.WriteByte(0);
            }
            BinaryPrimitives.WriteUInt32BigEndian(starts.AsSpan(count * 4), (uint)drawings.Length);

            List<(string Name, byte[] Data)> output = [("glyf", drawings.ToArray()), ("loca", starts)];
            foreach (var name in Tables)
            {
                if (!tables.TryGetValue(name, out var table)) continue;
                var data = font.AsSpan(table.Offset, table.Length).ToArray();
                if (name == "head") BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(50), 1);
                output.Add((name, data));
            }
            return Write([.. output.OrderBy(t => t.Name, StringComparer.Ordinal)]);
        }
        catch (Exception e) when (e is IndexOutOfRangeException or ArgumentException or KeyNotFoundException or OverflowException)
        {
            return null;
        }
    }

    private static byte[] Write(List<(string Name, byte[] Data)> tables)
    {
        var font = new byte[12 + tables.Count * 16 + tables.Sum(t => (t.Data.Length + 3) & ~3)];
        BinaryPrimitives.WriteUInt32BigEndian(font, 0x00010000);
        var log = (int)Math.Log2(tables.Count);
        BinaryPrimitives.WriteUInt16BigEndian(font.AsSpan(4), (ushort)tables.Count);
        BinaryPrimitives.WriteUInt16BigEndian(font.AsSpan(6), (ushort)(16 << log));
        BinaryPrimitives.WriteUInt16BigEndian(font.AsSpan(8), (ushort)log);
        BinaryPrimitives.WriteUInt16BigEndian(font.AsSpan(10), (ushort)(tables.Count * 16 - (16 << log)));
        var at = 12 + tables.Count * 16;
        for (var i = 0; i < tables.Count; i++)
        {
            var (name, data) = tables[i];
            data.CopyTo(font, at);
            var entry = font.AsSpan(12 + i * 16);
            Encoding.ASCII.GetBytes(name, entry);
            uint sum = 0;
            for (var j = at; j < at + ((data.Length + 3) & ~3); j += 4) sum = unchecked(sum + U32(font, j));
            BinaryPrimitives.WriteUInt32BigEndian(entry[4..], sum);
            BinaryPrimitives.WriteUInt32BigEndian(entry[8..], (uint)at);
            BinaryPrimitives.WriteUInt32BigEndian(entry[12..], (uint)data.Length);
            at += (data.Length + 3) & ~3;
        }
        return font;
    }

    private static int U16(byte[] data, int at) => BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(at));

    private static uint U32(byte[] data, int at) => BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(at));
}
