using System.Net;
using System.Text.Json.Nodes;

namespace Rajex.Tests.Integration;

/// <summary>Enterprise upgrade, Phase 3: procurement and finance extensions.</summary>
[Collection("api")]
public class EnterpriseP3Tests(ApiFixture fx)
{
    private static Guid Id(JsonNode n) => n["id"]!.GetValue<Guid>();

    private static async Task<JsonNode> ApprovedPoAsync(CompanyCtx co, Api buyer, Guid supplier, string orderDate, string? expectedDate, decimal qty, decimal rate)
    {
        var r = await buyer.PostAsync($"{co.Base}/purchase-orders", new
        {
            branchId = co.HeadOffice, supplierId = supplier, orderDate, expectedDate,
            lines = new[] { new { description = "Bearing", accountId = co.Accounts["5200"], quantity = qty, uom = "nos", rate, gstRate = 18m } },
        });
        r.EnsureStatus(HttpStatusCode.Created);
        var id = Id(r.Body!);
        var sub = await buyer.PostAsync($"{co.Base}/purchase-orders/{id}/submit");
        sub.EnsureOk();
        if (sub.Body!["status"]!.GetValue<string>() == "PendingApproval") (await co.Admin.PostAsync($"{co.Base}/purchase-orders/{id}/approve")).EnsureOk();
        return (await co.Admin.GetAsync($"{co.Base}/purchase-orders/{id}")).Body!;
    }

    private static async Task PostedGrnAsync(CompanyCtx co, JsonNode po, string date, decimal qty)
    {
        var r = await co.Admin.PostAsync($"{co.Base}/goods-receipts", new
        {
            purchaseOrderId = Id(po), receiptDate = date,
            lines = new[] { new { purchaseOrderLineId = Id(po["lines"]![0]!), quantity = qty } },
        });
        r.EnsureStatus(HttpStatusCode.Created);
        (await co.Admin.PostAsync($"{co.Base}/goods-receipts/{Id(r.Body!)}/post")).EnsureOk();
    }

    [PgFact]
    public async Task Supplier_scorecard_rates_delivery_and_lead_time_from_posted_documents()
    {
        var co = await fx.NewCompanyAsync(requireApproval: false);
        var punctual = await co.SupplierAsync(code: "PUNCT");
        var late = await co.SupplierAsync(code: "LATE");
        var idle = await co.SupplierAsync(code: "IDLE");
        var buyer = (await co.UserAsync("Purchaser")).Api;

        // Punctual: ordered 1 May, due 10 May, received 9 May.
        await PostedGrnAsync(co, await ApprovedPoAsync(co, buyer, punctual, "2026-05-01", "2026-05-10", 10, 100), "2026-05-09", 10);
        // Late: one receipt on time (8 May), one five days late (15 May).
        await PostedGrnAsync(co, await ApprovedPoAsync(co, buyer, late, "2026-05-01", "2026-05-10", 5, 200), "2026-05-08", 5);
        await PostedGrnAsync(co, await ApprovedPoAsync(co, buyer, late, "2026-05-03", "2026-05-10", 4, 50), "2026-05-15", 4);
        // Idle: ordered but nothing received yet, so not rated.
        await ApprovedPoAsync(co, buyer, idle, "2026-05-05", "2026-05-20", 1, 1000);

        var r = await co.Admin.GetAsync($"{co.Base}/reports/purchasing/supplier-scorecard?from=2026-05-01&to=2026-05-31");
        r.EnsureOk();
        var rows = r.Body!["rows"]!.AsArray().ToDictionary(x => x!["code"]!.GetValue<string>(), x => x!);
        Assert.Contains("50% on-time delivery", r.Body!["method"]!.GetValue<string>());

        var p = rows["PUNCT"];
        Assert.Equal(1, p["receipts"]!.GetValue<int>());
        Assert.Equal(100m, p["onTimePercent"]!.GetValue<decimal>());
        Assert.Equal(8m, p["averageLeadDays"]!.GetValue<decimal>());
        Assert.Equal(100m, p["score"]!.GetValue<decimal>());
        Assert.Equal("A", p["grade"]!.GetValue<string>());

        var l = rows["LATE"];
        Assert.Equal(2, l["orders"]!.GetValue<int>());
        Assert.Equal(1200m, l["orderedValue"]!.GetValue<decimal>());
        Assert.Equal(1, l["onTimeReceipts"]!.GetValue<int>());
        Assert.Equal(50m, l["onTimePercent"]!.GetValue<decimal>());
        Assert.Equal(9.5m, l["averageLeadDays"]!.GetValue<decimal>()); // (7 + 12) / 2
        Assert.Equal(1200m, l["receivedValue"]!.GetValue<decimal>());
        Assert.Equal(75m, l["score"]!.GetValue<decimal>());           // 0.5×50 + 0.3×100 + 0.2×100
        Assert.Equal("B", l["grade"]!.GetValue<string>());

        var i = rows["IDLE"];
        Assert.Equal(1, i["orders"]!.GetValue<int>());
        Assert.Null(i["score"]);
        Assert.Equal("Not rated", i["grade"]!.GetValue<string>());

        // Highest score first; a period with no activity is empty; a reversed range is refused.
        Assert.Equal("PUNCT", r.Body!["rows"]![0]!["code"]!.GetValue<string>());
        var empty = await co.Admin.GetAsync($"{co.Base}/reports/purchasing/supplier-scorecard?from=2026-07-01&to=2026-07-31");
        Assert.Empty(empty.Body!["rows"]!.AsArray());
        Assert.Equal((HttpStatusCode)422, (await co.Admin.GetAsync($"{co.Base}/reports/purchasing/supplier-scorecard?from=2026-05-31&to=2026-05-01")).Status);

        // Spreadsheet export and the purchase.view permission.
        var csv = await co.Admin.Http.GetAsync($"{co.Base}/reports/purchasing/supplier-scorecard?from=2026-05-01&to=2026-05-31&format=csv");
        Assert.Equal(HttpStatusCode.OK, csv.StatusCode);
        Assert.Contains("PUNCT", await csv.Content.ReadAsStringAsync());
        var hr = (await co.UserAsync("HR")).Api;
        Assert.Equal(HttpStatusCode.Forbidden, (await hr.GetAsync($"{co.Base}/reports/purchasing/supplier-scorecard?from=2026-05-01&to=2026-05-31")).Status);
    }
}
