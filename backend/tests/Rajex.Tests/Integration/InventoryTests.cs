using System.Net;
using System.Text.Json.Nodes;
using Npgsql;

namespace Rajex.Tests.Integration;

[Collection("api")]
public class InventoryTests(ApiFixture fx)
{
    private static Guid Id(JsonNode n) => n["id"]!.GetValue<Guid>();
    private static decimal D(JsonNode n, string p) => n[p]!.GetValue<decimal>();
    private static string S(JsonNode n, string p) => n[p]!.GetValue<string>();

    private sealed record Ctx(CompanyCtx Co, Guid Main, Api Store, Api Approver, Api Purchaser, Api Sales, Api Dispatcher, Api Accountant);

    private async Task<Ctx> SetupAsync(string valuation = "WeightedAverage", bool adjustmentApproval = true)
    {
        var co = await fx.NewCompanyAsync(requireApproval: false);
        var company = (await co.Admin.GetAsync(co.Base)).Body!;
        (await co.Admin.PutAsync(co.Base, new
        {
            name = S(company, "name"), stateCode = "33", requireJournalApproval = false, inventoryValuationMethod = valuation,
            requireStockAdjustmentApproval = adjustmentApproval,
        })).EnsureOk();
        var main = (await co.Admin.GetAsync($"{co.Base}/warehouses")).Body!.AsArray().Single(w => S(w!, "code") == "MAIN")!;
        return new Ctx(co, Id(main), (await co.UserAsync("Storekeeper")).Api, (await co.UserAsync("Approver")).Api, (await co.UserAsync("Purchaser")).Api,
            (await co.UserAsync("Sales")).Api, (await co.UserAsync("Dispatcher")).Api, (await co.UserAsync("Accountant")).Api);
    }

    private static async Task<Guid> UnitAsync(CompanyCtx co, string code) =>
        Id((await co.Admin.GetAsync($"{co.Base}/units")).Body!.AsArray().Single(u => S(u!, "code") == code)!);

    private static async Task<JsonNode> ItemAsync(Ctx c, string code, bool batch = false, bool expiry = false, decimal reorder = 0, string type = "Stock", string unit = "NOS")
    {
        var r = await c.Store.PostAsync($"{c.Co.Base}/items", new
        {
            code, name = $"Item {code}", unitId = await UnitAsync(c.Co, unit), type, hsnCode = "9401", gstRate = 18m, salesRate = 200m,
            trackBatch = batch, trackExpiry = expiry, reorderLevel = reorder, reorderQuantity = reorder, incomeAccountId = c.Co.Accounts["4100"],
        });
        r.EnsureStatus(HttpStatusCode.Created);
        return r.Body!;
    }

    private static async Task<Guid> WarehouseAsync(Ctx c, string code)
    {
        var r = await c.Store.PostAsync($"{c.Co.Base}/warehouses", new { branchId = c.Co.HeadOffice, code, name = $"Store {code}" });
        r.EnsureStatus(HttpStatusCode.Created);
        return Id(r.Body!);
    }

    private static object AdjLine(JsonNode item, decimal qty, decimal? cost = null, string? batch = null, string? expiry = null) =>
        new { itemId = Id(item), quantity = qty, unitCost = cost, batchNo = batch, expiryDate = expiry };

    private static Task<ApiResult> DraftAdjustmentAsync(Ctx c, Api api, string kind, Guid wh, string date, params object[] lines) =>
        api.PostAsync($"{c.Co.Base}/stock-adjustments", new { warehouseId = wh, kind, adjustmentDate = date, reason = $"{kind} test", lines });

    /// <summary>Storekeeper creates and submits; the approver approves when approval is required.</summary>
    private static async Task<JsonNode> PostedAdjustmentAsync(Ctx c, string kind, Guid wh, string date, params object[] lines)
    {
        var r = await DraftAdjustmentAsync(c, c.Store, kind, wh, date, lines);
        r.EnsureStatus(HttpStatusCode.Created);
        var sub = await c.Store.PostAsync($"{c.Co.Base}/stock-adjustments/{Id(r.Body!)}/submit");
        sub.EnsureOk();
        if (S(sub.Body!, "status") == "Posted") return sub.Body!;
        Assert.Equal("PendingApproval", S(sub.Body!, "status"));
        var a = await c.Approver.PostAsync($"{c.Co.Base}/stock-adjustments/{Id(r.Body!)}/approve");
        a.EnsureOk();
        Assert.Equal("Posted", S(a.Body!, "status"));
        return a.Body!;
    }

    private static async Task<decimal> BalanceAsync(CompanyCtx co, string account)
    {
        var tb = (await co.Admin.GetAsync($"{co.Base}/reports/trial-balance?from=2026-04-01&to=2027-03-31")).Body!;
        var row = tb["rows"]!.AsArray().FirstOrDefault(r => S(r!, "code") == account);
        return row is null ? 0 : D(row, "closingDebit") - D(row, "closingCredit");
    }

    private static async Task<JsonNode> SummaryAsync(CompanyCtx co, string asOf = "2027-03-31") =>
        (await co.Admin.GetAsync($"{co.Base}/inventory/stock-summary?asOf={asOf}")).Body!;

    private static async Task<(decimal Q, decimal V)> StockAsync(CompanyCtx co, JsonNode item, Guid wh, string asOf = "2027-03-31")
    {
        var row = (await SummaryAsync(co, asOf))["rows"]!.AsArray().FirstOrDefault(r => Id(item) == r!["itemId"]!.GetValue<Guid>() && r["warehouseId"]!.GetValue<Guid>() == wh);
        return row is null ? (0, 0) : (D(row, "quantity"), D(row, "value"));
    }

    private static async Task<JsonNode> ApprovedPoAsync(Ctx c, Guid supplier, JsonNode item, decimal qty, decimal rate)
    {
        var co = c.Co;
        var r = await c.Purchaser.PostAsync($"{co.Base}/purchase-orders", new
        {
            branchId = co.HeadOffice, supplierId = supplier, orderDate = "2026-05-01",
            // The account sent is ignored for stock items: the item's inventory ledger is used.
            lines = new[] { new { itemId = Id(item), description = S(item, "name"), accountId = co.Accounts["5200"], quantity = qty, uom = "box", rate, gstRate = 18m } },
        });
        r.EnsureStatus(HttpStatusCode.Created);
        Assert.Equal(co.Accounts["1140"], r.Body!["lines"]![0]!["accountId"]!.GetValue<Guid>());
        Assert.Equal("NOS", S(r.Body!["lines"]![0]!, "uom"));
        (await c.Purchaser.PostAsync($"{co.Base}/purchase-orders/{Id(r.Body!)}/submit")).EnsureOk();
        var ap = await c.Approver.PostAsync($"{co.Base}/purchase-orders/{Id(r.Body!)}/approve");
        ap.EnsureOk();
        return ap.Body!;
    }

    private static async Task<JsonNode> PostedGrnAsync(Ctx c, JsonNode po, decimal qty, string date, Guid? wh, string? batch = null, string? expiry = null)
    {
        var r = await c.Store.PostAsync($"{c.Co.Base}/goods-receipts", new
        {
            purchaseOrderId = Id(po), receiptDate = date, warehouseId = wh,
            lines = new[] { new { purchaseOrderLineId = Id(po["lines"]![0]!), quantity = qty, batchNo = batch, expiryDate = expiry } },
        });
        r.EnsureStatus(HttpStatusCode.Created);
        var p = await c.Store.PostAsync($"{c.Co.Base}/goods-receipts/{Id(r.Body!)}/post");
        p.EnsureOk();
        return p.Body!;
    }

    private static async Task<JsonNode> ApprovedOrderAsync(Ctx c, Guid customer, JsonNode item, decimal qty)
    {
        var co = c.Co;
        var r = await c.Sales.PostAsync($"{co.Base}/sales-orders", new
        {
            branchId = co.HeadOffice, customerId = customer, orderDate = "2026-05-15",
            lines = new[] { new { itemId = Id(item), quantity = qty, rate = 200m, discountPercent = 0m, gstRate = 18m } },
        });
        r.EnsureStatus(HttpStatusCode.Created);
        Assert.Equal(S(item, "name"), S(r.Body!["lines"]![0]!, "description")); // defaults from the item master
        Assert.Equal(co.Accounts["4100"], r.Body!["lines"]![0]!["accountId"]!.GetValue<Guid>());
        var sub = await c.Sales.PostAsync($"{co.Base}/sales-orders/{Id(r.Body!)}/submit");
        sub.EnsureOk();
        return sub.Body!;
    }

    private static Task<ApiResult> DeliveryAsync(Ctx c, JsonNode order, decimal qty, string date, Guid? wh, string? batch = null) =>
        c.Dispatcher.PostAsync($"{c.Co.Base}/deliveries", new
        {
            salesOrderId = Id(order), deliveryDate = date, warehouseId = wh,
            lines = new[] { new { salesOrderLineId = Id(order["lines"]![0]!), quantity = qty, batchNo = batch } },
        });

    [PgFact]
    public async Task Purchase_to_sale_at_weighted_average_cost_reconciles_with_the_ledger()
    {
        var c = await SetupAsync();
        var co = c.Co;
        var chair = await ItemAsync(c, "CHAIR-01");
        var supplier = await co.SupplierAsync();

        // Two receipts at different prices: 10 @ 100 and 10 @ 130 → 20 units worth 2,300 (average 115).
        var po1 = await ApprovedPoAsync(c, supplier, chair, 10, 100);
        var missingWh = await c.Store.PostAsync($"{co.Base}/goods-receipts", new { purchaseOrderId = Id(po1), receiptDate = "2026-05-05",
            lines = new[] { new { purchaseOrderLineId = Id(po1["lines"]![0]!), quantity = 10m } } });
        Assert.Equal("grn.warehouse", missingWh.Code);
        var grn1 = await PostedGrnAsync(c, po1, 10, "2026-05-05", c.Main);
        Assert.Equal("MAIN", S(grn1, "warehouseCode"));
        await PostedGrnAsync(c, await ApprovedPoAsync(c, supplier, chair, 10, 130), 10, "2026-05-06", c.Main);
        Assert.Equal((20m, 2300m), await StockAsync(co, chair, c.Main));
        Assert.Equal(2300m, await BalanceAsync(co, "1140"));

        // Sell 15: dispatch issues 15 × 115 = 1,725 to cost of goods sold.
        var customer = await co.CustomerAsync();
        var order = await ApprovedOrderAsync(c, customer, chair, 25);
        var tooMuch = await DeliveryAsync(c, order, 21, "2026-05-20", c.Main);
        tooMuch.EnsureStatus(HttpStatusCode.Created);
        var refused = await c.Dispatcher.PostAsync($"{co.Base}/deliveries/{Id(tooMuch.Body!)}/dispatch");
        Assert.Equal("stock.insufficient", refused.Code); // negative stock is never allowed
        (await c.Dispatcher.PostAsync($"{co.Base}/deliveries/{Id(tooMuch.Body!)}/cancel", new { })).EnsureOk();

        var dr = await DeliveryAsync(c, order, 15, "2026-05-20", c.Main);
        dr.EnsureStatus(HttpStatusCode.Created);
        var delivery = (await c.Dispatcher.PostAsync($"{co.Base}/deliveries/{Id(dr.Body!)}/dispatch")).Body!;
        Assert.Equal(1725m, D(delivery["lines"]![0]!, "costValue"));
        Assert.NotNull(delivery["journalId"]);
        Assert.Equal((5m, 575m), await StockAsync(co, chair, c.Main));
        Assert.Equal(1725m, await BalanceAsync(co, "5100"));

        // Reserved = ordered but not delivered (25 − 15); available = 5 − 10.
        var avail = (await c.Sales.GetAsync($"{co.Base}/inventory/availability")).Body!.AsArray().Single(r => S(r!, "itemCode") == "CHAIR-01")!;
        Assert.Equal(5m, D(avail, "onHand"));
        Assert.Equal(10m, D(avail, "reserved"));
        Assert.Equal(-5m, D(avail, "available"));

        // Stock items are billed from the challan, not straight from the order line.
        var direct = await c.Accountant.PostAsync($"{co.Base}/sales-invoices", new { branchId = co.HeadOffice, customerId = customer, invoiceDate = "2026-05-21",
            lines = new[] { new { salesOrderLineId = Id(order["lines"]![0]!), quantity = 1m } } });
        Assert.Equal("sales_invoice.stock_item", direct.Code);
        var direct2 = await c.Accountant.PostAsync($"{co.Base}/sales-invoices", new { branchId = co.HeadOffice, customerId = customer, invoiceDate = "2026-05-21",
            lines = new[] { new { itemId = Id(chair), quantity = 1m, rate = 200m, discountPercent = 0m, gstRate = 18m } } });
        Assert.Equal("sales_invoice.stock_item", direct2.Code);
        var invR = await c.Accountant.PostAsync($"{co.Base}/sales-invoices", new { branchId = co.HeadOffice, customerId = customer, invoiceDate = "2026-05-21",
            lines = new[] { new { deliveryLineId = Id(delivery["lines"]![0]!), quantity = 15m } } });
        invR.EnsureStatus(HttpStatusCode.Created);
        var invoice = (await c.Accountant.PostAsync($"{co.Base}/sales-invoices/{Id(invR.Body!)}/post")).Body!;
        Assert.Equal(Id(chair), invoice["lines"]![0]!["itemId"]!.GetValue<Guid>());

        // Return 2: they come back at the dispatch cost (2 × 115) and cost of goods sold is reduced.
        var noWh = await c.Accountant.PostAsync($"{co.Base}/customer-notes", new { kind = "CreditNote", salesInvoiceId = Id(invoice), noteDate = "2026-05-25",
            reason = "SalesReturn", lines = new[] { new { salesInvoiceLineId = Id(invoice["lines"]![0]!), quantity = 2m, rate = 200m } } });
        Assert.Equal("note.warehouse", noWh.Code);
        var note = await c.Accountant.PostAsync($"{co.Base}/customer-notes", new { kind = "CreditNote", salesInvoiceId = Id(invoice), noteDate = "2026-05-25",
            reason = "SalesReturn", warehouseId = c.Main, lines = new[] { new { salesInvoiceLineId = Id(invoice["lines"]![0]!), quantity = 2m, rate = 200m } } });
        note.EnsureStatus(HttpStatusCode.Created);
        (await c.Accountant.PostAsync($"{co.Base}/customer-notes/{Id(note.Body!)}/submit")).EnsureOk();
        var cn = (await c.Approver.PostAsync($"{co.Base}/customer-notes/{Id(note.Body!)}/approve")).Body!;
        Assert.Equal(230m, D(cn["lines"]![0]!, "costValue"));
        Assert.Equal((7m, 805m), await StockAsync(co, chair, c.Main));
        Assert.Equal(1495m, await BalanceAsync(co, "5100"));

        // Valuation agrees with the inventory ledger, and the movement ledger tells the whole story with running balances.
        var summary = await SummaryAsync(co);
        Assert.True(summary["reconciled"]!.GetValue<bool>());
        Assert.Equal(805m, D(summary, "totalValue"));
        Assert.Equal(805m, await BalanceAsync(co, "1140"));
        var ledger = (await c.Store.GetAsync($"{co.Base}/inventory/movements?itemId={Id(chair)}&from=2026-04-01&to=2027-03-31")).Body!;
        var rows = ledger["rows"]!.AsArray();
        Assert.Equal(["GoodsReceipt", "GoodsReceipt", "Delivery", "CustomerNote"], rows.Select(r => S(r!, "sourceType")).ToArray());
        Assert.All(rows, r => Assert.False(string.IsNullOrEmpty(r!["sourceNumber"]?.GetValue<string>())));
        Assert.Equal(7m, D(ledger, "closingQuantity"));
        Assert.Equal(805m, D(ledger, "closingValue"));
        Assert.Equal(115m, D(rows[2]!, "unitCost"));

        // Cancelling the return takes the goods out again and restores cost of goods sold.
        (await c.Approver.PostAsync($"{co.Base}/customer-notes/{Id(cn)}/cancel", new { reason = "entered twice" })).EnsureOk();
        Assert.Equal((5m, 575m), await StockAsync(co, chair, c.Main));
        Assert.Equal(1725m, await BalanceAsync(co, "5100"));
        Assert.True((await SummaryAsync(co))["reconciled"]!.GetValue<bool>());

        var tb = (await co.Admin.GetAsync($"{co.Base}/reports/trial-balance?from=2026-04-01&to=2027-03-31")).Body!;
        Assert.True(tb["isBalanced"]!.GetValue<bool>());
    }

    [PgFact]
    public async Task Fifo_takes_the_oldest_cost_and_a_cancelled_issue_restores_the_layers()
    {
        var c = await SetupAsync(valuation: "Fifo");
        var co = c.Co;
        var bolt = await ItemAsync(c, "BOLT");
        var opening = await PostedAdjustmentAsync(c, "Opening", c.Main, "2026-04-01", AdjLine(bolt, 10, 100));
        Assert.Equal(1000m, D(opening, "totalValue"));
        Assert.Equal(1000m, await BalanceAsync(co, "1140"));
        Assert.Equal(-1000m, await BalanceAsync(co, "3300")); // credit to opening balance adjustment
        await PostedAdjustmentAsync(c, "Receipt", c.Main, "2026-04-10", AdjLine(bolt, 10, 130));

        // Issue 15: all of the first layer (1,000) and 5 of the second (650).
        var issue = await PostedAdjustmentAsync(c, "Issue", c.Main, "2026-04-20", AdjLine(bolt, 15));
        Assert.Equal(-1650m, D(issue["lines"]![0]!, "postedValue"));
        Assert.Equal((5m, 650m), await StockAsync(co, bolt, c.Main));
        Assert.Equal(1650m - 1300m, await BalanceAsync(co, "5110")); // the receipt adjustment was credited to the same ledger

        // The valuation method is fixed once stock has moved.
        var company = (await co.Admin.GetAsync(co.Base)).Body!;
        var change = await co.Admin.PutAsync(co.Base, new { name = S(company, "name"), requireJournalApproval = false, inventoryValuationMethod = "WeightedAverage" });
        Assert.Equal("company.valuation_locked", change.Code);

        // Cancel the issue: both layers come back as they were, so the next issue is again costed from the oldest layer.
        (await c.Approver.PostAsync($"{co.Base}/stock-adjustments/{Id(issue)}/cancel", new { reason = "wrong item" })).EnsureOk();
        Assert.Equal((20m, 2300m), await StockAsync(co, bolt, c.Main));
        var again = await PostedAdjustmentAsync(c, "Issue", c.Main, "2026-04-21", AdjLine(bolt, 12));
        Assert.Equal(-1260m, D(again["lines"]![0]!, "postedValue")); // 1,000 + 2 × 130

        // A receipt whose stock has been used cannot be cancelled.
        var receipt = (await c.Store.GetAsync($"{co.Base}/stock-adjustments?kind=Receipt")).Body!["items"]!.AsArray()[0]!;
        var blocked = await c.Approver.PostAsync($"{co.Base}/stock-adjustments/{Id(receipt)}/cancel", new { reason = "test" });
        Assert.Equal("stock.reversal_blocked", blocked.Code);

        // Physical count: 8 counted, 8 on the books → nothing moves; then 6 counted → shortage of 2 at FIFO cost (2 × 130).
        var nil = await PostedAdjustmentAsync(c, "Count", c.Main, "2026-04-30", AdjLine(bolt, 8));
        Assert.Equal(8m, D(nil["lines"]![0]!, "bookQuantity"));
        Assert.Equal(0m, D(nil, "totalValue"));
        Assert.Null(nil["journalId"]);
        var count = await PostedAdjustmentAsync(c, "Count", c.Main, "2026-04-30", AdjLine(bolt, 6));
        Assert.Equal(-2m, D(count["lines"]![0]!, "postedQuantity"));
        Assert.Equal(-260m, D(count, "totalValue"));
        Assert.True((await SummaryAsync(co))["reconciled"]!.GetValue<bool>());
    }

    [PgFact]
    public async Task Adjustments_need_a_second_person_and_the_right_permissions()
    {
        var c = await SetupAsync();
        var co = c.Co;
        var item = await ItemAsync(c, "PAINT", unit: "LTR");
        var r = await DraftAdjustmentAsync(c, c.Store, "Opening", c.Main, "2026-04-01", AdjLine(item, 2.5m, 400));
        r.EnsureStatus(HttpStatusCode.Created);
        var id = Id(r.Body!);
        Assert.Equal("PendingApproval", S((await c.Store.PostAsync($"{co.Base}/stock-adjustments/{id}/submit")).Body!, "status"));
        Assert.Equal(HttpStatusCode.Forbidden, (await c.Store.PostAsync($"{co.Base}/stock-adjustments/{id}/approve")).Status); // no inventory.approve
        var (storeApprover, _) = await co.UserAsync("Storekeeper", "Approver");
        var r2 = await DraftAdjustmentAsync(c, storeApprover, "Receipt", c.Main, "2026-04-02", AdjLine(item, 1, 400));
        (await storeApprover.PostAsync($"{co.Base}/stock-adjustments/{Id(r2.Body!)}/submit")).EnsureOk();
        Assert.Equal(HttpStatusCode.Forbidden, (await storeApprover.PostAsync($"{co.Base}/stock-adjustments/{Id(r2.Body!)}/approve")).Status); // maker-checker
        var rej = await c.Approver.PostAsync($"{co.Base}/stock-adjustments/{id}/reject", new { reason = "check the count" });
        Assert.Equal("Draft", S(rej.Body!, "status"));
        (await c.Store.PostAsync($"{co.Base}/stock-adjustments/{id}/submit")).EnsureOk();
        (await c.Approver.PostAsync($"{co.Base}/stock-adjustments/{id}/approve")).EnsureOk();
        Assert.Equal((2.5m, 1000m), await StockAsync(co, item, c.Main));

        // Whole-number units reject fractions; sales staff cannot adjust stock; nobody can post a manual journal to an inventory ledger.
        var nos = await ItemAsync(c, "LAMP");
        Assert.Equal("stock.quantity", (await DraftAdjustmentAsync(c, c.Store, "Opening", c.Main, "2026-04-01", AdjLine(nos, 1.5m, 10))).Code);
        Assert.Equal(HttpStatusCode.Forbidden, (await DraftAdjustmentAsync(c, c.Sales, "Opening", c.Main, "2026-04-01", AdjLine(nos, 1, 10))).Status);
        var manual = await co.CreateAsync(co.Admin, "2026-04-05", [new("1140", 500, 0), new("1121", 0, 500)]);
        Assert.Equal("journal.inventory_account", manual.Code);
        var supplier = await co.SupplierAsync();
        var poNoItem = await c.Purchaser.PostAsync($"{co.Base}/purchase-orders", new { branchId = co.HeadOffice, supplierId = supplier, orderDate = "2026-05-01",
            lines = new[] { new { description = "Loose stock", accountId = co.Accounts["1140"], quantity = 1m, rate = 10m, gstRate = 18m } } });
        Assert.Equal("purchase.account", poNoItem.Code);

        // Idempotent create: the same key returns the same draft.
        var key = new Dictionary<string, string> { ["Idempotency-Key"] = "adj-" + Guid.NewGuid() };
        var body = new { warehouseId = c.Main, kind = "Issue", adjustmentDate = "2026-04-03", reason = "samples", lines = new[] { AdjLine(item, 0.5m) } };
        var k1 = await c.Store.PostAsync($"{co.Base}/stock-adjustments", body, key);
        var k2 = await c.Store.PostAsync($"{co.Base}/stock-adjustments", body, key);
        Assert.Equal(Id(k1.Body!), Id(k2.Body!));
        Assert.Equal("true", k2.Raw.Headers.GetValues("Idempotent-Replayed").Single());

        // Item settings that stock values depend on are frozen once stock has moved.
        var put = await c.Store.PutAsync($"{co.Base}/items/{Id(item)}", new { code = "PAINT", name = "Paint", unitId = await UnitAsync(co, "LTR"), type = "Stock",
            gstRate = 18m, trackBatch = true, trackExpiry = false, reorderLevel = 0m, reorderQuantity = 0m });
        Assert.Equal("item.locked", put.Code);
    }

    [PgFact]
    public async Task Concurrent_issues_cannot_take_stock_below_zero()
    {
        var c = await SetupAsync(adjustmentApproval: false);
        var co = c.Co;
        var item = await ItemAsync(c, "CABLE");
        await PostedAdjustmentAsync(c, "Opening", c.Main, "2026-04-01", AdjLine(item, 10, 50));
        var drafts = new List<Guid>();
        for (var i = 0; i < 4; i++)
        {
            var r = await DraftAdjustmentAsync(c, c.Store, "Issue", c.Main, "2026-04-02", AdjLine(item, 4));
            drafts.Add(Id(r.Body!));
        }
        var results = await Task.WhenAll(drafts.Select(id => c.Store.PostAsync($"{co.Base}/stock-adjustments/{id}/submit")));
        Assert.Equal(2, results.Count(r => r.Status == HttpStatusCode.OK));
        Assert.All(results.Where(r => r.Status != HttpStatusCode.OK), r => Assert.Equal("stock.insufficient", r.Code));
        Assert.Equal((2m, 100m), await StockAsync(co, item, c.Main));
        Assert.True((await SummaryAsync(co))["reconciled"]!.GetValue<bool>());
    }

    [PgFact]
    public async Task Batches_expire_first_out_and_transfers_keep_batch_and_cost()
    {
        var c = await SetupAsync();
        var co = c.Co;
        var syrup = await ItemAsync(c, "SYRUP", batch: true, expiry: true, reorder: 20);
        var noBatch = await DraftAdjustmentAsync(c, c.Store, "Opening", c.Main, "2026-04-01", AdjLine(syrup, 5, 10));
        Assert.Equal("stock_adjustment.batch", noBatch.Code);
        await PostedAdjustmentAsync(c, "Opening", c.Main, "2026-04-01",
            AdjLine(syrup, 5, 10, "B-LATE", "2026-12-31"), AdjLine(syrup, 5, 12, "B-SOON", "2026-06-30"));
        var shop = await WarehouseAsync(c, "SHOP");

        // Transfer 6: FEFO picks all of B-SOON then 1 of B-LATE; value moves at carrying cost (weighted average 11).
        var t = await c.Store.PostAsync($"{co.Base}/stock-transfers", new { fromWarehouseId = c.Main, toWarehouseId = shop, transferDate = "2026-05-01",
            lines = new[] { new { itemId = Id(syrup), quantity = 6m } } });
        t.EnsureStatus(HttpStatusCode.Created);
        var posted = await c.Store.PostAsync($"{co.Base}/stock-transfers/{Id(t.Body!)}/post");
        posted.EnsureOk();
        Assert.Equal(66m, D(posted.Body!, "totalValue"));
        Assert.Equal((4m, 44m), await StockAsync(co, syrup, c.Main));
        Assert.Equal((6m, 66m), await StockAsync(co, syrup, shop));
        Assert.Equal(110m, await BalanceAsync(co, "1140")); // no journal: the value stays in the same ledger
        var moves = (await c.Store.GetAsync($"{co.Base}/inventory/document-movements?sourceType=StockTransfer&sourceId={Id(t.Body!)}")).Body!.AsArray();
        Assert.Equal(4, moves.Count); // out and in, per batch

        // Expiry report: B-SOON (now all in SHOP) expires within 90 days of 1 June.
        var exp = (await c.Store.GetAsync($"{co.Base}/inventory/batch-expiry?asOf=2026-06-01&withinDays=90")).Body!.AsArray();
        var soon = Assert.Single(exp);
        Assert.Equal("B-SOON", S(soon!, "batchNo"));
        Assert.Equal("SHOP", S(soon!, "warehouseCode"));
        Assert.Equal(29, soon!["daysToExpiry"]!.GetValue<int>());

        // Low stock: 10 on hand is at or below the reorder level of 20.
        var low = (await c.Store.GetAsync($"{co.Base}/inventory/availability?belowReorderOnly=true")).Body!.AsArray();
        Assert.Equal(10m, D(Assert.Single(low)!, "onHand"));

        // Count B-LATE at SHOP as zero; the transfer can then no longer be reversed (its stock has gone).
        var count = await PostedAdjustmentAsync(c, "Count", shop, "2026-05-02", AdjLine(syrup, 0, null, "B-LATE"));
        Assert.Equal(1m, D(count["lines"]![0]!, "bookQuantity"));
        var cancel = await c.Approver.PostAsync($"{co.Base}/stock-transfers/{Id(t.Body!)}/cancel", new { reason = "test" });
        Assert.Equal("stock.reversal_blocked", cancel.Code);

        // After B-SOON expires, a delivery from SHOP will not pick it.
        var customer = await co.CustomerAsync();
        var order = await ApprovedOrderAsync(c, customer, syrup, 1);
        var d = await DeliveryAsync(c, order, 1, "2026-07-15", shop);
        d.EnsureStatus(HttpStatusCode.Created);
        Assert.Equal("stock.insufficient", (await c.Dispatcher.PostAsync($"{co.Base}/deliveries/{Id(d.Body!)}/dispatch")).Code);
        var d2 = await DeliveryAsync(c, order, 1, "2026-07-15", shop, batch: "B-SOON");
        Assert.Equal("stock.expired", (await c.Dispatcher.PostAsync($"{co.Base}/deliveries/{Id(d2.Body!)}/dispatch")).Code);
        var d3 = await DeliveryAsync(c, order, 1, "2026-07-15", c.Main);
        var ok = await c.Dispatcher.PostAsync($"{co.Base}/deliveries/{Id(d3.Body!)}/dispatch");
        ok.EnsureOk();
        var mv = (await c.Store.GetAsync($"{co.Base}/inventory/document-movements?sourceType=Delivery&sourceId={Id(d3.Body!)}")).Body!.AsArray();
        Assert.Equal("B-LATE", S(Assert.Single(mv)!, "batchNo"));

        // Slow-moving: SYRUP sold 1 in 90 days but holds 9 → slow-moving.
        var slow = (await c.Store.GetAsync($"{co.Base}/inventory/slow-moving?asOf=2026-07-31&days=90")).Body!;
        Assert.Equal("SlowMoving", S(Assert.Single(slow["rows"]!.AsArray())!, "class"));
        Assert.True((await SummaryAsync(co))["reconciled"]!.GetValue<bool>());
    }

    [PgFact]
    public async Task Goods_receipt_cancel_reverses_stock_and_the_movement_ledger_is_append_only()
    {
        var c = await SetupAsync();
        var co = c.Co;
        var item = await ItemAsync(c, "DESK");
        var po = await ApprovedPoAsync(c, await co.SupplierAsync(), item, 4, 2500);
        var grn = await PostedGrnAsync(c, po, 4, "2026-05-05", c.Main);
        Assert.Equal((4m, 10000m), await StockAsync(co, item, c.Main));
        (await c.Approver.PostAsync($"{co.Base}/goods-receipts/{Id(grn)}/cancel", new { reason = "wrong supplier" })).EnsureOk();
        Assert.Equal((0m, 0m), await StockAsync(co, item, c.Main));
        Assert.Equal(0m, await BalanceAsync(co, "1140"));
        Assert.Equal(2, (await c.Store.GetAsync($"{co.Base}/inventory/document-movements?sourceType=GoodsReceipt&sourceId={Id(grn)}")).Body!.AsArray().Count);

        await using var conn = new NpgsqlConnection(fx.ConnectionString);
        await conn.OpenAsync();
        await using var upd = new NpgsqlCommand("UPDATE stock_movements SET quantity = 99 WHERE source_id = @id", conn);
        upd.Parameters.AddWithValue("id", Id(grn));
        var ex = await Assert.ThrowsAsync<PostgresException>(() => upd.ExecuteNonQueryAsync());
        Assert.Contains("append-only", ex.MessageText);
        await using var del = new NpgsqlCommand("DELETE FROM stock_movements WHERE source_id = @id", conn);
        del.Parameters.AddWithValue("id", Id(grn));
        await Assert.ThrowsAsync<PostgresException>(() => del.ExecuteNonQueryAsync());
        await using var neg = new NpgsqlCommand("UPDATE stock_balances SET quantity = -1 WHERE item_id = @id", conn);
        neg.Parameters.AddWithValue("id", Id(item));
        await Assert.ThrowsAsync<PostgresException>(() => neg.ExecuteNonQueryAsync());
    }
}
