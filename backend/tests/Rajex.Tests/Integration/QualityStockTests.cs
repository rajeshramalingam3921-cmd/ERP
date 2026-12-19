using System.Net;
using System.Text.Json.Nodes;

namespace Rajex.Tests.Integration;

/// <summary>Gap G2: quality stock. Receipts of inspection-required items are held until the usage decision; rejected goods are blocked.</summary>
[Collection("api")]
public class QualityStockTests(ApiFixture fx)
{
    private static Guid Id(JsonNode n) => n["id"]!.GetValue<Guid>();
    private static decimal D(JsonNode n, string p) => n[p]!.GetValue<decimal>();
    private static string S(JsonNode n, string p) => n[p]!.GetValue<string>();
    private static JsonNode Ok(ApiResult r) { r.EnsureOk(); return r.Body!; }
    private static JsonNode Created(ApiResult r) { r.EnsureStatus(HttpStatusCode.Created); return r.Body!; }

    private static async Task<JsonNode> AvailabilityAsync(CompanyCtx co, Guid item) =>
        Ok(await co.Admin.GetAsync($"{co.Base}/inventory/availability")).AsArray().Single(r => r!["itemId"]!.GetValue<Guid>() == item)!;

    private static async Task<JsonNode> PostedAsync(CompanyCtx co, Api maker, string path, object body)
    {
        var doc = Created(await maker.PostAsync($"{co.Base}/{path}", body));
        var sub = Ok(await maker.PostAsync($"{co.Base}/{path}/{Id(doc)}/submit"));
        if (S(sub, "status") == "PendingApproval") sub = Ok(await (await co.UserAsync("Approver")).Api.PostAsync($"{co.Base}/{path}/{Id(doc)}/approve"));
        return sub;
    }

    /// <summary>Submits a document and, when it waits for approval, approves it; returns the last call's result.</summary>
    private static async Task<ApiResult> SubmitThroughAsync(CompanyCtx co, string path, Guid id)
    {
        var sub = await co.Admin.PostAsync($"{co.Base}/{path}/{id}/submit");
        if (sub.Body?["status"]?.GetValue<string>() != "PendingApproval") return sub;
        return await (await co.UserAsync("Approver")).Api.PostAsync($"{co.Base}/{path}/{id}/approve");
    }

    [Fact]
    public async Task Inspection_required_receipts_are_held_until_the_usage_decision_and_rejections_are_blocked()
    {
        var co = await fx.NewCompanyAsync(requireApproval: false);
        var qa = (await co.UserAsync("Quality")).Api;
        var viewer = (await co.UserAsync("Viewer")).Api;
        var q = $"{co.Base}/quality";
        var nos = Id(Ok(await co.Admin.GetAsync($"{co.Base}/units")).AsArray().Single(u => S(u!, "code") == "NOS")!);
        var itemBody = Created(await co.Admin.PostAsync($"{co.Base}/items", new { code = "SHAFT", name = "Drive shaft", unitId = nos, type = "Stock", hsnCode = "8483",
            gstRate = 18m, inspectionRequired = true }));
        var item = Id(itemBody);
        Assert.True(itemBody["inspectionRequired"]!.GetValue<bool>());
        Ok(await qa.PutAsync($"{q}/plans/{item}", new { characteristics = new[] { new { name = "Visual", kind = "PassFail", lowerLimit = (decimal?)null, upperLimit = (decimal?)null, unit = (string?)null } } }));
        var wh = Id(Ok(await co.Admin.GetAsync($"{co.Base}/warehouses")).AsArray().Single(w => S(w!, "code") == "MAIN")!);
        var supplier = await co.SupplierAsync(code: "SHSUP", registered: true);
        var po = Created(await co.Admin.PostAsync($"{co.Base}/purchase-orders", new { branchId = co.HeadOffice, supplierId = supplier, orderDate = "2026-05-02",
            lines = new[] { new { itemId = item, description = "Shaft", accountId = co.Accounts["1140"], quantity = 150m, uom = "NOS", rate = 10m, gstRate = 18m } } }));
        var sub = Ok(await co.Admin.PostAsync($"{co.Base}/purchase-orders/{Id(po)}/submit"));
        if (S(sub, "status") == "PendingApproval") Ok(await (await co.UserAsync("Approver")).Api.PostAsync($"{co.Base}/purchase-orders/{Id(po)}/approve"));
        var poLine = Id(Ok(await co.Admin.GetAsync($"{co.Base}/purchase-orders/{Id(po)}"))["lines"]![0]!);
        async Task<JsonNode> GrnAsync(decimal qty, string date)
        {
            var g = Created(await co.Admin.PostAsync($"{co.Base}/goods-receipts", new { purchaseOrderId = Id(po), receiptDate = date, warehouseId = wh,
                lines = new[] { new { purchaseOrderLineId = poLine, quantity = qty } } }));
            return Ok(await co.Admin.PostAsync($"{co.Base}/goods-receipts/{Id(g)}/post"));
        }
        var grn1 = await GrnAsync(100m, "2026-05-05");
        var grn2 = await GrnAsync(50m, "2026-05-06");

        // Received stock is on hand and valued, but all of it is in quality inspection: nothing is available to use.
        var av = await AvailabilityAsync(co, item);
        Assert.Equal(150m, D(av, "onHand"));
        Assert.Equal(150m, D(av, "qualityQuantity"));
        Assert.Equal(0m, D(av, "available"));
        var issue = await co.Admin.PostAsync($"{co.Base}/stock-adjustments", new { warehouseId = wh, kind = "Issue", adjustmentDate = "2026-05-07", reason = "use",
            offsetAccountId = co.Accounts["5200"], lines = new[] { new { itemId = item, quantity = 1m } } });
        Assert.Equal("stock.insufficient", (await SubmitThroughAsync(co, "stock-adjustments", Id(issue.Body!))).Code);

        // Each receipt opened an automatic lot holding its quantity; a second (manual) lot for the same goods is refused.
        var lots = Ok(await qa.GetAsync($"{q}/lots?itemId={item}"))["items"]!.AsArray();
        Assert.Equal(2, lots.Count);
        var lot1 = lots.Single(l => l!["goodsReceiptId"]!.GetValue<Guid>() == Id(grn1))!;
        Assert.True(lot1["automatic"]!.GetValue<bool>());
        Assert.Equal(100m, D(lot1, "heldQuantity"));
        Assert.Equal(wh, lot1["warehouseId"]!.GetValue<Guid>());
        Assert.Equal("inspection.receipt_quantity", (await qa.PostAsync($"{q}/lots", new { origin = "Incoming", itemId = item, goodsReceiptId = Id(grn1),
            quantity = 1m, sampleSize = 1m, inspectionDate = "2026-05-06" })).Code);

        // Cancelling a receipt whose lot is still open removes the lot and takes the goods back out of quality stock.
        Ok(await co.Admin.PostAsync($"{co.Base}/goods-receipts/{Id(grn2)}/cancel", new { reason = "wrong lot delivered" }));
        var cancelled = Ok(await qa.GetAsync($"{q}/lots?itemId={item}&status=Cancelled"))["items"]!.AsArray();
        Assert.Equal(Id(grn2), Assert.Single(cancelled)!["goodsReceiptId"]!.GetValue<Guid>()); // kept, never deleted
        Assert.Single(Ok(await qa.GetAsync($"{q}/lots?itemId={item}&status=Open"))["items"]!.AsArray());
        av = await AvailabilityAsync(co, item);
        Assert.Equal(100m, D(av, "onHand"));
        Assert.Equal(100m, D(av, "qualityQuantity"));

        // Usage decision: 90 accepted become available, 10 rejected are blocked.
        var chars = Ok(await qa.GetAsync($"{q}/lots/{Id(lot1)}"))["characteristics"]!.AsArray();
        Ok(await qa.PutAsync($"{q}/lots/{Id(lot1)}/results", new { results = new[] { new { characteristicId = Id(chars[0]!), measuredValue = (decimal?)null, passed = (bool?)false, remarks = "scratches" } } }));
        var decided = Ok(await qa.PostAsync($"{q}/lots/{Id(lot1)}/decision", new { acceptedQuantity = 90m, rejectedQuantity = 10m, note = "90 polished out, 10 scrap" }));
        Assert.Equal(0m, D(decided, "heldQuantity"));
        Assert.Equal(10m, D(decided, "blockedQuantity"));
        av = await AvailabilityAsync(co, item);
        Assert.Equal(100m, D(av, "onHand"));
        Assert.Equal(0m, D(av, "qualityQuantity"));
        Assert.Equal(10m, D(av, "blockedQuantity"));
        Assert.Equal(90m, D(av, "available"));

        // A decided receipt can no longer be cancelled.
        Assert.Equal("inspection.decided_lot", (await co.Admin.PostAsync($"{co.Base}/goods-receipts/{Id(grn1)}/cancel", new { reason = "x" })).Code);

        // Free stock cannot dip into blocked stock: 91 is more than the 90 available.
        var tooMuch = Created(await co.Admin.PostAsync($"{co.Base}/stock-adjustments", new { warehouseId = wh, kind = "Issue", adjustmentDate = "2026-05-08", reason = "use",
            offsetAccountId = co.Accounts["5200"], lines = new[] { new { itemId = item, quantity = 91m } } }));
        Assert.Equal("stock.insufficient", (await SubmitThroughAsync(co, "stock-adjustments", Id(tooMuch))).Code);

        // Quality releases 2 of the blocked units (rework); a reason is required, more than is blocked is refused, a viewer cannot.
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.PostAsync($"{q}/lots/{Id(lot1)}/release-blocked", new { quantity = 2m, note = "reworked" })).Status);
        Assert.Equal("inspection.release_quantity", (await qa.PostAsync($"{q}/lots/{Id(lot1)}/release-blocked", new { quantity = 11m, note = "reworked" })).Code);
        var released = Ok(await qa.PostAsync($"{q}/lots/{Id(lot1)}/release-blocked", new { quantity = 2m, note = "reworked and re-checked" }));
        Assert.Equal(2m, D(released, "releasedFromBlocked"));
        Assert.Equal(8m, D(await AvailabilityAsync(co, item), "blockedQuantity"));

        // Scrap 3 blocked units with a write-off: only an issue may take from blocked stock.
        Assert.Equal("stock_adjustment.from_blocked", (await co.Admin.PostAsync($"{co.Base}/stock-adjustments", new { warehouseId = wh, kind = "Receipt",
            adjustmentDate = "2026-05-09", reason = "x", offsetAccountId = co.Accounts["5200"], lines = new[] { new { itemId = item, quantity = 1m, unitCost = 10m, fromBlocked = true } } })).Code);
        var scrap = await PostedAsync(co, co.Admin, "stock-adjustments", new { warehouseId = wh, kind = "Issue", adjustmentDate = "2026-05-09", reason = "scrap rejected",
            offsetAccountId = co.Accounts["5200"], lines = new[] { new { itemId = item, quantity = 3m, fromBlocked = true } } });
        Assert.Equal("Posted", S(scrap, "status"));
        Assert.True(scrap["lines"]![0]!["fromBlocked"]!.GetValue<bool>());
        av = await AvailabilityAsync(co, item);
        Assert.Equal(97m, D(av, "onHand"));
        Assert.Equal(5m, D(av, "blockedQuantity"));
        Assert.Equal(92m, D(av, "available"));

        // Return the other 5 blocked units to the supplier: the debit note takes them from blocked stock.
        var billDraft = Created(await co.Admin.PostAsync($"{co.Base}/supplier-invoices", new { branchId = co.HeadOffice, supplierId = supplier, supplierInvoiceNumber = "SH-1",
            invoiceDate = "2026-05-10", postingDate = "2026-05-10", lines = new[] { new { goodsReceiptLineId = Id(grn1["lines"]![0]!), quantity = 100m, rate = 10m, gstRate = 18m } } }));
        var bill = Ok(await co.Admin.PostAsync($"{co.Base}/supplier-invoices/{Id(billDraft)}/post"));
        var note = await PostedAsync(co, co.Admin, "supplier-debit-notes", new { supplierInvoiceId = Id(bill), noteDate = "2026-05-11", reason = "PurchaseReturn",
            reasonText = "Rejected in incoming inspection", lines = new[] { new { supplierInvoiceLineId = Id(bill["lines"]![0]!), quantity = 5m, rate = 10m } } });
        Assert.Equal("Posted", S(note, "status"));
        av = await AvailabilityAsync(co, item);
        Assert.Equal(92m, D(av, "onHand"));
        Assert.Equal(0m, D(av, "blockedQuantity"));
        Assert.Equal(92m, D(av, "available"));

        // Cancelling the return puts the goods back into blocked stock, not free stock.
        Ok(await co.Admin.PostAsync($"{co.Base}/supplier-debit-notes/{Id(note)}/cancel", new { reason = "supplier refused" }));
        av = await AvailabilityAsync(co, item);
        Assert.Equal(5m, D(av, "blockedQuantity"));
        Assert.Equal(92m, D(av, "available"));
    }

    [Fact]
    public async Task Manual_lot_rejection_blocks_free_stock_and_ordinary_items_are_not_held()
    {
        var co = await fx.NewCompanyAsync(requireApproval: false);
        var qa = (await co.UserAsync("Quality")).Api;
        var q = $"{co.Base}/quality";
        var nos = Id(Ok(await co.Admin.GetAsync($"{co.Base}/units")).AsArray().Single(u => S(u!, "code") == "NOS")!);
        var item = Id(Created(await co.Admin.PostAsync($"{co.Base}/items", new { code = "NUT", name = "Hex nut", unitId = nos, type = "Stock", hsnCode = "7318", gstRate = 18m })));
        var wh = Id(Ok(await co.Admin.GetAsync($"{co.Base}/warehouses")).AsArray().Single(w => S(w!, "code") == "MAIN")!);
        var supplier = await co.SupplierAsync(code: "NUTSUP", registered: true);
        var po = Created(await co.Admin.PostAsync($"{co.Base}/purchase-orders", new { branchId = co.HeadOffice, supplierId = supplier, orderDate = "2026-05-02",
            lines = new[] { new { itemId = item, description = "Nut", accountId = co.Accounts["1140"], quantity = 40m, uom = "NOS", rate = 2m, gstRate = 18m } } }));
        var sub = Ok(await co.Admin.PostAsync($"{co.Base}/purchase-orders/{Id(po)}/submit"));
        if (S(sub, "status") == "PendingApproval") Ok(await (await co.UserAsync("Approver")).Api.PostAsync($"{co.Base}/purchase-orders/{Id(po)}/approve"));
        var poLine = Id(Ok(await co.Admin.GetAsync($"{co.Base}/purchase-orders/{Id(po)}"))["lines"]![0]!);
        var g = Created(await co.Admin.PostAsync($"{co.Base}/goods-receipts", new { purchaseOrderId = Id(po), receiptDate = "2026-05-05", warehouseId = wh,
            lines = new[] { new { purchaseOrderLineId = poLine, quantity = 40m } } }));
        var grn = Ok(await co.Admin.PostAsync($"{co.Base}/goods-receipts/{Id(g)}/post"));

        // Not inspection-required: free on receipt, no automatic lot.
        var av = await AvailabilityAsync(co, item);
        Assert.Equal(40m, D(av, "available"));
        Assert.Empty(Ok(await qa.GetAsync($"{q}/lots?itemId={item}"))["items"]!.AsArray());

        // A manual lot rejects 15; 15 of the free stock becomes blocked.
        var lot = Created(await qa.PostAsync($"{q}/lots", new { origin = "Incoming", itemId = item, goodsReceiptId = Id(grn), quantity = 40m, sampleSize = 5m,
            inspectionDate = "2026-05-06", characteristics = new[] { new { name = "Thread", kind = "PassFail", lowerLimit = (decimal?)null, upperLimit = (decimal?)null, unit = (string?)null } } }));
        Assert.False(lot["automatic"]!.GetValue<bool>());
        Assert.Equal(0m, D(lot, "heldQuantity"));
        var c = Id(lot["characteristics"]![0]!);
        Ok(await qa.PutAsync($"{q}/lots/{Id(lot)}/results", new { results = new[] { new { characteristicId = c, measuredValue = (decimal?)null, passed = (bool?)false, remarks = (string?)null } } }));
        var decided = Ok(await qa.PostAsync($"{q}/lots/{Id(lot)}/decision", new { acceptedQuantity = 25m, rejectedQuantity = 15m, note = "25 sorted good" }));
        Assert.Equal(15m, D(decided, "blockedQuantity"));
        av = await AvailabilityAsync(co, item);
        Assert.Equal(40m, D(av, "onHand"));
        Assert.Equal(15m, D(av, "blockedQuantity"));
        Assert.Equal(25m, D(av, "available"));
    }
}
