using System.IO.Compression;
using Rajex.Infrastructure.Documents;

namespace Rajex.Tests.Unit;

public class DocumentWriterTests
{
    private static Dictionary<string, string> Unzip(byte[] bytes)
    {
        using var zip = new ZipArchive(new MemoryStream(bytes));
        return zip.Entries.ToDictionary(e => e.FullName, e => new StreamReader(e.Open()).ReadToEnd());
    }

    [Fact]
    public void Xlsx_has_the_required_parts_and_typed_cells()
    {
        var bytes = XlsxWriter.Write("Trial balance", "Acme · Trial balance", "1 Apr 2026 to 31 Mar 2027", ["Code", "Date", "Amount", "Count", "Active"],
            [["1110", new DateOnly(2026, 4, 1), 1234.5m, 3, true], ["<A&B>", null, -10m, 0, false]]);
        var parts = Unzip(bytes);
        foreach (var p in new[] { "[Content_Types].xml", "_rels/.rels", "xl/workbook.xml", "xl/_rels/workbook.xml.rels", "xl/styles.xml", "xl/worksheets/sheet1.xml" })
            Assert.True(parts.ContainsKey(p), p);
        var sheet = parts["xl/worksheets/sheet1.xml"];
        Assert.Contains("<v>1234.5", sheet);                     // decimal as a number
        Assert.Contains($"<v>{new DateTime(2026, 4, 1).ToOADate()}</v>", sheet);   // date as a serial with a date style
        Assert.Contains("<v>3</v>", sheet);
        Assert.Contains(">Yes<", sheet);
        Assert.Contains("&lt;A&amp;B&gt;", sheet);               // text escaped
        Assert.DoesNotContain("<A&B>", sheet);
        Assert.Contains("<autoFilter", sheet);
        Assert.Contains("Trial balance", parts["xl/workbook.xml"]);
    }

    [Fact]
    public void Xlsx_sheet_name_is_made_valid()
    {
        var parts = Unzip(XlsxWriter.Write("P&L: a/b [x] with a very long name over thirty-one chars", null, null, ["A"], []));
        var wb = parts["xl/workbook.xml"];
        var name = System.Text.RegularExpressions.Regex.Match(wb, "<sheet name=\"([^\"]*)\"").Groups[1].Value;
        Assert.True(System.Net.WebUtility.HtmlDecode(name).Length <= 31);
        Assert.DoesNotContain(":", name); Assert.DoesNotContain("/", name); Assert.DoesNotContain("[", name);
    }

    [Theory]
    [InlineData(0, "A")]
    [InlineData(25, "Z")]
    [InlineData(26, "AA")]
    [InlineData(51, "AZ")]
    [InlineData(52, "BA")]
    [InlineData(701, "ZZ")]
    [InlineData(702, "AAA")]
    public void Column_letters(int index, string expected) => Assert.Equal(expected, XlsxWriter.Col(index));

    [Theory]
    [InlineData("0", "0.00")]
    [InlineData("999.5", "999.50")]
    [InlineData("1000", "1,000.00")]
    [InlineData("123456.78", "1,23,456.78")]
    [InlineData("12345678.9", "1,23,45,678.90")]
    [InlineData("-1500000", "-15,00,000.00")]
    [InlineData("0.005", "0.01")]
    public void Money_uses_indian_grouping(string value, string expected) => Assert.Equal(expected, PdfSupport.Money(decimal.Parse(value, System.Globalization.CultureInfo.InvariantCulture)));

    [Fact]
    public void Table_pdf_renders_many_pages_with_rupee_text()
    {
        var rows = Enumerable.Range(1, 400).Select(i => new object?[] { $"A{i}", $"Ledger ₹ {i}", new DateOnly(2026, 4, 1).AddDays(i % 300), i * 10.5m }).ToList();
        var pdf = TablePdf.Render("Acme Industries", "Ledger", "1 Apr 2026 to 31 Mar 2027", ["Code", "Name", "Date", "Amount"], rows, DateTimeOffset.UtcNow);
        Assert.Equal("%PDF-", System.Text.Encoding.ASCII.GetString(pdf, 0, 5));
        var text = System.Text.Encoding.Latin1.GetString(pdf);
        var pages = System.Text.RegularExpressions.Regex.Matches(text, @"/Type\s*/Page[^s]").Count;
        Assert.True(pages >= 5, $"expected several pages, got {pages}");
        Assert.Contains("DejaVu", text);                        // the bundled font is embedded
    }

    [Fact]
    public void Table_pdf_with_no_rows_still_renders()
    {
        var pdf = TablePdf.Render("Acme", "Empty", null, ["A", "B"], [], DateTimeOffset.UtcNow);
        Assert.Equal("%PDF-", System.Text.Encoding.ASCII.GetString(pdf, 0, 5));
    }
}
