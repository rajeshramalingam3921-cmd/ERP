using System.Net;
using System.Text.Json.Nodes;
using Npgsql;

namespace Rajex.Tests.Integration;

/// <summary>Enterprise upgrade, Phase 4: shop floor, quality and maintenance.</summary>
[Collection("api")]
public class EnterpriseP4Tests(ApiFixture fx)
{
    private static Guid Id(JsonNode n) => n["id"]!.GetValue<Guid>();
    private static decimal D(JsonNode n, string p) => n[p]!.GetValue<decimal>();
    private static string S(JsonNode n, string p) => n[p]!.GetValue<string>();
    private static JsonNode Ok(ApiResult r) { r.EnsureOk(); return r.Body!; }
    private static JsonNode Created(ApiResult r) { r.EnsureStatus(HttpStatusCode.Created); return r.Body!; }

    /// <summary>A company with a raw material in stock, a BOM for one finished item and a released production order for 10.</summary>
    private async Task<(CompanyCtx Co, Guid Bom, Guid Order, Guid Fg)> ReleasedOrderAsync()
    {
        var co = await fx.NewCompanyAsync(requireApproval: false);
        var company = Ok(await co.Admin.GetAsync(co.Base));
        Ok(await co.Admin.PutAsync(co.Base, new { name = S(company, "name"), stateCode = "33", requireJournalApproval = false,
            inventoryValuationMethod = "WeightedAverage", requireStockAdjustmentApproval = false }));
        var nos = Id(Ok(await co.Admin.GetAsync($"{co.Base}/units")).AsArray().Single(u => S(u!, "code") == "NOS")!);
        var wh = Id(Ok(await co.Admin.GetAsync($"{co.Base}/warehouses")).AsArray().Single(w => S(w!, "code") == "MAIN")!);
        var rm = Id(Created(await co.Admin.PostAsync($"{co.Base}/items", new { code = "RM", name = "Sheet", unitId = nos, type = "Stock", hsnCode = "7208", gstRate = 18m })));
        var fg = Id(Created(await co.Admin.PostAsync($"{co.Base}/items", new { code = "FG", name = "Box", unitId = nos, type = "Stock", hsnCode = "8538", gstRate = 18m, salesRate = 100m })));
        var adj = Created(await co.Admin.PostAsync($"{co.Base}/stock-adjustments", new { warehouseId = wh, kind = "Opening", adjustmentDate = "2026-05-01", reason = "opening",
            lines = new[] { new { itemId = rm, quantity = 100m, unitCost = 10m } } }));
        Ok(await co.Admin.PostAsync($"{co.Base}/stock-adjustments/{Id(adj)}/submit"));
        var bom = Ok(await co.Admin.PostAsync($"{co.Base}/manufacturing/boms", new { code = "BOM-FG", name = "Box BOM", finishedItemId = fg, outputQuantity = 1m,
            isActive = true, lines = new[] { new { componentItemId = rm, quantity = 2m, scrapPercent = 0m } } }));
        var mo = Created(await co.Admin.PostAsync($"{co.Base}/manufacturing/orders", new { branchId = co.HeadOffice, bomId = Id(bom), sourceWarehouseId = wh,
            targetWarehouseId = wh, orderDate = "2026-05-10", plannedQuantity = 10m }));
        Ok(await co.Admin.PostAsync($"{co.Base}/manufacturing/orders/{Id(mo)}/release"));
        return (co, Id(bom), Id(mo), fg);
    }

    [Fact]
    public async Task Confirmations_drive_the_order_variance_and_the_work_centre_performance()
    {
        var (co, bom, order, _) = await ReleasedOrderAsync();
        var prod = (await co.UserAsync("Production")).Api;
        var viewer = (await co.UserAsync("Viewer")).Api;
        var m = $"{co.Base}/manufacturing";

        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.PostAsync($"{m}/work-centres", new { code = "X", name = "X", costRatePerHour = 1m, capacityHoursPerDay = 8m })).Status);
        Assert.Equal("work_centre.capacity", (await prod.PostAsync($"{m}/work-centres", new { code = "CUT", name = "Laser", costRatePerHour = 600m, capacityHoursPerDay = 25m })).Code);
        var cut = Id(Ok(await prod.PostAsync($"{m}/work-centres", new { code = "CUT", name = "Laser cutter", costRatePerHour = 600m, capacityHoursPerDay = 8m })));
        var asm = Id(Ok(await prod.PostAsync($"{m}/work-centres", new { code = "ASM", name = "Assembly bench", costRatePerHour = 300m, capacityHoursPerDay = 8m })));
        Assert.Equal("work_centre.duplicate_code", (await prod.PostAsync($"{m}/work-centres", new { code = "cut", name = "Again", costRatePerHour = 1m, capacityHoursPerDay = 8m })).Code);

        // Routing: cut 6 min each (+10 setup), assemble 12 min each.
        Assert.Equal("routing.duplicate_sequence", (await prod.PutAsync($"{m}/boms/{bom}/routing", new { operations = new[] {
            new { sequence = 10, workCentreId = cut, description = "Cut", setupMinutes = 10m, runMinutesPerUnit = 6m },
            new { sequence = 10, workCentreId = asm, description = "Assemble", setupMinutes = 0m, runMinutesPerUnit = 12m } } })).Code);
        var routing = Ok(await prod.PutAsync($"{m}/boms/{bom}/routing", new { operations = new[] {
            new { sequence = 10, workCentreId = cut, description = "Cut", setupMinutes = 10m, runMinutesPerUnit = 6m },
            new { sequence = 20, workCentreId = asm, description = "Assemble", setupMinutes = 0m, runMinutesPerUnit = 12m } } }));
        Assert.Equal(18m, D(routing, "standardMinutesPerUnit"));
        var ops = routing["operations"]!.AsArray();
        Guid Op(int seq) => Id(ops.Single(o => o!["sequence"]!.GetValue<int>() == seq)!);

        // Cut: 10 good + 1 scrap in 70 run + 12 setup, 30 min breakdown. Assembly: 9 good in 120 run, 1 rework.
        Assert.Equal("confirmation.downtime_reason", (await prod.PostAsync($"{m}/orders/{order}/confirmations", new { routingOperationId = Op(10),
            confirmationDate = "2026-05-11", goodQuantity = 10m, scrapQuantity = 1m, reworkQuantity = 0m, setupMinutes = 12m, runMinutes = 70m, downtimeMinutes = 30m })).Code);
        Assert.Equal("confirmation.work_centre", (await prod.PostAsync($"{m}/orders/{order}/confirmations", new { routingOperationId = Op(10), workCentreId = asm,
            confirmationDate = "2026-05-11", goodQuantity = 1m, scrapQuantity = 0m, reworkQuantity = 0m, setupMinutes = 0m, runMinutes = 0m, downtimeMinutes = 0m })).Code);
        var cutBody = new { routingOperationId = Op(10), confirmationDate = "2026-05-11", shift = "A", @operator = "Ravi", goodQuantity = 10m, scrapQuantity = 1m,
            reworkQuantity = 0m, setupMinutes = 12m, runMinutes = 70m, downtimeMinutes = 30m, downtimeReason = "Breakdown" };
        var headers = new Dictionary<string, string> { ["Idempotency-Key"] = "conf-cut-1" };
        var first = await prod.SendAsync(HttpMethod.Post, $"{m}/orders/{order}/confirmations", cutBody, headers);
        first.EnsureStatus(HttpStatusCode.Created);
        var retry = await prod.SendAsync(HttpMethod.Post, $"{m}/orders/{order}/confirmations", cutBody, headers);
        Assert.Equal(Id(first.Body!), Id(retry.Body!));
        Created(await prod.PostAsync($"{m}/orders/{order}/confirmations", new { routingOperationId = Op(20), confirmationDate = "2026-05-12", goodQuantity = 9m,
            scrapQuantity = 0m, reworkQuantity = 1m, setupMinutes = 0m, runMinutes = 120m, downtimeMinutes = 0m }));
        var mistake = Created(await prod.PostAsync($"{m}/orders/{order}/confirmations", new { routingOperationId = Op(20), confirmationDate = "2026-05-12",
            goodQuantity = 50m, scrapQuantity = 0m, reworkQuantity = 0m, setupMinutes = 0m, runMinutes = 5m, downtimeMinutes = 0m }));
        Assert.Equal("validation", (await prod.PostAsync($"{m}/confirmations/{Id(mistake)}/cancel", new { reason = " " })).Code);
        Ok(await prod.PostAsync($"{m}/confirmations/{Id(mistake)}/cancel", new { reason = "typed 50 instead of 5" }));

        var v = Ok(await viewer.GetAsync($"{m}/orders/{order}/variance"));
        Assert.Equal(9m, D(v, "confirmedGood"));   // last operation's good output
        Assert.Equal(1m, D(v, "confirmedScrap"));
        Assert.Equal(1m, D(v, "confirmedRework"));
        Assert.Equal(10m, D(v, "scrapPercent"));    // 1 of 10
        var vCut = v["operations"]!.AsArray().Single(o => o!["sequence"]!.GetValue<int>() == 10)!;
        Assert.Equal(76m, D(vCut, "standardMinutes"));  // 10 setup + 6 × 11
        Assert.Equal(82m, D(vCut, "actualMinutes"));
        Assert.Equal(6m, D(vCut, "varianceMinutes"));
        Assert.Equal(760m, D(vCut, "standardCost"));    // 76 min × ₹600/h
        Assert.Equal(820m, D(vCut, "actualCost"));
        var vAsm = v["operations"]!.AsArray().Single(o => o!["sequence"]!.GetValue<int>() == 20)!;
        Assert.Equal(108m, D(vAsm, "standardMinutes")); // 12 × 9 (the cancelled one is ignored)
        Assert.Equal(120m, D(vAsm, "actualMinutes"));
        Assert.Equal(1420m, D(v, "actualConversionCost")); // 820 + 600
        Assert.Equal(20m, D(v["materials"]![0]!, "plannedQuantity"));

        var r = Ok(await viewer.GetAsync($"{m}/shop-floor?from=2026-05-11&to=2026-05-12"));
        Assert.Contains("No machines are connected", S(r, "dataSource"));
        var pc = r["workCentres"]!.AsArray().Single(w => S(w!, "code") == "CUT")!;
        Assert.Equal(960m, D(pc, "capacityMinutes"));       // 8 h × 60 × 2 days
        Assert.Equal(73.2m, D(pc, "availabilityPercent")); // 82 / 112
        Assert.Equal(94.3m, D(pc, "performancePercent"));  // 66 std run / 70
        Assert.Equal(90.9m, D(pc, "qualityPercent"));      // 10 / 11
        Assert.Equal(62.7m, D(pc, "oeePercent"));
        Assert.Equal("Breakdown", S(pc["downtime"]![0]!, "reason"));
        var pa = r["workCentres"]!.AsArray().Single(w => S(w!, "code") == "ASM")!;
        Assert.Equal(100m, D(pa, "availabilityPercent"));
        Assert.Equal(90m, D(pa, "performancePercent"));    // 108 / 120
        Assert.Equal(1, pa["confirmations"]!.GetValue<int>());

        await using var conn = new NpgsqlConnection(fx.ConnectionString);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand("UPDATE production_confirmations SET good_quantity = 99 WHERE id = @id", conn);
        cmd.Parameters.AddWithValue("id", Id(first.Body!));
        Assert.Contains("ledger_integrity", (await Assert.ThrowsAsync<PostgresException>(() => cmd.ExecuteNonQueryAsync())).MessageText);

        // Completed orders take no more confirmations.
        Ok(await co.Admin.PostAsync($"{m}/orders/{order}/issue", new { issueDate = "2026-05-12" }));
        Ok(await co.Admin.PostAsync($"{m}/orders/{order}/complete", new { completionDate = "2026-05-12", completedQuantity = 9m, scrapQuantity = 1m }));
        Assert.Equal("confirmation.order_status", (await prod.PostAsync($"{m}/orders/{order}/confirmations", new { workCentreId = asm, confirmationDate = "2026-05-12",
            goodQuantity = 1m, scrapQuantity = 0m, reworkQuantity = 0m, setupMinutes = 0m, runMinutes = 1m, downtimeMinutes = 0m })).Code);
    }

    [Fact]
    public async Task Incoming_inspection_decision_ncr_with_capa_and_gauge_calibration()
    {
        var co = await fx.NewCompanyAsync(requireApproval: false);
        var qa = (await co.UserAsync("Quality")).Api;
        var viewer = (await co.UserAsync("Viewer")).Api;
        var q = $"{co.Base}/quality";
        var nos = Id(Ok(await co.Admin.GetAsync($"{co.Base}/units")).AsArray().Single(u => S(u!, "code") == "NOS")!);
        var item = Id(Created(await co.Admin.PostAsync($"{co.Base}/items", new { code = "BRG", name = "Bearing 6204", unitId = nos, type = "Stock", hsnCode = "8482", gstRate = 18m })));
        var supplier = await co.SupplierAsync(code: "BRGSUP", registered: true);
        var po = Created(await co.Admin.PostAsync($"{co.Base}/purchase-orders", new { branchId = co.HeadOffice, supplierId = supplier, orderDate = "2026-05-02",
            lines = new[] { new { itemId = item, description = "Bearing", accountId = co.Accounts["1140"], quantity = 100m, uom = "NOS", rate = 50m, gstRate = 18m } } }));
        var sub = Ok(await co.Admin.PostAsync($"{co.Base}/purchase-orders/{Id(po)}/submit"));
        if (S(sub, "status") == "PendingApproval") Ok(await (await co.UserAsync("Approver")).Api.PostAsync($"{co.Base}/purchase-orders/{Id(po)}/approve"));
        var poFull = Ok(await co.Admin.GetAsync($"{co.Base}/purchase-orders/{Id(po)}"));
        var wh = Id(Ok(await co.Admin.GetAsync($"{co.Base}/warehouses")).AsArray().Single(w => S(w!, "code") == "MAIN")!);
        var grn = Created(await co.Admin.PostAsync($"{co.Base}/goods-receipts", new { purchaseOrderId = Id(po), receiptDate = "2026-05-05", warehouseId = wh,
            lines = new[] { new { purchaseOrderLineId = Id(poFull["lines"]![0]!), quantity = 100m } } }));
        Ok(await co.Admin.PostAsync($"{co.Base}/goods-receipts/{Id(grn)}/post"));

        // Plan: bore diameter 19.99–20.01 mm and a visual pass/fail check.
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.PutAsync($"{q}/plans/{item}", new { characteristics = Array.Empty<object>() })).Status);
        Assert.Equal("inspection.limits", (await qa.PutAsync($"{q}/plans/{item}", new { characteristics = new[] {
            new { name = "Bore", kind = "Measured", lowerLimit = (decimal?)20.01m, upperLimit = (decimal?)19.99m, unit = "mm" } } })).Code);
        Ok(await qa.PutAsync($"{q}/plans/{item}", new { characteristics = new object[] {
            new { name = "Bore", kind = "Measured", lowerLimit = 19.99m, upperLimit = 20.01m, unit = "mm" }, new { name = "Visual", kind = "PassFail" } } }));

        object Lot(decimal qty) => new { origin = "Incoming", itemId = item, goodsReceiptId = Id(grn), quantity = qty, sampleSize = Math.Min(5m, qty), inspectionDate = "2026-05-06" };
        Assert.Equal("inspection.receipt_quantity", (await qa.PostAsync($"{q}/lots", Lot(101m))).Code);
        var lot = Created(await qa.PostAsync($"{q}/lots", Lot(100m)));
        Assert.Equal("inspection.receipt_quantity", (await qa.PostAsync($"{q}/lots", Lot(1m))).Code); // all 100 already in a lot
        Assert.StartsWith("QL/", S(lot, "number"));
        var chars = lot["characteristics"]!.AsArray();
        Assert.Equal(2, chars.Count);
        Guid C(string name) => Id(chars.Single(c => S(c!, "name") == name)!);

        Assert.Equal("inspection.pending", (await qa.PostAsync($"{q}/lots/{Id(lot)}/decision", new { acceptedQuantity = 100m, rejectedQuantity = 0m })).Code);
        var recorded = Ok(await qa.PutAsync($"{q}/lots/{Id(lot)}/results", new { results = new object[] {
            new { characteristicId = C("Bore"), measuredValue = 20.03m }, new { characteristicId = C("Visual"), passed = true } } }));
        Assert.Equal(1, recorded["failed"]!.GetValue<int>());
        Assert.Equal("inspection.deviation_note", (await qa.PostAsync($"{q}/lots/{Id(lot)}/decision", new { acceptedQuantity = 90m, rejectedQuantity = 10m })).Code);
        Assert.Equal("inspection.decision_quantity", (await qa.PostAsync($"{q}/lots/{Id(lot)}/decision", new { acceptedQuantity = 90m, rejectedQuantity = 5m, note = "x" })).Code);
        var decided = Ok(await qa.PostAsync($"{q}/lots/{Id(lot)}/decision", new { acceptedQuantity = 90m, rejectedQuantity = 10m, note = "90 re-measured in tolerance" }));
        Assert.Equal("PartiallyAccepted", S(decided, "status"));
        Assert.Equal("inspection.decided", (await qa.PutAsync($"{q}/lots/{Id(lot)}/results", new { results = Array.Empty<object>() })).Code);

        // NCR from the lot picks up the item and the supplier.
        var ncr = Created(await qa.PostAsync($"{q}/ncrs", new { inspectionLotId = Id(lot), quantity = 10m, reportedDate = "2026-05-06", title = "Oversize bore", severity = "Major" }));
        Assert.Equal("BRG", S(ncr, "itemCode"));
        Assert.Equal(supplier, ncr["supplierId"]!.GetValue<Guid>());
        var nid = Id(ncr);
        // The lot names its non-conformance with number and status, so that nobody has to open it to know which one it is.
        async Task<JsonNode> OnLot() => Assert.Single(Ok(await viewer.GetAsync($"{q}/lots/{Id(lot)}"))["nonConformances"]!.AsArray())!;
        var raised = await OnLot();
        Assert.Equal(nid, Id(raised));
        Assert.StartsWith("NCR/", S(raised, "number"));
        Assert.Equal(S(ncr, "number"), S(raised, "number"));
        Assert.Equal("Open", S(raised, "status"));
        Assert.Equal("ncr.root_cause", (await qa.PostAsync($"{q}/ncrs/{nid}/close", new { })).Code);
        Ok(await qa.PutAsync($"{q}/ncrs/{nid}", new { severity = "Major", disposition = "ReturnToSupplier", rootCause = "Supplier grinding wheel worn" }));
        Assert.Equal("ncr.no_corrective_action", (await qa.PostAsync($"{q}/ncrs/{nid}/close", new { })).Code);
        var withAction = Ok(await qa.PostAsync($"{q}/ncrs/{nid}/actions", new { kind = "Corrective", description = "Supplier to replace wheel and 100% check", owner = "Supplier QA", dueDate = "2026-01-01" }));
        Assert.True(withAction["actions"]![0]!["overdue"]!.GetValue<bool>());
        Assert.Equal("ncr.open_actions", (await qa.PostAsync($"{q}/ncrs/{nid}/close", new { })).Code);
        var aid = Id(withAction["actions"]![0]!);
        Ok(await qa.PostAsync($"{q}/ncrs/{nid}/actions/{aid}/complete", new { outcome = "New wheel fitted, certificate received" }));
        var closed = Ok(await qa.PostAsync($"{q}/ncrs/{nid}/close", new { note = "Verified on next lot" }));
        Assert.Equal("Closed", S(closed, "status"));
        Assert.Equal("Closed", S(await OnLot(), "status"));
        Assert.Equal("ncr.closed", (await qa.PostAsync($"{q}/ncrs/{nid}/actions", new { kind = "Preventive", description = "late" })).Code);

        // Gauges: new gauges are due until calibrated; a fail takes them out of calibration.
        var gauge = Ok(await qa.PostAsync($"{q}/gauges", new { code = "MIC-01", name = "Micrometer 0-25", intervalDays = 180 }));
        Assert.True(gauge["due"]!.GetValue<bool>());
        var passed = Ok(await qa.PostAsync($"{q}/gauges/{Id(gauge)}/calibrations", new { calibrationDate = DateTime.UtcNow.ToString("yyyy-MM-dd"), passed = true, certificateNo = "CAL-778" }));
        Assert.Equal("Active", S(passed, "status"));
        Assert.False(passed["due"]!.GetValue<bool>());
        var failed = Ok(await qa.PostAsync($"{q}/gauges/{Id(gauge)}/calibrations", new { calibrationDate = DateTime.UtcNow.ToString("yyyy-MM-dd"), passed = false }));
        Assert.Equal("OutOfCalibration", S(failed, "status"));
        Assert.True(failed["due"]!.GetValue<bool>());
        Assert.Equal(2, failed["history"]!.AsArray().Count);

        var summary = Ok(await viewer.GetAsync($"{q}/summary?from=2026-05-01&to=2026-05-31"));
        Assert.Equal(90m, D(summary, "acceptancePercent"));
        Assert.Equal(10m, D(summary["suppliers"]![0]!, "rejectPercent"));
        Assert.Equal(1, summary["suppliers"]![0]!["ncrs"]!.GetValue<int>());
        Assert.Equal(1, summary["gaugesDue"]!.GetValue<int>());

        await using var conn = new NpgsqlConnection(fx.ConnectionString);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand("UPDATE inspection_lots SET accepted_quantity = 100, rejected_quantity = 0 WHERE id = @id", conn);
        cmd.Parameters.AddWithValue("id", Id(lot));
        Assert.Contains("ledger_integrity", (await Assert.ThrowsAsync<PostgresException>(() => cmd.ExecuteNonQueryAsync())).MessageText);
    }

    [Fact]
    public async Task Preventive_plans_generate_work_orders_once_and_breakdowns_feed_mttr_and_mtbf()
    {
        // Due dates are worked out against today, so the company's first year is the one that holds today.
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var fyStart = new DateOnly(today.Month >= 4 ? today.Year : today.Year - 1, 4, 1);
        string Iso(DateOnly d) => d.ToString("yyyy-MM-dd");
        var co = await fx.NewCompanyAsync(requireApproval: false, fyStart: Iso(fyStart));
        var mnt = (await co.UserAsync("Maintenance")).Api;
        var viewer = (await co.UserAsync("Viewer")).Api;
        var p = $"{co.Base}/maintenance";

        object Eq(string code, string name) => new { code, name, branchId = co.HeadOffice, criticality = "High", location = "Bay 2" };
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.PostAsync($"{p}/equipment", Eq("PRESS", "Press"))).Status);
        var press = Id(Ok(await mnt.PostAsync($"{p}/equipment", Eq("PRESS", "Power press 100T"))));
        Assert.Equal("equipment.duplicate_code", (await mnt.PostAsync($"{p}/equipment", Eq("press", "Again"))).Code);

        Assert.Equal("plan.interval", (await mnt.PostAsync($"{p}/plans", new { equipmentId = press, name = "Lube", intervalDays = 0 })).Code);
        var lube = Ok(await mnt.PostAsync($"{p}/plans", new { equipmentId = press, name = "Lubrication", intervalDays = 30, tasks = "Grease slides", lastDoneDate = Iso(today.AddDays(-40)) }));
        Assert.True(lube["due"]!.GetValue<bool>());
        var hyd = Ok(await mnt.PostAsync($"{p}/plans", new { equipmentId = press, name = "Hydraulic oil", intervalDays = 90, lastDoneDate = Iso(today.AddDays(-10)) }));
        Assert.False(hyd["due"]!.GetValue<bool>());

        var gen = Ok(await mnt.PostAsync($"{p}/plans/generate"));
        Assert.Equal(1, gen["created"]!.GetValue<int>());
        var pm = gen["workOrders"]![0]!;
        Assert.StartsWith("MWO/", S(pm, "number"));
        Assert.Equal("Preventive", S(pm, "type"));
        Assert.Equal(Iso(today), S(pm, "plannedDate")); // overdue plans are planned for today
        Assert.Equal(0, Ok(await mnt.PostAsync($"{p}/plans/generate"))["created"]!.GetValue<int>()); // plan already has an open work order

        // Preventive work orders only come from plans; breakdowns need the stop time.
        Assert.Equal("work_order.preventive", (await mnt.PostAsync($"{p}/work-orders", new { equipmentId = press, type = "Preventive", priority = "Normal", description = "x", plannedDate = Iso(today) })).Code);
        Assert.Equal("work_order.breakdown_at", (await mnt.PostAsync($"{p}/work-orders", new { equipmentId = press, type = "Breakdown", priority = "Urgent", description = "Ram stuck", plannedDate = Iso(today) })).Code);
        var bdBody = new { equipmentId = press, type = "Breakdown", priority = "Urgent", description = "Ram stuck at bottom", plannedDate = Iso(today),
            breakdownAt = DateTimeOffset.UtcNow.AddHours(-3), assignedTo = "Ravi" };
        var key = Guid.NewGuid().ToString();
        var bd = await mnt.SendAsync(HttpMethod.Post, $"{p}/work-orders", bdBody, new Dictionary<string, string> { ["Idempotency-Key"] = key });
        bd.EnsureStatus(HttpStatusCode.Created);
        var again = await mnt.SendAsync(HttpMethod.Post, $"{p}/work-orders", bdBody, new Dictionary<string, string> { ["Idempotency-Key"] = key });
        Assert.Equal(Id(bd.Body!), Id(again.Body!));
        var bid = Id(bd.Body!);
        Assert.True(Ok(await viewer.GetAsync($"{p}/equipment"))[0]!["down"]!.GetValue<bool>());

        Ok(await mnt.PostAsync($"{p}/work-orders/{bid}/start"));
        Assert.Equal("work_order.downtime", (await mnt.PostAsync($"{p}/work-orders/{bid}/complete", new { completedDate = Iso(today), downtimeMinutes = 0m, labourHours = 2m, partsCost = 0m, workDone = "x" })).Code);
        var done = Ok(await mnt.PostAsync($"{p}/work-orders/{bid}/complete", new { completedDate = Iso(today), downtimeMinutes = 120m, labourHours = 2.5m, partsCost = 1850m, workDone = "Replaced relief valve" }));
        Assert.Equal("Completed", S(done, "status"));
        Assert.Equal("work_order.state", (await mnt.PostAsync($"{p}/work-orders/{bid}/cancel", new { reason = "late" })).Code);

        Ok(await mnt.PostAsync($"{p}/work-orders/{Id(pm)}/complete", new { completedDate = Iso(today), downtimeMinutes = 30m, labourHours = 1m, partsCost = 200m, workDone = "Greased" }));
        var plans = Ok(await viewer.GetAsync($"{p}/plans?equipmentId={press}")).AsArray();
        var lubeNow = plans.Single(x => S(x!, "name") == "Lubrication")!;
        Assert.Equal(Iso(today), S(lubeNow, "lastDoneDate"));
        Assert.False(lubeNow["due"]!.GetValue<bool>());

        var corrective = Id(Created(await mnt.PostAsync($"{p}/work-orders", new { equipmentId = press, type = "Corrective", priority = "Low", description = "Repaint guard", plannedDate = Iso(today) })));
        Assert.Equal("validation", (await mnt.PostAsync($"{p}/work-orders/{corrective}/cancel", new { reason = " " })).Code);
        Assert.Equal("Cancelled", S(Ok(await mnt.PostAsync($"{p}/work-orders/{corrective}/cancel", new { reason = "Done with the next shutdown" })), "status"));

        // 30 days = 720 h; one breakdown of 2 h: MTTR 2 h, MTBF 718 h; one preventive of two completed jobs.
        var report = Ok(await viewer.GetAsync($"{p}/report?from={Iso(today.AddDays(-29))}&to={Iso(today)}"));
        var row = report["equipment"]![0]!;
        Assert.Equal(1, row["breakdowns"]!.GetValue<int>());
        Assert.Equal(2m, D(row, "mttrHours"));
        Assert.Equal(718m, D(row, "mtbfHours"));
        Assert.Equal(2050m, D(row, "partsCost"));
        Assert.Equal(50m, D(report, "preventiveShare"));
        Assert.Equal(0, report["openWorkOrders"]!.GetValue<int>());

        await using var conn = new NpgsqlConnection(fx.ConnectionString);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand("UPDATE maintenance_work_orders SET parts_cost = 0 WHERE id = @id", conn);
        cmd.Parameters.AddWithValue("id", bid);
        Assert.Contains("ledger_integrity", (await Assert.ThrowsAsync<PostgresException>(() => cmd.ExecuteNonQueryAsync())).MessageText);
    }
}
