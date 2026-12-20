using System.Net;
using System.Text.Json.Nodes;
using Npgsql;

namespace Rajex.Tests.Integration;

/// <summary>P2.2: due list → payment proposal → one approval → execution into posted supplier payments, one per supplier.</summary>
[Collection("api")]
public class PaymentProposalTests(ApiFixture fx)
{
    private static Guid Id(JsonNode n) => n["id"]!.GetValue<Guid>();
    private static decimal D(JsonNode n, string p) => n[p]!.GetValue<decimal>();
    private static string S(JsonNode n, string p) => n[p]!.GetValue<string>();

    private static async Task<Guid> PostedBillAsync(CompanyCtx co, Api api, Guid supplier, string number, decimal amount, string date)
    {
        var d = await api.PostAsync($"{co.Base}/supplier-invoices", new
        {
            branchId = co.HeadOffice, supplierId = supplier, supplierInvoiceNumber = number, invoiceDate = date, postingDate = date,
            lines = new[] { new { accountId = co.Accounts["5200"], description = "Work", quantity = 1, rate = amount, gstRate = 18 } },
        });
        d.EnsureStatus(HttpStatusCode.Created);
        (await api.PostAsync($"{co.Base}/supplier-invoices/{Id(d.Body!)}/post")).EnsureOk();
        return Id(d.Body!);
    }

    private static object Body(CompanyCtx co, string cutoff, object[]? lines = null, string paymentDate = "2026-06-02") => new
    {
        branchId = co.HeadOffice, proposalDate = "2026-06-01", paymentDate, dueOnOrBefore = cutoff, paidFromAccountId = co.Accounts["1121"],
        mode = "BankTransfer", notes = "June run", lines,
    };

    [PgFact]
    public async Task Proposal_is_approved_once_and_executed_into_one_posted_payment_per_supplier_exactly_once()
    {
        var co = await fx.NewCompanyAsync(requireApproval: false);
        var (accountant, _) = await co.UserAsync("Accountant");
        var (approver, approverId) = await co.UserAsync("Approver");
        var (viewer, _) = await co.UserAsync("Viewer");
        var supA = await co.SupplierAsync("33", terms: 30);
        var supB = await co.SupplierAsync("33", terms: 0);
        var a1 = await PostedBillAsync(co, accountant, supA, "A-1", 1000m, "2026-05-01"); // 1,180 due 31 May
        var a2 = await PostedBillAsync(co, accountant, supA, "A-2", 2000m, "2026-05-20"); // 2,360 due 19 Jun
        var b1 = await PostedBillAsync(co, accountant, supB, "B-1", 500m, "2026-05-10");  // 590 due 10 May

        // Due list: only bills due by the cut-off, oldest first.
        var due = (await viewer.GetAsync($"{co.Base}/payment-proposals/due-bills?dueOnOrBefore=2026-06-01")).Body!.AsArray();
        Assert.Equal([b1, a1], due.Select(d => d!["supplierInvoiceId"]!.GetValue<Guid>()).ToArray());
        Assert.Equal(1180m, D(due[1]!, "outstanding"));

        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.PostAsync($"{co.Base}/payment-proposals", Body(co, "2026-06-01"))).Status);
        Assert.Equal("proposal.date", (await accountant.PostAsync($"{co.Base}/payment-proposals", Body(co, "2026-06-01", paymentDate: "2026-05-30"))).Code);

        // Built from the due list (no lines given), idempotent.
        var key = new Dictionary<string, string> { ["Idempotency-Key"] = "pp-1" };
        var c = await accountant.PostAsync($"{co.Base}/payment-proposals", Body(co, "2026-06-01"), key);
        c.EnsureStatus(HttpStatusCode.Created);
        var pid = Id(c.Body!);
        Assert.Equal(1770m, D(c.Body!, "total"));
        Assert.Equal(2, c.Body!["suppliers"]!.AsArray().Count);
        var again = await accountant.PostAsync($"{co.Base}/payment-proposals", Body(co, "2026-06-01"), key);
        again.EnsureOk();
        Assert.Equal(pid, Id(again.Body!));

        // A bill can be on only one live proposal.
        Assert.Equal("proposal.empty", (await accountant.PostAsync($"{co.Base}/payment-proposals", Body(co, "2026-06-01"))).Code);
        Assert.Equal("proposal.taken", (await accountant.PostAsync($"{co.Base}/payment-proposals",
            Body(co, "2026-06-30", [new { supplierInvoiceId = a1, amount = 100m }]))).Code);
        var due2 = (await viewer.GetAsync($"{co.Base}/payment-proposals/due-bills?dueOnOrBefore=2026-06-01")).Body!.AsArray();
        Assert.All(due2, d => Assert.Equal(S(c.Body!, "number"), S(d!, "inProposal")));

        // Edit in draft: part-pay A-1; over-payment refused.
        Assert.Equal("proposal.over_payment", (await accountant.PutAsync($"{co.Base}/payment-proposals/{pid}",
            Body(co, "2026-06-01", [new { supplierInvoiceId = a1, amount = 1180.01m }]))).Code);
        var upd = await accountant.PutAsync($"{co.Base}/payment-proposals/{pid}",
            Body(co, "2026-06-01", [new { supplierInvoiceId = a1, amount = 1000m }, new { supplierInvoiceId = b1, amount = 590m }]));
        upd.EnsureOk();
        Assert.Equal(1590m, D(upd.Body!, "total"));

        Assert.Equal("proposal.state", (await accountant.PostAsync($"{co.Base}/payment-proposals/{pid}/execute")).Code);
        var sub = await accountant.PostAsync($"{co.Base}/payment-proposals/{pid}/submit");
        sub.EnsureOk();
        Assert.Equal("PendingApproval", S(sub.Body!, "status"));
        Assert.Equal("proposal.not_editable", (await accountant.PutAsync($"{co.Base}/payment-proposals/{pid}", Body(co, "2026-06-01"))).Code);
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.PostAsync($"{co.Base}/payment-proposals/{pid}/approve")).Status);
        var appr = await approver.PostAsync($"{co.Base}/payment-proposals/{pid}/approve");
        appr.EnsureOk();
        Assert.Equal("Approved", S(appr.Body!, "status"));

        var ex = await accountant.PostAsync($"{co.Base}/payment-proposals/{pid}/execute");
        ex.EnsureOk();
        Assert.Equal("Executed", S(ex.Body!, "status"));
        Assert.All(ex.Body!["lines"]!.AsArray(), l => Assert.NotNull(l!["paymentNumber"]?.GetValue<string>()));
        // Retrying cannot pay twice.
        (await accountant.PostAsync($"{co.Base}/payment-proposals/{pid}/execute")).EnsureOk();
        var paysA = (await viewer.GetAsync($"{co.Base}/supplier-payments?supplierId={supA}")).Body!["items"]!.AsArray();
        var payA = Assert.Single(paysA)!;
        Assert.Equal("Posted", S(payA, "status"));
        Assert.Equal(1000m, D(payA, "amount"));
        Assert.Equal(approverId, payA["approvedBy"]!.GetValue<Guid>());
        Assert.Single((await viewer.GetAsync($"{co.Base}/supplier-payments?supplierId={supB}")).Body!["items"]!.AsArray());
        Assert.Equal(180m, D((await viewer.GetAsync($"{co.Base}/supplier-invoices/{a1}")).Body!, "outstanding"));
        Assert.Equal(0m, D((await viewer.GetAsync($"{co.Base}/supplier-invoices/{b1}")).Body!, "outstanding"));
        Assert.Equal(2360m, D((await viewer.GetAsync($"{co.Base}/supplier-invoices/{a2}")).Body!, "outstanding"));

        Assert.Equal("proposal.executed", (await co.Admin.PostAsync($"{co.Base}/payment-proposals/{pid}/cancel", new { reason = "x" })).Code);
        // The database refuses edits to an executed proposal's lines.
        await using (var conn = new NpgsqlConnection(fx.ConnectionString))
        {
            await conn.OpenAsync();
            await using var cmd = new NpgsqlCommand("UPDATE payment_proposal_lines SET amount = amount + 1 WHERE proposal_id = @p", conn);
            cmd.Parameters.AddWithValue("p", pid);
            var err = await Assert.ThrowsAsync<PostgresException>(() => cmd.ExecuteNonQueryAsync());
            Assert.Contains("ledger_integrity", err.MessageText);
        }

        // A second proposal for the rest of A-1 goes stale when A-1 is paid directly; execution then pays nothing.
        var c2 = await accountant.PostAsync($"{co.Base}/payment-proposals", Body(co, "2026-06-01", [new { supplierInvoiceId = a1, amount = 180m }]));
        c2.EnsureStatus(HttpStatusCode.Created);
        var p2 = Id(c2.Body!);
        (await accountant.PostAsync($"{co.Base}/payment-proposals/{p2}/submit")).EnsureOk();
        (await approver.PostAsync($"{co.Base}/payment-proposals/{p2}/approve")).EnsureOk();
        var direct = await accountant.PostAsync($"{co.Base}/supplier-payments", new
        {
            branchId = co.HeadOffice, supplierId = supA, paymentDate = "2026-06-03", paidFromAccountId = co.Accounts["1121"], amount = 100m, mode = "Cash",
            allocations = new[] { new { supplierInvoiceId = a1, amount = 100m } },
        });
        direct.EnsureStatus(HttpStatusCode.Created);
        (await accountant.PostAsync($"{co.Base}/supplier-payments/{Id(direct.Body!)}/submit")).EnsureOk();
        (await approver.PostAsync($"{co.Base}/supplier-payments/{Id(direct.Body!)}/approve")).EnsureOk();
        Assert.Equal("payment.over_allocation", (await accountant.PostAsync($"{co.Base}/payment-proposals/{p2}/execute")).Code);
        var still = (await viewer.GetAsync($"{co.Base}/payment-proposals/{p2}")).Body!;
        Assert.Equal("Approved", S(still, "status"));
        Assert.Equal(2, (await viewer.GetAsync($"{co.Base}/supplier-payments?supplierId={supA}")).Body!["items"]!.AsArray().Count);
        Assert.Equal("proposal.reason_required", (await co.Admin.PostAsync($"{co.Base}/payment-proposals/{p2}/cancel", new { reason = "" })).Code);
        var cancelled = await co.Admin.PostAsync($"{co.Base}/payment-proposals/{p2}/cancel", new { reason = "Paid by cash" });
        cancelled.EnsureOk();
        Assert.Equal("Cancelled", S(cancelled.Body!, "status"));
        // Once cancelled, the bill is free for a new proposal.
        var due3 = (await viewer.GetAsync($"{co.Base}/payment-proposals/due-bills?dueOnOrBefore=2026-06-01")).Body!.AsArray();
        var a1Due = Assert.Single(due3)!;
        Assert.Null(a1Due["inProposal"]?.GetValue<string>());
        Assert.Equal(80m, D(a1Due, "outstanding"));
    }

    [PgFact]
    public async Task Maker_cannot_approve_own_proposal_and_rejection_returns_it_to_draft()
    {
        var co = await fx.NewCompanyAsync(requireApproval: false);
        var sup = await co.SupplierAsync("33", terms: 0);
        await PostedBillAsync(co, co.Admin, sup, "M-1", 1000m, "2026-05-01");
        var c = await co.Admin.PostAsync($"{co.Base}/payment-proposals", Body(co, "2026-06-01"));
        c.EnsureStatus(HttpStatusCode.Created);
        var pid = Id(c.Body!);
        (await co.Admin.PostAsync($"{co.Base}/payment-proposals/{pid}/submit")).EnsureOk();
        Assert.Equal(HttpStatusCode.Forbidden, (await co.Admin.PostAsync($"{co.Base}/payment-proposals/{pid}/approve")).Status);
        var (approver, _) = await co.UserAsync("Approver");
        Assert.Equal((HttpStatusCode)400, (await approver.PostAsync($"{co.Base}/payment-proposals/{pid}/reject", new { reason = " " })).Status);
        var rej = await approver.PostAsync($"{co.Base}/payment-proposals/{pid}/reject", new { reason = "Hold till month end" });
        rej.EnsureOk();
        Assert.Equal("Draft", S(rej.Body!, "status"));
        Assert.Equal("Hold till month end", S(rej.Body!, "rejectionReason"));
    }
}
