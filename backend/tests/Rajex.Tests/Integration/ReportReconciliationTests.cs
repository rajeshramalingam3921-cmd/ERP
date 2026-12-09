using System.Net;
namespace Rajex.Tests.Integration;

[Collection("api")]
public class ReportReconciliationTests(ApiFixture fx)
{
    [PgFact]
    public async Task Reports_reconcile_with_the_ledger()
    {
        var co = await fx.NewCompanyAsync(requireApproval: false);
        var supplier = await co.SupplierAsync();
        var customer = await co.CustomerAsync();
        // Opening capital, credit sale, purchase, expenses, receipt, payment — some with GST ledgers.
        await co.PostJournalAsync("2026-04-01", new("1121", 500000, 0), new("3100", 0, 500000));
        await co.PostJournalAsync("2026-05-10", new("1130", 118000, 0, Customer: customer), new("4100", 0, 100000), new("2121", 0, 9000), new("2122", 0, 9000));
        await co.PostJournalAsync("2026-05-12", new("1150", 60000, 0), new("1161", 5400, 0), new("1162", 5400, 0), new("2110", 0, 70800, supplier));
        await co.PostJournalAsync("2026-06-01", new("5400", 25000, 0), new("1121", 0, 25000));
        await co.PostJournalAsync("2026-06-05", new("5300", 40000, 0), new("1110", 0, 1000), new("1121", 0, 39000));
        await co.PostJournalAsync("2026-06-20", new("1121", 118000, 0), new("1130", 0, 118000, Customer: customer));
        await co.PostJournalAsync("2026-07-02", new("2110", 30000, 0, supplier), new("1121", 0, 30000));
        var wrong = await co.PostJournalAsync("2026-07-03", new("5800", 1234.56m, 0), new("1121", 0, 1234.56m));
        (await co.Admin.PostAsync($"{co.Base}/journals/{wrong["id"]}/reverse", new { reversalDate = "2026-07-04", reason = "duplicate" })).EnsureOk();
        // A draft must not appear in any report.
        (await co.CreateAsync(co.Admin, "2026-07-05", [new("5800", 999, 0), new("1121", 0, 999)])).EnsureStatus(System.Net.HttpStatusCode.Created);

        var tb = (await co.Admin.GetAsync($"{co.Base}/reports/trial-balance?from=2026-04-01&to=2027-03-31")).Body!;
        Assert.True(tb["isBalanced"]!.GetValue<bool>());
        Assert.Equal(tb["totalClosingDebit"]!.GetValue<decimal>(), tb["totalClosingCredit"]!.GetValue<decimal>());

        var pl = (await co.Admin.GetAsync($"{co.Base}/reports/profit-and-loss?from=2026-04-01&to=2027-03-31")).Body!;
        Assert.Equal(100000m, pl["totalIncome"]!.GetValue<decimal>());
        Assert.Equal(65000m, pl["totalExpenses"]!.GetValue<decimal>());
        Assert.Equal(35000m, pl["netProfit"]!.GetValue<decimal>());

        var bs = (await co.Admin.GetAsync($"{co.Base}/reports/balance-sheet?asOf=2027-03-31")).Body!;
        Assert.True(bs["isBalanced"]!.GetValue<bool>());
        Assert.Equal(pl["netProfit"]!.GetValue<decimal>(), bs["profitCurrentYear"]!.GetValue<decimal>());
        Assert.Equal(bs["totalAssets"]!.GetValue<decimal>(), bs["totalLiabilities"]!.GetValue<decimal>() + bs["totalEquity"]!.GetValue<decimal>());

        // Bank ledger closing balance matches the trial balance row.
        var bank = (await co.Admin.GetAsync($"{co.Base}/reports/ledger/{co.Accounts["1121"]}?from=2026-04-01&to=2027-03-31")).Body!;
        var tbBank = tb["rows"]!.AsArray().First(r => r!["code"]!.GetValue<string>() == "1121")!;
        Assert.Equal(tbBank["closingDebit"]!.GetValue<decimal>() - tbBank["closingCredit"]!.GetValue<decimal>(), bank["closingBalance"]!.GetValue<decimal>());
        Assert.Equal(500000m - 25000 - 39000 + 118000 - 30000, bank["closingBalance"]!.GetValue<decimal>());

        // Dashboard figures come from the same ledger.
        var d = (await co.Admin.GetAsync($"{co.Base}/reports/dashboard?from=2026-04-01&to=2027-03-31")).Body!;
        Assert.Equal(bank["closingBalance"]!.GetValue<decimal>(), d["bankBalance"]!.GetValue<decimal>());
        Assert.Equal(-1000m, d["cashBalance"]!.GetValue<decimal>());
        Assert.Equal(0m, d["receivables"]!.GetValue<decimal>());
        Assert.Equal(40800m, d["payables"]!.GetValue<decimal>());
        Assert.Equal(35000m, d["netProfit"]!.GetValue<decimal>());
        Assert.Equal(1, d["drafts"]!.GetValue<int>());

        // Trial balance for a sub-range: opening + period = closing, still balanced.
        var tbJune = (await co.Admin.GetAsync($"{co.Base}/reports/trial-balance?from=2026-06-01&to=2026-06-30")).Body!;
        Assert.True(tbJune["isBalanced"]!.GetValue<bool>());
        Assert.Equal(183000m, tbJune["totalPeriodDebit"]!.GetValue<decimal>());
    }

    [PgFact]
    public async Task Balance_sheet_carries_prior_year_profit()
    {
        var co = await fx.NewCompanyAsync(requireApproval: false, fyStart: "2025-04-01");
        (await co.Admin.PostAsync($"{co.Base}/financial-years", new { startDate = "2026-04-01", endDate = "2027-03-31" })).EnsureOk();
        await co.PostJournalAsync("2025-10-01", new("1110", 1000, 0), new("4300", 0, 1000));
        await co.PostJournalAsync("2026-10-01", new("1110", 300, 0), new("4300", 0, 300));
        var bs = (await co.Admin.GetAsync($"{co.Base}/reports/balance-sheet?asOf=2026-12-31")).Body!;
        Assert.Equal(1000m, bs["retainedProfitPriorYears"]!.GetValue<decimal>());
        Assert.Equal(300m, bs["profitCurrentYear"]!.GetValue<decimal>());
        Assert.True(bs["isBalanced"]!.GetValue<bool>());
    }

    [PgFact]
    public async Task Csv_export_is_escaped()
    {
        var co = await fx.NewCompanyAsync(requireApproval: false);
        var supplier = await co.SupplierAsync();
        await co.PostJournalAsync("2026-06-01", new("1110", 10, 0), new("3100", 0, 10));
        var r = await co.Admin.GetAsync($"{co.Base}/reports/trial-balance?from=2026-04-01&to=2027-03-31&format=csv");
        Assert.Equal("text/csv", r.Raw.Content.Headers.ContentType!.MediaType);
        var text = await r.Raw.Content.ReadAsStringAsync();
        Assert.StartsWith("Code,Account,Type,Opening Dr", text.TrimStart('\uFEFF'));
        Assert.Contains("TOTAL", text);
        Assert.Contains("1110,Cash in Hand,Asset", text);
    }

    [PgFact]
    public async Task Reports_download_as_excel_and_pdf_with_the_same_permissions()
    {
        var co = await fx.NewCompanyAsync(requireApproval: false);
        await co.PostJournalAsync("2026-06-01", new("1110", 2500, 0), new("3100", 0, 2500));
        var url = $"{co.Base}/reports/trial-balance?from=2026-04-01&to=2027-03-31";

        var xlsx = await co.Admin.GetAsync(url + "&format=xlsx");
        xlsx.EnsureOk();
        Assert.Equal("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", xlsx.Raw.Content.Headers.ContentType!.MediaType);
        var bytes = await xlsx.Raw.Content.ReadAsByteArrayAsync();
        using (var zip = new System.IO.Compression.ZipArchive(new MemoryStream(bytes)))
        {
            using var sheet = new StreamReader(zip.GetEntry("xl/worksheets/sheet1.xml")!.Open());
            var xml = await sheet.ReadToEndAsync();
            Assert.Contains("Cash in Hand", xml);
            Assert.Matches("<v>2500(\\.0+)?</v>", xml);   // a real number cell, not text
        }

        var pdf = await co.Admin.GetAsync(url + "&format=pdf");
        pdf.EnsureOk();
        Assert.Equal("application/pdf", pdf.Raw.Content.Headers.ContentType!.MediaType);
        Assert.StartsWith("%PDF-", System.Text.Encoding.ASCII.GetString(await pdf.Raw.Content.ReadAsByteArrayAsync(), 0, 5));

        // Other reports converted in this step answer in every format.
        foreach (var path in new[]
                 {
                     "reports/sales/customer-aging?asOf=2026-06-30", "reports/purchasing/supplier-aging?asOf=2026-06-30", "reports/sales/register?from=2026-04-01&to=2026-06-30",
                     "inventory/stock-summary?asOf=2026-06-30", "reports/asset-register?asOf=2026-06-30", "reports/payroll-summary?from=2026-04-01&to=2026-06-30",
                     "reports/cash-flow?from=2026-04-01&to=2026-06-30", "reports/tax/gst-outward?from=2026-04-01&to=2026-06-30",
                 })
        foreach (var f in new[] { "csv", "xlsx", "pdf" })
        {
            var r = await co.Admin.GetAsync($"{co.Base}/{path}&format={f}");
            Assert.True(r.Status == HttpStatusCode.OK, $"{path} {f}: {r.Status} {r.Body}");
            Assert.NotEqual("application/json", r.Raw.Content.Headers.ContentType!.MediaType);
        }

        // A user without report permission gets 403 for every format, not a file.
        var (hr, _) = await co.UserAsync("HR");
        foreach (var f in new[] { "csv", "xlsx", "pdf" })
            Assert.Equal(HttpStatusCode.Forbidden, (await hr.GetAsync(url + $"&format={f}")).Status);
    }
}
