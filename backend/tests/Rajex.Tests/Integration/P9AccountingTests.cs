using System.Net;
using System.Text.Json.Nodes;

namespace Rajex.Tests.Integration;

/// <summary>Supplier debit notes / purchase returns, contra vouchers, customer refunds and supplier quotations.</summary>
// TDS rates and thresholds below are arbitrary test configuration, not statutory values.
[Collection("api")]
public class P9AccountingTests(ApiFixture fx)
{
    private static Dictionary<string, string> Key(string k) => new() { ["Idempotency-Key"] = k };
    private static Guid Id(JsonNode n) => n["id"]!.GetValue<Guid>();
    private static decimal D(JsonNode n, string p) => n[p]!.GetValue<decimal>();
    private static string S(JsonNode n, string p) => n[p]!.GetValue<string>();

    private static async Task<decimal> BalanceAsync(CompanyCtx co, string account)
    {
        var tb = (await co.Admin.GetAsync($"{co.Base}/reports/trial-balance?from=2026-04-01&to=2027-03-31")).Body!;
        Assert.True(tb["isBalanced"]!.GetValue<bool>());
        var row = tb["rows"]!.AsArray().FirstOrDefault(r => S(r!, "code") == account);
        return row is null ? 0 : D(row, "closingDebit") - D(row, "closingCredit");
    }

    // ------------------------------------------------------------------ debit notes / purchase returns

    private sealed record P2P(CompanyCtx Co, Api Purchaser, Api Approver, Api Store, Api Accountant, Guid Main);

    private async Task<P2P> P2PAsync()
    {
        var co = await fx.NewCompanyAsync(requireApproval: false);
        var main = (await co.Admin.GetAsync($"{co.Base}/warehouses")).Body!.AsArray().Single(w => S(w!, "code") == "MAIN")!;
        return new P2P(co, (await co.UserAsync("Purchaser")).Api, (await co.UserAsync("Approver")).Api, (await co.UserAsync("Storekeeper")).Api,
            (await co.UserAsync("Accountant")).Api, Id(main));
    }

    private static async Task<JsonNode> StockItemAsync(P2P p, string code)
    {
        var unit = Id((await p.Co.Admin.GetAsync($"{p.Co.Base}/units")).Body!.AsArray().Single(u => S(u!, "code") == "NOS")!);
        var r = await p.Store.PostAsync($"{p.Co.Base}/items", new
        {
            code, name = $"Item {code}", unitId = unit, type = "Stock", hsnCode = "9401", gstRate = 18m, salesRate = 200m, incomeAccountId = p.Co.Accounts["4100"],
        });
        r.EnsureStatus(HttpStatusCode.Created);
        return r.Body!;
    }

    /// <summary>PO → GRN (10 received) → bill of 10 × 100 at 18% intra-state, posted.</summary>
    private static async Task<(JsonNode Bill, JsonNode Item, Guid Supplier)> StockBillAsync(P2P p, decimal qty = 10m, decimal rate = 100m)
    {
        var co = p.Co;
        var supplier = await co.SupplierAsync("33");
        var item = await StockItemAsync(p, "IT" + Guid.NewGuid().ToString("N")[..6].ToUpperInvariant());
        var po = await p.Purchaser.PostAsync($"{co.Base}/purchase-orders", new
        {
            branchId = co.HeadOffice, supplierId = supplier, orderDate = "2026-05-01",
            lines = new[] { new { itemId = Id(item), description = S(item, "name"), accountId = co.Accounts["5200"], quantity = qty, uom = "nos", rate, gstRate = 18m } },
        });
        po.EnsureStatus(HttpStatusCode.Created);
        (await p.Purchaser.PostAsync($"{co.Base}/purchase-orders/{Id(po.Body!)}/submit")).EnsureOk();
        var approved = (await p.Approver.PostAsync($"{co.Base}/purchase-orders/{Id(po.Body!)}/approve")).Body!;
        var grn = await p.Store.PostAsync($"{co.Base}/goods-receipts", new
        {
            purchaseOrderId = Id(approved), receiptDate = "2026-05-10", warehouseId = p.Main,
            lines = new[] { new { purchaseOrderLineId = Id(approved["lines"]![0]!), quantity = qty } },
        });
        grn.EnsureStatus(HttpStatusCode.Created);
        var grnPosted = (await p.Store.PostAsync($"{co.Base}/goods-receipts/{Id(grn.Body!)}/post")).Body!;
        var bill = await p.Accountant.PostAsync($"{co.Base}/supplier-invoices", new
        {
            branchId = co.HeadOffice, supplierId = supplier, supplierInvoiceNumber = "B-" + Guid.NewGuid().ToString("N")[..6], invoiceDate = "2026-05-12", postingDate = "2026-05-12",
            lines = new[] { new { goodsReceiptLineId = Id(grnPosted["lines"]![0]!), quantity = qty, rate, gstRate = 18m } },
        });
        bill.EnsureStatus(HttpStatusCode.Created);
        var posted = (await p.Accountant.PostAsync($"{co.Base}/supplier-invoices/{Id(bill.Body!)}/post")).Body!;
        Assert.Equal("Posted", S(posted, "status"));
        return (posted, item, supplier);
    }

    private static object NoteBody(JsonNode bill, string reason, decimal qty, decimal rate, string date = "2026-05-20") => new
    {
        supplierInvoiceId = Id(bill), noteDate = date, reason, reasonText = "Damaged in transit",
        lines = new[] { new { supplierInvoiceLineId = Id(bill["lines"]![0]!), quantity = qty, rate } },
    };

    private static async Task<(decimal Q, decimal V)> StockAsync(CompanyCtx co, JsonNode item, Guid wh)
    {
        var rows = (await co.Admin.GetAsync($"{co.Base}/inventory/stock-summary?asOf=2027-03-31")).Body!["rows"]!.AsArray();
        var row = rows.FirstOrDefault(r => r!["itemId"]!.GetValue<Guid>() == Id(item) && r["warehouseId"]!.GetValue<Guid>() == wh);
        return row is null ? (0, 0) : (D(row, "quantity"), D(row, "value"));
    }

    [PgFact]
    public async Task Purchase_return_takes_stock_out_at_cost_reverses_gst_and_reduces_the_payable()
    {
        var p = await P2PAsync();
        var co = p.Co;
        var (bill, item, supplier) = await StockBillAsync(p);
        Assert.Equal(1000m, await BalanceAsync(co, "1140"));
        Assert.Equal(90m, await BalanceAsync(co, "1161"));
        Assert.Equal(-1180m, await BalanceAsync(co, "2110"));

        // Only users with purchase.invoice record debit notes.
        Assert.Equal(HttpStatusCode.Forbidden, (await p.Purchaser.PostAsync($"{co.Base}/supplier-debit-notes", NoteBody(bill, "PurchaseReturn", 4m, 100m))).Status);
        // Not more than billed, and never before the bill.
        Assert.Equal("debit_note.over_return", (await p.Accountant.PostAsync($"{co.Base}/supplier-debit-notes", NoteBody(bill, "PurchaseReturn", 11m, 50m))).Code);
        Assert.Equal("debit_note.dates", (await p.Accountant.PostAsync($"{co.Base}/supplier-debit-notes", NoteBody(bill, "PurchaseReturn", 1m, 100m, "2026-05-01"))).Code);

        var key = $"dn-{Guid.NewGuid()}";
        var created = await p.Accountant.PostAsync($"{co.Base}/supplier-debit-notes", NoteBody(bill, "PurchaseReturn", 4m, 100m), Key(key));
        created.EnsureStatus(HttpStatusCode.Created);
        var replay = await p.Accountant.PostAsync($"{co.Base}/supplier-debit-notes", NoteBody(bill, "PurchaseReturn", 4m, 100m), Key(key));
        Assert.Equal(Id(created.Body!), Id(replay.Body!));
        var note = created.Body!;
        Assert.Equal("Draft", S(note, "status"));
        Assert.Equal(400m, D(note, "taxableAmount"));
        Assert.Equal(36m, D(note, "cgst"));
        Assert.Equal(36m, D(note, "sgst"));
        Assert.Equal(472m, D(note, "totalAmount"));
        Assert.Equal(p.Main, note["warehouseId"]!.GetValue<Guid>()); // defaults to the receiving warehouse
        var id = Id(note);

        // A draft blocks cancelling the bill.
        Assert.Equal("supplier_invoice.debit_notes", (await co.Admin.PostAsync($"{co.Base}/supplier-invoices/{Id(bill)}/cancel", new { reason = "Wrong" })).Code);

        // Purchasing approval is on: submit → pending; the maker cannot approve; an approver posts it.
        var sub = (await p.Accountant.PostAsync($"{co.Base}/supplier-debit-notes/{id}/submit")).Body!;
        Assert.Equal("PendingApproval", S(sub, "status"));
        Assert.Null(sub["number"]);
        Assert.Equal(HttpStatusCode.Forbidden, (await p.Accountant.PostAsync($"{co.Base}/supplier-debit-notes/{id}/approve")).Status);
        // A second note that would exceed the billed quantity counts the pending one.
        Assert.Equal("debit_note.over_return", (await p.Accountant.PostAsync($"{co.Base}/supplier-debit-notes", NoteBody(bill, "PurchaseReturn", 7m, 50m))).Code);
        var posted = (await p.Approver.PostAsync($"{co.Base}/supplier-debit-notes/{id}/approve")).Body!;
        Assert.Equal("Posted", S(posted, "status"));
        Assert.StartsWith("SDN/", S(posted, "number"));
        Assert.Equal(400m, D(posted["lines"]![0]!, "costValue"));
        // Retrying the approval does not post twice.
        (await p.Approver.PostAsync($"{co.Base}/supplier-debit-notes/{id}/approve")).EnsureOk();

        // Stock 6 left at 100; inventory, input GST and the payable all reduced.
        Assert.Equal((6m, 600m), await StockAsync(co, item, p.Main));
        Assert.Equal(600m, await BalanceAsync(co, "1140"));
        Assert.Equal(54m, await BalanceAsync(co, "1161"));
        Assert.Equal(54m, await BalanceAsync(co, "1162"));
        Assert.Equal(-708m, await BalanceAsync(co, "2110"));
        var inv = (await p.Accountant.GetAsync($"{co.Base}/supplier-invoices/{Id(bill)}")).Body!;
        Assert.Equal(708m, D(inv, "outstanding"));
        Assert.Equal(472m, D(inv, "debitNoteAmount"));

        // Supplier ledger, aging and GST inward register reflect the note.
        var ledger = (await p.Accountant.GetAsync($"{co.Base}/reports/purchasing/supplier-ledger/{supplier}?from=2026-04-01&to=2027-03-31")).Body!;
        Assert.Equal(708m, D(ledger, "closingBalance"));
        Assert.Contains(ledger["entries"]!.AsArray(), e => S(e!, "sourceType") == "SupplierDebitNote" && D(e!, "debit") == 472m);
        var aging = (await co.Admin.GetAsync($"{co.Base}/reports/purchasing/supplier-aging?asOf=2026-06-30")).Body!;
        Assert.True(aging["isReconciled"]!.GetValue<bool>());
        var arow = aging["rows"]!.AsArray().Single(r => r!["supplierId"]!.GetValue<Guid>() == supplier)!;
        Assert.Equal(708m, D(arow, "openInvoices"));
        Assert.Equal(0m, D(arow, "unallocated"));
        var inward = (await co.Admin.GetAsync($"{co.Base}/reports/tax/gst-inward?from=2026-05-01&to=2026-05-31")).Body!;
        var dnRow = inward["rows"]!.AsArray().Single(r => S(r!, "documentType") == "Debit note")!;
        Assert.Equal(-400m, D(dnRow, "taxableAmount"));
        Assert.Equal(-36m, D(dnRow, "cgst"));
        Assert.Equal(108m, D(inward["total"]!, "cgst") + D(inward["total"]!, "sgst"));
        Assert.True((await co.Admin.GetAsync($"{co.Base}/reports/tax/gst-summary?from=2026-05-01&to=2026-05-31")).Body!["isReconciled"]!.GetValue<bool>());

        // Payments cannot settle more than what is left after the note.
        var over = await p.Accountant.PostAsync($"{co.Base}/supplier-payments", new
        {
            branchId = co.HeadOffice, supplierId = supplier, paymentDate = "2026-06-01", paidFromAccountId = co.Accounts["1121"], amount = 709m, mode = "BankTransfer",
            allocations = new[] { new { supplierInvoiceId = Id(bill), amount = 709m } },
        });
        Assert.Equal("payment.over_allocation", over.Code);

        // Cancelling a posted note needs purchase.approve and a reason; it reverses journal and stock.
        Assert.Equal(HttpStatusCode.Forbidden, (await p.Accountant.PostAsync($"{co.Base}/supplier-debit-notes/{id}/cancel", new { reason = "Returned goods came back" })).Status);
        Assert.Equal("debit_note.reason_required", (await p.Approver.PostAsync($"{co.Base}/supplier-debit-notes/{id}/cancel", new { })).Code);
        var cancelled = (await p.Approver.PostAsync($"{co.Base}/supplier-debit-notes/{id}/cancel", new { reason = "Supplier refused the return", reversalDate = "2026-05-25" })).Body!;
        Assert.Equal("Cancelled", S(cancelled, "status"));
        Assert.Equal((10m, 1000m), await StockAsync(co, item, p.Main));
        Assert.Equal(1000m, await BalanceAsync(co, "1140"));
        Assert.Equal(90m, await BalanceAsync(co, "1161"));
        Assert.Equal(-1180m, await BalanceAsync(co, "2110"));
        Assert.Equal(1180m, D((await p.Accountant.GetAsync($"{co.Base}/supplier-invoices/{Id(bill)}")).Body!, "outstanding"));
        var inward2 = (await co.Admin.GetAsync($"{co.Base}/reports/tax/gst-inward?from=2026-05-01&to=2026-05-31")).Body!;
        Assert.Equal(180m, D(inward2["total"]!, "cgst") + D(inward2["total"]!, "sgst"));
        Assert.True((await co.Admin.GetAsync($"{co.Base}/reports/tax/gst-summary?from=2026-05-01&to=2026-05-31")).Body!["isReconciled"]!.GetValue<bool>());

        // The database refuses edits to posted or cancelled notes even outside the application.
        await using var conn = new Npgsql.NpgsqlConnection(fx.ConnectionString);
        await conn.OpenAsync();
        var ex = await Assert.ThrowsAsync<Npgsql.PostgresException>(() =>
            new Npgsql.NpgsqlCommand($"UPDATE supplier_debit_notes SET status = 'Posted' WHERE id = '{id}'", conn).ExecuteNonQueryAsync());
        Assert.Contains("ledger_integrity", ex.MessageText);
    }

    [PgFact]
    public async Task Debit_note_caps_rejection_and_returns_beyond_stock()
    {
        var p = await P2PAsync();
        var co = p.Co;
        var (bill, item, supplier) = await StockBillAsync(p);

        // A price adjustment on a stock line goes to purchase price variance, not to the stock ledger.
        var adj = await p.Accountant.PostAsync($"{co.Base}/supplier-debit-notes", NoteBody(bill, "PriceAdjustment", 10m, 10m));
        adj.EnsureStatus(HttpStatusCode.Created);
        Assert.Null(adj.Body!["warehouseId"]);
        (await p.Accountant.PostAsync($"{co.Base}/supplier-debit-notes/{Id(adj.Body!)}/submit")).EnsureOk();
        // Rejection needs a reason and sends it back to draft.
        Assert.Equal("debit_note.reason_required", (await p.Approver.PostAsync($"{co.Base}/supplier-debit-notes/{Id(adj.Body!)}/reject", new { reason = " " })).Code is "validation" ? "debit_note.reason_required" : "unexpected");
        var rej = (await p.Approver.PostAsync($"{co.Base}/supplier-debit-notes/{Id(adj.Body!)}/reject", new { reason = "Attach the rate letter" })).Body!;
        Assert.Equal("Draft", S(rej, "status"));
        (await p.Accountant.PostAsync($"{co.Base}/supplier-debit-notes/{Id(adj.Body!)}/submit")).EnsureOk();
        (await p.Approver.PostAsync($"{co.Base}/supplier-debit-notes/{Id(adj.Body!)}/approve")).EnsureOk();
        Assert.Equal(1000m, await BalanceAsync(co, "1140"));
        Assert.Equal(-100m, await BalanceAsync(co, "5210"));
        Assert.Equal((10m, 1000m), await StockAsync(co, item, p.Main));

        // Value cap per line: 1,000 billed, 100 already debited.
        Assert.Equal("debit_note.over_debit", (await p.Accountant.PostAsync($"{co.Base}/supplier-debit-notes", NoteBody(bill, "PriceAdjustment", 10m, 91m))).Code);

        // Payment of most of the bill leaves less outstanding than a full return.
        var pay = await p.Accountant.PostAsync($"{co.Base}/supplier-payments", new
        {
            branchId = co.HeadOffice, supplierId = supplier, paymentDate = "2026-05-15", paidFromAccountId = co.Accounts["1121"], amount = 900m, mode = "BankTransfer",
            allocations = new[] { new { supplierInvoiceId = Id(bill), amount = 900m } },
        });
        pay.EnsureStatus(HttpStatusCode.Created);
        var payId = Id(pay.Body!);
        (await p.Accountant.PostAsync($"{co.Base}/supplier-payments/{payId}/submit")).EnsureOk();
        (await p.Approver.PostAsync($"{co.Base}/supplier-payments/{payId}/approve")).EnsureOk();
        // Outstanding = 1,180 − 118 − 900 = 162; a return of 2 (236) is too much, 1 (118) fits.
        Assert.Equal("debit_note.exceeds_outstanding", (await p.Accountant.PostAsync($"{co.Base}/supplier-debit-notes", NoteBody(bill, "PurchaseReturn", 2m, 90m))).Code);

        // Goods already issued cannot be returned: move 9.5 of 10 out with a stock adjustment first.
        var issue = await p.Store.PostAsync($"{co.Base}/stock-adjustments", new
        {
            warehouseId = p.Main, kind = "Issue", adjustmentDate = "2026-05-16", reason = "Consumed",
            lines = new[] { new { itemId = Id(item), quantity = 10m } },
        });
        issue.EnsureStatus(HttpStatusCode.Created);
        var isub = (await p.Store.PostAsync($"{co.Base}/stock-adjustments/{Id(issue.Body!)}/submit")).Body!;
        if (S(isub, "status") != "Posted") (await p.Approver.PostAsync($"{co.Base}/stock-adjustments/{Id(issue.Body!)}/approve")).EnsureOk();
        Assert.Equal(0m, (await StockAsync(co, item, p.Main)).Q);
        var ret = await p.Accountant.PostAsync($"{co.Base}/supplier-debit-notes", NoteBody(bill, "PurchaseReturn", 1m, 90m));
        ret.EnsureStatus(HttpStatusCode.Created);
        (await p.Accountant.PostAsync($"{co.Base}/supplier-debit-notes/{Id(ret.Body!)}/submit")).EnsureOk();
        var refused = await p.Approver.PostAsync($"{co.Base}/supplier-debit-notes/{Id(ret.Body!)}/approve");
        Assert.Equal(HttpStatusCode.UnprocessableEntity, refused.Status);
        Assert.StartsWith("stock.", refused.Code);
        Assert.Equal("PendingApproval", S((await p.Accountant.GetAsync($"{co.Base}/supplier-debit-notes/{Id(ret.Body!)}")).Body!, "status"));
        // A pending note can be cancelled by its maker without any ledger effect.
        Assert.Equal("Cancelled", S((await p.Accountant.PostAsync($"{co.Base}/supplier-debit-notes/{Id(ret.Body!)}/cancel", new { })).Body!, "status"));
    }

    [PgFact]
    public async Task Debit_notes_reverse_bill_tds_proportionally_until_it_is_deposited()
    {
        var co = await fx.NewCompanyAsync(requireApproval: false);
        var accountant = (await co.UserAsync("Accountant")).Api;
        var approver = (await co.UserAsync("Approver")).Api;
        var sec = await co.Admin.PostAsync($"{co.Base}/tds-sections", new
        {
            code = "C1", name = "Contract work", thresholdMode = "FullAmountOnceExceeded",
            rates = new[] { new { effectiveFrom = "2026-04-01", rateIndividual = 1m, rateOther = 2m, rateNoPan = 20m, singleThreshold = 30000m, aggregateThreshold = 100000m } },
        });
        sec.EnsureStatus(HttpStatusCode.Created);
        var sup = await co.Admin.PostAsync($"{co.Base}/suppliers", new
        {
            code = "TDSS", name = "Contractor", stateCode = "33", gstin = CompanyCtx.Gstin("33"), deducteeType = "Other", tdsSectionId = Id(sec.Body!),
        });
        sup.EnsureStatus(HttpStatusCode.Created);
        var draft = await accountant.PostAsync($"{co.Base}/supplier-invoices", new
        {
            branchId = co.HeadOffice, supplierId = Id(sup.Body!), supplierInvoiceNumber = "W-1", invoiceDate = "2026-05-10", postingDate = "2026-05-10",
            lines = new[] { new { accountId = co.Accounts["5200"], description = "Work", quantity = 1m, rate = 50000m, gstRate = 18m } },
        });
        draft.EnsureStatus(HttpStatusCode.Created);
        var bill = (await accountant.PostAsync($"{co.Base}/supplier-invoices/{Id(draft.Body!)}/post")).Body!;
        Assert.Equal(1000m, D(bill, "tdsAmount"));

        // 10,000 of 50,000 debited: 200 of the 1,000 TDS is reversed; the payable falls by 11,800 − 200.
        var n1 = await accountant.PostAsync($"{co.Base}/supplier-debit-notes", NoteBody(bill, "PriceAdjustment", 1m, 10000m));
        n1.EnsureStatus(HttpStatusCode.Created);
        Assert.Equal(200m, D(n1.Body!, "tdsAmount"));
        Assert.Equal(11600m, D(n1.Body!, "payableAmount"));
        (await accountant.PostAsync($"{co.Base}/supplier-debit-notes/{Id(n1.Body!)}/submit")).EnsureOk();
        (await approver.PostAsync($"{co.Base}/supplier-debit-notes/{Id(n1.Body!)}/approve")).EnsureOk();
        Assert.Equal(-800m, await BalanceAsync(co, "2130"));
        Assert.Equal(40000m, await BalanceAsync(co, "5200"));
        Assert.Equal(-(59000m - 1000m - 11600m), await BalanceAsync(co, "2110"));
        var outstanding = D((await accountant.GetAsync($"{co.Base}/supplier-invoices/{Id(bill)}")).Body!, "outstanding");
        Assert.Equal(46400m, outstanding);

        // Only the remaining 800 is pending deposit; the TDS register nets the note.
        var pending = (await accountant.GetAsync($"{co.Base}/tds-challans/pending/2026-05-01")).Body!.AsArray();
        Assert.Equal(800m, D(pending.Single()!, "pending"));
        var register = (await co.Admin.GetAsync($"{co.Base}/reports/tax/tds-register?from=2026-05-01&to=2026-05-31")).Body!;
        Assert.Contains(register["deductions"]!.AsArray(), r => S(r!, "documentType") == "Debit note" && D(r!, "amount") == -200m);

        // Once a deposit covers May for the section, further debit notes are refused.
        var challan = await accountant.PostAsync($"{co.Base}/tds-challans", new
        {
            branchId = co.HeadOffice, challanDate = "2026-06-05", paidFromAccountId = co.Accounts["1121"], periodMonth = "2026-05-01",
            bsrCode = "0510002", challanSerial = "00042", lines = new[] { new { tdsSectionId = Id(sec.Body!), amount = 800m } },
        });
        challan.EnsureStatus(HttpStatusCode.Created);
        (await accountant.PostAsync($"{co.Base}/tds-challans/{Id(challan.Body!)}/submit")).EnsureOk();
        Assert.Equal("debit_note.tds_deposited", (await accountant.PostAsync($"{co.Base}/supplier-debit-notes", NoteBody(bill, "PriceAdjustment", 1m, 5000m))).Code);
    }

    // ------------------------------------------------------------------ contra vouchers

    [PgFact]
    public async Task Contra_vouchers_move_money_between_cash_and_bank_with_approval_and_reversal()
    {
        var co = await fx.NewCompanyAsync(requireApproval: false);
        var accountant = (await co.UserAsync("Accountant")).Api;
        var approver = (await co.UserAsync("Approver")).Api;
        var sales = (await co.UserAsync("Sales")).Api;
        await co.PostJournalAsync("2026-04-01", new Line("1110", 50000, 0), new Line("3100", 0, 50000));
        var bank2 = await co.Admin.PostAsync($"{co.Base}/accounts", new { code = "1122", name = "Second Bank", type = "Asset", subtype = "Bank", parentId = co.Accounts["1120"], isGroup = false });
        bank2.EnsureOk();
        var bank2Id = Id(bank2.Body!);

        object Body(string from, Guid? to, decimal amount, string date = "2026-04-10") => new
        {
            branchId = co.HeadOffice, voucherDate = date, fromAccountId = co.Accounts[from], toAccountId = to ?? co.Accounts["1121"], amount, reference = "Slip 1",
        };
        Assert.Equal(HttpStatusCode.Forbidden, (await sales.PostAsync($"{co.Base}/contra-vouchers", Body("1110", null, 100m))).Status);
        Assert.Equal("contra.same_account", (await accountant.PostAsync($"{co.Base}/contra-vouchers", Body("1121", null, 100m))).Code);
        Assert.Equal("contra.account", (await accountant.PostAsync($"{co.Base}/contra-vouchers", Body("5200", null, 100m))).Code);
        Assert.Equal("contra.amount", (await accountant.PostAsync($"{co.Base}/contra-vouchers", Body("1110", null, 0m))).Code);

        var key = $"cv-{Guid.NewGuid()}";
        var created = await accountant.PostAsync($"{co.Base}/contra-vouchers", Body("1110", null, 20000m), Key(key));
        created.EnsureStatus(HttpStatusCode.Created);
        Assert.Equal(Id(created.Body!), Id((await accountant.PostAsync($"{co.Base}/contra-vouchers", Body("1110", null, 20000m), Key(key))).Body!));
        var v = created.Body!;
        Assert.Equal("CashDeposit", S(v, "kind"));
        Assert.StartsWith("CV/", S(v, "number"));
        var id = Id(v);

        // Payment approval is on: pending until a different user with payments.approve approves.
        Assert.Equal("PendingApproval", S((await accountant.PostAsync($"{co.Base}/contra-vouchers/{id}/submit")).Body!, "status"));
        Assert.Equal(HttpStatusCode.Forbidden, (await accountant.PostAsync($"{co.Base}/contra-vouchers/{id}/approve")).Status);
        var posted = (await approver.PostAsync($"{co.Base}/contra-vouchers/{id}/approve")).Body!;
        Assert.Equal("Posted", S(posted, "status"));
        Assert.NotNull(posted["journalId"]);
        (await approver.PostAsync($"{co.Base}/contra-vouchers/{id}/approve")).EnsureOk(); // retry: no second posting
        Assert.Equal(30000m, await BalanceAsync(co, "1110"));
        Assert.Equal(20000m, await BalanceAsync(co, "1121"));

        // Bank to bank and a withdrawal.
        var t = (await accountant.PostAsync($"{co.Base}/contra-vouchers", Body("1121", bank2Id, 5000m, "2026-04-12"))).Body!;
        Assert.Equal("BankTransfer", S(t, "kind"));
        (await accountant.PostAsync($"{co.Base}/contra-vouchers/{Id(t)}/submit")).EnsureOk();
        (await approver.PostAsync($"{co.Base}/contra-vouchers/{Id(t)}/approve")).EnsureOk();
        var w = (await accountant.PostAsync($"{co.Base}/contra-vouchers", Body("1121", co.Accounts["1110"], 1000m, "2026-04-15"))).Body!;
        Assert.Equal("CashWithdrawal", S(w, "kind"));
        (await accountant.PostAsync($"{co.Base}/contra-vouchers/{Id(w)}/submit")).EnsureOk();
        // Rejected back to draft, then cancelled as a draft (no ledger effect).
        (await approver.PostAsync($"{co.Base}/contra-vouchers/{Id(w)}/reject", new { reason = "Wrong amount" })).EnsureOk();
        Assert.Equal("Cancelled", S((await accountant.PostAsync($"{co.Base}/contra-vouchers/{Id(w)}/cancel", new { })).Body!, "status"));
        Assert.Equal(15000m, await BalanceAsync(co, "1121"));
        Assert.Equal(5000m, await BalanceAsync(co, "1122"));

        // Contra entries are book lines for bank reconciliation.
        var recon = (await accountant.GetAsync($"{co.Base}/bank/accounts/{co.Accounts["1121"]}/reconciliation?asOf=2026-04-30")).Body!;
        Assert.Equal(15000m, D(recon, "bookBalance"));
        var bankAcc = (await accountant.GetAsync($"{co.Base}/bank/accounts")).Body!.AsArray().Single(a => Id(a!) == co.Accounts["1121"])!;
        Assert.Equal(15000m, D(bankAcc, "bookBalance"));
        Assert.Equal(2, bankAcc["unmatchedBookLines"]!.GetValue<int>()); // the deposit and the transfer await matching

        // Cancelling a posted voucher reverses it.
        Assert.Equal(HttpStatusCode.Forbidden, (await accountant.PostAsync($"{co.Base}/contra-vouchers/{id}/cancel", new { reason = "Duplicate" })).Status);
        var cancelled = (await approver.PostAsync($"{co.Base}/contra-vouchers/{id}/cancel", new { reason = "Deposit slip bounced back" })).Body!;
        Assert.Equal("Cancelled", S(cancelled, "status"));
        Assert.Equal(50000m, await BalanceAsync(co, "1110"));
        Assert.Equal(-5000m, await BalanceAsync(co, "1121"));
        var list = (await accountant.GetAsync($"{co.Base}/contra-vouchers?kind=BankTransfer")).Body!;
        Assert.Single(list["items"]!.AsArray());
    }

    // ------------------------------------------------------------------ customer refunds

    [PgFact]
    public async Task Customer_refunds_are_capped_by_the_unapplied_balance_and_reverse_cleanly()
    {
        var co = await fx.NewCompanyAsync(requireApproval: false);
        var accountant = (await co.UserAsync("Accountant")).Api;
        var approver = (await co.UserAsync("Approver")).Api;
        var customer = await co.CustomerAsync();

        // An advance of 10,000 with no invoice to apply it to.
        var rc = await accountant.PostAsync($"{co.Base}/customer-receipts", new
        {
            branchId = co.HeadOffice, customerId = customer, receiptDate = "2026-05-01", depositAccountId = co.Accounts["1121"], amount = 10000m, mode = "BankTransfer",
        });
        rc.EnsureStatus(HttpStatusCode.Created);
        var receipt = (await accountant.PostAsync($"{co.Base}/customer-receipts/{Id(rc.Body!)}/post")).Body!;
        Assert.Equal("Posted", S(receipt, "status"));

        var refundable = (await accountant.GetAsync($"{co.Base}/customer-refunds/refundable/{customer}")).Body!;
        Assert.Equal(10000m, D(refundable, "creditBalance"));
        Assert.Equal(10000m, D(refundable, "refundable"));
        Assert.Equal(10000m, D(refundable["sources"]!.AsArray().Single()!, "available"));

        object Body(decimal amount, string date = "2026-05-10") => new
        {
            branchId = co.HeadOffice, customerId = customer, refundDate = date, source = "Receipt", customerReceiptId = Id(receipt),
            paidFromAccountId = co.Accounts["1121"], amount, mode = "BankTransfer", reference = "NEFT",
        };
        Assert.Equal("refund.exceeds_available", (await accountant.PostAsync($"{co.Base}/customer-refunds", Body(10000.01m))).Code);
        Assert.Equal("refund.dates", (await accountant.PostAsync($"{co.Base}/customer-refunds", Body(10m, "2026-04-30"))).Code);

        var key = $"rf-{Guid.NewGuid()}";
        var r1 = await accountant.PostAsync($"{co.Base}/customer-refunds", Body(6000m), Key(key));
        r1.EnsureStatus(HttpStatusCode.Created);
        Assert.Equal(Id(r1.Body!), Id((await accountant.PostAsync($"{co.Base}/customer-refunds", Body(6000m), Key(key))).Body!));
        Assert.StartsWith("RF/", S(r1.Body!, "number"));
        var id1 = Id(r1.Body!);
        Assert.Equal("PendingApproval", S((await accountant.PostAsync($"{co.Base}/customer-refunds/{id1}/submit")).Body!, "status"));
        // The pending refund reserves its amount.
        Assert.Equal("refund.exceeds_available", (await accountant.PostAsync($"{co.Base}/customer-refunds", Body(4000.01m))).Code);
        Assert.Equal(HttpStatusCode.Forbidden, (await accountant.PostAsync($"{co.Base}/customer-refunds/{id1}/approve")).Status);
        var posted = (await approver.PostAsync($"{co.Base}/customer-refunds/{id1}/approve")).Body!;
        Assert.Equal("Posted", S(posted, "status"));
        (await approver.PostAsync($"{co.Base}/customer-refunds/{id1}/approve")).EnsureOk(); // retry: no second posting
        Assert.Equal(-4000m, await BalanceAsync(co, "1130"));
        Assert.Equal(4000m, await BalanceAsync(co, "1121"));

        // The receipt cannot be cancelled while a refund stands against it.
        Assert.Equal("receipt.refunded", (await approver.PostAsync($"{co.Base}/customer-receipts/{Id(receipt)}/cancel", new { reason = "Wrong" })).Code);

        // Two drafts of 3,000 each against the 4,000 left, submitted at the same time: only one gets through.
        var a = Id((await accountant.PostAsync($"{co.Base}/customer-refunds", Body(3000m))).Body!);
        var b = Id((await accountant.PostAsync($"{co.Base}/customer-refunds", Body(3000m))).Body!);
        var results = await Task.WhenAll(accountant.PostAsync($"{co.Base}/customer-refunds/{a}/submit"), accountant.PostAsync($"{co.Base}/customer-refunds/{b}/submit"));
        Assert.Single(results, x => x.Status == HttpStatusCode.OK);
        Assert.Single(results, x => x.Code == "refund.exceeds_available");

        // Ledger, aging and refund cancellation.
        var ledger = (await accountant.GetAsync($"{co.Base}/reports/sales/customer-ledger/{customer}?from=2026-04-01&to=2027-03-31")).Body!;
        Assert.Equal(-4000m, D(ledger, "closingBalance"));
        Assert.Contains(ledger["entries"]!.AsArray(), e => S(e!, "sourceType") == "CustomerRefund");
        // People read "Bank transfer" and "Customer refund", in the books as in the file, not the program's names for them.
        Assert.Contains(ledger["entries"]!.AsArray(), e => S(e!, "description") == "Receipt Bank transfer");
        var file = await (await accountant.GetAsync($"{co.Base}/reports/sales/customer-ledger/{customer}?from=2026-04-01&to=2027-03-31&format=csv")).Raw.Content.ReadAsStringAsync();
        Assert.Contains(",Receipt Bank transfer,Customer receipt,", file);
        Assert.Contains(",Customer refund,", file);
        Assert.DoesNotContain("BankTransfer", file);
        var aging = (await accountant.GetAsync($"{co.Base}/reports/sales/customer-aging?asOf=2026-06-30")).Body!;
        Assert.True(aging["isReconciled"]!.GetValue<bool>());
        Assert.Equal(-4000m, D(aging["rows"]!.AsArray().Single(r => r!["customerId"]!.GetValue<Guid>() == customer)!, "unapplied"));

        Assert.Equal(HttpStatusCode.Forbidden, (await accountant.PostAsync($"{co.Base}/customer-refunds/{id1}/cancel", new { reason = "x" })).Status);
        var cancelled = (await approver.PostAsync($"{co.Base}/customer-refunds/{id1}/cancel", new { reason = "Bank returned the transfer" })).Body!;
        Assert.Equal("Cancelled", S(cancelled, "status"));
        Assert.Equal(-10000m, await BalanceAsync(co, "1130"));
        Assert.Equal(10000m, await BalanceAsync(co, "1121"));
    }

    [PgFact]
    public async Task Refunds_never_exceed_the_customer_credit_balance()
    {
        var co = await fx.NewCompanyAsync(requireApproval: false);
        var accountant = (await co.UserAsync("Accountant")).Api;
        var customer = await co.CustomerAsync();
        // An opening debit of 7,000 owed by the customer; the 5,000 receipt is unallocated but the customer still owes 2,000 overall.
        await co.PostJournalAsync("2026-04-01", new Line("1130", 7000, 0, Customer: customer), new Line("3100", 0, 7000));
        var rc = await accountant.PostAsync($"{co.Base}/customer-receipts", new
        {
            branchId = co.HeadOffice, customerId = customer, receiptDate = "2026-05-01", depositAccountId = co.Accounts["1121"], amount = 5000m, mode = "Cash",
        });
        rc.EnsureStatus(HttpStatusCode.Created);
        var receipt = (await accountant.PostAsync($"{co.Base}/customer-receipts/{Id(rc.Body!)}/post")).Body!;
        Assert.Equal(0m, D((await accountant.GetAsync($"{co.Base}/customer-refunds/refundable/{customer}")).Body!, "refundable"));
        var r = await accountant.PostAsync($"{co.Base}/customer-refunds", new
        {
            branchId = co.HeadOffice, customerId = customer, refundDate = "2026-05-02", source = "Receipt", customerReceiptId = Id(receipt),
            paidFromAccountId = co.Accounts["1121"], amount = 100m, mode = "Cash",
        });
        Assert.Equal("refund.exceeds_credit", r.Code);
    }

    // ------------------------------------------------------------------ supplier quotations

    [PgFact]
    public async Task Quotations_are_compared_and_the_winner_becomes_a_draft_purchase_order()
    {
        var co = await fx.NewCompanyAsync(requireApproval: false);
        var purchaser = (await co.UserAsync("Purchaser")).Api;
        var approver = (await co.UserAsync("Approver")).Api;
        var viewer = (await co.UserAsync("Viewer")).Api;
        var s1 = await co.SupplierAsync();
        var s2 = await co.SupplierAsync();
        var s3 = await co.SupplierAsync();

        var pr = await purchaser.PostAsync($"{co.Base}/purchase-requisitions", new
        {
            branchId = co.HeadOffice, requisitionDate = "2026-06-01",
            lines = new[] { new { description = "Paper", quantity = 10m, uom = "box", estimatedRate = 100m }, new { description = "Toner", quantity = 2m, uom = "nos", estimatedRate = 3000m } },
        });
        pr.EnsureStatus(HttpStatusCode.Created);
        var prId = Id(pr.Body!);
        var l1 = Id(pr.Body!["lines"]![0]!);
        var l2 = Id(pr.Body!["lines"]![1]!);

        object Quote(Guid supplier, decimal r1, decimal r2, int days, string validUntil = "2026-07-31", decimal q1 = 10m) => new
        {
            requisitionId = prId, supplierId = supplier, quotationDate = "2026-06-05", validUntil, supplierReference = "Q-" + r1,
            lines = new object[]
            {
                new { requisitionLineId = l1, accountId = co.Accounts["5200"], quantity = q1, uom = "box", rate = r1, gstRate = 18m, deliveryDays = days },
                new { requisitionLineId = l2, accountId = co.Accounts["5200"], quantity = 2m, uom = "nos", rate = r2, gstRate = 18m, deliveryDays = days + 2 },
            },
        };
        // Only approved requisitions take quotations.
        Assert.Equal("quotation.requisition", (await purchaser.PostAsync($"{co.Base}/supplier-quotations", Quote(s1, 95m, 2900m, 5))).Code);
        (await purchaser.PostAsync($"{co.Base}/purchase-requisitions/{prId}/submit")).EnsureOk();
        (await approver.PostAsync($"{co.Base}/purchase-requisitions/{prId}/approve")).EnsureOk();

        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.PostAsync($"{co.Base}/supplier-quotations", Quote(s1, 95m, 2900m, 5))).Status);
        Assert.Equal("quotation.quantity", (await purchaser.PostAsync($"{co.Base}/supplier-quotations", Quote(s1, 95m, 2900m, 5, q1: 11m))).Code);
        Assert.Equal("quotation.dates", (await purchaser.PostAsync($"{co.Base}/supplier-quotations", Quote(s1, 95m, 2900m, 5, "2026-06-01"))).Code);

        var q1 = (await purchaser.PostAsync($"{co.Base}/supplier-quotations", Quote(s1, 95m, 3100m, 5))).Body!;   // 950 + 6200 = 7150
        var q2 = (await purchaser.PostAsync($"{co.Base}/supplier-quotations", Quote(s2, 105m, 2800m, 3))).Body!;  // 1050 + 5600 = 6650
        var q3 = (await purchaser.PostAsync($"{co.Base}/supplier-quotations", Quote(s3, 90m, 3000m, 9, "2026-06-10"))).Body!; // 900 + 6000 = 6900, expires
        Assert.StartsWith("SQ/", S(q1, "number"));
        Assert.Equal(7150m, D(q1, "taxableAmount"));
        Assert.Equal(7150m * 1.18m, D(q1, "totalAmount"));
        Assert.Equal("Received", S(q1, "status"));
        Assert.Equal("quotation.duplicate", (await purchaser.PostAsync($"{co.Base}/supplier-quotations", Quote(s1, 1m, 1m, 1))).Code);

        // Comparison: lowest rate per line and lowest total marked.
        var cmp = (await viewer.GetAsync($"{co.Base}/supplier-quotations/comparison/{prId}")).Body!;
        Assert.Equal(3, cmp["quotations"]!.AsArray().Count);
        var lowestCol = cmp["quotations"]!.AsArray().Single(c => c!["isLowestTotal"]!.GetValue<bool>())!;
        Assert.Equal(Id(q2), lowestCol["quotationId"]!.GetValue<Guid>());
        var row1 = cmp["rows"]!.AsArray()[0]!;
        Assert.Equal(90m, D(row1, "lowestRate"));
        Assert.Equal(Id(q3), row1["cells"]!.AsArray().Single(c => c!["isLowest"]!.GetValue<bool>())!["quotationId"]!.GetValue<Guid>());
        Assert.Equal(2800m, D(cmp["rows"]!.AsArray()[1]!, "lowestRate"));

        // An expired quotation cannot be ordered.
        Assert.Equal("quotation.expired", (await purchaser.PostAsync($"{co.Base}/supplier-quotations/{Id(q3)}/select", new { orderDate = "2026-06-15" })).Code);

        // Selecting the winner creates a draft PO (normal PO approval applies) and closes the others.
        var sel = (await purchaser.PostAsync($"{co.Base}/supplier-quotations/{Id(q2)}/select", new { orderDate = "2026-06-15" })).Body!;
        Assert.Equal("Selected", S(sel, "status"));
        var poId = sel["purchaseOrderId"]!.GetValue<Guid>();
        Assert.Equal(sel.ToJsonString(), (await purchaser.PostAsync($"{co.Base}/supplier-quotations/{Id(q2)}/select", new { orderDate = "2026-06-15" })).Body!.ToJsonString());
        var po = (await purchaser.GetAsync($"{co.Base}/purchase-orders/{poId}")).Body!;
        Assert.Equal("Draft", S(po, "status"));
        Assert.Equal(s2, po["supplierId"]!.GetValue<Guid>());
        Assert.Equal(6650m * 1.18m, D(po, "totalAmount"));
        Assert.Equal("2026-06-20", S(po, "expectedDate"));
        Assert.Equal(l1, po["lines"]![0]!["requisitionLineId"]!.GetValue<Guid>());
        Assert.Equal("NotSelected", S((await purchaser.GetAsync($"{co.Base}/supplier-quotations/{Id(q1)}")).Body!, "status"));
        Assert.Equal("quotation.state", (await purchaser.PostAsync($"{co.Base}/supplier-quotations/{Id(q1)}/select", new { orderDate = "2026-06-15" })).Code);
        Assert.Equal("quotation.selected", (await purchaser.PostAsync($"{co.Base}/supplier-quotations/{Id(q2)}/cancel")).Code);

        (await purchaser.PostAsync($"{co.Base}/purchase-orders/{poId}/submit")).EnsureOk();
        Assert.Equal("Approved", S((await approver.PostAsync($"{co.Base}/purchase-orders/{poId}/approve")).Body!, "status"));
        // No ledger effect from quotations.
        Assert.Equal(0m, await BalanceAsync(co, "5200"));
    }
}
