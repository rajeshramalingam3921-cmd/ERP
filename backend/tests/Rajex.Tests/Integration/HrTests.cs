using System.Net;
using System.Text.Json.Nodes;
using Npgsql;

namespace Rajex.Tests.Integration;

// Identifiers below (PAN, UAN, IFSC, account numbers) are synthetic test values in the valid format, not real records.
[Collection("api")]
public class HrTests(ApiFixture fx)
{
    private static Guid Id(JsonNode n) => n["id"]!.GetValue<Guid>();
    private static string S(JsonNode n, string p) => n[p]!.GetValue<string>();

    private static object Emp(Guid branch, string code, string name = "Test Employee", Guid? manager = null, Guid? department = null, Guid? designation = null,
        object? personal = null, string joining = "2026-04-01", string? changeDate = null) => new
    {
        branchId = branch, code, name, departmentId = department, designationId = designation, managerId = manager,
        employmentType = "Permanent", dateOfJoining = joining, workEmail = $"{code.ToLowerInvariant()}@work.test", personal, changeDate,
    };

    private static object Personal(string? pan = "ABCPE1234F", string? ifsc = "HDFC0001234", string? account = "50100012345678", string? uan = "100200300400") => new
    {
        dateOfBirth = "1990-05-10", gender = "Female", personalEmail = "home@example.test", personalPhone = "9000000001", address = "1 Test Street",
        pan, uan, bankName = "Test Bank", bankAccountNumber = account, bankIfsc = ifsc,
    };

    [PgFact]
    public async Task Designations_are_created_listed_and_codes_are_unique()
    {
        var co = await fx.NewCompanyAsync();
        var d = await co.Admin.PostAsync($"{co.Base}/designations", new { code = "ENG", name = "Engineer" });
        d.EnsureOk();
        var dup = await co.Admin.PostAsync($"{co.Base}/designations", new { code = "ENG", name = "Other" });
        Assert.Equal(HttpStatusCode.Conflict, dup.Status);
        (await co.Admin.PutAsync($"{co.Base}/designations/{Id(d.Body!)}", new { code = "ENG", name = "Software Engineer", isActive = true })).EnsureOk();
        var list = (await co.Admin.GetAsync($"{co.Base}/designations")).Body!.AsArray();
        Assert.Equal("Software Engineer", S(Assert.Single(list)!, "name"));
    }

    [PgFact]
    public async Task Creating_an_employee_records_joining_and_returns_personal_details_to_hr()
    {
        var co = await fx.NewCompanyAsync();
        var (hr, _) = await co.UserAsync("HR");
        var dept = Id((await co.Admin.PostAsync($"{co.Base}/departments", new { code = "OPS", name = "Operations" })).Body!);
        var desig = Id((await co.Admin.PostAsync($"{co.Base}/designations", new { code = "MGR", name = "Manager" })).Body!);
        var r = await hr.PostAsync($"{co.Base}/employees", Emp(co.HeadOffice, "E001", department: dept, designation: desig, personal: Personal()));
        Assert.Equal(HttpStatusCode.Created, r.Status);
        Assert.Equal("Operations", S(r.Body!, "departmentName"));
        Assert.Equal("Manager", S(r.Body!, "designationName"));
        Assert.Equal("ABCPE1234F", S(r.Body!["personal"]!, "pan"));
        Assert.Equal("Active", S(r.Body!, "status"));

        var hist = (await hr.GetAsync($"{co.Base}/employees/{Id(r.Body!)}/history")).Body!.AsArray();
        Assert.Equal("Joined", S(Assert.Single(hist)!, "type"));
        Assert.Equal("2026-04-01", S(hist[0]!, "effectiveDate"));

        var dup = await hr.PostAsync($"{co.Base}/employees", Emp(co.HeadOffice, "E001"));
        Assert.Equal(HttpStatusCode.Conflict, dup.Status);
    }

    [PgFact]
    public async Task Personal_details_are_hidden_without_hr_personal_and_cannot_be_written()
    {
        var co = await fx.NewCompanyAsync();
        (await co.Admin.PostAsync($"{co.Base}/roles", new { name = "HR clerk", permissions = new[] { "company.view", "hr.view", "hr.manage" } })).EnsureOk();
        await co.LoadAsync();
        var (clerk, _) = await co.UserAsync("HR clerk");
        var (viewer, _) = await co.UserAsync("Viewer");

        var e = Id((await co.Admin.PostAsync($"{co.Base}/employees", Emp(co.HeadOffice, "E001", personal: Personal()))).Body!);

        var seen = await clerk.GetAsync($"{co.Base}/employees/{e}");
        seen.EnsureOk();
        Assert.Null(seen.Body!["personal"]);
        var listed = (await clerk.GetAsync($"{co.Base}/employees")).Body!["items"]!.AsArray();
        Assert.Null(Assert.Single(listed)!["personal"]);
        Assert.DoesNotContain("ABCPE1234F", seen.Body!.ToJsonString());

        // The clerk may change directory fields, but sending personal details is refused.
        var withPersonal = await clerk.PostAsync($"{co.Base}/employees", Emp(co.HeadOffice, "E002", personal: Personal(pan: "ABCPE9999F")));
        Assert.Equal(HttpStatusCode.Forbidden, withPersonal.Status);
        (await clerk.PostAsync($"{co.Base}/employees", Emp(co.HeadOffice, "E002"))).EnsureStatus(HttpStatusCode.Created);

        // A directory update by the clerk leaves the personal group untouched.
        (await clerk.PutAsync($"{co.Base}/employees/{e}", Emp(co.HeadOffice, "E001", name: "Renamed"))).EnsureOk();
        Assert.Equal("ABCPE1234F", S((await co.Admin.GetAsync($"{co.Base}/employees/{e}")).Body!["personal"]!, "pan"));

        // Roles without hr.view see nothing.
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.GetAsync($"{co.Base}/employees")).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.GetAsync($"{co.Base}/employees/{e}")).Status);
    }

    [PgFact]
    public async Task Personal_identifiers_are_validated()
    {
        var co = await fx.NewCompanyAsync();
        async Task<string?> Code(object personal, string code) =>
            (await co.Admin.PostAsync($"{co.Base}/employees", Emp(co.HeadOffice, code, personal: personal))).Code;

        Assert.Equal("employee.pan", await Code(Personal(pan: "ABC1234"), "V1"));
        Assert.Equal("employee.uan", await Code(Personal(uan: "12345"), "V2"));
        Assert.Equal("employee.ifsc", await Code(Personal(ifsc: "HDFC1001234"), "V3"));
        Assert.Equal("employee.bank_account", await Code(Personal(account: "12-34"), "V4"));
        Assert.Equal("employee.bank", await Code(Personal(account: null), "V5"));
        Assert.Equal("employee.dob", await Code(new { dateOfBirth = "2026-05-01" }, "V6"));

        (await co.Admin.PostAsync($"{co.Base}/employees", Emp(co.HeadOffice, "OK1", personal: Personal(pan: "abcpe1234f")))).EnsureStatus(HttpStatusCode.Created);
        Assert.Equal("employee.duplicate_pan", await Code(Personal(pan: "ABCPE1234F"), "OK2"));
    }

    [PgFact]
    public async Task Managers_must_be_active_and_reporting_lines_cannot_form_a_cycle()
    {
        var co = await fx.NewCompanyAsync();
        var a = Id((await co.Admin.PostAsync($"{co.Base}/employees", Emp(co.HeadOffice, "A"))).Body!);
        var b = Id((await co.Admin.PostAsync($"{co.Base}/employees", Emp(co.HeadOffice, "B", manager: a))).Body!);
        var c = Id((await co.Admin.PostAsync($"{co.Base}/employees", Emp(co.HeadOffice, "C", manager: b))).Body!);

        Assert.Equal("employee.manager", (await co.Admin.PutAsync($"{co.Base}/employees/{a}", Emp(co.HeadOffice, "A", manager: c))).Code);
        Assert.Equal("employee.manager", (await co.Admin.PutAsync($"{co.Base}/employees/{a}", Emp(co.HeadOffice, "A", manager: a))).Code);

        (await co.Admin.PostAsync($"{co.Base}/employees/{c}/exit", new { exitDate = "2026-09-30", reason = "Resignation" })).EnsureOk();
        Assert.Equal("employee.manager", (await co.Admin.PostAsync($"{co.Base}/employees", Emp(co.HeadOffice, "D", manager: c))).Code);
    }

    [PgFact]
    public async Task Organisational_changes_are_recorded_in_history()
    {
        var co = await fx.NewCompanyAsync();
        var dept = Id((await co.Admin.PostAsync($"{co.Base}/departments", new { code = "FIN", name = "Finance" })).Body!);
        var e = Id((await co.Admin.PostAsync($"{co.Base}/employees", Emp(co.HeadOffice, "E1"))).Body!);

        // A name-only change writes no history entry.
        (await co.Admin.PutAsync($"{co.Base}/employees/{e}", Emp(co.HeadOffice, "E1", name: "Name Changed"))).EnsureOk();
        Assert.Single((await co.Admin.GetAsync($"{co.Base}/employees/{e}/history")).Body!.AsArray());

        (await co.Admin.PutAsync($"{co.Base}/employees/{e}", Emp(co.HeadOffice, "E1", department: dept, changeDate: "2026-07-01"))).EnsureOk();
        var hist = (await co.Admin.GetAsync($"{co.Base}/employees/{e}/history")).Body!.AsArray();
        Assert.Equal(2, hist.Count);
        var changed = hist.Single(h => S(h!, "type") == "Changed")!;
        Assert.Equal("2026-07-01", S(changed, "effectiveDate"));
        Assert.Contains("Finance", S(changed, "details"));
    }

    [PgFact]
    public async Task Exit_and_reinstatement_follow_date_rules()
    {
        var co = await fx.NewCompanyAsync();
        var e = Id((await co.Admin.PostAsync($"{co.Base}/employees", Emp(co.HeadOffice, "E1", joining: "2026-06-01"))).Body!);
        var url = $"{co.Base}/employees/{e}";

        Assert.Equal("employee.exit_date", (await co.Admin.PostAsync($"{url}/exit", new { exitDate = "2026-05-31", reason = "Resignation" })).Code);
        Assert.Equal("employee.not_exited", (await co.Admin.PostAsync($"{url}/reinstate", new { effectiveDate = "2026-07-01" })).Code);

        var ex = await co.Admin.PostAsync($"{url}/exit", new { exitDate = "2026-08-31", reason = "Resignation", notes = "Moved city" });
        ex.EnsureOk();
        Assert.Equal("Exited", S(ex.Body!, "status"));
        Assert.Equal("employee.already_exited", (await co.Admin.PostAsync($"{url}/exit", new { exitDate = "2026-09-30", reason = "Resignation" })).Code);

        var exited = (await co.Admin.GetAsync($"{co.Base}/employees?status=Exited")).Body!["items"]!.AsArray();
        Assert.Single(exited);
        Assert.Empty((await co.Admin.GetAsync($"{co.Base}/employees?status=Active")).Body!["items"]!.AsArray());

        Assert.Equal("employee.reinstate_date", (await co.Admin.PostAsync($"{url}/reinstate", new { effectiveDate = "2026-08-30" })).Code);
        var back = await co.Admin.PostAsync($"{url}/reinstate", new { effectiveDate = "2026-10-01" });
        back.EnsureOk();
        Assert.Equal("Active", S(back.Body!, "status"));
        Assert.Null(back.Body!["exitDate"]);

        var types = (await co.Admin.GetAsync($"{url}/history")).Body!.AsArray().Select(h => S(h!, "type")).ToList();
        Assert.Equal(3, types.Count);
        Assert.Contains("Joined", types);
        Assert.Contains("Exited", types);
        Assert.Contains("Reinstated", types);
    }

    [PgFact]
    public async Task Audit_log_does_not_contain_personal_values()
    {
        var co = await fx.NewCompanyAsync();
        var e = Id((await co.Admin.PostAsync($"{co.Base}/employees", Emp(co.HeadOffice, "E1", personal: Personal()))).Body!);
        (await co.Admin.PutAsync($"{co.Base}/employees/{e}", Emp(co.HeadOffice, "E1", personal: Personal(account: "50100099999999")))).EnsureOk();
        var logs = await co.Admin.GetAsync($"{co.Base}/audit-logs?entityType=Employee&entityId={e}");
        logs.EnsureOk();
        var actions = logs.Body!["items"]!.AsArray().Select(a => S(a!, "action")).ToList();
        Assert.Contains("employee.created", actions);
        Assert.Contains("employee.updated", actions);
        foreach (var secret in new[] { "ABCPE1234F", "50100012345678", "50100099999999", "HDFC0001234", "100200300400", "1990-05-10", "home@example.test" })
            Assert.DoesNotContain(secret, logs.Body!.ToJsonString());
    }

    [PgFact]
    public async Task Branch_scoped_hr_user_sees_only_their_branch()
    {
        var co = await fx.NewCompanyAsync();
        var blr = Id((await co.Admin.PostAsync($"{co.Base}/branches", new { code = "BLR", name = "Bengaluru" })).Body!);
        var ho = Id((await co.Admin.PostAsync($"{co.Base}/employees", Emp(co.HeadOffice, "HO1"))).Body!);
        (await co.Admin.PostAsync($"{co.Base}/employees", Emp(blr, "BLR1"))).EnsureStatus(HttpStatusCode.Created);

        var email = $"h{Guid.NewGuid():N}@test.rajex";
        (await co.Admin.PostAsync($"{co.Base}/users", new { email, fullName = "Branch HR", initialPassword = ApiFixture.UserPassword,
            roles = new[] { new { roleId = co.Roles["HR"], branchId = (Guid?)blr } } })).EnsureOk();
        var hr = await fx.LoginAsync(email, ApiFixture.UserPassword);

        var items = (await hr.GetAsync($"{co.Base}/employees")).Body!["items"]!.AsArray();
        Assert.Equal("BLR1", S(Assert.Single(items)!, "code"));
        Assert.Equal(HttpStatusCode.NotFound, (await hr.GetAsync($"{co.Base}/employees/{ho}")).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await hr.PostAsync($"{co.Base}/employees", Emp(co.HeadOffice, "HO2"))).Status);
    }

    [PgFact]
    public async Task Employment_history_is_append_only_in_the_database()
    {
        var co = await fx.NewCompanyAsync();
        var e = Id((await co.Admin.PostAsync($"{co.Base}/employees", Emp(co.HeadOffice, "E1"))).Body!);
        await using var conn = new NpgsqlConnection(fx.ConnectionString);
        await conn.OpenAsync();
        foreach (var sql in new[]
        {
            $"UPDATE employment_events SET effective_date = '2020-01-01' WHERE employee_id = '{e}'",
            $"DELETE FROM employment_events WHERE employee_id = '{e}'",
        })
        {
            var ex = await Assert.ThrowsAsync<PostgresException>(() => new NpgsqlCommand(sql, conn).ExecuteNonQueryAsync());
            Assert.Contains("append-only", ex.MessageText);
        }
    }
}
