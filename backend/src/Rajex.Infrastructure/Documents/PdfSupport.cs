using System.Globalization;
using MigraDoc.DocumentObjectModel;
using MigraDoc.Rendering;
using PdfSharp.Fonts;

namespace Rajex.Infrastructure.Documents;

/// <summary>Serves the bundled DejaVu Sans fonts (they include the ₹ sign) to PDFsharp, so PDFs look the same on every server.</summary>
public sealed class BundledFontResolver : IFontResolver
{
    public const string Family = "DejaVu Sans";
    private static readonly Lazy<byte[]> Regular = new(() => Load("DejaVuSans.ttf"));
    private static readonly Lazy<byte[]> Bold = new(() => Load("DejaVuSans-Bold.ttf"));

    private static byte[] Load(string file)
    {
        using var s = typeof(BundledFontResolver).Assembly.GetManifestResourceStream($"Rajex.Fonts.{file}")
            ?? throw new InvalidOperationException($"Embedded font {file} is missing.");
        using var ms = new MemoryStream();
        s.CopyTo(ms);
        return ms.ToArray();
    }

    public FontResolverInfo? ResolveTypeface(string familyName, bool bold, bool italic) =>
        new(bold ? "DejaVuSans-Bold" : "DejaVuSans", false, italic);

    public byte[]? GetFont(string faceName) => faceName == "DejaVuSans-Bold" ? Bold.Value : Regular.Value;
}

public static class PdfSupport
{
    private static readonly object Gate = new();
    private static bool registered;

    public static void EnsureFonts()
    {
        lock (Gate)
        {
            if (registered) return;
            if (GlobalFontSettings.FontResolver is null) GlobalFontSettings.FontResolver = new BundledFontResolver();
            registered = true;
        }
    }

    public static Document NewDocument(string title, bool landscape)
    {
        EnsureFonts();
        var doc = new Document();
        doc.Info.Title = title;
        var normal = doc.Styles[StyleNames.Normal]!;
        normal.Font.Name = BundledFontResolver.Family;
        normal.Font.Size = 8.5;
        var sec = doc.AddSection();
        sec.PageSetup = doc.DefaultPageSetup.Clone();
        sec.PageSetup.PageFormat = PageFormat.A4;
        sec.PageSetup.Orientation = landscape ? Orientation.Landscape : Orientation.Portrait;
        sec.PageSetup.LeftMargin = sec.PageSetup.RightMargin = Unit.FromCentimeter(1.5);
        sec.PageSetup.TopMargin = Unit.FromCentimeter(1.5);
        sec.PageSetup.BottomMargin = Unit.FromCentimeter(1.8);
        return doc;
    }

    public static void Footer(Section sec, string text)
    {
        var p = sec.Footers.Primary.AddParagraph();
        p.Format.Font.Size = 7;
        p.Format.Font.Color = Colors.Gray;
        p.AddText($"{text} · page ");
        p.AddPageField();
        p.AddText(" of ");
        p.AddNumPagesField();
    }

    public static byte[] Render(Document doc)
    {
        var r = new PdfDocumentRenderer { Document = doc };
        r.RenderDocument();
        using var ms = new MemoryStream();
        r.PdfDocument.Save(ms, false);
        return ms.ToArray();
    }

    public static double Width(Section sec) =>
        (sec.PageSetup.Orientation == Orientation.Landscape ? 29.7 : 21.0) - sec.PageSetup.LeftMargin.Centimeter - sec.PageSetup.RightMargin.Centimeter;

    /// <summary>Indian digit grouping (1,23,45,678.90), independent of the server's culture settings.</summary>
    public static string Money(decimal v)
    {
        var neg = v < 0;
        var s = Math.Abs(decimal.Round(v, 2, MidpointRounding.AwayFromZero)).ToString("0.00", CultureInfo.InvariantCulture);
        var whole = s[..^3];
        var frac = s[^3..];
        if (whole.Length > 3)
        {
            var head = whole[..^3];
            var tail = whole[^3..];
            var parts = new List<string>();
            while (head.Length > 2) { parts.Insert(0, head[^2..]); head = head[..^2]; }
            if (head.Length > 0) parts.Insert(0, head);
            whole = string.Join(",", parts) + "," + tail;
        }
        return (neg ? "-" : "") + whole + frac;
    }

    public static string Date(DateOnly d) => d.ToString("dd MMM yyyy", CultureInfo.InvariantCulture);
}

/// <summary>A report table as a PDF: title block, a header row repeated on every page, amounts right-aligned.</summary>
public static class TablePdf
{
    public static byte[] Render(string company, string title, string? subtitle, string[] header, IEnumerable<object?[]> rows, DateTimeOffset generatedAt)
    {
        var data = rows.ToList();
        var doc = PdfSupport.NewDocument(title, landscape: header.Length > 6);
        var sec = doc.LastSection;
        var h = sec.AddParagraph(company);
        h.Format.Font.Size = 10; h.Format.Font.Bold = true;
        var t = sec.AddParagraph(title);
        t.Format.Font.Size = 14; t.Format.Font.Bold = true; t.Format.SpaceAfter = Unit.FromPoint(2);
        if (subtitle is not null) sec.AddParagraph(subtitle).Format.SpaceAfter = Unit.FromPoint(8);
        PdfSupport.Footer(sec, $"{company} · {title} · generated {generatedAt:dd MMM yyyy HH:mm} UTC");

        var numeric = Enumerable.Range(0, header.Length).Select(c => data.Any(r => c < r.Length && r[c] is decimal or int or long)).ToArray();
        var weights = Enumerable.Range(0, header.Length).Select(c =>
        {
            var max = Math.Max(header[c].Length, data.Take(500).Select(r => c < r.Length ? Cell(r[c]).Length : 0).DefaultIfEmpty(0).Max());
            return Math.Clamp(max, 4, 45);
        }).ToArray();
        var total = weights.Sum();
        var width = PdfSupport.Width(sec);
        var table = sec.AddTable();
        table.Borders.Bottom.Width = 0.25; table.Borders.Bottom.Color = Colors.LightGray;
        table.Format.Font.Size = header.Length > 9 ? 7 : 8;
        for (var c = 0; c < header.Length; c++) table.AddColumn(Unit.FromCentimeter(width * weights[c] / total));
        var hr = table.AddRow();
        hr.HeadingFormat = true; hr.Shading.Color = new Color(232, 236, 242); hr.Format.Font.Bold = true;
        for (var c = 0; c < header.Length; c++)
        {
            hr.Cells[c].AddParagraph(header[c]);
            if (numeric[c]) hr.Cells[c].Format.Alignment = ParagraphAlignment.Right;
        }
        foreach (var r in data)
        {
            var row = table.AddRow();
            for (var c = 0; c < header.Length && c < r.Length; c++)
            {
                row.Cells[c].AddParagraph(Cell(r[c]));
                if (numeric[c]) row.Cells[c].Format.Alignment = ParagraphAlignment.Right;
            }
        }
        if (data.Count == 0) sec.AddParagraph("No rows.").Format.SpaceBefore = Unit.FromPoint(6);
        return PdfSupport.Render(doc);
    }

    private static string Cell(object? v) => v switch
    {
        null => "",
        decimal d => PdfSupport.Money(d),
        DateOnly d => PdfSupport.Date(d),
        bool b => b ? "Yes" : "No",
        _ => v.ToString() ?? "",
    };
}
