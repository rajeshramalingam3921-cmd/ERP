using System.Net;
using System.Text.Json.Nodes;

namespace Rajex.Tests.Integration;

/// <summary>Registers built from posted records: customer returns (5.8), maintenance spare parts (9.6) and work-order history (9.9).</summary>
[Collection("api")]
public class RegisterTests(ApiFixture fx)
{
    private static Guid Id(JsonNode n) => n["id"]!.GetValue<Guid>();
    private static decimal D(JsonNode n, string p) => n[p]!.GetValue<decimal>();
    private static string S(JsonNode n, string p) => n[p]!.GetValue<string>();
    private static JsonNode Ok(ApiResult r) { r.EnsureOk(); return r.Body!; }
    private static JsonNode Created(ApiResult r) { r.EnsureStatus(HttpStatusCode.Created); return r.Body!; }

    [PgFact]
    public async Task Customer_returns_register_lists_sales_return_credit_notes_only()
    {
        var co = await fx.NewCompanyAsync(requireApproval: false);
        var company = Ok(await co.Admin.GetAsync(co.Base));
        Ok(await co.Admin.PutAsync(co.Base, new { name = S(company, "name"), stateCode = "33", requireJournalApproval = false, requireStockAdjustmentApproval = false }));
        var wh = Id(Ok(await co.Admin.GetAsync($"{co.Base}/warehouses")).AsArray().Single(w => S(w!, "code") == "MAIN")!);
        var nos = Id(Ok(await co.Admin.GetAsync($"{co.Base}/units")).AsArray().Single(u => S(u!, "code") == "NOS")!);
        var item = Created(await co.Admin.PostAsync($"{co.Base}/items", new
        {
            code = "VALVE", name = "Valve", unitId = nos, type = "Stock", hsnCode = "8481", gstRate = 18m, salesRate = 100m, incomeAccountId = co.Accounts["4100"],
        }));
        var adj = Created(await co.Admin.PostAsync($"{co.Base}/stock-adjustments", new
        {
            warehouseId = wh, kind = "Opening", adjustmentDate = "2026-04-01", reason = "Opening", lines = new[] { new { itemId = Id(item), quantity = 100m, unitCost = 40m } },
        }));
        Ok(await co.Admin.PostAsync($"{co.Base}/stock-adjustments/{Id(adj)}/submit"));
        var customer = await co.CustomerAsync();
        var order = Ok(await co.Admin.PostAsync($"{co.Base}/sales-orders/{Id(Created(await co.Admin.PostAsync($"{co.Base}/sales-orders", new
        {
            branchId = co.HeadOffice, customerId = customer, orderDate = "2026-05-01",
            lines = new[] { new { itemId = Id(item), quantity = 10m, rate = 100m, discountPercent = 0m, gstRate = 18m } },
        })))}/submit"));
        var dispatched = Ok(await co.Admin.PostAsync($"{co.Base}/deliveries/{Id(Created(await co.Admin.PostAsync($"{co.Base}/deliveries", new
        {
            salesOrderId = Id(order), deliveryDate = "2026-05-05", warehouseId = wh, lines = new[] { new { salesOrderLineId = Id(order["lines"]![0]!), quantity = 10m } },
        })))}/dispatch"));
        var inv = Created(await co.Admin.PostAsync($"{co.Base}/sales-invoices", new
        {
            branchId = co.HeadOffice, customerId = customer, invoiceDate = "2026-05-10", lines = new[] { new { deliveryLineId = Id(dispatched["lines"]![0]!), quantity = 10m } },
        }));
        var posted = Ok(await co.Admin.PostAsync($"{co.Base}/sales-invoices/{Id(inv)}/post"));
        var line = Id(posted["lines"]![0]!);
        var approver = (await co.UserAsync("Approver")).Api;

        async Task<JsonNode> NoteAsync(string date, string reason, decimal qty, bool submit, Guid? warehouse)
        {
            var n = Created(await co.Admin.PostAsync($"{co.Base}/customer-notes", new
            {
                kind = "CreditNote", salesInvoiceId = Id(posted), noteDate = date, reason, reasonText = "Damaged", warehouseId = warehouse,
                lines = new[] { new { salesInvoiceLineId = line, quantity = qty, rate = 100m } },
            }));
            if (!submit) return n;
            var sub = Ok(await co.Admin.PostAsync($"{co.Base}/customer-notes/{Id(n)}/submit"));
            return S(sub, "status") == "Posted" ? sub : Ok(await approver.PostAsync($"{co.Base}/customer-notes/{Id(n)}/approve"));
        }

        var ret = await NoteAsync("2026-05-20", "SalesReturn", 2m, submit: true, wh);
        Assert.Equal("Posted", S(ret, "status"));
        await NoteAsync("2026-05-22", "SalesReturn", 1m, submit: false, wh);          // draft: listed as pending, no stock yet
        await NoteAsync("2026-05-23", "PriceAdjustment", 1m, submit: true, null);       // not a return: left out
        await NoteAsync("2026-07-01", "SalesReturn", 1m, submit: false, wh);           // outside the period

        var reg = Ok(await co.Admin.GetAsync($"{co.Base}/sales-returns?from=2026-05-01&to=2026-05-31"));
        Assert.Equal(2, reg["summary"]!["notes"]!.GetValue<int>());
        Assert.Equal(1, reg["summary"]!["posted"]!.GetValue<int>());
        Assert.Equal(1, reg["summary"]!["pending"]!.GetValue<int>());
        Assert.Equal(300m, D(reg["summary"]!, "taxableAmount"));
        Assert.Equal(354m, D(reg["summary"]!, "totalAmount"));
        var rows = reg["rows"]!.AsArray();
        Assert.Equal(2, rows.Count);
        var postedRow = rows.Single(r => S(r!, "status") == "Posted")!;
        Assert.True(postedRow["stockReturned"]!.GetValue<bool>());
        Assert.Equal("MAIN", S(postedRow, "warehouseCode"));
        Assert.Equal(S(posted, "number"), S(postedRow, "invoiceNumber"));
        Assert.False(rows.Single(r => S(r!, "status") != "Posted")!["stockReturned"]!.GetValue<bool>());
        var valve = reg["byItem"]!.AsArray().Single()!;
        Assert.Equal(3m, D(valve, "quantity"));
        Assert.Equal(2, valve["notes"]!.GetValue<int>());
        // Stock came back for the posted return only: 100 − 10 dispatched + 2 returned.
        Assert.Equal(92m, D(Ok(await co.Admin.GetAsync($"{co.Base}/items/{Id(item)}")), "onHand"));

        Assert.Empty(Ok(await co.Admin.GetAsync($"{co.Base}/sales-returns?from=2026-05-01&to=2026-05-31&customerId={Guid.NewGuid()}"))["rows"]!.AsArray());
        Assert.Equal("report.range", (await co.Admin.GetAsync($"{co.Base}/sales-returns?from=2026-06-01&to=2026-05-01")).Code);
        Assert.Equal(HttpStatusCode.Forbidden, (await (await co.UserAsync("Maintenance")).Api.GetAsync($"{co.Base}/sales-returns")).Status);
    }

    [PgFact]
    public async Task Maintenance_spare_parts_and_work_order_history_come_from_posted_records()
    {
        var co = await fx.NewCompanyAsync(requireApproval: false);
        var company = Ok(await co.Admin.GetAsync(co.Base));
        Ok(await co.Admin.PutAsync(co.Base, new { name = S(company, "name"), stateCode = "33", requireJournalApproval = false, requireStockAdjustmentApproval = false }));
        var mnt = (await co.UserAsync("Maintenance")).Api;
        var p = $"{co.Base}/maintenance";
        var nos = Id(Ok(await co.Admin.GetAsync($"{co.Base}/units")).AsArray().Single(u => S(u!, "code") == "NOS")!);
        var spare = Id(Created(await co.Admin.PostAsync($"{co.Base}/items", new { code = "BRG6204", name = "Bearing 6204", unitId = nos, type = "Stock", hsnCode = "8482",
            gstRate = 18m, reorderLevel = 8m })));
        var wh = Id(Ok(await co.Admin.GetAsync($"{co.Base}/warehouses")).AsArray().Single(w => S(w!, "code") == "MAIN")!);
        async Task PostAsync(object body) => Assert.Equal("Posted", S(Ok(await co.Admin.PostAsync($"{co.Base}/stock-adjustments/{Id(Created(await co.Admin.PostAsync($"{co.Base}/stock-adjustments", body)))}/submit")), "status"));
        await PostAsync(new { warehouseId = wh, kind = "Opening", adjustmentDate = "2026-06-01", reason = "Opening", lines = new[] { new { itemId = spare, quantity = 10m, unitCost = 50m } } });

        var press = Id(Ok(await mnt.PostAsync($"{p}/equipment", new { code = "PRESS", name = "Power press", branchId = co.HeadOffice, criticality = "High" })));
        var wo = Id(Created(await mnt.PostAsync($"{p}/work-orders", new { equipmentId = press, type = "Breakdown", priority = "High", description = "Bearing seized",
            plannedDate = "2026-06-10", breakdownAt = "2026-06-10T08:00:00Z" })));
        object Adj(string kind, decimal qty, decimal? cost = null) => new
        {
            warehouseId = wh, kind, adjustmentDate = "2026-06-10", reason = "Spares for press", offsetAccountId = co.Accounts["5200"], maintenanceWorkOrderId = wo,
            lines = new[] { new { itemId = spare, quantity = qty, unitCost = cost } },
        };
        await PostAsync(Adj("Issue", 3m));
        await PostAsync(Adj("Receipt", 1m, 50m));   // one returned unused
        Ok(await mnt.PostAsync($"{p}/work-orders/{wo}/start"));
        Ok(await mnt.PostAsync($"{p}/work-orders/{wo}/complete", new { completedDate = "2026-06-11", downtimeMinutes = 90m, labourHours = 2m, partsCost = 25m, workDone = "Replaced" }));
        var pm = Id(Created(await mnt.PostAsync($"{p}/work-orders", new { equipmentId = press, type = "Corrective", priority = "Normal", description = "Guard alignment", plannedDate = "2026-07-02" })));
        Ok(await mnt.PostAsync($"{p}/work-orders/{pm}/start"));
        Ok(await mnt.PostAsync($"{p}/work-orders/{pm}/complete", new { completedDate = "2026-07-02", downtimeMinutes = 0m, labourHours = 1m, partsCost = 0m, workDone = "Done" }));

        var spares = Ok(await mnt.GetAsync($"{p}/registers/spares?from=2026-06-01&to=2026-07-31"));
        var brg = spares["items"]!.AsArray().Single()!;
        Assert.Equal(2m, D(brg, "issuedQuantity"));
        Assert.Equal(100m, D(brg, "issuedValue"));
        Assert.Equal(1, brg["workOrders"]!.GetValue<int>());
        Assert.Equal("PRESS", brg["equipment"]!.AsArray().Single()!.GetValue<string>());
        Assert.Equal(8m, D(brg, "onHand"));
        Assert.True(brg["belowReorder"]!.GetValue<bool>());
        Assert.Equal(100m, D(spares, "issuedValue"));

        var hist = Ok(await mnt.GetAsync($"{p}/registers/history?from=2026-06-01&to=2026-07-31"));
        Assert.Equal(2, hist["completed"]!.GetValue<int>());
        Assert.Equal(1.5m, D(hist, "downtimeHours"));
        Assert.Equal(125m, D(hist, "cost"));     // 25 outside parts + 100 net spares
        var june = hist["months"]!.AsArray().Single(m => S(m!, "month") == "2026-06")!;
        Assert.Equal(1, june["breakdowns"]!.GetValue<int>());
        Assert.Equal(125m, D(june, "cost"));
        Assert.Equal(1, hist["months"]!.AsArray().Single(m => S(m!, "month") == "2026-07")!["corrective"]!.GetValue<int>());
        Assert.Single(Ok(await mnt.GetAsync($"{p}/registers/history?from=2026-06-01&to=2026-07-31&type=Corrective"))["rows"]!.AsArray());

        Assert.Equal("report.range", (await mnt.GetAsync($"{p}/registers/history?from=2025-01-01&to=2026-07-31")).Code);
        Assert.Equal(HttpStatusCode.Forbidden, (await (await co.UserAsync("Sales")).Api.GetAsync($"{p}/registers/spares")).Status);
        Ok(await co.Admin.PutAsync($"{co.Base}/modules", new { disabled = new[] { "PM" } }));
        Assert.Equal("module.disabled", (await mnt.GetAsync($"{p}/registers/spares")).Code);
    }
}
