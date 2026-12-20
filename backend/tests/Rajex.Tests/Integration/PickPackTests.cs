using System.Net;
using System.Text.Json.Nodes;
using Npgsql;

namespace Rajex.Tests.Integration;

/// <summary>P2.5: pick lists and packing for delivery challans.</summary>
[Collection("api")]
public class PickPackTests(ApiFixture fx)
{
    private static Guid Id(JsonNode n) => n["id"]!.GetValue<Guid>();
    private static decimal D(JsonNode n, string p) => n[p]!.GetValue<decimal>();
    private static string S(JsonNode n, string p) => n[p]!.GetValue<string>();

    private sealed record Ctx(CompanyCtx Co, Guid Main, Guid Bin, Guid Item, Api Dispatcher, Api Viewer, Guid Customer);

    private async Task<Ctx> SetupAsync()
    {
        var co = await fx.NewCompanyAsync(requireApproval: false);
        var company = (await co.Admin.GetAsync(co.Base)).Body!;
        (await co.Admin.PutAsync(co.Base, new { name = S(company, "name"), stateCode = "33", requireJournalApproval = false, requireStockAdjustmentApproval = false })).EnsureOk();
        var main = Id((await co.Admin.GetAsync($"{co.Base}/warehouses")).Body!.AsArray().Single(w => S(w!, "code") == "MAIN")!);
        var unit = Id((await co.Admin.GetAsync($"{co.Base}/units")).Body!.AsArray().Single(u => S(u!, "code") == "NOS")!);
        var item = await co.Admin.PostAsync($"{co.Base}/items", new
        {
            code = "PK-1", name = "Bracket", unitId = unit, type = "Stock", hsnCode = "7326", gstRate = 18m, salesRate = 100m, incomeAccountId = co.Accounts["4100"],
        });
        item.EnsureStatus(HttpStatusCode.Created);
        var bin = await co.Admin.PostAsync($"{co.Base}/warehouse-bins", new { warehouseId = main, code = "A-01", zone = "A" });
        bin.EnsureOk();
        (await co.Admin.PostAsync($"{co.Base}/warehouse-bins/assign-item/{Id(item.Body!)}", new { binId = Id(bin.Body!) })).EnsureStatus(HttpStatusCode.NoContent);
        var adj = await co.Admin.PostAsync($"{co.Base}/stock-adjustments", new
        {
            warehouseId = main, kind = "Opening", adjustmentDate = "2026-04-01", reason = "Opening stock",
            lines = new[] { new { itemId = Id(item.Body!), quantity = 100m, unitCost = 40m } },
        });
        adj.EnsureStatus(HttpStatusCode.Created);
        (await co.Admin.PostAsync($"{co.Base}/stock-adjustments/{Id(adj.Body!)}/submit")).EnsureOk();
        return new Ctx(co, main, Id(bin.Body!), Id(item.Body!), (await co.UserAsync("Dispatcher")).Api, (await co.UserAsync("Viewer")).Api,
            await co.CustomerAsync());
    }

    private static async Task<(JsonNode Order, JsonNode Delivery)> DraftDeliveryAsync(Ctx c, decimal qty)
    {
        var co = c.Co;
        var so = await co.Admin.PostAsync($"{co.Base}/sales-orders", new
        {
            branchId = co.HeadOffice, customerId = c.Customer, orderDate = "2026-05-01",
            lines = new object[]
            {
                new { itemId = c.Item, quantity = qty, rate = 100m, discountPercent = 0m, gstRate = 18m },
                new { accountId = co.Accounts["4200"], description = "Packing charges", hsnCode = "998540", quantity = 1m, uom = "nos", rate = 50m, discountPercent = 0m, gstRate = 18m },
            },
        });
        so.EnsureStatus(HttpStatusCode.Created);
        var order = (await co.Admin.PostAsync($"{co.Base}/sales-orders/{Id(so.Body!)}/submit")).Body!;
        Assert.Equal("Approved", S(order, "status"));
        var d = await c.Dispatcher.PostAsync($"{co.Base}/deliveries", new
        {
            salesOrderId = Id(order), deliveryDate = "2026-05-05", warehouseId = c.Main,
            lines = new[]
            {
                new { salesOrderLineId = Id(order["lines"]![0]!), quantity = qty },
                new { salesOrderLineId = Id(order["lines"]![1]!), quantity = 1m },
            },
        });
        d.EnsureStatus(HttpStatusCode.Created);
        return (order, d.Body!);
    }

    [PgFact]
    public async Task Pick_list_freezes_the_challan_and_must_be_picked_and_packed_before_dispatch()
    {
        var c = await SetupAsync();
        var co = c.Co;
        var (order, d) = await DraftDeliveryAsync(c, 10m);
        var did = Id(d);
        var b = $"{co.Base}/deliveries/{did}";

        // Pick list: one line for the stock item only, suggested from the item's default bin. Retry with the same key returns it.
        var key = new Dictionary<string, string> { ["Idempotency-Key"] = Guid.NewGuid().ToString() };
        Assert.Equal(HttpStatusCode.Forbidden, (await c.Viewer.PostAsync($"{b}/pick-list", null, key)).Status);
        var pr = await c.Dispatcher.PostAsync($"{b}/pick-list", null, key);
        pr.EnsureStatus(HttpStatusCode.Created);
        var pick = pr.Body!;
        Assert.Equal("Open", S(pick, "status"));
        var pl = pick["lines"]!.AsArray();
        Assert.Single(pl);
        Assert.Equal("A-01", S(pl[0]!, "binCode"));
        Assert.Equal(10m, D(pl[0]!, "requiredQuantity"));
        var again = await c.Dispatcher.PostAsync($"{b}/pick-list", null, key);
        again.EnsureOk();
        Assert.Equal(Id(pick), Id(again.Body!));
        Assert.Equal("pick.exists", (await c.Dispatcher.PostAsync($"{b}/pick-list")).Code);
        var queue = (await c.Viewer.GetAsync($"{co.Base}/pick-lists")).Body!.AsArray();
        Assert.Contains(queue, q => Id(q!) == Id(pick));

        // The challan is frozen and cannot be dispatched or packed until picked.
        var edit = await c.Dispatcher.PutAsync(b, new
        {
            salesOrderId = Id(order), deliveryDate = "2026-05-05", warehouseId = c.Main,
            lines = new[] { new { salesOrderLineId = Id(order["lines"]![0]!), quantity = 5m } },
        });
        Assert.Equal("delivery.picking", edit.Code);
        Assert.Equal("delivery.pick_open", (await c.Dispatcher.PostAsync($"{b}/dispatch")).Code);
        var pkgBody = new { packageType = "Carton", grossWeightKg = 12.5m, netWeightKg = 11m, dimensions = "40x30x30 cm", lines = new[] { new { deliveryLineId = Id(d["lines"]![0]!), quantity = 6m } } };
        Assert.Equal("pack.not_picked", (await c.Dispatcher.PostAsync($"{b}/packages", pkgBody)).Code);

        // Short pick is refused; full pick from a bin of another warehouse is refused; a valid pick confirms.
        var pid = Id(pick);
        var lid = Id(pl[0]!);
        Assert.Equal("pick.short", (await c.Dispatcher.PostAsync($"{co.Base}/pick-lists/{pid}/confirm", new { lines = new[] { new { lineId = lid, pickedQuantity = 8m } } })).Code);
        var otherWh = await co.Admin.PostAsync($"{co.Base}/warehouses", new { branchId = co.HeadOffice, code = "W2", name = "Store 2" });
        var otherBin = await co.Admin.PostAsync($"{co.Base}/warehouse-bins", new { warehouseId = Id(otherWh.Body!), code = "B-01" });
        Assert.Equal("pick.bin", (await c.Dispatcher.PostAsync($"{co.Base}/pick-lists/{pid}/confirm",
            new { lines = new[] { new { lineId = lid, pickedQuantity = 10m, binId = Id(otherBin.Body!) } } })).Code);
        var picked = await c.Dispatcher.PostAsync($"{co.Base}/pick-lists/{pid}/confirm", new { lines = new[] { new { lineId = lid, pickedQuantity = 10m } } });
        picked.EnsureOk();
        Assert.Equal("Picked", S(picked.Body!, "status"));
        (await c.Dispatcher.PostAsync($"{co.Base}/pick-lists/{pid}/confirm", new { lines = new[] { new { lineId = lid, pickedQuantity = 10m } } })).EnsureOk(); // retry

        // Packing: over-pack refused; once anything is packed, everything must be packed before dispatch.
        var p1 = await c.Dispatcher.PostAsync($"{b}/packages", pkgBody);
        p1.EnsureOk();
        Assert.Single(p1.Body!["packages"]!.AsArray());
        Assert.Equal("delivery.pack_incomplete", (await c.Dispatcher.PostAsync($"{b}/dispatch")).Code);
        Assert.Equal("pack.over", (await c.Dispatcher.PostAsync($"{b}/packages", new
        {
            packageType = "Carton", grossWeightKg = 10m, lines = new[] { new { deliveryLineId = Id(d["lines"]![0]!), quantity = 5m } },
        })).Code);
        Assert.Equal("pack.weight", (await c.Dispatcher.PostAsync($"{b}/packages", new
        {
            packageType = "Carton", grossWeightKg = 5m, netWeightKg = 6m, lines = new[] { new { deliveryLineId = Id(d["lines"]![0]!), quantity = 4m } },
        })).Code);
        var p2 = await c.Dispatcher.PostAsync($"{b}/packages", new
        {
            packageType = "Carton", grossWeightKg = 9m, marks = "Handle with care",
            lines = new[] { new { deliveryLineId = Id(d["lines"]![0]!), quantity = 4m }, new { deliveryLineId = Id(d["lines"]![1]!), quantity = 1m } },
        });
        p2.EnsureOk();
        var view = p2.Body!;
        Assert.True(view["readyToDispatch"]!.GetValue<bool>());
        Assert.Equal(21.5m, D(view, "totalGrossWeightKg"));
        Assert.Equal("pick.packed", (await c.Dispatcher.PostAsync($"{co.Base}/pick-lists/{pid}/cancel", new { reason = "wrong" })).Code);

        var disp = await c.Dispatcher.PostAsync($"{b}/dispatch");
        disp.EnsureOk();
        Assert.Equal("Dispatched", S(disp.Body!, "status"));

        // After dispatch: packages and the pick list are fixed, in the service and in the database.
        var pkgId = Id(view["packages"]![0]!);
        Assert.Equal("pack.delivery_state", (await c.Dispatcher.DeleteAsync($"{b}/packages/{pkgId}")).Code);
        Assert.Equal("pick.delivery_state", (await c.Dispatcher.PostAsync($"{co.Base}/pick-lists/{pid}/cancel", new { reason = "late" })).Code);
        await using var conn = new NpgsqlConnection(fx.ConnectionString);
        await conn.OpenAsync();
        async Task<string> Refused(string sql)
        {
            var ex = await Assert.ThrowsAsync<PostgresException>(async () => { await using var cmd = new NpgsqlCommand(sql, conn); await cmd.ExecuteNonQueryAsync(); });
            return ex.MessageText;
        }
        Assert.Contains("ledger_integrity", await Refused($"DELETE FROM delivery_packages WHERE id = '{pkgId}'"));
        Assert.Contains("ledger_integrity", await Refused($"UPDATE delivery_package_lines SET quantity = 1 WHERE package_id = '{pkgId}'"));
        Assert.Contains("ledger_integrity", await Refused($"DELETE FROM pick_lists WHERE id = '{pid}'"));
        Assert.Contains("ledger_integrity", await Refused($"UPDATE pick_lists SET status = 'Open' WHERE id = '{pid}'"));
        Assert.Contains("ledger_integrity", await Refused($"UPDATE pick_list_lines SET picked_quantity = 1 WHERE pick_list_id = '{pid}'"));
    }

    [PgFact]
    public async Task Cancelled_pick_list_unfreezes_the_challan_and_cancelling_a_draft_cancels_its_pick_list()
    {
        var c = await SetupAsync();
        var co = c.Co;
        var (order, d) = await DraftDeliveryAsync(c, 5m);
        var b = $"{co.Base}/deliveries/{Id(d)}";
        var pick = (await c.Dispatcher.PostAsync($"{b}/pick-list")).Body!;
        var cancelled = await c.Dispatcher.PostAsync($"{co.Base}/pick-lists/{Id(pick)}/cancel", new { reason = "Customer reduced quantity" });
        cancelled.EnsureOk();
        Assert.Equal("Cancelled", S(cancelled.Body!, "status"));
        // The challan can be edited again (the cancelled pick list keeps its snapshot) and a new pick list made.
        (await c.Dispatcher.PutAsync(b, new
        {
            salesOrderId = Id(order), deliveryDate = "2026-05-05", warehouseId = c.Main,
            lines = new[] { new { salesOrderLineId = Id(order["lines"]![0]!), quantity = 3m } },
        })).EnsureOk();
        var second = await c.Dispatcher.PostAsync($"{b}/pick-list");
        second.EnsureStatus(HttpStatusCode.Created);
        Assert.Equal(3m, D(second.Body!["lines"]![0]!, "requiredQuantity"));
        var packing = (await c.Viewer.GetAsync($"{b}/packing")).Body!;
        Assert.Single(packing["cancelledPickLists"]!.AsArray());
        Assert.False(packing["readyToDispatch"]!.GetValue<bool>());

        (await c.Dispatcher.PostAsync($"{b}/cancel", new { })).EnsureOk();
        var after = (await c.Viewer.GetAsync($"{co.Base}/pick-lists/{Id(second.Body!)}")).Body!;
        Assert.Equal("Cancelled", S(after, "status"));
        Assert.Equal("Delivery cancelled", S(after, "cancelReason"));

        // A delivery with no stock items has nothing to pick.
        var so = await co.Admin.PostAsync($"{co.Base}/sales-orders", new
        {
            branchId = co.HeadOffice, customerId = c.Customer, orderDate = "2026-05-01",
            lines = new[] { new { accountId = co.Accounts["4200"], description = "Service", hsnCode = "998540", quantity = 1m, uom = "nos", rate = 50m, discountPercent = 0m, gstRate = 18m } },
        });
        var o2 = (await co.Admin.PostAsync($"{co.Base}/sales-orders/{Id(so.Body!)}/submit")).Body!;
        var d2 = await c.Dispatcher.PostAsync($"{co.Base}/deliveries", new
        {
            salesOrderId = Id(o2), deliveryDate = "2026-05-05", lines = new[] { new { salesOrderLineId = Id(o2["lines"]![0]!), quantity = 1m } },
        });
        Assert.Equal("pick.no_stock", (await c.Dispatcher.PostAsync($"{co.Base}/deliveries/{Id(d2.Body!)}/pick-list")).Code);
    }
}
