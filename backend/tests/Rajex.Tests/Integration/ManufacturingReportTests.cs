using System.Net;
using System.Text.Json.Nodes;

namespace Rajex.Tests.Integration;

/// <summary>P2.17: batch genealogy, production yield / WIP and inspection rejection-rate reports.</summary>
[Collection("api")]
public class ManufacturingReportTests(ApiFixture fx)
{
    private static Guid Id(JsonNode n) => n["id"]!.GetValue<Guid>();
    private static decimal D(JsonNode n, string p) => n[p]!.GetValue<decimal>();
    private static decimal? Dn(JsonNode n, string p) => n[p]?.GetValue<decimal>();
    private static string S(JsonNode n, string p) => n[p]!.GetValue<string>();
    private static JsonNode OkBody(ApiResult r) { r.EnsureOk(); return r.Body!; }
    private static JsonNode CreatedBody(ApiResult r) { r.EnsureStatus(HttpStatusCode.Created); return r.Body!; }

    private sealed record Ctx(CompanyCtx Co, Guid Wh, Guid Nos);

    private async Task<Ctx> SetupAsync()
    {
        var co = await fx.NewCompanyAsync(requireApproval: false);
        var company = OkBody(await co.Admin.GetAsync(co.Base));
        OkBody(await co.Admin.PutAsync(co.Base, new { name = S(company, "name"), stateCode = "33", requireJournalApproval = false, requireStockAdjustmentApproval = false }));
        var wh = Id(OkBody(await co.Admin.GetAsync($"{co.Base}/warehouses")).AsArray().Single(w => S(w!, "code") == "MAIN")!);
        var nos = Id(OkBody(await co.Admin.GetAsync($"{co.Base}/units")).AsArray().Single(u => S(u!, "code") == "NOS")!);
        return new Ctx(co, wh, nos);
    }

    private static async Task<Guid> ItemAsync(Ctx c, string code, bool batch) => Id(CreatedBody(await c.Co.Admin.PostAsync($"{c.Co.Base}/items", new
    {
        code, name = $"Item {code}", unitId = c.Nos, type = "Stock", hsnCode = "7326", gstRate = 18m, salesRate = 100m, incomeAccountId = c.Co.Accounts["4100"],
        trackBatch = batch,
    })));

    private static async Task<JsonNode> OrderAsync(Ctx c, Guid bom, decimal qty, string date)
    {
        var mo = CreatedBody(await c.Co.Admin.PostAsync($"{c.Co.Base}/manufacturing/orders", new
        {
            branchId = c.Co.HeadOffice, bomId = bom, sourceWarehouseId = c.Wh, targetWarehouseId = c.Wh, orderDate = date, plannedQuantity = qty,
        }));
        return OkBody(await c.Co.Admin.PostAsync($"{c.Co.Base}/manufacturing/orders/{Id(mo)}/release"));
    }

    private static async Task IssueAsync(Ctx c, JsonNode mo, Guid rm, string rmBatch, string date)
    {
        var comp = mo["components"]!.AsArray().Single(x => x!["componentItemId"]!.GetValue<Guid>() == rm)!;
        OkBody(await c.Co.Admin.PostAsync($"{c.Co.Base}/manufacturing/orders/{Id(mo)}/issue", new
        {
            issueDate = date, overrides = new[] { new { componentId = Id(comp), batchNo = rmBatch } },
        }));
    }

    private static async Task<JsonNode> CompleteAsync(Ctx c, JsonNode mo, decimal good, decimal scrap, string batch, string date) =>
        OkBody(await c.Co.Admin.PostAsync($"{c.Co.Base}/manufacturing/orders/{Id(mo)}/complete", new
        {
            completionDate = date, completedQuantity = good, scrapQuantity = scrap, overheadCost = 0m, finishedBatchNo = batch,
        }));

    [PgFact]
    public async Task Genealogy_follows_batches_through_production_and_yield_reports_completed_and_open_orders()
    {
        var c = await SetupAsync();
        var co = c.Co;
        var rm = await ItemAsync(c, "RM-G", batch: true);
        var pkg = await ItemAsync(c, "PKG-G", batch: false);
        var fg = await ItemAsync(c, "FG-G", batch: true);
        var opening = CreatedBody(await co.Admin.PostAsync($"{co.Base}/stock-adjustments", new
        {
            warehouseId = c.Wh, kind = "Opening", adjustmentDate = "2026-04-01", reason = "Opening", lines = new object[]
            {
                new { itemId = rm, quantity = 10m, unitCost = 10m, batchNo = "RM-A" },
                new { itemId = rm, quantity = 10m, unitCost = 10m, batchNo = "RM-B" },
                new { itemId = pkg, quantity = 20m, unitCost = 5m, batchNo = (string?)null },
            },
        }));
        OkBody(await co.Admin.PostAsync($"{co.Base}/stock-adjustments/{Id(opening)}/submit"));
        var bom = Id(OkBody(await co.Admin.PostAsync($"{co.Base}/manufacturing/boms", new
        {
            code = "BOM-G", name = "BOM-G", finishedItemId = fg, outputQuantity = 1m, isActive = true,
            lines = new[] { new { componentItemId = rm, quantity = 2m, scrapPercent = 0m }, new { componentItemId = pkg, quantity = 1m, scrapPercent = 0m } },
        })));

        // MO1: 3 planned from RM-A → 2 good + 1 scrap as FG-1. MO2: 2 planned from RM-A → 2 good as FG-2.
        var mo1 = await OrderAsync(c, bom, 3m, "2026-05-10");
        await IssueAsync(c, mo1, rm, "RM-A", "2026-05-10");
        Assert.Equal("Completed", S(await CompleteAsync(c, mo1, 2m, 1m, "FG-1", "2026-05-11"), "status"));
        var mo2 = await OrderAsync(c, bom, 2m, "2026-05-12");
        await IssueAsync(c, mo2, rm, "RM-A", "2026-05-12");
        Assert.Equal("Completed", S(await CompleteAsync(c, mo2, 2m, 0m, "FG-2", "2026-05-13"), "status"));
        // MO3 issues RM-B and is cancelled (reversed); MO4 issues RM-B and stays in progress.
        var mo3 = await OrderAsync(c, bom, 1m, "2026-05-14");
        await IssueAsync(c, mo3, rm, "RM-B", "2026-05-14");
        OkBody(await (await co.UserAsync("Approver")).Api.PostAsync($"{co.Base}/manufacturing/orders/{Id(mo3)}/cancel", new { reversalDate = "2026-05-14", reason = "Wrong item" }));
        var mo4 = await OrderAsync(c, bom, 1m, "2026-05-15");
        await IssueAsync(c, mo4, rm, "RM-B", "2026-05-15");

        // Backward from FG-1: made by MO1 from RM-A (6) and the untracked packaging (3).
        var back = OkBody(await co.Admin.GetAsync($"{co.Base}/reports/batch-genealogy?itemId={fg}&batchNo=FG-1"));
        var nodes = back["nodes"]!.AsArray();
        Assert.Equal(3, nodes.Count);
        var root = nodes.Single(n => n!["level"]!.GetValue<int>() == 0)!;
        Assert.Equal("FG-1", S(root, "batchNo"));
        Assert.Equal(2m, D(root, "quantityIn"));
        var rmNode = nodes.Single(n => S(n!, "itemCode") == "RM-G")!;
        Assert.Equal("RM-A", S(rmNode, "batchNo"));
        Assert.True(rmNode["traced"]!.GetValue<bool>());
        Assert.Contains(rmNode["events"]!.AsArray(), e => S(e!, "sourceType") == "StockAdjustment" && D(e!, "quantity") == 10m);
        var pkgNode = nodes.Single(n => S(n!, "itemCode") == "PKG-G")!;
        Assert.False(pkgNode["traced"]!.GetValue<bool>());
        Assert.Null(pkgNode["batchNo"]?.GetValue<string>());
        var links = back["links"]!.AsArray();
        Assert.Equal(2, links.Count);
        Assert.All(links, l => Assert.Equal(S(mo1, "number"), S(l!, "orderNumber")));
        Assert.Equal(6m, D(links.Single(l => S(l!, "fromKey") == S(rmNode, "key"))!, "componentQuantity"));
        Assert.Equal(3m, D(links.Single(l => S(l!, "fromKey") == S(pkgNode, "key"))!, "componentQuantity"));
        Assert.Equal(2m, D(links[0]!, "finishedQuantity"));
        Assert.False(back["truncated"]!.GetValue<bool>());

        // Forward from RM-A: both finished batches. Forward from RM-B: only MO4 (MO3's issue was reversed) and it has produced nothing yet.
        var fwd = OkBody(await co.Admin.GetAsync($"{co.Base}/reports/batch-genealogy?itemId={rm}&batchNo=RM-A&direction=Forward"));
        Assert.Equal(new[] { "FG-1", "FG-2" }, fwd["nodes"]!.AsArray().Where(n => S(n!, "itemCode") == "FG-G").Select(n => S(n!, "batchNo")).OrderBy(x => x).ToArray());
        Assert.Equal(10m, D(fwd["nodes"]!.AsArray().Single(n => n!["level"]!.GetValue<int>() == 0)!, "quantityOut"));
        var fwdB = OkBody(await co.Admin.GetAsync($"{co.Base}/reports/batch-genealogy?itemId={rm}&batchNo=RM-B&direction=Forward"));
        Assert.Single(fwdB["nodes"]!.AsArray());
        Assert.Empty(fwdB["links"]!.AsArray());
        var bEvents = fwdB["nodes"]![0]!["events"]!.AsArray();
        Assert.DoesNotContain(bEvents, e => S(e!, "number") == S(mo3, "number")); // reversed issue dropped
        Assert.Contains(bEvents, e => S(e!, "number") == S(mo4, "number") && D(e!, "quantity") == -2m);

        Assert.Equal("genealogy.untracked", (await co.Admin.GetAsync($"{co.Base}/reports/batch-genealogy?itemId={pkg}&batchNo=X")).Code);
        Assert.Equal("validation", (await co.Admin.GetAsync($"{co.Base}/reports/batch-genealogy?itemId={fg}&batchNo=%20")).Code);
        var production = (await co.UserAsync("Production")).Api; // no reports.view
        Assert.Equal(HttpStatusCode.Forbidden, (await production.GetAsync($"{co.Base}/reports/batch-genealogy?itemId={fg}&batchNo=FG-1")).Status);
        var viewer = (await co.UserAsync("Viewer")).Api;
        OkBody(await viewer.GetAsync($"{co.Base}/reports/batch-genealogy?itemId={fg}&batchNo=FG-1"));
        var csv = await co.Admin.Http.GetStringAsync($"{co.Base}/reports/batch-genealogy?itemId={fg}&batchNo=FG-1&format=csv");
        Assert.Contains("RM-A", csv);

        // Yield by item: 5 planned, 4 good, 1 scrap → 80 % yield and 80 % of plan.
        var y = OkBody(await co.Admin.GetAsync($"{co.Base}/reports/production-yield?from=2026-05-01&to=2026-05-31"));
        var row = y["rows"]!.AsArray().Single()!;
        Assert.Equal(2, row["orders"]!.GetValue<int>());
        Assert.Equal((5m, 4m, 1m), (D(row, "planned"), D(row, "good"), D(row, "scrap")));
        Assert.Equal(80m, Dn(row, "yieldPercent"));
        Assert.Equal(80m, Dn(row, "attainmentPercent"));
        Assert.Equal(125m, D(row, "materialCost")); // MO1 6×10 + 3×5 = 75, MO2 4×10 + 2×5 = 50
        Assert.Equal(31.25m, Dn(row, "costPerGoodUnit"));
        // By order: MO1 2 of 3 good.
        var byOrder = OkBody(await co.Admin.GetAsync($"{co.Base}/reports/production-yield?from=2026-05-01&to=2026-05-31&groupBy=Order"))["rows"]!.AsArray();
        Assert.Equal(66.67m, Dn(byOrder.Single(r => S(r!, "code") == S(mo1, "number"))!, "yieldPercent"));
        // WIP: MO4 only (2 × 10 + 1 × 5), matching the WIP ledger.
        var wip = Assert.Single(y["wip"]!.AsArray())!;
        Assert.Equal(S(mo4, "number"), S(wip, "number"));
        Assert.Equal(25m, D(wip, "materialCost"));
        Assert.Equal(25m, D(y, "wipValue"));
        Assert.Equal(25m, Dn(y, "wipLedgerBalance"));
        // A branch filter does not compare the company-wide ledger.
        Assert.Null(OkBody(await co.Admin.GetAsync($"{co.Base}/reports/production-yield?from=2026-05-01&to=2026-05-31&branchId={co.HeadOffice}"))["wipLedgerBalance"]);
        Assert.Equal("report.dates", (await co.Admin.GetAsync($"{co.Base}/reports/production-yield?from=2026-05-31&to=2026-05-01")).Code);
        Assert.Equal(HttpStatusCode.Forbidden, (await production.GetAsync($"{co.Base}/reports/production-yield?from=2026-05-01&to=2026-05-31")).Status);
        Assert.Contains("Work in progress", await co.Admin.Http.GetStringAsync($"{co.Base}/reports/production-yield?from=2026-05-01&to=2026-05-31&format=csv"));
    }

    [PgFact]
    public async Task Rejection_rate_groups_decided_lots_by_supplier_item_and_origin()
    {
        var c = await SetupAsync();
        var co = c.Co;
        var qa = (await co.UserAsync("Quality")).Api;
        var q = $"{co.Base}/quality";
        var item = await ItemAsync(c, "BRG-R", batch: false);
        var other = await ItemAsync(c, "CAP-R", batch: false);
        var supplier = await co.SupplierAsync(code: "RJSUP", registered: true);
        var po = CreatedBody(await co.Admin.PostAsync($"{co.Base}/purchase-orders", new
        {
            branchId = co.HeadOffice, supplierId = supplier, orderDate = "2026-05-02",
            lines = new[] { new { itemId = item, description = "Bearing", accountId = co.Accounts["1140"], quantity = 100m, uom = "NOS", rate = 50m, gstRate = 18m } },
        }));
        var sub = OkBody(await co.Admin.PostAsync($"{co.Base}/purchase-orders/{Id(po)}/submit"));
        if (S(sub, "status") == "PendingApproval") OkBody(await (await co.UserAsync("Approver")).Api.PostAsync($"{co.Base}/purchase-orders/{Id(po)}/approve"));
        var poLine = Id(OkBody(await co.Admin.GetAsync($"{co.Base}/purchase-orders/{Id(po)}"))["lines"]![0]!);
        var grn = CreatedBody(await co.Admin.PostAsync($"{co.Base}/goods-receipts", new
        {
            purchaseOrderId = Id(po), receiptDate = "2026-05-05", warehouseId = c.Wh, lines = new[] { new { purchaseOrderLineId = poLine, quantity = 100m } },
        }));
        OkBody(await co.Admin.PostAsync($"{co.Base}/goods-receipts/{Id(grn)}/post"));

        foreach (var i in new[] { item, other })
            OkBody(await qa.PutAsync($"{q}/plans/{i}", new { characteristics = new[] { new { name = "Visual", kind = "PassFail" } } }));
        async Task<JsonNode> LotAsync(object body, decimal acc, decimal rej)
        {
            var lot = CreatedBody(await qa.PostAsync($"{q}/lots", body));
            OkBody(await qa.PutAsync($"{q}/lots/{Id(lot)}/results", new { results = new[] { new { characteristicId = Id(lot["characteristics"]![0]!), passed = true } } }));
            return OkBody(await qa.PostAsync($"{q}/lots/{Id(lot)}/decision", new { acceptedQuantity = acc, rejectedQuantity = rej, note = "decided" }));
        }
        var incoming = await LotAsync(new { origin = "Incoming", itemId = item, goodsReceiptId = Id(grn), quantity = 100m, sampleSize = 5m, inspectionDate = "2026-05-06" }, 90m, 10m);
        await LotAsync(new { origin = "InProcess", itemId = other, branchId = co.HeadOffice, quantity = 20m, sampleSize = 2m, inspectionDate = "2026-05-07" }, 20m, 0m);
        await LotAsync(new { origin = "Final", itemId = other, branchId = co.HeadOffice, quantity = 5m, sampleSize = 1m, inspectionDate = "2026-05-08" }, 0m, 5m);
        // Open lots and lots outside the period are left out.
        CreatedBody(await qa.PostAsync($"{q}/lots", new { origin = "Other", itemId = other, branchId = co.HeadOffice, quantity = 3m, sampleSize = 1m, inspectionDate = "2026-05-09" }));
        await LotAsync(new { origin = "Other", itemId = other, branchId = co.HeadOffice, quantity = 4m, sampleSize = 1m, inspectionDate = "2026-06-02" }, 0m, 4m);
        CreatedBody(await qa.PostAsync($"{q}/ncrs", new { inspectionLotId = Id(incoming), quantity = 10m, reportedDate = "2026-05-06", title = "Oversize bore", severity = "Major" }));

        var url = $"{co.Base}/reports/rejection-rate?from=2026-05-01&to=2026-05-31";
        var bySup = OkBody(await co.Admin.GetAsync(url));
        Assert.Equal(3, bySup["lots"]!.GetValue<int>());
        Assert.Equal(125m, D(bySup, "inspected"));
        Assert.Equal(15m, D(bySup, "rejected"));
        Assert.Equal(12m, Dn(bySup, "rejectionPercent"));
        Assert.Equal(1, bySup["ncrs"]!.GetValue<int>());
        var rows = bySup["rows"]!.AsArray();
        var sup = rows.Single(r => S(r!, "code") == "RJSUP")!;
        Assert.Equal((100m, 10m), (D(sup, "inspected"), D(sup, "rejected")));
        Assert.Equal(10m, Dn(sup, "rejectionPercent"));
        Assert.Equal(1, sup["ncrs"]!.GetValue<int>());
        Assert.Equal(1, sup["lotsPartial"]!.GetValue<int>());
        var noSup = rows.Single(r => S(r!, "code") == "—")!;
        Assert.Equal(20m, Dn(noSup, "rejectionPercent"));
        Assert.Equal(1, noSup["lotsRejected"]!.GetValue<int>());
        Assert.Equal("—", S(rows[0]!, "code")); // worst rate first

        var byOrigin = OkBody(await co.Admin.GetAsync(url + "&groupBy=Origin"))["rows"]!.AsArray();
        Assert.Equal(100m, Dn(byOrigin.Single(r => S(r!, "code") == "Final")!, "rejectionPercent"));
        Assert.Equal(0m, Dn(byOrigin.Single(r => S(r!, "code") == "InProcess")!, "rejectionPercent"));
        var byItem = OkBody(await co.Admin.GetAsync(url + "&groupBy=Item"))["rows"]!.AsArray();
        Assert.Equal(20m, Dn(byItem.Single(r => S(r!, "code") == "CAP-R")!, "rejectionPercent"));

        Assert.Equal(HttpStatusCode.Forbidden, (await (await co.UserAsync("Production")).Api.GetAsync(url)).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await (await co.UserAsync("Sales")).Api.GetAsync(url)).Status);
        Assert.Contains("RJSUP", await co.Admin.Http.GetStringAsync(url + "&format=csv"));
    }
}
