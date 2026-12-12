using System.Net;
using System.Text.Json.Nodes;
using Npgsql;

namespace Rajex.Tests.Integration;

/// <summary>Phase 9 inventory: alternate units, serial numbers, two-step transfers, hard reservations and landed cost.</summary>
[Collection("api")]
public class P9InventoryTests(ApiFixture fx)
{
    private static Guid Id(JsonNode n) => n["id"]!.GetValue<Guid>();
    private static decimal D(JsonNode n, string p) => n[p]!.GetValue<decimal>();
    private static string S(JsonNode n, string p) => n[p]!.GetValue<string>();

    private sealed record Ctx(CompanyCtx Co, Guid Main, Api Store, Api Approver, Api Purchaser, Api Sales, Api Dispatcher, Api Accountant);

    private async Task<Ctx> SetupAsync(string valuation = "WeightedAverage", bool adjustmentApproval = false, bool hardReservations = false)
    {
        var co = await fx.NewCompanyAsync(requireApproval: false);
        var company = (await co.Admin.GetAsync(co.Base)).Body!;
        (await co.Admin.PutAsync(co.Base, new
        {
            name = S(company, "name"), stateCode = "33", requireJournalApproval = false, inventoryValuationMethod = valuation,
            requireStockAdjustmentApproval = adjustmentApproval, hardStockReservations = hardReservations,
        })).EnsureOk();
        var main = (await co.Admin.GetAsync($"{co.Base}/warehouses")).Body!.AsArray().Single(w => S(w!, "code") == "MAIN")!;
        return new Ctx(co, Id(main), (await co.UserAsync("Storekeeper")).Api, (await co.UserAsync("Approver")).Api, (await co.UserAsync("Purchaser")).Api,
            (await co.UserAsync("Sales")).Api, (await co.UserAsync("Dispatcher")).Api, (await co.UserAsync("Accountant")).Api);
    }

    private static async Task<Guid> UnitAsync(CompanyCtx co, string code) =>
        Id((await co.Admin.GetAsync($"{co.Base}/units")).Body!.AsArray().Single(u => S(u!, "code") == code)!);

    private static async Task<JsonNode> ItemAsync(Ctx c, string code, bool serial = false, object[]? altUnits = null, string unit = "NOS")
    {
        var r = await c.Store.PostAsync($"{c.Co.Base}/items", new
        {
            code, name = $"Item {code}", unitId = await UnitAsync(c.Co, unit), type = "Stock", hsnCode = "9401", gstRate = 18m, salesRate = 200m,
            trackBatch = false, trackExpiry = false, reorderLevel = 0m, reorderQuantity = 0m, incomeAccountId = c.Co.Accounts["4100"],
            trackSerial = serial, alternateUnits = altUnits,
        });
        r.EnsureStatus(HttpStatusCode.Created);
        return r.Body!;
    }

    private static async Task<JsonNode> OpeningAsync(Ctx c, Guid wh, JsonNode item, decimal qty, decimal cost, string[]? serials = null)
    {
        var r = await c.Store.PostAsync($"{c.Co.Base}/stock-adjustments", new
        {
            warehouseId = wh, kind = "Opening", adjustmentDate = "2026-04-01", reason = "opening",
            lines = new[] { new { itemId = Id(item), quantity = qty, unitCost = (decimal?)cost, serialNos = serials } },
        });
        r.EnsureStatus(HttpStatusCode.Created);
        var sub = await c.Store.PostAsync($"{c.Co.Base}/stock-adjustments/{Id(r.Body!)}/submit");
        sub.EnsureOk();
        Assert.Equal("Posted", S(sub.Body!, "status"));
        return sub.Body!;
    }

    private static async Task<decimal> BalanceAsync(CompanyCtx co, string account)
    {
        var tb = (await co.Admin.GetAsync($"{co.Base}/reports/trial-balance?from=2026-04-01&to=2027-03-31")).Body!;
        var row = tb["rows"]!.AsArray().FirstOrDefault(r => S(r!, "code") == account);
        return row is null ? 0 : D(row, "closingDebit") - D(row, "closingCredit");
    }

    private static async Task<JsonNode> SummaryAsync(CompanyCtx co) => (await co.Admin.GetAsync($"{co.Base}/inventory/stock-summary?asOf=2027-03-31")).Body!;

    private static async Task<(decimal Q, decimal V)> StockAsync(CompanyCtx co, JsonNode item, Guid wh)
    {
        var row = (await SummaryAsync(co))["rows"]!.AsArray().FirstOrDefault(r => Id(item) == r!["itemId"]!.GetValue<Guid>() && r["warehouseId"]!.GetValue<Guid>() == wh);
        return row is null ? (0, 0) : (D(row, "quantity"), D(row, "value"));
    }

    private static async Task<bool> ReconciledAsync(CompanyCtx co) => (await SummaryAsync(co))["reconciled"]!.GetValue<bool>();

    private static async Task<JsonNode> ApprovedPoAsync(Ctx c, Guid supplier, params (JsonNode Item, decimal Qty, string Uom, decimal Rate)[] lines)
    {
        var co = c.Co;
        var r = await c.Purchaser.PostAsync($"{co.Base}/purchase-orders", new
        {
            branchId = co.HeadOffice, supplierId = supplier, orderDate = "2026-05-01",
            lines = lines.Select(l => new { itemId = Id(l.Item), description = S(l.Item, "name"), accountId = co.Accounts["5200"], quantity = l.Qty, uom = l.Uom, rate = l.Rate, gstRate = 18m }).ToArray(),
        });
        r.EnsureStatus(HttpStatusCode.Created);
        (await c.Purchaser.PostAsync($"{co.Base}/purchase-orders/{Id(r.Body!)}/submit")).EnsureOk();
        var ap = await c.Approver.PostAsync($"{co.Base}/purchase-orders/{Id(r.Body!)}/approve");
        ap.EnsureOk();
        return ap.Body!;
    }

    private static Task<ApiResult> GrnAsync(Ctx c, JsonNode po, string date, Guid wh, params (int Line, decimal Qty, string[]? Serials)[] lines) =>
        c.Store.PostAsync($"{c.Co.Base}/goods-receipts", new
        {
            purchaseOrderId = Id(po), receiptDate = date, warehouseId = wh,
            lines = lines.Select(l => new { purchaseOrderLineId = Id(po["lines"]![l.Line]!), quantity = l.Qty, serialNos = l.Serials }).ToArray(),
        });

    private static async Task<JsonNode> PostedGrnAsync(Ctx c, JsonNode po, string date, Guid wh, params (int Line, decimal Qty, string[]? Serials)[] lines)
    {
        var r = await GrnAsync(c, po, date, wh, lines);
        r.EnsureStatus(HttpStatusCode.Created);
        var p = await c.Store.PostAsync($"{c.Co.Base}/goods-receipts/{Id(r.Body!)}/post");
        p.EnsureOk();
        return p.Body!;
    }

    private static async Task<JsonNode> ApprovedOrderAsync(Ctx c, Guid customer, JsonNode item, decimal qty, string? uom = null)
    {
        var r = await c.Sales.PostAsync($"{c.Co.Base}/sales-orders", new
        {
            branchId = c.Co.HeadOffice, customerId = customer, orderDate = "2026-05-01",
            lines = new[] { new { itemId = Id(item), quantity = qty, uom, rate = 200m, discountPercent = 0m, gstRate = 18m } },
        });
        r.EnsureStatus(HttpStatusCode.Created);
        var sub = await c.Sales.PostAsync($"{c.Co.Base}/sales-orders/{Id(r.Body!)}/submit");
        sub.EnsureOk();
        Assert.Equal("Approved", S(sub.Body!, "status"));
        return sub.Body!;
    }

    private static Task<ApiResult> DeliveryAsync(Ctx c, JsonNode order, decimal qty, string date, Guid wh, string[]? serials = null) =>
        c.Dispatcher.PostAsync($"{c.Co.Base}/deliveries", new
        {
            salesOrderId = Id(order), deliveryDate = date, warehouseId = wh,
            lines = new[] { new { salesOrderLineId = Id(order["lines"]![0]!), quantity = qty, serialNos = serials } },
        });

    private static async Task<ApiResult> DispatchAsync(Ctx c, JsonNode order, decimal qty, string date, Guid wh, string[]? serials = null)
    {
        var d = await DeliveryAsync(c, order, qty, date, wh, serials);
        d.EnsureStatus(HttpStatusCode.Created);
        return await c.Dispatcher.PostAsync($"{c.Co.Base}/deliveries/{Id(d.Body!)}/dispatch");
    }

    private static async Task<(Guid Branch, Guid Warehouse)> BranchWarehouseAsync(Ctx c, string code)
    {
        var br = await c.Co.Admin.PostAsync($"{c.Co.Base}/branches", new { code, name = $"Branch {code}" });
        br.EnsureOk();
        var wh = await c.Co.Admin.PostAsync($"{c.Co.Base}/warehouses", new { branchId = Id(br.Body!), code = $"{code}-WH", name = $"Store {code}" });
        wh.EnsureStatus(HttpStatusCode.Created);
        return (Id(br.Body!), Id(wh.Body!));
    }

    private async Task<Api> BranchUserAsync(CompanyCtx co, string role, Guid branch)
    {
        var email = $"b{Guid.NewGuid():N}@test.rajex";
        (await co.Admin.PostAsync($"{co.Base}/users", new { email, fullName = "Branch " + role, initialPassword = ApiFixture.UserPassword,
            roles = new[] { new { roleId = co.Roles[role], branchId = (Guid?)branch } } })).EnsureOk();
        return await fx.LoginAsync(email, ApiFixture.UserPassword);
    }

    // ───────────────────────────── Units of measure ─────────────────────────────

    [PgFact]
    public async Task Alternate_units_convert_to_the_stock_unit_on_purchase_and_sale()
    {
        var c = await SetupAsync();
        var co = c.Co;
        var box = await UnitAsync(co, "BOX");

        // Factor rules on the item master.
        var bad = await c.Store.PostAsync($"{co.Base}/items", new { code = "BAD", name = "Bad", unitId = await UnitAsync(co, "NOS"), type = "Stock", gstRate = 18m,
            reorderLevel = 0m, reorderQuantity = 0m, alternateUnits = new[] { new { unitId = box, factor = 0m } } });
        Assert.Equal("item.unit_factor", bad.Code);
        var same = await c.Store.PostAsync($"{co.Base}/items", new { code = "BAD2", name = "Bad", unitId = await UnitAsync(co, "NOS"), type = "Stock", gstRate = 18m,
            reorderLevel = 0m, reorderQuantity = 0m, alternateUnits = new[] { new { unitId = await UnitAsync(co, "NOS"), factor = 2m } } });
        Assert.Equal("item.unit", same.Code);

        var screw = await ItemAsync(c, "SCREW", altUnits: [new { unitId = box, factor = 12m }]);
        var alt = Assert.Single(screw["alternateUnits"]!.AsArray())!;
        Assert.Equal("BOX", S(alt, "unitCode"));
        Assert.Equal(12m, D(alt, "factor"));

        // Ordered in boxes; received 2 boxes = 24 NOS valued at the line amount (2 × 600).
        var supplier = await co.SupplierAsync();
        var wrongUnit = await c.Purchaser.PostAsync($"{co.Base}/purchase-orders", new { branchId = co.HeadOffice, supplierId = supplier, orderDate = "2026-05-01",
            lines = new[] { new { itemId = Id(screw), description = "x", accountId = co.Accounts["5200"], quantity = 1m, uom = "KG", rate = 1m, gstRate = 18m } } });
        Assert.Equal("item.unit", wrongUnit.Code);
        var po = await ApprovedPoAsync(c, supplier, (screw, 5m, "box", 600m));
        Assert.Equal("BOX", S(po["lines"]![0]!, "uom"));
        Assert.Equal(12m, D(po["lines"]![0]!, "unitFactor"));
        var half = await GrnAsync(c, po, "2026-05-05", c.Main, (0, 0.5m, null)); // BOX takes whole numbers only
        Assert.Equal("stock.quantity", half.Code);
        var grn = await PostedGrnAsync(c, po, "2026-05-05", c.Main, (0, 2m, null));
        Assert.Equal(2m, D(grn["lines"]![0]!, "quantity"));
        Assert.Equal(24m, D(grn["lines"]![0]!, "stockQuantity"));
        Assert.Equal((24m, 1200m), await StockAsync(co, screw, c.Main));
        Assert.Equal(1200m, await BalanceAsync(co, "1140"));

        // The supplier bills the receipt in the order unit; nothing changes in stock.
        var inv = await c.Accountant.PostAsync($"{co.Base}/supplier-invoices", new { branchId = co.HeadOffice, supplierId = supplier, supplierInvoiceNumber = "SB-1",
            invoiceDate = "2026-05-06", postingDate = "2026-05-06", lines = new[] { new { goodsReceiptLineId = Id(grn["lines"]![0]!), quantity = 2m, rate = 600m, gstRate = 18m } } });
        inv.EnsureStatus(HttpStatusCode.Created);
        (await c.Accountant.PostAsync($"{co.Base}/supplier-invoices/{Id(inv.Body!)}/post")).EnsureOk();

        // Sold in boxes: 1 box issues 12 NOS at average cost 50 = 600.
        var order = await ApprovedOrderAsync(c, await co.CustomerAsync(), screw, 1m, "BOX");
        Assert.Equal(12m, D(order["lines"]![0]!, "unitFactor"));
        var avail = (await c.Sales.GetAsync($"{co.Base}/inventory/availability")).Body!.AsArray().Single(r => S(r!, "itemCode") == "SCREW")!;
        Assert.Equal(12m, D(avail, "reserved")); // in stock units
        var d = await DispatchAsync(c, order, 1m, "2026-05-20", c.Main);
        d.EnsureOk();
        Assert.Equal(600m, D(d.Body!["lines"]![0]!, "costValue"));
        Assert.Equal((12m, 600m), await StockAsync(co, screw, c.Main));
        Assert.Equal(600m, await BalanceAsync(co, "5100"));

        // Billed from the challan in boxes; the invoice line keeps the unit and factor.
        var si = await c.Accountant.PostAsync($"{co.Base}/sales-invoices", new { branchId = co.HeadOffice, customerId = order["customerId"]!.GetValue<Guid>(), invoiceDate = "2026-05-21",
            lines = new[] { new { deliveryLineId = Id(d.Body!["lines"]![0]!), quantity = 1m } } });
        si.EnsureStatus(HttpStatusCode.Created);
        Assert.Equal("BOX", S(si.Body!["lines"]![0]!, "uom"));
        Assert.Equal(12m, D(si.Body!["lines"]![0]!, "unitFactor"));

        // An item without alternate units keeps the old behaviour: the line is in the stock unit whatever text is sent.
        var plain = await ItemAsync(c, "PLAIN");
        var po2 = await ApprovedPoAsync(c, supplier, (plain, 3m, "box", 10m));
        Assert.Equal("NOS", S(po2["lines"]![0]!, "uom"));
        Assert.Equal(1m, D(po2["lines"]![0]!, "unitFactor"));
        Assert.True(await ReconciledAsync(co));
    }

    // ───────────────────────────── Serial numbers ─────────────────────────────

    [PgFact]
    public async Task Serials_are_captured_on_receipt_picked_on_issue_and_traceable()
    {
        var c = await SetupAsync();
        var co = c.Co;
        var kg = await c.Store.PostAsync($"{co.Base}/items", new { code = "SKG", name = "x", unitId = await UnitAsync(co, "KG"), type = "Stock", gstRate = 18m,
            reorderLevel = 0m, reorderQuantity = 0m, trackSerial = true });
        Assert.Equal("item.serial", kg.Code);
        var phone = await ItemAsync(c, "PHONE", serial: true);
        Assert.True(phone["trackSerial"]!.GetValue<bool>());
        var plain = await ItemAsync(c, "CASE");

        var supplier = await co.SupplierAsync();
        var po = await ApprovedPoAsync(c, supplier, (phone, 3m, "NOS", 10000m), (plain, 3m, "NOS", 100m));
        Assert.Equal("serial.count", (await GrnAsync(c, po, "2026-05-05", c.Main, (0, 3m, ["IM1", "IM2"]))).Code);
        Assert.Equal("serial.duplicate", (await GrnAsync(c, po, "2026-05-05", c.Main, (0, 2m, ["IM1", "im1"]))).Code);
        Assert.Equal("serial.not_tracked", (await GrnAsync(c, po, "2026-05-05", c.Main, (1, 1m, ["X1"]))).Code);
        var grn = await PostedGrnAsync(c, po, "2026-05-05", c.Main, (0, 3m, ["im1", "IM2", "IM3"]), (1, 3m, null));
        Assert.Equal(["IM1", "IM2", "IM3"], grn["lines"]![0]!["serialNos"]!.AsArray().Select(x => x!.GetValue<string>()).ToArray());

        // A serial is unique per item in the company: receiving IM1 again is refused.
        var po2 = await ApprovedPoAsync(c, supplier, (phone, 1m, "NOS", 10000m));
        var again = await GrnAsync(c, po2, "2026-05-06", c.Main, (0, 1m, ["IM1"]));
        again.EnsureStatus(HttpStatusCode.Created);
        Assert.Equal("serial.exists", (await c.Store.PostAsync($"{co.Base}/goods-receipts/{Id(again.Body!)}/post")).Code);

        var inStock = (await c.Store.GetAsync($"{co.Base}/serial-numbers?itemId={Id(phone)}&status=InStock")).Body!["items"]!.AsArray();
        Assert.Equal(3, inStock.Count);

        // Delivery must pick in-stock serials, one per unit.
        var order = await ApprovedOrderAsync(c, await co.CustomerAsync(), phone, 2m);
        Assert.Equal("serial.count", (await DeliveryAsync(c, order, 1m, "2026-05-20", c.Main)).Code);
        Assert.Equal("serial.not_in_stock", (await DispatchAsync(c, order, 1m, "2026-05-20", c.Main, ["NOPE"])).Code);
        var d = await DispatchAsync(c, order, 1m, "2026-05-20", c.Main, ["IM2"]);
        d.EnsureOk();
        Assert.Equal("serial.not_in_stock", (await DispatchAsync(c, order, 1m, "2026-05-20", c.Main, ["IM2"])).Code); // already out

        // Transfer one serial to another warehouse; the serial moves with it.
        var shop = await c.Store.PostAsync($"{co.Base}/warehouses", new { branchId = co.HeadOffice, code = "SHOP", name = "Shop" });
        shop.EnsureStatus(HttpStatusCode.Created);
        var t = await c.Store.PostAsync($"{co.Base}/stock-transfers", new { fromWarehouseId = c.Main, toWarehouseId = Id(shop.Body!), transferDate = "2026-05-21",
            lines = new[] { new { itemId = Id(phone), quantity = 1m, serialNos = new[] { "IM3" } } } });
        t.EnsureStatus(HttpStatusCode.Created);
        (await c.Store.PostAsync($"{co.Base}/stock-transfers/{Id(t.Body!)}/post")).EnsureOk();

        // Adjustments: an issue names the serial; counts are refused for serial items.
        var count = await c.Store.PostAsync($"{co.Base}/stock-adjustments", new { warehouseId = c.Main, kind = "Count", adjustmentDate = "2026-05-22", reason = "count",
            lines = new[] { new { itemId = Id(phone), quantity = 0m } } });
        Assert.Equal("stock_adjustment.serial", count.Code);
        var issue = await c.Store.PostAsync($"{co.Base}/stock-adjustments", new { warehouseId = c.Main, kind = "Issue", adjustmentDate = "2026-05-22", reason = "damaged",
            lines = new[] { new { itemId = Id(phone), quantity = 1m, serialNos = new[] { "IM1" } } } });
        issue.EnsureStatus(HttpStatusCode.Created);
        (await c.Store.PostAsync($"{co.Base}/stock-adjustments/{Id(issue.Body!)}/submit")).EnsureOk();

        var history = Assert.Single((await c.Store.GetAsync($"{co.Base}/serial-numbers/history?serialNo=im3")).Body!.AsArray())!;
        Assert.Equal("InStock", S(history["serial"]!, "status"));
        Assert.Equal("SHOP", S(history["serial"]!, "warehouseCode"));
        Assert.Equal(["GoodsReceipt", "StockTransfer", "StockTransfer"], history["movements"]!.AsArray().Select(m => S(m!, "sourceType")).ToArray());
        var sold = Assert.Single((await c.Store.GetAsync($"{co.Base}/serial-numbers/history?serialNo=IM2")).Body!.AsArray())!;
        Assert.Equal("Out", S(sold["serial"]!, "status"));

        // Cancelling the delivery brings IM2 back into MAIN.
        (await c.Approver.PostAsync($"{co.Base}/deliveries/{Id(d.Body!)}/cancel", new { reason = "wrong" })).EnsureOk();
        var back = Assert.Single((await c.Store.GetAsync($"{co.Base}/serial-numbers/history?serialNo=IM2")).Body!.AsArray())!;
        Assert.Equal("InStock", S(back["serial"]!, "status"));
        Assert.Equal("MAIN", S(back["serial"]!, "warehouseCode"));

        // Serial tracking cannot be switched off once stock has moved; serial-link rows are append-only.
        var upd = await c.Store.PutAsync($"{co.Base}/items/{Id(phone)}", new { code = "PHONE", name = "Phone", unitId = await UnitAsync(co, "NOS"), type = "Stock",
            hsnCode = "9401", gstRate = 18m, reorderLevel = 0m, reorderQuantity = 0m, trackSerial = false });
        Assert.NotEqual(HttpStatusCode.OK, upd.Status);
        await using var conn = new NpgsqlConnection(fx.ConnectionString);
        await conn.OpenAsync();
        await using var del = new NpgsqlCommand("DELETE FROM stock_movement_serials", conn);
        await Assert.ThrowsAsync<PostgresException>(() => del.ExecuteNonQueryAsync());
        Assert.True(await ReconciledAsync(co));
    }

    // ───────────────────────────── Two-step transfers ─────────────────────────────

    [PgFact]
    public async Task Two_step_transfer_moves_value_through_goods_in_transit_with_partial_receipt_and_shortage_write_off()
    {
        var c = await SetupAsync();
        var co = c.Co;
        var (blr, blrWh) = await BranchWarehouseAsync(c, "BLR");
        var blrStore = await BranchUserAsync(co, "Storekeeper", blr);
        var item = await ItemAsync(c, "TILE");
        var tv = await ItemAsync(c, "TV", serial: true);
        await OpeningAsync(c, c.Main, item, 10m, 100m);
        await OpeningAsync(c, c.Main, tv, 2m, 5000m, ["TV1", "TV2"]);
        Assert.Equal(11000m, await BalanceAsync(co, "1140"));

        var t = await c.Store.PostAsync($"{co.Base}/stock-transfers", new { fromWarehouseId = c.Main, toWarehouseId = blrWh, transferDate = "2026-05-01", mode = "TwoStep",
            lines = new object[] { new { itemId = Id(item), quantity = 10m }, new { itemId = Id(tv), quantity = 2m, serialNos = new[] { "TV1", "TV2" } } } });
        t.EnsureStatus(HttpStatusCode.Created);
        var id = Id(t.Body!);
        var dispatched = await c.Store.PostAsync($"{co.Base}/stock-transfers/{id}/post");
        dispatched.EnsureOk();
        Assert.Equal("InTransit", S(dispatched.Body!, "status"));
        Assert.NotNull(dispatched.Body!["dispatchJournalId"]);
        Assert.Equal(11000m, D(dispatched.Body!, "totalValue"));
        Assert.Equal((0m, 0m), await StockAsync(co, item, c.Main));
        Assert.Equal(11000m, await BalanceAsync(co, "1145"));
        Assert.Equal(0m, await BalanceAsync(co, "1140"));
        Assert.True(await ReconciledAsync(co));

        var report = (await co.Admin.GetAsync($"{co.Base}/inventory/in-transit")).Body!;
        Assert.Equal(11000m, D(report, "totalValue"));
        Assert.Equal(11000m, D(report, "ledgerBalance"));
        Assert.True(report["reconciled"]!.GetValue<bool>());

        // The destination branch's storekeeper sees and receives the transfer: 6 tiles and TV1.
        var lines = dispatched.Body!["lines"]!.AsArray();
        var tileLine = Id(lines.Single(l => S(l!, "itemCode") == "TILE")!);
        var tvLine = Id(lines.Single(l => S(l!, "itemCode") == "TV")!);
        (await blrStore.GetAsync($"{co.Base}/stock-transfers/{id}")).EnsureOk();
        var over = await blrStore.PostAsync($"{co.Base}/stock-transfers/{id}/receive", new { receiptDate = "2026-05-03", lines = new[] { new { transferLineId = tileLine, quantity = 11m } } });
        Assert.Equal("stock_transfer.over_receipt", over.Code);
        var wrongSerial = await blrStore.PostAsync($"{co.Base}/stock-transfers/{id}/receive", new { receiptDate = "2026-05-03",
            lines = new[] { new { transferLineId = tvLine, quantity = 1m, serialNos = new[] { "TV9" } } } });
        Assert.Equal("serial.not_dispatched", wrongSerial.Code);
        var key = new Dictionary<string, string> { ["Idempotency-Key"] = "rcv-" + Guid.NewGuid() };
        var body = new { receiptDate = "2026-05-03", lines = new object[] { new { transferLineId = tileLine, quantity = 6m }, new { transferLineId = tvLine, quantity = 1m, serialNos = new[] { "TV1" } } } };
        var rcv = await blrStore.PostAsync($"{co.Base}/stock-transfers/{id}/receive", body, key);
        rcv.EnsureOk();
        Assert.Equal("InTransit", S(rcv.Body!, "status"));
        var replay = await blrStore.PostAsync($"{co.Base}/stock-transfers/{id}/receive", body, key); // a retry does not receive twice
        replay.EnsureOk();
        Assert.Single(replay.Body!["receipts"]!.AsArray());
        Assert.Equal((6m, 600m), await StockAsync(co, item, blrWh));
        Assert.Equal(5600m, await BalanceAsync(co, "1140"));
        Assert.Equal(5400m, await BalanceAsync(co, "1145"));
        Assert.Equal(5400m, D((await co.Admin.GetAsync($"{co.Base}/inventory/in-transit")).Body!, "totalValue"));

        // The shortage (4 tiles and TV2) is written off by an approver, not by the person who dispatched it.
        var (storeApprover, _) = await co.UserAsync("Storekeeper", "Approver");
        var t2 = await storeApprover.PostAsync($"{co.Base}/stock-transfers", new { fromWarehouseId = blrWh, toWarehouseId = c.Main, transferDate = "2026-05-04", mode = "TwoStep",
            lines = new[] { new { itemId = Id(item), quantity = 1m } } });
        t2.EnsureStatus(HttpStatusCode.Created);
        (await storeApprover.PostAsync($"{co.Base}/stock-transfers/{Id(t2.Body!)}/post")).EnsureOk();
        var self = await storeApprover.PostAsync($"{co.Base}/stock-transfers/{Id(t2.Body!)}/write-off-shortage", new { date = "2026-05-06", reason = "lost" });
        Assert.Equal(HttpStatusCode.Forbidden, self.Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await c.Store.PostAsync($"{co.Base}/stock-transfers/{id}/write-off-shortage", new { date = "2026-05-06", reason = "lost" })).Status);
        var wo = await c.Approver.PostAsync($"{co.Base}/stock-transfers/{id}/write-off-shortage", new { date = "2026-05-06", reason = "broken in transit" });
        wo.EnsureOk();
        Assert.Equal("Received", S(wo.Body!, "status"));
        Assert.Equal(5400m, D(wo.Body!, "shortageValue"));
        Assert.Equal(5400m, await BalanceAsync(co, "5110"));
        Assert.Equal(100m, await BalanceAsync(co, "1145")); // only the second transfer (1 tile) is still in transit
        var tv2 = Assert.Single((await c.Store.GetAsync($"{co.Base}/serial-numbers/history?serialNo=TV2")).Body!.AsArray())!;
        Assert.Equal("Out", S(tv2["serial"]!, "status"));
        Assert.Equal("stock_transfer.state", (await blrStore.PostAsync($"{co.Base}/stock-transfers/{id}/receive", body)).Code);

        // Cancel the second transfer while in transit: the stock goes back and goods in transit is cleared.
        (await c.Approver.PostAsync($"{co.Base}/stock-transfers/{Id(t2.Body!)}/cancel", new { reason = "not needed" })).EnsureOk();
        Assert.Equal((6m, 600m), await StockAsync(co, item, blrWh));
        Assert.Equal(0m, await BalanceAsync(co, "1145"));

        // Cancelling the first transfer reverses the receipt, the dispatch and the write-off.
        (await c.Approver.PostAsync($"{co.Base}/stock-transfers/{id}/cancel", new { reason = "test reversal" })).EnsureOk();
        Assert.Equal((10m, 1000m), await StockAsync(co, item, c.Main));
        Assert.Equal((0m, 0m), await StockAsync(co, item, blrWh));
        Assert.Equal(11000m, await BalanceAsync(co, "1140"));
        Assert.Equal(0m, await BalanceAsync(co, "1145"));
        Assert.Equal(0m, await BalanceAsync(co, "5110"));
        Assert.Equal(2, (await c.Store.GetAsync($"{co.Base}/serial-numbers?itemId={Id(tv)}&status=InStock&warehouseId={c.Main}")).Body!["items"]!.AsArray().Count);
        Assert.True(await ReconciledAsync(co));

        // Goods in transit cannot be used in a manual journal.
        var manual = await co.CreateAsync(co.Admin, "2026-05-10", [new("1145", 10, 0), new("3100", 0, 10)]);
        Assert.NotEqual(HttpStatusCode.Created, manual.Status);
    }

    [PgFact]
    public async Task Two_step_receipt_is_refused_for_users_outside_both_branches()
    {
        var c = await SetupAsync();
        var co = c.Co;
        var (blr, blrWh) = await BranchWarehouseAsync(c, "BLR");
        var (hyd, _) = await BranchWarehouseAsync(c, "HYD");
        var outsider = await BranchUserAsync(co, "Storekeeper", hyd);
        var item = await ItemAsync(c, "PIPE");
        await OpeningAsync(c, c.Main, item, 5m, 20m);
        var t = await c.Store.PostAsync($"{co.Base}/stock-transfers", new { fromWarehouseId = c.Main, toWarehouseId = blrWh, transferDate = "2026-05-01", mode = "TwoStep",
            lines = new[] { new { itemId = Id(item), quantity = 5m } } });
        var posted = await c.Store.PostAsync($"{co.Base}/stock-transfers/{Id(t.Body!)}/post");
        posted.EnsureOk();
        var r = await outsider.PostAsync($"{co.Base}/stock-transfers/{Id(t.Body!)}/receive", new { receiptDate = "2026-05-02",
            lines = new[] { new { transferLineId = Id(posted.Body!["lines"]![0]!), quantity = 5m } } });
        Assert.True(r.Status is HttpStatusCode.NotFound or HttpStatusCode.Forbidden);
        var blrStore = await BranchUserAsync(co, "Storekeeper", blr);
        var ok = await blrStore.PostAsync($"{co.Base}/stock-transfers/{Id(t.Body!)}/receive", new { receiptDate = "2026-05-02",
            lines = new[] { new { transferLineId = Id(posted.Body!["lines"]![0]!), quantity = 5m } } });
        ok.EnsureOk();
        Assert.Equal("Received", S(ok.Body!, "status"));
        Assert.Equal(0m, await BalanceAsync(co, "1145"));
        Assert.Equal((5m, 100m), await StockAsync(co, item, blrWh));
    }

    // ───────────────────────────── Hard reservations ─────────────────────────────

    [PgFact]
    public async Task Hard_reservations_hold_stock_for_approved_orders_and_refuse_dispatch_that_eats_them()
    {
        var c = await SetupAsync(hardReservations: true);
        var co = c.Co;
        var item = await ItemAsync(c, "LAMP");
        await OpeningAsync(c, c.Main, item, 10m, 50m);
        var customer = await co.CustomerAsync();

        var a = await ApprovedOrderAsync(c, customer, item, 6m);
        Assert.Equal(6m, D(a["lines"]![0]!, "reservedQuantity"));
        var b = await ApprovedOrderAsync(c, customer, item, 6m);
        Assert.Equal(4m, D(b["lines"]![0]!, "reservedQuantity")); // only 4 left unreserved
        var avail = (await c.Sales.GetAsync($"{co.Base}/inventory/availability")).Body!.AsArray().Single(r => S(r!, "itemCode") == "LAMP")!;
        Assert.Equal(10m, D(avail, "reserved"));

        // Order B may take only what A has not reserved.
        Assert.Equal("delivery.reserved", (await DispatchAsync(c, b, 5m, "2026-05-20", c.Main)).Code);
        (await DispatchAsync(c, b, 4m, "2026-05-20", c.Main)).EnsureOk();
        Assert.Equal(0m, D((await c.Sales.GetAsync($"{co.Base}/sales-orders/{Id(b)}")).Body!["lines"]![0]!, "reservedQuantity"));
        // A dispatches against its own reservation, which is released as it goes.
        (await DispatchAsync(c, a, 2m, "2026-05-21", c.Main)).EnsureOk();
        Assert.Equal(4m, D((await c.Sales.GetAsync($"{co.Base}/sales-orders/{Id(a)}")).Body!["lines"]![0]!, "reservedQuantity"));

        // New stock arrives: B can reserve its remaining 2 now; closing A releases its 4.
        await OpeningAsync(c, c.Main, item, 2m, 50m);
        var res = await c.Approver.PostAsync($"{co.Base}/sales-orders/{Id(b)}/reserve-stock");
        res.EnsureOk();
        Assert.Equal(2m, D(res.Body!["lines"]![0]!, "reservedQuantity"));
        Assert.Equal(HttpStatusCode.Forbidden, (await c.Store.PostAsync($"{co.Base}/sales-orders/{Id(b)}/reserve-stock")).Status);
        var closed = await c.Approver.PostAsync($"{co.Base}/sales-orders/{Id(a)}/cancel");
        closed.EnsureOk();
        Assert.Equal("Closed", S(closed.Body!, "status"));
        Assert.Equal(0m, D(closed.Body!["lines"]![0]!, "reservedQuantity"));

        // Concurrent dispatches against the same stock: at most the free quantity goes out.
        var c1 = await ApprovedOrderAsync(c, customer, item, 4m);
        Assert.Equal(4m, D(c1["lines"]![0]!, "reservedQuantity")); // 6 on hand − B's 2
        var d1 = await DeliveryAsync(c, b, 2m, "2026-05-22", c.Main);
        var d2 = await DeliveryAsync(c, c1, 4m, "2026-05-22", c.Main);
        var results = await Task.WhenAll(
            c.Dispatcher.PostAsync($"{co.Base}/deliveries/{Id(d1.Body!)}/dispatch"),
            c.Dispatcher.PostAsync($"{co.Base}/deliveries/{Id(d2.Body!)}/dispatch"));
        Assert.All(results, r => r.EnsureOk());
        Assert.Equal((0m, 0m), await StockAsync(co, item, c.Main));

        // Switching the setting off clears all reservations (report-only availability again).
        var company = (await co.Admin.GetAsync(co.Base)).Body!;
        (await co.Admin.PutAsync(co.Base, new { name = S(company, "name"), requireJournalApproval = false, hardStockReservations = false })).EnsureOk();
        var off = await ApprovedOrderAsync(c, customer, item, 1m);
        Assert.Equal(0m, D(off["lines"]![0]!, "reservedQuantity"));
        Assert.Equal("reservation.disabled", (await c.Approver.PostAsync($"{co.Base}/sales-orders/{Id(off)}/reserve-stock")).Code);
    }

    [PgFact]
    public async Task Without_hard_reservations_dispatch_is_first_come_first_served()
    {
        var c = await SetupAsync();
        var co = c.Co;
        var item = await ItemAsync(c, "FAN");
        await OpeningAsync(c, c.Main, item, 5m, 50m);
        var customer = await co.CustomerAsync();
        var a = await ApprovedOrderAsync(c, customer, item, 5m);
        Assert.Equal(0m, D(a["lines"]![0]!, "reservedQuantity"));
        var b = await ApprovedOrderAsync(c, customer, item, 5m);
        (await DispatchAsync(c, b, 5m, "2026-05-20", c.Main)).EnsureOk();
        Assert.Equal("stock.insufficient", (await DispatchAsync(c, a, 1m, "2026-05-20", c.Main)).Code);
    }

    // ───────────────────────────── Landed cost ─────────────────────────────

    [PgFact]
    public async Task Landed_cost_capitalises_the_on_hand_share_expenses_the_issued_share_and_reverses()
    {
        var c = await SetupAsync(adjustmentApproval: true);
        var co = c.Co;
        var a = await ItemAsync(c, "LC-A");
        var b = await ItemAsync(c, "LC-B");
        var supplier = await co.SupplierAsync();
        var g1 = await PostedGrnAsync(c, await ApprovedPoAsync(c, supplier, (a, 10m, "NOS", 100m)), "2026-05-05", c.Main, (0, 10m, null));
        var g2 = await PostedGrnAsync(c, await ApprovedPoAsync(c, supplier, (b, 5m, "NOS", 400m)), "2026-05-06", c.Main, (0, 5m, null));

        // 4 of A are sold before the freight bill is booked.
        var order = await ApprovedOrderAsync(c, await co.CustomerAsync(), a, 4m);
        (await DispatchAsync(c, order, 4m, "2026-05-07", c.Main)).EnsureOk();
        Assert.Equal(400m, await BalanceAsync(co, "5100"));

        // The freight forwarder's bill is booked to landed-cost clearing.
        var forwarder = await co.SupplierAsync(code: "FWD");
        var bill = await c.Accountant.PostAsync($"{co.Base}/supplier-invoices", new { branchId = co.HeadOffice, supplierId = forwarder, supplierInvoiceNumber = "FR-1",
            invoiceDate = "2026-05-08", postingDate = "2026-05-08", lines = new[] { new { accountId = co.Accounts["1146"], description = "Freight", quantity = 1m, rate = 300m, gstRate = 0m } } });
        bill.EnsureStatus(HttpStatusCode.Created);
        var billPosted = await c.Accountant.PostAsync($"{co.Base}/supplier-invoices/{Id(bill.Body!)}/post");
        billPosted.EnsureOk();
        Assert.Equal(300m, await BalanceAsync(co, "1146"));

        object Body(decimal amount, string basis = "Value", Guid? invoice = null) => new
        {
            branchId = co.HeadOffice, voucherDate = "2026-05-10", basis, supplierInvoiceId = invoice,
            charges = new[] { new { kind = "Freight", description = "Freight", amount } }, goodsReceiptIds = new[] { Id(g1), Id(g2) },
        };
        var tooMuch = await c.Store.PostAsync($"{co.Base}/landed-costs", Body(301m, invoice: Id(bill.Body!)));
        Assert.Equal("landed_cost.over_invoice", tooMuch.Code);
        Assert.Equal(HttpStatusCode.Forbidden, (await c.Sales.PostAsync($"{co.Base}/landed-costs", Body(300m))).Status);

        var key = new Dictionary<string, string> { ["Idempotency-Key"] = "lc-" + Guid.NewGuid() };
        var draft = await c.Store.PostAsync($"{co.Base}/landed-costs", Body(300m, invoice: Id(bill.Body!)), key);
        draft.EnsureStatus(HttpStatusCode.Created);
        var replay = await c.Store.PostAsync($"{co.Base}/landed-costs", Body(300m, invoice: Id(bill.Body!)), key);
        Assert.Equal(Id(draft.Body!), Id(replay.Body!));
        Assert.True(draft.Body!["allocationsArePreview"]!.GetValue<bool>());
        var id = Id(draft.Body!);

        // Maker-checker: the storekeeper who drafted it cannot post; the approver posts it.
        Assert.Equal(HttpStatusCode.Forbidden, (await c.Store.PostAsync($"{co.Base}/landed-costs/{id}/post")).Status);
        var posted = await c.Approver.PostAsync($"{co.Base}/landed-costs/{id}/post");
        posted.EnsureOk();
        var v = posted.Body!;
        Assert.Equal("Posted", S(v, "status"));
        // By value: A 1,000 / B 2,000 → A 100, B 200. A has 6 of 10 on hand → 60 capitalised, 40 expensed. B all on hand → 200.
        var allocA = v["allocations"]!.AsArray().Single(x => S(x!, "itemCode") == "LC-A")!;
        var allocB = v["allocations"]!.AsArray().Single(x => S(x!, "itemCode") == "LC-B")!;
        Assert.Equal(100m, D(allocA, "amount"));
        Assert.Equal(60m, D(allocA, "capitalisedAmount"));
        Assert.Equal(40m, D(allocA, "expensedAmount"));
        Assert.Equal(200m, D(allocB, "capitalisedAmount"));
        Assert.Equal(260m, D(v, "capitalisedAmount"));
        Assert.Equal(40m, D(v, "expensedAmount"));
        Assert.Equal((6m, 660m), await StockAsync(co, a, c.Main));
        Assert.Equal((5m, 2200m), await StockAsync(co, b, c.Main));
        Assert.Equal(440m, await BalanceAsync(co, "5100"));
        Assert.Equal(0m, await BalanceAsync(co, "1146"));
        Assert.True(await ReconciledAsync(co));

        // The bill is fully used; a second voucher against it is refused. The GRN cannot be cancelled while the voucher stands.
        Assert.Equal("landed_cost.over_invoice", (await c.Store.PostAsync($"{co.Base}/landed-costs", Body(1m, invoice: Id(bill.Body!)))).Code);
        Assert.Equal("grn.landed_cost", (await c.Approver.PostAsync($"{co.Base}/goods-receipts/{Id(g2)}/cancel", new { reason = "x" })).Code);

        // Reversal (needs a reason) takes the values back out while nothing has moved since.
        Assert.Equal("landed_cost.reason_required", (await c.Approver.PostAsync($"{co.Base}/landed-costs/{id}/cancel", new { })).Code);
        var cancelled = await c.Approver.PostAsync($"{co.Base}/landed-costs/{id}/cancel", new { reason = "wrong bill", reversalDate = "2026-05-12" });
        cancelled.EnsureOk();
        Assert.Equal("Cancelled", S(cancelled.Body!, "status"));
        Assert.Equal((6m, 600m), await StockAsync(co, a, c.Main));
        Assert.Equal((5m, 2000m), await StockAsync(co, b, c.Main));
        Assert.Equal(400m, await BalanceAsync(co, "5100"));
        Assert.Equal(300m, await BalanceAsync(co, "1146"));
        Assert.True(await ReconciledAsync(co));

        // Booked again (the bill is free again after the reversal); the next sale of A carries the landed cost: 1 at 110.
        var again = await c.Store.PostAsync($"{co.Base}/landed-costs", Body(300m, invoice: Id(bill.Body!)));
        again.EnsureStatus(HttpStatusCode.Created);
        (await c.Approver.PostAsync($"{co.Base}/landed-costs/{Id(again.Body!)}/post")).EnsureOk();
        Assert.Equal((6m, 660m), await StockAsync(co, a, c.Main));
        var order2 = await ApprovedOrderAsync(c, await co.CustomerAsync(), a, 1m);
        var d = await DispatchAsync(c, order2, 1m, "2026-05-13", c.Main);
        d.EnsureOk();
        Assert.Equal(110m, D(d.Body!["lines"]![0]!, "costValue"));

        // Once the stock has moved the reversal is refused (the exact value is no longer all there); the GRN stays locked too.
        Assert.Equal("landed_cost.stock_moved", (await c.Approver.PostAsync($"{co.Base}/landed-costs/{Id(again.Body!)}/cancel", new { reason = "late" })).Code);
        Assert.True(await ReconciledAsync(co));

        // Posted vouchers are immutable in the database.
        await using var conn = new NpgsqlConnection(fx.ConnectionString);
        await conn.OpenAsync();
        await using var upd = new NpgsqlCommand("UPDATE landed_cost_allocations SET amount = 1 WHERE voucher_id = @id", conn);
        upd.Parameters.AddWithValue("id", id);
        await Assert.ThrowsAsync<PostgresException>(() => upd.ExecuteNonQueryAsync());
    }

    [PgFact]
    public async Task Landed_cost_by_quantity_under_fifo_raises_the_receipt_layer()
    {
        var c = await SetupAsync(valuation: "Fifo");
        var co = c.Co;
        var a = await ItemAsync(c, "FQ-A");
        var b = await ItemAsync(c, "FQ-B");
        var supplier = await co.SupplierAsync();
        var g = await PostedGrnAsync(c, await ApprovedPoAsync(c, supplier, (a, 10m, "NOS", 100m), (b, 5m, "NOS", 400m)), "2026-05-05", c.Main, (0, 10m, null), (1, 5m, null));

        var r = await c.Store.PostAsync($"{co.Base}/landed-costs", new
        {
            branchId = co.HeadOffice, voucherDate = "2026-05-10", basis = "Value",
            charges = new[] { new { kind = "Duty", description = "Customs duty", amount = 25m } },
            goodsReceiptIds = new[] { Id(g) },
        });
        r.EnsureStatus(HttpStatusCode.Created);
        Assert.Equal(25m, D(r.Body!, "totalAmount"));
        // Drafts can be edited until posted.
        var upd = await c.Store.PutAsync($"{co.Base}/landed-costs/{Id(r.Body!)}", new
        {
            branchId = co.HeadOffice, voucherDate = "2026-05-10", basis = "Quantity",
            charges = new[] { new { kind = "Duty", description = "Customs duty", amount = 150m }, new { kind = "Insurance", description = "Transit insurance", amount = 0.01m } },
            goodsReceiptIds = new[] { Id(g) },
        });
        upd.EnsureOk();
        Assert.Equal(150.01m, D(upd.Body!, "totalAmount"));
        // Store has inventory.adjust only; approval is off so the approver still posts (inventory.approve).
        Assert.Equal(HttpStatusCode.Forbidden, (await c.Store.PostAsync($"{co.Base}/landed-costs/{Id(r.Body!)}/post")).Status);
        var p = await c.Approver.PostAsync($"{co.Base}/landed-costs/{Id(r.Body!)}/post");
        p.EnsureOk();
        // 150.01 over 10 : 5 units → 100.01 (largest remainder) and 50.00.
        var allocs = p.Body!["allocations"]!.AsArray();
        Assert.Equal(100.01m, D(allocs.Single(x => S(x!, "itemCode") == "FQ-A")!, "amount"));
        Assert.Equal(50m, D(allocs.Single(x => S(x!, "itemCode") == "FQ-B")!, "amount"));
        Assert.Equal((10m, 1100.01m), await StockAsync(co, a, c.Main));
        Assert.Equal(1100.01m + 2050m, await BalanceAsync(co, "1140"));
        Assert.Equal(-150.01m, await BalanceAsync(co, "1146"));
        Assert.True(await ReconciledAsync(co));

        // The raised layer is what the next FIFO issue takes.
        var order = await ApprovedOrderAsync(c, await co.CustomerAsync(), a, 10m);
        var d = await DispatchAsync(c, order, 10m, "2026-05-11", c.Main);
        d.EnsureOk();
        Assert.Equal(1100.01m, D(d.Body!["lines"]![0]!, "costValue"));
    }

    // Purchase returns (supplier debit notes, built alongside) on items using the Phase 9 inventory features.
    private async Task<JsonNode> PostedBillAsync(Ctx c, Guid supplier, JsonNode grn, params (int Line, decimal Qty, decimal Rate)[] lines)
    {
        var co = c.Co;
        var inv = await c.Accountant.PostAsync($"{co.Base}/supplier-invoices", new { branchId = co.HeadOffice, supplierId = supplier,
            supplierInvoiceNumber = "SB-" + Guid.NewGuid().ToString("N")[..6], invoiceDate = "2026-05-06", postingDate = "2026-05-06",
            lines = lines.Select(l => new { goodsReceiptLineId = Id(grn["lines"]![l.Line]!), quantity = l.Qty, rate = l.Rate, gstRate = 18m }).ToArray() });
        inv.EnsureStatus(HttpStatusCode.Created);
        var posted = await c.Accountant.PostAsync($"{co.Base}/supplier-invoices/{Id(inv.Body!)}/post");
        posted.EnsureOk();
        return posted.Body!;
    }

    private static Task<ApiResult> ReturnNoteAsync(Ctx c, JsonNode bill, decimal qty, decimal rate, string[]? serials = null) =>
        c.Accountant.PostAsync($"{c.Co.Base}/supplier-debit-notes", new
        {
            supplierInvoiceId = Id(bill), noteDate = "2026-05-20", reason = "PurchaseReturn", reasonText = "Returned",
            lines = new[] { new { supplierInvoiceLineId = Id(bill["lines"]![0]!), quantity = qty, rate, serialNos = serials } },
        });

    private static async Task<ApiResult> PostNoteAsync(Ctx c, JsonNode note)
    {
        var sub = await c.Accountant.PostAsync($"{c.Co.Base}/supplier-debit-notes/{Id(note)}/submit");
        if (sub.Body is null || sub.Body["status"]?.GetValue<string>() != "PendingApproval") return sub;
        return await c.Approver.PostAsync($"{c.Co.Base}/supplier-debit-notes/{Id(note)}/approve");
    }

    [PgFact]
    public async Task Purchase_returns_convert_order_units_and_send_back_the_named_serials()
    {
        var c = await SetupAsync();
        var co = c.Co;
        var supplier = await co.SupplierAsync();

        // Bought and billed in boxes of 12: returning 1 box takes 12 NOS out at their cost.
        var screw = await ItemAsync(c, "SCREWR", altUnits: [new { unitId = await UnitAsync(co, "BOX"), factor = 12m }]);
        var po = await ApprovedPoAsync(c, supplier, (screw, 2m, "BOX", 600m));
        var grn = await PostedGrnAsync(c, po, "2026-05-05", c.Main, (0, 2m, null));
        var bill = await PostedBillAsync(c, supplier, grn, (0, 2m, 600m));
        Assert.Equal((24m, 1200m), await StockAsync(co, screw, c.Main));
        Assert.Equal("debit_note.over_debit", (await ReturnNoteAsync(c, bill, 3m, 600m)).Code);
        var note = await ReturnNoteAsync(c, bill, 1m, 600m);
        note.EnsureStatus(HttpStatusCode.Created);
        var posted = await PostNoteAsync(c, note.Body!);
        posted.EnsureOk();
        Assert.Equal("Posted", S(posted.Body!, "status"));
        Assert.Equal((12m, 600m), await StockAsync(co, screw, c.Main));
        Assert.Equal(600m, await BalanceAsync(co, "1140"));
        Assert.True(await ReconciledAsync(co));

        // Serial-tracked: the return must name in-stock serials, which then leave stock; cancelling brings them back.
        var phone = await ItemAsync(c, "PHONER", serial: true);
        var po2 = await ApprovedPoAsync(c, supplier, (phone, 3m, "NOS", 1000m));
        var grn2 = await PostedGrnAsync(c, po2, "2026-05-05", c.Main, (0, 3m, ["R1", "R2", "R3"]));
        var bill2 = await PostedBillAsync(c, supplier, grn2, (0, 3m, 1000m));
        Assert.Equal("serial.not_tracked", (await ReturnNoteAsync(c, bill, 1m, 600m, ["X"])).Code);
        Assert.Equal("serial.count", (await ReturnNoteAsync(c, bill2, 1m, 1000m)).Code);
        Assert.Equal("serial.count", (await ReturnNoteAsync(c, bill2, 1m, 1000m, ["R1", "R3"])).Code);
        Assert.Equal("serial.not_in_stock", (await PostNoteAsync(c, (await ReturnNoteAsync(c, bill2, 1m, 1000m, ["NOPE"])).Body!)).Code);
        var withSerial = await ReturnNoteAsync(c, bill2, 1m, 1000m, ["r2"]);
        withSerial.EnsureStatus(HttpStatusCode.Created);
        Assert.Equal(["R2"], withSerial.Body!["lines"]![0]!["serialNos"]!.AsArray().Select(x => x!.GetValue<string>()).ToArray());
        var p2 = await PostNoteAsync(c, withSerial.Body!);
        p2.EnsureOk();
        Assert.Equal("Posted", S(p2.Body!, "status"));
        async Task<string[]> InStock() => (await c.Store.GetAsync($"{co.Base}/serial-numbers?itemId={Id(phone)}&status=InStock")).Body!["items"]!.AsArray()
            .Select(x => S(x!, "serialNo")).OrderBy(x => x).ToArray();
        Assert.Equal(["R1", "R3"], await InStock());
        Assert.Equal((2m, 2000m), await StockAsync(co, phone, c.Main));

        var cancel = await c.Approver.PostAsync($"{co.Base}/supplier-debit-notes/{Id(withSerial.Body!)}/cancel", new { reason = "Supplier refused the return" });
        cancel.EnsureOk();
        Assert.Equal(["R1", "R2", "R3"], await InStock());
        Assert.Equal((3m, 3000m), await StockAsync(co, phone, c.Main));
        Assert.True(await ReconciledAsync(co));
    }
}
