using System.Net;
using System.Text.Json.Nodes;

namespace Rajex.Tests.Integration;

// TDS rates and thresholds below are arbitrary test configuration, not statutory values.
[Collection("api")]
public class TdsTests(ApiFixture fx)
{
    private static Guid Id(JsonNode n) => n["id"]!.GetValue<Guid>();
    private static decimal D(JsonNode n, string p) => n[p]!.GetValue<decimal>();
    private static string S(JsonNode n, string p) => n[p]!.GetValue<string>();

    private sealed record Ctx(CompanyCtx Co, Api Accountant, Api Approver, Guid Section);

    private async Task<Ctx> SetupAsync(string rateFrom = "2026-04-01")
    {
        var co = await fx.NewCompanyAsync(requireApproval: false);
        var sec = await co.Admin.PostAsync($"{co.Base}/tds-sections", new
        {
            code = "C1", name = "Contract work", thresholdMode = "FullAmountOnceExceeded",
            rates = new[] { new { effectiveFrom = rateFrom, rateIndividual = 1m, rateOther = 2m, rateNoPan = 20m, singleThreshold = 30000m, aggregateThreshold = 100000m } },
        });
        sec.EnsureStatus(HttpStatusCode.Created);
        return new Ctx(co, (await co.UserAsync("Accountant")).Api, (await co.UserAsync("Approver")).Api, Id(sec.Body!));
    }

    private static async Task<Guid> SupplierAsync(Ctx c, string code, bool registered = true, string deductee = "Other")
    {
        var r = await c.Co.Admin.PostAsync($"{c.Co.Base}/suppliers", new
        {
            code, name = $"Supplier {code}", stateCode = "33", gstin = registered ? CompanyCtx.Gstin("33") : null, deducteeType = deductee, tdsSectionId = c.Section,
        });
        r.EnsureStatus(HttpStatusCode.Created);
        return Id(r.Body!);
    }

    private static Task<ApiResult> DraftBillAsync(Ctx c, Api api, Guid supplier, string number, decimal amount, decimal gst = 18, object? extra = null, string date = "2026-05-10")
    {
        var body = new JsonObject
        {
            ["branchId"] = c.Co.HeadOffice, ["supplierId"] = supplier, ["supplierInvoiceNumber"] = number, ["invoiceDate"] = date, ["postingDate"] = date,
            ["lines"] = new JsonArray(new JsonObject { ["accountId"] = c.Co.Accounts["5200"], ["description"] = "Work", ["quantity"] = 1, ["rate"] = amount, ["gstRate"] = gst }),
        };
        if (extra is not null) foreach (var kv in System.Text.Json.JsonSerializer.SerializeToNode(extra)!.AsObject()) body[kv.Key] = kv.Value?.DeepClone();
        return api.PostAsync($"{c.Co.Base}/supplier-invoices", body);
    }

    private static async Task<JsonNode> PostedBillAsync(Ctx c, Guid supplier, string number, decimal amount, decimal gst = 18, object? extra = null, Api? api = null)
    {
        var d = await DraftBillAsync(c, api ?? c.Accountant, supplier, number, amount, gst, extra);
        d.EnsureStatus(HttpStatusCode.Created);
        var p = await (api ?? c.Accountant).PostAsync($"{c.Co.Base}/supplier-invoices/{Id(d.Body!)}/post");
        p.EnsureOk();
        Assert.Equal("Posted", S(p.Body!, "status"));
        return p.Body!;
    }

    private static async Task<decimal> BalanceAsync(CompanyCtx co, string account)
    {
        var tb = (await co.Admin.GetAsync($"{co.Base}/reports/trial-balance?from=2026-04-01&to=2027-03-31")).Body!;
        Assert.True(tb["isBalanced"]!.GetValue<bool>());
        var row = tb["rows"]!.AsArray().FirstOrDefault(r => S(r!, "code") == account);
        return row is null ? 0 : D(row, "closingDebit") - D(row, "closingCredit");
    }

    [PgFact]
    public async Task Supplier_bills_deduct_tds_on_thresholds_with_catch_up_and_net_payable()
    {
        var c = await SetupAsync();
        var co = c.Co;
        var supplier = await SupplierAsync(c, "CONTR");

        // 1) 20,000 — below the single-bill and yearly thresholds: no TDS. The draft already previews the result.
        var b1 = await PostedBillAsync(c, supplier, "B-1", 20000);
        Assert.Equal(0m, D(b1, "tdsAmount"));
        Assert.Equal(23600m, D(b1, "payableAmount"));

        // 2) 40,000 — above the single-bill threshold: 2% on this bill only (base excludes GST).
        var preview = (await DraftBillAsync(c, c.Accountant, supplier, "B-2", 40000)).Body!;
        Assert.Equal(800m, D(preview, "tdsAmount"));
        var b2 = (await c.Accountant.PostAsync($"{co.Base}/supplier-invoices/{Id(preview)}/post")).Body!;
        Assert.Equal(40000m, D(b2, "tdsBase"));
        Assert.Equal(800m, D(b2, "tdsAmount"));
        Assert.Equal(47200m, D(b2, "totalAmount"));
        Assert.Equal(46400m, D(b2, "payableAmount"));
        Assert.Equal(46400m, D(b2, "outstanding"));
        Assert.Equal("C1", S(b2, "tdsSectionCode"));

        // 3) 45,000 — the year's total crosses 1,00,000: TDS on this bill plus the 20,000 that escaped earlier = 2% of 65,000.
        var b3 = await PostedBillAsync(c, supplier, "B-3", 45000);
        Assert.Equal(65000m, D(b3, "tdsBase"));
        Assert.Equal(1300m, D(b3, "tdsAmount"));
        Assert.Contains("earlier bills", S(b3, "tdsNote"));

        // Ledger: TDS payable 2,100; the supplier is owed bills less TDS.
        Assert.Equal(-2100m, await BalanceAsync(co, "2130"));
        Assert.Equal(-(23600m + 47200m + 53100m - 2100m), await BalanceAsync(co, "2110"));

        // Payments settle the net amount only.
        object Pay(decimal amount, decimal alloc) => new
        {
            branchId = co.HeadOffice, supplierId = supplier, paymentDate = "2026-06-01", paidFromAccountId = co.Accounts["1121"], amount, mode = "BankTransfer",
            allocations = new[] { new { supplierInvoiceId = Id(b2), amount = alloc } },
        };
        Assert.Equal("payment.over_allocation", (await co.Admin.PostAsync($"{co.Base}/supplier-payments", Pay(47200m, 47200m))).Code);
        (await co.Admin.PostAsync($"{co.Base}/supplier-payments", Pay(46400m, 46400m))).EnsureStatus(HttpStatusCode.Created);

        // Aging shows the net open amounts and still agrees with the payable ledger.
        var aging = (await co.Admin.GetAsync($"{co.Base}/reports/purchasing/supplier-aging?asOf=2026-06-30")).Body!;
        var row = aging["rows"]!.AsArray().Single(r => r!["supplierId"]!.GetValue<Guid>() == supplier)!;
        Assert.Equal(23600m + 46400m + 51800m, D(row, "openInvoices"));
        Assert.Equal(0m, D(row, "unallocated"));
    }

    [PgFact]
    public async Task No_pan_rate_waivers_and_missing_rates()
    {
        var c = await SetupAsync();
        var co = c.Co;

        // Unregistered supplier without a PAN: the no-PAN rate (20%) applies; GST must be 0 for an unregistered supplier.
        var noPan = await SupplierAsync(c, "NOPAN", registered: false);
        var b = await PostedBillAsync(c, noPan, "N-1", 50000, gst: 0);
        Assert.Equal(10000m, D(b, "tdsAmount"));
        Assert.Equal(20m, D(b, "tdsRate"));

        // Skipping the supplier's TDS needs approver/tax rights and a reason; it is recorded on the bill.
        var withPan = await SupplierAsync(c, "WAIVE");
        Assert.Equal(HttpStatusCode.Forbidden, (await DraftBillAsync(c, c.Accountant, withPan, "W-1", 50000, extra: new { deductTds = false, tdsWaiverReason = "Certificate" })).Status);
        Assert.Equal("tds.waiver_reason", (await DraftBillAsync(c, co.Admin, withPan, "W-1", 50000, extra: new { deductTds = false })).Code);
        var waived = await PostedBillAsync(c, withPan, "W-1", 50000, extra: new { deductTds = false, tdsWaiverReason = "Lower deduction certificate (nil)" }, api: co.Admin);
        Assert.Equal(0m, D(waived, "tdsAmount"));
        Assert.Null(waived["tdsSectionId"]);
        Assert.Equal("Lower deduction certificate (nil)", S(waived, "tdsWaiverReason"));

        // A section with no rate in force on the bill date cannot be applied.
        var later = await SetupAsync(rateFrom: "2026-06-01");
        var s2 = await SupplierAsync(later, "LATE");
        Assert.Equal("tds.no_rate", (await DraftBillAsync(later, later.Accountant, s2, "L-1", 50000)).Code);
    }

    [PgFact]
    public async Task Purchase_lines_cannot_post_to_tds_ledgers()
    {
        var c = await SetupAsync();
        var supplier = await SupplierAsync(c, "LEDG");
        // TDS payable and receivable move only through bills, challans and receipts; a purchase line naming one is refused.
        foreach (var code in new[] { "1170", "2130" })
        {
            var body = new
            {
                branchId = c.Co.HeadOffice, supplierId = supplier, supplierInvoiceNumber = $"X-{code}", invoiceDate = "2026-05-10", postingDate = "2026-05-10",
                lines = new[] { new { accountId = c.Co.Accounts[code], description = "Misposted", quantity = 1m, rate = 100m, gstRate = 0m } },
            };
            Assert.Equal("purchase.account", (await c.Accountant.PostAsync($"{c.Co.Base}/supplier-invoices", body)).Code);
        }
    }

    [PgFact]
    public async Task Tds_deposits_are_limited_to_undeposited_tds_and_need_a_second_person()
    {
        var c = await SetupAsync();
        var co = c.Co;
        var supplier = await SupplierAsync(c, "DEP");
        await PostedBillAsync(c, supplier, "D-1", 50000); // TDS 1,000 in May

        var pending = (await c.Accountant.GetAsync($"{co.Base}/tds-challans/pending/2026-05-01")).Body!.AsArray();
        Assert.Equal(1000m, D(pending.Single()!, "pending"));
        Assert.Empty((await c.Accountant.GetAsync($"{co.Base}/tds-challans/pending/2026-04-01")).Body!.AsArray());

        object Challan(decimal amount) => new
        {
            branchId = co.HeadOffice, challanDate = "2026-06-05", paidFromAccountId = co.Accounts["1121"], periodMonth = "2026-05-01",
            bsrCode = "0510002", challanSerial = "00042", lines = new[] { new { tdsSectionId = c.Section, amount } },
        };
        Assert.Equal("tds_challan.over_deposit", (await c.Accountant.PostAsync($"{co.Base}/tds-challans", Challan(1000.01m))).Code);
        Assert.Equal("tds_challan.bsr", (await c.Accountant.PostAsync($"{co.Base}/tds-challans", new
        {
            branchId = co.HeadOffice, challanDate = "2026-06-05", paidFromAccountId = co.Accounts["1121"], periodMonth = "2026-05-01", bsrCode = "51",
            lines = new[] { new { tdsSectionId = c.Section, amount = 10m } },
        })).Code);

        var headers = new Dictionary<string, string> { ["Idempotency-Key"] = $"tc-{Guid.NewGuid()}" };
        var created = await c.Accountant.PostAsync($"{co.Base}/tds-challans", Challan(1000m), headers);
        created.EnsureStatus(HttpStatusCode.Created);
        var replay = await c.Accountant.PostAsync($"{co.Base}/tds-challans", Challan(1000m), headers);
        Assert.Equal(Id(created.Body!), Id(replay.Body!));
        Assert.StartsWith("TC/", S(created.Body!, "number"));
        var id = Id(created.Body!);

        var submitted = (await c.Accountant.PostAsync($"{co.Base}/tds-challans/{id}/submit")).Body!;
        Assert.Equal("PendingApproval", S(submitted, "status"));
        // A pending challan already reserves the TDS: a second one cannot claim it.
        Assert.Equal("tds_challan.over_deposit", (await c.Accountant.PostAsync($"{co.Base}/tds-challans", Challan(1m))).Code);
        Assert.Equal(HttpStatusCode.Forbidden, (await c.Accountant.PostAsync($"{co.Base}/tds-challans/{id}/approve")).Status);
        var posted = (await c.Approver.PostAsync($"{co.Base}/tds-challans/{id}/approve")).Body!;
        Assert.Equal("Posted", S(posted, "status"));
        Assert.NotNull(posted["journalId"]);
        Assert.Equal(0m, await BalanceAsync(co, "2130"));
        Assert.Equal(0m, D((await c.Accountant.GetAsync($"{co.Base}/tds-challans/pending/2026-05-01")).Body!.AsArray().Single()!, "pending"));

        // Reversing a deposit recorded in error re-opens the TDS for deposit.
        Assert.Equal(HttpStatusCode.Forbidden, (await c.Accountant.PostAsync($"{co.Base}/tds-challans/{id}/cancel", new { reason = "Wrong" })).Status);
        (await c.Approver.PostAsync($"{co.Base}/tds-challans/{id}/cancel", new { reason = "Recorded against the wrong month" })).EnsureOk();
        Assert.Equal(-1000m, await BalanceAsync(co, "2130"));
        Assert.Equal(1000m, D((await c.Accountant.GetAsync($"{co.Base}/tds-challans/pending/2026-05-01")).Body!.AsArray().Single()!, "pending"));
    }

    [PgFact]
    public async Task Customer_receipts_record_tds_deducted_by_the_customer()
    {
        var co = await fx.NewCompanyAsync(requireApproval: false);
        var (accountant, _) = await co.UserAsync("Accountant");
        var customer = await co.CustomerAsync();
        var draft = await accountant.PostAsync($"{co.Base}/sales-invoices", new
        {
            branchId = co.HeadOffice, customerId = customer, invoiceDate = "2026-05-10",
            lines = new[] { new { accountId = co.Accounts["4100"], description = "Consulting", hsnCode = "998311", quantity = 1m, uom = "nos", rate = 10000m, discountPercent = 0m, gstRate = 18m } },
        });
        draft.EnsureStatus(HttpStatusCode.Created);
        var inv = (await accountant.PostAsync($"{co.Base}/sales-invoices/{Id(draft.Body!)}/post")).Body!;
        Assert.Equal(11800m, D(inv, "totalAmount"));

        object Receipt(decimal amount, decimal tds, decimal alloc) => new
        {
            branchId = co.HeadOffice, customerId = customer, receiptDate = "2026-06-01", depositAccountId = co.Accounts["1121"], amount, mode = "BankTransfer",
            tdsAmount = tds, tdsSection = "c1", allocations = new[] { new { salesInvoiceId = Id(inv), amount = alloc } },
        };
        Assert.Equal("receipt.over_allocated", (await accountant.PostAsync($"{co.Base}/customer-receipts", Receipt(11600m, 200m, 11800.01m))).Code);
        Assert.Equal("receipt.tds", (await accountant.PostAsync($"{co.Base}/customer-receipts", Receipt(11600m, -1m, 11600m))).Code);
        var rc = await accountant.PostAsync($"{co.Base}/customer-receipts", Receipt(11600m, 200m, 11800m));
        rc.EnsureStatus(HttpStatusCode.Created);
        Assert.Equal("C1", S(rc.Body!, "tdsSection"));
        (await accountant.PostAsync($"{co.Base}/customer-receipts/{Id(rc.Body!)}/post")).EnsureOk();

        Assert.Equal(0m, D((await accountant.GetAsync($"{co.Base}/sales-invoices/{Id(inv)}")).Body!, "outstanding"));
        Assert.Equal(200m, await BalanceAsync(co, "1170"));
        Assert.Equal(11600m, await BalanceAsync(co, "1121"));
        Assert.Equal(0m, await BalanceAsync(co, "1130"));
    }
}
