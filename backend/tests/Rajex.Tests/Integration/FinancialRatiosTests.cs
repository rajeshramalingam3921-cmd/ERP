using System.Net;
using System.Text.Json.Nodes;

namespace Rajex.Tests.Integration;

/// <summary>P2.8: financial ratios from the balance sheet and profit and loss.</summary>
[Collection("api")]
public class FinancialRatiosTests(ApiFixture fx)
{
    private static JsonNode OkBody(ApiResult r) { r.EnsureOk(); return r.Body!; }
    private static JsonNode Ratio(JsonNode report, string key) => report["ratios"]!.AsArray().Single(r => r!["key"]!.GetValue<string>() == key)!;
    private static decimal? V(JsonNode report, string key) => Ratio(report, key)["value"]?.GetValue<decimal>();

    [PgFact]
    public async Task Ratios_follow_the_ledger_and_cash_flow_categories()
    {
        var co = await fx.NewCompanyAsync(requireApproval: false);
        var url = $"{co.Base}/reports/financial-ratios?from=2026-04-01&to=2027-03-31";

        // Empty ledger: every ratio with a zero denominator is "not available", never 0.
        var empty = OkBody(await co.Admin.GetAsync(url));
        Assert.All(empty["ratios"]!.AsArray(), r => Assert.Null(r!["value"]));

        var company = OkBody(await co.Admin.GetAsync(co.Base));
        OkBody(await co.Admin.PutAsync(co.Base, new { name = company["name"]!.GetValue<string>(), stateCode = "33", requireJournalApproval = false, requireStockAdjustmentApproval = false }));
        var wh = OkBody(await co.Admin.GetAsync($"{co.Base}/warehouses")).AsArray().Single(w => w!["code"]!.GetValue<string>() == "MAIN")!["id"]!.GetValue<Guid>();
        var nos = OkBody(await co.Admin.GetAsync($"{co.Base}/units")).AsArray().Single(u => u!["code"]!.GetValue<string>() == "NOS")!["id"]!.GetValue<Guid>();
        var item = await co.Admin.PostAsync($"{co.Base}/items", new { code = "RM", name = "Steel", unitId = nos, type = "Stock", hsnCode = "7208", gstRate = 18m });
        item.EnsureStatus(HttpStatusCode.Created);
        // Opening stock 30,000 (against opening-balance equity).
        var adj = await co.Admin.PostAsync($"{co.Base}/stock-adjustments", new
        {
            warehouseId = wh, kind = "Opening", adjustmentDate = "2026-04-01", reason = "Opening",
            lines = new[] { new { itemId = item.Body!["id"]!.GetValue<Guid>(), quantity = 100m, unitCost = 300m } },
        });
        adj.EnsureStatus(HttpStatusCode.Created);
        OkBody(await co.Admin.PostAsync($"{co.Base}/stock-adjustments/{adj.Body!["id"]!.GetValue<Guid>()}/submit"));

        var customer = await co.CustomerAsync();
        // Capital 50,000 + long-term loan (Financing) 30,000 + other current liability 20,000 = cash 60,000 + plant 40,000.
        await co.PostJournalAsync("2026-04-01", new("1110", 60000, 0), new("1210", 40000, 0),
            new("3100", 0, 50000), new("2210", 0, 30000), new("2150", 0, 20000));
        await co.PostJournalAsync("2026-05-01", new("1130", 20000, 0, Customer: customer), new("4100", 0, 20000));   // credit sale
        await co.PostJournalAsync("2026-05-01", new("5100", 12000, 0), new("1110", 0, 12000));                       // cost of goods sold
        await co.PostJournalAsync("2026-05-02", new("5800", 3000, 0), new("1110", 0, 3000));                         // expense paid

        var r = OkBody(await co.Admin.GetAsync(url));
        // Current assets: cash 45,000 + receivables 20,000 + inventory 30,000 = 95,000; current liabilities 20,000.
        Assert.Equal(95000m, r["basis"]!["currentAssets"]!.GetValue<decimal>());
        Assert.Equal(4.75m, V(r, "current"));
        Assert.Equal(3.25m, V(r, "quick"));       // (95,000 − 30,000) / 20,000
        Assert.Equal(2.25m, V(r, "cash"));        // 45,000 / 20,000
        // Equity: 50,000 + opening stock 30,000 + profit 5,000 = 85,000; debt is the Financing loan only.
        Assert.Equal(30000m, r["basis"]!["debt"]!.GetValue<decimal>());
        Assert.Equal(85000m, r["basis"]!["equity"]!.GetValue<decimal>());
        Assert.Equal(0.35m, V(r, "debt_equity"));
        Assert.Equal(40m, V(r, "gross_margin"));   // (20,000 − 12,000) / 20,000
        Assert.Equal(25m, V(r, "net_margin"));     // 5,000 / 20,000
        Assert.Equal(5.88m, V(r, "roe"));
        Assert.Equal(365m, V(r, "debtor_days"));   // 20,000 / 20,000 × 365
        Assert.Null(V(r, "creditor_days"));        // no supplier bills
        Assert.Equal(913m, V(r, "inventory_days")); // 30,000 / 12,000 × 365 = 912.5

        Assert.Equal("report.range", (await co.Admin.GetAsync($"{co.Base}/reports/financial-ratios?from=2026-04-01&to=2027-06-01")).Code);
        Assert.Equal(HttpStatusCode.Forbidden, (await (await co.UserAsync("Sales")).Api.GetAsync(url)).Status);
        OkBody(await (await co.UserAsync("Viewer")).Api.GetAsync(url));
        Assert.Equal(HttpStatusCode.OK, (await co.Admin.GetAsync(url + "&format=csv")).Status);
    }
}
