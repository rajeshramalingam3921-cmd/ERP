using System.Collections.Concurrent;
using System.Text;
using System.Text.RegularExpressions;
using MigraDoc.DocumentObjectModel;
using MigraDoc.DocumentObjectModel.Tables;
using PdfSharp.Drawing;

namespace Rajex.Infrastructure.Documents;

/// <summary>How wide a text is in the bundled fonts, in cm for letters of 1 pt.</summary>
internal static class FontWidths
{
    private static readonly ConcurrentDictionary<(char Letter, bool Bold), double> Known = new();
    private static readonly Lazy<(XGraphics Paper, XFont Regular, XFont Bold)> Measure = new(() =>
    {
        PdfSupport.EnsureFonts();
        return (XGraphics.CreateMeasureContext(new XSize(10000, 10000), XGraphicsUnit.Point, XPageDirection.Downwards),
            new XFont(BundledFontResolver.Family, 100, XFontStyleEx.Regular), new XFont(BundledFontResolver.Family, 100, XFontStyleEx.Bold));
    });

    public static double Of(char letter, bool bold) => Known.GetOrAdd((letter, bold), k =>
    {
        lock (Measure)
            return Measure.Value.Paper.MeasureString(k.Letter.ToString(), k.Bold ? Measure.Value.Bold : Measure.Value.Regular).Width / 100 * 2.54 / 72;
    });
    public static double Of(string text, bool bold) => text.Sum(ch => Of(ch, bold));
}

/// <summary>Widths of the columns of printed tables: nothing is cut off at the edge of the page, and no amount runs into the next column.</summary>
internal static partial class TableWidths
{
    /// <summary>Space left and right of a text in its cell, in cm.</summary>
    public const double Padding = 0.12;
    private const double Around = 2 * Padding + 0.02;
    /// <summary>Smaller letters than this (in pt) are not used; a text that does not fit then goes on in the next line.</summary>
    private const double Smallest = 5;

    /// <summary>
    /// A report: the columns fill the page, every column has room for its longest word, and what is left goes to the columns with longer texts. Many columns get
    /// smaller letters.
    /// </summary>
    public static (double[] Widths, double FontSize) Report(string[] header, IReadOnlyList<string[]> rows, double page)
    {
        var (word, text) = Longest(header, rows, amounts: _ => false);
        for (var size = header.Length > 9 ? 7.0 : 8.0; ; size -= 0.5)
        {
            var least = word.Select(w => Math.Min(w * size, 4) + Around).ToArray();
            var whole = text.Zip(least, (t, l) => Math.Max(Math.Min(t * size, 8) + Around, l)).ToArray();
            double needed = least.Sum(), wished = whole.Sum();
            if (needed > page && size > Smallest) continue;
            return (needed >= page ? [.. least.Select(w => w * page / needed)]
                : wished <= page ? [.. whole.Select(w => w * page / wished)]
                : [.. least.Zip(whole, (l, w) => l + (w - l) * (page - needed) / (wished - needed))], size);
        }
    }

    /// <summary>
    /// The lines of an invoice, an order or a voucher: the usual widths. A column that is too narrow for its longest amount takes the room from the others, a
    /// description keeps at least 3 cm, and if there is not enough for all, the letters get smaller.
    /// </summary>
    public static (double[] Widths, double FontSize) Document(string[] header, double[] usual, IReadOnlyList<string[]> rows, Func<int, bool> amounts, double width, double size)
    {
        var (word, text) = Longest(header, rows, amounts);
        for (; ; size -= 0.5)
        {
            var least = word.Select((w, c) => Math.Max(Math.Min(w * size, 4), amounts(c) ? 0 : Math.Min(text[c] * size, 3)) + Around).ToArray();
            var needed = least.Sum();
            if (needed > width && size > Smallest) continue;
            if (needed >= width) return ([.. least.Select(w => w * width / needed)], size);
            for (var narrow = new bool[header.Length]; ;)
            {
                var free = width - least.Where((_, c) => narrow[c]).Sum();
                var shares = usual.Where((_, c) => !narrow[c]).Sum();
                var widths = usual.Select((u, c) => narrow[c] ? least[c] : u * free / shares).ToArray();
                var more = widths.Select((w, c) => narrow[c] || w < least[c]).ToArray();
                if (more.SequenceEqual(narrow)) return (widths, size);
                narrow = more;
            }
        }
    }

    /// <summary>The longest word and the longest text of each column, for letters of 1 pt. In a column with amounts nothing is parted: "1,250.5 KGS" is one word.</summary>
    private static (double[] Word, double[] Text) Longest(string[] header, IReadOnlyList<string[]> rows, Func<int, bool> amounts)
    {
        var word = new double[header.Length];
        var text = new double[header.Length];
        for (var c = 0; c < header.Length; c++)
            foreach (var (t, bold) in rows.Select(r => (r[c], false)).Prepend((header[c], true)))
            {
                text[c] = Math.Max(text[c], FontWidths.Of(t, bold));
                word[c] = Math.Max(word[c], amounts(c) && !bold ? FontWidths.Of(t, bold)
                    : Words().Matches(t).Select(m => FontWidths.Of(m.Value, bold)).DefaultIfEmpty(0).Max());
            }
        return (word, text);
    }

    /// <summary>What is kept in one line if the page has room for it: a word, a document number, a date.</summary>
    [GeneratedRegex(@"\d\d [A-Z][a-z]{2} \d{4}|\S+")]
    private static partial Regex Words();
    /// <summary>What cannot be parted by itself: a line can end at a space and after a hyphen.</summary>
    [GeneratedRegex(@"[^\s-]*-|[^\s-]+")]
    private static partial Regex Parts();

    /// <summary>A word that is longer than its column goes on in the next line instead of over the next column.</summary>
    public static string Fitted(string text, bool bold, double width, double size)
    {
        var room = (width - 2 * Padding) / size;
        return Parts().Replace(text, m =>
        {
            if (FontWidths.Of(m.Value, bold) <= room) return m.Value;
            var (s, line) = (new StringBuilder(), 0.0);
            foreach (var ch in m.Value)
            {
                var w = FontWidths.Of(ch, bold);
                if (line > 0 && line + w > room) { s.Append('\n'); line = 0; }
                s.Append(ch); line += w;
            }
            return s.ToString();
        });
    }
}

/// <summary>A table with a bold header row that is repeated on every page and amounts on the right. The caller adds lines and colours.</summary>
internal static class PrintedTable
{
    /// <summary>The lines of a document, with the usual widths of its columns as weights.</summary>
    public static Table Lines(Section sec, (string Name, double Weight)[] cols, double width, Func<int, bool> amounts, IEnumerable<string[]> lines, double size = 7.5)
    {
        var rows = lines.ToList();
        string[] header = [.. cols.Select(c => c.Name)];
        var (widths, letters) = TableWidths.Document(header, [.. cols.Select(c => c.Weight)], rows, amounts, width, size);
        var t = Add(sec, header, rows, widths, letters, amounts);
        t.TopPadding = t.BottomPadding = Unit.FromPoint(1);   // the letters do not touch the lines
        return t;
    }

    public static Table Add(Section sec, string[] header, IReadOnlyList<string[]> rows, double[] widths, double size, Func<int, bool> amounts)
    {
        var t = sec.AddTable();
        t.LeftPadding = t.RightPadding = Unit.FromCentimeter(TableWidths.Padding);
        t.Format.Font.Size = size;
        foreach (var w in widths) t.AddColumn(Unit.FromCentimeter(w));
        var h = t.AddRow();
        h.HeadingFormat = true; h.Format.Font.Bold = true;
        Fill(h, header, bold: true);
        foreach (var r in rows) Fill(t.AddRow(), r, bold: false);
        return t;

        void Fill(Row row, string[] cells, bool bold)
        {
            for (var c = 0; c < cells.Length; c++)
            {
                row.Cells[c].AddParagraph(TableWidths.Fitted(cells[c], bold, widths[c], size));
                if (amounts(c)) row.Cells[c].Format.Alignment = ParagraphAlignment.Right;
            }
        }
    }
}
