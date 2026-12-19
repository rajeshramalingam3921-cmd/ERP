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
}
