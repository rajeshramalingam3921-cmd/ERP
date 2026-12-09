using System.Net;
using System.Text.Json.Nodes;

namespace Rajex.Tests.Integration;

// Rates and ceilings below are arbitrary test configuration, not statutory values.
[Collection("api")]
public class SalaryTests(ApiFixture fx)
{
    private static Guid Id(JsonNode n) => n["id"]!.GetValue<Guid>();
    private static decimal D(JsonNode n, string p) => n[p]!.GetValue<decimal>();
    private static string S(JsonNode n, string p) => n[p]!.GetValue<string>();

    private sealed record Ctx(CompanyCtx Co, Api Payroll, Guid Emp, Guid Basic, Guid Fund, Guid PTax);

    private static object Component(CompanyCtx co, string code, string kind, string calc, Guid[]? bases = null, object[]? rates = null, object[]? slabs = null,
        bool prorate = true) => new
    {
        code, name = code, kind, calculation = calc, prorate, roundToRupee = true, displayOrder = 0, isActive = true,
        expenseAccountId = kind is "Earning" or "EmployerContribution" ? co.Accounts["5300"] : (Guid?)null,
        payableAccountId = kind is "Deduction" or "EmployerContribution" ? co.Accounts["2140"] : (Guid?)null,
        baseComponentIds = bases, rates, slabs,
    };

    private async Task<Ctx> SetupAsync()
    {
        var co = await fx.NewCompanyAsync();
        var (payroll, _) = await co.UserAsync("Payroll");
        var emp = await co.Admin.PostAsync($"{co.Base}/employees", new
        {
            branchId = co.HeadOffice, code = "E1", name = "Pay Tester", employmentType = "Permanent", dateOfJoining = "2026-05-15",
        });
        emp.EnsureStatus(HttpStatusCode.Created);
        var basic = await payroll.PostAsync($"{co.Base}/pay-components", Component(co, "BASIC", "Earning", "Fixed"));
        basic.EnsureOk();
        var fund = await payroll.PostAsync($"{co.Base}/pay-components", Component(co, "FUND", "Deduction", "PercentOfBase", [Id(basic.Body!)],
            [new { effectiveFrom = "2026-04-01", rate = 12, baseCeiling = 15000 }]));
        fund.EnsureOk();
        var ptax = await payroll.PostAsync($"{co.Base}/pay-components", Component(co, "PTAX", "Deduction", "Slab", slabs:
            [new { effectiveFrom = "2026-04-01", minGross = 0, maxGross = 14999.99, amount = 0 }, new { effectiveFrom = "2026-04-01", minGross = 15000, amount = 200 }]));
        ptax.EnsureOk();
        return new(co, payroll, Id(emp.Body!), Id(basic.Body!), Id(fund.Body!), Id(ptax.Body!));
    }

    [PgFact]
    public async Task Components_are_validated()
    {
        var c = await SetupAsync();
        var co = c.Co;
        async Task<string?> Code(object body) => (await c.Payroll.PostAsync($"{co.Base}/pay-components", body)).Code;

        Assert.Equal(HttpStatusCode.Conflict, (await c.Payroll.PostAsync($"{co.Base}/pay-components", Component(co, "basic", "Earning", "Fixed"))).Status);
        Assert.Equal("pay_component.calculation", await Code(Component(co, "X1", "Earning", "Slab", slabs: [new { effectiveFrom = "2026-04-01", minGross = 0, amount = 1 }])));
        Assert.Equal("pay_component.base", await Code(Component(co, "X2", "Deduction", "PercentOfBase", [c.Fund], [new { effectiveFrom = "2026-04-01", rate = 1 }])));
        Assert.Equal("pay_component.base", await Code(Component(co, "X3", "Deduction", "PercentOfBase", [], [new { effectiveFrom = "2026-04-01", rate = 1 }])));
        Assert.Equal("pay_component.rates", await Code(Component(co, "X4", "Deduction", "PercentOfBase", [c.Basic], [new { effectiveFrom = "2026-04-01", rate = 101 }])));
        Assert.Equal("pay_component.rates", await Code(Component(co, "X5", "Earning", "PercentOfBase", [c.Basic],
            [new { effectiveFrom = "2026-04-01", rate = 10, eligibleGrossLimit = 1000 }])));
        Assert.Equal("pay_component.slabs", await Code(Component(co, "X6", "Deduction", "Slab", slabs:
            [new { effectiveFrom = "2026-04-01", minGross = 0, maxGross = 1000, amount = 0 }, new { effectiveFrom = "2026-04-01", minGross = 900, amount = 1 }])));
        Assert.Equal("pay_component.calculation", await Code(Component(co, "X7", "Earning", "Fixed", [c.Basic])));

        // Ledgers must be of the right type.
        var wrongLedger = await c.Payroll.PostAsync($"{co.Base}/pay-components", new
        {
            code = "X8", name = "X8", kind = "Earning", calculation = "Fixed", prorate = true, roundToRupee = true, expenseAccountId = co.Accounts["2140"],
        });
        Assert.Equal("pay_component.expense_account", wrongLedger.Code);

        // HR permissions alone do not reveal pay.
        var (hr, _) = await co.UserAsync("HR");
        Assert.Equal(HttpStatusCode.Forbidden, (await hr.GetAsync($"{co.Base}/pay-components")).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await hr.GetAsync($"{co.Base}/employees/{c.Emp}/salary")).Status);
        var list = (await c.Payroll.GetAsync($"{co.Base}/pay-components")).Body!.AsArray();
        Assert.Equal(3, list.Count);
    }

    [PgFact]
    public async Task Salary_revisions_are_validated_and_previewed()
    {
        var c = await SetupAsync();
        var url = $"{c.Co.Base}/employees/{c.Emp}/salary";
        object Rev(string from, decimal? basic = 20000, bool withFund = true) => new
        {
            effectiveFrom = from, notes = "Offer",
            lines = new List<object> { new { componentId = c.Basic, amount = basic }, new { componentId = c.PTax, amount = (decimal?)null } }
                .Concat(withFund ? new object[] { new { componentId = c.Fund, amount = (decimal?)null } } : Array.Empty<object>()),
        };

        Assert.Equal("salary.effective_from", (await c.Payroll.PostAsync(url, Rev("2026-05-15"))).Code);
        Assert.Equal("salary.effective_from", (await c.Payroll.PostAsync(url, Rev("2026-04-01"))).Code);
        Assert.Equal("salary.amount", (await c.Payroll.PostAsync(url, Rev("2026-05-01", basic: null))).Code);
        Assert.Equal("salary.amount", (await c.Payroll.PostAsync(url, new { effectiveFrom = "2026-05-01", lines = new[] { new { componentId = c.Fund, amount = 5m } } })).Code);

        var r = await c.Payroll.PostAsync(url, Rev("2026-05-01"));
        r.EnsureStatus(HttpStatusCode.Created);
        Assert.Equal(3, r.Body!["lines"]!.AsArray().Count);
        Assert.Equal(HttpStatusCode.Conflict, (await c.Payroll.PostAsync(url, Rev("2026-05-01"))).Status);
        (await c.Payroll.PostAsync(url, Rev("2026-08-01", basic: 25000))).EnsureStatus(HttpStatusCode.Created);

        // June, full month, under the May revision.
        var june = (await c.Payroll.GetAsync($"{url}/preview?month=2026-06-01")).Body!;
        Assert.Equal("2026-05-01", S(june, "revisionFrom"));
        Assert.Equal(20000m, D(june, "gross"));
        Assert.Equal(2000m, D(june, "deductions"));    // 1800 fund + 200 slab
        Assert.Equal(18000m, D(june, "net"));

        // June with 12 payable days: earned basic 8000, fund 960, below the slab.
        var lop = (await c.Payroll.GetAsync($"{url}/preview?month=2026-06-01&payableDays=12")).Body!;
        Assert.Equal(8000m, D(lop, "gross"));
        Assert.Equal(960m, D(lop, "deductions"));

        // August picks the later revision.
        Assert.Equal(25000m, D((await c.Payroll.GetAsync($"{url}/preview?month=2026-08-01")).Body!, "gross"));
        Assert.Equal("salary.none", (await c.Payroll.GetAsync($"{url}/preview?month=2026-04-01")).Code);
        Assert.Equal("payroll.payable_days", (await c.Payroll.GetAsync($"{url}/preview?month=2026-06-01&payableDays=31")).Code);

        var revs = (await c.Payroll.GetAsync(url)).Body!.AsArray();
        Assert.Equal(["2026-08-01", "2026-05-01"], revs.Select(x => S(x!, "effectiveFrom")));
        Assert.Equal(HttpStatusCode.NoContent, (await c.Payroll.DeleteAsync($"{url}/{Id(revs[0]!)}")).Status);
        Assert.Equal(20000m, D((await c.Payroll.GetAsync($"{url}/preview?month=2026-08-01")).Body!, "gross"));
    }

    [PgFact]
    public async Task Rate_changes_apply_from_their_date_and_component_kind_is_fixed_once_used()
    {
        var c = await SetupAsync();
        var url = $"{c.Co.Base}/employees/{c.Emp}/salary";
        (await c.Payroll.PostAsync(url, new
        {
            effectiveFrom = "2026-06-01",
            lines = new object[] { new { componentId = c.Basic, amount = 10000m }, new { componentId = c.Fund, amount = (decimal?)null } },
        })).EnsureStatus(HttpStatusCode.Created);

        var upd = await c.Payroll.PutAsync($"{c.Co.Base}/pay-components/{c.Fund}", Component(c.Co, "FUND", "Deduction", "PercentOfBase", [c.Basic],
            [new { effectiveFrom = "2026-04-01", rate = 12, baseCeiling = 15000 }, new { effectiveFrom = "2026-09-01", rate = 10, baseCeiling = 15000 }]));
        upd.EnsureOk();
        Assert.Equal(2, upd.Body!["rates"]!.AsArray().Count);
        Assert.Equal(1200m, D((await c.Payroll.GetAsync($"{url}/preview?month=2026-08-01")).Body!, "deductions"));
        Assert.Equal(1000m, D((await c.Payroll.GetAsync($"{url}/preview?month=2026-09-01")).Body!, "deductions"));

        var flip = await c.Payroll.PutAsync($"{c.Co.Base}/pay-components/{c.Fund}", Component(c.Co, "FUND", "EmployerContribution", "PercentOfBase", [c.Basic],
            [new { effectiveFrom = "2026-04-01", rate = 12 }]));
        Assert.Equal("pay_component.in_use", flip.Code);
        var basicToPercent = await c.Payroll.PutAsync($"{c.Co.Base}/pay-components/{c.Basic}", Component(c.Co, "BASIC", "Earning", "Fixed", prorate: false));
        basicToPercent.EnsureOk(); // changing proration only is allowed
    }

    [PgFact]
    public async Task Salary_amounts_stay_out_of_the_audit_log_and_branch_scope_applies()
    {
        var c = await SetupAsync();
        var url = $"{c.Co.Base}/employees/{c.Emp}/salary";
        (await c.Payroll.PostAsync(url, new { effectiveFrom = "2026-06-01", lines = new[] { new { componentId = c.Basic, amount = 43210.55m } } }))
            .EnsureStatus(HttpStatusCode.Created);
        var logs = await c.Co.Admin.GetAsync($"{c.Co.Base}/audit-logs?entityType=Employee&entityId={c.Emp}");
        Assert.Contains("salary.revised", logs.Body!["items"]!.AsArray().Select(a => S(a!, "action")));
        Assert.DoesNotContain("43210", logs.Body!.ToJsonString());

        var blr = Id((await c.Co.Admin.PostAsync($"{c.Co.Base}/branches", new { code = "BLR", name = "Bengaluru" })).Body!);
        var email = $"p{Guid.NewGuid():N}@test.rajex";
        (await c.Co.Admin.PostAsync($"{c.Co.Base}/users", new { email, fullName = "Branch payroll", initialPassword = ApiFixture.UserPassword,
            roles = new[] { new { roleId = c.Co.Roles["Payroll"], branchId = (Guid?)blr } } })).EnsureOk();
        var scoped = await fx.LoginAsync(email, ApiFixture.UserPassword);
        Assert.Equal(HttpStatusCode.NotFound, (await scoped.GetAsync(url)).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await scoped.GetAsync($"{url}/preview?month=2026-06-01")).Status);
    }
}
