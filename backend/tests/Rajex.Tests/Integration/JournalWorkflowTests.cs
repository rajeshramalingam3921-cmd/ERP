using System.Net;
using Npgsql;

namespace Rajex.Tests.Integration;

[Collection("api")]
public class JournalWorkflowTests(ApiFixture fx)
{
    private static Line[] Capital(decimal amt) => [new("1110", amt, 0), new("3100", 0, amt)];

    [PgFact]
    public async Task Unbalanced_journal_is_rejected()
    {
        var co = await fx.NewCompanyAsync();
        var r = await co.CreateAsync(co.Admin, "2026-06-01", [new("1110", 100, 0), new("3100", 0, 90)]);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, r.Status);
        Assert.Equal("journal.unbalanced", r.Code);
    }

    [PgFact]
    public async Task Group_accounts_cannot_be_posted_to()
    {
        var co = await fx.NewCompanyAsync();
        var r = await co.CreateAsync(co.Admin, "2026-06-01", [new("1100", 100, 0), new("3100", 0, 100)]);
        Assert.Equal("journal.group_account", r.Code);
    }

    [PgFact]
    public async Task Maker_cannot_approve_own_journal_but_another_user_can()
    {
        var co = await fx.NewCompanyAsync(requireApproval: true);
        var (maker, _) = await co.UserAsync("Accountant", "Approver"); // holds both permissions
        var c = await co.CreateAsync(maker, "2026-06-01", Capital(1000));
        var id = c.Body!["id"]!.GetValue<Guid>();

        Assert.Equal("journal.approval_required", (await maker.PostAsync($"{co.Base}/journals/{id}/post")).Code);
        (await maker.PostAsync($"{co.Base}/journals/{id}/submit")).EnsureOk();
        Assert.Equal(HttpStatusCode.Forbidden, (await maker.PostAsync($"{co.Base}/journals/{id}/approve")).Status);

        var (checker, _) = await co.UserAsync("Approver");
        var a = await checker.PostAsync($"{co.Base}/journals/{id}/approve");
        a.EnsureOk();
        Assert.Equal("Posted", a.Body!["status"]!.GetValue<string>());
        Assert.StartsWith("JV/HO/2026-27/", a.Body!["number"]!.GetValue<string>());
    }

    [PgFact]
    public async Task Approval_limit_is_enforced()
    {
        var co = await fx.NewCompanyAsync(requireApproval: true);
        var role = await co.Admin.PostAsync($"{co.Base}/roles", new { name = "Junior approver", approvalLimit = 5000m, permissions = new[] { "journal.view", "journal.approve" } });
        role.EnsureOk();
        await co.LoadAsync();
        var (junior, _) = await co.UserAsync("Junior approver");

        var small = (await co.CreateAsync(co.Admin, "2026-06-01", Capital(5000))).Body!["id"]!.GetValue<Guid>();
        var big = (await co.CreateAsync(co.Admin, "2026-06-01", Capital(5000.01m))).Body!["id"]!.GetValue<Guid>();
        (await co.Admin.PostAsync($"{co.Base}/journals/{small}/submit")).EnsureOk();
        (await co.Admin.PostAsync($"{co.Base}/journals/{big}/submit")).EnsureOk();

        (await junior.PostAsync($"{co.Base}/journals/{small}/approve")).EnsureOk();
        Assert.Equal(HttpStatusCode.Forbidden, (await junior.PostAsync($"{co.Base}/journals/{big}/approve")).Status);
    }

    [PgFact]
    public async Task Rejected_journal_returns_to_draft_with_reason()
    {
        var co = await fx.NewCompanyAsync(requireApproval: true);
        var id = (await co.CreateAsync(co.Admin, "2026-06-01", Capital(10))).Body!["id"]!.GetValue<Guid>();
        (await co.Admin.PostAsync($"{co.Base}/journals/{id}/submit")).EnsureOk();
        var (checker, _) = await co.UserAsync("Approver");
        var r = await checker.PostAsync($"{co.Base}/journals/{id}/reject", new { reason = "Wrong account" });
        r.EnsureOk();
        Assert.Equal("Draft", r.Body!["status"]!.GetValue<string>());
        Assert.Equal("Wrong account", r.Body!["rejectionReason"]!.GetValue<string>());
    }

    [PgFact]
    public async Task Idempotency_key_prevents_duplicate_journals()
    {
        var co = await fx.NewCompanyAsync();
        var key = Guid.NewGuid().ToString();
        var tasks = Enumerable.Range(0, 5).Select(_ => co.CreateAsync(co.Admin, "2026-06-01", Capital(250), key)).ToArray();
        var results = await Task.WhenAll(tasks);
        Assert.All(results, r => Assert.True(r.Status is HttpStatusCode.Created or HttpStatusCode.OK, r.Body?.ToJsonString()));
        Assert.Single(results.Select(r => r.Body!["id"]!.GetValue<Guid>()).Distinct());
        var list = await co.Admin.GetAsync($"{co.Base}/journals");
        Assert.Equal(1, list.Body!["total"]!.GetValue<int>());
    }

    [PgFact]
    public async Task Concurrent_posting_posts_once()
    {
        var co = await fx.NewCompanyAsync(requireApproval: false);
        var id = (await co.CreateAsync(co.Admin, "2026-06-01", Capital(99))).Body!["id"]!.GetValue<Guid>();
        var results = await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => co.Admin.PostAsync($"{co.Base}/journals/{id}/post")));
        Assert.All(results, r => r.EnsureOk());
        Assert.Single(results.Select(r => r.Body!["number"]!.GetValue<string>()).Distinct());
        var tb = await co.Admin.GetAsync($"{co.Base}/reports/trial-balance?from=2026-04-01&to=2027-03-31");
        Assert.Equal(99m, tb.Body!["totalPeriodDebit"]!.GetValue<decimal>());
    }

    [PgFact]
    public async Task Document_numbers_are_sequential_and_unique_under_concurrency()
    {
        var co = await fx.NewCompanyAsync(requireApproval: false);
        var ids = new List<Guid>();
        for (var i = 0; i < 10; i++) ids.Add((await co.CreateAsync(co.Admin, "2026-06-01", Capital(i + 1))).Body!["id"]!.GetValue<Guid>());
        var posted = await Task.WhenAll(ids.Select(id => co.Admin.PostAsync($"{co.Base}/journals/{id}/post")));
        var numbers = posted.Select(p => p.Body!["number"]!.GetValue<string>()).Order().ToList();
        Assert.Equal(Enumerable.Range(1, 10).Select(n => $"JV/HO/2026-27/{n:000000}"), numbers);
    }

    [PgFact]
    public async Task Posted_journal_cannot_be_edited_or_cancelled()
    {
        var co = await fx.NewCompanyAsync(requireApproval: false);
        var j = await co.PostJournalAsync("2026-06-01", Capital(10));
        var id = j["id"]!.GetValue<Guid>();
        Assert.Equal("journal.not_editable", (await co.Admin.PutAsync($"{co.Base}/journals/{id}", co.JournalBody("2026-06-01", Capital(20)))).Code);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await co.Admin.PostAsync($"{co.Base}/journals/{id}/cancel")).Status);
    }

    [PgFact]
    public async Task Reversal_creates_offsetting_entry_and_is_idempotent()
    {
        var co = await fx.NewCompanyAsync(requireApproval: false);
        var j = await co.PostJournalAsync("2026-06-01", Capital(750));
        var id = j["id"]!.GetValue<Guid>();

        var r1 = await co.Admin.PostAsync($"{co.Base}/journals/{id}/reverse", new { reversalDate = "2026-06-15", reason = "Posted in error" });
        r1.EnsureOk();
        Assert.Equal("Reversal", r1.Body!["type"]!.GetValue<string>());
        Assert.Equal(id, r1.Body!["reversalOfId"]!.GetValue<Guid>());
        var r2 = await co.Admin.PostAsync($"{co.Base}/journals/{id}/reverse", new { reversalDate = "2026-06-15", reason = "again" });
        Assert.Equal(r1.Body!["id"]!.GetValue<Guid>(), r2.Body!["id"]!.GetValue<Guid>());

        var original = await co.Admin.GetAsync($"{co.Base}/journals/{id}");
        Assert.Equal("Reversed", original.Body!["status"]!.GetValue<string>());

        var ledger = await co.Admin.GetAsync($"{co.Base}/reports/ledger/{co.Accounts["1110"]}?from=2026-04-01&to=2027-03-31");
        Assert.Equal(0m, ledger.Body!["closingBalance"]!.GetValue<decimal>());
        Assert.Equal(2, ledger.Body!["entries"]!.AsArray().Count);

        var early = await co.PostJournalAsync("2026-07-01", Capital(5));
        var bad = await co.Admin.PostAsync($"{co.Base}/journals/{early["id"]}/reverse", new { reversalDate = "2026-06-30", reason = "x" });
        Assert.Equal("journal.reversal_date", bad.Code);
    }

    [PgFact]
    public async Task Closed_period_rejects_postings_until_reopened()
    {
        var co = await fx.NewCompanyAsync(requireApproval: false);
        var fy = (await co.Admin.GetAsync($"{co.Base}/financial-years")).Body!.AsArray()[0]!;
        var june = fy["periods"]!.AsArray().First(p => p!["name"]!.GetValue<string>() == "Jun 2026")!["id"]!.GetValue<Guid>();

        var id = (await co.CreateAsync(co.Admin, "2026-06-10", Capital(10))).Body!["id"]!.GetValue<Guid>();
        (await co.Admin.PostAsync($"{co.Base}/periods/{june}/close")).EnsureOk();
        Assert.Equal("period.closed", (await co.Admin.PostAsync($"{co.Base}/journals/{id}/post")).Code);

        (await co.Admin.PostAsync($"{co.Base}/periods/{june}/reopen")).EnsureOk();
        (await co.Admin.PostAsync($"{co.Base}/journals/{id}/post")).EnsureOk();

        // A year can only be closed when all its periods are closed.
        Assert.Equal("fy.open_periods", (await co.Admin.PostAsync($"{co.Base}/financial-years/{fy["id"]}/close")).Code);
    }

    [PgFact]
    public async Task Journal_outside_any_financial_year_is_rejected()
    {
        var co = await fx.NewCompanyAsync();
        Assert.Equal("period.missing", (await co.CreateAsync(co.Admin, "2030-01-01", Capital(10))).Code);
    }

    [PgFact]
    public async Task Database_rejects_direct_tampering_with_posted_entries()
    {
        var co = await fx.NewCompanyAsync(requireApproval: false);
        var j = await co.PostJournalAsync("2026-06-01", Capital(10));
        var id = j["id"]!.GetValue<Guid>();
        await using var conn = new NpgsqlConnection(fx.ConnectionString);
        await conn.OpenAsync();
        foreach (var sql in new[]
        {
            $"UPDATE journal_lines SET debit = 11 WHERE journal_id = '{id}' AND debit > 0",
            $"DELETE FROM journal_lines WHERE journal_id = '{id}'",
            $"UPDATE journals SET journal_date = '2026-06-02' WHERE id = '{id}'",
            $"DELETE FROM journals WHERE id = '{id}'",
            "DELETE FROM audit_logs",
            "UPDATE audit_logs SET action = 'x'",
        })
        {
            var ex = await Assert.ThrowsAsync<PostgresException>(() => new NpgsqlCommand(sql, conn).ExecuteNonQueryAsync());
            Assert.Contains("ledger_integrity", ex.MessageText);
        }
    }

    [PgFact]
    public async Task Posting_writes_audit_trail()
    {
        var co = await fx.NewCompanyAsync(requireApproval: false);
        var j = await co.PostJournalAsync("2026-06-01", Capital(10));
        var logs = await co.Admin.GetAsync($"{co.Base}/audit-logs?entityType=Journal&entityId={j["id"]}");
        var actions = logs.Body!["items"]!.AsArray().Select(a => a!["action"]!.GetValue<string>()).ToList();
        Assert.Contains("journal.created", actions);
        Assert.Contains("journal.posted", actions);
    }
}
