using System.Net;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Rajex.Infrastructure.Persistence;

namespace Rajex.Tests.Integration;

/// <summary>P2.13: standard cost roll-up, release by a second person, and variance against actuals.</summary>
[Collection("api")]
public class StandardCostTests(ApiFixture fx)
{
    private static Guid Id(JsonNode n) => n["id"]!.GetValue<Guid>();
    private static decimal D(JsonNode n, string p) => n[p]!.GetValue<decimal>();
    private static string S(JsonNode n, string p) => n[p]!.GetValue<string>();
    private static JsonNode OkBody(ApiResult r) { r.EnsureOk(); return r.Body!; }
    private static JsonNode CreatedBody(ApiResult r) { r.EnsureStatus(HttpStatusCode.Created); return r.Body!; }

    [PgFact]
    public async Task Roll_up_release_and_variance()
    {
        var co = await fx.NewCompanyAsync(requireApproval: false);
        var company = OkBody(await co.Admin.GetAsync(co.Base));
        OkBody(await co.Admin.PutAsync(co.Base, new { name = S(company, "name"), stateCode = "33", requireJournalApproval = false, requireStockAdjustmentApproval = false }));
        var wh = Id(OkBody(await co.Admin.GetAsync($"{co.Base}/warehouses")).AsArray().Single(w => S(w!, "code") == "MAIN")!);
        var nos = Id(OkBody(await co.Admin.GetAsync($"{co.Base}/units")).AsArray().Single(u => S(u!, "code") == "NOS")!);
        async Task<Guid> Item(string code) => Id(CreatedBody(await co.Admin.PostAsync($"{co.Base}/items", new
        {
            code, name = $"Item {code}", unitId = nos, type = "Stock", hsnCode = "7326", gstRate = 18m, salesRate = 100m, incomeAccountId = co.Accounts["4100"],
        })));
        async Task Opening(Guid item, decimal qty, decimal cost)
        {
            var adj = CreatedBody(await co.Admin.PostAsync($"{co.Base}/stock-adjustments", new
            {
                warehouseId = wh, kind = "Opening", adjustmentDate = "2026-04-01", reason = "Opening", lines = new[] { new { itemId = item, quantity = qty, unitCost = cost } },
            }));
            OkBody(await co.Admin.PostAsync($"{co.Base}/stock-adjustments/{Id(adj)}/submit"));
        }
        var rm1 = await Item("RM-1");
        var rm2 = await Item("RM-2");
        var fg = await Item("FG-1");
        await Opening(rm1, 100m, 10m);
        var m = $"{co.Base}/manufacturing";
        var bom = Id(OkBody(await co.Admin.PostAsync($"{m}/boms", new
        {
            code = "BOM-FG1", name = "FG", finishedItemId = fg, outputQuantity = 1m, standardOverhead = 3m, isActive = true,
            lines = new[] { new { componentItemId = rm1, quantity = 2m, scrapPercent = 10m }, new { componentItemId = rm2, quantity = 1m, scrapPercent = 0m } },
        })));
        var cut = Id(OkBody(await co.Admin.PostAsync($"{m}/work-centres", new { code = "CUT", name = "Laser", costRatePerHour = 600m, capacityHoursPerDay = 8m })));
        OkBody(await co.Admin.PutAsync($"{m}/boms/{bom}/routing", new { operations = new[] {
            new { sequence = 10, workCentreId = cut, description = "Cut", setupMinutes = 10m, runMinutesPerUnit = 6m } } }));

        var url = $"{co.Base}/standard-costs";
        var store = (await co.UserAsync("Storekeeper")).Api;
        var approver = (await co.UserAsync("Approver")).Api;
        var viewer = (await co.UserAsync("Viewer")).Api;
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.PostAsync($"{url}/roll-up", new { itemId = fg, effectiveFrom = "2026-04-01", lotSize = 10m })).Status);
        Assert.Equal("standard_cost.lot_size", (await store.PostAsync($"{url}/roll-up", new { itemId = fg, effectiveFrom = "2026-04-01", lotSize = 0m })).Code);
        Assert.Equal("standard_cost.no_bom", (await store.PostAsync($"{url}/roll-up", new { itemId = rm1, effectiveFrom = "2026-04-01", lotSize = 1m })).Code);

        // RM-2 has no stock, receipt or standard: its line is uncosted and the standard cannot be released.
        var first = CreatedBody(await store.PostAsync($"{url}/roll-up", new { itemId = fg, effectiveFrom = "2026-04-01", lotSize = 10m }));
        Assert.True(first["hasMissingCosts"]!.GetValue<bool>());
        Assert.Equal("standard_cost.missing_cost", (await approver.PostAsync($"{url}/{Id(first)}/release")).Code);
        OkBody(await store.PostAsync($"{url}/{Id(first)}/cancel"));

        // A hand-entered standard for RM-2 (released by someone else) fills the gap.
        var rm2Std = CreatedBody(await store.PostAsync(url, new { itemId = rm2, effectiveFrom = "2026-04-01", materialCost = 5m, conversionCost = 0m, overheadCost = 0m }));
        Assert.Equal(HttpStatusCode.Forbidden, (await store.PostAsync($"{url}/{Id(rm2Std)}/release")).Status);
        Assert.Equal("Released", S(OkBody(await approver.PostAsync($"{url}/{Id(rm2Std)}/release")), "status"));

        // FG: RM-1 2.2 × 10 (moving average) + RM-2 1 × 5 (standard) = 27; cut (10/10 + 6) min × 10/min = 70; overhead 3. Total 100.
        var std = CreatedBody(await store.PostAsync($"{url}/roll-up", new { itemId = fg, effectiveFrom = "2026-04-01", lotSize = 10m }));
        Assert.Equal(27m, D(std, "materialCost"));
        Assert.Equal(70m, D(std, "conversionCost"));
        Assert.Equal(3m, D(std, "overheadCost"));
        Assert.Equal(100m, D(std, "totalCost"));
        var lines = std["lines"]!.AsArray();
        Assert.Equal("MovingAverage", S(lines.Single(l => l!["componentCode"]?.GetValue<string>() == "RM-1")!, "costSource"));
        Assert.Equal("Standard", S(lines.Single(l => l!["componentCode"]?.GetValue<string>() == "RM-2")!, "costSource"));

        // The preparer cannot release their own standard, even with inventory.approve.
        var adminStd = CreatedBody(await co.Admin.PostAsync($"{url}/roll-up", new { itemId = fg, effectiveFrom = "2026-04-02", lotSize = 10m }));
        Assert.Equal("standard_cost.self_release", (await co.Admin.PostAsync($"{url}/{Id(adminStd)}/release")).Code);
        OkBody(await co.Admin.PostAsync($"{url}/{Id(adminStd)}/cancel"));

        var released = OkBody(await approver.PostAsync($"{url}/{Id(std)}/release"));
        Assert.Equal("Released", S(released, "status"));
        Assert.Equal("Released", S(OkBody(await approver.PostAsync($"{url}/{Id(std)}/release")), "status")); // retry is harmless
        Assert.Equal("standard_cost.state", (await store.PostAsync($"{url}/{Id(std)}/cancel")).Code);
        var dup = CreatedBody(await store.PostAsync($"{url}/roll-up", new { itemId = fg, effectiveFrom = "2026-04-01", lotSize = 10m }));
        Assert.Equal("standard_cost.duplicate", (await approver.PostAsync($"{url}/{Id(dup)}/release")).Code);
        Assert.Single(OkBody(await viewer.GetAsync($"{url}?itemId={fg}&status=Released")).AsArray());

        // The database refuses changes to a released standard.
        using (var scope = fx.Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<RajexDbContext>();
            var ex = await Assert.ThrowsAsync<PostgresException>(() => db.Database.ExecuteSqlRawAsync("UPDATE standard_costs SET total_cost = 1 WHERE id = {0}", Id(std)));
            Assert.Contains("ledger_integrity", ex.MessageText);
            ex = await Assert.ThrowsAsync<PostgresException>(() => db.Database.ExecuteSqlRawAsync("DELETE FROM standard_cost_lines WHERE standard_cost_id = {0}", Id(std)));
            Assert.Contains("ledger_integrity", ex.MessageText);
        }

        // Produce 10 FG with backflush: production variance = actual receipt value − 10 × 100.
        await Opening(rm2, 50m, 6m);
        var mo = CreatedBody(await co.Admin.PostAsync($"{m}/orders", new
        {
            branchId = co.HeadOffice, bomId = bom, sourceWarehouseId = wh, targetWarehouseId = wh, orderDate = "2026-05-10", plannedQuantity = 10m,
        }));
        OkBody(await co.Admin.PostAsync($"{m}/orders/{Id(mo)}/release"));
        var done = OkBody(await co.Admin.PostAsync($"{m}/orders/{Id(mo)}/complete", new { completionDate = "2026-05-11", completedQuantity = 10m, overheadCost = 0m, backflush = true }));
        var actual = D(done, "totalProductionCost");

        Assert.Equal("report.dates", (await co.Admin.GetAsync($"{co.Base}/reports/standard-cost-variance?from=2026-05-31&to=2026-05-01")).Code);
        var rep = OkBody(await co.Admin.GetAsync($"{co.Base}/reports/standard-cost-variance?from=2026-05-01&to=2026-05-31"));
        var row = rep["rows"]!.AsArray().Single()!;
        Assert.Equal("Production", S(row, "kind"));
        Assert.Equal(10m, D(row, "quantity"));
        Assert.Equal(1000m, D(row, "standardValue"));
        Assert.Equal(actual, D(row, "actualValue"));
        Assert.Equal(actual - 1000m, D(rep, "productionVariance"));
        Assert.Equal(0m, D(rep, "purchasePriceVariance"));
        Assert.Contains("Production", await co.Admin.Http.GetStringAsync($"{co.Base}/reports/standard-cost-variance?from=2026-05-01&to=2026-05-31&format=csv"));
        Assert.Equal(HttpStatusCode.Forbidden, (await store.GetAsync($"{co.Base}/reports/standard-cost-variance?from=2026-05-01&to=2026-05-31")).Status);
    }
}
