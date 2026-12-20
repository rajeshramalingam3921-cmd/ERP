using System.Net;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Rajex.Infrastructure.Persistence;

namespace Rajex.Tests.Integration;

/// <summary>P2.16: hard material reservations for production orders and maintenance work orders.</summary>
[Collection("api")]
public class MaterialReservationTests(ApiFixture fx)
{
    private static Guid Id(JsonNode n) => n["id"]!.GetValue<Guid>();
    private static decimal D(JsonNode n, string p) => n[p]!.GetValue<decimal>();
    private static string S(JsonNode n, string p) => n[p]!.GetValue<string>();
    private static JsonNode OkBody(ApiResult r) { r.EnsureOk(); return r.Body!; }
    private static JsonNode CreatedBody(ApiResult r) { r.EnsureStatus(HttpStatusCode.Created); return r.Body!; }

    private sealed record Ctx(CompanyCtx Co, Guid Wh, Guid Nos);

    private async Task<Ctx> SetupAsync(bool hard = true)
    {
        var co = await fx.NewCompanyAsync(requireApproval: false);
        var company = OkBody(await co.Admin.GetAsync(co.Base));
        OkBody(await co.Admin.PutAsync(co.Base, new
        {
            name = S(company, "name"), stateCode = "33", requireJournalApproval = false, requireStockAdjustmentApproval = false, hardStockReservations = hard,
        }));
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

    private static async Task<JsonNode> ReleasedOrderAsync(Ctx c, JsonNode bom, decimal qty)
    {
        var mo = CreatedBody(await c.Co.Admin.PostAsync($"{c.Co.Base}/manufacturing/orders", new
        {
            branchId = c.Co.HeadOffice, bomId = Id(bom), sourceWarehouseId = c.Wh, targetWarehouseId = c.Wh, orderDate = "2026-05-10", plannedQuantity = qty,
        }));
        return OkBody(await c.Co.Admin.PostAsync($"{c.Co.Base}/manufacturing/orders/{Id(mo)}/release"));
    }

    private static async Task<decimal> OpenReservedAsync(Ctx c, Guid item) =>
        OkBody(await c.Co.Admin.GetAsync($"{c.Co.Base}/material-reservations?itemId={item}&openOnly=true")).AsArray().Sum(r => D(r!, "remaining"));

    [PgFact]
    public async Task Production_and_maintenance_reservations_hold_stock_against_other_orders()
    {
        var c = await SetupAsync();
        var co = c.Co;
        var rm = await ItemAsync(c, "RM-R");
        var fg = await ItemAsync(c, "FG-R");
        await OpeningAsync(c, rm, 10m, 10m);
        var bom = OkBody(await co.Admin.PostAsync($"{co.Base}/manufacturing/boms", new
        {
            code = "BOM-R", name = "BOM-R", finishedItemId = fg, outputQuantity = 1m, isActive = true,
            lines = new[] { new { componentItemId = rm, quantity = 4m, scrapPercent = 0m } },
        }));

        // PO1 needs 8 of the 10 on hand.
        var po1 = await ReleasedOrderAsync(c, bom, 2m);
        var store = (await co.UserAsync("Storekeeper")).Api;
        var viewer = (await co.UserAsync("Viewer")).Api;
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.PostAsync($"{co.Base}/manufacturing/orders/{Id(po1)}/reserve")).Status);
        var r1 = OkBody(await store.PostAsync($"{co.Base}/manufacturing/orders/{Id(po1)}/reserve"));
        Assert.Empty(r1["shortfalls"]!.AsArray());
        Assert.Equal(8m, D(r1["lines"]![0]!, "quantity"));
        Assert.Equal("ProductionOrder", S(r1["lines"]![0]!, "sourceType"));
        // A repeat is idempotent.
        Assert.Equal(8m, D(OkBody(await store.PostAsync($"{co.Base}/manufacturing/orders/{Id(po1)}/reserve"))["lines"]![0]!, "quantity"));
        Assert.Equal(8m, await OpenReservedAsync(c, rm));

        // A sales order can now reserve only the 2 left.
        var sales = (await co.UserAsync("Sales")).Api;
        var so = CreatedBody(await sales.PostAsync($"{co.Base}/sales-orders", new
        {
            branchId = co.HeadOffice, customerId = await co.CustomerAsync(), orderDate = "2026-05-10",
            lines = new[] { new { itemId = rm, quantity = 5m, rate = 200m, discountPercent = 0m, gstRate = 18m } },
        }));
        var soOk = OkBody(await sales.PostAsync($"{co.Base}/sales-orders/{Id(so)}/submit"));
        Assert.Equal(2m, D(soOk["lines"]![0]!, "reservedQuantity"));

        // PO2 finds nothing free: shortfall, and its issue is refused.
        var po2 = await ReleasedOrderAsync(c, bom, 1m);
        var r2 = OkBody(await store.PostAsync($"{co.Base}/manufacturing/orders/{Id(po2)}/reserve"));
        Assert.Single(r2["shortfalls"]!.AsArray());
        Assert.Equal(0m, D(r2["lines"]![0]!, "quantity"));
        Assert.Equal(4m, D(r2["lines"]![0]!, "requested"));
        Assert.Equal("production.reserved", (await co.Admin.PostAsync($"{co.Base}/manufacturing/orders/{Id(po2)}/issue", new { issueDate = "2026-05-10" })).Code);

        // PO1 issues against its own reservation, which is consumed; completion closes it.
        OkBody(await co.Admin.PostAsync($"{co.Base}/manufacturing/orders/{Id(po1)}/issue", new { issueDate = "2026-05-10" }));
        var after = OkBody(await co.Admin.GetAsync($"{co.Base}/material-reservations?sourceId={Id(po1)}")).AsArray().Single()!;
        Assert.Equal(8m, D(after, "issuedQuantity"));
        Assert.Equal(0m, D(after, "remaining"));
        OkBody(await co.Admin.PostAsync($"{co.Base}/manufacturing/orders/{Id(po1)}/complete", new { completionDate = "2026-05-11", completedQuantity = 2m, overheadCost = 0m }));
        Assert.Equal("Closed", S(OkBody(await co.Admin.GetAsync($"{co.Base}/material-reservations?sourceId={Id(po1)}")).AsArray().Single()!, "status"));

        // Cancelling PO2 closes its (empty) reservation; cancelling the sales order frees its 2.
        OkBody(await co.Admin.PostAsync($"{co.Base}/manufacturing/orders/{Id(po2)}/cancel", new { reason = "Not needed" }));
        Assert.Equal("Closed", S(OkBody(await co.Admin.GetAsync($"{co.Base}/material-reservations?sourceId={Id(po2)}")).AsArray().Single()!, "status"));
        OkBody(await (await co.UserAsync("Approver")).Api.PostAsync($"{co.Base}/sales-orders/{Id(so)}/cancel"));

        // Maintenance: a work order holds 1 of the 2 left for its spare.
        var mnt = (await co.UserAsync("Maintenance")).Api;
        var p = $"{co.Base}/maintenance";
        var press = Id(OkBody(await mnt.PostAsync($"{p}/equipment", new { code = "PRESS", name = "Power press", branchId = co.HeadOffice, criticality = "High" })));
        var wo = Id(CreatedBody(await mnt.PostAsync($"{p}/work-orders", new { equipmentId = press, type = "Corrective", priority = "High", description = "Bearing", plannedDate = "2026-06-10" })));
        Assert.Equal(HttpStatusCode.Forbidden, (await store.PutAsync($"{p}/work-orders/{wo}/reservations", new { lines = new[] { new { itemId = rm, quantity = 1m } } })).Status);
        Assert.Equal("reservation.quantity", (await mnt.PutAsync($"{p}/work-orders/{wo}/reservations", new { lines = new[] { new { itemId = rm, quantity = 0m } } })).Code);
        var wr = OkBody(await mnt.PutAsync($"{p}/work-orders/{wo}/reservations", new { lines = new[] { new { itemId = rm, quantity = 1m } } }));
        Assert.Empty(wr["shortfalls"]!.AsArray());
        Assert.Equal("MaintenanceWorkOrder", S(wr["lines"]![0]!, "sourceType"));
        Assert.Equal(1m, D(wr["lines"]![0]!, "requested"));
        Assert.Equal(1m, await OpenReservedAsync(c, rm));

        // An unlinked production order may take only the 1 free unit.
        var po3 = await ReleasedOrderAsync(c, bom, 0.5m); // needs 2
        Assert.Equal("production.reserved", (await co.Admin.PostAsync($"{co.Base}/manufacturing/orders/{Id(po3)}/issue", new { issueDate = "2026-06-10" })).Code);

        // A spare issue linked to the work order consumes its reservation.
        var issue = CreatedBody(await co.Admin.PostAsync($"{co.Base}/stock-adjustments", new
        {
            warehouseId = c.Wh, kind = "Issue", adjustmentDate = "2026-06-10", reason = "Spares", offsetAccountId = co.Accounts["5200"], maintenanceWorkOrderId = wo,
            lines = new[] { new { itemId = rm, quantity = 1m, unitCost = (decimal?)null } },
        }));
        OkBody(await co.Admin.PostAsync($"{co.Base}/stock-adjustments/{Id(issue)}/submit"));
        Assert.Equal(1m, D(OkBody(await co.Admin.GetAsync($"{co.Base}/material-reservations?sourceId={wo}")).AsArray().Single()!, "issuedQuantity"));
        Assert.Equal(0m, await OpenReservedAsync(c, rm));
        // PO3 needs 2 but only 1 is on hand.
        Assert.Equal("production.reserved", (await co.Admin.PostAsync($"{co.Base}/manufacturing/orders/{Id(po3)}/issue", new { issueDate = "2026-06-10" })).Code);

        // Release needs a reason; release by the owner closes the rows.
        Assert.Equal("validation", (await mnt.PostAsync($"{co.Base}/material-reservations/{wo}/release", new { reason = " " })).Code);
        var rel = OkBody(await mnt.PostAsync($"{co.Base}/material-reservations/{wo}/release", new { reason = "Job done" })).AsArray().Single()!;
        Assert.Equal("Closed", S(rel, "status"));
        Assert.Equal("Job done", S(rel, "closeReason"));

        // Closed rows and deletes are refused by the database.
        using var scope = fx.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<RajexDbContext>();
        var id = rel["id"]!.GetValue<Guid>();
        var ex = await Assert.ThrowsAsync<PostgresException>(() => db.Database.ExecuteSqlRawAsync("UPDATE material_reservations SET quantity = 5 WHERE id = {0}", id));
        Assert.Contains("ledger_integrity", ex.MessageText);
        ex = await Assert.ThrowsAsync<PostgresException>(() => db.Database.ExecuteSqlRawAsync("DELETE FROM material_reservations WHERE id = {0}", id));
        Assert.Contains("ledger_integrity", ex.MessageText);
    }

    [PgFact]
    public async Task Reservations_need_the_hard_reservation_setting_and_a_released_order()
    {
        var c = await SetupAsync(hard: false);
        var co = c.Co;
        var rm = await ItemAsync(c, "RM-X");
        var fg = await ItemAsync(c, "FG-X");
        await OpeningAsync(c, rm, 5m, 10m);
        var bom = OkBody(await co.Admin.PostAsync($"{co.Base}/manufacturing/boms", new
        {
            code = "BOM-X", name = "BOM-X", finishedItemId = fg, outputQuantity = 1m, isActive = true,
            lines = new[] { new { componentItemId = rm, quantity = 1m, scrapPercent = 0m } },
        }));
        var po = await ReleasedOrderAsync(c, bom, 1m);
        Assert.Equal("reservation.disabled", (await co.Admin.PostAsync($"{co.Base}/manufacturing/orders/{Id(po)}/reserve")).Code);

        var company = OkBody(await co.Admin.GetAsync(co.Base));
        OkBody(await co.Admin.PutAsync(co.Base, new { name = S(company, "name"), requireJournalApproval = false, hardStockReservations = true }));
        var planned = CreatedBody(await co.Admin.PostAsync($"{co.Base}/manufacturing/orders", new
        {
            branchId = co.HeadOffice, bomId = Id(bom), sourceWarehouseId = c.Wh, targetWarehouseId = c.Wh, orderDate = "2026-05-10", plannedQuantity = 1m,
        }));
        Assert.Equal("reservation.state", (await co.Admin.PostAsync($"{co.Base}/manufacturing/orders/{Id(planned)}/reserve")).Code);
        Assert.Equal(HttpStatusCode.NotFound, (await co.Admin.PostAsync($"{co.Base}/material-reservations/{Guid.NewGuid()}/release", new { reason = "x" })).Status);
    }
}
