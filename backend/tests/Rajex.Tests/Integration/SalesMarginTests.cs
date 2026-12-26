using System.Net;
using System.Text.Json.Nodes;

namespace Rajex.Tests.Integration;

/// <summary>P2.7: gross margin on sales (revenue vs dispatch cost, credit notes and returns, uncosted lines).</summary>
[Collection("api")]
public class SalesMarginTests(ApiFixture fx)
{
    private static Guid Id(JsonNode n) => n["id"]!.GetValue<Guid>();
    private static decimal D(JsonNode n, string p) => n[p]!.GetValue<decimal>();
    private static string S(JsonNode n, string p) => n[p]!.GetValue<string>();
    private static JsonNode OkBody(ApiResult r) { r.EnsureOk(); return r.Body!; }
    private static JsonNode CreatedBody(ApiResult r) { r.EnsureStatus(HttpStatusCode.Created); return r.Body!; }

    [PgFact]
    public async Task Margin_uses_dispatch_cost_pro_rata_and_nets_credit_notes_and_returns()
    {
        var co = await fx.NewCompanyAsync(requireApproval: false);
        var company = OkBody(await co.Admin.GetAsync(co.Base));
        OkBody(await co.Admin.PutAsync(co.Base, new { name = S(company, "name"), stateCode = "33", requireJournalApproval = false, requireStockAdjustmentApproval = false }));
        var wh = Id(OkBody(await co.Admin.GetAsync($"{co.Base}/warehouses")).AsArray().Single(w => S(w!, "code") == "MAIN")!);
        var nos = Id(OkBody(await co.Admin.GetAsync($"{co.Base}/units")).AsArray().Single(u => S(u!, "code") == "NOS")!);
        var item = CreatedBody(await co.Admin.PostAsync($"{co.Base}/items", new
        {
            code = "VALVE", name = "Valve", unitId = nos, type = "Stock", hsnCode = "8481", gstRate = 18m, salesRate = 100m, incomeAccountId = co.Accounts["4100"],
        }));
        var adj = CreatedBody(await co.Admin.PostAsync($"{co.Base}/stock-adjustments", new
        {
            warehouseId = wh, kind = "Opening", adjustmentDate = "2026-04-01", reason = "Opening", lines = new[] { new { itemId = Id(item), quantity = 100m, unitCost = 40m } },
        }));
        OkBody(await co.Admin.PostAsync($"{co.Base}/stock-adjustments/{Id(adj)}/submit"));
        var customer = await co.CustomerAsync();
        var so = CreatedBody(await co.Admin.PostAsync($"{co.Base}/sales-orders", new
        {
            branchId = co.HeadOffice, customerId = customer, orderDate = "2026-05-01",
            lines = new[] { new { itemId = Id(item), quantity = 10m, rate = 100m, discountPercent = 0m, gstRate = 18m } },
        }));
        var order = OkBody(await co.Admin.PostAsync($"{co.Base}/sales-orders/{Id(so)}/submit"));
        var d = CreatedBody(await co.Admin.PostAsync($"{co.Base}/deliveries", new
        {
            salesOrderId = Id(order), deliveryDate = "2026-05-05", warehouseId = wh, lines = new[] { new { salesOrderLineId = Id(order["lines"]![0]!), quantity = 10m } },
        }));
        var dispatched = OkBody(await co.Admin.PostAsync($"{co.Base}/deliveries/{Id(d)}/dispatch"));
        Assert.Equal(400m, D(dispatched["lines"]![0]!, "costValue"));

        // Bill 6 of the 10 dispatched (cost 6/10 × 400 = 240) and an installation service (no stock cost).
        var inv = CreatedBody(await co.Admin.PostAsync($"{co.Base}/sales-invoices", new
        {
            branchId = co.HeadOffice, customerId = customer, invoiceDate = "2026-05-10",
            lines = new object[]
            {
                new { deliveryLineId = Id(dispatched["lines"]![0]!), quantity = 6m },
                new { accountId = co.Accounts["4200"], description = "Installation", hsnCode = "998719", quantity = 1m, uom = "nos", rate = 50m, discountPercent = 0m, gstRate = 18m },
            },
        }));
        var posted = OkBody(await co.Admin.PostAsync($"{co.Base}/sales-invoices/{Id(inv)}/post"));
        // One valve comes back: revenue −100, cost −40.
        var note = CreatedBody(await co.Admin.PostAsync($"{co.Base}/customer-notes", new
        {
            kind = "CreditNote", salesInvoiceId = Id(posted), noteDate = "2026-05-20", reason = "SalesReturn", warehouseId = wh,
            lines = new[] { new { salesInvoiceLineId = Id(posted["lines"]!.AsArray().First(l => l!["deliveryLineId"] is not null)!), quantity = 1m, rate = 100m } },
        }));
        var submitted = OkBody(await co.Admin.PostAsync($"{co.Base}/customer-notes/{Id(note)}/submit"));
        if (S(submitted, "status") != "Posted")
            OkBody(await (await co.UserAsync("Approver")).Api.PostAsync($"{co.Base}/customer-notes/{Id(note)}/approve"));

        var url = $"{co.Base}/reports/sales-margin?from=2026-04-01&to=2027-03-31";
        var byItem = OkBody(await co.Admin.GetAsync(url));
        var valve = byItem["rows"]!.AsArray().Single(r => S(r!, "code") == "VALVE")!;
        Assert.Equal(5m, D(valve, "quantity"));
        Assert.Equal(500m, D(valve, "revenue"));
        Assert.Equal(200m, D(valve, "cost"));
        Assert.Equal(300m, D(valve, "margin"));
        Assert.Equal(60m, D(valve, "marginPercent"));
        var service = byItem["rows"]!.AsArray().Single(r => S(r!, "name") == "Installation")!;
        Assert.Equal(50m, D(service, "uncostedRevenue"));
        Assert.Null(service["marginPercent"]);
        Assert.Equal(550m, D(byItem, "revenue"));
        Assert.Equal(200m, D(byItem, "cost"));
        Assert.Equal(350m, D(byItem, "margin"));
        Assert.Equal(60m, D(byItem, "marginPercent"));   // on costed revenue only
        Assert.Equal(50m, D(byItem, "uncostedRevenue"));
        Assert.Equal(100m, D(byItem, "creditNoteRevenue"));
        Assert.Equal(40m, D(byItem, "returnedCost"));

        var byCustomer = OkBody(await co.Admin.GetAsync(url + "&groupBy=Customer"));
        Assert.Equal(550m, D(Assert.Single(byCustomer["rows"]!.AsArray())!, "revenue"));
        var byInvoice = OkBody(await co.Admin.GetAsync(url + "&groupBy=Invoice"));
        Assert.Equal(S(posted, "number"), S(Assert.Single(byInvoice["rows"]!.AsArray())!, "code"));

        // Nothing posted in May 2026 before the 10th; a period with no sales is empty, not an error.
        Assert.Empty(OkBody(await co.Admin.GetAsync($"{co.Base}/reports/sales-margin?from=2026-04-01&to=2026-05-09"))["rows"]!.AsArray());
        Assert.Equal("report.range", (await co.Admin.GetAsync($"{co.Base}/reports/sales-margin?from=2026-04-01&to=2027-06-01")).Code);
        Assert.Equal(HttpStatusCode.Forbidden, (await (await co.UserAsync("Sales")).Api.GetAsync(url)).Status);       // no reports.view
        Assert.Equal(HttpStatusCode.Forbidden, (await (await co.UserAsync("Storekeeper")).Api.GetAsync(url)).Status);
        OkBody(await (await co.UserAsync("Viewer")).Api.GetAsync(url));
        Assert.Equal(HttpStatusCode.OK, (await co.Admin.GetAsync(url + "&format=csv")).Status);
    }

    [PgFact]
    public async Task Counter_sales_carry_the_cost_of_the_stock_they_issued()
    {
        var co = await fx.NewCompanyAsync(requireApproval: false);
        var company = OkBody(await co.Admin.GetAsync(co.Base));
        OkBody(await co.Admin.PutAsync(co.Base, new { name = S(company, "name"), stateCode = "33", requireJournalApproval = false, requireStockAdjustmentApproval = false }));
        var wh = Id(OkBody(await co.Admin.GetAsync($"{co.Base}/warehouses")).AsArray().Single(w => S(w!, "code") == "MAIN")!);
        var nos = Id(OkBody(await co.Admin.GetAsync($"{co.Base}/units")).AsArray().Single(u => S(u!, "code") == "NOS")!);
        async Task<Guid> Item(string code, string type) => Id(CreatedBody(await co.Admin.PostAsync($"{co.Base}/items", new
        {
            code, name = $"Item {code}", unitId = nos, type, hsnCode = type == "Stock" ? "8481" : "998719", gstRate = 18m, salesRate = 100m, incomeAccountId = co.Accounts["4100"],
        })));
        var valve = await Item("VALVE", "Stock");
        var tap = await Item("TAP", "Stock");
        var fitting = await Item("FITTING", "Service");
        var adj = CreatedBody(await co.Admin.PostAsync($"{co.Base}/stock-adjustments", new
        {
            warehouseId = wh, kind = "Opening", adjustmentDate = "2026-04-01", reason = "Opening",
            lines = new[] { new { itemId = valve, quantity = 10m, unitCost = 40m }, new { itemId = tap, quantity = 10m, unitCost = 25m } },
        }));
        OkBody(await co.Admin.PostAsync($"{co.Base}/stock-adjustments/{Id(adj)}/submit"));

        // 3 valves (cost 120) for 300, 2 taps (cost 50) for 200 and a fitting service for 80, paid at the counter.
        var sale = OkBody(await co.Admin.PostAsync($"{co.Base}/pos/checkout", new
        {
            branchId = co.HeadOffice, warehouseId = wh, saleDate = "2026-05-10", depositAccountId = co.Accounts["1110"], paymentMode = "Cash",
            lines = new[]
            {
                new { itemId = valve, quantity = 3m, rate = 100m, discountPercent = 0m, priceIncludesTax = false },
                new { itemId = tap, quantity = 2m, rate = 100m, discountPercent = 0m, priceIncludesTax = false },
                new { itemId = fitting, quantity = 1m, rate = 80m, discountPercent = 0m, priceIncludesTax = false },
            },
        }));
        Assert.Equal(170m, D(sale, "cogsAmount"));

        var url = $"{co.Base}/reports/sales-margin?from=2026-04-01&to=2027-03-31";
        var r = OkBody(await co.Admin.GetAsync(url));
        JsonNode Row(string code) => r["rows"]!.AsArray().Single(x => S(x!, "code") == code)!;
        Assert.Equal(120m, D(Row("VALVE"), "cost"));
        Assert.Equal(60m, D(Row("VALVE"), "marginPercent"));
        Assert.Equal(50m, D(Row("TAP"), "cost"));
        Assert.Equal(0m, D(Row("TAP"), "uncostedRevenue"));
        Assert.Equal(80m, D(Row("FITTING"), "uncostedRevenue"));
        Assert.Equal(580m, D(r, "revenue"));
        Assert.Equal(170m, D(r, "cost"));   // what the sale posted to cost of goods sold
        Assert.Equal(410m, D(r, "margin"));
        Assert.Equal(66m, D(r, "marginPercent"));
        Assert.Equal(80m, D(r, "uncostedRevenue"));
        Assert.Equal(170m, D(Assert.Single(OkBody(await co.Admin.GetAsync(url + "&groupBy=Invoice"))["rows"]!.AsArray())!, "cost"));
        Assert.Equal(0m, D(OkBody(await co.Admin.GetAsync($"{co.Base}/reports/sales-margin?from=2026-06-01&to=2026-06-30")), "cost"));

        // A price reduction on the valves (after taking back the receipt that settled the bill) lowers their costed revenue; it is not uncosted revenue.
        OkBody(await co.Admin.PostAsync($"{co.Base}/customer-receipts/{sale["receiptId"]!.GetValue<Guid>()}/cancel", new { reason = "Price corrected" }));
        var invoice = OkBody(await co.Admin.GetAsync($"{co.Base}/sales-invoices/{sale["invoiceId"]!.GetValue<Guid>()}"));
        var note = CreatedBody(await co.Admin.PostAsync($"{co.Base}/customer-notes", new
        {
            kind = "CreditNote", salesInvoiceId = Id(invoice), noteDate = "2026-05-20", reason = "PriceAdjustment",
            lines = new[] { new { salesInvoiceLineId = Id(invoice["lines"]!.AsArray().Single(l => l!["itemId"]!.GetValue<Guid>() == valve)!), quantity = 3m, rate = 20m } },
        }));
        if (S(OkBody(await co.Admin.PostAsync($"{co.Base}/customer-notes/{Id(note)}/submit")), "status") != "Posted")
            OkBody(await (await co.UserAsync("Approver")).Api.PostAsync($"{co.Base}/customer-notes/{Id(note)}/approve"));
        r = OkBody(await co.Admin.GetAsync(url));
        Assert.Equal(240m, D(Row("VALVE"), "revenue"));
        Assert.Equal(120m, D(Row("VALVE"), "cost"));
        Assert.Equal(50m, D(Row("VALVE"), "marginPercent"));
        Assert.Equal(0m, D(Row("VALVE"), "uncostedRevenue"));
    }
}
