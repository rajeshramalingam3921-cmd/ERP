using System.Net;
using System.Text.Json.Nodes;
using Npgsql;

namespace Rajex.Tests.Integration;

// June 2026 starts on a Monday; the company's default weekly off is Sunday (7, 14, 21, 28 June).
[Collection("api")]
public class AttendanceTests(ApiFixture fx)
{
    private static Guid Id(JsonNode n) => n["id"]!.GetValue<Guid>();
    private static decimal D(JsonNode n, string p) => n[p]!.GetValue<decimal>();
    private static string S(JsonNode n, string p) => n[p]!.GetValue<string>();

    private sealed record Ctx(CompanyCtx Co, Api Clerk, Api Approver, Guid Emp, Guid Paid, Guid Unpaid);

    private async Task<Ctx> SetupAsync(string joining = "2026-04-01", bool countNonWorking = false)
    {
        var co = await fx.NewCompanyAsync();
        var (clerk, _) = await co.UserAsync("HR");
        var (approver, _) = await co.UserAsync("HR");
        var emp = await co.Admin.PostAsync($"{co.Base}/employees", new
        {
            branchId = co.HeadOffice, code = "E1", name = "Leave Tester", employmentType = "Permanent", dateOfJoining = joining,
        });
        emp.EnsureStatus(HttpStatusCode.Created);
        var paid = await co.Admin.PostAsync($"{co.Base}/leave-types", new
        {
            code = "CL", name = "Casual leave", isPaid = true, allowHalfDay = true, countNonWorkingDays = countNonWorking, allowNegativeBalance = false,
        });
        paid.EnsureOk();
        var unpaid = await co.Admin.PostAsync($"{co.Base}/leave-types", new
        {
            code = "LWP", name = "Leave without pay", isPaid = false, allowHalfDay = true, countNonWorkingDays = false, allowNegativeBalance = false,
        });
        unpaid.EnsureOk();
        return new(co, clerk, approver, Id(emp.Body!), Id(paid.Body!), Id(unpaid.Body!));
    }

    private static Task<ApiResult> Credit(Ctx c, decimal days, string kind = "Allocation", string date = "2026-04-01") =>
        c.Clerk.PostAsync($"{c.Co.Base}/leave-credits", new { employeeId = c.Emp, leaveTypeId = c.Paid, date, kind, days });

    private static Task<ApiResult> Apply(Ctx c, string from, string to, Guid? type = null, bool halfStart = false, bool halfEnd = false, Guid? emp = null) =>
        c.Clerk.PostAsync($"{c.Co.Base}/leave-applications", new
        {
            employeeId = emp ?? c.Emp, leaveTypeId = type ?? c.Paid, fromDate = from, toDate = to, halfDayStart = halfStart, halfDayEnd = halfEnd, reason = "Personal",
        });

    private static async Task<Guid> ApprovedAsync(Ctx c, string from, string to, Guid? type = null, bool halfStart = false, bool halfEnd = false)
    {
        var a = await Apply(c, from, to, type, halfStart, halfEnd);
        a.EnsureStatus(HttpStatusCode.Created);
        (await c.Approver.PostAsync($"{c.Co.Base}/leave-applications/{Id(a.Body!)}/approve", new { })).EnsureOk();
        return Id(a.Body!);
    }

    private static Task<ApiResult> Mark(Ctx c, string date, string? status, Guid? emp = null) =>
        c.Clerk.PostAsync($"{c.Co.Base}/attendance", new { marks = new[] { new { employeeId = emp ?? c.Emp, date, status } } });

    private static async Task<JsonNode> Balance(Ctx c) =>
        (await c.Co.Admin.GetAsync($"{c.Co.Base}/employees/{c.Emp}/leave-balances")).Body!.AsArray().Single(b => S(b!, "code") == "CL")!;

    [PgFact]
    public async Task Settings_and_holidays_are_configurable()
    {
        var c = await SetupAsync();
        var s = (await c.Co.Admin.GetAsync($"{c.Co.Base}/hr-settings")).Body!;
        Assert.Equal("Sunday", s["weeklyOffDays"]![0]!.GetValue<string>());
        Assert.Equal("Present", S(s, "unmarkedAttendance"));

        var upd = await c.Co.Admin.PutAsync($"{c.Co.Base}/hr-settings", new { weeklyOffDays = new[] { "Sunday", "Saturday" }, unmarkedAttendance = "Absent" });
        upd.EnsureOk();
        Assert.Equal(2, upd.Body!["weeklyOffDays"]!.AsArray().Count);
        var all = await c.Co.Admin.PutAsync($"{c.Co.Base}/hr-settings", new
        {
            weeklyOffDays = new[] { "Sunday", "Monday", "Tuesday", "Wednesday", "Thursday", "Friday", "Saturday" }, unmarkedAttendance = "Present",
        });
        Assert.Equal("hr.weekly_off", all.Code);

        (await c.Co.Admin.PostAsync($"{c.Co.Base}/holidays", new { date = "2026-08-15", name = "Independence Day" })).EnsureOk();
        Assert.Equal(HttpStatusCode.Conflict, (await c.Co.Admin.PostAsync($"{c.Co.Base}/holidays", new { date = "2026-08-15", name = "Again", branchId = c.Co.HeadOffice })).Status);
        var list = (await c.Co.Admin.GetAsync($"{c.Co.Base}/holidays?year=2026")).Body!.AsArray();
        Assert.Equal("Independence Day", S(Assert.Single(list)!, "name"));

        var (viewer, _) = await c.Co.UserAsync("Viewer");
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.GetAsync($"{c.Co.Base}/hr-settings")).Status);
        // Holidays and settings need hr.manage; a user with attendance rights alone cannot change them.
        (await c.Co.Admin.PostAsync($"{c.Co.Base}/roles", new { name = "Timekeeper", permissions = new[] { "company.view", "hr.view", "hr.attendance" } })).EnsureOk();
        await c.Co.LoadAsync();
        var (keeper, _) = await c.Co.UserAsync("Timekeeper");
        Assert.Equal(HttpStatusCode.Forbidden, (await keeper.PutAsync($"{c.Co.Base}/hr-settings", new { weeklyOffDays = Array.Empty<string>(), unmarkedAttendance = "Present" })).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await keeper.PostAsync($"{c.Co.Base}/holidays", new { date = "2026-10-02", name = "X" })).Status);
    }

    [PgFact]
    public async Task Leave_types_have_unique_codes_and_paid_status_is_fixed_once_used()
    {
        var c = await SetupAsync();
        var dup = await c.Co.Admin.PostAsync($"{c.Co.Base}/leave-types", new { code = "cl", name = "Dup", isPaid = true, allowHalfDay = true });
        Assert.Equal(HttpStatusCode.Conflict, dup.Status);
        (await Credit(c, 2)).EnsureOk();
        var flip = await c.Co.Admin.PutAsync($"{c.Co.Base}/leave-types/{c.Paid}", new { code = "CL", name = "Casual leave", isPaid = false, allowHalfDay = true });
        Assert.Equal("leave_type.in_use", flip.Code);
        Assert.Equal("leave.unpaid_type", (await c.Clerk.PostAsync($"{c.Co.Base}/leave-credits",
            new { employeeId = c.Emp, leaveTypeId = c.Unpaid, date = "2026-04-01", kind = "Allocation", days = 1 })).Code);
        Assert.Equal("leave.credit_days", (await Credit(c, 0.3m)).Code);
        Assert.Equal("leave.credit_days", (await Credit(c, -1)).Code);
        Assert.Equal("leave.insufficient", (await Credit(c, -3, "Adjustment")).Code);
        (await Credit(c, -0.5m, "Adjustment")).EnsureOk();
        Assert.Equal(1.5m, D(await Balance(c), "balance"));
    }

    [PgFact]
    public async Task Leave_draws_on_the_balance_needs_a_second_person_to_approve_and_cancelling_restores_it()
    {
        var c = await SetupAsync();
        (await Credit(c, 2)).EnsureOk();

        Assert.Equal("leave.insufficient", (await Apply(c, "2026-06-01", "2026-06-03")).Code);
        var a = await Apply(c, "2026-06-01", "2026-06-02");
        a.EnsureStatus(HttpStatusCode.Created);
        Assert.Equal(2m, D(a.Body!, "days"));
        Assert.Equal("Pending", S(a.Body!, "status"));
        // The pending days are reserved.
        Assert.Equal("leave.insufficient", (await Apply(c, "2026-06-03", "2026-06-03")).Code);
        var bal = await Balance(c);
        Assert.Equal(2m, D(bal, "balance"));
        Assert.Equal(0m, D(bal, "available"));

        var id = Id(a.Body!);
        Assert.Equal("leave.self_approval", (await c.Clerk.PostAsync($"{c.Co.Base}/leave-applications/{id}/approve", new { })).Code);
        (await c.Approver.PostAsync($"{c.Co.Base}/leave-applications/{id}/approve", new { note = "OK" })).EnsureOk();
        Assert.Equal("leave.not_pending", (await c.Approver.PostAsync($"{c.Co.Base}/leave-applications/{id}/approve", new { })).Code);
        Assert.Equal(0m, D(await Balance(c), "balance"));

        (await c.Approver.PostAsync($"{c.Co.Base}/leave-applications/{id}/cancel", new { note = "Plans changed" })).EnsureOk();
        Assert.Equal(2m, D(await Balance(c), "balance"));
        var kinds = (await c.Co.Admin.GetAsync($"{c.Co.Base}/employees/{c.Emp}/leave-ledger")).Body!.AsArray().Select(l => S(l!, "kind")).ToList();
        Assert.Equal(["Allocation", "Taken", "Reversal"], kinds);

        var r = await Apply(c, "2026-06-03", "2026-06-03");
        Assert.Equal("leave.reason", (await c.Approver.PostAsync($"{c.Co.Base}/leave-applications/{Id(r.Body!)}/reject", new { })).Code);
        var rej = await c.Approver.PostAsync($"{c.Co.Base}/leave-applications/{Id(r.Body!)}/reject", new { note = "Busy period" });
        rej.EnsureOk();
        Assert.Equal("Rejected", S(rej.Body!, "status"));
    }

    [PgFact]
    public async Task Leave_days_skip_weekly_offs_and_holidays_and_count_half_days()
    {
        var c = await SetupAsync();
        (await c.Co.Admin.PostAsync($"{c.Co.Base}/holidays", new { date = "2026-06-08", name = "Local festival" })).EnsureOk();
        (await Credit(c, 10)).EnsureOk();
        // Fri 5, Sat 6, (Sun 7 off), (Mon 8 holiday), Tue 9.
        Assert.Equal(3m, D((await Apply(c, "2026-06-05", "2026-06-09")).Body!, "days"));
        Assert.Equal(1.5m, D((await Apply(c, "2026-06-10", "2026-06-11", halfStart: true)).Body!, "days"));
        Assert.Equal(0.5m, D((await Apply(c, "2026-06-12", "2026-06-12", halfEnd: true)).Body!, "days"));
        Assert.Equal("leave.no_days", (await Apply(c, "2026-06-14", "2026-06-14")).Code);
        Assert.Equal("leave.half_day", (await Apply(c, "2026-06-15", "2026-06-15", halfStart: true, halfEnd: true)).Code);
        Assert.Equal("leave.overlap", (await Apply(c, "2026-06-09", "2026-06-10")).Code);
        Assert.Equal("leave.dates", (await Apply(c, "2026-06-20", "2026-06-19")).Code);
        Assert.Equal("leave.employment", (await Apply(c, "2026-03-31", "2026-03-31")).Code);

        var sandwich = await SetupAsync(countNonWorking: true);
        (await Credit(sandwich, 10)).EnsureOk();
        Assert.Equal(5m, D((await Apply(sandwich, "2026-06-05", "2026-06-09")).Body!, "days"));
    }

    [PgFact]
    public async Task Attendance_marks_respect_calendar_leave_and_employment()
    {
        var c = await SetupAsync(joining: "2026-06-03");
        (await Credit(c, 5)).EnsureOk(); // dated before joining: allocations may precede it
        Assert.Equal("attendance.non_working", (await Mark(c, "2026-06-07", "Absent")).Code);
        Assert.Equal("attendance.employment", (await Mark(c, "2026-06-02", "Present")).Code);
        await ApprovedAsync(c, "2026-06-04", "2026-06-04");
        Assert.Equal("attendance.on_leave", (await Mark(c, "2026-06-04", "Absent")).Code);
        await ApprovedAsync(c, "2026-06-05", "2026-06-05", halfStart: true);
        Assert.Equal("attendance.on_leave", (await Mark(c, "2026-06-05", "HalfDay")).Code);
        (await Mark(c, "2026-06-05", "Absent")).EnsureOk();

        (await Mark(c, "2026-06-09", "Absent")).EnsureOk();
        Assert.Equal("leave.marked", (await Apply(c, "2026-06-09", "2026-06-09")).Code);
        var cleared = await Mark(c, "2026-06-09", null);
        cleared.EnsureOk();
        Assert.Equal(1, cleared.Body!["changed"]!.GetValue<int>());
        (await Apply(c, "2026-06-09", "2026-06-09")).EnsureStatus(HttpStatusCode.Created);

        var sheet = (await c.Clerk.GetAsync($"{c.Co.Base}/attendance?month=2026-06-01")).Body!;
        var row = Assert.Single(sheet["employees"]!.AsArray())!;
        Assert.Equal("2026-06-03", S(row, "employedFrom"));
        Assert.Equal(4, row["nonWorkingDates"]!.AsArray().Count); // 7, 14, 21, 28
        Assert.Equal(2, row["leave"]!.AsArray().Count);           // pending leave is not shown
        Assert.Single(row["marks"]!.AsArray());
    }

    [PgFact]
    public async Task Month_summary_works_out_loss_of_pay_and_locking_freezes_it()
    {
        var c = await SetupAsync(joining: "2026-06-10");
        (await Credit(c, 5)).EnsureOk();
        await ApprovedAsync(c, "2026-06-15", "2026-06-15", type: c.Unpaid);   // 1 unpaid
        (await Mark(c, "2026-06-16", "Absent")).EnsureOk();                    // 1 absent
        (await Mark(c, "2026-06-17", "HalfDay")).EnsureOk();                   // 0.5 present, 0.5 absent
        await ApprovedAsync(c, "2026-06-18", "2026-06-18", halfStart: true);   // 0.5 paid leave
        (await Mark(c, "2026-06-18", "Absent")).EnsureOk();                    // other half absent
        (await Mark(c, "2026-06-19", "OnDuty")).EnsureOk();                    // 1 present

        // Employed 10-30 June: 21 days, of which Sundays 14, 21, 28 are off; 18 working days.
        var s = (await c.Co.Admin.GetAsync($"{c.Co.Base}/attendance/summary?month=2026-06-01")).Body!;
        Assert.False(s["isLocked"]!.GetValue<bool>());
        var r = Assert.Single(s["rows"]!.AsArray())!;
        Assert.Equal(21, r["employedDays"]!.GetValue<int>());
        Assert.Equal(18m, D(r, "workingDays"));
        Assert.Equal(3m, D(r, "nonWorkingDays"));
        Assert.Equal(0.5m, D(r, "paidLeaveDays"));
        Assert.Equal(1m, D(r, "unpaidLeaveDays"));
        Assert.Equal(2m, D(r, "absentDays"));
        Assert.Equal(1.5m, D(r, "presentDays"));
        Assert.Equal(13m, D(r, "unmarkedDays"));
        Assert.Equal(3m, D(r, "lopDays"));
        Assert.Equal(18m, D(r, "payableDays"));

        // Counting unmarked days as absent changes loss of pay while the month is open.
        (await c.Co.Admin.PutAsync($"{c.Co.Base}/hr-settings", new { weeklyOffDays = new[] { "Sunday" }, unmarkedAttendance = "Absent" })).EnsureOk();
        Assert.Equal(16m, D((await c.Co.Admin.GetAsync($"{c.Co.Base}/attendance/summary?month=2026-06-01")).Body!["rows"]![0]!, "lopDays"));
        (await c.Co.Admin.PutAsync($"{c.Co.Base}/hr-settings", new { weeklyOffDays = new[] { "Sunday" }, unmarkedAttendance = "Present" })).EnsureOk();

        // Pending leave in the month blocks locking.
        var pending = await Apply(c, "2026-06-22", "2026-06-22");
        Assert.Equal("attendance.pending_leave", (await c.Approver.PostAsync($"{c.Co.Base}/attendance/months/2026-06-01/lock")).Code);
        (await c.Approver.PostAsync($"{c.Co.Base}/leave-applications/{Id(pending.Body!)}/reject", new { note = "No" })).EnsureOk();

        var locked = await c.Approver.PostAsync($"{c.Co.Base}/attendance/months/2026-06-01/lock");
        locked.EnsureOk();
        Assert.True(locked.Body!["isLocked"]!.GetValue<bool>());
        Assert.Equal(3m, D(locked.Body!["rows"]![0]!, "lopDays"));
        Assert.Equal("attendance.locked", (await c.Approver.PostAsync($"{c.Co.Base}/attendance/months/2026-06-01/lock")).Code);

        // Nothing touching the month can change.
        Assert.Equal("attendance.locked", (await Mark(c, "2026-06-23", "Absent")).Code);
        Assert.Equal("attendance.locked", (await Apply(c, "2026-06-30", "2026-07-01")).Code);
        Assert.Equal("attendance.locked", (await c.Co.Admin.PostAsync($"{c.Co.Base}/holidays", new { date = "2026-06-24", name = "Late holiday" })).Code);
        var approvedId = (await c.Co.Admin.GetAsync($"{c.Co.Base}/leave-applications?status=Approved")).Body!["items"]![0]!["id"]!.GetValue<Guid>();
        Assert.Equal("attendance.locked", (await c.Approver.PostAsync($"{c.Co.Base}/leave-applications/{approvedId}/cancel", new { })).Code);

        // The frozen figures ignore later setting changes.
        (await c.Co.Admin.PutAsync($"{c.Co.Base}/hr-settings", new { weeklyOffDays = new[] { "Sunday" }, unmarkedAttendance = "Absent" })).EnsureOk();
        Assert.Equal(3m, D((await c.Co.Admin.GetAsync($"{c.Co.Base}/attendance/summary?month=2026-06-01")).Body!["rows"]![0]!, "lopDays"));

        Assert.Equal("validation", (await c.Approver.PostAsync($"{c.Co.Base}/attendance/months/2026-06-01/unlock", new { reason = " " })).Code);
        var unlocked = await c.Approver.PostAsync($"{c.Co.Base}/attendance/months/2026-06-01/unlock", new { reason = "Correction" });
        unlocked.EnsureOk();
        Assert.False(unlocked.Body!["isLocked"]!.GetValue<bool>());
        Assert.Equal(16m, D(unlocked.Body!["rows"]![0]!, "lopDays"));
        (await Mark(c, "2026-06-23", "Absent")).EnsureOk();
    }

    [PgFact]
    public async Task Branch_restricted_users_cannot_lock_months_or_touch_other_branches()
    {
        var c = await SetupAsync();
        var blr = Id((await c.Co.Admin.PostAsync($"{c.Co.Base}/branches", new { code = "BLR", name = "Bengaluru" })).Body!);
        var email = $"h{Guid.NewGuid():N}@test.rajex";
        (await c.Co.Admin.PostAsync($"{c.Co.Base}/users", new { email, fullName = "Branch HR", initialPassword = ApiFixture.UserPassword,
            roles = new[] { new { roleId = c.Co.Roles["HR"], branchId = (Guid?)blr } } })).EnsureOk();
        var hr = await fx.LoginAsync(email, ApiFixture.UserPassword);

        Assert.Equal(HttpStatusCode.Forbidden, (await hr.PostAsync($"{c.Co.Base}/attendance/months/2026-06-01/lock")).Status);
        var mark = await hr.PostAsync($"{c.Co.Base}/attendance", new { marks = new[] { new { employeeId = c.Emp, date = "2026-06-01", status = "Absent" } } });
        Assert.Equal("attendance.employee", mark.Code);
        Assert.Equal(HttpStatusCode.NotFound, (await hr.GetAsync($"{c.Co.Base}/employees/{c.Emp}/leave-balances")).Status);
        Assert.Empty((await hr.GetAsync($"{c.Co.Base}/attendance?month=2026-06-01")).Body!["employees"]!.AsArray());
    }

    [PgFact]
    public async Task Leave_ledger_is_append_only_in_the_database()
    {
        var c = await SetupAsync();
        (await Credit(c, 2)).EnsureOk();
        await using var conn = new NpgsqlConnection(fx.ConnectionString);
        await conn.OpenAsync();
        foreach (var sql in new[]
        {
            $"UPDATE leave_ledger SET days = 20 WHERE employee_id = '{c.Emp}'",
            $"DELETE FROM leave_ledger WHERE employee_id = '{c.Emp}'",
        })
        {
            var ex = await Assert.ThrowsAsync<PostgresException>(() => new NpgsqlCommand(sql, conn).ExecuteNonQueryAsync());
            Assert.Contains("append-only", ex.MessageText);
        }
    }
}
