using System.Net;
using System.Text;
using System.Text.Json.Nodes;

namespace Rajex.Tests.Integration;

/// <summary>
/// Phase 11 integration tests covering Retail POS (atomic stock issue + COGS + GST invoice + receipt + 80mm thermal PDF),
/// CRM (Leads, Pipeline, Activities, Lead-to-Customer conversion, Service/AMC Tickets),
/// CTS-2010 Indian Cheque Printing PDF, and Tally-style Overdue Bill Interest Calculation.
/// </summary>
[Collection("api")]
public class Phase11PosCrmTests(ApiFixture fx)
{
    private static Guid Id(JsonNode n) => n["id"]!.GetValue<Guid>();
    private static decimal D(JsonNode n, string p) => n[p]!.GetValue<decimal>();
    private static string S(JsonNode n, string p) => n[p]!.GetValue<string>();
    private static JsonNode OkBody(ApiResult r) { r.EnsureOk(); return r.Body!; }
    private static JsonNode CreatedBody(ApiResult r) { r.EnsureStatus(HttpStatusCode.Created); return r.Body!; }

    private static async Task<decimal> BalanceAsync(CompanyCtx co, string account)
    {
        var tb = OkBody(await co.Admin.GetAsync($"{co.Base}/reports/trial-balance?from=2026-04-01&to=2027-03-31"));
        Assert.True(tb["isBalanced"]!.GetValue<bool>());
        var row = tb["rows"]!.AsArray().FirstOrDefault(r => S(r!, "code") == account);
        return row is null ? 0m : D(row, "closingDebit") - D(row, "closingCredit");
    }

    [PgFact]
    public async Task RetailPos_Checkout_PostsStockCogsInvoiceReceipt_And_GeneratesThermalPdf()
    {
        var co = await fx.NewCompanyAsync(requireApproval: false);
        var mainWh = Id(OkBody(await co.Admin.GetAsync($"{co.Base}/warehouses")).AsArray().Single(w => S(w!, "code") == "MAIN")!);
        var nos = Id(OkBody(await co.Admin.GetAsync($"{co.Base}/units")).AsArray().Single(u => S(u!, "code") == "NOS")!);
        var item = CreatedBody(await co.Admin.PostAsync($"{co.Base}/items", new
        {
            code = "POS-SKU", name = "Barcode Wireless Mouse", unitId = nos, type = "Stock",
            hsnCode = "8471", gstRate = 18m, salesRate = 500m, purchaseRate = 300m
        }));
        var itemId = Id(item);

        // Seed 10 units @ 300 opening stock (admin creates & submits, approver approves).
        var approver = (await co.UserAsync("Approver")).Api;
        var adj = CreatedBody(await co.Admin.PostAsync($"{co.Base}/stock-adjustments", new
        {
            branchId = co.HeadOffice, warehouseId = mainWh, kind = "Opening", adjustmentDate = "2026-05-01",
            reason = "POS opening stock",
            lines = new[] { new { itemId, quantity = 10m, unitCost = 300m } }
        }));
        (await co.Admin.PostAsync($"{co.Base}/stock-adjustments/{Id(adj)}/submit")).EnsureOk();
        (await approver.PostAsync($"{co.Base}/stock-adjustments/{Id(adj)}/approve")).EnsureOk();

        // Lookup POS items & confirm on-hand stock is visible.
        var lookup = OkBody(await co.Admin.GetAsync($"{co.Base}/pos/items?warehouseId={mainWh}&search=POS-SKU")).AsArray();
        Assert.Single(lookup);
        Assert.Equal(10m, D(lookup[0]!, "onHand"));
        Assert.Equal(500m, D(lookup[0]!, "rate"));

        // Perform POS checkout for 2 units @ 500 + 18% GST (1000 taxable + 90 CGST + 90 SGST = 1180), Cash tendered 1200 -> 20 change.
        var checkout = OkBody(await co.Admin.PostAsync($"{co.Base}/pos/checkout", new
        {
            branchId = co.HeadOffice, warehouseId = mainWh, customerId = (Guid?)null,
            saleDate = "2026-05-10", depositAccountId = co.Accounts["1110"],
            paymentMode = "Cash", paymentReference = "COUNTER-1", amountTendered = 1200m,
            notes = "Walk-in retail sale",
            lines = new[] { new { itemId, quantity = 2m, rate = 500m, discountPercent = 0m, priceIncludesTax = false } }
        }));

        Assert.Equal(1000m, D(checkout, "taxableAmount"));
        Assert.Equal(90m, D(checkout, "cgst"));
        Assert.Equal(90m, D(checkout, "sgst"));
        Assert.Equal(1180m, D(checkout, "totalAmount"));
        Assert.Equal(20m, D(checkout, "changeDue"));
        Assert.Equal(600m, D(checkout, "cogsAmount")); // 2 * 300 FIFO/WeightedAvg cost
        Assert.NotNull(checkout["cogsJournalId"]);

        // Verify GL & Trial Balance: Cash 1110 = +1180, Receivable 1130 = 0 (settled), COGS 5100 = +600, Inventory 1140 = 3000 - 600 = 2400.
        Assert.Equal(1180m, await BalanceAsync(co, "1110"));
        Assert.Equal(0m, await BalanceAsync(co, "1130"));
        Assert.Equal(600m, await BalanceAsync(co, "5100"));
        Assert.Equal(2400m, await BalanceAsync(co, "1140"));

        // Verify 80mm thermal PDF receipt renders cleanly.
        var invoiceId = checkout["invoiceId"]!.GetValue<Guid>();
        var pdfRes = await co.Admin.GetAsync($"{co.Base}/pos/receipt/{invoiceId}/pdf");
        pdfRes.EnsureOk();
        Assert.Equal("application/pdf", pdfRes.Raw.Content.Headers.ContentType!.MediaType);
        Assert.StartsWith("%PDF-", Encoding.ASCII.GetString(await pdfRes.Raw.Content.ReadAsByteArrayAsync(), 0, 5));
    }

    [PgFact]
    public async Task Crm_Leads_Pipeline_ConvertToCustomer_And_ServiceTickets_WorkEndToEnd()
    {
        var co = await fx.NewCompanyAsync(requireApproval: false);

        // 1. Create a lead & verify pipeline weighted value.
        var lead = OkBody(await co.Admin.PostAsync($"{co.Base}/crm/leads", new
        {
            code = "LD-ACME", name = "Acme Industrial Supply", companyName = "Acme Pvt Ltd",
            contactName = "Karthik", email = "karthik@acme.test", phone = "9876543210",
            stateCode = "33", gstin = CompanyCtx.Gstin("33"), source = "Website",
            stage = "Proposal", expectedValue = 250000m, probabilityPercent = 60,
            expectedCloseDate = "2026-06-30", notes = "Annual valve contract"
        }));
        var leadId = Id(lead);
        Assert.Equal(150000m, D(lead, "weightedValue"));

        // 2. Log a follow-up activity.
        var afterAct = OkBody(await co.Admin.PostAsync($"{co.Base}/crm/leads/{leadId}/activities", new
        {
            kind = "Demo", summary = "Walked through GST & MRP workflows", nextFollowUp = "2026-05-20"
        }));
        Assert.Single(afterAct["activities"]!.AsArray());

        // 3. Check pipeline summary.
        var pipe = OkBody(await co.Admin.GetAsync($"{co.Base}/crm/pipeline"));
        Assert.Equal(1, pipe["openLeads"]!.GetValue<int>());
        Assert.Equal(250000m, D(pipe, "totalOpenValue"));
        Assert.Equal(150000m, D(pipe, "weightedOpenValue"));

        // 4. Convert lead to a real ERP Customer.
        var conv = OkBody(await co.Admin.PostAsync($"{co.Base}/crm/leads/{leadId}/convert", new { customerCode = "CUST-ACME" }));
        var convertedLead = conv["lead"]!;
        var createdCustomer = conv["customer"]!;
        Assert.Equal("Won", S(convertedLead, "stage"));
        var customerId = Id(createdCustomer);
        Assert.Equal(customerId, convertedLead["convertedCustomerId"]!.GetValue<Guid>());
        Assert.Equal("CUST-ACME", S(createdCustomer, "code"));

        // 5. Open and resolve an AMC / Warranty Service Ticket linked to the converted customer.
        var ticket = OkBody(await co.Admin.PostAsync($"{co.Base}/crm/tickets", new
        {
            customerId, serialNumber = "SN-9001", subject = "Valve calibration check",
            description = "Quarterly AMC preventive visit", contractRef = "AMC-2026-01",
            priority = "High", status = "Open", openedOn = "2026-05-15", dueOn = "2026-05-18"
        }));
        var ticketId = Id(ticket);
        Assert.StartsWith("SRV-", S(ticket, "number"));

        var resolved = OkBody(await co.Admin.PutAsync($"{co.Base}/crm/tickets/{ticketId}", new
        {
            customerId, serialNumber = "SN-9001", subject = "Valve calibration check",
            description = "Quarterly AMC preventive visit", contractRef = "AMC-2026-01",
            priority = "High", status = "Resolved", openedOn = "2026-05-15", dueOn = "2026-05-18",
            resolvedOn = "2026-05-16", resolutionNotes = "Calibrated and passed QA."
        }));
        Assert.Equal("Resolved", S(resolved, "status"));
        Assert.Equal("Calibrated and passed QA.", S(resolved, "resolutionNotes"));
    }

    [PgFact]
    public async Task ChequePdf_And_OverdueInterestCalculation_WorkEndToEnd()
    {
        var co = await fx.NewCompanyAsync(requireApproval: false);

        // 1. Post a supplier cheque payment and download CTS-2010 Cheque Leaf PDF.
        var sup = await co.SupplierAsync("33");
        var pay = CreatedBody(await co.Admin.PostAsync($"{co.Base}/supplier-payments", new
        {
            branchId = co.HeadOffice, supplierId = sup, paymentDate = "2026-05-12",
            paidFromAccountId = co.Accounts["1121"], mode = "Cheque", reference = "CHQ-445566",
            amount = 25450.50m, notes = "Advance cheque", allocations = Array.Empty<object>()
        }));
        (await co.Admin.PostAsync($"{co.Base}/supplier-payments/{Id(pay)}/submit")).EnsureOk();

        var chqPdf = await co.Admin.GetAsync($"{co.Base}/supplier-payments/{Id(pay)}/cheque-pdf");
        chqPdf.EnsureOk();
        Assert.Equal("application/pdf", chqPdf.Raw.Content.Headers.ContentType!.MediaType);
        Assert.StartsWith("%PDF-", Encoding.ASCII.GetString(await chqPdf.Raw.Content.ReadAsByteArrayAsync(), 0, 5));

        // 2. Post an open sales invoice with dueDate 2026-04-01 (Total 10000, 0% GST) and calculate overdue interest as of 2026-07-10 with 10 grace days (90 chargeable days) @ 18% p.a.
        var cust = await co.CustomerAsync("33");
        var inv = CreatedBody(await co.Admin.PostAsync($"{co.Base}/sales-invoices", new
        {
            branchId = co.HeadOffice, customerId = cust, invoiceDate = "2026-04-01", dueDate = "2026-04-01",
            lines = new[] { new { accountId = co.Accounts["4100"], description = "AMC Annual Fee", quantity = 1m, rate = 10000m, discountPercent = 0m, gstRate = 0m } }
        }));
        (await co.Admin.PostAsync($"{co.Base}/sales-invoices/{Id(inv)}/post")).EnsureOk();

        // 2026-07-10 - 2026-04-01 = 100 days; minus 10 grace days = 90 chargeable days.
        // Simple interest = round(10000 * 0.18 * 90 / 365, 2) = 443.84
        var report = OkBody(await co.Admin.GetAsync($"{co.Base}/reports/sales/interest-calculation?asOf=2026-07-10&annualRate=18&graceDays=10"));
        Assert.Equal(10000m, D(report, "totalOutstanding"));
        Assert.Equal(443.84m, D(report, "totalInterest"));
        var row = Assert.Single(report["rows"]!.AsArray())!;
        Assert.Equal(90, row["overdueDays"]!.GetValue<int>());
        Assert.Equal(443.84m, D(row, "interestAmount"));

        // Export as PDF and CSV to verify ReportExport integration.
        var expPdf = await co.Admin.GetAsync($"{co.Base}/reports/sales/interest-calculation?asOf=2026-07-10&annualRate=18&graceDays=10&format=pdf");
        expPdf.EnsureOk();
        Assert.StartsWith("%PDF-", Encoding.ASCII.GetString(await expPdf.Raw.Content.ReadAsByteArrayAsync(), 0, 5));

        var expCsv = await co.Admin.GetAsync($"{co.Base}/reports/sales/interest-calculation?asOf=2026-07-10&annualRate=18&graceDays=10&format=csv");
        expCsv.EnsureOk();
        Assert.Contains("443.84", await expCsv.Raw.Content.ReadAsStringAsync());
    }
}
