using System.IO.Compression;
using Rajex.Domain.Common;
using Rajex.Domain.Purchasing;
using Rajex.Domain.Sales;
using Rajex.Infrastructure.Documents;
using Rajex.Infrastructure.Services;

namespace Rajex.Tests.Unit;

public class WordingTests
{
    [Theory]
    [InlineData("BankTransfer", "Bank transfer")]
    [InlineData("Cheque", "Cheque")]
    [InlineData("Upi", "UPI")]
    [InlineData("SalesReturn", "Sales return")]
    [InlineData("PendingApproval", "Pending approval")]
    [InlineData("YearEndClosing", "Year end closing")]
    [InlineData("TdsChallan", "TDS challan")]
    [InlineData("PosCogs", "POS cost of goods sold")]
    [InlineData("", "")]
    public void A_name_from_the_program_is_told_in_words(string name, string words) => Assert.Equal(words, Wording.Words(name));

    [Fact]
    public void A_state_in_a_workbook_is_told_in_words()
    {
        using var zip = new ZipArchive(new MemoryStream(XlsxWriter.Write("Orders", null, null, ["Status", "Mode"], [[SalesOrderStatus.PendingApproval, PaymentMode.BankTransfer]])));
        var sheet = new StreamReader(zip.GetEntry("xl/worksheets/sheet1.xml")!.Open()).ReadToEnd();
        Assert.Contains(">Pending approval<", sheet);
        Assert.Contains(">Bank transfer<", sheet);
    }

    /// <summary>Only the columns that hold such names: a customer called McDonald keeps the name.</summary>
    [Fact]
    public void The_report_builder_changes_no_other_column()
    {
        Assert.Equal("Partially received", ReportBuilderService.Shown(Column("status"), "PartiallyReceived"));
        Assert.Equal("Near miss", ReportBuilderService.Shown(Column("kind"), "NearMiss"));
        Assert.Equal("McDonald", ReportBuilderService.Shown(Column("customerName"), "McDonald"));
        Assert.Equal(12.5m, ReportBuilderService.Shown(Column("status"), 12.5m));
        Assert.Null(ReportBuilderService.Shown(Column("status"), null));
        // The page gets a date as a text; a workbook must hold a date that can be sorted and grouped.
        Assert.Equal(new DateOnly(2026, 12, 31), ReportBuilderService.Shown(Column("entryDate", "date"), "2026-12-31"));
        Assert.Equal("2026-12-31", ReportBuilderService.Shown(Column("number"), "2026-12-31"));
        Assert.Equal("", ReportBuilderService.Shown(Column("entryDate", "date"), ""));
    }

    private static ReportColumnDef Column(string key, string type = "string") => new(key, key, type);
}
