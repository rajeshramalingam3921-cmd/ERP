using System.Net;
using System.Text.Json.Nodes;

namespace Rajex.Tests.Integration;

/// <summary>P2.6: backflush at production completion and multi-level MRP.</summary>
[Collection("api")]
public class BackflushMrpTests(ApiFixture fx)
{
    private static Guid Id(JsonNode n) => n["id"]!.GetValue<Guid>();
    private static decimal D(JsonNode n, string p) => n[p]!.GetValue<decimal>();
    private static string S(JsonNode n, string p) => n[p]!.GetValue<string>();
    private static JsonNode OkBody(ApiResult r) { r.EnsureOk(); return r.Body!; }
    private static JsonNode CreatedBody(ApiResult r) { r.EnsureStatus(HttpStatusCode.Created); return r.Body!; }

    private sealed record Ctx(CompanyCtx Co, Guid Wh, Guid Nos);

    private async Task<Ctx> SetupAsync()
    {
        var co = await fx.NewCompanyAsync(requireApproval: false);
        var company = OkBody(await co.Admin.GetAsync(co.Base));
        OkBody(await co.Admin.PutAsync(co.Base, new { name = S(company, "name"), stateCode = "33", requireJournalApproval = false, requireStockAdjustmentApproval = false }));
        var wh = Id(OkBody(await co.Admin.GetAsync($"{co.Base}/warehouses")).AsArray().Single(w => S(w!, "code") == "MAIN")!);
        var nos = Id(OkBody(await co.Admin.GetAsync($"{co.Base}/units")).AsArray().Single(u => S(u!, "code") == "NOS")!);
        return new Ctx(co, wh, nos);
    }

    private static async Task<Guid> ItemAsync(Ctx c, string code) => Id(CreatedBody(await c.Co.Admin.PostAsync($"{c.Co.Base}/items", new
    {
        code, name = $"Item {code}", unitId = c.Nos, type = "Stock", hsnCode = "7326", gstRate = 18m, salesRate = 100m, incomeAccountId = c.Co.Accounts["4100"],
    })));

    private static async Task OpeningAsync(Ctx c, Guid item, decimal qty, decimal cost)
    {
        var adj = CreatedBody(await c.Co.Admin.PostAsync($"{c.Co.Base}/stock-adjustments", new
        {
            warehouseId = c.Wh, kind = "Opening", adjustmentDate = "2026-04-01", reason = "Opening", lines = new[] { new { itemId = item, quantity = qty, unitCost = cost } },
        }));
        OkBody(await c.Co.Admin.PostAsync($"{c.Co.Base}/stock-adjustments/{Id(adj)}/submit"));
    }

    private static async Task<JsonNode> BomAsync(Ctx c, string code, Guid fg, params (Guid Item, decimal Qty, decimal Scrap)[] lines) =>
        OkBody(await c.Co.Admin.PostAsync($"{c.Co.Base}/manufacturing/boms", new
        {
            code, name = code, finishedItemId = fg, outputQuantity = 1m, isActive = true,
            lines = lines.Select(l => new { componentItemId = l.Item, quantity = l.Qty, scrapPercent = l.Scrap }).ToArray(),
        }));

    private static async Task<JsonNode> ReleasedOrderAsync(Ctx c, JsonNode bom, decimal qty)
    {
        var mo = CreatedBody(await c.Co.Admin.PostAsync($"{c.Co.Base}/manufacturing/orders", new
        {
            branchId = c.Co.HeadOffice, bomId = Id(bom), sourceWarehouseId = c.Wh, targetWarehouseId = c.Wh, orderDate = "2026-05-10", plannedQuantity = qty,
        }));
        return OkBody(await c.Co.Admin.PostAsync($"{c.Co.Base}/manufacturing/orders/{Id(mo)}/release"));
    }

    private static async Task<decimal> BalanceAsync(CompanyCtx co, string account)
    {
        var tb = OkBody(await co.Admin.GetAsync($"{co.Base}/reports/trial-balance?from=2026-04-01&to=2027-03-31"));
        var row = tb["rows"]!.AsArray().FirstOrDefault(r => S(r!, "code") == account);
        return row is null ? 0m : D(row, "closingDebit") - D(row, "closingCredit");
    }

    [PgFact]
    public async Task Backflush_issues_components_for_the_quantity_produced_and_reverses_cleanly()
    {
        var c = await SetupAsync();
        var co = c.Co;
        var rm = await ItemAsync(c, "RM-1");
        var fg = await ItemAsync(c, "FG-1");
        await OpeningAsync(c, rm, 100m, 10m);
        var bom = await BomAsync(c, "BOM-FG1", fg, (rm, 2m, 10m)); // 2.2 per unit with scrap
        var mo = await ReleasedOrderAsync(c, bom, 10m);
        Assert.Equal(22m, D(mo["components"]![0]!, "plannedQuantity"));
        var url = $"{co.Base}/manufacturing/orders/{Id(mo)}/complete";

        // Without backflush, a released order still needs its materials issued first.
        Assert.Equal("production.state", (await co.Admin.PostAsync(url, new { completionDate = "2026-05-11", completedQuantity = 8m })).Code);
        var viewer = (await co.UserAsync("Viewer")).Api;
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.PostAsync(url, new { completionDate = "2026-05-11", completedQuantity = 8m, backflush = true })).Status);

        // 8 good + 1 scrap = 9 of 10 planned: 22 × 0.9 = 19.8 RM issued at 10 = 198.
        var done = OkBody(await co.Admin.PostAsync(url, new { completionDate = "2026-05-11", completedQuantity = 8m, scrapQuantity = 1m, backflush = true }));
        Assert.Equal("Completed", S(done, "status"));
        Assert.True(done["backflushed"]!.GetValue<bool>());
        Assert.Equal(19.8m, D(done["components"]![0]!, "issuedQuantity"));
        Assert.Equal(198m, D(done, "actualMaterialCost"));
        Assert.Equal(198m, D(done, "totalProductionCost"));
        Assert.Equal(24.75m, D(done, "unitCost"));
        Assert.Equal(0m, await BalanceAsync(co, "1148"));   // WIP in and out in one step
        Assert.Equal(1000m, await BalanceAsync(co, "1140")); // 802 RM + 198 FG
        var stock = OkBody(await co.Admin.GetAsync($"{co.Base}/inventory/stock-summary?asOf=2027-03-31"))["rows"]!.AsArray();
        Assert.Equal(80.2m, D(stock.Single(r => r!["itemId"]!.GetValue<Guid>() == rm)!, "quantity"));
        Assert.Equal(8m, D(stock.Single(r => r!["itemId"]!.GetValue<Guid>() == fg)!, "quantity"));
        // A retry returns the completed order unchanged.
        Assert.Equal(198m, D(OkBody(await co.Admin.PostAsync(url, new { completionDate = "2026-05-11", completedQuantity = 8m, scrapQuantity = 1m, backflush = true })), "actualMaterialCost"));

        // An order whose materials were already issued cannot be backflushed.
        var mo2 = await ReleasedOrderAsync(c, bom, 5m);
        OkBody(await co.Admin.PostAsync($"{co.Base}/manufacturing/orders/{Id(mo2)}/issue", new { issueDate = "2026-05-10" }));
        Assert.Equal("production.backflush_state", (await co.Admin.PostAsync($"{co.Base}/manufacturing/orders/{Id(mo2)}/complete",
            new { completionDate = "2026-05-11", completedQuantity = 5m, backflush = true })).Code);

        // Cancelling the backflushed order puts the components back and removes the finished goods.
        var cancelled = OkBody(await co.Admin.PostAsync($"{co.Base}/manufacturing/orders/{Id(mo)}/cancel", new { reversalDate = "2026-05-12", reason = "Rework" }));
        Assert.Equal("Cancelled", S(cancelled, "status"));
        stock = OkBody(await co.Admin.GetAsync($"{co.Base}/inventory/stock-summary?asOf=2027-03-31"))["rows"]!.AsArray();
        Assert.Equal(89m, D(stock.Single(r => r!["itemId"]!.GetValue<Guid>() == rm)!, "quantity")); // 100 − 11 issued to the second order
    }

    [PgFact]
    public async Task Mrp_explodes_through_sub_assemblies_and_bom_loops_are_refused()
    {
        var c = await SetupAsync();
        var co = c.Co;
        var fg = await ItemAsync(c, "FG-A");
        var sub = await ItemAsync(c, "SUB-A");
        var rm = await ItemAsync(c, "RM-A");
        await OpeningAsync(c, sub, 4m, 50m);
        await BomAsync(c, "BOM-FGA", fg, (sub, 2m, 0m));
        var subBom = await BomAsync(c, "BOM-SUBA", sub, (rm, 3m, 0m));

        // A loop at any depth is refused: RM-A ← SUB-A ← FG-A, so FG-A cannot be a component of RM-A.
        var loop = await co.Admin.PostAsync($"{co.Base}/manufacturing/boms", new
        {
            code = "BOM-LOOP", name = "Loop", finishedItemId = rm, outputQuantity = 1m, isActive = true, lines = new[] { new { componentItemId = fg, quantity = 1m, scrapPercent = 0m } },
        });
        Assert.Equal("bom.circular", loop.Code);

        // Demand: 5 FG-A on an approved sales order; 2 SUB-A on a released production order (its 6 RM-A not yet issued).
        var customer = await co.CustomerAsync();
        var so = CreatedBody(await co.Admin.PostAsync($"{co.Base}/sales-orders", new
        {
            branchId = co.HeadOffice, customerId = customer, orderDate = "2026-05-01",
            lines = new[] { new { itemId = fg, quantity = 5m, rate = 100m, discountPercent = 0m, gstRate = 18m } },
        }));
        Assert.Equal("Approved", S(OkBody(await co.Admin.PostAsync($"{co.Base}/sales-orders/{Id(so)}/submit")), "status"));
        await ReleasedOrderAsync(c, subBom, 2m);

        var mrp = OkBody(await co.Admin.GetAsync($"{co.Base}/manufacturing/mrp"));
        JsonNode Row(string code) => mrp["rows"]!.AsArray().Single(r => S(r!, "itemCode") == code)!;
        Assert.Equal(3, mrp["levels"]!.GetValue<int>());
        var f = Row("FG-A");
        Assert.Equal(0, f["level"]!.GetValue<int>());
        Assert.Equal(5m, D(f, "netShortage"));
        Assert.Equal("Manufacture", S(f, "suggestedAction"));
        var s = Row("SUB-A");                                    // needs 10, has 4 on hand + 2 on order
        Assert.Equal(1, s["level"]!.GetValue<int>());
        Assert.Equal(10m, D(s, "bomComponentDemand"));
        Assert.Equal(4m, D(s, "netShortage"));
        Assert.Equal("FG-A", s["drivenBy"]![0]!.GetValue<string>());
        var r = Row("RM-A");                                     // 4 SUB × 3 = 12 dependent + 6 for the released order
        Assert.Equal(2, r["level"]!.GetValue<int>());
        Assert.Equal(12m, D(r, "bomComponentDemand"));
        Assert.Equal(6m, D(r, "productionComponentDemand"));
        Assert.Equal(18m, D(r, "netShortage"));
        Assert.Equal("Purchase", S(r, "suggestedAction"));
        Assert.Equal("SUB-A", r["drivenBy"]![0]!.GetValue<string>());

        var csv = await co.Admin.GetAsync($"{co.Base}/manufacturing/mrp?format=csv");
        Assert.Equal(HttpStatusCode.OK, csv.Status);
    }
}
