using System.Net;
using System.Text.Json.Nodes;
using Npgsql;

namespace Rajex.Tests.Integration;

[Collection("api")]
public class BudgetTests(ApiFixture fx)
{
    private static Guid Id(JsonNode n) => n["id"]!.GetValue<Guid>();
    private static decimal D(JsonNode n, string p) => n[p]!.GetValue<decimal>();
    private static string S(JsonNode n, string p) => n[p]!.GetValue<string>();

    private static async Task<Guid> YearAsync(CompanyCtx co) =>
        Id((await co.Admin.GetAsync($"{co.Base}/financial-years")).Body!.AsArray().First(f => S(f!, "code") == "2026-27")!);

    private static object L(CompanyCtx co, string account, string month, decimal amount) => new { accountId = co.Accounts[account], month, amount };

    /// <summary>Income 4100: 10,000 a month April–June; expense 5400: 4,000 in April.</summary>
    private static object[] Plan(CompanyCtx co) =>
    [
        L(co, "4100", "2026-04-01", 10000), L(co, "4100", "2026-05-01", 10000), L(co, "4100", "2026-06-01", 10000), L(co, "5400", "2026-04-01", 4000),
    ];

    private static async Task<JsonNode> ApprovedAsync(CompanyCtx co, Api maker, Api checker, Guid fy, Guid? branchId, object[] lines)
    {
        var c = await maker.PostAsync($"{co.Base}/budgets", new { financialYearId = fy, branchId, name = "Plan", lines });
        c.EnsureStatus(HttpStatusCode.Created);
        var id = c.Body!["summary"]!["id"]!.GetValue<Guid>();
        (await maker.PostAsync($"{co.Base}/budgets/{id}/submit")).EnsureOk();
        var a = await checker.PostAsync($"{co.Base}/budgets/{id}/approve");
        a.EnsureOk();
        return a.Body!;
    }

    [PgFact]
    public async Task Budget_is_prepared_by_one_user_and_approved_by_another_then_revised()
    {
        var co = await fx.NewCompanyAsync(requireApproval: false);
        var fy = await YearAsync(co);
        var (acct, _) = await co.UserAsync("Accountant");
        var (appr, _) = await co.UserAsync("Approver");

        var c = await acct.PostAsync($"{co.Base}/budgets", new { financialYearId = fy, name = "Operating plan", lines = Plan(co) });
        c.EnsureStatus(HttpStatusCode.Created);
        var v = c.Body!;
        var id = v["summary"]!["id"]!.GetValue<Guid>();
        Assert.Equal("Draft", S(v["summary"]!, "status"));
        Assert.Equal(30000m, D(v["summary"]!, "income"));
        Assert.Equal(4000m, D(v["summary"]!, "expenses"));
        Assert.Equal(12, v["months"]!.AsArray().Count);
        Assert.Equal(30000m, D(v["rows"]![0]!, "total"));

        // Only one budget being prepared per year and scope.
        Assert.Equal("budget.open", (await acct.PostAsync($"{co.Base}/budgets", new { financialYearId = fy, name = "Second", lines = Plan(co) })).Code);

        // Edit the draft, submit, and the preparer cannot approve (no right), nor can someone who submitted.
        var upd = await acct.PutAsync($"{co.Base}/budgets/{id}", new { name = "Operating plan", lines = Plan(co).Append(L(co, "5300", "2026-05-01", 6000)).ToArray() });
        upd.EnsureOk();
        Assert.Equal(10000m, D(upd.Body!["summary"]!, "expenses"));
        (await acct.PostAsync($"{co.Base}/budgets/{id}/submit")).EnsureOk();
        Assert.Equal(HttpStatusCode.Forbidden, (await acct.PostAsync($"{co.Base}/budgets/{id}/approve")).Status);
        Assert.Equal("budget.not_editable", (await acct.PutAsync($"{co.Base}/budgets/{id}", new { name = "x", lines = Plan(co) })).Code);

        // Returned with a reason, resubmitted and approved by the second user.
        Assert.Equal("validation", (await appr.PostAsync($"{co.Base}/budgets/{id}/reject", new { reason = "" })).Code);
        var ret = await appr.PostAsync($"{co.Base}/budgets/{id}/reject", new { reason = "Check salaries" });
        ret.EnsureOk();
        Assert.Equal("Draft", S(ret.Body!["summary"]!, "status"));
        Assert.Equal("Check salaries", S(ret.Body!["summary"]!, "rejectionReason"));
        (await acct.PostAsync($"{co.Base}/budgets/{id}/submit")).EnsureOk();
        var ok = await appr.PostAsync($"{co.Base}/budgets/{id}/approve");
        ok.EnsureOk();
        Assert.Equal("Approved", S(ok.Body!["summary"]!, "status"));
        (await appr.PostAsync($"{co.Base}/budgets/{id}/approve")).EnsureOk(); // a repeated approval is harmless

        // A new budget for the same scope is refused; a revision is the way to change it.
        Assert.Equal("budget.exists", (await acct.PostAsync($"{co.Base}/budgets", new { financialYearId = fy, name = "Again", lines = Plan(co) })).Code);
        Assert.Equal("budget.not_editable", (await acct.PutAsync($"{co.Base}/budgets/{id}", new { name = "x", lines = Plan(co) })).Code);
        Assert.Equal("budget.not_editable", (await acct.DeleteAsync($"{co.Base}/budgets/{id}")).Code);
        var rev = await acct.PostAsync($"{co.Base}/budgets/{id}/revise");
        rev.EnsureOk();
        var revId = rev.Body!["summary"]!["id"]!.GetValue<Guid>();
        Assert.Equal(2, rev.Body!["summary"]!["revision"]!.GetValue<int>());
        Assert.Equal(id, rev.Body!["summary"]!["supersedesId"]!.GetValue<Guid>());
        Assert.Equal(10000m, D(rev.Body!["summary"]!, "expenses"));
        Assert.Equal("budget.open", (await acct.PostAsync($"{co.Base}/budgets/{id}/revise")).Code);
        (await acct.PutAsync($"{co.Base}/budgets/{revId}", new { name = "Operating plan", lines = Plan(co) })).EnsureOk();
        (await acct.PostAsync($"{co.Base}/budgets/{revId}/submit")).EnsureOk();
        (await appr.PostAsync($"{co.Base}/budgets/{revId}/approve")).EnsureOk();

        var list = (await acct.GetAsync($"{co.Base}/budgets?financialYearId={fy}")).Body!.AsArray();
        Assert.Equal("Approved", S(list.First(b => Id(b!) == revId)!, "status"));
        Assert.Equal("Superseded", S(list.First(b => Id(b!) == id)!, "status"));
        Assert.Equal("budget.state", (await acct.PostAsync($"{co.Base}/budgets/{id}/revise")).Code);

        // The database refuses changes to approved and superseded budgets even outside the application.
        await using var conn = new NpgsqlConnection(fx.ConnectionString);
        await conn.OpenAsync();
        foreach (var sql in new[]
        {
            $"UPDATE budget_lines SET amount = 1 WHERE budget_id = '{revId}'",
            $"INSERT INTO budget_lines (id, budget_id, account_id, month, amount) VALUES ('{Guid.NewGuid()}', '{id}', '{co.Accounts["5800"]}', '2026-07-01', 5)",
            $"UPDATE budgets SET status = 'Approved' WHERE id = '{id}'",
            $"UPDATE budgets SET revision = 9 WHERE id = '{revId}'",
            $"DELETE FROM budgets WHERE id = '{revId}'",
        })
        {
            var ex = await Assert.ThrowsAsync<PostgresException>(() => new NpgsqlCommand(sql, conn).ExecuteNonQueryAsync());
            Assert.Contains("ledger_integrity", ex.MessageText);
        }
    }

    [PgFact]
    public async Task Self_approval_and_invalid_amounts_are_refused()
    {
        var co = await fx.NewCompanyAsync(requireApproval: false);
        var fy = await YearAsync(co);
        async Task<string?> Bad(object line) =>
            (await co.Admin.PostAsync($"{co.Base}/budgets", new { financialYearId = fy, name = "Bad", lines = new[] { line } })).Code;
        Assert.Equal("budget.account", await Bad(L(co, "1121", "2026-04-01", 100)));          // bank is not income/expense
        Assert.Equal("budget.month", await Bad(L(co, "4100", "2027-04-01", 100)));            // next year
        Assert.Equal("budget.month", await Bad(L(co, "4100", "2026-04-15", 100)));            // not a month start
        Assert.Equal("budget.amount", await Bad(L(co, "4100", "2026-04-01", -1)));
        Assert.Equal("budget.amount", await Bad(L(co, "4100", "2026-04-01", 1.005m)));
        Assert.Equal("budget.name", (await co.Admin.PostAsync($"{co.Base}/budgets", new { financialYearId = fy, name = " ", lines = Plan(co) })).Code);
        Assert.Equal("budget.duplicate", (await co.Admin.PostAsync($"{co.Base}/budgets", new
        {
            financialYearId = fy, name = "Dup", lines = new[] { L(co, "4100", "2026-04-01", 1), L(co, "4100", "2026-04-01", 2) },
        })).Code);

        var empty = await co.Admin.PostAsync($"{co.Base}/budgets", new { financialYearId = fy, name = "Empty", lines = Array.Empty<object>() });
        empty.EnsureStatus(HttpStatusCode.Created);
        var eid = empty.Body!["summary"]!["id"]!.GetValue<Guid>();
        Assert.Equal("budget.empty", (await co.Admin.PostAsync($"{co.Base}/budgets/{eid}/submit")).Code);
        (await co.Admin.PutAsync($"{co.Base}/budgets/{eid}", new { name = "Plan", lines = Plan(co) })).EnsureOk();
        (await co.Admin.PostAsync($"{co.Base}/budgets/{eid}/submit")).EnsureOk();
        Assert.Equal(HttpStatusCode.Forbidden, (await co.Admin.PostAsync($"{co.Base}/budgets/{eid}/approve")).Status); // maker-checker
        var queue = (await co.Admin.GetAsync($"{co.Base}/reports/executive?from=2026-04-01&to=2026-06-30")).Body!["approvals"]!.AsArray();
        Assert.Equal(1, queue.First(a => S(a!, "kind") == "budgets")!["count"]!.GetValue<int>());

        // A branch-scoped user can budget only for their branch.
        var blr = Id((await co.Admin.PostAsync($"{co.Base}/branches", new { code = "BLR", name = "Bengaluru" })).Body!);
        var email = $"b{Guid.NewGuid():N}@test.rajex";
        (await co.Admin.PostAsync($"{co.Base}/users", new { email, fullName = "Branch accountant", initialPassword = ApiFixture.UserPassword,
            roles = new[] { new { roleId = co.Roles["Accountant"], branchId = (Guid?)blr } } })).EnsureOk();
        var branchUser = await fx.LoginAsync(email, ApiFixture.UserPassword);
        Assert.Equal(HttpStatusCode.Forbidden, (await branchUser.PostAsync($"{co.Base}/budgets", new { financialYearId = fy, name = "Co", lines = Plan(co) })).Status);
        (await branchUser.PostAsync($"{co.Base}/budgets", new { financialYearId = fy, branchId = blr, name = "BLR", lines = Plan(co) })).EnsureStatus(HttpStatusCode.Created);
        var seen = (await branchUser.GetAsync($"{co.Base}/budgets")).Body!.AsArray();
        Assert.Single(seen); // the company-wide draft is not visible to a branch user
        Assert.Equal(HttpStatusCode.NotFound, (await branchUser.GetAsync($"{co.Base}/budgets/{eid}")).Status);

        // Deleting a draft works.
        var del = (await co.Admin.GetAsync($"{co.Base}/budgets")).Body!.AsArray().First(b => S(b!, "name") == "BLR")!;
        Assert.Equal(HttpStatusCode.NoContent, (await co.Admin.DeleteAsync($"{co.Base}/budgets/{Id(del)}")).Status);
    }

    [PgFact]
    public async Task Budget_versus_actual_compares_with_the_ledger()
    {
        var co = await fx.NewCompanyAsync(requireApproval: false);
        var fy = await YearAsync(co);
        var (appr, _) = await co.UserAsync("Approver");
        await ApprovedAsync(co, co.Admin, appr, fy, null, Plan(co));
        var blr = Id((await co.Admin.PostAsync($"{co.Base}/branches", new { code = "BLR", name = "Bengaluru" })).Body!);
        await ApprovedAsync(co, co.Admin, appr, fy, blr, [L(co, "5400", "2026-04-01", 1500)]);

        await co.PostJournalAsync("2026-04-10", new("1121", 12000, 0), new("4100", 0, 12000));
        await co.PostJournalAsync("2026-04-20", new("5400", 5000, 0), new("1121", 0, 5000));
        await co.PostJournalAsync("2026-05-05", new("5800", 700, 0), new("1110", 0, 700));    // not budgeted
        await co.PostJournalAsync("2026-07-01", new("1121", 99000, 0), new("4100", 0, 99000)); // outside the months asked
        var r = (await co.Admin.GetAsync($"{co.Base}/reports/budget-vs-actual?financialYearId={fy}&from=2026-04-01&to=2026-06-01")).Body!;
        Assert.Equal("2026-06-30", S(r, "to"));
        Assert.Equal("The approved company-wide budget.", S(r, "basis"));
        var rows = r["rows"]!.AsArray();
        var inc = rows.First(x => S(x!, "code") == "4100")!;
        Assert.Equal(30000m, D(inc, "budget"));
        Assert.Equal(12000m, D(inc, "actual"));
        Assert.Equal(-18000m, D(inc, "variance"));
        Assert.Equal(-60.0m, D(inc, "variancePercent"));
        Assert.False(inc["favourable"]!.GetValue<bool>());
        var rent = rows.First(x => S(x!, "code") == "5400")!;
        Assert.Equal(1000m, D(rent, "variance"));
        Assert.False(rent["favourable"]!.GetValue<bool>());
        var other = rows.First(x => S(x!, "code") == "5800")!;
        Assert.Equal(0m, D(other, "budget"));
        Assert.Null(other["variancePercent"]);
        Assert.Equal(30000m - 4000, D(r, "netBudget"));
        Assert.Equal(12000m - 5700, D(r, "netActual"));
        var months = r["months"]!.AsArray();
        Assert.Equal(3, months.Count);
        Assert.Equal(12000m, D(months[0]!, "incomeActual"));
        Assert.Equal(700m, D(months[1]!, "expenseActual"));

        // Net actual equals the P&L for the same months.
        var pl = (await co.Admin.GetAsync($"{co.Base}/reports/profit-and-loss?from=2026-04-01&to=2026-06-30")).Body!;
        Assert.Equal(D(pl, "netProfit"), D(r, "netActual"));

        // One branch: that branch's budget and actuals only.
        var b = (await co.Admin.GetAsync($"{co.Base}/reports/budget-vs-actual?financialYearId={fy}&branchId={blr}")).Body!;
        Assert.Equal(1500m, D(b, "expenseBudget"));
        Assert.Equal(0m, D(b, "expenseActual"));
        Assert.Equal(12, b["months"]!.AsArray().Count);

        var csv = await co.Admin.Http.GetAsync($"{co.Base}/reports/budget-vs-actual?financialYearId={fy}&format=csv");
        Assert.Equal(HttpStatusCode.OK, csv.StatusCode);
        Assert.Contains("Net profit", await csv.Content.ReadAsStringAsync());

        Assert.Equal("budget.months", (await co.Admin.GetAsync($"{co.Base}/reports/budget-vs-actual?financialYearId={fy}&from=2026-03-01")).Code);
        var (sales, _) = await co.UserAsync("Sales"); // no budget rights
        Assert.Equal(HttpStatusCode.Forbidden, (await sales.GetAsync($"{co.Base}/reports/budget-vs-actual?financialYearId={fy}")).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await sales.GetAsync($"{co.Base}/budgets")).Status);

        // The dashboard shows the same comparison for whole months.
        var x = (await co.Admin.GetAsync($"{co.Base}/reports/executive?from=2026-04-01&to=2026-06-30")).Body!;
        Assert.Equal(D(r, "netBudget"), D(x["budget"]!, "netBudget"));
        Assert.Equal(D(r, "netActual"), D(x["budget"]!, "netActual"));
        var none = (await sales.GetAsync($"{co.Base}/reports/executive?from=2026-04-01&to=2026-06-30")).Body!;
        Assert.Null(none["budget"]);
    }
}
