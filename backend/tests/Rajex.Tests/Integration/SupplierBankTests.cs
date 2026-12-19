using System.Net;
using System.Text.Json.Nodes;
using Npgsql;

namespace Rajex.Tests.Integration;

/// <summary>Gap G3: supplier bank accounts under maker-checker, masked for users without suppliers.bank, never edited or deleted.</summary>
[Collection("api")]
public class SupplierBankTests(ApiFixture fx)
{
    private static Guid Id(JsonNode n) => n["id"]!.GetValue<Guid>();
    private static string S(JsonNode n, string p) => n[p]!.GetValue<string>();
    private static JsonNode Ok(ApiResult r) { r.EnsureOk(); return r.Body!; }
    private static JsonNode Created(ApiResult r) { r.EnsureStatus(HttpStatusCode.Created); return r.Body!; }

    [Fact]
    public async Task Bank_account_changes_need_a_second_person_and_numbers_are_masked_without_the_permission()
    {
        var co = await fx.NewCompanyAsync();
        var accountant = (await co.UserAsync("Accountant")).Api;
        var approver = (await co.UserAsync("Approver")).Api;
        var viewer = (await co.UserAsync("Viewer")).Api;
        var supplier = await co.SupplierAsync(code: "BANKSUP");
        var path = $"{co.Base}/suppliers/{supplier}/bank-accounts";
        object Body(string number, string ifsc = "HDFC0001234") => new { accountName = "Steel Traders", accountNumber = number, ifsc, bankName = "HDFC Bank", branchName = "Guindy" };

        // Validation; a viewer may not request.
        Assert.Equal("supplier_bank.ifsc", (await accountant.PostAsync(path, Body("50100123456789", "HDFC1234"))).Code);
        Assert.Equal("supplier_bank.account_number", (await accountant.PostAsync(path, Body("12-3"))).Code);
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.PostAsync(path, Body("50100123456789"))).Status);

        // Request: pending, one at a time; spaces are removed and the number is kept in full.
        var first = Created(await accountant.PostAsync(path, Body("5010 0123 4567 89")));
        Assert.Equal("Pending", S(first, "status"));
        Assert.Equal("50100123456789", S(first, "accountNumber"));
        Assert.Equal("supplier_bank.pending", (await accountant.PostAsync(path, Body("999988887777"))).Code);

        // The requester cannot approve (no payments.approve, and maker-checker); the approver can.
        Assert.Equal(HttpStatusCode.Forbidden, (await accountant.PostAsync($"{path}/{Id(first)}/approve")).Status);
        var active = Ok(await approver.PostAsync($"{path}/{Id(first)}/approve"));
        Assert.Equal("Active", S(active, "status"));
        Assert.Equal("••••••••••6789", S(active, "accountNumber")); // the approver has no suppliers.bank: masked
        Assert.True(active["masked"]!.GetValue<bool>());
        Assert.Equal("supplier_bank.decided", (await approver.PostAsync($"{path}/{Id(first)}/approve")).Code);

        // Viewer sees the account masked; accountant sees it in full.
        var seen = Ok(await viewer.GetAsync(path)).AsArray();
        Assert.Equal("••••••••••6789", S(seen[0]!, "accountNumber"));
        Assert.Equal("50100123456789", S(Ok(await accountant.GetAsync(path)).AsArray()[0]!, "accountNumber"));
        Assert.Equal("supplier_bank.unchanged", (await accountant.PostAsync(path, Body("50100123456789"))).Code);

        // A change request rejected needs a reason; the active account stays.
        var change = Created(await accountant.PostAsync(path, Body("999988887777", "ICIC0004321")));
        Assert.Equal(HttpStatusCode.BadRequest, (await approver.PostAsync($"{path}/{Id(change)}/reject", new { reason = "" })).Status);
        var rejected = Ok(await approver.PostAsync($"{path}/{Id(change)}/reject", new { reason = "Supplier did not confirm by phone" }));
        Assert.Equal("Rejected", S(rejected, "status"));

        // The administrator holds every permission but still cannot approve their own request.
        var own = Created(await co.Admin.PostAsync(path, Body("111122223333", "SBIN0000456")));
        Assert.Equal(HttpStatusCode.Forbidden, (await co.Admin.PostAsync($"{path}/{Id(own)}/approve")).Status);
        Ok(await approver.PostAsync($"{path}/{Id(own)}/approve"));
        var history = Ok(await accountant.GetAsync(path)).AsArray().Select(x => (S(x!, "accountNumber"), S(x!, "status"))).ToList();
        Assert.Contains(("111122223333", "Active"), history);
        Assert.Contains(("50100123456789", "Superseded"), history);
        Assert.Contains(("999988887777", "Rejected"), history);

        // The database refuses edits and deletes, and the audit trail never holds the full number.
        await using var conn = new NpgsqlConnection(fx.ConnectionString);
        await conn.OpenAsync();
        foreach (var sql in new[] { "UPDATE supplier_bank_accounts SET account_number = '000000000000' WHERE id = @id", "DELETE FROM supplier_bank_accounts WHERE id = @id" })
        {
            await using var cmd = new NpgsqlCommand(sql, conn);
            cmd.Parameters.AddWithValue("id", Id(own));
            Assert.Contains("ledger_integrity", (await Assert.ThrowsAsync<PostgresException>(() => cmd.ExecuteNonQueryAsync())).MessageText);
        }
        await using var leak = new NpgsqlCommand("SELECT count(*) FROM audit_logs WHERE company_id = @c AND action LIKE 'supplier_bank.%' AND (data::text LIKE '%50100123456789%' OR data::text LIKE '%111122223333%')", conn);
        leak.Parameters.AddWithValue("c", co.Id);
        Assert.Equal(0L, (long)(await leak.ExecuteScalarAsync())!);
        await using var logged = new NpgsqlCommand("SELECT count(*) FROM audit_logs WHERE company_id = @c AND action LIKE 'supplier_bank.%'", conn);
        logged.Parameters.AddWithValue("c", co.Id);
        Assert.Equal(6L, (long)(await logged.ExecuteScalarAsync())!); // 3 requests, 2 approvals, 1 rejection
    }
}
