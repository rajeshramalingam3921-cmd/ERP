using System.Net;
using System.Text.Json.Nodes;
using Npgsql;

namespace Rajex.Tests.Integration;

/// <summary>Gap G6: production orders are put on hold, resumed and rescheduled, each with a reason and an audit trail.</summary>
[Collection("api")]
public class ProductionHoldTests(ApiFixture fx)
{
    private static Guid Id(JsonNode n) => n["id"]!.GetValue<Guid>();
    private static string S(JsonNode n, string p) => n[p]!.GetValue<string>();
    private static JsonNode Ok(ApiResult r) { r.EnsureOk(); return r.Body!; }
    private static JsonNode Created(ApiResult r) { r.EnsureStatus(HttpStatusCode.Created); return r.Body!; }

    [Fact]
    public async Task A_held_order_cannot_move_until_resumed_and_reschedules_are_audited()
    {
        var co = await fx.NewCompanyAsync(requireApproval: false);
        var company = Ok(await co.Admin.GetAsync(co.Base));
        Ok(await co.Admin.PutAsync(co.Base, new { name = S(company, "name"), stateCode = "33", requireJournalApproval = false,
            inventoryValuationMethod = "WeightedAverage", requireStockAdjustmentApproval = false }));
        var nos = Id(Ok(await co.Admin.GetAsync($"{co.Base}/units")).AsArray().Single(u => S(u!, "code") == "NOS")!);
        var wh = Id(Ok(await co.Admin.GetAsync($"{co.Base}/warehouses")).AsArray().Single(w => S(w!, "code") == "MAIN")!);
        var rm = Id(Created(await co.Admin.PostAsync($"{co.Base}/items", new { code = "RM", name = "Sheet", unitId = nos, type = "Stock", hsnCode = "7208", gstRate = 18m })));
        var fg = Id(Created(await co.Admin.PostAsync($"{co.Base}/items", new { code = "FG", name = "Box", unitId = nos, type = "Stock", hsnCode = "8538", gstRate = 18m })));
        var adj = Created(await co.Admin.PostAsync($"{co.Base}/stock-adjustments", new { warehouseId = wh, kind = "Opening", adjustmentDate = "2026-05-01", reason = "opening",
            lines = new[] { new { itemId = rm, quantity = 100m, unitCost = 10m } } }));
        Ok(await co.Admin.PostAsync($"{co.Base}/stock-adjustments/{Id(adj)}/submit"));
        var bom = Ok(await co.Admin.PostAsync($"{co.Base}/manufacturing/boms", new { code = "BOM-FG", name = "Box BOM", finishedItemId = fg, outputQuantity = 1m,
            isActive = true, lines = new[] { new { componentItemId = rm, quantity = 2m, scrapPercent = 0m } } }));
        var m = $"{co.Base}/manufacturing/orders";
        var draft = Created(await co.Admin.PostAsync(m, new { branchId = co.HeadOffice, bomId = Id(bom), sourceWarehouseId = wh, targetWarehouseId = wh,
            orderDate = "2026-05-10", plannedDate = "2026-05-15", plannedQuantity = 10m }));
        var order = Id(draft);
        var viewer = (await co.UserAsync("Viewer")).Api;
        var prod = (await co.UserAsync("Production")).Api;

        // A draft can be rescheduled but not held.
        Assert.Equal("production.state", (await co.Admin.PostAsync($"{m}/{order}/hold", new { reason = "x" })).Code);
        Assert.Equal("production.planned_date", (await co.Admin.PostAsync($"{m}/{order}/reschedule", new { plannedDate = "2026-05-01", reason = "earlier" })).Code);
        Assert.Equal(HttpStatusCode.BadRequest, (await co.Admin.PostAsync($"{m}/{order}/reschedule", new { plannedDate = "2026-05-20", reason = "" })).Status);
        var moved = Ok(await co.Admin.PostAsync($"{m}/{order}/reschedule", new { plannedDate = "2026-05-20", reason = "Customer moved delivery" }));
        Assert.Equal("2026-05-20", S(moved, "plannedDate"));
        Assert.Equal(1, moved["rescheduleCount"]!.GetValue<int>());
        Assert.Equal(1, Ok(await co.Admin.PostAsync($"{m}/{order}/reschedule", new { plannedDate = "2026-05-20", reason = "same" }))["rescheduleCount"]!.GetValue<int>());

        Ok(await co.Admin.PostAsync($"{m}/{order}/release"));
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.PostAsync($"{m}/{order}/hold", new { reason = "x" })).Status);
        var held = Ok(await co.Admin.PostAsync($"{m}/{order}/hold", new { reason = "Die broken" }));
        Assert.True(held["onHold"]!.GetValue<bool>());
        Assert.Equal("Die broken", S(held, "holdReason"));
        Ok(await co.Admin.PostAsync($"{m}/{order}/hold", new { reason = "again" })); // already held: no change
        Assert.Equal("Die broken", S(Ok(await viewer.GetAsync($"{m}/{order}")), "holdReason"));

        // Nothing moves while it is held.
        Assert.Equal("production.on_hold", (await co.Admin.PostAsync($"{m}/{order}/issue", new { issueDate = "2026-05-12" })).Code);
        Assert.Equal("production.on_hold", (await prod.PostAsync($"{m}/{order}/confirmations", new { confirmationDate = "2026-05-12", goodQuantity = 1m,
            scrapQuantity = 0m, reworkQuantity = 0m, setupMinutes = 0m, runMinutes = 10m, downtimeMinutes = 0m })).Code);

        var resumed = Ok(await co.Admin.PostAsync($"{m}/{order}/resume"));
        Assert.False(resumed["onHold"]!.GetValue<bool>());
        Ok(await co.Admin.PostAsync($"{m}/{order}/issue", new { issueDate = "2026-05-12" }));
        Ok(await co.Admin.PostAsync($"{m}/{order}/hold", new { reason = "Power cut" }));
        Assert.Equal("production.on_hold", (await co.Admin.PostAsync($"{m}/{order}/complete", new { completionDate = "2026-05-13", completedQuantity = 10m, scrapQuantity = 0m })).Code);
        Assert.Equal("2026-05-25", S(Ok(await co.Admin.PostAsync($"{m}/{order}/reschedule", new { plannedDate = "2026-05-25", reason = "Waiting for power" })), "plannedDate"));
        Ok(await co.Admin.PostAsync($"{m}/{order}/resume"));
        var done = Ok(await co.Admin.PostAsync($"{m}/{order}/complete", new { completionDate = "2026-05-13", completedQuantity = 10m, scrapQuantity = 0m }));
        Assert.Equal("Completed", S(done, "status"));
        Assert.Equal("production.state", (await co.Admin.PostAsync($"{m}/{order}/hold", new { reason = "late" })).Code);
        Assert.Equal("production.state", (await co.Admin.PostAsync($"{m}/{order}/reschedule", new { plannedDate = "2026-05-30", reason = "late" })).Code);

        // The database refuses a hold on a completed order; every step is in the audit log.
        await using var conn = new NpgsqlConnection(fx.ConnectionString);
        await conn.OpenAsync();
        await using (var bad = new NpgsqlCommand("UPDATE production_orders SET on_hold = true, hold_reason = 'x', held_at = now() WHERE id = @id", conn))
        {
            bad.Parameters.AddWithValue("id", order);
            Assert.Equal("23514", (await Assert.ThrowsAsync<PostgresException>(() => bad.ExecuteNonQueryAsync())).SqlState);
        }
        await using var logged = new NpgsqlCommand("SELECT action, count(*) FROM audit_logs WHERE company_id = @c AND action IN "
            + "('production_order.held','production_order.resumed','production_order.rescheduled') GROUP BY action ORDER BY action", conn);
        logged.Parameters.AddWithValue("c", co.Id);
        var counts = new Dictionary<string, long>();
        await using (var r = await logged.ExecuteReaderAsync()) while (await r.ReadAsync()) counts[r.GetString(0)] = r.GetInt64(1);
        Assert.Equal(new Dictionary<string, long> { ["production_order.held"] = 2, ["production_order.rescheduled"] = 2, ["production_order.resumed"] = 2 }, counts);
    }
}
