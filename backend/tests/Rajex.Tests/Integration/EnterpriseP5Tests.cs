using System.Net;
using System.Text.Json.Nodes;
using Npgsql;

namespace Rajex.Tests.Integration;

/// <summary>Enterprise upgrade, Phase 5: workforce, project WBS, supply chain, PLM, transport and service contracts.</summary>
[Collection("api")]
public class EnterpriseP5Tests(ApiFixture fx)
{
    private static Guid Id(JsonNode n) => n["id"]!.GetValue<Guid>();
    private static decimal D(JsonNode n, string p) => n[p]!.GetValue<decimal>();
    private static string S(JsonNode n, string p) => n[p]!.GetValue<string>();
    private static JsonNode Ok(ApiResult r) { if ((int)r.Status >= 300) Assert.Fail($"{r.Status} {r.Body}"); return r.Body!; }

    private static async Task<Guid> EmployeeAsync(CompanyCtx co, string code, string joined = "2026-04-01") =>
        Id(Ok(await co.Admin.PostAsync($"{co.Base}/employees", new { branchId = co.HeadOffice, code, name = $"Employee {code}", employmentType = "Permanent", dateOfJoining = joined })));

    [Fact]
    public async Task Timesheets_book_hours_to_wbs_with_second_person_approval_and_costing()
    {
        var co = await fx.NewCompanyAsync(requireApproval: false);
        var hr1 = (await co.UserAsync("HR")).Api;
        var hr2 = (await co.UserAsync("HR")).Api;
        var viewer = (await co.UserAsync("Viewer")).Api;
        var w = $"{co.Base}/workforce";
        var e1 = await EmployeeAsync(co, "E1");
        var e2 = await EmployeeAsync(co, "E2");

        // Shifts and roster: a later assignment ends the open one the day before.
        Assert.Equal("shift.break", (await hr1.PostAsync($"{w}/shifts", new { code = "G", name = "General", startTime = "09:00:00", endTime = "10:00:00", breakMinutes = 60 })).Code);
        var gen = Ok(await hr1.PostAsync($"{w}/shifts", new { code = "G", name = "General", startTime = "09:00:00", endTime = "18:00:00", breakMinutes = 60 }));
        Assert.Equal(8m, D(gen, "paidHours"));
        var night = Ok(await hr1.PostAsync($"{w}/shifts", new { code = "N", name = "Night", startTime = "22:00:00", endTime = "06:00:00", breakMinutes = 30 }));
        Assert.Equal(7.5m, D(night, "paidHours"));
        Assert.True(night["overnight"]!.GetValue<bool>());
        Ok(await hr1.PostAsync($"{w}/shift-assignments", new { employeeId = e1, shiftId = Id(gen), fromDate = "2026-06-01" }));
        Ok(await hr1.PostAsync($"{w}/shift-assignments", new { employeeId = e1, shiftId = Id(night), fromDate = "2026-06-15" }));
        Assert.Equal("shift.overlap", (await hr1.PostAsync($"{w}/shift-assignments", new { employeeId = e1, shiftId = Id(gen), fromDate = "2026-06-10", toDate = "2026-06-20" })).Code);
        var roster = Ok(await hr1.GetAsync($"{w}/roster?from=2026-06-01&to=2026-06-30"));
        var a = roster["employees"]!.AsArray().Single(r => r!["employeeId"]!.GetValue<Guid>() == e1)!["assignments"]!.AsArray();
        Assert.Equal("2026-06-14", S(a[0]!, "toDate"));
        Assert.Equal("N", S(a[1]!, "shiftCode"));

        // Project with WBS: 1.0 Design (40 h) and 1.1 Drawings under it (24 h).
        var proj = Id(Ok(await co.Admin.PostAsync($"{co.Base}/projects", new { code = "PLANT-1", name = "Plant extension", status = "Active", startDate = "2026-04-01" })));
        var wbs = $"{co.Base}/projects/{proj}/wbs";
        Assert.Equal(HttpStatusCode.Forbidden, (await hr1.PostAsync(wbs, new { code = "1.0", name = "Design", budgetHours = 40m, budgetCost = 0m })).Status);
        var rep = Ok(await co.Admin.PostAsync(wbs, new { code = "1.0", name = "Design", budgetHours = 40m, budgetCost = 20000m }));
        var design = Id(rep["elements"]![0]!);
        rep = Ok(await co.Admin.PostAsync(wbs, new { code = "1.1", name = "Drawings", parentId = design, budgetHours = 24m, budgetCost = 12000m }));
        var drawings = Id(rep["elements"]!.AsArray().Single(x => S(x!, "code") == "1.1")!);
        Assert.Equal("wbs.cycle", (await co.Admin.PutAsync($"{wbs}/{design}", new { code = "1.0", name = "Design", parentId = drawings, budgetHours = 40m, budgetCost = 0m })).Code);
        Assert.Equal("1.1", S(Ok(await hr1.GetAsync($"{w}/bookable-projects"))[0]!["wbs"]![1]!, "code"));

        // Costing rates: 500/h from April, 600/h from 8 June.
        Assert.Equal(HttpStatusCode.Forbidden, (await hr1.PostAsync($"{w}/employees/{e1}/cost-rates", new { effectiveFrom = "2026-04-01", ratePerHour = 500m })).Status);
        Ok(await co.Admin.PostAsync($"{w}/employees/{e1}/cost-rates", new { effectiveFrom = "2026-04-01", ratePerHour = 500m }));
        Ok(await co.Admin.PostAsync($"{w}/employees/{e1}/cost-rates", new { effectiveFrom = "2026-06-08", ratePerHour = 600m }));

        // Week of Monday 1 June: 8 h drawings Mon, 6 h design Tue, 2 h general Tue.
        object Sheet(Guid emp, string week, params object[] entries) => new { employeeId = emp, weekStart = week, entries };
        Assert.Equal("timesheet.week", (await hr1.PutAsync($"{w}/timesheets", Sheet(e1, "2026-06-02"))).Code);
        Assert.Equal("timesheet.date", (await hr1.PutAsync($"{w}/timesheets", Sheet(e1, "2026-06-01", new { workDate = "2026-06-08", projectId = proj, hours = 1m }))).Code);
        Assert.Equal("timesheet.day_total", (await hr1.PutAsync($"{w}/timesheets", Sheet(e1, "2026-06-01",
            new { workDate = "2026-06-01", projectId = proj, hours = 20m }, new { workDate = "2026-06-01", hours = 5m }))).Code);
        Assert.Equal("timesheet.wbs", (await hr1.PutAsync($"{w}/timesheets", Sheet(e1, "2026-06-01", new { workDate = "2026-06-01", wbsElementId = drawings, hours = 1m }))).Code);
        var ts = Ok(await hr1.PutAsync($"{w}/timesheets", Sheet(e1, "2026-06-01",
            new { workDate = "2026-06-01", projectId = proj, wbsElementId = drawings, hours = 8m, description = "GA drawings" },
            new { workDate = "2026-06-02", projectId = proj, wbsElementId = design, hours = 6m },
            new { workDate = "2026-06-02", hours = 2m, description = "Training" })));
        Assert.Equal(16m, D(ts, "totalHours"));
        Assert.Equal(14m, D(ts, "projectHours"));
        var tsId = Id(ts);
        Ok(await hr1.PostAsync($"{w}/timesheets/{tsId}/submit"));
        Assert.Equal("timesheet.state", (await hr1.PutAsync($"{w}/timesheets", Sheet(e1, "2026-06-01"))).Code);
        Assert.Equal("timesheet.self_approval", (await hr1.PostAsync($"{w}/timesheets/{tsId}/approve", new { })).Code);
        Assert.Equal(14m, D(Ok(await co.Admin.GetAsync(wbs)), "pendingHours"));

        // Rejected, corrected, resubmitted, approved by the other HR user.
        Assert.Equal("Rejected", S(Ok(await hr2.PostAsync($"{w}/timesheets/{tsId}/reject", new { reason = "Tuesday design hours look high" })), "status"));
        ts = Ok(await hr1.PutAsync($"{w}/timesheets", Sheet(e1, "2026-06-01",
            new { workDate = "2026-06-01", projectId = proj, wbsElementId = drawings, hours = 8m },
            new { workDate = "2026-06-02", projectId = proj, wbsElementId = design, hours = 4m })));
        Assert.Equal("Draft", S(ts, "status"));
        Ok(await hr1.PostAsync($"{w}/timesheets/{tsId}/submit"));
        Assert.Equal("Approved", S(Ok(await hr2.PostAsync($"{w}/timesheets/{tsId}/approve", new { note = "ok" })), "status"));

        // Week of 8 June at the new rate: 10 h drawings. E2 has no rate: 3 h on the project without WBS stay uncosted.
        var t2 = Id(Ok(await hr1.PutAsync($"{w}/timesheets", Sheet(e1, "2026-06-08", new { workDate = "2026-06-09", projectId = proj, wbsElementId = drawings, hours = 10m }))));
        Ok(await hr1.PostAsync($"{w}/timesheets/{t2}/submit"));
        Ok(await hr2.PostAsync($"{w}/timesheets/{t2}/approve", new { }));
        var t3 = Id(Ok(await hr2.PutAsync($"{w}/timesheets", Sheet(e2, "2026-06-08", new { workDate = "2026-06-10", projectId = proj, hours = 3m }))));
        Ok(await hr2.PostAsync($"{w}/timesheets/{t3}/submit"));
        Ok(await hr1.PostAsync($"{w}/timesheets/{t3}/approve", new { }));

        var report = Ok(await co.Admin.GetAsync(wbs));
        var d = report["elements"]!.AsArray().Single(x => S(x!, "code") == "1.0")!;
        var dr = report["elements"]!.AsArray().Single(x => S(x!, "code") == "1.1")!;
        Assert.Equal(18m, D(dr, "totalHours"));                 // 8 + 10
        Assert.Equal(10000m, D(dr, "totalLabourCost"));         // 8×500 + 10×600
        Assert.Equal(4m, D(d, "ownHours"));
        Assert.Equal(22m, D(d, "totalHours"));                  // own 4 + drawings 18
        Assert.Equal(12000m, D(d, "totalLabourCost"));          // 4×500 + 10000
        Assert.Equal(64m, D(d, "totalBudgetHours"));
        Assert.Equal(3m, D(report, "unassignedHours"));
        Assert.Equal(25m, D(report, "projectHours"));
        Assert.Equal(3m, D(report, "uncostedHours"));
        Assert.Equal(0m, D(report, "pendingHours"));
        // The viewer sees hours but not payroll costs.
        var vr = Ok(await viewer.GetAsync(wbs));
        Assert.False(vr["costVisible"]!.GetValue<bool>());
        Assert.Null(vr["elements"]![0]!["totalLabourCost"]);

        await using var conn = new NpgsqlConnection(fx.ConnectionString);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand("UPDATE timesheet_entries SET hours = 1 WHERE timesheet_id = @id", conn);
        cmd.Parameters.AddWithValue("id", tsId);
        Assert.Contains("ledger_integrity", (await Assert.ThrowsAsync<PostgresException>(() => cmd.ExecuteNonQueryAsync())).MessageText);
    }

    [Fact]
    public async Task Training_records_expire_by_course_validity_and_are_only_voided()
    {
        var co = await fx.NewCompanyAsync(requireApproval: false);
        var hr = (await co.UserAsync("HR")).Api;
        var w = $"{co.Base}/workforce";
        var e1 = await EmployeeAsync(co, "E1", "2024-01-01");
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        string Iso(DateOnly x) => x.ToString("yyyy-MM-dd");

        Assert.Equal("course.validity", (await hr.PostAsync($"{w}/courses", new { code = "FORK", name = "Forklift", validityMonths = 0 })).Code);
        var fork = Id(Ok(await hr.PostAsync($"{w}/courses", new { code = "FORK", name = "Forklift operation", validityMonths = 12 })));
        var induct = Id(Ok(await hr.PostAsync($"{w}/courses", new { code = "IND", name = "Induction" })));

        var old = Ok(await hr.PostAsync($"{w}/training", new { employeeId = e1, courseId = fork, completedOn = Iso(today.AddMonths(-13)), passed = true, certificateNo = "F-1" }));
        Assert.Equal("Expired", S(old, "state"));
        var renewed = Ok(await hr.PostAsync($"{w}/training", new { employeeId = e1, courseId = fork, completedOn = Iso(today.AddMonths(-12).AddDays(20)), passed = true }));
        Assert.Equal("Expiring", S(renewed, "state"));
        var ind = Ok(await hr.PostAsync($"{w}/training", new { employeeId = e1, courseId = induct, completedOn = Iso(today.AddDays(-5)), passed = true }));
        Assert.Equal("Valid", S(ind, "state"));
        Assert.Null(ind["expiresOn"]);
        Assert.Equal("course.validity_locked", (await hr.PutAsync($"{w}/courses/{fork}", new { code = "FORK", name = "Forklift operation", validityMonths = 24 })).Code);

        // Only the latest forklift record counts in the expiry list.
        var due = Ok(await hr.GetAsync($"{w}/training?expiringBy={Iso(today.AddDays(30))}")).AsArray();
        Assert.Single(due);
        Assert.Equal(Id(renewed), Id(due[0]!));

        Assert.Equal("Voided", S(Ok(await hr.PostAsync($"{w}/training/{Id(renewed)}/void", new { reason = "Wrong employee" })), "state"));
        due = Ok(await hr.GetAsync($"{w}/training?expiringBy={Iso(today.AddDays(30))}")).AsArray();
        Assert.Equal(Id(old), Id(due[0]!));

        await using var conn = new NpgsqlConnection(fx.ConnectionString);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand("UPDATE training_records SET passed = false WHERE id = @id", conn);
        cmd.Parameters.AddWithValue("id", Id(ind));
        Assert.Contains("ledger_integrity", (await Assert.ThrowsAsync<PostgresException>(() => cmd.ExecuteNonQueryAsync())).MessageText);
    }
}
