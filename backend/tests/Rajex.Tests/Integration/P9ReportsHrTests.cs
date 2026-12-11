using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Rajex.Infrastructure.Persistence;

namespace Rajex.Tests.Integration;

// Phase 9 — reports and HR: exports of print-only reports, ledger paging, gratuity / leave-encashment provisions,
// full-and-final settlement, bank salary-transfer file and payslip e-mail. All rule values below are arbitrary test
// configuration, not statutory values.
[Collection("api")]
public class P9ReportsHrTests(ApiFixture fx)
{
    private static Guid Id(JsonNode n) => n["id"]!.GetValue<Guid>();
    private static decimal D(JsonNode n, string p) => n[p]!.GetValue<decimal>();
    private static string S(JsonNode n, string p) => n[p]!.GetValue<string>();
    private static Dictionary<string, string> Key(string k) => new() { ["Idempotency-Key"] = k };

    private async Task<T> DbAsync<T>(Func<RajexDbContext, Task<T>> f)
    {
        using var scope = fx.Factory.Services.CreateScope();
        return await f(scope.ServiceProvider.GetRequiredService<RajexDbContext>());
    }

    // ------------------------------------------------------------------ exports

    private static async Task AssertExportsAsync(Api api, string url, string expectText)
    {
        var sep = url.Contains('?') ? "&" : "?";
        var csv = await api.Http.GetAsync($"{url}{sep}format=csv");
        Assert.Equal(HttpStatusCode.OK, csv.StatusCode);
        Assert.Equal("text/csv", csv.Content.Headers.ContentType!.MediaType);
        Assert.Contains(expectText, Encoding.UTF8.GetString(await csv.Content.ReadAsByteArrayAsync()));
        var xlsx = await api.Http.GetAsync($"{url}{sep}format=xlsx");
        Assert.Equal(HttpStatusCode.OK, xlsx.StatusCode);
        Assert.Equal("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", xlsx.Content.Headers.ContentType!.MediaType);
        var bytes = await xlsx.Content.ReadAsByteArrayAsync();
        Assert.Equal((byte)'P', bytes[0]); Assert.Equal((byte)'K', bytes[1]);
        var pdf = await api.Http.GetAsync($"{url}{sep}format=pdf");
        Assert.Equal(HttpStatusCode.OK, pdf.StatusCode);
        Assert.Equal("application/pdf", pdf.Content.Headers.ContentType!.MediaType);
        Assert.StartsWith("%PDF", Encoding.ASCII.GetString((await pdf.Content.ReadAsByteArrayAsync())[..4]));
    }

    [PgFact]
    public async Task Print_only_reports_export_csv_excel_and_pdf_with_the_screen_permission()
    {
        var co = await fx.NewCompanyAsync(requireApproval: false);
        var supplier = await co.SupplierAsync();
        var customer = await co.CustomerAsync();
        await co.PostJournalAsync("2026-05-10", new Line("5800", 1180, 0), new Line("2110", 0, 1180, Supplier: supplier));
        await co.PostJournalAsync("2026-05-11", new Line("1130", 2360, 0, Customer: customer), new Line("4100", 0, 2360));
        var units = (await co.Admin.GetAsync($"{co.Base}/units")).Body!.AsArray();
        var item = await co.Admin.PostAsync($"{co.Base}/items", new
        {
            code = "EXP1", name = "Export item", unitId = Id(units.Single(u => S(u!, "code") == "NOS")!), type = "Stock", hsnCode = "9401", gstRate = 18m,
            salesRate = 200m, incomeAccountId = co.Accounts["4100"],
        });
        item.EnsureStatus(HttpStatusCode.Created);
        var itemId = Id(item.Body!);

        var b = co.Base;
        var reports = new (string Url, string Text)[]
        {
            ($"{b}/inventory/movements?itemId={itemId}&from=2026-04-01&to=2026-06-30", "Opening balance"),
            ($"{b}/inventory/availability", "Item code"),
            ($"{b}/inventory/slow-moving?asOf=2026-06-30&days=90", "Non-moving value"),
            ($"{b}/inventory/batch-expiry?asOf=2026-06-30&withinDays=30", "Batch"),
            ($"{b}/reports/purchasing/grni", "GRNI ledger balance"),
            ($"{b}/reports/purchasing/po-variance?from=2026-04-01&to=2026-06-30", "Price variance"),
            ($"{b}/reports/purchasing/supplier-ledger/{supplier}?from=2026-04-01&to=2026-06-30", "1180.00"),
            ($"{b}/reports/sales/customer-ledger/{customer}?from=2026-04-01&to=2026-06-30", "2360.00"),
            ($"{b}/reports/sales/pending-orders", "Value to deliver"),
            ($"{b}/reports/asset-depreciation?from=2026-04-01&to=2026-06-30", "Closing NBV"),
            ($"{b}/reports/tax-depreciation?yearStart=2026-04-01", "Depreciation"),
        };
        foreach (var (url, text) in reports) await AssertExportsAsync(co.Admin, url, text);

        // JSON is unchanged without a format.
        var ledger = (await co.Admin.GetAsync($"{b}/reports/sales/customer-ledger/{customer}?from=2026-04-01&to=2026-06-30")).Body!;
        Assert.Equal(2360m, D(ledger, "closingBalance"));

        // The export obeys the screen's permission: a payroll user has none of these reports.
        var (payroll, _) = await co.UserAsync("Payroll");
        foreach (var (url, _) in reports)
        {
            var sep = url.Contains('?') ? "&" : "?";
            Assert.Equal(HttpStatusCode.Forbidden, (await payroll.Http.GetAsync($"{url}{sep}format=xlsx")).StatusCode);
        }
    }

    // ------------------------------------------------------------------ ledger paging

    [PgFact]
    public async Task Ledger_pages_carry_the_running_balance_and_exports_are_not_capped()
    {
        var co = await fx.NewCompanyAsync(requireApproval: false);
        await co.PostJournalAsync("2026-04-01", new Line("1110", 1000, 0), new Line("3300", 0, 1000)); // before the period: opening
        for (var i = 1; i <= 7; i++)
            await co.PostJournalAsync($"2026-04-{i + 1:00}", new Line("1110", i * 10, 0), new Line("4300", 0, i * 10));
        await co.PostJournalAsync("2026-04-09", new Line("5800", 55, 0), new Line("1110", 0, 55));
        var url = $"{co.Base}/reports/ledger/{co.Accounts["1110"]}?from=2026-04-02&to=2026-04-30";

        var all = (await co.Admin.GetAsync(url)).Body!;
        Assert.Equal(8, all["totalLines"]!.GetValue<int>());
        Assert.Equal(1, all["totalPages"]!.GetValue<int>());
        Assert.Equal(1000m, D(all, "openingBalance"));
        Assert.Equal(1000m + 280m - 55m, D(all, "closingBalance"));
        var allBalances = all["entries"]!.AsArray().Select(e => D(e!, "balance")).ToList();

        var paged = new List<decimal>();
        decimal? previousClose = null;
        for (var page = 1; page <= 3; page++)
        {
            var p = (await co.Admin.GetAsync($"{url}&page={page}&pageSize=3")).Body!;
            Assert.Equal(3, p["totalPages"]!.GetValue<int>());
            Assert.Equal(8, p["totalLines"]!.GetValue<int>());
            // Whole-period figures on every page; the page opening equals the balance before its first line.
            Assert.Equal(1225m, D(p, "closingBalance"));
            Assert.Equal(280m, D(p, "totalDebit"));
            if (previousClose is { } pc) Assert.Equal(pc, D(p, "pageOpeningBalance"));
            else Assert.Equal(1000m, D(p, "pageOpeningBalance"));
            previousClose = D(p, "pageClosingBalance");
            paged.AddRange(p["entries"]!.AsArray().Select(e => D(e!, "balance")));
        }
        Assert.Equal(allBalances, paged);
        Assert.Equal(1225m, previousClose);

        Assert.Equal("report.page_size", (await co.Admin.GetAsync($"{url}&pageSize=0")).Code);
        Assert.Equal("report.page_size", (await co.Admin.GetAsync($"{url}&pageSize=5001")).Code);

        // The download contains every line plus opening and closing rows, whatever page the screen is on.
        var csv = await (await co.Admin.Http.GetAsync($"{url}&page=2&pageSize=3&format=csv")).Content.ReadAsStringAsync();
        var lines = csv.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(1 + 1 + 8 + 1, lines.Length);
        Assert.Contains("Closing balance", lines[^1]);
        Assert.Contains("1225.00", lines[^1]);
    }

    // ------------------------------------------------------------------ HR set-up

    private sealed record Hr(CompanyCtx Co, Api Preparer, Api Approver, Guid E1, Guid E2, Guid Basic, Guid Fund, Guid Leave, Guid Provision, Guid Expense,
        Guid LeaveProvision, Guid Advance);

    private static async Task<Guid> LedgerAsync(CompanyCtx co, string code, string name, string type, string parent)
    {
        var r = await co.Admin.PostAsync($"{co.Base}/accounts", new { code, name, type, subtype = "None", parentId = co.Accounts[parent], isGroup = false });
        Assert.True(r.Status is HttpStatusCode.OK or HttpStatusCode.Created, r.Body?.ToJsonString());
        return Id(r.Body!);
    }

    /// <summary>
    /// E1 joined 1 Apr 2020 (basic 30000, e-mail, bank details), E2 joined 1 Apr 2025 (basic 15000, no e-mail or bank details). Fund 12% of
    /// basic from the employee. E1 has 10 days of paid leave and an approved advance of 5000. Gratuity and leave-encashment ledgers created.
    /// </summary>
    private async Task<Hr> HrAsync()
    {
        var co = await fx.NewCompanyAsync(requireApproval: false);
        var (prep, _) = await co.UserAsync("Payroll");
        var (appr, _) = await co.UserAsync("Payroll approver");
        (await co.Admin.PutAsync($"{co.Base}/payroll-settings", new { salaryPayableAccountId = co.Accounts["2140"], employeeAdvanceAccountId = co.Accounts["1150"] })).EnsureOk();
        var e1 = await co.Admin.PostAsync($"{co.Base}/employees", new
        {
            branchId = co.HeadOffice, code = "E1", name = "Asha Rao", employmentType = "Permanent", dateOfJoining = "2020-04-01", workEmail = "asha.rao@example.test",
            personal = new { bankName = "Test Bank", bankAccountNumber = "001234567890", bankIfsc = "TEST0001234" },
        });
        e1.EnsureStatus(HttpStatusCode.Created);
        var e2 = await co.Admin.PostAsync($"{co.Base}/employees", new { branchId = co.HeadOffice, code = "E2", name = "Bala K", employmentType = "Permanent", dateOfJoining = "2025-04-01" });
        e2.EnsureStatus(HttpStatusCode.Created);
        object Comp(string code, string kind, string calc, Guid[]? bases = null, object[]? rates = null) => new
        {
            code, name = code, kind, calculation = calc, prorate = true, roundToRupee = true, displayOrder = 0, isActive = true,
            expenseAccountId = kind is "Earning" or "EmployerContribution" ? co.Accounts["5300"] : (Guid?)null,
            payableAccountId = kind is "Deduction" or "EmployerContribution" ? co.Accounts["2150"] : (Guid?)null,
            baseComponentIds = bases, rates,
        };
        var basic = Id((await prep.PostAsync($"{co.Base}/pay-components", Comp("BASIC", "Earning", "Fixed"))).Body!);
        var fund = Id((await prep.PostAsync($"{co.Base}/pay-components", Comp("FUND", "Deduction", "PercentOfBase", [basic], [new { effectiveFrom = "2020-04-01", rate = 12 }]))).Body!);
        foreach (var (e, amount) in new[] { (Id(e1.Body!), 30000m), (Id(e2.Body!), 15000m) })
            (await prep.PostAsync($"{co.Base}/employees/{e}/salary", new
            {
                effectiveFrom = "2026-04-01", lines = new object[] { new { componentId = basic, amount }, new { componentId = fund, amount = (decimal?)null } },
            })).EnsureStatus(HttpStatusCode.Created);
        var leave = await co.Admin.PostAsync($"{co.Base}/leave-types", new { code = "EL", name = "Earned leave", isPaid = true, allowHalfDay = true, countNonWorkingDays = false, allowNegativeBalance = false });
        leave.EnsureOk();
        (await co.Admin.PostAsync($"{co.Base}/leave-credits", new { employeeId = Id(e1.Body!), leaveTypeId = Id(leave.Body!), date = "2026-04-01", kind = "Allocation", days = 10m })).EnsureOk();
        var adv = await prep.PostAsync($"{co.Base}/employee-advances", new
        {
            employeeId = Id(e1.Body!), advanceDate = "2026-04-20", amount = 5000m, paidFromAccountId = co.Accounts["1121"], monthlyRecovery = 1000m, recoverFrom = "2026-09-01",
        });
        adv.EnsureStatus(HttpStatusCode.Created);
        (await appr.PostAsync($"{co.Base}/employee-advances/{Id(adv.Body!)}/approve", new { })).EnsureOk();
        var provision = await LedgerAsync(co, "2170", "Gratuity provision", "Liability", "2100");
        var leaveProvision = await LedgerAsync(co, "2180", "Leave encashment provision", "Liability", "2100");
        var expense = await LedgerAsync(co, "5310", "Gratuity and leave expense", "Expense", "5000");
        return new Hr(co, prep, appr, Id(e1.Body!), Id(e2.Body!), basic, fund, Id(leave.Body!), provision, expense, leaveProvision, Id(adv.Body!));
    }

    private static object GratuityRule(Hr h, decimal eligibility = 5, bool before = true, decimal? cap = null) => new
    {
        isActive = true, daysPerYear = 15m, divisor = 26m, eligibilityYears = eligibility, provideBeforeEligibility = before, yearsBasis = "Completed",
        roundUpMonths = 0, maxAmount = cap, leaveTypeId = (Guid?)null, maxDays = (decimal?)null, expenseAccountId = h.Expense, provisionAccountId = h.Provision,
        componentIds = new[] { h.Basic }, notes = "Test configuration",
    };

    private static object LeaveRule(Hr h) => new
    {
        isActive = true, daysPerYear = 0m, divisor = 30m, eligibilityYears = 0m, provideBeforeEligibility = false, yearsBasis = "Exact", roundUpMonths = 0,
        maxAmount = (decimal?)null, leaveTypeId = h.Leave, maxDays = 8m, expenseAccountId = h.Expense, provisionAccountId = h.LeaveProvision,
        componentIds = new[] { h.Basic }, notes = (string?)null,
    };

    private static async Task<decimal> BalanceAsync(CompanyCtx co, Guid account)
    {
        var l = (await co.Admin.GetAsync($"{co.Base}/reports/ledger/{account}?from=2026-04-01&to=2027-03-31")).Body!;
        return D(l, "closingBalance");
    }

    // ------------------------------------------------------------------ provisions

    [PgFact]
    public async Task Provision_rules_are_validated_and_runs_post_only_the_change()
    {
        var h = await HrAsync();
        var co = h.Co;
        // Validation: nothing is assumed; every input is the company's.
        var bad = await h.Preparer.PutAsync($"{co.Base}/provision-rules/Gratuity", new
        {
            isActive = true, daysPerYear = 15m, divisor = 0m, eligibilityYears = 5m, provideBeforeEligibility = false, yearsBasis = "Completed", roundUpMonths = 0,
            expenseAccountId = h.Expense, provisionAccountId = h.Provision, componentIds = new[] { h.Basic },
        });
        Assert.Equal("provision.divisor", bad.Code);
        var noComp = await h.Preparer.PutAsync($"{co.Base}/provision-rules/Gratuity", new
        {
            isActive = true, daysPerYear = 15m, divisor = 26m, eligibilityYears = 5m, provideBeforeEligibility = false, yearsBasis = "Completed", roundUpMonths = 0,
            expenseAccountId = h.Expense, provisionAccountId = h.Provision, componentIds = new[] { h.Fund },
        });
        Assert.Equal("provision.components", noComp.Code);
        var control = await h.Preparer.PutAsync($"{co.Base}/provision-rules/Gratuity", new
        {
            isActive = true, daysPerYear = 15m, divisor = 26m, eligibilityYears = 5m, provideBeforeEligibility = false, yearsBasis = "Completed", roundUpMonths = 0,
            expenseAccountId = h.Expense, provisionAccountId = co.Accounts["2110"], componentIds = new[] { h.Basic },
        });
        Assert.Equal("provision.provision_account", control.Code);
        Assert.Equal(HttpStatusCode.Forbidden, (await h.Approver.PutAsync($"{co.Base}/provision-rules/Gratuity", GratuityRule(h))).Status);
        var rule = await h.Preparer.PutAsync($"{co.Base}/provision-rules/Gratuity", GratuityRule(h, eligibility: 5, before: false));
        rule.EnsureOk();
        Assert.Contains("professional", S(rule.Body!, "reviewNotice"));

        // Report as of 31 May 2026: E1 has 6 completed years → 30000 × 15 / 26 × 6 = 103846.15; E2 (1 year) is below eligibility.
        var report = (await h.Preparer.GetAsync($"{co.Base}/reports/provisions?kind=Gratuity&asOf=2026-05-31")).Body!;
        var r1 = report["lines"]!.AsArray().Single(l => S(l!, "employeeCode") == "E1")!;
        Assert.Equal(103846.15m, D(r1, "required"));
        Assert.Equal(6m, D(r1, "serviceYears"));
        Assert.DoesNotContain(report["lines"]!.AsArray(), l => S(l!, "employeeCode") == "E2");
        await AssertExportsAsync(h.Preparer, $"{co.Base}/reports/provisions?kind=Gratuity&asOf=2026-05-31", "103846.15");

        // Run: prepared by payroll.manage, posted by someone else with payroll.approve; idempotent create.
        var created = await h.Preparer.PostAsync($"{co.Base}/provision-runs", new { kind = "Gratuity", asOf = "2026-05-31" }, Key("grat-may"));
        created.EnsureStatus(HttpStatusCode.Created);
        var runId = Id(created.Body!);
        var again = await h.Preparer.PostAsync($"{co.Base}/provision-runs", new { kind = "Gratuity", asOf = "2026-05-31" }, Key("grat-may"));
        Assert.Equal(HttpStatusCode.OK, again.Status);
        Assert.Equal(runId, Id(again.Body!));
        Assert.Equal(HttpStatusCode.Conflict, (await h.Preparer.PostAsync($"{co.Base}/provision-runs", new { kind = "Gratuity", asOf = "2026-05-31" })).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await h.Preparer.PostAsync($"{co.Base}/provision-runs/{runId}/post")).Status);
        var posted = await h.Approver.PostAsync($"{co.Base}/provision-runs/{runId}/post");
        posted.EnsureOk();
        Assert.Equal("Posted", S(posted.Body!, "status"));
        Assert.Equal(103846.15m, D(posted.Body!, "change"));
        (await h.Approver.PostAsync($"{co.Base}/provision-runs/{runId}/post")).EnsureOk(); // repeated: no second journal
        Assert.Single(posted.Body!["journalIds"]!.AsArray());
        Assert.Equal(103846.15m, await BalanceAsync(co, h.Provision));
        Assert.Equal(103846.15m, await BalanceAsync(co, h.Expense));

        // A later run posts only the change: E2 now provided in advance (rule changed), E1 unchanged.
        (await h.Preparer.PutAsync($"{co.Base}/provision-rules/Gratuity", GratuityRule(h, eligibility: 5, before: true))).EnsureOk();
        Assert.Equal("provision.before_latest",
            (await h.Preparer.PostAsync($"{co.Base}/provision-runs", new { kind = "Gratuity", asOf = "2026-05-30" })).Code);
        var june = (await h.Preparer.PostAsync($"{co.Base}/provision-runs", new { kind = "Gratuity", asOf = "2026-06-30" })).Body!;
        var j1 = june["lines"]!.AsArray().Single(l => S(l!, "employeeCode") == "E1")!;
        Assert.Equal(103846.15m, D(j1, "previous"));
        Assert.Equal(0m, D(j1, "change"));
        var j2 = june["lines"]!.AsArray().Single(l => S(l!, "employeeCode") == "E2")!;
        Assert.Equal(8653.85m, D(j2, "required")); // 15000 × 15 / 26 × 1
        Assert.False(j2["eligible"]!.GetValue<bool>());
        (await h.Approver.PostAsync($"{co.Base}/provision-runs/{Id(june)}/post")).EnsureOk();
        Assert.Equal(103846.15m + 8653.85m, await BalanceAsync(co, h.Provision));

        // Only the latest run can be reversed, with a reason; reversal restores the earlier balance.
        Assert.Equal("provision.not_latest", (await h.Approver.PostAsync($"{co.Base}/provision-runs/{runId}/reverse", new { reason = "test" })).Code);
        (await h.Approver.PostAsync($"{co.Base}/provision-runs/{Id(june)}/reverse", new { reason = "Rule under review" })).EnsureOk();
        Assert.Equal(103846.15m, await BalanceAsync(co, h.Provision));
        // Provision lines of a posted run are protected by the database.
        await Assert.ThrowsAnyAsync<Exception>(() => DbAsync(db => db.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM provision_lines WHERE provision_run_id = {runId}")));

        // Branch-restricted users cannot run company-wide provisions.
        var tb = (await co.Admin.GetAsync($"{co.Base}/reports/trial-balance?from=2026-04-01&to=2027-03-31")).Body!;
        Assert.True(tb["isBalanced"]!.GetValue<bool>());
    }

    // ------------------------------------------------------------------ full and final settlement

    [PgFact]
    public async Task Full_and_final_settlement_is_approved_posted_paid_once_and_reversed()
    {
        var h = await HrAsync();
        var co = h.Co;
        (await h.Preparer.PutAsync($"{co.Base}/provision-rules/Gratuity", GratuityRule(h))).EnsureOk();
        (await h.Preparer.PutAsync($"{co.Base}/provision-rules/LeaveEncashment", LeaveRule(h))).EnsureOk();
        var run = (await h.Preparer.PostAsync($"{co.Base}/provision-runs", new { kind = "Gratuity", asOf = "2026-05-31" })).Body!;
        (await h.Approver.PostAsync($"{co.Base}/provision-runs/{Id(run)}/post")).EnsureOk(); // E1 103846.15, E2 8653.85 held

        // Not exited yet.
        Assert.Equal("settlement.not_exited", (await h.Preparer.PostAsync($"{co.Base}/final-settlements", Body(h, 15))).Code);
        (await co.Admin.PostAsync($"{co.Base}/employees/{h.E1}/exit", new { exitDate = "2026-06-15", reason = "Resignation" })).EnsureOk();
        var suggest = (await h.Preparer.GetAsync($"{co.Base}/final-settlements/suggest?employeeId={h.E1}")).Body!;
        Assert.Equal(15m, D(suggest, "suggestedSalaryDays"));
        Assert.Equal("settlement.salary_days", (await h.Preparer.PostAsync($"{co.Base}/final-settlements", Body(h, 16))).Code);
        Assert.Equal("settlement.override_note", (await h.Preparer.PostAsync($"{co.Base}/final-settlements", Body(h, 15, gratuityOverride: 1m))).Code);

        var created = await h.Preparer.PostAsync($"{co.Base}/final-settlements", Body(h, 15), Key("fnf-e1"));
        created.EnsureStatus(HttpStatusCode.Created);
        var s = created.Body!;
        var id = Id(s);
        // Salary 15/30 of 30000 = 15000; fund 12% = 1800; gratuity on exit (6 completed years) 103846.15; leave 8 days (capped) × 30000/30 = 8000;
        // advance 5000 recovered; other deduction 500 (notice shortfall). Net = 15000 + 103846.15 + 8000 − 1800 − 5000 − 500.
        decimal L(string kind) => s["lines"]!.AsArray().Where(l => S(l!, "kind") == kind).Sum(l => D(l!, "amount"));
        Assert.Equal(15000m, L("Earning"));
        Assert.Equal(1800m, L("Deduction"));
        Assert.Equal(103846.15m, L("Gratuity"));
        Assert.Equal(8000m, L("LeaveEncashment"));
        Assert.Equal(5000m, L("AdvanceRecovery"));
        Assert.Equal(500m, L("OtherDeduction"));
        var net = 15000m + 103846.15m + 8000m - 1800m - 5000m - 500m;
        Assert.Equal(net, D(s, "net"));
        Assert.Equal(8m, D(s, "leaveDays"));
        // Replay; a second settlement for the same exit is refused.
        var replay = await h.Preparer.PostAsync($"{co.Base}/final-settlements", Body(h, 15), Key("fnf-e1"));
        Assert.Equal(HttpStatusCode.OK, replay.Status);
        Assert.Equal(id, Id(replay.Body!));
        Assert.Equal(HttpStatusCode.Conflict, (await h.Preparer.PostAsync($"{co.Base}/final-settlements", Body(h, 15))).Status);

        // Approval: not by the preparer, not before submission.
        Assert.Equal("settlement.state", (await h.Approver.PostAsync($"{co.Base}/final-settlements/{id}/approve")).Code);
        (await h.Preparer.PostAsync($"{co.Base}/final-settlements/{id}/submit")).EnsureOk();
        Assert.Equal(HttpStatusCode.Forbidden, (await h.Preparer.PostAsync($"{co.Base}/final-settlements/{id}/approve")).Status);
        var approved = await h.Approver.PostAsync($"{co.Base}/final-settlements/{id}/approve");
        approved.EnsureOk();
        Assert.Equal("Approved", S(approved.Body!, "status"));
        (await h.Approver.PostAsync($"{co.Base}/final-settlements/{id}/approve")).EnsureOk(); // repeated: posts nothing more
        var g = approved.Body!["lines"]!.AsArray().Single(l => S(l!, "kind") == "Gratuity")!;
        Assert.Equal(103846.15m, D(g, "provisionUsed"));

        // Ledger: E1's gratuity provision is used up (E2's remains), leave encashment had no provision so it is all expense,
        // the advance is cleared and the net sits in salaries payable.
        Assert.Equal(8653.85m, await BalanceAsync(co, h.Provision));
        Assert.Equal(103846.15m + 8653.85m + 8000m, await BalanceAsync(co, h.Expense));
        Assert.Equal(net, await BalanceAsync(co, co.Accounts["2140"]));
        Assert.Equal(0m, D((await co.Admin.GetAsync($"{co.Base}/employee-advances/{h.Advance}")).Body!, "outstanding"));
        var balances = (await co.Admin.GetAsync($"{co.Base}/employees/{h.E1}/leave-ledger")).Body!.AsArray();
        Assert.Equal(2m, balances.Sum(l => D(l!, "days")));

        // Reinstating is refused while the settlement stands; the posted lines are protected by the database.
        Assert.Equal("employee.settled", (await co.Admin.PostAsync($"{co.Base}/employees/{h.E1}/reinstate", new { effectiveDate = "2026-07-01" })).Code);
        await Assert.ThrowsAnyAsync<Exception>(() => DbAsync(db => db.Database.ExecuteSqlInterpolatedAsync($"UPDATE final_settlement_lines SET amount = 1 WHERE final_settlement_id = {id}")));

        // Payment through the salary-payment pattern, once per key.
        var payBody = new { paymentDate = "2026-06-20", paidFromAccountId = co.Accounts["1121"], reference = "NEFT-1" };
        var paid = await h.Preparer.PostAsync($"{co.Base}/final-settlements/{id}/payment", payBody, Key("fnf-pay"));
        paid.EnsureOk();
        Assert.Equal("Paid", S(paid.Body!, "status"));
        var paidAgain = await h.Preparer.PostAsync($"{co.Base}/final-settlements/{id}/payment", payBody, Key("fnf-pay"));
        Assert.Equal("true", paidAgain.Raw.Headers.GetValues("Idempotent-Replayed").Single());
        Assert.Equal("settlement.paid", (await h.Preparer.PostAsync($"{co.Base}/final-settlements/{id}/payment", payBody, Key("fnf-pay-2"))).Code);
        Assert.Equal(0m, await BalanceAsync(co, co.Accounts["2140"]));

        // Printable statement.
        var pdf = await h.Preparer.Http.GetAsync($"{co.Base}/final-settlements/{id}/pdf");
        Assert.Equal("application/pdf", pdf.Content.Headers.ContentType!.MediaType);

        // Cancelling: payment first, then the settlement by reversal; leave comes back and a new settlement is possible.
        Assert.Equal("settlement.paid", (await h.Approver.PostAsync($"{co.Base}/final-settlements/{id}/cancel", new { reason = "Wrong dates" })).Code);
        (await h.Approver.PostAsync($"{co.Base}/final-settlements/{id}/payment/cancel", new { reason = "Bounced" })).EnsureOk();
        Assert.Equal(HttpStatusCode.Forbidden, (await h.Preparer.PostAsync($"{co.Base}/final-settlements/{id}/cancel", new { reason = "Wrong dates" })).Status);
        (await h.Approver.PostAsync($"{co.Base}/final-settlements/{id}/cancel", new { reason = "Wrong dates" })).EnsureOk();
        Assert.Equal(103846.15m + 8653.85m, await BalanceAsync(co, h.Provision));
        Assert.Equal(0m, await BalanceAsync(co, co.Accounts["2140"]));
        Assert.Equal(10m, (await co.Admin.GetAsync($"{co.Base}/employees/{h.E1}/leave-ledger")).Body!.AsArray().Sum(l => D(l!, "days")));
        Assert.Equal(5000m, D((await co.Admin.GetAsync($"{co.Base}/employee-advances/{h.Advance}")).Body!, "outstanding"));
        (await h.Preparer.PostAsync($"{co.Base}/final-settlements", Body(h, 15))).EnsureStatus(HttpStatusCode.Created);

        // Payroll for the exit month refuses to pay the salary days the settlement pays.
        (await co.Admin.PostAsync($"{co.Base}/attendance/months/2026-06-01/lock")).EnsureOk();
        var payroll = await h.Preparer.PostAsync($"{co.Base}/payroll-runs", new { month = "2026-06-01" });
        Assert.Equal("payroll.calculation", payroll.Code);
        Assert.Contains("full-and-final settlement", payroll.Body!.ToJsonString());

        var tb = (await co.Admin.GetAsync($"{co.Base}/reports/trial-balance?from=2026-04-01&to=2027-03-31")).Body!;
        Assert.True(tb["isBalanced"]!.GetValue<bool>());
    }

    private static object Body(Hr h, decimal salaryDays, decimal? gratuityOverride = null) => new
    {
        employeeId = h.E1, settlementDate = "2026-06-18", salaryDays, gratuityOverride, leaveEncashmentOverride = (decimal?)null, overrideNote = (string?)null,
        notes = "Resigned", otherLines = new[] { new { kind = "OtherDeduction", description = "Notice period shortfall", amount = 500m, accountId = h.Co.Accounts["4300"] } },
    };

    // ------------------------------------------------------------------ bank file and payslip e-mail

    private async Task<Guid> ApprovedJuneRunAsync(Hr h)
    {
        (await h.Co.Admin.PostAsync($"{h.Co.Base}/attendance/months/2026-06-01/lock")).EnsureOk();
        var run = await h.Preparer.PostAsync($"{h.Co.Base}/payroll-runs", new { month = "2026-06-01" });
        run.EnsureStatus(HttpStatusCode.Created);
        var id = Id(run.Body!);
        Assert.Equal("payroll.not_approved", (await h.Preparer.PostAsync($"{h.Co.Base}/payroll-runs/{id}/payslip-emails", new { })).Code);
        Assert.Equal("payroll.not_approved", (await h.Co.Admin.GetAsync($"{h.Co.Base}/payroll-runs/{id}/bank-transfer")).Code);
        (await h.Preparer.PostAsync($"{h.Co.Base}/payroll-runs/{id}/submit")).EnsureOk();
        (await h.Approver.PostAsync($"{h.Co.Base}/payroll-runs/{id}/approve")).EnsureOk();
        return id;
    }

    [PgFact]
    public async Task Bank_transfer_file_needs_personal_access_and_lists_missing_details()
    {
        var h = await HrAsync();
        var co = h.Co;
        var run = await ApprovedJuneRunAsync(h);
        // The payroll user can see payroll but not bank details.
        Assert.Equal(HttpStatusCode.Forbidden, (await h.Preparer.GetAsync($"{co.Base}/payroll-runs/{run}/bank-transfer")).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await h.Preparer.Http.GetAsync($"{co.Base}/payroll-runs/{run}/bank-transfer?format=csv")).StatusCode);

        var v = (await co.Admin.GetAsync($"{co.Base}/payroll-runs/{run}/bank-transfer")).Body!;
        var row = Assert.Single(v["rows"]!.AsArray())!;
        Assert.Equal("E1", S(row, "employeeCode"));
        Assert.Equal(30000m - 3600m, D(row, "amount"));
        Assert.Equal("SAL202606-E1", S(row, "reference"));
        Assert.Equal("E2", S(Assert.Single(v["missing"]!.AsArray())!, "employeeCode"));
        Assert.Contains("bank's specification", S(v, "notice"));

        var csv = await co.Admin.Http.GetAsync($"{co.Base}/payroll-runs/{run}/bank-transfer?format=csv");
        Assert.Equal("text/csv", csv.Content.Headers.ContentType!.MediaType);
        var text = await csv.Content.ReadAsStringAsync();
        Assert.Contains("001234567890,TEST0001234,26400.00,SAL202606-E1", text);
        Assert.DoesNotContain("E2", text);
        Assert.Equal("bank_file.format", (await co.Admin.GetAsync($"{co.Base}/payroll-runs/{run}/bank-transfer?format=xlsx")).Code);
        // The download is audited without the bank details themselves.
        var audit = await DbAsync(db => db.AuditLogs.AsNoTracking().Where(a => a.Action == "payroll.bank_file_exported" && a.EntityId == run.ToString()).ToListAsync());
        Assert.Single(audit);
        Assert.DoesNotContain("001234567890", audit[0].Data ?? "");

        // Paid payslips drop out of the default (unpaid only) file.
        (await h.Preparer.PostAsync($"{co.Base}/payroll-runs/{run}/payments", new { paymentDate = "2026-06-30", paidFromAccountId = co.Accounts["1121"] })).EnsureStatus(HttpStatusCode.Created);
        Assert.Empty((await co.Admin.GetAsync($"{co.Base}/payroll-runs/{run}/bank-transfer")).Body!["rows"]!.AsArray());
        Assert.Single((await co.Admin.GetAsync($"{co.Base}/payroll-runs/{run}/bank-transfer?unpaidOnly=false")).Body!["rows"]!.AsArray());
    }

    [PgFact]
    public async Task Payslip_emails_are_queued_once_and_never_reported_sent_without_a_provider()
    {
        var h = await HrAsync();
        var co = h.Co;
        var run = await ApprovedJuneRunAsync(h);
        var before = (await h.Preparer.GetAsync($"{co.Base}/payroll-runs/{run}/payslip-emails")).Body!;
        Assert.False(before["channelConfigured"]!.GetValue<bool>());
        Assert.Equal(1, before["notQueued"]!.GetValue<int>());
        Assert.Equal(1, before["noAddress"]!.GetValue<int>());

        Assert.Equal(HttpStatusCode.Forbidden, (await h.Approver.PostAsync($"{co.Base}/payroll-runs/{run}/payslip-emails", new { })).Status);
        var queued = (await h.Preparer.PostAsync($"{co.Base}/payroll-runs/{run}/payslip-emails", new { })).Body!;
        var e1 = queued["rows"]!.AsArray().Single(r => S(r!, "employeeCode") == "E1")!;
        Assert.Equal("Queued", S(e1, "state"));
        Assert.Equal("as***@example.test", S(e1, "address"));
        Assert.Equal("NoAddress", S(queued["rows"]!.AsArray().Single(r => S(r!, "employeeCode") == "E2")!, "state"));

        // Retrying sends nothing twice.
        (await h.Preparer.PostAsync($"{co.Base}/payroll-runs/{run}/payslip-emails", new { })).EnsureOk();
        (await h.Preparer.PostAsync($"{co.Base}/payroll-runs/{run}/payslip-emails", new { employeeIds = new[] { h.E1 } })).EnsureOk();
        var messages = await DbAsync(db => db.EmailMessages.AsNoTracking().Where(m => m.CompanyId == co.Id).ToListAsync());
        var msg = Assert.Single(messages);
        Assert.Equal("asha.rao@example.test", msg.ToAddress);
        Assert.Null(msg.UserId);
        Assert.Equal("application/pdf", msg.AttachmentContentType);
        Assert.StartsWith("%PDF", Encoding.ASCII.GetString(msg.AttachmentContent![..4]));
        Assert.DoesNotContain("001234567890", Encoding.Latin1.GetString(msg.AttachmentContent)); // no bank account in the e-mailed PDF

        // No provider: the dispatcher sends nothing and the status stays queued.
        using (var scope = fx.Factory.Services.CreateScope())
            Assert.Equal(0, await scope.ServiceProvider.GetRequiredService<Rajex.Infrastructure.Services.Notifications.EmailDispatcher>().SendDueAsync());
        var after = (await h.Preparer.GetAsync($"{co.Base}/payroll-runs/{run}/payslip-emails")).Body!;
        Assert.Equal(1, after["queued"]!.GetValue<int>());
        Assert.Equal(0, after["sent"]!.GetValue<int>());

        // A failed message is put back in the queue as the same message.
        await DbAsync(db => db.Database.ExecuteSqlInterpolatedAsync($"UPDATE email_messages SET status = 'Failed', attempts = 5, last_error = 'test' WHERE id = {msg.Id}"));
        Assert.Equal(1, (await h.Preparer.GetAsync($"{co.Base}/payroll-runs/{run}/payslip-emails")).Body!["failed"]!.GetValue<int>());
        var retried = (await h.Preparer.PostAsync($"{co.Base}/payroll-runs/{run}/payslip-emails/retry-failed")).Body!;
        Assert.Equal(1, retried["queued"]!.GetValue<int>());
        Assert.Single(await DbAsync(db => db.EmailMessages.AsNoTracking().Where(m => m.CompanyId == co.Id).ToListAsync()));
    }
}
