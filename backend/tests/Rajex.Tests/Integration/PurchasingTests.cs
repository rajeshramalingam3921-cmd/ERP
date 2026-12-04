using System.Net;
using System.Text.Json.Nodes;
using Npgsql;

namespace Rajex.Tests.Integration;

[Collection("api")]
public class PurchasingTests(ApiFixture fx)
{
    private static Dictionary<string, string> Key(string k) => new() { ["Idempotency-Key"] = k };
    private static Guid Id(JsonNode n) => n["id"]!.GetValue<Guid>();
    private static decimal D(JsonNode n, string p) => n[p]!.GetValue<decimal>();
    private static string S(JsonNode n, string p) => n[p]!.GetValue<string>();

    /// <summary>Company + users for each purchasing role. Journals post directly; purchase approvals stay on.</summary>
    private sealed class P2P(CompanyCtx co, Api purchaser, Api approver, Api store, Api accountant)
    {
        public CompanyCtx Co { get; } = co;
        public Api Purchaser { get; } = purchaser;
        public Api Approver { get; } = approver;
        public Api Store { get; } = store;
        public Api Accountant { get; } = accountant;
    }

    private async Task<P2P> SetupAsync()
    {
        var co = await fx.NewCompanyAsync(requireApproval: false);
        return new P2P(co, (await co.UserAsync("Purchaser")).Api, (await co.UserAsync("Approver")).Api,
            (await co.UserAsync("Storekeeper")).Api, (await co.UserAsync("Accountant")).Api);
    }

    /// <summary>Creates, submits and approves a PO; returns it.</summary>
    private static async Task<JsonNode> ApprovedPoAsync(P2P p, Guid supplier, params (string Account, decimal Qty, decimal Rate, decimal Gst)[] lines)
    {
        var co = p.Co;
        var r = await p.Purchaser.PostAsync($"{co.Base}/purchase-orders", new
        {
            branchId = co.HeadOffice, supplierId = supplier, orderDate = "2026-05-01",
            lines = lines.Select((l, i) => new { description = $"Item {i + 1}", accountId = co.Accounts[l.Account], quantity = l.Qty, uom = "nos", rate = l.Rate, gstRate = l.Gst }),
        });
        r.EnsureStatus(HttpStatusCode.Created);
        var id = Id(r.Body!);
        var sub = await p.Purchaser.PostAsync($"{co.Base}/purchase-orders/{id}/submit");
        sub.EnsureOk();
        Assert.Equal("PendingApproval", S(sub.Body!, "status"));
        var ap = await p.Approver.PostAsync($"{co.Base}/purchase-orders/{id}/approve");
        ap.EnsureOk();
        Assert.Equal("Approved", S(ap.Body!, "status"));
        return ap.Body!;
    }

    private static async Task<JsonNode> PostedGrnAsync(P2P p, JsonNode po, string date, params (int LineIndex, decimal Qty)[] lines)
    {
        var co = p.Co;
        var poLines = po["lines"]!.AsArray();
        var r = await p.Store.PostAsync($"{co.Base}/goods-receipts", new
        {
            purchaseOrderId = Id(po), receiptDate = date, supplierDeliveryNote = "DC-1",
            lines = lines.Select(l => new { purchaseOrderLineId = Id(poLines[l.LineIndex]!), quantity = l.Qty }),
        });
        r.EnsureStatus(HttpStatusCode.Created);
        var posted = await p.Store.PostAsync($"{co.Base}/goods-receipts/{Id(r.Body!)}/post");
        posted.EnsureOk();
        Assert.Equal("Posted", S(posted.Body!, "status"));
        return posted.Body!;
    }

    private static Task<ApiResult> InvoiceAsync(P2P p, Guid supplier, string number, params object[] lines) =>
        p.Accountant.PostAsync($"{p.Co.Base}/supplier-invoices", new
        {
            branchId = p.Co.HeadOffice, supplierId = supplier, supplierInvoiceNumber = number, invoiceDate = "2026-05-20", postingDate = "2026-05-20", lines,
        });

    private static object GrnLine(JsonNode grn, int index, decimal qty, decimal rate, decimal gst) =>
        new { goodsReceiptLineId = Id(grn["lines"]!.AsArray()[index]!), quantity = qty, rate, gstRate = gst };

    private static async Task<decimal> BalanceAsync(CompanyCtx co, string account)
    {
        var tb = (await co.Admin.GetAsync($"{co.Base}/reports/trial-balance?from=2026-04-01&to=2027-03-31")).Body!;
        Assert.True(tb["isBalanced"]!.GetValue<bool>());
        var row = tb["rows"]!.AsArray().FirstOrDefault(r => S(r!, "code") == account);
        return row is null ? 0 : D(row, "closingDebit") - D(row, "closingCredit");
    }

    [PgFact]
    public async Task Procure_to_pay_posts_the_right_ledger_entries_and_reconciles()
    {
        var p = await SetupAsync();
        var co = p.Co;
        var supplier = await co.SupplierAsync("33");

        // Requisition → approval (maker-checker).
        var pr = await p.Purchaser.PostAsync($"{co.Base}/purchase-requisitions", new
        {
            branchId = co.HeadOffice, requisitionDate = "2026-04-25", lines = new[] { new { description = "Printer paper", quantity = 10m, uom = "box", estimatedRate = 95m } },
        });
        pr.EnsureStatus(HttpStatusCode.Created);
        var prId = Id(pr.Body!);
        Assert.StartsWith("PR/", S(pr.Body!, "number"));
        (await p.Purchaser.PostAsync($"{co.Base}/purchase-requisitions/{prId}/submit")).EnsureOk();
        Assert.Equal(HttpStatusCode.Forbidden, (await p.Purchaser.PostAsync($"{co.Base}/purchase-requisitions/{prId}/approve")).Status);
        (await p.Approver.PostAsync($"{co.Base}/purchase-requisitions/{prId}/approve")).EnsureOk();
        var prLine = Id((await p.Purchaser.GetAsync($"{co.Base}/purchase-requisitions/{prId}")).Body!["lines"]![0]!);

        // PO referencing the requisition line; 10 x 100 @ 18% intra-state.
        var poRes = await p.Purchaser.PostAsync($"{co.Base}/purchase-orders", new
        {
            branchId = co.HeadOffice, supplierId = supplier, orderDate = "2026-05-01",
            lines = new[] { new { requisitionLineId = (Guid?)prLine, description = "Printer paper", accountId = co.Accounts["5200"], quantity = 10m, uom = "box", rate = 100m, gstRate = 18m } },
        });
        poRes.EnsureStatus(HttpStatusCode.Created);
        Assert.Equal(1180m, D(poRes.Body!, "totalAmount"));
        Assert.False(poRes.Body!["isInterState"]!.GetValue<bool>());
        var poId = Id(poRes.Body!);
        (await p.Purchaser.PostAsync($"{co.Base}/purchase-orders/{poId}/submit")).EnsureOk();
        var po = (await p.Approver.PostAsync($"{co.Base}/purchase-orders/{poId}/approve")).Body!;
        Assert.Equal("Approved", S(po, "status"));
        Assert.Equal("Closed", S((await p.Purchaser.GetAsync($"{co.Base}/purchase-requisitions/{prId}")).Body!, "status"));

        // Partial receipts 6 + 4; over-receipt blocked.
        var grn1 = await PostedGrnAsync(p, po, "2026-05-10", (0, 6m));
        Assert.Equal(600m, D(grn1, "totalAmount"));
        var over = await p.Store.PostAsync($"{co.Base}/goods-receipts", new { purchaseOrderId = poId, receiptDate = "2026-05-11", lines = new[] { new { purchaseOrderLineId = Id(po["lines"]![0]!), quantity = 5m } } });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, over.Status);
        Assert.Equal("grn.over_receipt", over.Code);
        var grn2 = await PostedGrnAsync(p, po, "2026-05-12", (0, 4m));
        Assert.Equal(1000m, await BalanceAsync(co, "5200"));
        Assert.Equal(-1000m, await BalanceAsync(co, "2160"));

        // Invoice for the first receipt: matched, posts directly.
        var inv1 = await InvoiceAsync(p, supplier, "INV-0001", GrnLine(grn1, 0, 6m, 100m, 18m));
        inv1.EnsureStatus(HttpStatusCode.Created);
        Assert.Equal("Matched", S(inv1.Body!, "matchStatus"));
        Assert.Equal(708m, D(inv1.Body!, "totalAmount"));
        Assert.Equal(54m, D(inv1.Body!, "cgst"));
        Assert.Equal(54m, D(inv1.Body!, "sgst"));
        var inv1Posted = (await p.Accountant.PostAsync($"{co.Base}/supplier-invoices/{Id(inv1.Body!)}/post")).Body!;
        Assert.Equal("Posted", S(inv1Posted, "status"));
        Assert.Equal(708m, D(inv1Posted, "outstanding"));

        // Duplicate bill (same number, different formatting) is refused.
        var dup = await InvoiceAsync(p, supplier, "inv 1", GrnLine(grn2, 0, 4m, 100m, 18m));
        Assert.Equal(HttpStatusCode.Conflict, dup.Status);
        Assert.Equal("supplier_invoice.duplicate", dup.Code);

        // Over-invoicing (more than received-not-invoiced) is a hard block.
        var overInv = await InvoiceAsync(p, supplier, "INV-0002", GrnLine(grn2, 0, 5m, 100m, 18m));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, overInv.Status);
        Assert.Equal("match.over_invoiced", overInv.Code);

        // Price outside tolerance → exception routed to approval; the accountant cannot self-approve.
        var inv2 = await InvoiceAsync(p, supplier, "INV-0002", GrnLine(grn2, 0, 4m, 110m, 18m));
        inv2.EnsureStatus(HttpStatusCode.Created);
        Assert.Equal("Exception", S(inv2.Body!, "matchStatus"));
        var inv2Id = Id(inv2.Body!);
        var pending = (await p.Accountant.PostAsync($"{co.Base}/supplier-invoices/{inv2Id}/post")).Body!;
        Assert.Equal("PendingApproval", S(pending, "status"));
        Assert.Equal(HttpStatusCode.Forbidden, (await p.Accountant.PostAsync($"{co.Base}/supplier-invoices/{inv2Id}/approve")).Status);
        var approved = await p.Approver.PostAsync($"{co.Base}/supplier-invoices/{inv2Id}/approve");
        approved.EnsureOk();
        Assert.Equal("Posted", S(approved.Body!, "status"));
        Assert.Equal(519.20m, D(approved.Body!, "totalAmount")); // 440 + 39.60 + 39.60

        // Ledger: GRNI fully cleared, variance 40, input tax 54+39.60 each, AP 708 + 519.20.
        Assert.Equal(0m, await BalanceAsync(co, "2160"));
        Assert.Equal(40m, await BalanceAsync(co, "5210"));
        Assert.Equal(93.60m, await BalanceAsync(co, "1161"));
        Assert.Equal(93.60m, await BalanceAsync(co, "1162"));
        Assert.Equal(-1227.20m, await BalanceAsync(co, "2110"));

        var grni = (await p.Accountant.GetAsync($"{co.Base}/reports/purchasing/grni")).Body!;
        Assert.Equal(0m, D(grni, "totalUninvoiced"));
        Assert.Equal(0m, D(grni, "difference"));

        // Payment of the first invoice + 100 advance; needs approval by a different user.
        var pay = await p.Accountant.PostAsync($"{co.Base}/supplier-payments", new
        {
            branchId = co.HeadOffice, supplierId = supplier, paymentDate = "2026-06-01", paidFromAccountId = co.Accounts["1121"], amount = 808m, mode = "BankTransfer",
            reference = "UTR123", allocations = new[] { new { supplierInvoiceId = Id(inv1.Body!), amount = 708m } },
        }, Key("pay-1"));
        pay.EnsureStatus(HttpStatusCode.Created);
        var replay = await p.Accountant.PostAsync($"{co.Base}/supplier-payments", new
        {
            branchId = co.HeadOffice, supplierId = supplier, paymentDate = "2026-06-01", paidFromAccountId = co.Accounts["1121"], amount = 808m, mode = "BankTransfer",
        }, Key("pay-1"));
        Assert.Equal(HttpStatusCode.OK, replay.Status);
        Assert.Equal(Id(pay.Body!), Id(replay.Body!));
        var payId = Id(pay.Body!);
        Assert.Equal("PendingApproval", S((await p.Accountant.PostAsync($"{co.Base}/supplier-payments/{payId}/submit")).Body!, "status"));
        Assert.Equal(HttpStatusCode.Forbidden, (await p.Accountant.PostAsync($"{co.Base}/supplier-payments/{payId}/approve")).Status);
        Assert.Equal("Posted", S((await p.Approver.PostAsync($"{co.Base}/supplier-payments/{payId}/approve")).Body!, "status"));
        Assert.Equal(0m, D((await p.Accountant.GetAsync($"{co.Base}/supplier-invoices/{Id(inv1.Body!)}")).Body!, "outstanding"));

        // Aging: open items 519.20, advance 100 → ledger balance 419.20; AP control reconciles to the sub-ledger.
        var aging = (await p.Accountant.GetAsync($"{co.Base}/reports/purchasing/supplier-aging?asOf=2026-06-30")).Body!;
        Assert.True(aging["isReconciled"]!.GetValue<bool>());
        var row = aging["rows"]!.AsArray().Single()!;
        Assert.Equal(519.20m, D(row, "openInvoices"));
        Assert.Equal(419.20m, D(row, "ledgerBalance"));
        Assert.Equal(-100m, D(row, "unallocated"));
        Assert.Equal(419.20m, D(aging, "controlAccountBalance"));

        var ledger = (await p.Accountant.GetAsync($"{co.Base}/reports/purchasing/supplier-ledger/{supplier}?from=2026-04-01&to=2027-03-31")).Body!;
        Assert.Equal(419.20m, D(ledger, "closingBalance"));
        Assert.Equal(3, ledger["entries"]!.AsArray().Count);

        var variance = (await p.Accountant.GetAsync($"{co.Base}/reports/purchasing/po-variance?from=2026-04-01&to=2027-03-31")).Body!;
        Assert.Equal(40m, D(variance, "totalPriceVariance"));
        var vrow = variance["rows"]!.AsArray().Single()!;
        Assert.Equal(10m, D(vrow, "receivedQuantity"));
        Assert.Equal(10m, D(vrow, "invoicedQuantity"));

        // System journals cannot be reversed directly; the source document must be cancelled.
        var inv1Journal = inv1Posted["journalId"]!.GetValue<Guid>();
        var rev = await co.Admin.PostAsync($"{co.Base}/journals/{inv1Journal}/reverse", new { reversalDate = "2026-06-30", reason = "test" });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, rev.Status);
        Assert.Equal("journal.system_source", rev.Code);
    }

    [PgFact]
    public async Task Cancelling_documents_reverses_their_entries_in_dependency_order()
    {
        var p = await SetupAsync();
        var co = p.Co;
        var supplier = await co.SupplierAsync("29"); // inter-state → IGST
        var po = await ApprovedPoAsync(p, supplier, ("1210", 2m, 5000m, 18m));
        Assert.True(po["isInterState"]!.GetValue<bool>());
        var grn = await PostedGrnAsync(p, po, "2026-05-10", (0, 2m));
        var inv = await InvoiceAsync(p, supplier, "B-77", GrnLine(grn, 0, 2m, 5000m, 18m));
        inv.EnsureStatus(HttpStatusCode.Created);
        Assert.Equal(1800m, D(inv.Body!, "igst"));
        var invId = Id(inv.Body!);
        (await p.Accountant.PostAsync($"{co.Base}/supplier-invoices/{invId}/post")).EnsureOk();
        Assert.Equal(1800m, await BalanceAsync(co, "1163"));

        var pay = await p.Accountant.PostAsync($"{co.Base}/supplier-payments", new
        {
            branchId = co.HeadOffice, supplierId = supplier, paymentDate = "2026-06-01", paidFromAccountId = co.Accounts["1121"], amount = 11800m, mode = "Cheque",
            allocations = new[] { new { supplierInvoiceId = invId, amount = 11800m } },
        });
        var payId = Id(pay.Body!);
        (await p.Accountant.PostAsync($"{co.Base}/supplier-payments/{payId}/submit")).EnsureOk();
        (await p.Approver.PostAsync($"{co.Base}/supplier-payments/{payId}/approve")).EnsureOk();

        // Over-allocation on a second payment is refused (the invoice is fully settled).
        var extra = await p.Accountant.PostAsync($"{co.Base}/supplier-payments", new
        {
            branchId = co.HeadOffice, supplierId = supplier, paymentDate = "2026-06-02", paidFromAccountId = co.Accounts["1121"], amount = 10m, mode = "Cash",
            allocations = new[] { new { supplierInvoiceId = invId, amount = 10m } },
        });
        Assert.Equal("payment.over_allocation", extra.Code);

        // Order matters: GRN (invoiced) and invoice (paid) cannot be cancelled first.
        Assert.Equal("grn.invoiced", (await p.Approver.PostAsync($"{co.Base}/goods-receipts/{Id(grn)}/cancel", new { reason = "wrong" })).Code);
        Assert.Equal("supplier_invoice.paid", (await p.Approver.PostAsync($"{co.Base}/supplier-invoices/{invId}/cancel", new { reason = "wrong" })).Code);
        // Cancelling a posted document needs purchase/payment approval rights and a reason.
        Assert.Equal(HttpStatusCode.Forbidden, (await p.Accountant.PostAsync($"{co.Base}/supplier-payments/{payId}/cancel", new { reason = "x" })).Status);
        Assert.Equal("payment.reason_required", (await p.Approver.PostAsync($"{co.Base}/supplier-payments/{payId}/cancel", new { })).Code);

        (await p.Approver.PostAsync($"{co.Base}/supplier-payments/{payId}/cancel", new { reason = "Cheque bounced" })).EnsureOk();
        Assert.Equal(11800m, D((await p.Accountant.GetAsync($"{co.Base}/supplier-invoices/{invId}")).Body!, "outstanding"));
        (await p.Approver.PostAsync($"{co.Base}/supplier-invoices/{invId}/cancel", new { reason = "Wrong supplier" })).EnsureOk();
        var grnAfter = (await p.Store.GetAsync($"{co.Base}/goods-receipts/{Id(grn)}")).Body!;
        Assert.Equal(0m, D(grnAfter["lines"]![0]!, "invoicedQuantity"));
        Assert.Equal(-10000m, await BalanceAsync(co, "2160")); // accrual is back

        // The bill number can be reused once the original is cancelled.
        var again = await InvoiceAsync(p, supplier, "B-77", GrnLine(grn, 0, 2m, 5000m, 18m));
        again.EnsureStatus(HttpStatusCode.Created);
        (await p.Accountant.PostAsync($"{co.Base}/supplier-invoices/{Id(again.Body!)}/cancel", new { })).EnsureOk(); // draft cancel

        (await p.Approver.PostAsync($"{co.Base}/goods-receipts/{Id(grn)}/cancel", new { reason = "Returned" })).EnsureOk();
        foreach (var acc in new[] { "1210", "1163", "2160", "2110", "1121" }) Assert.Equal(0m, await BalanceAsync(co, acc));
        var poAfter = (await p.Purchaser.GetAsync($"{co.Base}/purchase-orders/{Id(po)}")).Body!;
        Assert.Equal(0m, D(poAfter["lines"]![0]!, "receivedQuantity"));

        // Nothing was deleted: every journal (original + reversal) is still there.
        var journals = (await co.Admin.GetAsync($"{co.Base}/journals?pageSize=200")).Body!;
        Assert.Equal(6, journals["total"]!.GetValue<int>());
    }

    [PgFact]
    public async Task Direct_invoices_payable_party_rules_and_access_control()
    {
        var p = await SetupAsync();
        var co = p.Co;
        var supplier = await co.SupplierAsync("33");

        // Direct (non-PO) bill posts straight to the expense ledger.
        var inv = await InvoiceAsync(p, supplier, "RENT-APR", new { accountId = co.Accounts["5400"], description = "April rent", quantity = 1m, rate = 25000m, gstRate = 18m });
        inv.EnsureStatus(HttpStatusCode.Created);
        Assert.Equal("NotApplicable", S(inv.Body!, "matchStatus"));
        (await p.Accountant.PostAsync($"{co.Base}/supplier-invoices/{Id(inv.Body!)}/post")).EnsureOk();
        Assert.Equal(25000m, await BalanceAsync(co, "5400"));
        Assert.Equal(-29500m, await BalanceAsync(co, "2110"));

        // Control/tax accounts cannot be used as purchase lines.
        var bad = await InvoiceAsync(p, supplier, "X-1", new { accountId = co.Accounts["2110"], description = "x", quantity = 1m, rate = 1m, gstRate = 0m });
        Assert.Equal("purchase.account", bad.Code);

        // Manual journals on the payables control account must name the supplier.
        var noParty = await co.CreateAsync(co.Admin, "2026-05-01", [new("5800", 100, 0), new("2110", 0, 100)]);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, noParty.Status);
        Assert.Equal("journal.party_required", noParty.Code);
        (await co.CreateAsync(co.Admin, "2026-05-01", [new("5800", 100, 0), new("2110", 0, 100, supplier)])).EnsureStatus(HttpStatusCode.Created);

        // Role boundaries are enforced by the API.
        Assert.Equal(HttpStatusCode.Forbidden, (await p.Store.PostAsync($"{co.Base}/purchase-orders", new { branchId = co.HeadOffice, supplierId = supplier, orderDate = "2026-05-01",
            lines = new[] { new { description = "x", accountId = co.Accounts["5200"], quantity = 1m, rate = 1m, gstRate = 0m } } })).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await p.Purchaser.PostAsync($"{co.Base}/supplier-payments", new { branchId = co.HeadOffice, supplierId = supplier,
            paymentDate = "2026-05-01", paidFromAccountId = co.Accounts["1121"], amount = 1m, mode = "Cash" })).Status);
        var (viewer, _) = await co.UserAsync("Viewer");
        (await viewer.GetAsync($"{co.Base}/supplier-invoices")).EnsureOk();
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.PostAsync($"{co.Base}/suppliers", new { code = "V1", name = "V" })).Status);

        // Another company's users cannot see this company's purchasing data.
        var other = await fx.NewCompanyAsync();
        var (outsider, _) = await other.UserAsync("Accountant");
        Assert.Equal(HttpStatusCode.NotFound, (await outsider.GetAsync($"{co.Base}/supplier-invoices")).Status);
        // ...nor reference its supplier from their own company.
        var cross = await outsider.PostAsync($"{other.Base}/supplier-invoices", new { branchId = other.HeadOffice, supplierId = supplier, supplierInvoiceNumber = "Z1",
            invoiceDate = "2026-05-01", postingDate = "2026-05-01", lines = new[] { new { accountId = other.Accounts["5400"], description = "x", quantity = 1m, rate = 1m, gstRate = 0m } } });
        Assert.Equal("purchase.supplier", cross.Code);

        // Duplicate supplier GSTIN is refused; GSTIN fixes the state code and PAN.
        var s1 = await co.Admin.PostAsync($"{co.Base}/suppliers", new { code = "G1", name = "G one", gstin = "29ABCDE1234F1Z5" });
        s1.EnsureStatus(HttpStatusCode.Created);
        Assert.Equal("29", S(s1.Body!, "stateCode"));
        Assert.Equal("ABCDE1234F", S(s1.Body!, "pan"));
        Assert.Equal("supplier.duplicate_gstin", (await co.Admin.PostAsync($"{co.Base}/suppliers", new { code = "G2", name = "G two", gstin = "29ABCDE1234F1Z5" })).Code);
    }

    [PgFact]
    public async Task Concurrent_invoicing_and_payment_cannot_double_count()
    {
        var p = await SetupAsync();
        var co = p.Co;
        var supplier = await co.SupplierAsync("33");
        var po = await ApprovedPoAsync(p, supplier, ("5200", 5m, 200m, 0m));
        var grn = await PostedGrnAsync(p, po, "2026-05-10", (0, 5m));

        // Two draft bills for the full receipt are posted at the same time: only one may consume the GRN quantity.
        var a = await InvoiceAsync(p, supplier, "RACE-A", GrnLine(grn, 0, 5m, 200m, 0m));
        var b = await InvoiceAsync(p, supplier, "RACE-B", GrnLine(grn, 0, 5m, 200m, 0m));
        a.EnsureStatus(HttpStatusCode.Created);
        b.EnsureStatus(HttpStatusCode.Created);
        var drafts = new[] { Id(a.Body!), Id(b.Body!) };
        var race = await Task.WhenAll(drafts.Select(d => p.Accountant.PostAsync($"{co.Base}/supplier-invoices/{d}/post")));
        Assert.Single(race, r => r.Status == HttpStatusCode.OK);
        Assert.Single(race, r => r.Code == "match.over_invoiced");
        Assert.Equal(0m, await BalanceAsync(co, "2160"));
        Assert.Equal(-1000m, await BalanceAsync(co, "2110"));
        Assert.Equal(5m, D((await p.Store.GetAsync($"{co.Base}/goods-receipts/{Id(grn)}")).Body!["lines"]![0]!, "invoicedQuantity"));
        var invId = drafts[Array.FindIndex(race, r => r.Status == HttpStatusCode.OK)];

        // The same bill number submitted twice at once: one is accepted, the other is a duplicate.
        var dup = await Task.WhenAll(Enumerable.Range(0, 2).Select(_ =>
            InvoiceAsync(p, supplier, "SAME-1", new { accountId = co.Accounts["5800"], description = "x", quantity = 1m, rate = 10m, gstRate = 0m })));
        Assert.Single(dup, r => r.Status == HttpStatusCode.Created);
        Assert.Single(dup, r => r.Status == HttpStatusCode.Conflict && r.Code == "supplier_invoice.duplicate");

        // Two payments for the full invoice approved concurrently: only one settles it.
        async Task<Guid> SubmittedPaymentAsync()
        {
            var r = await p.Accountant.PostAsync($"{co.Base}/supplier-payments", new
            {
                branchId = co.HeadOffice, supplierId = supplier, paymentDate = "2026-06-01", paidFromAccountId = co.Accounts["1121"], amount = 1000m, mode = "BankTransfer",
                allocations = new[] { new { supplierInvoiceId = invId, amount = 1000m } },
            });
            r.EnsureStatus(HttpStatusCode.Created);
            (await p.Accountant.PostAsync($"{co.Base}/supplier-payments/{Id(r.Body!)}/submit")).EnsureOk();
            return Id(r.Body!);
        }
        var pay1 = await SubmittedPaymentAsync();
        var pay2 = await SubmittedPaymentAsync();
        var approvals = await Task.WhenAll(
            p.Approver.PostAsync($"{co.Base}/supplier-payments/{pay1}/approve"),
            p.Approver.PostAsync($"{co.Base}/supplier-payments/{pay2}/approve"));
        Assert.Single(approvals, r => r.Status == HttpStatusCode.OK);
        Assert.Single(approvals, r => r.Code == "payment.over_allocation");
        Assert.Equal(0m, D((await p.Accountant.GetAsync($"{co.Base}/supplier-invoices/{invId}")).Body!, "outstanding"));
        Assert.Equal(0m, await BalanceAsync(co, "2110")); // the SAME-1 bill is still a draft
        Assert.Equal(-1000m, await BalanceAsync(co, "1121"));
    }

    [PgFact]
    public async Task Database_refuses_to_alter_posted_purchase_documents()
    {
        var p = await SetupAsync();
        var co = p.Co;
        var supplier = await co.SupplierAsync();
        var inv = await InvoiceAsync(p, supplier, "DB-1", new { accountId = co.Accounts["5800"], description = "Stationery", quantity = 1m, rate = 500m, gstRate = 0m });
        var id = Id(inv.Body!);
        (await p.Accountant.PostAsync($"{co.Base}/supplier-invoices/{id}/post")).EnsureOk();

        await using var conn = new NpgsqlConnection(fx.ConnectionString);
        await conn.OpenAsync();
        async Task<string?> Try(string sql)
        {
            try { await new NpgsqlCommand(sql, conn) { Parameters = { new("id", id) } }.ExecuteNonQueryAsync(); return null; }
            catch (PostgresException e) { return e.MessageText; }
        }
        Assert.Contains("ledger_integrity", await Try("UPDATE supplier_invoices SET total_amount = 1, taxable_amount = 1 WHERE id = @id"));
        Assert.Contains("ledger_integrity", await Try("UPDATE supplier_invoices SET status = 'Draft' WHERE id = @id"));
        Assert.Contains("ledger_integrity", await Try("DELETE FROM supplier_invoices WHERE id = @id"));
        Assert.Contains("ledger_integrity", await Try("DELETE FROM supplier_invoice_lines WHERE supplier_invoice_id = @id"));
    }
}
