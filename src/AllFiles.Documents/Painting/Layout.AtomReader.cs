using System.Globalization;
using System.Text;
using Filee.Engines.Hwp.Hwpx;
using SkiaSharp;

namespace AllFiles.Documents.Painting;

internal sealed partial class Layout
{
    /// <summary>Cuts the content of a paragraph into words, spaces, tabs and pictures.</summary>
    private sealed class AtomReader(Layout layout, HParagraph paragraph, float width, List<Floating> floating)
    {
        private readonly List<Atom> _atoms = [];
        private readonly StringBuilder _word = new();

        public List<Atom> Read(HText? prefix)
        {
            if (paragraph.List is { Numbered: true } && layout._numbers.MarkerOf(paragraph) is { Length: > 0 } marker)
            {
                var format = paragraph.MarkFormat with { Underline = false, Strike = false, Shade = null };
                Add(Atom.ForText(marker, format, layout._fonts));
                Add(Atom.ForTab(format, layout._fonts));
            }
            if (prefix is not null) AddText(prefix.Text, prefix.Format, null);
            Read(paragraph.Inlines, null);
            return _atoms;
        }

        private void Read(IEnumerable<HInline> inlines, string? link)
        {
            foreach (var inline in inlines)
            {
                switch (inline)
                {
                    case HText text: AddText(text.Text, text.Format, link); break;
                    case HLineBreak line: Add(Atom.ForBreak(line.Format)); break;
                    case HTab tab: Add(Atom.ForTab(tab.Format, layout._fonts)); break;
                    case HLink inner: Read(inner.Content, inner.Target); break;
                    case HBookmark mark: Add(Atom.ForObject(0, 0, null, bookmark: mark.Name)); break;
                    case HField field: Add(Atom.ForText(layout.NumberOf(field.Kind), field.Format, layout._fonts, link)); break;
                    case HNote note:
                        var format = _atoms.LastOrDefault(a => a.Kind == AtomKind.Word)?.Format ?? paragraph.MarkFormat;
                        Add(Atom.ForText(layout.NumberOf(note), format with { Superscript = true, Underline = false }, layout._fonts, link, note.Endnote ? null : note));
                        break;
                    case HImage image: AddPicture(image, link); break;
                    case HTextBox box: AddTextBox(box); break;
                    case HShape shape: AddShape(shape); break;
                }
            }
        }

        private void Add(Atom atom)
        {
            if (_atoms.LastOrDefault() is { } before)
            {
                atom.CanBreakBefore |= atom.Kind switch
                {
                    AtomKind.Space or AtomKind.Break => false,
                    AtomKind.Tab => true,
                    // A bookmark takes no room: it stays with the word after it.
                    AtomKind.Object => atom.Width > 0 || before.Kind == AtomKind.Space,
                    _ => before.Kind is AtomKind.Space or AtomKind.Tab || before is { Kind: AtomKind.Object, Width: > 0 }
                        || before.Text is [_, .., '-' or '–' or '—'],
                };
            }
            _atoms.Add(atom);
        }

        private void AddText(string text, HCharFormat format, string? link)
        {
            for (var i = 0; i < text.Length; i++)
            {
                var c = text[i];
                var endsWithSpace = _word.Length > 0 && IsSpace(_word[^1]);
                if (c is '\t' or '\n')
                {
                    Flush(format, link);
                    Add(c == '\t' ? Atom.ForTab(format, layout._fonts) : Atom.ForBreak(format));
                }
                else if (c is '­' or '​' || char.IsControl(c))
                {
                    // Marks of where a word could be cut: they are not seen.
                }
                else if (IsSpace(c))
                {
                    if (!endsWithSpace) Flush(format, link);
                    _word.Append(c);
                }
                else if (IsIdeograph(c))
                {
                    // Chinese and Japanese have no spaces: a line can end at almost any letter.
                    Flush(format, link);
                    _word.Append(c);
                    Flush(format, link, canBreakBefore: char.GetUnicodeCategory(c) is not (UnicodeCategory.ClosePunctuation or UnicodeCategory.OtherPunctuation));
                }
                else
                {
                    if (endsWithSpace) Flush(format, link);
                    // The hyphen that does not let the line end is not in every font. The common one looks the same.
                    _word.Append(c == '‑' ? '-' : c);
                    if (c is '-' or '–' or '—' && i + 1 < text.Length && char.IsLetter(text[i + 1])) Flush(format, link);
                }
            }
            Flush(format, link);
        }

        private void Flush(HCharFormat format, string? link, bool canBreakBefore = false)
        {
            if (_word.Length == 0) return;
            var atom = Atom.ForText(_word.ToString(), format, layout._fonts, link);
            _word.Clear();
            atom.CanBreakBefore = canBreakBefore || atom.Kind == AtomKind.Word && _atoms.LastOrDefault()?.Text is [var last] && IsIdeograph(last);
            Add(atom);
        }

        private static bool IsSpace(char c) => c is ' ' or '　';

        private static bool IsIdeograph(char c) =>
            c is >= '⺀' and <= '꓏' or >= '豈' and <= '﫿' or >= '＀' and <= '￯' && c != '　';

        private void AddPicture(HImage image, string? link)
        {
            var picture = layout.Load(image.Path);
            float w = (image.Width ?? 0) / 100f, h = (image.Height ?? 0) / 100f;
            if (w <= 0 || h <= 0)
            {
                // Without a size of its own, 96 dots are an inch.
                var ratio = picture is { Width: > 0 } ? picture.Height / (float)picture.Width : 1;
                if (w <= 0) w = h > 0 ? h / ratio : (picture?.Width ?? 96) * 0.75f;
                h = w * ratio;
            }
            if (image.Anchor is null && w > width) (w, h) = (width, h * width / w);
            Place(image.Anchor, w, h, link, (canvas, x, y) =>
            {
                if (picture is not null)
                {
                    canvas.DrawImage(picture, SKRect.Create(x, y, w, h), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
                    return;
                }
                using var grey = Ink.Fill("#E6E6E6");
                canvas.DrawRect(x, y, w, h, grey);
            });
        }

        private void AddTextBox(HTextBox box)
        {
            var pad = (Left: box.Padding.Left / 100f, Top: box.Padding.Top / 100f, Both: (box.Padding.Top + box.Padding.Bottom) / 100f);
            var w = Math.Max(1, box.Width / 100f);
            var strips = layout.Blocks(box.Blocks, Math.Max(10, w - pad.Left - box.Padding.Right / 100f));
            var content = Strips.HeightOf(strips);
            var h = Math.Max(box.Height / 100f, content + pad.Both);
            Place(box.Anchor, w, h, null, (canvas, x, y) =>
            {
                Ink.Shape(canvas, SKRect.Create(x, y, w, h), box.Shape, box.Fill, box.Gradient, box.Line, box.CornerRatio);
                var free = h - content - pad.Both;
                var top = y + pad.Top + box.VerticalAlign switch { HVerticalAlign.Center => free / 2, HVerticalAlign.Bottom => free, _ => 0 };
                Strips.Draw(strips, canvas, x + pad.Left, top, back: true);
                Strips.Draw(strips, canvas, x + pad.Left, top, back: false);
            });
        }

        private void AddShape(HShape shape)
        {
            float w = shape.Width / 100f, h = shape.Height / 100f;
            Place(shape.Anchor, w, h, null, (canvas, x, y) =>
            {
                if (shape.Kind != HShapeKind.Line)
                {
                    Ink.Shape(canvas, SKRect.Create(x, y, w, h), shape.Kind, shape.Fill, shape.Gradient, shape.Line, shape.CornerRatio);
                    return;
                }
                var rises = shape.FlipHorizontal != shape.FlipVertical;
                Ink.Line(canvas, shape.Line, x, rises ? y + h : y, x + w, rises ? y : y + h);
            });
        }

        private void Place(HAnchor? anchor, float w, float h, string? link, Action<SKCanvas, float, float> draw)
        {
            if (anchor is null) Add(Atom.ForObject(w, h, draw, link));
            else floating.Add(new(anchor, w, h, draw));
        }
    }
}
