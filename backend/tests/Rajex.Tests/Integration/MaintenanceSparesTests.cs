using System.Net;
using System.Text.Json.Nodes;

namespace Rajex.Tests.Integration;

/// <summary>Gap G5: spares are issued from stock to a maintenance work order (and returned), and their cost shows on the order.</summary>
[Collection("api")]
public class MaintenanceSparesTests(ApiFixture fx)
{
    private static Guid Id(JsonNode n) => n["id"]!.GetValue<Guid>();
    private static decimal D(JsonNode n, string p) => n[p]!.GetValue<decimal>();
    private static string S(JsonNode n, string p) => n[p]!.GetValue<string>();
    private static JsonNode Ok(ApiResult r) { r.EnsureOk(); return r.Body!; }
    private static JsonNode Created(ApiResult r) { r.EnsureStatus(HttpStatusCode.Created); return r.Body!; }

    private static async Task<JsonNode> PostAdjustmentAsync(CompanyCtx co, Guid id)
    {
        var sub = await co.Admin.PostAsync($"{co.Base}/stock-adjustments/{id}/submit");
        if (sub.Body?["status"]?.GetValue<string>() == "PendingApproval")
            sub = await (await co.UserAsync("Approver")).Api.PostAsync($"{co.Base}/stock-adjustments/{id}/approve");
        var body = Ok(sub);
        Assert.Equal("Posted", S(body, "status"));
        return body;
    }

    [PgFact]
    public async Task Spares_issued_to_a_work_order_cost_it_and_block_its_cancellation()
    {
        var co = await fx.NewCompanyAsync(requireApproval: false);
        var mnt = (await co.UserAsync("Maintenance")).Api;
        var p = $"{co.Base}/maintenance";
        var nos = Id(Ok(await co.Admin.GetAsync($"{co.Base}/units")).AsArray().Single(u => S(u!, "code") == "NOS")!);
        var spare = Id(Created(await co.Admin.PostAsync($"{co.Base}/items", new { code = "BRG6204", name = "Bearing 6204", unitId = nos, type = "Stock", hsnCode = "8482", gstRate = 18m })));
        var wh = Id(Ok(await co.Admin.GetAsync($"{co.Base}/warehouses")).AsArray().Single(w => S(w!, "code") == "MAIN")!);
        var opening = Created(await co.Admin.PostAsync($"{co.Base}/stock-adjustments", new { warehouseId = wh, kind = "Opening", adjustmentDate = "2026-06-01",
            reason = "Opening", lines = new[] { new { itemId = spare, quantity = 10m, unitCost = 50m } } }));
        await PostAdjustmentAsync(co, Id(opening));

        var press = Id(Ok(await mnt.PostAsync($"{p}/equipment", new { code = "PRESS", name = "Power press", branchId = co.HeadOffice, criticality = "High" })));
        var wo = Created(await mnt.PostAsync($"{p}/work-orders", new { equipmentId = press, type = "Corrective", priority = "High", description = "Bearing noise", plannedDate = "2026-06-10" }));
        var woId = Id(wo);
        Assert.Equal(0m, D(wo, "sparesCost"));

        object Adj(string kind, decimal qty, Guid? workOrder, decimal? unitCost = null) => new
        {
            warehouseId = wh, kind, adjustmentDate = "2026-06-10", reason = "Spares for press", offsetAccountId = kind == "Count" ? (Guid?)null : co.Accounts["5200"],
            maintenanceWorkOrderId = workOrder, lines = new[] { new { itemId = spare, quantity = qty, unitCost } },
        };
        Assert.Equal("stock_adjustment.work_order", (await co.Admin.PostAsync($"{co.Base}/stock-adjustments", Adj("Count", 9m, woId))).Code);
        Assert.Equal(HttpStatusCode.NotFound, (await co.Admin.PostAsync($"{co.Base}/stock-adjustments", Adj("Issue", 1m, Guid.NewGuid()))).Status);

        var issue = Created(await co.Admin.PostAsync($"{co.Base}/stock-adjustments", Adj("Issue", 3m, woId)));
        Assert.Equal(S(wo, "number"), S(issue, "maintenanceWorkOrderNumber"));
        var posted = await PostAdjustmentAsync(co, Id(issue));
        Assert.Equal(-150m, D(posted, "totalValue"));
        var after = Ok(await mnt.GetAsync($"{p}/work-orders/{woId}"));
        Assert.Equal(150m, D(after, "sparesCost"));
        Assert.Equal(1, after["spareDocuments"]!.GetValue<int>());

        // One bearing comes back unused.
        await PostAdjustmentAsync(co, Id(Created(await co.Admin.PostAsync($"{co.Base}/stock-adjustments", Adj("Receipt", 1m, woId, 50m)))));
        Assert.Equal(100m, D(Ok(await mnt.GetAsync($"{p}/work-orders/{woId}")), "sparesCost"));
        Assert.Equal(8m, D(Ok(await co.Admin.GetAsync($"{co.Base}/items/{spare}")), "onHand"));

        // The order cannot be cancelled while spares are booked to it; completing it keeps both costs apart, and the report adds them.
        Assert.Equal("work_order.spares", (await mnt.PostAsync($"{p}/work-orders/{woId}/cancel", new { reason = "not needed" })).Code);
        Ok(await mnt.PostAsync($"{p}/work-orders/{woId}/start"));
        var done = Ok(await mnt.PostAsync($"{p}/work-orders/{woId}/complete", new { completedDate = "2026-06-11", downtimeMinutes = 30m, labourHours = 2m, partsCost = 25m,
            workDone = "Replaced bearing" }));
        Assert.Equal(25m, D(done, "partsCost"));
        Assert.Equal(100m, D(done, "sparesCost"));
        var report = Ok(await mnt.GetAsync($"{p}/report?from=2026-06-01&to=2026-06-30"));
        Assert.Equal(125m, D(report["equipment"]!.AsArray().Single(e => S(e!, "code") == "PRESS")!, "partsCost"));

        // A cancelled order takes no spares.
        var other = Id(Created(await mnt.PostAsync($"{p}/work-orders", new { equipmentId = press, type = "Corrective", priority = "Low", description = "Check guard", plannedDate = "2026-06-12" })));
        Ok(await mnt.PostAsync($"{p}/work-orders/{other}/cancel", new { reason = "Duplicate" }));
        Assert.Equal("stock_adjustment.work_order", (await co.Admin.PostAsync($"{co.Base}/stock-adjustments", Adj("Issue", 1m, other))).Code);
    }
}
