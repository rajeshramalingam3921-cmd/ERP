using System.Net;
using System.Text.Json.Nodes;

namespace Rajex.Tests.Integration;

// P2.11. Rates and ceilings below are arbitrary test configuration, not statutory values.
[Collection("api")]
public class StatutoryReturnTests(ApiFixture fx)
{
    private static Guid Id(JsonNode n) => n["id"]!.GetValue<Guid>();
    private static JsonNode OkBody(ApiResult r) { r.EnsureOk(); return r.Body!; }

    private static object Comp(CompanyCtx co, string code, string kind, string calc, Guid[]? bases = null, object[]? rates = null) => new
    {
        code, name = code, kind, calculation = calc, prorate = true, roundToRupee = true, displayOrder = 0, isActive = true,
        expenseAccountId = kind is "Earning" or "EmployerContribution" ? co.Accounts["5300"] : (Guid?)null,
        payableAccountId = kind is "Deduction" or "EmployerContribution" ? co.Accounts["2150"] : (Guid?)null,
        baseComponentIds = bases, rates,
    };

    [PgFact]
    public async Task Ecr_and_esi_files_come_from_mapped_payslip_lines_with_missing_numbers_as_exceptions()
    {
        var co = await fx.NewCompanyAsync(requireApproval: false);
        var (prep, _) = await co.UserAsync("Payroll");
        var (appr, _) = await co.UserAsync("Payroll approver");
        OkBody(await co.Admin.PutAsync($"{co.Base}/payroll-settings", new { salaryPayableAccountId = co.Accounts["2140"], employeeAdvanceAccountId = co.Accounts["1150"] }));
        async Task<Guid> Emp(string code, string? uan, string? esi)
        {
            var r = await co.Admin.PostAsync($"{co.Base}/employees", new
            {
                branchId = co.HeadOffice, code, name = $"Worker {code}", employmentType = "Permanent", dateOfJoining = "2026-04-01",
                personal = new { uan, esiNumber = esi },
            });
            r.EnsureStatus(HttpStatusCode.Created);
            return Id(r.Body!);
        }
        var a = await Emp("A", "100000000001", null);
        var b = await Emp("B", null, "1234567890");
        var c = await Emp("C", "100000000003", null);

        async Task<Guid> Make(object body) => Id(OkBody(await prep.PostAsync($"{co.Base}/pay-components", body)));
        var basic = await Make(Comp(co, "BASIC", "Earning", "Fixed"));
        var pf = await Make(Comp(co, "PF", "Deduction", "PercentOfBase", [basic], [new { effectiveFrom = "2026-04-01", rate = 12 }]));
        var eps = await Make(Comp(co, "EPS", "EmployerContribution", "PercentOfBase", [basic], [new { effectiveFrom = "2026-04-01", rate = 10, baseCeiling = 15000 }]));
        var epfEr = await Make(Comp(co, "EPFER", "EmployerContribution", "PercentOfBase", [basic], [new { effectiveFrom = "2026-04-01", rate = 2 }]));
        var esiEe = await Make(Comp(co, "ESI", "Deduction", "PercentOfBase", [basic], [new { effectiveFrom = "2026-04-01", rate = 1, eligibleGrossLimit = 21000 }]));
        var esiEr = await Make(Comp(co, "ESIER", "EmployerContribution", "PercentOfBase", [basic], [new { effectiveFrom = "2026-04-01", rate = 3, eligibleGrossLimit = 21000 }]));
        foreach (var (e, amount) in new[] { (a, 20000m), (b, 12000m), (c, 50000m) })
            (await prep.PostAsync($"{co.Base}/employees/{e}/salary", new
            {
                effectiveFrom = "2026-06-01",
                lines = new object[] { new { componentId = basic, amount } }
                    .Concat(new[] { pf, eps, epfEr, esiEe, esiEr }.Select(x => (object)new { componentId = x, amount = (decimal?)null })).ToArray(),
            })).EnsureStatus(HttpStatusCode.Created);
        OkBody(await co.Admin.PostAsync($"{co.Base}/attendance/months/2026-06-01/lock"));
        var run = await prep.PostAsync($"{co.Base}/payroll-runs", new { month = "2026-06-01" });
        run.EnsureStatus(HttpStatusCode.Created);
        var runId = Id(run.Body!);
        var ecrUrl = $"{co.Base}/payroll-runs/{runId}/pf-ecr";
        var esiUrl = $"{co.Base}/payroll-runs/{runId}/esi-return";

        // Settings: kinds are checked; nothing is produced before mapping or before approval.
        Assert.Equal("statutory.run_state", (await co.Admin.GetAsync(ecrUrl)).Code);   // a draft run, before anything else
        Assert.Equal("statutory.component_kind", (await prep.PutAsync($"{co.Base}/statutory-return-settings", new { epfWageComponentIds = new[] { pf }, epfEmployeeComponentId = pf })).Code);
        Assert.Equal(HttpStatusCode.Forbidden, (await appr.PutAsync($"{co.Base}/statutory-return-settings", new { })).Status);
        var settings = OkBody(await prep.PutAsync($"{co.Base}/statutory-return-settings", new
        {
            epfWageComponentIds = new[] { basic }, epfEmployeeComponentId = pf, epsComponentId = eps, epfEmployerComponentId = epfEr, pensionWageCeiling = 15000m,
            esiWageComponentIds = Array.Empty<Guid>(), esiEmployeeComponentId = esiEe, esiEmployerComponentId = esiEr,
        }));
        Assert.True(settings["pfConfigured"]!.GetValue<bool>());
        Assert.Equal("statutory.run_state", (await co.Admin.GetAsync(ecrUrl)).Code);
        OkBody(await prep.PostAsync($"{co.Base}/payroll-runs/{runId}/submit"));
        OkBody(await appr.PostAsync($"{co.Base}/payroll-runs/{runId}/approve"));

        // UAN / IP numbers are personal data: payroll.view alone is not enough.
        Assert.Equal(HttpStatusCode.Forbidden, (await prep.GetAsync(ecrUrl)).Status);

        var ecr = OkBody(await co.Admin.GetAsync(ecrUrl));
        var rows = ecr["rows"]!.AsArray();
        Assert.Equal(new[] { "A", "C" }, rows.Select(r => r!["employeeCode"]!.GetValue<string>()).ToArray());
        var ra = rows[0]!;
        Assert.Equal(20000, ra["epfWages"]!.GetValue<long>());
        Assert.Equal(15000, ra["epsWages"]!.GetValue<long>());     // ceiling from settings
        Assert.Equal(2400, ra["epfContribution"]!.GetValue<long>());
        Assert.Equal(1500, ra["epsContribution"]!.GetValue<long>());
        Assert.Equal(400, ra["epfEpsDifference"]!.GetValue<long>());
        Assert.Equal(50000, rows[1]!["epfWages"]!.GetValue<long>());
        Assert.Equal(15000, rows[1]!["edliWages"]!.GetValue<long>());
        var ex = Assert.Single(ecr["exceptions"]!.AsArray())!;
        Assert.Equal("B", ex["employeeCode"]!.GetValue<string>());
        Assert.Equal("uan_missing", ex["code"]!.GetValue<string>());

        var file = await co.Admin.Http.GetStringAsync(ecrUrl + "?format=txt");
        var lines = file.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(2, lines.Length);
        Assert.Equal("100000000001#~#Worker A#~#20000#~#20000#~#15000#~#15000#~#2400#~#1500#~#400#~#0#~#0", lines[0]);

        var esi = OkBody(await co.Admin.GetAsync(esiUrl));
        var er = Assert.Single(esi["rows"]!.AsArray())!;   // C is above the eligibility limit; A has no IP number
        Assert.Equal("1234567890", er["ipNumber"]!.GetValue<string>());
        Assert.Equal(30, er["days"]!.GetValue<int>());
        Assert.Equal(12000, er["wages"]!.GetValue<long>());
        Assert.Equal(120m, er["employeeContribution"]!.GetValue<decimal>());
        Assert.Equal("ip_missing", Assert.Single(esi["exceptions"]!.AsArray())!["code"]!.GetValue<string>());
        var csv = await co.Admin.Http.GetStringAsync(esiUrl + "?format=csv");
        Assert.Contains("1234567890,Worker B,30,12000,,", csv);

        // Each download is audited.
        var log = OkBody(await co.Admin.GetAsync($"{co.Base}/audit-logs?entityId={runId}"));
        Assert.Contains("payroll.pf_ecr_exported", log.ToJsonString());
    }
}
