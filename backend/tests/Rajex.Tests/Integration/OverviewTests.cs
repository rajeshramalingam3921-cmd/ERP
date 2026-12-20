using System.Net;
using System.Text.Json.Nodes;

namespace Rajex.Tests.Integration;

/// <summary>Module overview dashboards: every figure agrees with its source report, nothing is shown for empty books, permissions and switches hold.</summary>
[Collection("api")]
public class OverviewTests(ApiFixture fx)
{
    private static decimal D(JsonNode n, string p) => n[p]!.GetValue<decimal>();
    private static Guid Id(JsonNode n) => n["id"]!.GetValue<Guid>();
    private static JsonNode OkBody(ApiResult r) { r.EnsureOk(); return r.Body!; }
    private static JsonNode Kpi(JsonNode o, string key) => o["kpis"]!.AsArray().Single(k => k!["key"]!.GetValue<string>() == key)!;

    private static object Direct(CompanyCtx co, decimal qty, decimal rate) =>
        new { accountId = co.Accounts["4200"], description = "Consulting", hsnCode = "998311", quantity = qty, uom = "nos", rate, discountPercent = 0m, gstRate = 18m };

    [PgFact]
    public async Task Finance_and_sales_overviews_agree_with_their_source_reports()
    {
        var co = await fx.NewCompanyAsync(requireApproval: false);
        var customer = await co.CustomerAsync();
        await co.PostJournalAsync("2026-05-02", new("1121", 300000, 0), new("3100", 0, 300000));
        await co.PostJournalAsync("2026-06-10", new("5400", 12000, 0), new("1121", 0, 12000));
        var inv = await co.Admin.PostAsync($"{co.Base}/sales-invoices", new { branchId = co.HeadOffice, customerId = customer, invoiceDate = "2026-06-05", lines = new[] { Direct(co, 2, 25000) } });
        inv.EnsureStatus(HttpStatusCode.Created);
        var posted = OkBody(await co.Admin.PostAsync($"{co.Base}/sales-invoices/{Id(inv.Body!)}/post"));
        // A journal dated in June still waiting for approval keeps the period-close step open.
        var pending = await co.CreateAsync(co.Admin, "2026-06-20", [new("5800", 100, 0), new("1121", 0, 100)]);
        pending.EnsureStatus(HttpStatusCode.Created);

        var f = OkBody(await co.Admin.GetAsync($"{co.Base}/overview/finance?month=2026-06"));
        Assert.Equal(6, f["period"]!["months"]!.AsArray().Count);
        var bs = OkBody(await co.Admin.GetAsync($"{co.Base}/reports/balance-sheet?asOf=2026-06-30"));
        var bsMay = OkBody(await co.Admin.GetAsync($"{co.Base}/reports/balance-sheet?asOf=2026-05-31"));
        Assert.Equal(D(bs, "totalAssets"), D(Kpi(f, "assets"), "value"));
        Assert.Equal(D(bsMay, "totalAssets"), D(Kpi(f, "assets"), "previous"));
        Assert.Equal(D(bs, "totalLiabilities"), D(Kpi(f, "liabilities"), "value"));
        var pl = OkBody(await co.Admin.GetAsync($"{co.Base}/reports/profit-and-loss?from=2026-06-01&to=2026-06-30"));
        Assert.Equal(D(pl, "netProfit"), D(Kpi(f, "net-profit"), "value"));
        Assert.Equal(50000m - 12000m, D(Kpi(f, "net-profit"), "value"));
        Assert.Equal(6, Kpi(f, "assets")["trend"]!.AsArray().Count);
        Assert.True(f["trialBalanceBalanced"]!.GetValue<bool>());
        Assert.Equal(D(f, "trialBalanceDebit"), D(f, "trialBalanceCredit"));
        // Receivables aging as at the month end: the invoice is not yet due on 30 June.
        Assert.Equal(D(posted, "totalAmount"), D(f["receivables"]!, "total"));
        Assert.Equal(50000m, D(f["month"]!, "revenue"));
        var journals = f["periodClose"]!.AsArray().Single(s => s!["key"]!.GetValue<string>() == "journals")!;
        Assert.Equal("pending", journals["state"]!.GetValue<string>());
        Assert.Equal("na", f["periodClose"]!.AsArray().Single(s => s!["key"]!.GetValue<string>() == "bank")!["state"]!.GetValue<string>());

        var s = OkBody(await co.Admin.GetAsync($"{co.Base}/overview/sales?month=2026-06"));
        Assert.Equal(50000m, D(Kpi(s, "invoices"), "value"));
        Assert.Equal(0m, D(Kpi(s, "invoices"), "previous"));
        var st = s["invoices"]!;
        Assert.Equal(1, st["invoices"]!.GetValue<int>());
        Assert.Equal(D(posted, "totalAmount"), D(st, "invoiced"));
        Assert.Equal(D(posted, "totalAmount"), D(st, "open"));
        Assert.Equal(1, st["unpaid"]!.GetValue<int>());
        var top = s["topCustomers"]!.AsArray().Single()!;
        Assert.Equal(50000m, D(top, "sales"));
        Assert.Equal(100m, D(top, "sharePercent"));

        Assert.Equal("overview.month", (await co.Admin.GetAsync($"{co.Base}/overview/finance?month=June")).Code);
        Assert.Equal("overview.month", (await co.Admin.GetAsync($"{co.Base}/overview/sales?month=1990-01")).Code);
    }

    [PgFact]
    public async Task Empty_books_show_zeros_and_permissions_and_switches_are_enforced()
    {
        var co = await fx.NewCompanyAsync(requireApproval: false);
        var p = OkBody(await co.Admin.GetAsync($"{co.Base}/overview/procurement"));
        Assert.All(p["kpis"]!.AsArray(), k => Assert.Equal(0m, D(k!, "value")));
        Assert.Empty(p["openOrders"]!.AsArray());
        Assert.Empty(p["spendByCategory"]!.AsArray());

        var i = OkBody(await co.Admin.GetAsync($"{co.Base}/overview/inventory"));
        Assert.Equal(0m, D(Kpi(i, "stock-value"), "value"));
        Assert.Empty(i["movements"]!.AsArray());
        Assert.Contains("per bin", i["binNote"]!.GetValue<string>());

        var m = OkBody(await co.Admin.GetAsync($"{co.Base}/manufacturing/overview"));
        Assert.Equal(0m, D(Kpi(m, "planned"), "value"));
        Assert.Null(Kpi(m, "adherence")["value"]!?.GetValue<decimal?>());

        // A sales user cannot open the finance or procurement overviews; an EHS officer cannot open sales.
        var sales = (await co.UserAsync("Sales")).Api;
        Assert.Equal(HttpStatusCode.Forbidden, (await sales.GetAsync($"{co.Base}/overview/finance")).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await sales.GetAsync($"{co.Base}/overview/procurement")).Status);
        OkBody(await sales.GetAsync($"{co.Base}/overview/sales"));
        var ehs = (await co.UserAsync("EHS officer")).Api;
        Assert.Equal(HttpStatusCode.Forbidden, (await ehs.GetAsync($"{co.Base}/overview/sales")).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await ehs.GetAsync($"{co.Base}/overview/inventory")).Status);

        // With production switched off its overview is refused; with CRM off enquiries are not shown rather than shown as zero.
        OkBody(await co.Admin.PutAsync($"{co.Base}/modules", new { disabled = new[] { "PP", "CRM" } }));
        Assert.Equal("module.disabled", (await co.Admin.GetAsync($"{co.Base}/manufacturing/overview")).Code);
        var s = OkBody(await co.Admin.GetAsync($"{co.Base}/overview/sales"));
        Assert.False(s["crmOn"]!.GetValue<bool>());
        Assert.Null(Kpi(s, "enquiries")["value"]!?.GetValue<decimal?>());
    }
}
