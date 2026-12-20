using System.Net;
using System.Text.Json.Nodes;

namespace Rajex.Tests.Integration;

/// <summary>Work-centre capacity planning and production scheduling (Module 06 PP).</summary>
[Collection("api")]
public class CapacityPlanningTests(ApiFixture fx)
{
    private static Guid Id(JsonNode n) => n["id"]!.GetValue<Guid>();
    private static decimal D(JsonNode n, string p) => n[p]!.GetValue<decimal>();
    private static int I(JsonNode n, string p) => n[p]!.GetValue<int>();
    private static string S(JsonNode n, string p) => n[p]!.GetValue<string>();
    private static JsonNode Ok(ApiResult r) { r.EnsureOk(); return r.Body!; }
    private static JsonNode Created(ApiResult r) { r.EnsureStatus(HttpStatusCode.Created); return r.Body!; }

    [PgFact]
    public async Task Permissions_module_switch_and_validation_are_enforced()
    {
        var co = await fx.NewCompanyAsync(requireApproval: false);
        var hr = (await co.UserAsync("HR")).Api;
        var viewer = (await co.UserAsync("Viewer")).Api;
        var url = $"{co.Base}/manufacturing/capacity-plan";

        // HR lacks inventory.view -> 403.
        Assert.Equal(HttpStatusCode.Forbidden, (await hr.GetAsync(url)).Status);

        // Viewer has inventory.view -> 200 with default 14-day window (today .. today+13).
        var def = Ok(await viewer.GetAsync(url));
        var from = DateOnly.Parse(S(def, "from"));
        var to = DateOnly.Parse(S(def, "to"));
        Assert.Equal(13, to.DayNumber - from.DayNumber);

        // Date and filter validation.
        Assert.Equal("capacity.dates", (await viewer.GetAsync($"{url}?from=2026-05-20&to=2026-05-10")).Code);
        Assert.Equal("capacity.range", (await viewer.GetAsync($"{url}?from=2026-05-01&to=2026-12-01")).Code);
        Assert.Equal("capacity.branch", (await viewer.GetAsync($"{url}?from=2026-05-10&to=2026-05-20&branchId={Guid.NewGuid()}")).Code);
        Assert.Equal("capacity.work_centre", (await viewer.GetAsync($"{url}?from=2026-05-10&to=2026-05-20&workCentreId={Guid.NewGuid()}")).Code);

        // Disabling PP module blocks the capacity-plan route with module.disabled.
        Ok(await co.Admin.PutAsync($"{co.Base}/modules", new { disabled = new[] { "PP" } }));
        var disabled = await co.Admin.GetAsync(url);
        Assert.Equal(HttpStatusCode.Forbidden, disabled.Status);
        Assert.Equal("module.disabled", disabled.Code);

        // Re-enabling PP restores access.
        Ok(await co.Admin.PutAsync($"{co.Base}/modules", new { disabled = Array.Empty<string>() }));
        Ok(await viewer.GetAsync(url));
    }

    [PgFact]
    public async Task Capacity_plan_detects_overload_deducts_confirmations_clears_on_reschedule_flags_unrouted_and_exports_csv()
    {
        var co = await fx.NewCompanyAsync(requireApproval: false);
        var company = Ok(await co.Admin.GetAsync(co.Base));
        Ok(await co.Admin.PutAsync(co.Base, new
        {
            name = S(company, "name"),
            stateCode = "33",
            requireJournalApproval = false,
            inventoryValuationMethod = "WeightedAverage",
            requireStockAdjustmentApproval = false,
        }));

        var nos = Id(Ok(await co.Admin.GetAsync($"{co.Base}/units")).AsArray().Single(u => S(u!, "code") == "NOS")!);
        var wh = Id(Ok(await co.Admin.GetAsync($"{co.Base}/warehouses")).AsArray().Single(w => S(w!, "code") == "MAIN")!);
        var rm = Id(Created(await co.Admin.PostAsync($"{co.Base}/items", new { code = "RM-BAR", name = "Steel Bar", unitId = nos, type = "Stock", hsnCode = "7214", gstRate = 18m })));
        var fgRouted = Id(Created(await co.Admin.PostAsync($"{co.Base}/items", new { code = "FG-SHAFT", name = "Machined Shaft", unitId = nos, type = "Stock", hsnCode = "8483", gstRate = 18m })));
        var fgUnrouted = Id(Created(await co.Admin.PostAsync($"{co.Base}/items", new { code = "FG-BRKT", name = "Simple Bracket", unitId = nos, type = "Stock", hsnCode = "8302", gstRate = 18m })));

        var m = $"{co.Base}/manufacturing";
        var prod = (await co.UserAsync("Production")).Api;

        // Work centre: 4 hours/day = 240 min/day.
        var wcId = Id(Ok(await prod.PostAsync($"{m}/work-centres", new { code = "CNC", name = "CNC Lathe 1", costRatePerHour = 600m, capacityHoursPerDay = 4m })));

        // Routed BOM: 30m setup + 20m/unit (qty 10 -> 230m per order).
        var bomRouted = Id(Ok(await co.Admin.PostAsync($"{m}/boms", new
        {
            code = "BOM-SHAFT",
            name = "Shaft BOM",
            finishedItemId = fgRouted,
            outputQuantity = 1m,
            isActive = true,
            lines = new[] { new { componentItemId = rm, quantity = 2m, scrapPercent = 0m } },
        })));
        var routing = Ok(await prod.PutAsync($"{m}/boms/{bomRouted}/routing", new
        {
            operations = new[]
            {
                new { sequence = 10, workCentreId = wcId, description = "CNC Turning", setupMinutes = 30m, runMinutesPerUnit = 20m },
            },
        }));
        var op10Id = Id(routing["operations"]!.AsArray().Single()!);

        // Unrouted BOM (no routing operations attached).
        var bomUnrouted = Id(Ok(await co.Admin.PostAsync($"{m}/boms", new
        {
            code = "BOM-BRKT",
            name = "Bracket BOM",
            finishedItemId = fgUnrouted,
            outputQuantity = 1m,
            isActive = true,
            lines = new[] { new { componentItemId = rm, quantity = 1m, scrapPercent = 0m } },
        })));

        // Two released orders of qty 10 each on 2026-05-15 -> 230m + 230m = 460m > 240m (overloaded!).
        var mo1 = Id(Created(await co.Admin.PostAsync($"{m}/orders", new
        {
            branchId = co.HeadOffice, bomId = bomRouted, sourceWarehouseId = wh, targetWarehouseId = wh,
            orderDate = "2026-05-10", plannedDate = "2026-05-15", plannedQuantity = 10m,
        })));
        Ok(await co.Admin.PostAsync($"{m}/orders/{mo1}/release"));

        var mo2 = Id(Created(await co.Admin.PostAsync($"{m}/orders", new
        {
            branchId = co.HeadOffice, bomId = bomRouted, sourceWarehouseId = wh, targetWarehouseId = wh,
            orderDate = "2026-05-10", plannedDate = "2026-05-15", plannedQuantity = 10m,
        })));
        Ok(await co.Admin.PostAsync($"{m}/orders/{mo2}/release"));

        // One released unrouted order on 2026-05-15.
        var moUnrouted = Id(Created(await co.Admin.PostAsync($"{m}/orders", new
        {
            branchId = co.HeadOffice, bomId = bomUnrouted, sourceWarehouseId = wh, targetWarehouseId = wh,
            orderDate = "2026-05-10", plannedDate = "2026-05-15", plannedQuantity = 5m,
        })));
        Ok(await co.Admin.PostAsync($"{m}/orders/{moUnrouted}/release"));

        // One overdue released order before the planning horizon (2026-05-05 < 2026-05-14).
        var moOverdue = Id(Created(await co.Admin.PostAsync($"{m}/orders", new
        {
            branchId = co.HeadOffice, bomId = bomRouted, sourceWarehouseId = wh, targetWarehouseId = wh,
            orderDate = "2026-05-01", plannedDate = "2026-05-05", plannedQuantity = 2m,
        })));
        Ok(await co.Admin.PostAsync($"{m}/orders/{moOverdue}/release"));

        // One draft order inside the horizon (qty 3 -> 30 + 60 = 90m) — excluded unless includeDrafts=true.
        Created(await co.Admin.PostAsync($"{m}/orders", new
        {
            branchId = co.HeadOffice, bomId = bomRouted, sourceWarehouseId = wh, targetWarehouseId = wh,
            orderDate = "2026-05-10", plannedDate = "2026-05-18", plannedQuantity = 3m,
        }));

        var planUrl = $"{m}/capacity-plan?from=2026-05-14&to=2026-05-20";
        var initial = Ok(await co.Admin.GetAsync(planUrl));
        var summary = initial["summary"]!;
        Assert.Equal(1, I(summary, "activeWorkCentres"));
        Assert.Equal(2, I(summary, "scheduledOrders"));
        Assert.Equal(0, I(summary, "onHoldOrders"));
        Assert.Equal(1, I(summary, "overdueOrders"));
        Assert.Equal(1, I(summary, "ordersWithoutRouting"));
        Assert.Equal(1, I(summary, "overloadedBuckets"));
        Assert.Equal(1680m, D(summary, "totalAvailableMinutes")); // 7 days × 240m
        Assert.Equal(460m, D(summary, "totalLoadMinutes"));

        var bucket = initial["dailyLoad"]!.AsArray().Single()!;
        Assert.Equal("CNC", S(bucket, "workCentreCode"));
        Assert.Equal("2026-05-15", S(bucket, "date"));
        Assert.Equal(240m, D(bucket, "availableMinutes"));
        Assert.Equal(460m, D(bucket, "scheduledMinutes"));
        Assert.True(D(bucket, "utilisationPercent") > 100m);
        Assert.Equal(191.7m, D(bucket, "utilisationPercent"));
        Assert.True(bucket["isOverloaded"]!.GetValue<bool>());
        Assert.Equal(2, bucket["orders"]!.AsArray().Count);

        var unroutedRow = initial["ordersWithoutRouting"]!.AsArray().Single()!;
        Assert.Equal(moUnrouted, unroutedRow["orderId"]!.GetValue<Guid>());
        Assert.Equal("FG-BRKT", S(unroutedRow, "finishedItemCode"));

        // Including drafts adds the 90m draft order on 2026-05-18.
        var withDrafts = Ok(await co.Admin.GetAsync($"{planUrl}&includeDrafts=true"));
        Assert.Equal(3, I(withDrafts["summary"]!, "scheduledOrders"));
        Assert.Equal(550m, D(withDrafts["summary"]!, "totalLoadMinutes"));

        // Confirm 30m setup + 80m run (= 110m) on mo1; also confirm + cancel a 50m mistake to ensure cancelled confirmations are ignored.
        Created(await prod.PostAsync($"{m}/orders/{mo1}/confirmations", new
        {
            routingOperationId = op10Id, confirmationDate = "2026-05-11",
            goodQuantity = 4m, scrapQuantity = 0m, reworkQuantity = 0m,
            setupMinutes = 30m, runMinutes = 80m, downtimeMinutes = 0m,
        }));
        var mistake = Created(await prod.PostAsync($"{m}/orders/{mo1}/confirmations", new
        {
            routingOperationId = op10Id, confirmationDate = "2026-05-11",
            goodQuantity = 1m, scrapQuantity = 0m, reworkQuantity = 0m,
            setupMinutes = 0m, runMinutes = 50m, downtimeMinutes = 0m,
        }));
        Ok(await prod.PostAsync($"{m}/confirmations/{Id(mistake)}/cancel", new { reason = "Duplicate entry" }));

        var afterConfirm = Ok(await co.Admin.GetAsync(planUrl));
        // mo1 remaining = 230 - 110 = 120m; mo2 = 230m -> 350m total on 2026-05-15 (still > 240m).
        Assert.Equal(350m, D(afterConfirm["summary"]!, "totalLoadMinutes"));
        Assert.Equal(1, I(afterConfirm["summary"]!, "overloadedBuckets"));

        // Reschedule mo2 to the next day (2026-05-16) -> resolves the overload!
        Ok(await co.Admin.PostAsync($"{m}/orders/{mo2}/reschedule", new
        {
            plannedDate = "2026-05-16",
            reason = "Level CNC daily load",
        }));

        // Put mo1 on hold to verify on-hold visibility in summary and schedule.
        Ok(await co.Admin.PostAsync($"{m}/orders/{mo1}/hold", new { reason = "Fixture inspection" }));

        var afterReschedule = Ok(await co.Admin.GetAsync(planUrl));
        Assert.Equal(0, I(afterReschedule["summary"]!, "overloadedBuckets"));
        Assert.Equal(1, I(afterReschedule["summary"]!, "onHoldOrders"));
        Assert.Equal(350m, D(afterReschedule["summary"]!, "totalLoadMinutes"));

        var buckets = afterReschedule["dailyLoad"]!.AsArray();
        Assert.Equal(2, buckets.Count);
        Assert.Equal("2026-05-15", S(buckets[0]!, "date"));
        Assert.Equal(120m, D(buckets[0]!, "scheduledMinutes"));
        Assert.False(buckets[0]!["isOverloaded"]!.GetValue<bool>());
        Assert.Equal("2026-05-16", S(buckets[1]!, "date"));
        Assert.Equal(230m, D(buckets[1]!, "scheduledMinutes"));
        Assert.False(buckets[1]!["isOverloaded"]!.GetValue<bool>());

        var slot1 = afterReschedule["schedule"]!.AsArray().Single(s => s!["orderId"]!.GetValue<Guid>() == mo1)!;
        Assert.True(slot1["onHold"]!.GetValue<bool>());
        Assert.Equal(120m, D(slot1, "remainingMinutes"));
        var slot2 = afterReschedule["schedule"]!.AsArray().Single(s => s!["orderId"]!.GetValue<Guid>() == mo2)!;
        Assert.Equal(1, I(slot2, "rescheduleCount"));
        Assert.Equal("2026-05-16", S(slot2, "plannedDate"));

        // CSV export returns 200 text/csv with real scheduled rows.
        using var csvRes = await co.Admin.Http.GetAsync($"{planUrl}&format=csv");
        Assert.Equal(HttpStatusCode.OK, csvRes.StatusCode);
        Assert.Equal("text/csv", csvRes.Content.Headers.ContentType!.MediaType);
        var csv = await csvRes.Content.ReadAsStringAsync();
        Assert.Contains("Work Centre", csv);
        Assert.Contains("CNC", csv);
        Assert.Contains("FG-SHAFT", csv);
        Assert.Contains("CNC Turning", csv);
    }
}
