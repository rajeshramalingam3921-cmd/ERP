using System.Net;
using System.Text.Json.Nodes;
using Npgsql;

namespace Rajex.Tests.Integration;

/// <summary>Enterprise upgrade, Phase 5: workforce, project WBS, supply chain, PLM, transport and service contracts.</summary>
[Collection("api")]
public class EnterpriseP5Tests(ApiFixture fx)
{
    private static Guid Id(JsonNode n) => n["id"]!.GetValue<Guid>();
    private static decimal D(JsonNode n, string p) => n[p]!.GetValue<decimal>();
    private static string S(JsonNode n, string p) => n[p]!.GetValue<string>();
    private static JsonNode Ok(ApiResult r) { if ((int)r.Status >= 300) Assert.Fail($"{r.Status} {r.Body}"); return r.Body!; }

    private static async Task<Guid> EmployeeAsync(CompanyCtx co, string code, string joined = "2026-04-01") =>
        Id(Ok(await co.Admin.PostAsync($"{co.Base}/employees", new { branchId = co.HeadOffice, code, name = $"Employee {code}", employmentType = "Permanent", dateOfJoining = joined })));

    [Fact]
    public async Task Timesheets_book_hours_to_wbs_with_second_person_approval_and_costing()
    {
        var co = await fx.NewCompanyAsync(requireApproval: false);
        var hr1 = (await co.UserAsync("HR")).Api;
        var hr2 = (await co.UserAsync("HR")).Api;
        var viewer = (await co.UserAsync("Viewer")).Api;
        var w = $"{co.Base}/workforce";
        var e1 = await EmployeeAsync(co, "E1");
        var e2 = await EmployeeAsync(co, "E2");

        // Shifts and roster: a later assignment ends the open one the day before.
        Assert.Equal("shift.break", (await hr1.PostAsync($"{w}/shifts", new { code = "G", name = "General", startTime = "09:00:00", endTime = "10:00:00", breakMinutes = 60 })).Code);
        var gen = Ok(await hr1.PostAsync($"{w}/shifts", new { code = "G", name = "General", startTime = "09:00:00", endTime = "18:00:00", breakMinutes = 60 }));
        Assert.Equal(8m, D(gen, "paidHours"));
        var night = Ok(await hr1.PostAsync($"{w}/shifts", new { code = "N", name = "Night", startTime = "22:00:00", endTime = "06:00:00", breakMinutes = 30 }));
        Assert.Equal(7.5m, D(night, "paidHours"));
        Assert.True(night["overnight"]!.GetValue<bool>());
        Ok(await hr1.PostAsync($"{w}/shift-assignments", new { employeeId = e1, shiftId = Id(gen), fromDate = "2026-06-01" }));
        Ok(await hr1.PostAsync($"{w}/shift-assignments", new { employeeId = e1, shiftId = Id(night), fromDate = "2026-06-15" }));
        Assert.Equal("shift.overlap", (await hr1.PostAsync($"{w}/shift-assignments", new { employeeId = e1, shiftId = Id(gen), fromDate = "2026-06-10", toDate = "2026-06-20" })).Code);
        var roster = Ok(await hr1.GetAsync($"{w}/roster?from=2026-06-01&to=2026-06-30"));
        var a = roster["employees"]!.AsArray().Single(r => r!["employeeId"]!.GetValue<Guid>() == e1)!["assignments"]!.AsArray();
        Assert.Equal("2026-06-14", S(a[0]!, "toDate"));
        Assert.Equal("N", S(a[1]!, "shiftCode"));

        // Project with WBS: 1.0 Design (40 h) and 1.1 Drawings under it (24 h).
        var proj = Id(Ok(await co.Admin.PostAsync($"{co.Base}/projects", new { code = "PLANT-1", name = "Plant extension", status = "Active", startDate = "2026-04-01" })));
        var wbs = $"{co.Base}/projects/{proj}/wbs";
        Assert.Equal(HttpStatusCode.Forbidden, (await hr1.PostAsync(wbs, new { code = "1.0", name = "Design", budgetHours = 40m, budgetCost = 0m })).Status);
        var rep = Ok(await co.Admin.PostAsync(wbs, new { code = "1.0", name = "Design", budgetHours = 40m, budgetCost = 20000m }));
        var design = Id(rep["elements"]![0]!);
        rep = Ok(await co.Admin.PostAsync(wbs, new { code = "1.1", name = "Drawings", parentId = design, budgetHours = 24m, budgetCost = 12000m }));
        var drawings = Id(rep["elements"]!.AsArray().Single(x => S(x!, "code") == "1.1")!);
        Assert.Equal("wbs.cycle", (await co.Admin.PutAsync($"{wbs}/{design}", new { code = "1.0", name = "Design", parentId = drawings, budgetHours = 40m, budgetCost = 0m })).Code);
        Assert.Equal("1.1", S(Ok(await hr1.GetAsync($"{w}/bookable-projects"))[0]!["wbs"]![1]!, "code"));

        // Costing rates: 500/h from April, 600/h from 8 June.
        Assert.Equal(HttpStatusCode.Forbidden, (await hr1.PostAsync($"{w}/employees/{e1}/cost-rates", new { effectiveFrom = "2026-04-01", ratePerHour = 500m })).Status);
        Ok(await co.Admin.PostAsync($"{w}/employees/{e1}/cost-rates", new { effectiveFrom = "2026-04-01", ratePerHour = 500m }));
        Ok(await co.Admin.PostAsync($"{w}/employees/{e1}/cost-rates", new { effectiveFrom = "2026-06-08", ratePerHour = 600m }));

        // Week of Monday 1 June: 8 h drawings Mon, 6 h design Tue, 2 h general Tue.
        object Sheet(Guid emp, string week, params object[] entries) => new { employeeId = emp, weekStart = week, entries };
        Assert.Equal("timesheet.week", (await hr1.PutAsync($"{w}/timesheets", Sheet(e1, "2026-06-02"))).Code);
        Assert.Equal("timesheet.date", (await hr1.PutAsync($"{w}/timesheets", Sheet(e1, "2026-06-01", new { workDate = "2026-06-08", projectId = proj, hours = 1m }))).Code);
        Assert.Equal("timesheet.day_total", (await hr1.PutAsync($"{w}/timesheets", Sheet(e1, "2026-06-01",
            new { workDate = "2026-06-01", projectId = proj, hours = 20m }, new { workDate = "2026-06-01", hours = 5m }))).Code);
        Assert.Equal("timesheet.wbs", (await hr1.PutAsync($"{w}/timesheets", Sheet(e1, "2026-06-01", new { workDate = "2026-06-01", wbsElementId = drawings, hours = 1m }))).Code);
        var ts = Ok(await hr1.PutAsync($"{w}/timesheets", Sheet(e1, "2026-06-01",
            new { workDate = "2026-06-01", projectId = proj, wbsElementId = drawings, hours = 8m, description = "GA drawings" },
            new { workDate = "2026-06-02", projectId = proj, wbsElementId = design, hours = 6m },
            new { workDate = "2026-06-02", hours = 2m, description = "Training" })));
        Assert.Equal(16m, D(ts, "totalHours"));
        Assert.Equal(14m, D(ts, "projectHours"));
        var tsId = Id(ts);
        Ok(await hr1.PostAsync($"{w}/timesheets/{tsId}/submit"));
        Assert.Equal("timesheet.state", (await hr1.PutAsync($"{w}/timesheets", Sheet(e1, "2026-06-01"))).Code);
        Assert.Equal("timesheet.self_approval", (await hr1.PostAsync($"{w}/timesheets/{tsId}/approve", new { })).Code);
        Assert.Equal(14m, D(Ok(await co.Admin.GetAsync(wbs)), "pendingHours"));

        // Rejected, corrected, resubmitted, approved by the other HR user.
        Assert.Equal("Rejected", S(Ok(await hr2.PostAsync($"{w}/timesheets/{tsId}/reject", new { reason = "Tuesday design hours look high" })), "status"));
        ts = Ok(await hr1.PutAsync($"{w}/timesheets", Sheet(e1, "2026-06-01",
            new { workDate = "2026-06-01", projectId = proj, wbsElementId = drawings, hours = 8m },
            new { workDate = "2026-06-02", projectId = proj, wbsElementId = design, hours = 4m })));
        Assert.Equal("Draft", S(ts, "status"));
        Ok(await hr1.PostAsync($"{w}/timesheets/{tsId}/submit"));
        Assert.Equal("Approved", S(Ok(await hr2.PostAsync($"{w}/timesheets/{tsId}/approve", new { note = "ok" })), "status"));

        // Week of 8 June at the new rate: 10 h drawings. E2 has no rate: 3 h on the project without WBS stay uncosted.
        var t2 = Id(Ok(await hr1.PutAsync($"{w}/timesheets", Sheet(e1, "2026-06-08", new { workDate = "2026-06-09", projectId = proj, wbsElementId = drawings, hours = 10m }))));
        Ok(await hr1.PostAsync($"{w}/timesheets/{t2}/submit"));
        Ok(await hr2.PostAsync($"{w}/timesheets/{t2}/approve", new { }));
        var t3 = Id(Ok(await hr2.PutAsync($"{w}/timesheets", Sheet(e2, "2026-06-08", new { workDate = "2026-06-10", projectId = proj, hours = 3m }))));
        Ok(await hr2.PostAsync($"{w}/timesheets/{t3}/submit"));
        Ok(await hr1.PostAsync($"{w}/timesheets/{t3}/approve", new { }));

        var report = Ok(await co.Admin.GetAsync(wbs));
        var d = report["elements"]!.AsArray().Single(x => S(x!, "code") == "1.0")!;
        var dr = report["elements"]!.AsArray().Single(x => S(x!, "code") == "1.1")!;
        Assert.Equal(18m, D(dr, "totalHours"));                 // 8 + 10
        Assert.Equal(10000m, D(dr, "totalLabourCost"));         // 8×500 + 10×600
        Assert.Equal(4m, D(d, "ownHours"));
        Assert.Equal(22m, D(d, "totalHours"));                  // own 4 + drawings 18
        Assert.Equal(12000m, D(d, "totalLabourCost"));          // 4×500 + 10000
        Assert.Equal(64m, D(d, "totalBudgetHours"));
        Assert.Equal(3m, D(report, "unassignedHours"));
        Assert.Equal(25m, D(report, "projectHours"));
        Assert.Equal(3m, D(report, "uncostedHours"));
        Assert.Equal(0m, D(report, "pendingHours"));
        // The viewer sees hours but not payroll costs.
        var vr = Ok(await viewer.GetAsync(wbs));
        Assert.False(vr["costVisible"]!.GetValue<bool>());
        Assert.Null(vr["elements"]![0]!["totalLabourCost"]);

        await using var conn = new NpgsqlConnection(fx.ConnectionString);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand("UPDATE timesheet_entries SET hours = 1 WHERE timesheet_id = @id", conn);
        cmd.Parameters.AddWithValue("id", tsId);
        Assert.Contains("ledger_integrity", (await Assert.ThrowsAsync<PostgresException>(() => cmd.ExecuteNonQueryAsync())).MessageText);
    }

    [Fact]
    public async Task Training_records_expire_by_course_validity_and_are_only_voided()
    {
        var co = await fx.NewCompanyAsync(requireApproval: false);
        var hr = (await co.UserAsync("HR")).Api;
        var w = $"{co.Base}/workforce";
        var e1 = await EmployeeAsync(co, "E1", "2024-01-01");
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        string Iso(DateOnly x) => x.ToString("yyyy-MM-dd");

        Assert.Equal("course.validity", (await hr.PostAsync($"{w}/courses", new { code = "FORK", name = "Forklift", validityMonths = 0 })).Code);
        var fork = Id(Ok(await hr.PostAsync($"{w}/courses", new { code = "FORK", name = "Forklift operation", validityMonths = 12 })));
        var induct = Id(Ok(await hr.PostAsync($"{w}/courses", new { code = "IND", name = "Induction" })));

        var old = Ok(await hr.PostAsync($"{w}/training", new { employeeId = e1, courseId = fork, completedOn = Iso(today.AddMonths(-13)), passed = true, certificateNo = "F-1" }));
        Assert.Equal("Expired", S(old, "state"));
        var renewed = Ok(await hr.PostAsync($"{w}/training", new { employeeId = e1, courseId = fork, completedOn = Iso(today.AddMonths(-12).AddDays(20)), passed = true }));
        Assert.Equal("Expiring", S(renewed, "state"));
        var ind = Ok(await hr.PostAsync($"{w}/training", new { employeeId = e1, courseId = induct, completedOn = Iso(today.AddDays(-5)), passed = true }));
        Assert.Equal("Valid", S(ind, "state"));
        Assert.Null(ind["expiresOn"]);
        Assert.Equal("course.validity_locked", (await hr.PutAsync($"{w}/courses/{fork}", new { code = "FORK", name = "Forklift operation", validityMonths = 24 })).Code);

        // Only the latest forklift record counts in the expiry list.
        var due = Ok(await hr.GetAsync($"{w}/training?expiringBy={Iso(today.AddDays(30))}")).AsArray();
        Assert.Single(due);
        Assert.Equal(Id(renewed), Id(due[0]!));

        Assert.Equal("Voided", S(Ok(await hr.PostAsync($"{w}/training/{Id(renewed)}/void", new { reason = "Wrong employee" })), "state"));
        due = Ok(await hr.GetAsync($"{w}/training?expiringBy={Iso(today.AddDays(30))}")).AsArray();
        Assert.Equal(Id(old), Id(due[0]!));

        await using var conn = new NpgsqlConnection(fx.ConnectionString);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand("UPDATE training_records SET passed = false WHERE id = @id", conn);
        cmd.Parameters.AddWithValue("id", Id(ind));
        Assert.Contains("ledger_integrity", (await Assert.ThrowsAsync<PostgresException>(() => cmd.ExecuteNonQueryAsync())).MessageText);
    }

    [Fact]
    public async Task Demand_forecast_reorder_point_and_supplier_lead_times()
    {
        var co = await fx.NewCompanyAsync(requireApproval: false);
        var a = co.Admin;
        var company = Ok(await a.GetAsync(co.Base));
        Ok(await a.PutAsync(co.Base, new { name = S(company, "name"), stateCode = "33", requireJournalApproval = false,
            inventoryValuationMethod = "WeightedAverage", requireStockAdjustmentApproval = false }));
        var nos = Id(Ok(await a.GetAsync($"{co.Base}/units")).AsArray().Single(u => S(u!, "code") == "NOS")!);
        var wh = Id(Ok(await a.GetAsync($"{co.Base}/warehouses")).AsArray().Single(x => S(x!, "code") == "MAIN")!);
        var item = Id(Ok(await a.PostAsync($"{co.Base}/items", new { code = "VALVE", name = "Ball valve", unitId = nos, type = "Stock", hsnCode = "8481", gstRate = 18m, salesRate = 200m })));
        var adj = Ok(await a.PostAsync($"{co.Base}/stock-adjustments", new { warehouseId = wh, kind = "Opening", adjustmentDate = "2026-05-01", reason = "opening",
            lines = new[] { new { itemId = item, quantity = 100m, unitCost = 100m } } }));
        Ok(await a.PostAsync($"{co.Base}/stock-adjustments/{Id(adj)}/submit"));

        // Two receipts: ordered 1 May (expected 10 May) received 15 May = 14 days late; ordered 1 Jun (expected 20 Jun) received 8 Jun = 7 days on time.
        var supplier = await co.SupplierAsync(code: "VALSUP", registered: true);
        var approver = (await co.UserAsync("Approver")).Api;
        async Task<JsonNode> PoAsync(string ordered, string expected, decimal qty)
        {
            var po = Ok(await a.PostAsync($"{co.Base}/purchase-orders", new { branchId = co.HeadOffice, supplierId = supplier, orderDate = ordered, expectedDate = expected,
                lines = new[] { new { itemId = item, description = "Valve", accountId = co.Accounts["1140"], quantity = qty, uom = "NOS", rate = 100m, gstRate = 18m } } }));
            var sub = Ok(await a.PostAsync($"{co.Base}/purchase-orders/{Id(po)}/submit"));
            if (S(sub, "status") == "PendingApproval") Ok(await approver.PostAsync($"{co.Base}/purchase-orders/{Id(po)}/approve"));
            return Ok(await a.GetAsync($"{co.Base}/purchase-orders/{Id(po)}"));
        }
        async Task ReceiveAsync(JsonNode po, string date, decimal qty)
        {
            var grn = Ok(await a.PostAsync($"{co.Base}/goods-receipts", new { purchaseOrderId = Id(po), receiptDate = date, warehouseId = wh,
                lines = new[] { new { purchaseOrderLineId = Id(po["lines"]![0]!), quantity = qty } } }));
            Ok(await a.PostAsync($"{co.Base}/goods-receipts/{Id(grn)}/post"));
        }
        await ReceiveAsync(await PoAsync("2026-05-01", "2026-05-10", 10m), "2026-05-15", 10m);
        await ReceiveAsync(await PoAsync("2026-06-01", "2026-06-20", 10m), "2026-06-08", 10m);
        await PoAsync("2026-10-25", "2026-11-30", 15m); // open, not received

        // Sales of 10 in August, 20 in September, 30 in October.
        var customer = await co.CustomerAsync();
        var so = Ok(await a.PostAsync($"{co.Base}/sales-orders", new { branchId = co.HeadOffice, customerId = customer, orderDate = "2026-08-01",
            lines = new[] { new { itemId = item, accountId = co.Accounts["4100"], quantity = 60m, rate = 200m, discountPercent = 0m, gstRate = 18m } } }));
        so = Ok(await a.PostAsync($"{co.Base}/sales-orders/{Id(so)}/submit"));
        if (S(so, "status") == "PendingApproval") so = Ok(await approver.PostAsync($"{co.Base}/sales-orders/{Id(so)}/approve"));
        foreach (var (date, qty) in new[] { ("2026-08-10", 10m), ("2026-09-15", 20m), ("2026-10-20", 30m) })
        {
            var dc = Ok(await a.PostAsync($"{co.Base}/deliveries", new { salesOrderId = Id(so), deliveryDate = date, warehouseId = wh,
                lines = new[] { new { salesOrderLineId = Id(so["lines"]![0]!), quantity = qty } } }));
            Ok(await a.PostAsync($"{co.Base}/deliveries/{Id(dc)}/dispatch"));
        }

        var sc = $"{co.Base}/supply-chain";
        var viewer = (await co.UserAsync("Viewer")).Api;
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.PutAsync($"{sc}/items/{item}/planning", new { leadTimeDays = 7, safetyMethod = "Fixed", safetyQuantity = 1m, safetyDays = 0 })).Status);
        Ok(await a.PutAsync($"{sc}/items/{item}/planning", new { leadTimeDays = 10, safetyMethod = "DaysOfDemand", safetyQuantity = 0m, safetyDays = 5 }));

        var rep = Ok(await viewer.GetAsync($"{sc}/demand?asOf=2026-11-15&historyMonths=3&horizonMonths=3"));
        var row = rep["items"]![0]!;
        Assert.Equal(new[] { 10m, 20m, 30m }, row["history"]!.AsArray().Select(h => D(h!, "quantity")));
        Assert.All(row["forecast"]!.AsArray(), f => Assert.Equal(20m, D(f!, "quantity")));
        Assert.Equal(0.6522m, D(row, "averageDaily"));   // 60 ÷ 92 days
        Assert.Equal(60m, D(row, "onHand"));             // 100 + 20 − 60
        Assert.Equal(15m, D(row, "openPurchase"));
        Assert.Equal(3.8m, D(row, "monthsOfCover"));     // 75 ÷ 20
        Assert.Equal(3.261m, D(row, "safetyStock"));     // 0.6522 × 5, rounded up
        Assert.Equal(9.783m, D(row, "reorderPoint"));    // 0.6522 × 10 + safety
        var trend = Ok(await viewer.GetAsync($"{sc}/demand?asOf=2026-11-15&historyMonths=3&horizonMonths=3&method=LinearTrend"))["items"]![0]!;
        Assert.Equal(new[] { 40m, 50m, 60m }, trend["forecast"]!.AsArray().Select(f => D(f!, "quantity")));

        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.PostAsync($"{sc}/items/{item}/apply-reorder-point?asOf=2026-11-15&historyMonths=3")).Status);
        var applied = Ok(await a.PostAsync($"{sc}/items/{item}/apply-reorder-point?asOf=2026-11-15&historyMonths=3"));
        Assert.Equal(9.783m, D(applied, "currentReorderLevel"));

        var lt = Ok(await a.GetAsync($"{sc}/lead-times?from=2026-04-01&to=2026-11-30"))["rows"]![0]!;
        Assert.Equal(2, lt["receipts"]!.GetValue<int>());
        Assert.Equal(10.5m, D(lt, "averageDays"));
        Assert.Equal(7, lt["lastDays"]!.GetValue<int>());
        Assert.Equal(50m, D(lt, "onTimePercent"));
        Assert.True(lt["slowerThanPlanned"]!.GetValue<bool>());
    }

    [Fact]
    public async Task Engineering_changes_need_a_second_person_and_keep_every_bom_revision()
    {
        var co = await fx.NewCompanyAsync(requireApproval: false);
        var eng1 = (await co.UserAsync("Engineering")).Api;
        var eng2 = (await co.UserAsync("Engineering")).Api;
        var viewer = (await co.UserAsync("Viewer")).Api;
        var nos = Id(Ok(await co.Admin.GetAsync($"{co.Base}/units")).AsArray().Single(u => S(u!, "code") == "NOS")!);
        async Task<Guid> Item(string code) =>
            Id(Ok(await co.Admin.PostAsync($"{co.Base}/items", new { code, name = $"Item {code}", unitId = nos, type = "Stock", hsnCode = "8538", gstRate = 18m })));
        var rm1 = await Item("RM1"); var rm2 = await Item("RM2"); var rm3 = await Item("RM3"); var fg = await Item("FG");
        object BomBody(decimal q1) => new { code = "BOM-FG", name = "Panel BOM", finishedItemId = fg, outputQuantity = 1m, isActive = true,
            lines = new[] { new { componentItemId = rm1, quantity = q1, scrapPercent = 0m }, new { componentItemId = rm2, quantity = 1m, scrapPercent = 0m } } };
        var bom = Ok(await co.Admin.PostAsync($"{co.Base}/manufacturing/boms", BomBody(2m)));
        var bomId = Id(bom);
        Assert.Equal(1, bom["revision"]!.GetValue<int>());

        // A direct edit without change control keeps the earlier version.
        Assert.Equal(2, Ok(await co.Admin.PutAsync($"{co.Base}/manufacturing/boms/{bomId}", BomBody(3m)))["revision"]!.GetValue<int>());
        var ec = $"{co.Base}/engineering-changes";
        var versions = Ok(await eng1.GetAsync($"{ec}/boms/{bomId}/versions"));
        var v = versions["versions"]!.AsArray();
        Assert.Equal(2, v.Count);
        Assert.Contains(v, x => x!["revision"]!.GetValue<int>() == 1 && S(x, "supersededBy") == "Direct edit" && D(x["lines"]![0]!, "quantity") == 2m);

        // Under change control a direct edit is refused.
        Assert.True(Ok(await eng1.PutAsync($"{ec}/boms/{bomId}/change-control", new { enabled = true }))["changeControlled"]!.GetValue<bool>());
        Assert.Equal("bom.change_control", (await co.Admin.PutAsync($"{co.Base}/manufacturing/boms/{bomId}", BomBody(4m))).Code);

        object Eco(string title, params object[] lines) => new { branchId = co.HeadOffice, bomId, title, reason = "Field failures", priority = "Normal",
            effectiveDate = "2026-07-01", proposedOutputQuantity = 1m, lines };
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.PostAsync(ec, Eco("x", new { componentItemId = rm1, quantity = 3m, scrapPercent = 0m }))).Status);
        Assert.Equal("eco.circular", (await eng1.PostAsync(ec, Eco("x", new { componentItemId = fg, quantity = 1m, scrapPercent = 0m }))).Code);

        var e1 = Ok(await eng1.PostAsync(ec, Eco("Swap RM2 for RM3", new { componentItemId = rm1, quantity = 3m, scrapPercent = 0m },
            new { componentItemId = rm3, quantity = 4m, scrapPercent = 2.5m })));
        var e1Id = Id(e1);
        Assert.Equal(2, e1["baseRevision"]!.GetValue<int>());
        var diff = e1["diff"]!.AsArray();
        Assert.Equal("Same", S(diff.Single(d => S(d!, "componentCode") == "RM1")!, "change"));
        Assert.Equal("Removed", S(diff.Single(d => S(d!, "componentCode") == "RM2")!, "change"));
        Assert.Equal("Added", S(diff.Single(d => S(d!, "componentCode") == "RM3")!, "change"));

        Ok(await eng1.PostAsync($"{ec}/{e1Id}/submit"));
        Assert.Equal("eco.state", (await eng1.PutAsync($"{ec}/{e1Id}", Eco("edit", new { componentItemId = rm1, quantity = 1m, scrapPercent = 0m }))).Code);
        Assert.Equal("eco.self_approval", (await eng1.PostAsync($"{ec}/{e1Id}/approve", new { })).Code);
        Assert.Equal("Approved", S(Ok(await eng2.PostAsync($"{ec}/{e1Id}/approve", new { note = "ok" })), "status"));

        // A second change made against the same revision becomes stale once the first is implemented.
        var e2Id = Id(Ok(await eng2.PostAsync(ec, Eco("More RM1", new { componentItemId = rm1, quantity = 5m, scrapPercent = 0m },
            new { componentItemId = rm2, quantity = 1m, scrapPercent = 0m }))));
        Ok(await eng2.PostAsync($"{ec}/{e2Id}/submit"));
        Ok(await eng1.PostAsync($"{ec}/{e2Id}/approve", new { }));

        var done = Ok(await eng2.PostAsync($"{ec}/{e1Id}/implement"));
        Assert.Equal("Implemented", S(done, "status"));
        Assert.Equal(3, done["resultingRevision"]!.GetValue<int>());
        var cur = Ok(await co.Admin.GetAsync($"{co.Base}/manufacturing/boms/{bomId}"));
        Assert.Equal(3, cur["revision"]!.GetValue<int>());
        Assert.Equal(2, cur["lines"]!.AsArray().Count);
        Assert.True(Ok(await eng1.GetAsync($"{ec}/{e2Id}"))["stale"]!.GetValue<bool>());
        Assert.Equal("eco.stale", (await eng1.PostAsync($"{ec}/{e2Id}/implement")).Code);
        Assert.Equal("Cancelled", S(Ok(await eng2.PostAsync($"{ec}/{e2Id}/cancel", new { reason = "Superseded by revision 3" })), "status"));
        Assert.Equal("eco.state", (await eng2.PostAsync($"{ec}/{e1Id}/cancel", new { reason = "late" })).Code);

        versions = Ok(await viewer.GetAsync($"{ec}/boms/{bomId}/versions"));
        Assert.Equal(3, versions["versions"]!.AsArray().Count);
        Assert.Contains(versions["versions"]!.AsArray(), x => x!["revision"]!.GetValue<int>() == 2 && x["engineeringChangeId"]!.GetValue<Guid>() == e1Id);

        await using var conn = new NpgsqlConnection(fx.ConnectionString);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand("UPDATE bom_revisions SET output_quantity = 9 WHERE bom_id = @id", conn);
        cmd.Parameters.AddWithValue("id", bomId);
        Assert.Contains("ledger_integrity", (await Assert.ThrowsAsync<PostgresException>(() => cmd.ExecuteNonQueryAsync())).MessageText);
        await using var cmd2 = new NpgsqlCommand("UPDATE engineering_changes SET title = 'x' WHERE id = @id", conn);
        cmd2.Parameters.AddWithValue("id", e1Id);
        Assert.Contains("ledger_integrity", (await Assert.ThrowsAsync<PostgresException>(() => cmd2.ExecuteNonQueryAsync())).MessageText);
    }

    [Fact]
    public async Task Shipments_carry_dispatched_deliveries_to_proof_of_delivery_and_rate_carriers()
    {
        var co = await fx.NewCompanyAsync(requireApproval: false);
        var a = co.Admin;
        var company = Ok(await a.GetAsync(co.Base));
        Ok(await a.PutAsync(co.Base, new { name = S(company, "name"), stateCode = "33", requireJournalApproval = false,
            inventoryValuationMethod = "WeightedAverage", requireStockAdjustmentApproval = false }));
        var nos = Id(Ok(await a.GetAsync($"{co.Base}/units")).AsArray().Single(u => S(u!, "code") == "NOS")!);
        var wh = Id(Ok(await a.GetAsync($"{co.Base}/warehouses")).AsArray().Single(x => S(x!, "code") == "MAIN")!);
        var item = Id(Ok(await a.PostAsync($"{co.Base}/items", new { code = "PUMP", name = "Pump", unitId = nos, type = "Stock", hsnCode = "8413", gstRate = 18m, salesRate = 500m })));
        var adj = Ok(await a.PostAsync($"{co.Base}/stock-adjustments", new { warehouseId = wh, kind = "Opening", adjustmentDate = "2026-10-01", reason = "opening",
            lines = new[] { new { itemId = item, quantity = 100m, unitCost = 100m } } }));
        Ok(await a.PostAsync($"{co.Base}/stock-adjustments/{Id(adj)}/submit"));
        var approver = (await co.UserAsync("Approver")).Api;
        var viewer = (await co.UserAsync("Viewer")).Api;
        var so = Ok(await a.PostAsync($"{co.Base}/sales-orders", new { branchId = co.HeadOffice, customerId = await co.CustomerAsync(), orderDate = "2026-11-01",
            lines = new[] { new { itemId = item, accountId = co.Accounts["4100"], quantity = 40m, rate = 500m, discountPercent = 0m, gstRate = 18m } } }));
        so = Ok(await a.PostAsync($"{co.Base}/sales-orders/{Id(so)}/submit"));
        if (S(so, "status") == "PendingApproval") so = Ok(await approver.PostAsync($"{co.Base}/sales-orders/{Id(so)}/approve"));
        async Task<Guid> DeliveryAsync(string date, decimal qty, bool dispatch = true)
        {
            var dc = Ok(await a.PostAsync($"{co.Base}/deliveries", new { salesOrderId = Id(so), deliveryDate = date, warehouseId = wh,
                lines = new[] { new { salesOrderLineId = Id(so["lines"]![0]!), quantity = qty } } }));
            if (dispatch) Ok(await a.PostAsync($"{co.Base}/deliveries/{Id(dc)}/dispatch"));
            return Id(dc);
        }
        var d1 = await DeliveryAsync("2026-11-02", 10m);
        var d2 = await DeliveryAsync("2026-11-02", 10m);
        var d3 = await DeliveryAsync("2026-11-03", 5m);
        var d4 = await DeliveryAsync("2026-11-03", 5m, dispatch: false);

        var t = $"{co.Base}/transport";
        Assert.Equal("carrier.gstin", (await a.PostAsync($"{t}/carriers", new { code = "VRL", name = "VRL Logistics", mode = "Road", gstin = "33ABC" })).Code);
        var vrl = Id(Ok(await a.PostAsync($"{t}/carriers", new { code = "vrl", name = "VRL Logistics", mode = "Road", gstin = "33ABCDE1234F1Z5", phone = "9000000000" })));
        Assert.Equal("carrier.duplicate_code", (await a.PostAsync($"{t}/carriers", new { code = "VRL", name = "Other", mode = "Road" })).Code);
        var courier = Id(Ok(await a.PostAsync($"{t}/carriers", new { code = "EXP", name = "Express Courier", mode = "Courier" })));

        var open = Ok(await a.GetAsync($"{t}/open-deliveries")).AsArray().Select(x => Id(x!)).ToList();
        Assert.Equal(new[] { d1, d2, d3 }.Order(), open.Order());

        object Body(Guid carrier, string planned, string expected, decimal freight, string? vehicle, string? lr, params Guid[] ids) => new
        {
            branchId = co.HeadOffice, carrierId = carrier, plannedDate = planned, expectedDeliveryDate = expected, vehicleNumber = vehicle, driverName = "Murugan",
            lrNumber = lr, freightAmount = freight, freightTerms = "Paid", deliveryIds = ids,
        };
        var key = new Dictionary<string, string> { ["Idempotency-Key"] = "shp-1" };
        var s1 = Ok(await a.SendAsync(HttpMethod.Post, $"{t}/shipments", Body(vrl, "2026-11-03", "2026-11-05", 4500m, "tn 01 ab 1234", null, d1, d2), key));
        var s1Id = Id(s1);
        Assert.Equal("TN01AB1234", S(s1, "vehicleNumber"));
        Assert.Equal(s1Id, Id(Ok(await a.SendAsync(HttpMethod.Post, $"{t}/shipments", Body(vrl, "2026-11-03", "2026-11-05", 4500m, "TN01AB1234", null, d1, d2), key))));
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.PostAsync($"{t}/shipments", Body(courier, "2026-11-04", "2026-11-06", 1m, null, "X", d3))).Status);
        Assert.Equal("shipment.delivery_taken", (await a.PostAsync($"{t}/shipments", Body(courier, "2026-11-04", "2026-11-06", 1m, null, "X", d1))).Code);
        Assert.Equal("shipment.delivery_state", (await a.PostAsync($"{t}/shipments", Body(courier, "2026-11-04", "2026-11-06", 1m, null, "X", d4))).Code);
        Assert.Equal("shipment.dates", (await a.PostAsync($"{t}/shipments", Body(courier, "2026-11-01", "2026-11-06", 1m, null, "X", d3))).Code);
        Assert.Equal("delivery.on_shipment", (await a.PostAsync($"{co.Base}/deliveries/{d1}/cancel", new { reason = "x" })).Code);

        // Taking a delivery off a planned shipment frees it.
        Assert.Single(Ok(await a.PutAsync($"{t}/shipments/{s1Id}", Body(vrl, "2026-11-03", "2026-11-05", 4500m, "TN01AB1234", null, d1)))["deliveries"]!.AsArray());
        Assert.Contains(Ok(await a.GetAsync($"{t}/open-deliveries")).AsArray(), x => Id(x!) == d2);
        Ok(await a.PutAsync($"{t}/shipments/{s1Id}", Body(vrl, "2026-11-03", "2026-11-05", 4500m, "TN01AB1234", "LR-778", d1, d2)));

        Assert.Equal("InTransit", S(Ok(await a.PostAsync($"{t}/shipments/{s1Id}/dispatch")), "status"));
        var del1 = Ok(await a.GetAsync($"{co.Base}/deliveries/{d1}"));
        Assert.Equal("TN01AB1234", S(del1, "vehicleNumber"));
        Assert.Equal("VRL Logistics", S(del1, "transporter"));
        Assert.Equal("LR-778", S(del1, "trackingNumber"));
        Assert.Equal("shipment.state", (await a.PutAsync($"{t}/shipments/{s1Id}", Body(vrl, "2026-11-03", "2026-11-05", 1m, "TN01AB1234", null, d1, d2))).Code);
        Assert.Equal("shipment.dates", (await a.PostAsync($"{t}/shipments/{s1Id}/deliver", new { deliveredOn = "2026-11-01", receivedBy = "Stores" })).Code);
        var done = Ok(await a.PostAsync($"{t}/shipments/{s1Id}/deliver", new { deliveredOn = "2026-11-07", receivedBy = "Stores - Raman", note = "2 cartons dented" }));
        Assert.Equal("Delivered", S(done, "status"));
        Assert.True(done["late"]!.GetValue<bool>());
        Assert.All(done["deliveries"]!.AsArray(), d => Assert.Equal("Delivered", S(d!, "status")));
        Assert.Equal("Stores - Raman", S(Ok(await a.GetAsync($"{co.Base}/deliveries/{d2}")), "receivedBy"));

        // A cancelled shipment frees its delivery; the next one needs a vehicle or LR number before it leaves.
        var s2 = Id(Ok(await a.PostAsync($"{t}/shipments", Body(courier, "2026-11-04", "2026-11-06", 900m, null, null, d3))));
        Assert.Equal("shipment.vehicle", (await a.PostAsync($"{t}/shipments/{s2}/dispatch")).Code);
        Assert.Equal("Cancelled", S(Ok(await a.PostAsync($"{t}/shipments/{s2}/cancel", new { reason = "Customer asked to hold" })), "status"));
        var s3 = Id(Ok(await a.PostAsync($"{t}/shipments", Body(courier, "2026-11-04", "2026-11-06", 800m, null, "AWB-55", d3))));
        Ok(await a.PostAsync($"{t}/shipments/{s3}/dispatch"));
        Ok(await a.PostAsync($"{t}/shipments/{s3}/deliver", new { deliveredOn = "2026-11-05", receivedBy = "Front desk" }));

        var rep = Ok(await viewer.GetAsync($"{t}/report?from=2026-11-01&to=2026-11-30"));
        Assert.Equal(5300m, D(rep, "freight"));
        var road = rep["carriers"]!.AsArray().Single(r => r!["carrierId"]!.GetValue<Guid>() == vrl)!;
        Assert.Equal(1, road["shipments"]!.GetValue<int>());
        Assert.Equal(0m, D(road, "onTimePercent"));
        Assert.Equal(4m, D(road, "averageTransitDays"));
        Assert.Equal(2250m, D(road, "freightPerDelivery"));
        var exp = rep["carriers"]!.AsArray().Single(r => r!["carrierId"]!.GetValue<Guid>() == courier)!;
        Assert.Equal(1, exp["shipments"]!.GetValue<int>());
        Assert.Equal(100m, D(exp, "onTimePercent"));
        Assert.Equal(1m, D(exp, "averageTransitDays"));

        await using var conn = new NpgsqlConnection(fx.ConnectionString);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand("UPDATE shipments SET freight_amount = 1 WHERE id = @id", conn);
        cmd.Parameters.AddWithValue("id", s1Id);
        Assert.Contains("ledger_integrity", (await Assert.ThrowsAsync<PostgresException>(() => cmd.ExecuteNonQueryAsync())).MessageText);
        await using var cmd2 = new NpgsqlCommand("DELETE FROM shipment_deliveries WHERE shipment_id = @id", conn);
        cmd2.Parameters.AddWithValue("id", s3);
        Assert.Contains("ledger_integrity", (await Assert.ThrowsAsync<PostgresException>(() => cmd2.ExecuteNonQueryAsync())).MessageText);
    }

    [Fact]
    public async Task Service_contracts_are_activated_by_a_second_person_and_cover_tickets_up_to_their_visits()
    {
        var co = await fx.NewCompanyAsync(requireApproval: false);
        var a = co.Admin;
        var approver = (await co.UserAsync("Approver")).Api;
        var viewer = (await co.UserAsync("Viewer")).Api;
        var nos = Id(Ok(await a.GetAsync($"{co.Base}/units")).AsArray().Single(u => S(u!, "code") == "NOS")!);
        var pump = Id(Ok(await a.PostAsync($"{co.Base}/items", new { code = "PUMP", name = "Pump", unitId = nos, type = "Stock", hsnCode = "8413", gstRate = 18m })));
        var c1 = await co.CustomerAsync();
        var c2 = await co.CustomerAsync();
        var sc = $"{co.Base}/service-contracts";
        object Contract(Guid customer, string start, string end, decimal value, int? visits, params object[] items) => new
        {
            branchId = co.HeadOffice, customerId = customer, kind = "Amc", startDate = start, endDate = end, contractValue = value, visitsIncluded = visits,
            responseHours = 24, items,
        };
        Assert.Equal("service_contract.period", (await a.PostAsync(sc, Contract(c1, "2026-04-01", "2026-03-01", 0m, null))).Code);
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.PostAsync(sc, Contract(c1, "2026-04-01", "2027-03-31", 0m, null))).Status);
        var amc = Ok(await a.PostAsync(sc, Contract(c1, "2026-04-01", "2027-03-31", 12000m, 2, new { itemId = pump, serialNumber = "SN-1" })));
        var amcId = Id(amc);
        Assert.StartsWith("AMC", S(amc, "number"));
        Assert.Equal("Draft", S(amc, "state"));
        Assert.Equal("service_contract.self_approval", (await a.PostAsync($"{sc}/{amcId}/activate")).Code);
        Assert.Equal("Active", S(Ok(await approver.PostAsync($"{sc}/{amcId}/activate")), "status"));
        Assert.Equal("service_contract.state", (await a.PutAsync($"{sc}/{amcId}", Contract(c1, "2026-04-01", "2027-03-31", 1m, 2))).Code);

        // A second contract over all of the customer's equipment for overlapping days is refused.
        var wide = Id(Ok(await a.PostAsync(sc, Contract(c1, "2026-06-01", "2026-12-31", 5000m, null))));
        Assert.Equal("service_contract.overlap", (await approver.PostAsync($"{sc}/{wide}/activate")).Code);

        Assert.Single(Ok(await a.GetAsync($"{sc}/coverage?customerId={c1}&itemId={pump}&serial=sn-1&on=2026-12-01")).AsArray());
        Assert.Empty(Ok(await a.GetAsync($"{sc}/coverage?customerId={c1}&itemId={pump}&serial=SN-2&on=2026-12-01")).AsArray());

        object Ticket(Guid customer, string opened, string serial, string subject = "Pump noisy") => new
        {
            customerId = customer, subject, openedOn = opened, itemId = pump, serialNumber = serial, priority = "High", status = "Open", serviceContractId = amcId,
        };
        var tk = $"{co.Base}/crm/tickets";
        Assert.Equal("ticket.contract_cover", (await a.PostAsync(tk, Ticket(c1, "2026-12-01", "SN-2"))).Code);
        Assert.Equal("ticket.contract", (await a.PostAsync(tk, Ticket(c2, "2026-12-01", "SN-1"))).Code);
        Assert.Equal("ticket.contract_period", (await a.PostAsync(tk, Ticket(c1, "2027-05-01", "SN-1"))).Code);
        var t1 = Ok(await a.PostAsync(tk, Ticket(c1, "2026-11-10", "SN-1")));
        Assert.Equal(S(amc, "number"), S(t1, "contractRef"));
        Ok(await a.PostAsync(tk, Ticket(c1, "2026-12-01", "SN-1", "Seal leak")));
        Assert.Equal("ticket.contract_visits", (await a.PostAsync(tk, Ticket(c1, "2026-12-05", "SN-1", "Third visit"))).Code);
        // Resolving an existing ticket does not use another visit.
        Assert.Equal("Resolved", S(Ok(await a.PutAsync($"{tk}/{Id(t1)}", new { customerId = c1, subject = "Pump noisy", openedOn = "2026-11-10", itemId = pump,
            serialNumber = "SN-1", priority = "High", status = "Resolved", resolutionNotes = "Bearing replaced", serviceContractId = amcId })), "status"));
        var view = Ok(await viewer.GetAsync($"{sc}/{amcId}"));
        Assert.Equal(2, view["visitsUsed"]!.GetValue<int>());
        Assert.Equal(0, view["visitsLeft"]!.GetValue<int>());

        Assert.Contains(Ok(await viewer.GetAsync($"{sc}?expiringBy=2027-04-30")).AsArray(), x => Id(x!) == amcId);
        Assert.DoesNotContain(Ok(await viewer.GetAsync($"{sc}?expiringBy=2027-01-31")).AsArray(), x => Id(x!) == amcId);

        var renewal = Ok(await a.PostAsync($"{sc}/{amcId}/renew"));
        Assert.Equal("2027-04-01", S(renewal, "startDate"));
        Assert.Equal("2028-03-31", S(renewal, "endDate"));
        Assert.Equal(S(amc, "number"), S(renewal, "renewedFromNumber"));
        Assert.Equal("SN-1", S(renewal["items"]![0]!, "serialNumber"));
        Assert.Equal("service_contract.renewed", (await a.PostAsync($"{sc}/{amcId}/renew")).Code);
        Assert.Equal(Id(renewal), Ok(await a.GetAsync($"{sc}/{amcId}"))["renewedById"]!.GetValue<Guid>());
        Assert.Equal("Cancelled", S(Ok(await approver.PostAsync($"{sc}/{Id(renewal)}/cancel", new { reason = "Customer moving to a new model" })), "status"));

        await using var conn = new NpgsqlConnection(fx.ConnectionString);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand("UPDATE service_contracts SET contract_value = 1 WHERE id = @id", conn);
        cmd.Parameters.AddWithValue("id", amcId);
        Assert.Contains("ledger_integrity", (await Assert.ThrowsAsync<PostgresException>(() => cmd.ExecuteNonQueryAsync())).MessageText);
    }
}
