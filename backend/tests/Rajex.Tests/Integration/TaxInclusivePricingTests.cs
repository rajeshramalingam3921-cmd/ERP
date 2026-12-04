using System.Net;
using System.Text.Json.Nodes;

namespace Rajex.Tests.Integration;

[Collection("api")]
public class TaxInclusivePricingTests(ApiFixture fx)
{
    private static Guid Id(JsonNode n) => n["id"]!.GetValue<Guid>();
    private static decimal D(JsonNode n, string p) => n[p]!.GetValue<decimal>();
    private static string S(JsonNode n, string p) => n[p]!.GetValue<string>();

    [PgFact]
    public async Task Inclusive_prices_flow_from_order_to_invoice_and_credit_note()
    {
        var co = await fx.NewCompanyAsync(requireApproval: false);
        var customer = await co.CustomerAsync();
        object Line(decimal qty, decimal rate, bool incl) => new
        {
            accountId = co.Accounts["4100"], description = "Annual support", hsnCode = "998313", quantity = qty, uom = "nos", rate, discountPercent = 0m, gstRate = 18m,
            priceIncludesTax = incl,
        };

        // Order: 3 × 1,180 including 18% GST = 3,000 taxable + 270 CGST + 270 SGST.
        var so = await co.Admin.PostAsync($"{co.Base}/sales-orders", new { branchId = co.HeadOffice, customerId = customer, orderDate = "2026-05-01", lines = new[] { Line(3, 1180, true) } });
        so.EnsureStatus(HttpStatusCode.Created);
        Assert.Equal(3000m, D(so.Body!, "taxableAmount"));
        Assert.Equal(3540m, D(so.Body!, "totalAmount"));
        Assert.True(so.Body!["lines"]![0]!["priceIncludesTax"]!.GetValue<bool>());
        var order = (await co.Admin.PostAsync($"{co.Base}/sales-orders/{Id(so.Body!)}/submit")).Body!;
        Assert.Equal("Approved", S(order, "status"));

        // Invoice 2 from the order (priced as ordered, still inclusive) plus a direct inclusive line of 100 → 84.74 + 7.63 + 7.63.
        var draft = await co.Admin.PostAsync($"{co.Base}/sales-invoices", new
        {
            branchId = co.HeadOffice, customerId = customer, invoiceDate = "2026-05-10",
            lines = new object[] { new { salesOrderLineId = Id(order["lines"]![0]!), quantity = 2m }, Line(1, 100, true) },
        });
        draft.EnsureStatus(HttpStatusCode.Created);
        var lines = draft.Body!["lines"]!.AsArray();
        Assert.True(lines[0]!["priceIncludesTax"]!.GetValue<bool>());
        Assert.Equal(2000m, D(lines[0]!, "taxableAmount"));
        Assert.Equal(2360m, D(lines[0]!, "total"));
        Assert.Equal(84.74m, D(lines[1]!, "taxableAmount"));
        Assert.Equal(7.63m, D(lines[1]!, "cgst"));
        Assert.Equal(100m, D(lines[1]!, "total"));
        Assert.Equal(2460m, D(draft.Body!, "totalAmount"));
        var inv = (await co.Admin.PostAsync($"{co.Base}/sales-invoices/{Id(draft.Body!)}/post")).Body!;
        Assert.Equal("Posted", S(inv, "status"));

        // A credit note for the whole first line at the same inclusive rate reverses exactly what was billed.
        var cn = await co.Admin.PostAsync($"{co.Base}/customer-notes", new
        {
            kind = "CreditNote", salesInvoiceId = Id(inv), noteDate = "2026-05-20", reason = "PriceAdjustment", reasonText = "Service not rendered",
            lines = new[] { new { salesInvoiceLineId = Id(inv["lines"]![0]!), quantity = 2m, rate = 1180m } },
        });
        cn.EnsureStatus(HttpStatusCode.Created);
        Assert.Equal(2000m, D(cn.Body!, "taxableAmount"));
        Assert.Equal(2360m, D(cn.Body!, "totalAmount"));
        Assert.True(cn.Body!["lines"]![0]!["priceIncludesTax"]!.GetValue<bool>());
    }
}
