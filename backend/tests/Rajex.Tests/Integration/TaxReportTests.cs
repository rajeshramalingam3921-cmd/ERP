using System.Net;
using System.Text.Json.Nodes;

namespace Rajex.Tests.Integration;

// Thresholds and rates here are arbitrary test configuration, not statutory values.
[Collection("api")]
public class TaxReportTests(ApiFixture fx)
{
    private static Guid Id(JsonNode n) => n["id"]!.GetValue<Guid>();
    private static decimal D(JsonNode n, string p) => n[p]!.GetValue<decimal>();
    private static string S(JsonNode n, string p) => n[p]!.GetValue<string>();
    private const string Period = "from=2026-05-01&to=2026-05-31";

    private static async Task<Guid> CustomerAsync(CompanyCtx co, string code, object extra)
    {
        var body = new JsonObject { ["code"] = code, ["name"] = $"Customer {code}" };
        foreach (var kv in System.Text.Json.JsonSerializer.SerializeToNode(extra)!.AsObject()) body[kv.Key] = kv.Value?.DeepClone();
        var r = await co.Admin.PostAsync($"{co.Base}/customers", body);
        r.EnsureStatus(HttpStatusCode.Created);
        return Id(r.Body!);
    }

    private static async Task<JsonNode> InvoiceAsync(CompanyCtx co, Guid customer, decimal rate, decimal gst, string hsn = "998313", string date = "2026-05-10")
    {
        var d = await co.Admin.PostAsync($"{co.Base}/sales-invoices", new
        {
            branchId = co.HeadOffice, customerId = customer, invoiceDate = date,
            lines = new[] { new { accountId = co.Accounts["4100"], description = "Service", hsnCode = hsn, quantity = 1m, uom = "nos", rate, discountPercent = 0m, gstRate = gst } },
        });
        d.EnsureStatus(HttpStatusCode.Created);
        var p = (await co.Admin.PostAsync($"{co.Base}/sales-invoices/{Id(d.Body!)}/post")).Body!;
        Assert.Equal("Posted", S(p, "status"));
        return p;
    }

    private static TaxSection Sec(JsonNode report, string key)
    {
        var s = report["sections"]!.AsArray().Single(x => S(x!, "key") == key)!;
        return new(D(s, "taxableAmount"), D(s, "cgst"), D(s, "sgst"), D(s, "igst"));
    }
    private sealed record TaxSection(decimal Taxable, decimal Cgst, decimal Sgst, decimal Igst);

    [PgFact]
    public async Task Gst_registers_classify_supplies_and_reconcile_to_the_ledgers()
    {
        var co = await fx.NewCompanyAsync(requireApproval: false);
        (await co.Admin.PutAsync($"{co.Base}/tax-settings", new
        {
            enforceGstRates = false, minHsnDigits = 0, b2clThreshold = 100000m, lutNumber = "LUT-TEST-1", lutValidFrom = "2026-04-01", lutValidTo = "2027-03-31",
        })).EnsureOk();
        var (approver, _) = await co.UserAsync("Approver");

        var b2b = await CustomerAsync(co, "B2B", new { stateCode = "33", gstin = CompanyCtx.Gstin("33") });
        var local = await CustomerAsync(co, "WALKIN", new { stateCode = "33" });
        var farUnreg = await CustomerAsync(co, "FAR", new { stateCode = "29" });
        var sez = await CustomerAsync(co, "SEZ", new { stateCode = "33", gstTreatment = "Sez", gstin = CompanyCtx.Gstin("33") });
        var export = await CustomerAsync(co, "EXP", new { gstTreatment = "Overseas" });

        var invB2b = await InvoiceAsync(co, b2b, 10000, 18);           // B2B: CGST 900 + SGST 900
        await InvoiceAsync(co, local, 2000, 18, hsn: "998314");         // B2CS: 180 + 180
        await InvoiceAsync(co, farUnreg, 150000, 18);                   // B2CL (inter-state, above threshold): IGST 27,000
        await InvoiceAsync(co, farUnreg, 50000, 18);                    // inter-state but below threshold: B2CS, IGST 9,000
        await InvoiceAsync(co, sez, 20000, 0);                          // SEZ under LUT: zero-rated
        await InvoiceAsync(co, export, 30000, 0);                       // export under LUT
        var cancelled = await InvoiceAsync(co, local, 1000, 18);        // cancelled in the same month: nets to nil
        (await co.Admin.PostAsync($"{co.Base}/sales-invoices/{Id(cancelled)}/cancel", new { reason = "Raised in error", reversalDate = "2026-05-20" })).EnsureOk();

        // Credit note on the B2B invoice: 1,000 + 90 + 90 under CDNR.
        var cn = await co.Admin.PostAsync($"{co.Base}/customer-notes", new
        {
            kind = "CreditNote", salesInvoiceId = Id(invB2b), noteDate = "2026-05-25", reason = "PriceAdjustment", reasonText = "Rate revision",
            lines = new[] { new { salesInvoiceLineId = Id(invB2b["lines"]![0]!), quantity = 1m, rate = 1000m } },
        });
        cn.EnsureStatus(HttpStatusCode.Created);
        var cnSubmitted = (await co.Admin.PostAsync($"{co.Base}/customer-notes/{Id(cn.Body!)}/submit")).Body!;
        if (S(cnSubmitted, "status") == "PendingApproval") (await approver.PostAsync($"{co.Base}/customer-notes/{Id(cn.Body!)}/approve")).EnsureOk();

        // Inward: a registered supplier's bill (input tax) and an unregistered one (no GST).
        var reg = await co.SupplierAsync();
        var unreg = await co.SupplierAsync(registered: false);
        foreach (var (sup, no, gst) in new[] { (reg, "R-1", 18m), (unreg, "U-1", 0m) })
        {
            var bill = await co.Admin.PostAsync($"{co.Base}/supplier-invoices", new
            {
                branchId = co.HeadOffice, supplierId = sup, supplierInvoiceNumber = no, invoiceDate = "2026-05-12", postingDate = "2026-05-12",
                lines = new[] { new { accountId = co.Accounts["5200"], description = "Supplies", quantity = 1m, rate = 5000m, gstRate = gst } },
            });
            bill.EnsureStatus(HttpStatusCode.Created);
            (await co.Admin.PostAsync($"{co.Base}/supplier-invoices/{Id(bill.Body!)}/post")).EnsureOk();
        }

        var outward = (await co.Admin.GetAsync($"{co.Base}/reports/tax/gst-outward?{Period}")).Body!;
        Assert.Equal(new TaxSection(10000, 900, 900, 0), Sec(outward, "B2B"));
        Assert.Equal(new TaxSection(150000, 0, 0, 27000), Sec(outward, "B2CL"));
        Assert.Equal(new TaxSection(52000, 180, 180, 9000), Sec(outward, "B2CS")); // the cancelled invoice and its cancellation net to nil
        Assert.Equal(new TaxSection(20000, 0, 0, 0), Sec(outward, "SEZWOP"));
        Assert.Equal(new TaxSection(30000, 0, 0, 0), Sec(outward, "EXPWOP"));
        Assert.Equal(new TaxSection(-1000, -90, -90, 0), Sec(outward, "CDNR"));
        Assert.Contains(outward["rows"]!.AsArray(), r => S(r!, "documentType") == "Cancellation" && D(r!, "taxableAmount") == -1000);
        Assert.Empty(outward["warnings"]!.AsArray());

        var hsn = (await co.Admin.GetAsync($"{co.Base}/reports/tax/hsn-summary?{Period}")).Body!;
        var row = hsn["rows"]!.AsArray().Single(r => S(r!, "hsnCode") == "998314" && D(r!, "gstRate") == 18)!;
        Assert.Equal(2000m, D(row, "taxableAmount")); // 2,000 + 1,000 − 1,000 cancelled

        var inward = (await co.Admin.GetAsync($"{co.Base}/reports/tax/gst-inward?{Period}")).Body!;
        Assert.Equal(new TaxSection(5000, 450, 450, 0), Sec(inward, "B2B"));
        Assert.Equal(new TaxSection(5000, 0, 0, 0), Sec(inward, "Unregistered"));

        // Summary: registers agree with the six GST ledgers; net CGST = 900 + 180 − 90 − 450.
        var summary = (await co.Admin.GetAsync($"{co.Base}/reports/tax/gst-summary?{Period}")).Body!;
        Assert.True(summary["isReconciled"]!.GetValue<bool>(), summary.ToJsonString());
        Assert.Equal(540m, D(summary, "netCgst"));
        Assert.Equal(36000m, D(summary, "netIgst"));

        // A manual journal on a GST ledger is not in any register: the difference is shown, not hidden.
        await co.PostJournalAsync("2026-05-28", new Line("2121", 0, 10, null), new Line("5200", 10, 0, null));
        var after = (await co.Admin.GetAsync($"{co.Base}/reports/tax/gst-summary?{Period}")).Body!;
        Assert.False(after["isReconciled"]!.GetValue<bool>());
        Assert.Equal(-10m, D(after["output"]!.AsArray().Single(c => S(c!, "component") == "CGST")!, "difference"));

        // CSV export.
        var csv = await co.Admin.GetAsync($"{co.Base}/reports/tax/gst-outward?{Period}&format=csv");
        Assert.Equal("text/csv", csv.Raw.Content.Headers.ContentType!.MediaType);
        var text = await csv.Raw.Content.ReadAsStringAsync();
        Assert.Contains("Section,Document,Number,Date,Customer,GSTIN", text);
        Assert.Contains("B2CL", text);

        // Tax reports need tax.view.
        var (sales, _) = await co.UserAsync("Sales");
        Assert.Equal(HttpStatusCode.Forbidden, (await sales.GetAsync($"{co.Base}/reports/tax/gst-summary?{Period}")).Status);
    }

    [PgFact]
    public async Task Missing_b2cl_threshold_is_flagged()
    {
        var co = await fx.NewCompanyAsync(requireApproval: false);
        var far = await CustomerAsync(co, "FAR", new { stateCode = "29" });
        await InvoiceAsync(co, far, 300000, 18);
        var outward = (await co.Admin.GetAsync($"{co.Base}/reports/tax/gst-outward?{Period}")).Body!;
        Assert.Equal(300000m, Sec(outward, "B2CS").Taxable);
        Assert.Single(outward["warnings"]!.AsArray());
    }

    [PgFact]
    public async Task Tds_registers_reconcile_to_the_tds_ledgers()
    {
        var co = await fx.NewCompanyAsync(requireApproval: false);
        var (accountant, _) = await co.UserAsync("Accountant");
        var (approver, _) = await co.UserAsync("Approver");
        var sec = await co.Admin.PostAsync($"{co.Base}/tds-sections", new
        {
            code = "P1", name = "Professional fees", thresholdMode = "FullAmountOnceExceeded",
            rates = new[] { new { effectiveFrom = "2026-04-01", rateIndividual = 10m, rateOther = 10m, rateNoPan = 20m, singleThreshold = (decimal?)null, aggregateThreshold = 30000m } },
        });
        sec.EnsureStatus(HttpStatusCode.Created);
        var supplier = await co.Admin.PostAsync($"{co.Base}/suppliers", new { code = "PRO", name = "Consultant", stateCode = "33", gstin = CompanyCtx.Gstin("33"), tdsSectionId = Id(sec.Body!) });
        supplier.EnsureStatus(HttpStatusCode.Created);
        var bill = await accountant.PostAsync($"{co.Base}/supplier-invoices", new
        {
            branchId = co.HeadOffice, supplierId = Id(supplier.Body!), supplierInvoiceNumber = "F-1", invoiceDate = "2026-05-05", postingDate = "2026-05-05",
            lines = new[] { new { accountId = co.Accounts["5200"], description = "Advisory", quantity = 1m, rate = 50000m, gstRate = 18m } },
        });
        bill.EnsureStatus(HttpStatusCode.Created);
        Assert.Equal(5000m, D((await accountant.PostAsync($"{co.Base}/supplier-invoices/{Id(bill.Body!)}/post")).Body!, "tdsAmount"));

        var ch = await accountant.PostAsync($"{co.Base}/tds-challans", new
        {
            branchId = co.HeadOffice, challanDate = "2026-06-05", paidFromAccountId = co.Accounts["1121"], periodMonth = "2026-05-01",
            lines = new[] { new { tdsSectionId = Id(sec.Body!), amount = 3000m } },
        });
        ch.EnsureStatus(HttpStatusCode.Created);
        (await accountant.PostAsync($"{co.Base}/tds-challans/{Id(ch.Body!)}/submit")).EnsureOk();
        (await approver.PostAsync($"{co.Base}/tds-challans/{Id(ch.Body!)}/approve")).EnsureOk();

        var may = (await accountant.GetAsync($"{co.Base}/reports/tax/tds-register?{Period}")).Body!;
        Assert.Equal(5000m, D(may, "totalDeducted"));
        Assert.Equal(0m, D(may, "totalDeposited"));
        Assert.Equal(5000m, D(may, "outstandingAsOfTo"));
        Assert.True(may["isReconciled"]!.GetValue<bool>());
        var june = (await accountant.GetAsync($"{co.Base}/reports/tax/tds-register?from=2026-06-01&to=2026-06-30")).Body!;
        Assert.Equal(3000m, D(june, "totalDeposited"));
        Assert.Equal(2000m, D(june, "outstandingAsOfTo"));
        Assert.Equal(2000m, D(june, "ledgerBalance"));
        Assert.True(june["isReconciled"]!.GetValue<bool>());
        var csv = await accountant.GetAsync($"{co.Base}/reports/tax/tds-register?from=2026-04-01&to=2026-06-30&format=csv");
        var text = await csv.Raw.Content.ReadAsStringAsync();
        Assert.Contains("Deducted,Bill", text);
        Assert.Contains("Deposited,Challan", text);

        // TDS receivable from a customer receipt.
        var customer = await co.CustomerAsync();
        var inv = await InvoiceAsync(co, customer, 10000, 18);
        var rc = await co.Admin.PostAsync($"{co.Base}/customer-receipts", new
        {
            branchId = co.HeadOffice, customerId = customer, receiptDate = "2026-05-20", depositAccountId = co.Accounts["1121"], amount = 10800m, mode = "BankTransfer",
            tdsAmount = 1000m, tdsSection = "P1", allocations = new[] { new { salesInvoiceId = Id(inv), amount = 11800m } },
        });
        rc.EnsureStatus(HttpStatusCode.Created);
        (await co.Admin.PostAsync($"{co.Base}/customer-receipts/{Id(rc.Body!)}/post")).EnsureOk();
        var recv = (await accountant.GetAsync($"{co.Base}/reports/tax/tds-receivable?{Period}")).Body!;
        Assert.Equal(1000m, D(recv, "total"));
        Assert.Equal(1000m, D(recv, "ledgerBalance"));
        Assert.True(recv["isReconciled"]!.GetValue<bool>());
    }
}
