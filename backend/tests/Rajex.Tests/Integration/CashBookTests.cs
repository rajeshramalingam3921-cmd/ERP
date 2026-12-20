using System.Net;
using System.Text;
using System.Text.Json.Nodes;

namespace Rajex.Tests.Integration;

[Collection("api")]
public class CashBookTests(ApiFixture fx)
{
    private static decimal D(JsonNode n, string p) => n[p]!.GetValue<decimal>();

    [PgFact]
    public async Task Cash_book_groups_by_day_with_running_balance_and_flags_negative_cash()
    {
        var co = await fx.NewCompanyAsync(requireApproval: false);
        var cash = co.Accounts["1110"];
        var bank = co.Accounts["1121"];

        // Before the period: opening cash 10,000.
        await co.PostJournalAsync("2026-04-01", new("1110", 10000, 0), new("3100", 0, 10000));
        // Period: day 1 receipt + payment; day 2 contra to bank that drives cash negative; day 3 withdrawal from bank.
        await co.PostJournalAsync("2026-04-02", new("1110", 2500, 0), new("3100", 0, 2500));
        await co.PostJournalAsync("2026-04-02", new("5200", 1500, 0), new("1110", 0, 1500));
        await co.PostJournalAsync("2026-04-03", new("1121", 12000, 0), new("1110", 0, 12000));
        await co.PostJournalAsync("2026-04-04", new("1110", 3000, 0), new("1121", 0, 3000));
        // After the period: must not appear.
        await co.PostJournalAsync("2026-04-10", new("1110", 999, 0), new("3100", 0, 999));

        var r = await co.Admin.GetAsync($"{co.Base}/reports/cash-book/{cash}?from=2026-04-02&to=2026-04-06");
        r.EnsureOk();
        var b = r.Body!;
        Assert.Equal("1110", b["code"]!.GetValue<string>());
        Assert.Equal(10000m, D(b, "openingBalance"));
        var days = b["days"]!.AsArray();
        Assert.Equal(3, days.Count);

        var d1 = days[0]!;
        Assert.Equal("2026-04-02", d1["date"]!.GetValue<string>());
        Assert.Equal(10000m, D(d1, "opening"));
        Assert.Equal(2500m, D(d1, "receipts"));
        Assert.Equal(1500m, D(d1, "payments"));
        Assert.Equal(11000m, D(d1, "closing"));
        var e1 = d1["entries"]!.AsArray();
        Assert.Equal(2, e1.Count);
        Assert.Equal(12500m, D(e1[0]!, "balance"));
        Assert.Equal(11000m, D(e1[1]!, "balance"));

        var d2 = days[1]!;
        Assert.Equal(-1000m, D(d2, "closing"));
        Assert.Equal("Primary Bank Account", d2["entries"]![0]!["particulars"]!.GetValue<string>());

        var d3 = days[2]!;
        Assert.Equal(-1000m, D(d3, "opening"));
        Assert.Equal(2000m, D(d3, "closing"));

        Assert.Equal(5500m, D(b, "totalReceipts"));
        Assert.Equal(13500m, D(b, "totalPayments"));
        Assert.Equal(2000m, D(b, "closingBalance"));
        var neg = b["negativeDays"]!.AsArray();
        Assert.Single(neg);
        Assert.Equal("2026-04-03", neg[0]!.GetValue<string>());

        // Bank book: opening 0, +12,000, -3,000; never flags negative days (overdrafts are legitimate).
        var bb = (await co.Admin.GetAsync($"{co.Base}/reports/cash-book/{bank}?from=2026-04-02&to=2026-04-06")).Body!;
        Assert.Equal(0m, D(bb, "openingBalance"));
        Assert.Equal(9000m, D(bb, "closingBalance"));
        Assert.Empty(bb["negativeDays"]!.AsArray());

        // Closing of one period equals opening of the next.
        var next = (await co.Admin.GetAsync($"{co.Base}/reports/cash-book/{cash}?from=2026-04-07&to=2026-04-30")).Body!;
        Assert.Equal(2000m, D(next, "openingBalance"));
        Assert.Equal(2999m, D(next, "closingBalance"));

        // Export.
        var csv = await co.Admin.Http.GetAsync($"{co.Base}/reports/cash-book/{cash}?from=2026-04-02&to=2026-04-06&format=csv");
        Assert.Equal(HttpStatusCode.OK, csv.StatusCode);
        Assert.Equal("text/csv", csv.Content.Headers.ContentType!.MediaType);
        var text = Encoding.UTF8.GetString(await csv.Content.ReadAsByteArrayAsync());
        Assert.Contains("Opening balance", text);
        Assert.Contains("Day total", text);
        Assert.Contains("Closing balance", text);
    }

    [PgFact]
    public async Task Cash_book_rejects_bad_requests_and_needs_report_permission()
    {
        var co = await fx.NewCompanyAsync(requireApproval: false);
        var cash = co.Accounts["1110"];

        var notCash = await co.Admin.GetAsync($"{co.Base}/reports/cash-book/{co.Accounts["5200"]}?from=2026-04-01&to=2026-04-30");
        Assert.Equal((HttpStatusCode)422, notCash.Status);
        Assert.Equal("cash_book.account", notCash.Body!["code"]!.GetValue<string>());

        var tooLong = await co.Admin.GetAsync($"{co.Base}/reports/cash-book/{cash}?from=2025-01-01&to=2026-04-30");
        Assert.Equal((HttpStatusCode)422, tooLong.Status);
        Assert.Equal("report.range", tooLong.Body!["code"]!.GetValue<string>());

        var reversed = await co.Admin.GetAsync($"{co.Base}/reports/cash-book/{cash}?from=2026-04-30&to=2026-04-01");
        Assert.Equal((HttpStatusCode)422, reversed.Status);

        var missing = await co.Admin.GetAsync($"{co.Base}/reports/cash-book/{Guid.NewGuid()}?from=2026-04-01&to=2026-04-30");
        Assert.Equal(HttpStatusCode.NotFound, missing.Status);

        var (store, _) = await co.UserAsync("Storekeeper");
        Assert.Equal(HttpStatusCode.Forbidden, (await store.GetAsync($"{co.Base}/reports/cash-book/{cash}?from=2026-04-01&to=2026-04-30")).Status);
        var (viewer, _) = await co.UserAsync("Viewer");
        (await viewer.GetAsync($"{co.Base}/reports/cash-book/{cash}?from=2026-04-01&to=2026-04-30")).EnsureOk();
    }
}
