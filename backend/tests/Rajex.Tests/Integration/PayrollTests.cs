using System.Net;
using System.Text.Json.Nodes;
using Npgsql;

namespace Rajex.Tests.Integration;

// Rates below are arbitrary test configuration, not statutory values. June 2026 has 30 days.
[Collection("api")]
public class PayrollTests(ApiFixture fx)
{
    private static Guid Id(JsonNode n) => n["id"]!.GetValue<Guid>();
    private async Task NotifyAsync()
    {
        using var scope = Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.CreateScope(fx.Factory.Services);
        await Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions
            .GetRequiredService<Rajex.Infrastructure.Services.Notifications.NotificationProcessor>(scope.ServiceProvider).RunOnceAsync();
    }
    private static decimal D(JsonNode n, string p) => n[p]!.GetValue<decimal>();
    private static string S(JsonNode n, string p) => n[p]!.GetValue<string>();

    private sealed record Ctx(CompanyCtx Co, Api Preparer, Api Approver, Guid E1, Guid E2, Guid E3, Guid Blr, Guid Basic, Guid Advance, Guid Claim);

    private static async Task<Guid> EmployeeAsync(CompanyCtx co, Guid branch, string code, string joining)
    {
        var r = await co.Admin.PostAsync($"{co.Base}/employees", new { branchId = branch, code, name = $"Employee {code}", employmentType = "Permanent", dateOfJoining = joining });
        r.EnsureStatus(HttpStatusCode.Created);
        return Id(r.Body!);
    }

    private static object Comp(CompanyCtx co, string code, string kind, string calc, Guid[]? bases = null, object[]? rates = null) => new
    {
        code, name = code, kind, calculation = calc, prorate = true, roundToRupee = true, displayOrder = 0, isActive = true,
        expenseAccountId = kind is "Earning" or "EmployerContribution" ? co.Accounts["5300"] : (Guid?)null,
        payableAccountId = kind is "Deduction" or "EmployerContribution" ? co.Accounts["2150"] : (Guid?)null,
        baseComponentIds = bases, rates,
    };

    private static Task<ApiResult> Lock(CompanyCtx co, string month = "2026-06-01") => co.Admin.PostAsync($"{co.Base}/attendance/months/{month}/lock");

    /// <summary>
    /// E1 (head office): basic 30000, one day absent in June, a 5000 advance recovered at 2000 a month, a 1200 travel claim.
    /// E2 (Bengaluru): basic 15000, joined 16 June. E3: no salary structure. Fund 12% of basic from the employee and the employer.
    /// </summary>
    private async Task<Ctx> SetupAsync(bool lockJune = true)
    {
        var co = await fx.NewCompanyAsync(requireApproval: false);
        var (prep, _) = await co.UserAsync("Payroll");
        var (appr, _) = await co.UserAsync("Payroll approver");
        (await co.Admin.PutAsync($"{co.Base}/payroll-settings", new { salaryPayableAccountId = co.Accounts["2140"], employeeAdvanceAccountId = co.Accounts["1150"] })).EnsureOk();
        var blr = Id((await co.Admin.PostAsync($"{co.Base}/branches", new { code = "BLR", name = "Bengaluru" })).Body!);
        var e1 = await EmployeeAsync(co, co.HeadOffice, "E1", "2026-04-01");
        var e2 = await EmployeeAsync(co, blr, "E2", "2026-06-16");
        var e3 = await EmployeeAsync(co, co.HeadOffice, "E3", "2026-04-01");

        var basic = Id((await prep.PostAsync($"{co.Base}/pay-components", Comp(co, "BASIC", "Earning", "Fixed"))).Body!);
        var fund = Id((await prep.PostAsync($"{co.Base}/pay-components", Comp(co, "FUND", "Deduction", "PercentOfBase", [basic], [new { effectiveFrom = "2026-04-01", rate = 12 }]))).Body!);
        var efund = Id((await prep.PostAsync($"{co.Base}/pay-components", Comp(co, "EFUND", "EmployerContribution", "PercentOfBase", [basic], [new { effectiveFrom = "2026-04-01", rate = 12 }]))).Body!);
        foreach (var (e, amount) in new[] { (e1, 30000m), (e2, 15000m) })
            (await prep.PostAsync($"{co.Base}/employees/{e}/salary", new
            {
                effectiveFrom = "2026-06-01",
                lines = new object[] { new { componentId = basic, amount }, new { componentId = fund, amount = (decimal?)null }, new { componentId = efund, amount = (decimal?)null } },
            })).EnsureStatus(HttpStatusCode.Created);

        (await co.Admin.PostAsync($"{co.Base}/attendance", new { marks = new[] { new { employeeId = e1, date = "2026-06-02", status = "Absent" } } })).EnsureOk();

        var adv = await prep.PostAsync($"{co.Base}/employee-advances", new
        {
            employeeId = e1, advanceDate = "2026-05-20", amount = 5000m, paidFromAccountId = co.Accounts["1121"], monthlyRecovery = 2000m, recoverFrom = "2026-06-01",
        });
        adv.EnsureStatus(HttpStatusCode.Created);
        (await appr.PostAsync($"{co.Base}/employee-advances/{Id(adv.Body!)}/approve", new { })).EnsureOk();
        var claim = await prep.PostAsync($"{co.Base}/reimbursements", new
        {
            employeeId = e1, claimDate = "2026-06-20", description = "Client visit travel", amount = 1200m, expenseAccountId = co.Accounts["5800"],
        });
        claim.EnsureStatus(HttpStatusCode.Created);
        (await appr.PostAsync($"{co.Base}/reimbursements/{Id(claim.Body!)}/approve", new { })).EnsureOk();
        if (lockJune) (await Lock(co)).EnsureOk();
        return new(co, prep, appr, e1, e2, e3, blr, basic, Id(adv.Body!), Id(claim.Body!));
    }

    private static async Task<decimal> BalanceAsync(CompanyCtx co, string account)
    {
        var tb = (await co.Admin.GetAsync($"{co.Base}/reports/trial-balance?from=2026-04-01&to=2027-03-31")).Body!;
        Assert.True(tb["isBalanced"]!.GetValue<bool>());
        var row = tb["rows"]!.AsArray().FirstOrDefault(r => S(r!, "code") == account);
        return row is null ? 0 : D(row, "closingDebit") - D(row, "closingCredit");
    }

    private static JsonNode Slip(JsonNode run, Guid emp) => run["payslips"]!.AsArray().Single(p => p!["employeeId"]!.GetValue<Guid>() == emp)!;

    [PgFact]
    public async Task Payroll_is_calculated_approved_posted_paid_and_cancelled()
    {
        var c = await SetupAsync();
        var co = c.Co;
        var headers = new Dictionary<string, string> { ["Idempotency-Key"] = "run-june" };
        var created = await c.Preparer.PostAsync($"{co.Base}/payroll-runs", new { month = "2026-06-01" }, headers);
        created.EnsureStatus(HttpStatusCode.Created);
        var run = created.Body!;
        var id = Id(run);
        Assert.Equal("Draft", S(run, "status"));

        // E1: 29 of 30 days → basic 29000, fund 3480, advance 2000, claim 1200 → net 24720.
        var s1 = Slip(run, c.E1);
        Assert.Equal(29m, D(s1, "payableDays"));
        Assert.Equal(29000m, D(s1, "gross"));
        Assert.Equal(3480m, D(s1, "deductions"));
        Assert.Equal(2000m, D(s1, "advanceRecovery"));
        Assert.Equal(1200m, D(s1, "reimbursements"));
        Assert.Equal(24720m, D(s1, "net"));
        // E2: 15 days employed → 7500, fund 900 → 6600.
        var s2 = Slip(run, c.E2);
        Assert.Equal(7500m, D(s2, "gross"));
        Assert.Equal(6600m, D(s2, "net"));
        Assert.Equal(36500m, D(run, "gross"));
        Assert.Equal(31320m, D(run, "net"));
        Assert.Equal(4380m, D(run, "employerContributions"));
        Assert.Equal("E3", S(Assert.Single(run["skipped"]!.AsArray())!, "code"));

        // Retried request replays; a second run for the month is refused.
        var replay = await c.Preparer.PostAsync($"{co.Base}/payroll-runs", new { month = "2026-06-01" }, headers);
        Assert.Equal(HttpStatusCode.OK, replay.Status);
        Assert.Equal(id, Id(replay.Body!));
        Assert.Equal(HttpStatusCode.Conflict, (await c.Preparer.PostAsync($"{co.Base}/payroll-runs", new { month = "2026-06-01" })).Status);

        Assert.Equal("payroll.state", (await c.Approver.PostAsync($"{co.Base}/payroll-runs/{id}/approve")).Code);
        (await c.Preparer.PostAsync($"{co.Base}/payroll-runs/{id}/submit")).EnsureOk();
        Assert.Equal(HttpStatusCode.Forbidden, (await c.Preparer.PostAsync($"{co.Base}/payroll-runs/{id}/approve")).Status);
        await NotifyAsync();
        var request = (await c.Approver.GetAsync($"{co.Base}/notifications")).Body!["page"]!["items"]!.AsArray()
            .Single(n => n!["event"]!.GetValue<string>() == "payroll.submitted")!;
        Assert.Equal("Payroll Jun 2026 awaits your approval", S(request, "title"));
        Assert.Equal($"payroll/{id}", S(request, "link"));
        var approved = await c.Approver.PostAsync($"{co.Base}/payroll-runs/{id}/approve");
        approved.EnsureOk();
        await NotifyAsync();
        Assert.Contains((await c.Preparer.GetAsync($"{co.Base}/notifications")).Body!["page"]!["items"]!.AsArray(),
            n => S(n!, "title").StartsWith("Payroll Jun 2026 was approved and posted"));
        Assert.Equal("Approved", S(approved.Body!, "status"));
        Assert.Equal(2, approved.Body!["journalIds"]!.AsArray().Count); // one per branch
        // Approving again changes nothing.
        Assert.Equal(2, (await c.Approver.PostAsync($"{co.Base}/payroll-runs/{id}/approve")).Body!["journalIds"]!.AsArray().Count);

        Assert.Equal(40880m, await BalanceAsync(co, "5300"));   // gross 36500 + employer fund 4380
        Assert.Equal(1200m, await BalanceAsync(co, "5800"));
        Assert.Equal(-8760m, await BalanceAsync(co, "2150"));   // fund, both shares
        Assert.Equal(-31320m, await BalanceAsync(co, "2140"));
        Assert.Equal(3000m, await BalanceAsync(co, "1150"));    // 5000 advanced, 2000 recovered

        // Locked inputs cannot be pulled from under an existing payroll.
        Assert.Equal("attendance.payroll_exists", (await co.Admin.PostAsync($"{co.Base}/attendance/months/2026-06-01/unlock", new { reason = "Fix" })).Code);
        var rev = (await c.Preparer.GetAsync($"{co.Base}/employees/{c.E1}/salary")).Body!.AsArray()[0]!;
        Assert.Equal("salary.in_use", (await c.Preparer.DeleteAsync($"{co.Base}/employees/{c.E1}/salary/{Id(rev)}")).Code);

        var adv = (await c.Preparer.GetAsync($"{co.Base}/employee-advances/{c.Advance}")).Body!;
        Assert.Equal(2000m, D(adv, "recovered"));
        Assert.Equal(3000m, D(adv, "outstanding"));

        // Payslip: the approver has no hr.personal, so no identifiers.
        var slip = (await c.Approver.GetAsync($"{co.Base}/payroll-runs/{id}/payslips/{c.E1}")).Body!;
        Assert.Equal(24720m, D(slip, "net"));
        Assert.Null(slip["pan"]);
        var slipPdf = await c.Approver.GetAsync($"{co.Base}/payroll-runs/{id}/payslips/{c.E1}/pdf");
        slipPdf.EnsureOk();
        Assert.Equal("application/pdf", slipPdf.Raw.Content.Headers.ContentType!.MediaType);
        Assert.Equal("payslip_E1_202606.pdf", slipPdf.Raw.Content.Headers.ContentDisposition!.FileNameStar ?? slipPdf.Raw.Content.Headers.ContentDisposition.FileName);
        Assert.StartsWith("%PDF-", System.Text.Encoding.ASCII.GetString(await slipPdf.Raw.Content.ReadAsByteArrayAsync(), 0, 5));
        Assert.Equal(["BASIC", "FUND", "EFUND", "ADV", "REIMB"], slip["lines"]!.AsArray().Select(l => S(l!, "code")));

        // Payment.
        var payBody = new { paymentDate = "2026-06-30", paidFromAccountId = co.Accounts["1121"], reference = "NEFT batch 1" };
        Assert.Equal("payment.date", (await c.Preparer.PostAsync($"{co.Base}/payroll-runs/{id}/payments", new { paymentDate = "2026-06-29", paidFromAccountId = co.Accounts["1121"] })).Code);
        var payKey = new Dictionary<string, string> { ["Idempotency-Key"] = "pay-june" };
        var paid = await c.Preparer.PostAsync($"{co.Base}/payroll-runs/{id}/payments", payBody, payKey);
        paid.EnsureStatus(HttpStatusCode.Created);
        Assert.Equal(31320m, D(paid.Body!, "amount"));
        Assert.Equal(2, paid.Body!["journalIds"]!.AsArray().Count);
        Assert.Equal(HttpStatusCode.OK, (await c.Preparer.PostAsync($"{co.Base}/payroll-runs/{id}/payments", payBody, payKey)).Status);
        Assert.Equal(0m, await BalanceAsync(co, "2140"));
        Assert.Equal("payment.nothing", (await c.Preparer.PostAsync($"{co.Base}/payroll-runs/{id}/payments", payBody)).Code);
        Assert.Equal("2026-06-30", S((await c.Approver.GetAsync($"{co.Base}/payroll-runs/{id}/payslips/{c.E1}")).Body!, "paidOn"));
        var history = (await c.Preparer.GetAsync($"{co.Base}/employees/{c.E1}/payslips")).Body!.AsArray();
        Assert.True(Assert.Single(history)!["paid"]!.GetValue<bool>());

        // An approved, paid payroll must have its payments cancelled first.
        Assert.Equal("payroll.paid", (await c.Approver.PostAsync($"{co.Base}/payroll-runs/{id}/cancel", new { reason = "Wrong month" })).Code);
        (await c.Approver.PostAsync($"{co.Base}/salary-payments/{Id(paid.Body!)}/cancel", new { reason = "Bank rejected batch" })).EnsureOk();
        Assert.Equal(-31320m, await BalanceAsync(co, "2140"));
        Assert.Equal(HttpStatusCode.Forbidden, (await c.Preparer.PostAsync($"{co.Base}/payroll-runs/{id}/cancel", new { reason = "Redo" })).Status);
        (await c.Approver.PostAsync($"{co.Base}/payroll-runs/{id}/cancel", new { reason = "Redo" })).EnsureOk();
        foreach (var acct in new[] { "5300", "5800", "2150", "2140" }) Assert.Equal(0m, await BalanceAsync(co, acct));
        Assert.Equal(5000m, await BalanceAsync(co, "1150"));

        // The claim and the advance are free again for a new run.
        Assert.Null((await c.Preparer.GetAsync($"{co.Base}/reimbursements?employeeId={c.E1}")).Body!.AsArray()[0]!["payrollRunId"]);
        Assert.Equal(5000m, D((await c.Preparer.GetAsync($"{co.Base}/employee-advances/{c.Advance}")).Body!, "outstanding"));
        var again = await c.Preparer.PostAsync($"{co.Base}/payroll-runs", new { month = "2026-06-01" });
        again.EnsureStatus(HttpStatusCode.Created);
        Assert.Equal(24720m, D(Slip(again.Body!, c.E1), "net"));
    }

    [PgFact]
    public async Task Payroll_needs_settings_locked_attendance_and_a_company_wide_user()
    {
        var c = await SetupAsync(lockJune: false);
        var co = c.Co;
        Assert.Equal("payroll.attendance", (await c.Preparer.PostAsync($"{co.Base}/payroll-runs", new { month = "2026-06-01" })).Code);

        var email = $"p{Guid.NewGuid():N}@test.rajex";
        (await co.Admin.PostAsync($"{co.Base}/users", new { email, fullName = "Branch payroll", initialPassword = ApiFixture.UserPassword,
            roles = new[] { new { roleId = co.Roles["Payroll"], branchId = (Guid?)c.Blr } } })).EnsureOk();
        var scoped = await fx.LoginAsync(email, ApiFixture.UserPassword);
        Assert.Equal(HttpStatusCode.Forbidden, (await scoped.PostAsync($"{co.Base}/payroll-runs", new { month = "2026-06-01" })).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await scoped.GetAsync($"{co.Base}/payroll-runs")).Status);

        var fresh = await fx.NewCompanyAsync(requireApproval: false);
        Assert.Equal("payroll.settings", (await fresh.Admin.PostAsync($"{fresh.Base}/payroll-runs", new { month = "2026-06-01" })).Code);
        Assert.Equal("payroll.payable_account", (await fresh.Admin.PutAsync($"{fresh.Base}/payroll-settings",
            new { salaryPayableAccountId = fresh.Accounts["2110"], employeeAdvanceAccountId = fresh.Accounts["1150"] })).Code);

        // Scoped users still see their own branch's payslips once payroll is approved.
        (await Lock(co)).EnsureOk();
        var run = Id((await c.Preparer.PostAsync($"{co.Base}/payroll-runs", new { month = "2026-06-01" })).Body!);
        (await c.Preparer.PostAsync($"{co.Base}/payroll-runs/{run}/submit")).EnsureOk();
        (await c.Approver.PostAsync($"{co.Base}/payroll-runs/{run}/approve")).EnsureOk();
        (await scoped.GetAsync($"{co.Base}/payroll-runs/{run}/payslips/{c.E2}")).EnsureOk();
        Assert.Equal(HttpStatusCode.NotFound, (await scoped.GetAsync($"{co.Base}/payroll-runs/{run}/payslips/{c.E1}")).Status);
        // The PDF follows the same branch rule as the payslip screen.
        (await scoped.GetAsync($"{co.Base}/payroll-runs/{run}/payslips/{c.E2}/pdf")).EnsureOk();
        Assert.Equal(HttpStatusCode.NotFound, (await scoped.GetAsync($"{co.Base}/payroll-runs/{run}/payslips/{c.E1}/pdf")).Status);
    }

    [PgFact]
    public async Task Advances_and_claims_need_a_second_person_and_recovery_spans_months()
    {
        var c = await SetupAsync(lockJune: false);
        var co = c.Co;
        var bad = await c.Preparer.PostAsync($"{co.Base}/employee-advances", new
        {
            employeeId = c.E1, advanceDate = "2026-06-01", amount = 1000m, paidFromAccountId = co.Accounts["1121"], monthlyRecovery = 2000m, recoverFrom = "2026-06-01",
        });
        Assert.Equal("advance.recovery", bad.Code);
        var own = await c.Approver.PostAsync($"{co.Base}/reimbursements", new
        {
            employeeId = c.E1, claimDate = "2026-06-21", description = "Books", amount = 300m, expenseAccountId = co.Accounts["5800"],
        });
        Assert.Equal(HttpStatusCode.Forbidden, own.Status); // the approver role cannot record claims
        var claim = Id((await co.Admin.PostAsync($"{co.Base}/reimbursements", new
        {
            employeeId = c.E1, claimDate = "2026-07-05", description = "Books", amount = 300m, expenseAccountId = co.Accounts["5800"],
        })).Body!);
        Assert.Equal("reimbursement.self_approval", (await co.Admin.PostAsync($"{co.Base}/reimbursements/{claim}/approve", new { })).Code);
        (await c.Approver.PostAsync($"{co.Base}/reimbursements/{claim}/approve", new { })).EnsureOk();

        // June: 2000 recovered; the July claim is not yet due.
        (await Lock(co)).EnsureOk();
        var june = await c.Preparer.PostAsync($"{co.Base}/payroll-runs", new { month = "2026-06-01" });
        var juneId = Id(june.Body!);
        Assert.Equal(1200m, D(Slip(june.Body!, c.E1), "reimbursements"));
        Assert.Equal("advance.recovered", (await c.Approver.PostAsync($"{co.Base}/employee-advances/{c.Advance}/cancel", new { reason = "Mistake" })).Code);
        (await c.Preparer.PostAsync($"{co.Base}/payroll-runs/{juneId}/submit")).EnsureOk();
        Assert.Equal("Draft", S((await c.Approver.PostAsync($"{co.Base}/payroll-runs/{juneId}/reject", new { reason = "Check the claim" })).Body!, "status"));
        (await c.Preparer.PostAsync($"{co.Base}/payroll-runs/{juneId}/recalculate")).EnsureOk();
        (await c.Preparer.PostAsync($"{co.Base}/payroll-runs/{juneId}/submit")).EnsureOk();
        (await c.Approver.PostAsync($"{co.Base}/payroll-runs/{juneId}/approve")).EnsureOk();

        // July: another 2000 and the July claim; August: the last 1000.
        (await Lock(co, "2026-07-01")).EnsureOk();
        var july = await c.Preparer.PostAsync($"{co.Base}/payroll-runs", new { month = "2026-07-01" });
        Assert.Equal(2000m, D(Slip(july.Body!, c.E1), "advanceRecovery"));
        Assert.Equal(300m, D(Slip(july.Body!, c.E1), "reimbursements"));
        (await c.Preparer.PostAsync($"{co.Base}/payroll-runs/{Id(july.Body!)}/submit")).EnsureOk();
        (await c.Approver.PostAsync($"{co.Base}/payroll-runs/{Id(july.Body!)}/approve")).EnsureOk();
        (await Lock(co, "2026-08-01")).EnsureOk();
        var aug = await c.Preparer.PostAsync($"{co.Base}/payroll-runs", new { month = "2026-08-01" });
        Assert.Equal(1000m, D(Slip(aug.Body!, c.E1), "advanceRecovery"));
        Assert.Equal(0m, D(Slip(aug.Body!, c.E1), "reimbursements"));

        var summary = (await c.Approver.GetAsync($"{co.Base}/reports/payroll-summary?from=2026-06-01&to=2026-08-01")).Body!;
        Assert.Equal(2, summary["runs"]!.GetValue<int>());  // August is still a draft
        Assert.Equal(4000m, D(summary, "advanceRecovery"));
        Assert.Equal(1500m, D(summary, "reimbursements"));
        Assert.Contains(summary["rows"]!.AsArray(), r => S(r!, "code") == "FUND" && S(r!, "month") == "2026-07-01");
    }

    [PgFact]
    public async Task Deductions_above_earnings_stop_the_run_and_payslip_lines_are_protected()
    {
        var c = await SetupAsync(lockJune: false);
        var co = c.Co;
        var loan = Id((await c.Preparer.PostAsync($"{co.Base}/pay-components", Comp(co, "LOAN", "Deduction", "Fixed"))).Body!);
        Assert.Equal("salary.duplicate", (await c.Preparer.PostAsync($"{co.Base}/employees/{c.E2}/salary", new
        {
            effectiveFrom = "2026-06-01",
            lines = new object[] { new { componentId = c.Basic, amount = 1000m }, new { componentId = loan, amount = 5000m } },
        })).Code); // a revision already exists for June; replace it
        var rev = (await c.Preparer.GetAsync($"{co.Base}/employees/{c.E2}/salary")).Body!.AsArray()[0]!;
        Assert.Equal(HttpStatusCode.NoContent, (await c.Preparer.DeleteAsync($"{co.Base}/employees/{c.E2}/salary/{Id(rev)}")).Status);
        (await c.Preparer.PostAsync($"{co.Base}/employees/{c.E2}/salary", new
        {
            effectiveFrom = "2026-06-01",
            lines = new object[] { new { componentId = c.Basic, amount = 1000m }, new { componentId = loan, amount = 5000m } },
        })).EnsureStatus(HttpStatusCode.Created);
        (await Lock(co)).EnsureOk();
        var r = await c.Preparer.PostAsync($"{co.Base}/payroll-runs", new { month = "2026-06-01" });
        Assert.Equal("payroll.calculation", r.Code);
        Assert.Contains("E2", r.Body!.ToJsonString());

        // Fix the structure, run, submit, then try to tamper with the frozen lines.
        rev = (await c.Preparer.GetAsync($"{co.Base}/employees/{c.E2}/salary")).Body!.AsArray()[0]!;
        (await c.Preparer.DeleteAsync($"{co.Base}/employees/{c.E2}/salary/{Id(rev)}")).EnsureStatus(HttpStatusCode.NoContent);
        (await c.Preparer.PostAsync($"{co.Base}/employees/{c.E2}/salary", new
        {
            effectiveFrom = "2026-06-01", lines = new object[] { new { componentId = c.Basic, amount = 1000m } },
        })).EnsureStatus(HttpStatusCode.Created);
        var run = Id((await c.Preparer.PostAsync($"{co.Base}/payroll-runs", new { month = "2026-06-01" })).Body!);
        (await c.Preparer.PostAsync($"{co.Base}/payroll-runs/{run}/submit")).EnsureOk();
        await using var conn = new NpgsqlConnection(fx.ConnectionString);
        await conn.OpenAsync();
        foreach (var sql in new[]
        {
            $"UPDATE payslip_lines SET amount = 1 WHERE payslip_id IN (SELECT id FROM payslips WHERE payroll_run_id = '{run}')",
            $"DELETE FROM payslip_lines WHERE payslip_id IN (SELECT id FROM payslips WHERE payroll_run_id = '{run}')",
        })
        {
            var ex = await Assert.ThrowsAsync<PostgresException>(() => new NpgsqlCommand(sql, conn).ExecuteNonQueryAsync());
            Assert.Contains("ledger_integrity", ex.MessageText);
        }
    }
}
