using System.Text.RegularExpressions;
using Filee.Engines.Hwp.Hwpx;
using UglyToad.PdfPig.Core;

namespace Filee.Engines.Pdf;

// Added by AllFiles: tables without rules, whose columns are only lined up by white space (most quotes and invoices).
// Filee reads those as loose paragraphs and may even mix up their order.
internal sealed partial class PdfDocumentReader
{
    /// <summary>White space (points) that separates two columns in every row of an aligned table.</summary>
    private const double MinColumnGap = 5;

    private static readonly char[] Raised = ['⁰', '¹', '²', '³', '⁴', '⁵', '⁶', '⁷', '⁸', '⁹'];

    private static readonly Regex Digits = new("^[0-9]{1,3}$", RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private sealed class Column(double left, double right)
    {
        public double Left { get; set; } = left;
        public double Right { get; set; } = right;
    }

    /// <summary>The aligned tables among <paramref name="words"/>; the words in them are taken out.</summary>
    private static List<RuledTable> AlignedTables(List<TextWord> words)
    {
        var tables = new List<RuledTable>();
        if (words.Count == 0)
            return tables;
        var pageRight = words.Max(w => w.Right);
        var rows = Lines(words).GroupBy(l => l.Row).Select(g => g.ToList()).ToList();
        for (var start = 0; start < rows.Count; start++)
        {
            if (!MayBeRow(rows[start]))
                continue;
            var columns = Widened([], rows[start]);
            var end = start; // last row with several parts
            for (var next = start + 1; next < rows.Count && Follows(rows[next - 1], rows[next]); next++)
            {
                if (rows[next].Count > 1 && !MayBeRow(rows[next]))
                    break;
                var widened = Widened(columns, rows[next]);
                if (widened.Count < columns.Count)
                    break; // text across the columns: the table ended above
                if (rows[next].Count == 1)
                {
                    // Wrapped text of a cell or a subtitle; it counts only when the table goes on below it.
                    if (widened.Count > columns.Count)
                        break;
                    columns = widened;
                    continue;
                }
                (columns, end) = (widened, next);
            }

            var block = rows.GetRange(start, end - start + 1);
            columns = block.Aggregate(new List<Column>(), Widened);
            if (!IsTable(block, columns))
                continue;
            tables.Add(AlignedTable(block, columns, pageRight));
            start = end;
        }
        var taken = tables.SelectMany(t => t.Cells).SelectMany(c => c.Words).ToHashSet();
        words.RemoveAll(taken.Contains);
        return tables;
    }

    private static bool MayBeRow(List<TextLine> row) =>
        row.Count > 1
        && !row.Any(p => p.RightToLeft || p.LeaderIndex >= 0)
        && !(row[0].Words.Count == 1 && ListStart.IsMatch(row[0].Words[0].Text) && row.Count == 2);

    private static bool Follows(List<TextLine> above, List<TextLine> below)
    {
        var size = Math.Max(above.Max(p => p.Size), below.Max(p => p.Size));
        return above.Min(p => p.Baseline) - below.Max(p => p.Baseline) <= 2.6 * size;
    }

    /// <summary>The columns after adding a row: parts that overlap a column (or nearly touch it) belong to it.</summary>
    private static List<Column> Widened(List<Column> columns, List<TextLine> row)
    {
        var result = new List<Column>();
        foreach (var (left, right) in columns.Select(c => (c.Left, c.Right)).Concat(row.Select(p => (p.Left, p.Right))).OrderBy(c => c.Left))
        {
            if (result.Count > 0 && left - result[^1].Right < MinColumnGap)
                result[^1].Right = Math.Max(result[^1].Right, right);
            else
                result.Add(new Column(left, right));
        }
        return result;
    }

    private static int ColumnOf(List<Column> columns, TextLine part) => columns.FindLastIndex(c => c.Left <= part.Left + 0.01);

    private static bool IsTable(List<List<TextLine>> rows, List<Column> columns)
    {
        var full = rows.Count(r => r.Count > 1);
        if (columns.Count < 2 || columns.Count > 30 || full < (columns.Count == 2 ? 3 : 2))
            return false;
        // Every column goes on over several rows; otherwise the parts just happen to be apart.
        var parts = rows.SelectMany(r => r).GroupBy(p => ColumnOf(columns, p)).ToDictionary(g => g.Key, g => g.ToList());
        if (parts.Values.Count(p => p.Count >= 2) < 2)
            return false;
        // Text set in columns, as in a magazine: lines of several words that fill their column, side by side.
        var prose = parts.Count(p => p.Value.Count >= 3
            && p.Value.Count(l => l.Words.Count >= 4 && l.Right - l.Left > 0.85 * (columns[p.Key].Right - columns[p.Key].Left)) * 2 > p.Value.Count);
        return prose < 2;
    }

    private static RuledTable AlignedTable(List<List<TextLine>> rows, List<Column> columns, double pageRight)
    {
        // Columns of figures end at the same place: their right edge is where the column ends.
        var endsAligned = columns.Select((column, c) =>
        {
            var parts = rows.SelectMany(r => r).Where(p => ColumnOf(columns, p) == c).ToList();
            return parts.Count(p => column.Right - p.Right < 1.5) > parts.Count(p => p.Left - column.Left < 1.5);
        }).ToList();
        var xs = new double[columns.Count + 1];
        xs[0] = columns[0].Left;
        for (var c = 1; c < columns.Count; c++)
        {
            xs[c] = endsAligned[c - 1] ? columns[c - 1].Right
                : endsAligned[c] ? (columns[c - 1].Right + columns[c].Left) / 2
                : columns[c].Left;
        }
        xs[^1] = endsAligned[^1] ? columns[^1].Right : Math.Max(columns[^1].Right, pageRight);

        // The wrapped text of a cell belongs to the row above it.
        var merged = new List<List<TextLine>>();
        foreach (var row in rows)
        {
            if (merged.Count > 0 && row.Count == 1 && ColumnOf(columns, row[0]) > 0 && row[0].Text.Any(char.IsLetter)
                && merged[^1].Min(p => p.Baseline) - row[0].Baseline <= 1.35 * row[0].Size)
                merged[^1].AddRange(row);
            else
                merged.Add([.. row]);
        }

        var ys = new double[merged.Count + 1];
        for (var r = 1; r < merged.Count; r++)
            ys[r] = (merged[r - 1].Min(p => p.Bottom) + merged[r].Max(p => p.Top)) / 2;
        ys[0] = merged[0].Max(p => p.Top) + 1;
        ys[^1] = merged[^1].Min(p => p.Bottom) - 1;

        var cells = new List<RuledCell>();
        for (var r = 0; r < merged.Count; r++)
        {
            for (var c = 0; c < columns.Count; c++)
            {
                var cell = new RuledCell(r, c, 1, 1, new PdfRectangle(xs[c], ys[r + 1], xs[c + 1], ys[r]));
                cell.Words.AddRange(merged[r].Where(p => ColumnOf(columns, p) == c).SelectMany(p => p.Words));
                cells.Add(cell);
            }
        }
        return new RuledTable(new PdfRectangle(xs[0], ys[^1], xs[^1], ys[0]), xs, ys, cells) { Padding = 0 };
    }

    /// <summary>
    /// Small raised figures ("m2", footnote numbers) joined to the word they follow, as the raised digits of Unicode.
    /// The row is sorted from left to right.
    /// </summary>
    private static void JoinRaisedDigits(List<TextWord> row)
    {
        for (var i = 1; i < row.Count; i++)
        {
            var (before, word) = (row[i - 1], row[i]);
            if (!Digits.IsMatch(word.Text) || word.Size > 0.8 * before.Size || word.Baseline < before.Baseline + 0.15 * before.Size
                || word.Left - before.Right > 0.15 * before.Size)
                continue;
            var text = before.Text + string.Concat(word.Text.Select(d => Raised[d - '0']));
            var right = word.Right;
            row.RemoveAt(i);
            // The full stop or comma right after the figure.
            if (i < row.Count && row[i].Left - right < 0.15 * before.Size && row[i].Text.Length <= 2 && row[i].Text.All(char.IsPunctuation))
            {
                text += row[i].Text;
                right = row[i].Right;
                row.RemoveAt(i);
            }
            row[i - 1] = before with { Text = text, Right = right };
            i--;
        }
    }
}
