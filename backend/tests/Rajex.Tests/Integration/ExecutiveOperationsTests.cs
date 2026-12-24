using System.Net;
using System.Text.Json.Nodes;

namespace Rajex.Tests.Integration;

/// <summary>Executive dashboard operational KPIs (Manufacturing, Quality, Maintenance), module switches, permission enforcement and approval parity.</summary>
[Collection("api")]
public class ExecutiveOperationsTests(ApiFixture fx)
{
    private static Guid Id(JsonNode n) => n["id"]!.GetValue<Guid>();
    private static decimal D(JsonNode n, string p) => n[p]!.GetValue<decimal>();
    private static string S(JsonNode n, string p) => n[p]!.GetValue<string>();
    private static JsonNode Ok(ApiResult r) { r.EnsureOk(); return r.Body!; }
    private static JsonNode Created(ApiResult r) { r.EnsureStatus(HttpStatusCode.Created); return r.Body!; }
    private static string Iso(DateOnly d) => d.ToString("yyyy-MM-dd");

    [PgFact]
    public async Task Executive_without_dates_defaults_to_active_financial_year_and_rejects_underflow()
    {
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var fyStart = new DateOnly(today.Month >= 4 ? today.Year : today.Year - 1, 4, 1);
        var co = await fx.NewCompanyAsync(requireApproval: false, fyStart: Iso(fyStart));

        var dash = Ok(await co.Admin.GetAsync($"{co.Base}/reports/executive"));
        Assert.Equal(Iso(fyStart), S(dash, "from"));
        Assert.Equal(Iso(fyStart.AddYears(1).AddDays(-1)), S(dash, "to"));
        Assert.NotNull(dash["generatedAtUtc"]);

        var onlyTo = Ok(await co.Admin.GetAsync($"{co.Base}/reports/executive?to={Iso(today)}"));
        Assert.Equal(Iso(fyStart), S(onlyTo, "from"));
        Assert.Equal(Iso(today), S(onlyTo, "to"));

        var underflow = await co.Admin.GetAsync($"{co.Base}/reports/executive?from=0001-01-02&to=0001-01-05");
        Assert.Equal(HttpStatusCode.UnprocessableEntity, underflow.Status);
    }

    [PgFact]
    public async Task Administrator_sees_manufacturing_quality_maintenance_and_freshness_from_live_records()
    {
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var fyStart = new DateOnly(today.Month >= 4 ? today.Year : today.Year - 1, 4, 1);
        var co = await fx.NewCompanyAsync(requireApproval: false, fyStart: Iso(fyStart));
        var company = Ok(await co.Admin.GetAsync(co.Base));
        Ok(await co.Admin.PutAsync(co.Base, new
        {
            name = S(company, "name"), stateCode = "33", requireJournalApproval = false,
            inventoryValuationMethod = "WeightedAverage", requireStockAdjustmentApproval = false,
        }));

        var nos = Id(Ok(await co.Admin.GetAsync($"{co.Base}/units")).AsArray().Single(u => S(u!, "code") == "NOS")!);
        var wh = Id(Ok(await co.Admin.GetAsync($"{co.Base}/warehouses")).AsArray().Single(w => S(w!, "code") == "MAIN")!);

        // Manufacturing: raw material, finished item, BOM, work centre, routing, three orders (InProgress, Released+OnHold, Draft) and one confirmation.
        var rm = Id(Created(await co.Admin.PostAsync($"{co.Base}/items", new { code = "RM-OPS", name = "Steel Sheet", unitId = nos, type = "Stock", hsnCode = "7208", gstRate = 18m })));
        var fg = Id(Created(await co.Admin.PostAsync($"{co.Base}/items", new { code = "FG-OPS", name = "Enclosure", unitId = nos, type = "Stock", hsnCode = "8538", gstRate = 18m, salesRate = 100m })));
        var adj = Created(await co.Admin.PostAsync($"{co.Base}/stock-adjustments", new
        {
            warehouseId = wh, kind = "Opening", adjustmentDate = Iso(fyStart), reason = "opening",
            lines = new[] { new { itemId = rm, quantity = 100m, unitCost = 10m } },
        }));
        Ok(await co.Admin.PostAsync($"{co.Base}/stock-adjustments/{Id(adj)}/submit"));

        var mfgBase = $"{co.Base}/manufacturing";
        var bom = Id(Ok(await co.Admin.PostAsync($"{mfgBase}/boms", new
        {
            code = "BOM-OPS", name = "Enclosure BOM", finishedItemId = fg, outputQuantity = 1m, isActive = true,
            lines = new[] { new { componentItemId = rm, quantity = 2m, scrapPercent = 0m } },
        })));
        var wc = Id(Ok(await co.Admin.PostAsync($"{mfgBase}/work-centres", new { code = "WC-CUT", name = "Laser Cutter", costRatePerHour = 600m, capacityHoursPerDay = 8m })));
        var routing = Ok(await co.Admin.PutAsync($"{mfgBase}/boms/{bom}/routing", new
        {
            operations = new[] { new { sequence = 10, workCentreId = wc, description = "Cut", setupMinutes = 10m, runMinutesPerUnit = 6m } },
        }));
        var opId = Id(routing["operations"]![0]!);

        var mo1 = Id(Created(await co.Admin.PostAsync($"{mfgBase}/orders", new
        {
            branchId = co.HeadOffice, bomId = bom, sourceWarehouseId = wh, targetWarehouseId = wh, orderDate = Iso(today), plannedQuantity = 10m,
        })));
        Ok(await co.Admin.PostAsync($"{mfgBase}/orders/{mo1}/release"));
        Created(await co.Admin.PostAsync($"{mfgBase}/orders/{mo1}/confirmations", new
        {
            routingOperationId = opId, confirmationDate = Iso(today), goodQuantity = 9m, scrapQuantity = 1m, reworkQuantity = 0m,
            setupMinutes = 10m, runMinutes = 60m, downtimeMinutes = 20m, downtimeReason = "Breakdown",
        }));
        Ok(await co.Admin.PostAsync($"{mfgBase}/orders/{mo1}/issue", new { issueDate = Iso(today) }));

        var mo2 = Id(Created(await co.Admin.PostAsync($"{mfgBase}/orders", new
        {
            branchId = co.HeadOffice, bomId = bom, sourceWarehouseId = wh, targetWarehouseId = wh, orderDate = Iso(today), plannedQuantity = 5m,
        })));
        Ok(await co.Admin.PostAsync($"{mfgBase}/orders/{mo2}/release"));
        Ok(await co.Admin.PostAsync($"{mfgBase}/orders/{mo2}/hold", new { reason = "Tooling check" }));

        Created(await co.Admin.PostAsync($"{mfgBase}/orders", new
        {
            branchId = co.HeadOffice, bomId = bom, sourceWarehouseId = wh, targetWarehouseId = wh, orderDate = Iso(today), plannedQuantity = 2m,
        }));

        // Quality: inspection-required receipt (open lot holding 50 in quality stock), open NCR with overdue CAPA, and uncalibrated gauge.
        var qa = (await co.UserAsync("Quality")).Api;
        var qBase = $"{co.Base}/quality";
        var shaft = Id(Created(await co.Admin.PostAsync($"{co.Base}/items", new
        {
            code = "SHAFT-OPS", name = "Drive Shaft", unitId = nos, type = "Stock", hsnCode = "8483", gstRate = 18m, inspectionRequired = true,
        })));
        Ok(await qa.PutAsync($"{qBase}/plans/{shaft}", new
        {
            characteristics = new[] { new { name = "Visual", kind = "PassFail", lowerLimit = (decimal?)null, upperLimit = (decimal?)null, unit = (string?)null } },
        }));
        var supplier = await co.SupplierAsync(code: "QSUP", registered: true);
        var po = Created(await co.Admin.PostAsync($"{co.Base}/purchase-orders", new
        {
            branchId = co.HeadOffice, supplierId = supplier, orderDate = Iso(today),
            lines = new[] { new { itemId = shaft, description = "Shaft", accountId = co.Accounts["1140"], quantity = 50m, uom = "NOS", rate = 20m, gstRate = 18m } },
        }));
        var sub = Ok(await co.Admin.PostAsync($"{co.Base}/purchase-orders/{Id(po)}/submit"));
        if (S(sub, "status") == "PendingApproval")
            Ok(await (await co.UserAsync("Approver")).Api.PostAsync($"{co.Base}/purchase-orders/{Id(po)}/approve"));
        var poLine = Id(Ok(await co.Admin.GetAsync($"{co.Base}/purchase-orders/{Id(po)}"))["lines"]![0]!);
        var grn = Created(await co.Admin.PostAsync($"{co.Base}/goods-receipts", new
        {
            purchaseOrderId = Id(po), receiptDate = Iso(today), warehouseId = wh,
            lines = new[] { new { purchaseOrderLineId = poLine, quantity = 50m } },
        }));
        Ok(await co.Admin.PostAsync($"{co.Base}/goods-receipts/{Id(grn)}/post"));

        var ncr = Created(await qa.PostAsync($"{qBase}/ncrs", new
        {
            branchId = co.HeadOffice, itemId = shaft, reportedDate = Iso(today), title = "Surface finish defect", severity = "Major",
        }));
        Ok(await qa.PostAsync($"{qBase}/ncrs/{Id(ncr)}/actions", new
        {
            kind = "Corrective", description = "Re-polish shaft batch", owner = "QA", dueDate = Iso(today.AddDays(-5)),
        }));
        Ok(await qa.PostAsync($"{qBase}/gauges", new { code = "CAL-OPS", name = "Vernier Caliper", intervalDays = 180 }));

        // Maintenance: equipment, one due PM plan, one completed breakdown WO (120 min = 2 h), and one open corrective WO.
        var mnt = (await co.UserAsync("Maintenance")).Api;
        var pmBase = $"{co.Base}/maintenance";
        var press = Id(Ok(await mnt.PostAsync($"{pmBase}/equipment", new
        {
            code = "PRESS-OPS", name = "Power Press", branchId = co.HeadOffice, criticality = "High",
        })));
        Ok(await mnt.PostAsync($"{pmBase}/plans", new
        {
            equipmentId = press, name = "Lubrication", intervalDays = 30, lastDoneDate = Iso(today.AddDays(-40)),
        }));
        var bd = Id(Created(await mnt.PostAsync($"{pmBase}/work-orders", new
        {
            equipmentId = press, type = "Breakdown", priority = "Urgent", description = "Hydraulic lock",
            plannedDate = Iso(today), breakdownAt = DateTimeOffset.UtcNow.AddHours(-3),
        })));
        Ok(await mnt.PostAsync($"{pmBase}/work-orders/{bd}/start"));
        Ok(await mnt.PostAsync($"{pmBase}/work-orders/{bd}/complete", new
        {
            completedDate = Iso(today), downtimeMinutes = 120m, labourHours = 2m, partsCost = 500m, workDone = "Replaced seal",
        }));
        var openPlanned = today > fyStart ? today.AddDays(-1) : today;
        Created(await mnt.PostAsync($"{pmBase}/work-orders", new
        {
            equipmentId = press, type = "Corrective", priority = "Normal", description = "Check safety guard", plannedDate = Iso(openPlanned),
        }));

        var before = DateTimeOffset.UtcNow.AddMinutes(-1);
        var exec = Ok(await co.Admin.GetAsync($"{co.Base}/reports/executive?from={Iso(fyStart)}&to={Iso(today)}"));
        var after = DateTimeOffset.UtcNow.AddMinutes(1);

        var generatedAt = exec["generatedAtUtc"]!.GetValue<DateTimeOffset>();
        Assert.InRange(generatedAt, before, after);

        var m = exec["manufacturing"]!;
        Assert.Equal(1, m["draftOrders"]!.GetValue<int>());
        Assert.Equal(1, m["releasedOrders"]!.GetValue<int>());
        Assert.Equal(1, m["inProgressOrders"]!.GetValue<int>());
        Assert.Equal(1, m["onHoldOrders"]!.GetValue<int>());
        Assert.Equal(0, m["completedInPeriod"]!.GetValue<int>());
        Assert.Equal(9m, D(m, "goodQuantity"));
        Assert.Equal(1m, D(m, "scrapQuantity"));
        Assert.Equal(90m, D(m, "yieldPercent"));
        Assert.Equal(20m, D(m, "downtimeMinutes"));
        Assert.NotNull(m["averageOeePercent"]);
        Assert.Equal(70.0m, D(m, "averageOeePercent"));
        Assert.Equal(200m, D(m, "openWipCost"));

        var q = exec["quality"]!;
        Assert.Equal(1, q["openLots"]!.GetValue<int>());
        Assert.Equal(0, q["lotsDecided"]!.GetValue<int>());
        Assert.Null(q["acceptancePercent"]);
        Assert.Equal(1, q["openNcrs"]!.GetValue<int>());
        Assert.Equal(1, q["overdueCapaActions"]!.GetValue<int>());
        Assert.Equal(1, q["gaugesDue"]!.GetValue<int>());
        Assert.Equal(50m, D(q, "qualityHeldStock"));
        Assert.Equal(0m, D(q, "blockedStock"));

        var p = exec["maintenance"]!;
        Assert.Equal(1, p["openWorkOrders"]!.GetValue<int>());
        Assert.Equal(today > fyStart ? 1 : 0, p["overdueWorkOrders"]!.GetValue<int>());
        Assert.Equal(1, p["plansDue"]!.GetValue<int>());
        Assert.Equal(1, p["breakdownsInPeriod"]!.GetValue<int>());
        Assert.Equal(2m, D(p, "downtimeHoursInPeriod"));
        Assert.Equal(0m, D(p, "preventiveSharePercent"));
    }

    [PgFact]
    public async Task Switching_off_modules_hides_operational_sections_from_executive_dashboard()
    {
        var co = await fx.NewCompanyAsync(requireApproval: false);
        const string url = "reports/executive?from=2026-04-01&to=2026-06-30";

        var allOn = Ok(await co.Admin.GetAsync($"{co.Base}/{url}"));
        Assert.NotNull(allOn["manufacturing"]);
        Assert.NotNull(allOn["quality"]);
        Assert.NotNull(allOn["maintenance"]);
        Assert.Null(allOn["manufacturing"]!["averageOeePercent"]); // never fabricated when no confirmations exist

        Ok(await co.Admin.PutAsync($"{co.Base}/modules", new { disabled = new[] { "QM", "PM" } }));
        var qmPmOff = Ok(await co.Admin.GetAsync($"{co.Base}/{url}"));
        Assert.NotNull(qmPmOff["manufacturing"]);
        Assert.Null(qmPmOff["quality"]);
        Assert.Null(qmPmOff["maintenance"]);

        Ok(await co.Admin.PutAsync($"{co.Base}/modules", new { disabled = new[] { "PP", "QM", "PM" } }));
        var allOff = Ok(await co.Admin.GetAsync($"{co.Base}/{url}"));
        Assert.Null(allOff["manufacturing"]);
        Assert.Null(allOff["quality"]);
        Assert.Null(allOff["maintenance"]);

        Ok(await co.Admin.PutAsync($"{co.Base}/modules", new { disabled = Array.Empty<string>() }));
        var restored = Ok(await co.Admin.GetAsync($"{co.Base}/{url}"));
        Assert.NotNull(restored["manufacturing"]);
        Assert.NotNull(restored["quality"]);
        Assert.NotNull(restored["maintenance"]);
    }

    [PgFact]
    public async Task Operational_sections_and_pending_approvals_enforce_permissions()
    {
        var co = await fx.NewCompanyAsync(requireApproval: true);
        const string q = "from=2026-04-01&to=2026-06-30";

        // Create pending supplier bank-account change and draft standard cost awaiting release.
        var accountant = (await co.UserAsync("Accountant")).Api;
        var store = (await co.UserAsync("Storekeeper")).Api;
        var approver = (await co.UserAsync("Approver")).Api;
        var supplier = await co.SupplierAsync(code: "APRSUP", registered: true);
        Created(await accountant.PostAsync($"{co.Base}/suppliers/{supplier}/bank-accounts", new
        {
            accountName = "Approval Supplier", accountNumber = "50100123456789", ifsc = "HDFC0001234", bankName = "HDFC Bank",
        }));
        var nos = Id(Ok(await co.Admin.GetAsync($"{co.Base}/units")).AsArray().Single(u => S(u!, "code") == "NOS")!);
        var item = Id(Created(await co.Admin.PostAsync($"{co.Base}/items", new
        {
            code = "STD-OPS", name = "Standard Part", unitId = nos, type = "Stock", hsnCode = "7326", gstRate = 18m,
        })));
        Created(await store.PostAsync($"{co.Base}/standard-costs", new
        {
            itemId = item, effectiveFrom = "2026-04-01", materialCost = 50m, conversionCost = 10m, overheadCost = 5m,
        }));

        // Sales has inventory.view (sees manufacturing) but lacks quality.view, maintenance.view, payments.approve and inventory.approve.
        var sales = (await co.UserAsync("Sales")).Api;
        var salesDash = Ok(await sales.GetAsync($"{co.Base}/reports/executive?{q}"));
        Assert.NotNull(salesDash["manufacturing"]);
        Assert.Null(salesDash["quality"]);
        Assert.Null(salesDash["maintenance"]);
        Assert.Empty(salesDash["approvals"]!.AsArray());

        // HR lacks inventory.view, quality.view and maintenance.view.
        var hr = (await co.UserAsync("HR")).Api;
        var hrDash = Ok(await hr.GetAsync($"{co.Base}/reports/executive?{q}"));
        Assert.Null(hrDash["manufacturing"]);
        Assert.Null(hrDash["quality"]);
        Assert.Null(hrDash["maintenance"]);

        // Quality sees quality (not maintenance); Maintenance sees maintenance (not quality).
        var qualityDash = Ok(await (await co.UserAsync("Quality")).Api.GetAsync($"{co.Base}/reports/executive?{q}"));
        Assert.NotNull(qualityDash["quality"]);
        Assert.Null(qualityDash["maintenance"]);

        var mntDash = Ok(await (await co.UserAsync("Maintenance")).Api.GetAsync($"{co.Base}/reports/executive?{q}"));
        Assert.Null(mntDash["quality"]);
        Assert.NotNull(mntDash["maintenance"]);

        // Approver sees the newly surfaced pending approval queues.
        var appDash = Ok(await approver.GetAsync($"{co.Base}/reports/executive?{q}"));
        var approvals = appDash["approvals"]!.AsArray();
        Assert.Equal(1, approvals.First(a => S(a!, "kind") == "supplier-banks")!["count"]!.GetValue<int>());
        Assert.Equal(1, approvals.First(a => S(a!, "kind") == "standard-costs")!["count"]!.GetValue<int>());
        Assert.Contains(approvals, a => S(a!, "kind") == "payment-proposals");
        Assert.Contains(approvals, a => S(a!, "kind") == "po-amendments");
    }
}
