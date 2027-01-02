using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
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

    /// <summary>Quantities, counts and percentages were texts: the sum of the column was 0.</summary>
    [Fact]
    public void A_quantity_is_a_number_in_a_workbook_and_has_no_forced_decimals()
    {
        var sheet = Unzip(XlsxWriter.Write("Stock", null, null, ["Quantity", "Rate", "Days"], [[new PlainNumber(1234.567m), PlainNumber.Of(12.50m), PlainNumber.Of(null)]]))["xl/worksheets/sheet1.xml"];
        Assert.Contains("<v>1234.567</v>", sheet);
        Assert.Contains("<v>12.5</v>", sheet);
        Assert.Equal(["1234.567", "12.5", "0", "-3"], new[] { 1234.567m, 12.50m, 0.000m, -3m }.Select(v => new PlainNumber(v).ToString()));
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

    private static string[] Titles(int n) => [.. Enumerable.Range(1, n).Select(i => $"Column {i}")];

    /// <summary>A report with many columns lay on an upright page, and its right part was cut off.</summary>
    [Theory]
    [InlineData(6, 595.276, 841.89)]
    [InlineData(7, 841.89, 595.276)]
    [InlineData(16, 841.89, 595.276)]
    public void A_wide_report_is_printed_on_its_side(int columns, double width, double height)
    {
        var pdf = Encoding.Latin1.GetString(TablePdf.Render("Acme", "Wide", null, Titles(columns), [Titles(columns)], DateTimeOffset.UtcNow));
        var box = Regex.Match(pdf, @"/MediaBox\s*\[0 0 ([\d.]+) ([\d.]+)\]");
        Assert.Equal((width, height), (double.Parse(box.Groups[1].Value, CultureInfo.InvariantCulture), double.Parse(box.Groups[2].Value, CultureInfo.InvariantCulture)));
    }

    [Fact]
    public void Every_word_of_a_report_has_room_in_its_column_and_the_columns_fill_the_page()
    {
        string[] header = ["Order", "Order date", "Expected delivery", "Status", "Customer", "Line", "Description", "Unit", "Ordered", "Delivered", "Invoiced", "To deliver",
            "Delivered not invoiced", "Rate", "Value to deliver", "Value not invoiced"];
        string[] row = ["SO/HO/2026-27/000002", "31 Dec 2026", "15 Jan 2027", "Partially delivered", "Sri Venkateswara Engineering Works", "1", "Centrifugal pump unit 5 HP", "NOS",
            "1250", "1000", "750", "250", "250", "12,34,567.50", "3,08,64,18,750.00", "3,08,64,18,750.00"];
        const double page = 26.7;
        var (widths, size) = TableWidths.Report(header, [row], page);
        Assert.Equal(page, widths.Sum(), 6);
        Assert.InRange(size, 5, 7);
        for (var c = 0; c < header.Length; c++)
        {
            var room = widths[c] - 2 * TableWidths.Padding;
            Assert.All(header[c].Split(' '), w => Assert.True(FontWidths.Of(w, true) * size <= room, $"'{w}' in column {c + 1}"));
            Assert.All(row[c].Split(' '), w => Assert.True(FontWidths.Of(w, false) * size <= room, $"'{w}' in column {c + 1}"));
        }
        Assert.True(FontWidths.Of(row[1], false) * size <= widths[1] - 2 * TableWidths.Padding, "a date stays in one line");

        // Few short columns fill the page as well; one text without a space does not push the others out.
        Assert.Equal(18, TableWidths.Report(["Code", "Name"], [["1", "A"]], 18).Widths.Sum(), 6);
        var (few, _) = TableWidths.Report(["Code", "Reference"], [["1", new string('W', 400)]], 18);
        Assert.Equal(18, few.Sum(), 6);
        Assert.True(few[0] > 1);
    }

    private static readonly string[] InvoiceColumns = ["#", "Description", "HSN/SAC", "Qty", "Rate", "Disc.", "Taxable", "GST%", "CGST", "SGST", "Total"];
    private static readonly double[] InvoiceWidths = [0.5, 4.4, 1.5, 1.2, 1.7, 1.3, 1.9, 1.1, 1.5, 1.5, 1.9];

    /// <summary>CGST, SGST and the total of a line of some lakhs were printed over each other.</summary>
    [Theory]
    [InlineData("1234.567 NOS", "98,765.43", "62,500.00", "11,87,500.00", "1,06,875.00", "14,01,250.00")]
    [InlineData("1234.567 NOS", "2,50,000.00", "1,25,00,000.00", "12,50,00,000.00", "1,12,50,000.00", "14,75,00,000.00")]
    [InlineData("99999.999 NOS", "99,99,999.00", "9,99,99,999.00", "999,99,99,999.00", "89,99,99,999.00", "1,179,99,99,999.00")]
    public void Every_amount_of_an_invoice_has_room_in_its_column(string quantity, string rate, string discount, string taxable, string tax, string total)
    {
        string[] line = ["1", "Centrifugal pump unit 5 HP with coupling and base frame", "998311", quantity, rate, discount, taxable, "18", tax, tax, total];
        var (widths, size) = TableWidths.Document(InvoiceColumns, InvoiceWidths, [line], c => c >= 3, 18, 7.5);
        Assert.Equal(18, widths.Sum(), 6);
        Assert.InRange(size, 5, 7.5);
        for (var c = 0; c < line.Length; c++)
            if (c != 1) Assert.True(FontWidths.Of(line[c], false) * size <= widths[c] - 2 * TableWidths.Padding, $"'{line[c]}' at {size} pt in {widths[c]:0.00} cm");
        Assert.True(widths[1] >= 3, "the description can still be read");
        Assert.All(line, t => Assert.Equal(t, TableWidths.Fitted(t, bold: false, 100, size)));
    }

    [Fact]
    public void An_invoice_with_small_amounts_keeps_its_usual_widths()
    {
        string[] line = ["1", "Water pump", "8413", "10 NOS", "1,000.00", "0.00", "10,000.00", "18", "900.00", "900.00", "11,800.00"];
        var (widths, size) = TableWidths.Document(InvoiceColumns, InvoiceWidths, [line], c => c >= 3, 18, 7.5);
        Assert.Equal(7.5, size);
        var unit = 18 / InvoiceWidths.Sum();
        // The column of the tax code is a little narrow for its own title, and takes that room from the others.
        for (var c = 0; c < widths.Length; c++) Assert.InRange(widths[c], InvoiceWidths[c] * unit * 0.95, InvoiceWidths[c] * unit * 1.2);
    }

    [Fact]
    public void A_counter_receipt_has_room_for_a_lakh_and_parts_a_text_that_is_too_long()
    {
        string[] line = ["Centrifugal pump unit 5 HP", "2", "1,25,000.00", "2,95,000.00"];
        var (widths, size) = TableWidths.Document(["Item", "Qty", "Rate", "Amt"], [34, 12, 12, 14], [line], c => c >= 1, 7.2, 7.5);
        Assert.Equal(7.2, widths.Sum(), 6);
        for (var c = 1; c < line.Length; c++) Assert.True(FontWidths.Of(line[c], false) * size <= widths[c] - 2 * TableWidths.Padding, line[c]);

        var code = new string('W', 60);
        var parted = TableWidths.Fitted(code, bold: false, 3, 7.5);
        Assert.Equal(code, parted.Replace("\n", ""));
        Assert.All(parted.Split('\n'), part => Assert.True(FontWidths.Of(part, false) * 7.5 <= 3 - 2 * TableWidths.Padding));
    }

    /// <summary>The library measures with the font that was used last, whoever used it: words and amounts were printed in the wrong place when two people made a file at
    /// the same moment.</summary>
    [Fact]
    public async Task Files_made_at_the_same_time_keep_every_text_in_its_place()
    {
        static byte[] Page() => PrintedPage.Drawn(TablePdf.Render("Rajex", "General ledger", "01 Apr 2026 to 31 Mar 2027", ["Date", "Document", "Debit", "Credit"],
            Enumerable.Range(1, 20).Select(i => new object?[] { new DateOnly(2026, 4, i), $"SI/HO/2026-27/{i:000000}", 125000.50m * i, 0m }),
            new DateTimeOffset(2026, 12, 31, 3, 0, 0, TimeSpan.Zero)));

        var alone = Page();
        Assert.All(await Task.WhenAll(Enumerable.Range(0, 80).Select(_ => Task.Run(Page))), page => Assert.Equal(alone, page));
    }
}
