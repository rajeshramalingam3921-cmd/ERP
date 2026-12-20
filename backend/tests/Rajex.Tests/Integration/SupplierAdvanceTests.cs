using System.Net;
using System.Text.Json.Nodes;
using Npgsql;

namespace Rajex.Tests.Integration;

/// <summary>Gap G4: a supplier advance (payment on account) is adjusted against invoices that arrive later, and reversed with a reason.</summary>
[Collection("api")]
public class SupplierAdvanceTests(ApiFixture fx)
{
    private static Guid Id(JsonNode n) => n["id"]!.GetValue<Guid>();
    private static decimal D(JsonNode n, string p) => n[p]!.GetValue<decimal>();
    private static string S(JsonNode n, string p) => n[p]!.GetValue<string>();
    private static Dictionary<string, string> Key(string k) => new() { ["Idempotency-Key"] = k };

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

    [PgFact]
    public async Task An_advance_is_adjusted_against_later_bills_without_over_settling_and_is_reversed_with_a_reason()
    {
        var co = await fx.NewCompanyAsync(requireApproval: false);
        var accountant = (await co.UserAsync("Accountant")).Api;
        var approver = (await co.UserAsync("Approver")).Api;
        var viewer = (await co.UserAsync("Viewer")).Api;
        var supplier = await co.SupplierAsync("33");

        // Advance: a payment with no invoices to allocate to.
        var pay = await accountant.PostAsync($"{co.Base}/supplier-payments", new
        {
            branchId = co.HeadOffice, supplierId = supplier, paymentDate = "2026-05-01", paidFromAccountId = co.Accounts["1121"], amount = 10000m, mode = "BankTransfer",
            reference = "ADV-1",
        });
        pay.EnsureStatus(HttpStatusCode.Created);
        var payId = Id(pay.Body!);
        (await accountant.PostAsync($"{co.Base}/supplier-payments/{payId}/submit")).EnsureOk();
        var posted = await approver.PostAsync($"{co.Base}/supplier-payments/{payId}/approve");
        posted.EnsureOk();
        Assert.Equal("Posted", S(posted.Body!, "status"));
        var open = (await viewer.GetAsync($"{co.Base}/supplier-payments/advances?supplierId={supplier}")).Body!.AsArray();
        Assert.Equal(10000m, D(Assert.Single(open)!, "balance"));

        var bill1 = await PostedBillAsync(co, accountant, supplier, "ADV-B1", 5000m, "2026-05-10"); // 5,900 payable
        string Url(Guid p) => $"{co.Base}/supplier-payments/{p}/adjustments";
        object Body(Guid inv, decimal amt, string date = "2026-05-12") => new { supplierInvoiceId = inv, amount = amt, adjustmentDate = date, note = "Against PO advance" };

        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.PostAsync(Url(payId), Body(bill1, 100m))).Status);
        Assert.Equal("advance.date", (await accountant.PostAsync(Url(payId), Body(bill1, 100m, "2026-05-05"))).Code);
        Assert.Equal("advance.over_invoice", (await accountant.PostAsync(Url(payId), Body(bill1, 5900.01m))).Code);
        Assert.Equal("advance.amount", (await accountant.PostAsync(Url(payId), Body(bill1, 0.001m))).Code);
        var adj1 = await accountant.PostAsync(Url(payId), Body(bill1, 5900m), Key("adv-k1"));
        adj1.EnsureStatus(HttpStatusCode.Created);
        var replay = await accountant.PostAsync(Url(payId), Body(bill1, 5900m), Key("adv-k1"));
        replay.EnsureOk();
        Assert.Equal(Id(adj1.Body!), Id(replay.Body!));

        Assert.Equal(0m, D((await accountant.GetAsync($"{co.Base}/supplier-invoices/{bill1}")).Body!, "outstanding"));
        Assert.Equal(5900m, D((await accountant.GetAsync($"{co.Base}/supplier-payments/{payId}")).Body!, "adjustedAmount"));
        Assert.Equal(4100m, D((await viewer.GetAsync($"{co.Base}/supplier-payments/advances?supplierId={supplier}")).Body!.AsArray()[0]!, "balance"));
        // A fully settled bill cannot also take a payment allocation.
        var extra = await accountant.PostAsync($"{co.Base}/supplier-payments", new
        {
            branchId = co.HeadOffice, supplierId = supplier, paymentDate = "2026-05-15", paidFromAccountId = co.Accounts["1121"], amount = 10m, mode = "Cash",
            allocations = new[] { new { supplierInvoiceId = bill1, amount = 10m } },
        });
        Assert.Equal("payment.over_allocation", extra.Code);

        var bill2 = await PostedBillAsync(co, accountant, supplier, "ADV-B2", 8000m, "2026-05-20"); // 9,440 payable
        Assert.Equal("advance.over_payment", (await accountant.PostAsync(Url(payId), Body(bill2, 4100.01m, "2026-05-20"))).Code);
        var adj2 = await accountant.PostAsync(Url(payId), Body(bill2, 4100m, "2026-05-20"));
        adj2.EnsureStatus(HttpStatusCode.Created);
        Assert.Empty((await viewer.GetAsync($"{co.Base}/supplier-payments/advances?supplierId={supplier}")).Body!.AsArray());
        Assert.Equal(5340m, D((await accountant.GetAsync($"{co.Base}/supplier-invoices/{bill2}")).Body!, "outstanding"));
        var openBills = (await accountant.GetAsync($"{co.Base}/supplier-invoices?openOnly=true&supplierId={supplier}")).Body!["items"]!.AsArray();
        Assert.Equal([bill2], openBills.Select(b => Id(b!)).ToArray());
        Assert.Equal(2, (await viewer.GetAsync(Url(payId))).Body!.AsArray().Count);
        Assert.Single((await viewer.GetAsync($"{co.Base}/supplier-payments/adjustments?supplierInvoiceId={bill1}")).Body!.AsArray());

        // Neither side can be cancelled while an adjustment stands.
        Assert.Equal("payment.advance_adjusted", (await approver.PostAsync($"{co.Base}/supplier-payments/{payId}/cancel", new { reason = "x" })).Code);
        Assert.Equal("supplier_invoice.advance_adjusted", (await approver.PostAsync($"{co.Base}/supplier-invoices/{bill1}/cancel", new { reason = "x" })).Code);

        // Reversal: needs payment approval rights and a reason; it re-opens the bill and the advance; repeating it changes nothing.
        var rev = $"{Url(payId)}/{Id(adj1.Body!)}/reverse";
        Assert.Equal(HttpStatusCode.Forbidden, (await accountant.PostAsync(rev, new { reason = "wrong bill" })).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await approver.PostAsync(rev, new { reason = "" })).Status);
        var reversed = await approver.PostAsync(rev, new { reason = "Adjusted against the wrong bill" });
        reversed.EnsureOk();
        Assert.Equal("Reversed", S(reversed.Body!, "status"));
        Assert.Equal("Reversed", S((await approver.PostAsync(rev, new { reason = "again" })).Body!, "status"));
        Assert.Equal(5900m, D((await accountant.GetAsync($"{co.Base}/supplier-invoices/{bill1}")).Body!, "outstanding"));
        Assert.Equal(5900m, D((await viewer.GetAsync($"{co.Base}/supplier-payments/advances?supplierId={supplier}")).Body!.AsArray()[0]!, "balance"));

        // The database keeps adjustments: no deletes, no edits to the amount, and a reversal is final.
        await using var conn = new NpgsqlConnection(fx.ConnectionString);
        await conn.OpenAsync();
        foreach (var sql in new[]
        {
            "UPDATE supplier_advance_adjustments SET amount = 1 WHERE id = @id",
            "DELETE FROM supplier_advance_adjustments WHERE id = @id",
            "UPDATE supplier_advance_adjustments SET status = 'Active' WHERE id = @id",
        })
        {
            await using var cmd = new NpgsqlCommand(sql, conn);
            cmd.Parameters.AddWithValue("id", Id(adj1.Body!));
            Assert.Contains("ledger_integrity", (await Assert.ThrowsAsync<PostgresException>(() => cmd.ExecuteNonQueryAsync())).MessageText);
        }

        // With the last adjustment reversed, the payment can be cancelled.
        (await approver.PostAsync($"{Url(payId)}/{Id(adj2.Body!)}/reverse", new { reason = "Payment bounced" })).EnsureOk();
        (await approver.PostAsync($"{co.Base}/supplier-payments/{payId}/cancel", new { reason = "Payment bounced" })).EnsureOk();
        Assert.Equal("advance.payment", (await accountant.PostAsync(Url(payId), Body(bill2, 1m, "2026-05-20"))).Code);
        await using var logged = new NpgsqlCommand("SELECT count(*) FROM audit_logs WHERE company_id = @c AND action LIKE 'supplier_advance.%'", conn);
        logged.Parameters.AddWithValue("c", co.Id);
        Assert.Equal(4L, (long)(await logged.ExecuteScalarAsync())!); // 2 adjustments, 2 reversals
    }
}
