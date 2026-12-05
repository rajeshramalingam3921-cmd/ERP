using System.Net;
using System.Text.Json.Nodes;
using Npgsql;

namespace Rajex.Tests.Integration;

[Collection("api")]
public class SalesTests(ApiFixture fx)
{
    private static Guid Id(JsonNode n) => n["id"]!.GetValue<Guid>();
    private static decimal D(JsonNode n, string p) => n[p]!.GetValue<decimal>();
    private static string S(JsonNode n, string p) => n[p]!.GetValue<string>();

    private sealed record O2C(CompanyCtx Co, Api Sales, Api Approver, Api Dispatcher, Api Accountant);

    private async Task<O2C> SetupAsync()
    {
        var co = await fx.NewCompanyAsync(requireApproval: false);
        return new O2C(co, (await co.UserAsync("Sales")).Api, (await co.UserAsync("Approver")).Api,
            (await co.UserAsync("Dispatcher")).Api, (await co.UserAsync("Accountant")).Api);
    }

    private static object Line(CompanyCtx co, decimal qty, decimal rate, decimal disc = 0, decimal gst = 18, string account = "4100", Guid? source = null) =>
        new { sourceLineId = source, accountId = co.Accounts[account], description = "Widget", hsnCode = "8471", quantity = qty, uom = "nos", rate, discountPercent = disc, gstRate = gst };

    /// <summary>Creates and submits an order; approves it when it waits for approval.</summary>
    private static Task<JsonNode> ApprovedOrderAsync(O2C p, Guid customer, params object[] lines) => ApprovedOrderAsync(p, customer, null, lines);

    private static async Task<JsonNode> ApprovedOrderAsync(O2C p, Guid customer, Guid? quotationId, params object[] lines)
    {
        var co = p.Co;
        var r = await p.Sales.PostAsync($"{co.Base}/sales-orders", new { branchId = co.HeadOffice, customerId = customer, quotationId, orderDate = "2026-05-01", lines });
        r.EnsureStatus(HttpStatusCode.Created);
        var sub = await p.Sales.PostAsync($"{co.Base}/sales-orders/{Id(r.Body!)}/submit");
        sub.EnsureOk();
        if (S(sub.Body!, "status") == "PendingApproval")
        {
            var a = await p.Approver.PostAsync($"{co.Base}/sales-orders/{Id(r.Body!)}/approve");
            a.EnsureOk();
            return a.Body!;
        }
        Assert.Equal("Approved", S(sub.Body!, "status"));
        return sub.Body!;
    }

    private static async Task<JsonNode> DispatchedAsync(O2C p, JsonNode order, string date, params (int Line, decimal Qty)[] lines)
    {
        var co = p.Co;
        var r = await p.Dispatcher.PostAsync($"{co.Base}/deliveries", new
        {
            salesOrderId = Id(order), deliveryDate = date, transporter = "Fast Freight", vehicleNumber = "tn01ab1234",
            lines = lines.Select(l => new { salesOrderLineId = Id(order["lines"]![l.Line]!), quantity = l.Qty }),
        });
        r.EnsureStatus(HttpStatusCode.Created);
        var d = await p.Dispatcher.PostAsync($"{co.Base}/deliveries/{Id(r.Body!)}/dispatch");
        d.EnsureOk();
        Assert.Equal("Dispatched", S(d.Body!, "status"));
        return d.Body!;
    }

    private static Task<ApiResult> InvoiceAsync(O2C p, Guid customer, string date, params object[] lines) =>
        p.Accountant.PostAsync($"{p.Co.Base}/sales-invoices", new { branchId = p.Co.HeadOffice, customerId = customer, invoiceDate = date, lines });

    private static object FromDelivery(JsonNode delivery, int line, decimal qty) => new { deliveryLineId = Id(delivery["lines"]![line]!), quantity = qty };

    private static object Direct(CompanyCtx co, decimal qty, decimal rate, decimal gst = 18, string account = "4200") =>
        new { accountId = co.Accounts[account], description = "Consulting", hsnCode = "998311", quantity = qty, rate, discountPercent = 0m, gstRate = gst };

    private static async Task<JsonNode> PostedInvoiceAsync(O2C p, Guid customer, string date, params object[] lines)
    {
        var r = await InvoiceAsync(p, customer, date, lines);
        r.EnsureStatus(HttpStatusCode.Created);
        var posted = await p.Accountant.PostAsync($"{p.Co.Base}/sales-invoices/{Id(r.Body!)}/post");
        posted.EnsureOk();
        return posted.Body!;
    }

    private static Task<ApiResult> ReceiptAsync(O2C p, Guid customer, decimal amount, params (Guid Invoice, decimal Amount)[] allocations) =>
        p.Accountant.PostAsync($"{p.Co.Base}/customer-receipts", new
        {
            branchId = p.Co.HeadOffice, customerId = customer, receiptDate = "2026-06-10", depositAccountId = p.Co.Accounts["1121"], amount, mode = "BankTransfer",
            reference = "UTR123", allocations = allocations.Select(a => new { salesInvoiceId = a.Invoice, amount = a.Amount }),
        });

    private static async Task<decimal> BalanceAsync(CompanyCtx co, string account)
    {
        var tb = (await co.Admin.GetAsync($"{co.Base}/reports/trial-balance?from=2026-04-01&to=2027-03-31")).Body!;
        Assert.True(tb["isBalanced"]!.GetValue<bool>());
        var row = tb["rows"]!.AsArray().FirstOrDefault(r => S(r!, "code") == account);
        return row is null ? 0 : D(row, "closingDebit") - D(row, "closingCredit");
    }

    [PgFact]
    public async Task Order_to_cash_posts_the_right_entries_and_reconciles()
    {
        var p = await SetupAsync();
        var co = p.Co;
        var sp = await co.Admin.PostAsync($"{co.Base}/salespersons", new { code = "RK", name = "Ravi Kumar" });
        sp.EnsureStatus(HttpStatusCode.Created);
        var customerRes = await co.Admin.PostAsync($"{co.Base}/customers", new { code = "ACME", name = "Acme Traders", stateCode = "33", paymentTermsDays = 30, salespersonId = Id(sp.Body!) });
        customerRes.EnsureStatus(HttpStatusCode.Created);
        var customer = Id(customerRes.Body!);

        // Quotation: 10 × 1000 less 10% = 9000 taxable, intra-state 18% → CGST 810 + SGST 810.
        var qt = await p.Sales.PostAsync($"{co.Base}/quotations", new { branchId = co.HeadOffice, customerId = customer, quoteDate = "2026-04-20", validUntil = "2026-05-31",
            lines = new[] { Line(co, 10, 1000, 10) } });
        qt.EnsureStatus(HttpStatusCode.Created);
        Assert.Equal(10620m, D(qt.Body!, "totalAmount"));
        Assert.Equal(1000m, D(qt.Body!, "discountAmount"));
        Assert.Equal(810m, D(qt.Body!, "cgst"));
        var qid = Id(qt.Body!);
        (await p.Sales.PostAsync($"{co.Base}/quotations/{qid}/send")).EnsureOk();

        // Convert to an order (no limit, no approval setting → approved on submit).
        var order = await ApprovedOrderAsync(p, customer, qid, Line(co, 10, 1000, 10, source: Id(qt.Body!["lines"]![0]!)));
        var soId = Id(order);
        Assert.StartsWith("SO/", S(order, "number"));
        var quote = (await p.Sales.GetAsync($"{co.Base}/quotations/{qid}")).Body!;
        Assert.Equal("Accepted", S(quote, "status"));
        Assert.Equal(soId, quote["salesOrderId"]!.GetValue<Guid>());
        var again = await p.Sales.PostAsync($"{co.Base}/sales-orders", new { branchId = co.HeadOffice, customerId = customer, quotationId = qid, orderDate = "2026-05-02",
            lines = new[] { Line(co, 1, 1000) } });
        Assert.Equal("quotation.converted", again.Code);

        // Partial deliveries 6 + 4; over-delivery blocked; dispatch does not touch the ledger.
        var dc1 = await DispatchedAsync(p, order, "2026-05-05", (0, 6));
        Assert.StartsWith("DC/", S(dc1, "number"));
        var over = await p.Dispatcher.PostAsync($"{co.Base}/deliveries", new { salesOrderId = soId, deliveryDate = "2026-05-06",
            lines = new[] { new { salesOrderLineId = Id(order["lines"]![0]!), quantity = 5m } } });
        Assert.Equal("delivery.over_delivery", over.Code);
        var dc2 = await DispatchedAsync(p, order, "2026-05-07", (0, 4));
        var confirmed = await p.Dispatcher.PostAsync($"{co.Base}/deliveries/{Id(dc2)}/confirm", new { deliveredOn = "2026-05-08", receivedBy = "Store manager" });
        Assert.Equal("Delivered", S(confirmed.Body!, "status"));
        Assert.Equal(0m, await BalanceAsync(co, "1130"));

        // Role boundaries: sales staff cannot invoice; dispatch staff cannot create orders.
        Assert.Equal(HttpStatusCode.Forbidden, (await p.Sales.PostAsync($"{co.Base}/sales-invoices", new { branchId = co.HeadOffice, customerId = customer,
            invoiceDate = "2026-05-10", lines = new[] { FromDelivery(dc1, 0, 6) } })).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await p.Dispatcher.PostAsync($"{co.Base}/sales-orders", new { branchId = co.HeadOffice, customerId = customer,
            orderDate = "2026-05-01", lines = new[] { Line(co, 1, 1) } })).Status);

        // Invoice the first delivery: the draft has no number; posting numbers it and books the entry.
        var draft = await InvoiceAsync(p, customer, "2026-05-10", FromDelivery(dc1, 0, 6));
        draft.EnsureStatus(HttpStatusCode.Created);
        Assert.Null(draft.Body!["number"]?.GetValue<string>());
        Assert.Equal(6372m, D(draft.Body!, "totalAmount"));
        Assert.Equal(Id(sp.Body!), draft.Body!["salespersonId"]!.GetValue<Guid>());
        var inv1 = (await p.Accountant.PostAsync($"{co.Base}/sales-invoices/{Id(draft.Body!)}/post")).Body!;
        Assert.Equal("Posted", S(inv1, "status"));
        Assert.StartsWith("SI/", S(inv1, "number"));
        var pdf = await p.Sales.GetAsync($"{co.Base}/sales-invoices/{Id(inv1)}/pdf");
        pdf.EnsureOk();
        Assert.Equal("application/pdf", pdf.Raw.Content.Headers.ContentType!.MediaType);
        var pdfName = pdf.Raw.Content.Headers.ContentDisposition!.FileNameStar ?? pdf.Raw.Content.Headers.ContentDisposition.FileName!;
        Assert.Equal($"invoice_{S(inv1, "number").Replace('/', '-')}.pdf", pdfName.Trim('"'));
        Assert.StartsWith("%PDF-", System.Text.Encoding.ASCII.GetString(await pdf.Raw.Content.ReadAsByteArrayAsync(), 0, 5));
        Assert.Equal("Rupees Six Thousand Three Hundred Seventy Two Only", S(inv1, "amountInWords"));
        Assert.Equal(6372m, await BalanceAsync(co, "1130"));
        Assert.Equal(-5400m, await BalanceAsync(co, "4100"));
        Assert.Equal(-486m, await BalanceAsync(co, "2121"));
        Assert.Equal(-486m, await BalanceAsync(co, "2122"));

        // The same goods cannot be billed twice.
        var dup = await InvoiceAsync(p, customer, "2026-05-11", FromDelivery(dc1, 0, 1));
        Assert.Equal("sales_invoice.over_invoiced", dup.Code);

        var inv2 = await PostedInvoiceAsync(p, customer, "2026-05-12", FromDelivery(dc2, 0, 4));
        Assert.Equal(4248m, D(inv2, "totalAmount"));
        var so = (await p.Sales.GetAsync($"{co.Base}/sales-orders/{soId}")).Body!;
        Assert.True(so["fullyInvoiced"]!.GetValue<bool>());

        // Receipt settles the first invoice and part of the second.
        var rc = await ReceiptAsync(p, customer, 8000, (Id(inv1), 6372), (Id(inv2), 1628));
        rc.EnsureStatus(HttpStatusCode.Created);
        Assert.StartsWith("RV/", S(rc.Body!, "number"));
        (await p.Accountant.PostAsync($"{co.Base}/customer-receipts/{Id(rc.Body!)}/post")).EnsureOk();
        Assert.Equal(2620m, D((await p.Accountant.GetAsync($"{co.Base}/sales-invoices/{Id(inv2)}")).Body!, "outstanding"));
        Assert.Equal(8000m, await BalanceAsync(co, "1121"));
        Assert.Equal(2620m, await BalanceAsync(co, "1130"));
        Assert.Equal("receipt.over_allocation", (await ReceiptAsync(p, customer, 3000, (Id(inv2), 3000))).Code);

        // Sales return of one unit (at the discounted rate 900) needs a second person's approval.
        var inv2Line = Id(inv2["lines"]![0]!);
        var cn = await p.Accountant.PostAsync($"{co.Base}/customer-notes", new { kind = "CreditNote", salesInvoiceId = Id(inv2), noteDate = "2026-05-20",
            reason = "SalesReturn", reasonText = "Damaged in transit", lines = new[] { new { salesInvoiceLineId = inv2Line, quantity = 1m, rate = 900m } } });
        cn.EnsureStatus(HttpStatusCode.Created);
        Assert.Equal(1062m, D(cn.Body!, "totalAmount"));
        var cnSubmitted = await p.Accountant.PostAsync($"{co.Base}/customer-notes/{Id(cn.Body!)}/submit");
        Assert.Equal("PendingApproval", S(cnSubmitted.Body!, "status"));
        Assert.Equal(HttpStatusCode.Forbidden, (await p.Accountant.PostAsync($"{co.Base}/customer-notes/{Id(cn.Body!)}/approve")).Status);
        var cnPosted = await p.Approver.PostAsync($"{co.Base}/customer-notes/{Id(cn.Body!)}/approve");
        cnPosted.EnsureOk();
        Assert.StartsWith("CN/", S(cnPosted.Body!, "number"));
        Assert.Equal(1558m, D((await p.Accountant.GetAsync($"{co.Base}/sales-invoices/{Id(inv2)}")).Body!, "outstanding"));
        Assert.Equal(-8100m, await BalanceAsync(co, "4100"));
        Assert.Equal(1558m, await BalanceAsync(co, "1130"));

        // Returns cannot exceed the billed quantity.
        var tooMany = await p.Accountant.PostAsync($"{co.Base}/customer-notes", new { kind = "CreditNote", salesInvoiceId = Id(inv2), noteDate = "2026-05-21",
            reason = "SalesReturn", lines = new[] { new { salesInvoiceLineId = inv2Line, quantity = 4m, rate = 1m } } });
        Assert.Equal("note.over_return", tooMany.Code);

        // Debit note (freight under-billed) posts directly.
        var dn = await p.Accountant.PostAsync($"{co.Base}/customer-notes", new { kind = "DebitNote", salesInvoiceId = Id(inv1), noteDate = "2026-05-22",
            reason = "PriceAdjustment", lines = new[] { new { salesInvoiceLineId = Id(inv1["lines"]![0]!), quantity = 1m, rate = 100m } } });
        dn.EnsureStatus(HttpStatusCode.Created);
        var dnPosted = (await p.Accountant.PostAsync($"{co.Base}/customer-notes/{Id(dn.Body!)}/submit")).Body!;
        Assert.Equal("Posted", S(dnPosted, "status"));
        Assert.StartsWith("DN/", S(dnPosted, "number"));
        Assert.Equal(118m, D((await p.Accountant.GetAsync($"{co.Base}/sales-invoices/{Id(inv1)}")).Body!, "outstanding"));

        // Reports reconcile with the receivables control account.
        var aging = (await p.Accountant.GetAsync($"{co.Base}/reports/sales/customer-aging?asOf=2026-12-31")).Body!;
        Assert.True(aging["isReconciled"]!.GetValue<bool>());
        Assert.Equal(1676m, D(aging, "controlAccountBalance"));
        Assert.Equal(1676m, D(aging, "totalOpenInvoices"));
        Assert.Equal(1676m, D(aging["rows"]![0]!, "over90"));
        var ledger = (await p.Accountant.GetAsync($"{co.Base}/reports/sales/customer-ledger/{customer}?from=2026-04-01&to=2027-03-31")).Body!;
        Assert.Equal(1676m, D(ledger, "closingBalance"));
        Assert.Equal(5, ledger["entries"]!.AsArray().Count);
        var register = (await p.Accountant.GetAsync($"{co.Base}/reports/sales/register?from=2026-04-01&to=2027-03-31&groupBy=salesperson")).Body!;
        Assert.Equal(6372m + 4248m - 1062m + 118m, D(register, "totalAmount"));
        Assert.Equal("Ravi Kumar", S(register["groups"]![0]!, "name"));
        Assert.Equal(4, register["rows"]!.AsArray().Count);
        var pending = (await p.Accountant.GetAsync($"{co.Base}/reports/sales/pending-orders")).Body!;
        Assert.Empty(pending["rows"]!.AsArray());
        var credit = (await p.Accountant.GetAsync($"{co.Base}/customers/{customer}/credit")).Body!;
        Assert.Equal(1676m, D(credit, "ledgerBalance"));

        // System journals can only be undone through their document.
        var rev = await co.Admin.PostAsync($"{co.Base}/journals/{inv1["journalId"]}/reverse", new { reversalDate = "2026-06-30", reason = "test" });
        Assert.Equal("journal.system_source", rev.Code);
    }

    [PgFact]
    public async Task Credit_limits_hold_orders_and_invoices_for_approval()
    {
        var p = await SetupAsync();
        var co = p.Co;
        var customer = await co.CustomerAsync(creditLimit: 10000);

        // An order over the limit waits for an approver (the salesperson cannot approve).
        var r = await p.Sales.PostAsync($"{co.Base}/sales-orders", new { branchId = co.HeadOffice, customerId = customer, orderDate = "2026-05-01", lines = new[] { Line(co, 10, 1000) } });
        var held = (await p.Sales.PostAsync($"{co.Base}/sales-orders/{Id(r.Body!)}/submit")).Body!;
        Assert.Equal("PendingApproval", S(held, "status"));
        Assert.Contains("Credit limit", S(held, "creditHoldNote"));
        Assert.Equal(HttpStatusCode.Forbidden, (await p.Sales.PostAsync($"{co.Base}/sales-orders/{Id(r.Body!)}/approve")).Status);
        (await p.Approver.PostAsync($"{co.Base}/sales-orders/{Id(r.Body!)}/approve")).EnsureOk();

        // Invoices: within the limit they post; over it they wait for approval.
        var first = await PostedInvoiceAsync(p, customer, "2026-05-10", Direct(co, 5, 1000));
        Assert.Equal("Posted", S(first, "status"));
        var second = await InvoiceAsync(p, customer, "2026-05-11", Direct(co, 5, 1000));
        var secondHeld = (await p.Accountant.PostAsync($"{co.Base}/sales-invoices/{Id(second.Body!)}/post")).Body!;
        Assert.Equal("PendingApproval", S(secondHeld, "status"));
        Assert.Null(secondHeld["number"]?.GetValue<string>());
        Assert.Equal(HttpStatusCode.Forbidden, (await p.Accountant.PostAsync($"{co.Base}/sales-invoices/{Id(second.Body!)}/approve")).Status);
        var approved = await p.Approver.PostAsync($"{co.Base}/sales-invoices/{Id(second.Body!)}/approve");
        approved.EnsureOk();
        Assert.Equal("Posted", S(approved.Body!, "status"));

        var third = await InvoiceAsync(p, customer, "2026-05-12", Direct(co, 1, 100));
        (await p.Accountant.PostAsync($"{co.Base}/sales-invoices/{Id(third.Body!)}/post")).EnsureOk();
        var rejected = (await p.Approver.PostAsync($"{co.Base}/sales-invoices/{Id(third.Body!)}/reject", new { reason = "Collect dues first" })).Body!;
        Assert.Equal("Draft", S(rejected, "status"));
        Assert.Equal("Collect dues first", S(rejected, "rejectionReason"));
        Assert.Equal(11800m, await BalanceAsync(co, "1130"));

        // With the company setting on, every order needs approval even without a credit issue.
        var company = (await co.Admin.GetAsync(co.Base)).Body!;
        (await co.Admin.PutAsync(co.Base, new { name = S(company, "name"), stateCode = "33", requireJournalApproval = false, requireSalesOrderApproval = true })).EnsureOk();
        var other = await co.CustomerAsync();
        var o2 = await p.Sales.PostAsync($"{co.Base}/sales-orders", new { branchId = co.HeadOffice, customerId = other, orderDate = "2026-05-01", lines = new[] { Line(co, 1, 10) } });
        var pendingNoHold = (await p.Sales.PostAsync($"{co.Base}/sales-orders/{Id(o2.Body!)}/submit")).Body!;
        Assert.Equal("PendingApproval", S(pendingNoHold, "status"));
        Assert.Null(pendingNoHold["creditHoldNote"]?.GetValue<string>());
    }

    [PgFact]
    public async Task Cancellations_reverse_entries_in_dependency_order()
    {
        var p = await SetupAsync();
        var co = p.Co;
        var customer = await co.CustomerAsync("29"); // inter-state → IGST
        var order = await ApprovedOrderAsync(p, customer, Line(co, 2, 5000));
        Assert.True(order["isInterState"]!.GetValue<bool>());
        var dc = await DispatchedAsync(p, order, "2026-05-05", (0, 2));
        var inv = await PostedInvoiceAsync(p, customer, "2026-05-10", FromDelivery(dc, 0, 2));
        Assert.Equal(1800m, D(inv, "igst"));
        Assert.Equal(-1800m, await BalanceAsync(co, "2123"));
        var rc = await ReceiptAsync(p, customer, 11800, (Id(inv), 11800));
        (await p.Accountant.PostAsync($"{co.Base}/customer-receipts/{Id(rc.Body!)}/post")).EnsureOk();

        Assert.Equal("delivery.invoiced", (await p.Approver.PostAsync($"{co.Base}/deliveries/{Id(dc)}/cancel", new { reason = "x" })).Code);
        Assert.Equal("sales_invoice.received", (await p.Approver.PostAsync($"{co.Base}/sales-invoices/{Id(inv)}/cancel", new { reason = "x" })).Code);
        Assert.Equal(HttpStatusCode.Forbidden, (await p.Accountant.PostAsync($"{co.Base}/customer-receipts/{Id(rc.Body!)}/cancel", new { reason = "x" })).Status);
        Assert.Equal("receipt.reason_required", (await p.Approver.PostAsync($"{co.Base}/customer-receipts/{Id(rc.Body!)}/cancel", new { })).Code);

        (await p.Approver.PostAsync($"{co.Base}/customer-receipts/{Id(rc.Body!)}/cancel", new { reason = "Cheque bounced" })).EnsureOk();
        Assert.Equal(11800m, D((await p.Accountant.GetAsync($"{co.Base}/sales-invoices/{Id(inv)}")).Body!, "outstanding"));
        var cancelled = (await p.Approver.PostAsync($"{co.Base}/sales-invoices/{Id(inv)}/cancel", new { reason = "Wrong customer" })).Body!;
        Assert.Equal("Cancelled", S(cancelled, "status"));
        Assert.StartsWith("SI/", S(cancelled, "number")); // the number stays on the cancelled invoice
        Assert.Equal(0m, D((await p.Dispatcher.GetAsync($"{co.Base}/deliveries/{Id(dc)}")).Body!["lines"]![0]!, "invoicedQuantity"));
        (await p.Approver.PostAsync($"{co.Base}/deliveries/{Id(dc)}/cancel", new { reason = "Returned unopened" })).EnsureOk();
        Assert.Equal(0m, D((await p.Sales.GetAsync($"{co.Base}/sales-orders/{Id(order)}")).Body!["lines"]![0]!, "deliveredQuantity"));
        Assert.Equal("Cancelled", S((await p.Approver.PostAsync($"{co.Base}/sales-orders/{Id(order)}/cancel")).Body!, "status"));
        foreach (var acc in new[] { "1130", "4100", "2123", "1121" }) Assert.Equal(0m, await BalanceAsync(co, acc));

        var journals = (await co.Admin.GetAsync($"{co.Base}/journals?pageSize=200")).Body!;
        Assert.Equal(4, journals["total"]!.GetValue<int>()); // invoice + receipt, each with its reversal
    }

    [PgFact]
    public async Task Concurrent_billing_receipts_and_credit_checks_cannot_double_count()
    {
        var p = await SetupAsync();
        var co = p.Co;
        var customer = await co.CustomerAsync();
        var order = await ApprovedOrderAsync(p, customer, Line(co, 5, 200, gst: 0));
        var dc = await DispatchedAsync(p, order, "2026-05-05", (0, 5));

        var a = await InvoiceAsync(p, customer, "2026-05-10", FromDelivery(dc, 0, 5));
        var b = await InvoiceAsync(p, customer, "2026-05-10", FromDelivery(dc, 0, 5));
        var race = await Task.WhenAll(new[] { a, b }.Select(x => p.Accountant.PostAsync($"{co.Base}/sales-invoices/{Id(x.Body!)}/post")));
        Assert.Single(race, r => r.Status == HttpStatusCode.OK);
        Assert.Single(race, r => r.Code == "sales_invoice.over_invoiced");
        Assert.Equal(1000m, await BalanceAsync(co, "1130"));
        var invId = Id(race.Single(r => r.Status == HttpStatusCode.OK).Body!);

        var r1 = await ReceiptAsync(p, customer, 1000, (invId, 1000));
        var r2 = await ReceiptAsync(p, customer, 1000, (invId, 1000));
        var posts = await Task.WhenAll(new[] { r1, r2 }.Select(x => p.Accountant.PostAsync($"{co.Base}/customer-receipts/{Id(x.Body!)}/post")));
        Assert.Single(posts, r => r.Status == HttpStatusCode.OK);
        Assert.Single(posts, r => r.Code == "receipt.over_allocation");
        Assert.Equal(0m, await BalanceAsync(co, "1130"));

        // Two orders submitted at once against a limit that fits only one: exactly one is approved.
        var limited = await co.CustomerAsync(creditLimit: 15000);
        var orders = new List<Guid>();
        for (var i = 0; i < 2; i++)
        {
            var o = await p.Sales.PostAsync($"{co.Base}/sales-orders", new { branchId = co.HeadOffice, customerId = limited, orderDate = "2026-05-01", lines = new[] { Line(co, 10, 1000) } });
            orders.Add(Id(o.Body!));
        }
        var submits = await Task.WhenAll(orders.Select(id => p.Sales.PostAsync($"{co.Base}/sales-orders/{id}/submit")));
        Assert.Single(submits, s => S(s.Body!, "status") == "Approved");
        Assert.Single(submits, s => S(s.Body!, "status") == "PendingApproval");
    }

    [PgFact]
    public async Task Customer_rules_access_control_and_database_guards()
    {
        var p = await SetupAsync();
        var co = p.Co;
        var customer = await co.CustomerAsync();

        // Receivable lines in manual journals must name the customer.
        var noParty = await co.CreateAsync(co.Admin, "2026-05-01", [new("1130", 100, 0), new("4300", 0, 100)]);
        Assert.Equal("journal.party_required", noParty.Code);
        (await co.CreateAsync(co.Admin, "2026-05-01", [new("1130", 100, 0, Customer: customer), new("4300", 0, 100)])).EnsureStatus(HttpStatusCode.Created);

        // Master data validation.
        Assert.Equal("customer.gstin", (await co.Admin.PostAsync($"{co.Base}/customers", new { code = "X1", name = "X", gstin = "33ABC" })).Code);
        (await co.Admin.PostAsync($"{co.Base}/customers", new { code = "G1", name = "G one", gstin = "29ABCDE1234F1Z5" })).EnsureStatus(HttpStatusCode.Created);
        Assert.Equal("customer.duplicate_gstin", (await co.Admin.PostAsync($"{co.Base}/customers", new { code = "G2", name = "G two", gstin = "29ABCDE1234F1Z5" })).Code);
        Assert.Equal("sales.account", (await InvoiceAsync(p, customer, "2026-05-10", Direct(co, 1, 100, account: "5800"))).Code);

        var (viewer, _) = await co.UserAsync("Viewer");
        (await viewer.GetAsync($"{co.Base}/sales-invoices")).EnsureOk();
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.PostAsync($"{co.Base}/customers", new { code = "V1", name = "V" })).Status);
        var other = await fx.NewCompanyAsync();
        var (outsider, _) = await other.UserAsync("Accountant");
        Assert.Equal(HttpStatusCode.NotFound, (await outsider.GetAsync($"{co.Base}/sales-invoices")).Status);
        var draftInvoice = await InvoiceAsync(p, customer, "2026-05-10", Direct(co, 1, 100));
        draftInvoice.EnsureStatus(HttpStatusCode.Created);
        var anyInvoice = Id(draftInvoice.Body!);
        (await viewer.GetAsync($"{co.Base}/sales-invoices/{anyInvoice}/pdf")).EnsureOk();
        Assert.Equal(HttpStatusCode.NotFound, (await outsider.GetAsync($"{co.Base}/sales-invoices/{anyInvoice}/pdf")).Status);
        var (hr, _) = await co.UserAsync("HR");
        Assert.Equal(HttpStatusCode.Forbidden, (await hr.GetAsync($"{co.Base}/sales-invoices/{anyInvoice}/pdf")).Status);
        var cross = await outsider.PostAsync($"{other.Base}/sales-invoices", new { branchId = other.HeadOffice, customerId = customer, invoiceDate = "2026-05-01",
            lines = new[] { Direct(other, 1, 1) } });
        Assert.Equal("sales.customer", cross.Code);

        // Posted documents cannot be altered directly in the database.
        var inv = await PostedInvoiceAsync(p, customer, "2026-05-10", Direct(co, 1, 500, 0));
        var dcOrder = await ApprovedOrderAsync(p, customer, Line(co, 3, 10));
        var dc = await DispatchedAsync(p, dcOrder, "2026-05-05", (0, 3));
        await using var conn = new NpgsqlConnection(fx.ConnectionString);
        await conn.OpenAsync();
        async Task<string?> Try(string sql, Guid id)
        {
            try { await new NpgsqlCommand(sql, conn) { Parameters = { new("id", id) } }.ExecuteNonQueryAsync(); return null; }
            catch (PostgresException e) { return e.MessageText; }
        }
        Assert.Contains("ledger_integrity", await Try("UPDATE sales_invoices SET total_amount = 1, taxable_amount = 1 WHERE id = @id", Id(inv)));
        Assert.Contains("ledger_integrity", await Try("UPDATE sales_invoices SET status = 'Draft' WHERE id = @id", Id(inv)));
        Assert.Contains("ledger_integrity", await Try("DELETE FROM sales_invoice_lines WHERE sales_invoice_id = @id", Id(inv)));
        Assert.Contains("ledger_integrity", await Try("UPDATE delivery_lines SET quantity = 1 WHERE delivery_id = @id", Id(dc)));
        Assert.Contains("ledger_integrity", await Try("UPDATE sales_order_lines SET rate = 1 WHERE sales_order_id = @id", Id(dcOrder)));
    }
}
