using System.Net;
using System.Text.Json.Nodes;

namespace Rajex.Tests.Integration;

/// <summary>HRMS, CRM and project dashboards (modules 10, 13, 14).</summary>
[Collection("api")]
public class Phase3OverviewTests(ApiFixture fx)
{
    private static Guid Id(JsonNode n) => n["id"]!.GetValue<Guid>();
    private static string S(JsonNode n, string p) => n[p]!.GetValue<string>();
    private static decimal? D(JsonNode n, string p) => n[p]?.GetValue<decimal>();
    private static JsonNode Ok(ApiResult r) { r.EnsureOk(); return r.Body!; }
    private static JsonNode Kpi(JsonNode o, string key) => o["kpis"]!.AsArray().Single(k => S(k!, "key") == key)!;
    private static int Count(JsonNode list, string name) => list.AsArray().Single(x => S(x!, "name") == name)!["count"]!.GetValue<int>();

    [PgFact]
    public async Task Hr_dashboard_counts_headcount_movements_and_hides_payroll_without_permission()
    {
        var co = await fx.NewCompanyAsync(requireApproval: false);
        var ops = Id(Ok(await co.Admin.PostAsync($"{co.Base}/departments", new { code = "OPS", name = "Operations" })));
        object Emp(string code, string joining, Guid? dept) => new
        {
            branchId = co.HeadOffice, code, name = $"Emp {code}", departmentId = dept, employmentType = "Permanent", dateOfJoining = joining,
            workEmail = $"{code.ToLowerInvariant()}@work.test",
        };
        foreach (var (code, joining, dept) in new[] { ("E1", "2026-04-01", (Guid?)ops), ("E2", "2026-05-10", ops), ("E3", "2026-06-05", null), ("E4", "2026-06-20", ops) })
            Assert.Equal(HttpStatusCode.Created, (await co.Admin.PostAsync($"{co.Base}/employees", Emp(code, joining, dept))).Status);
        var e2 = Id(Ok(await co.Admin.GetAsync($"{co.Base}/employees"))["items"]!.AsArray().Single(e => S(e!, "code") == "E2")!);
        Ok(await co.Admin.PostAsync($"{co.Base}/employees/{e2}/exit", new { exitDate = "2026-06-30", reason = "Resignation" }));

        var o = Ok(await co.Admin.GetAsync($"{co.Base}/overview/hr?month=2026-06"));
        // June: E1, E3, E4 on the rolls at 30 June (E2 left that day); May end: E1, E2.
        Assert.Equal(3m, D(Kpi(o, "headcount"), "value"));
        Assert.Equal(2m, D(Kpi(o, "headcount"), "previous"));
        Assert.Equal(2m, D(Kpi(o, "joiners"), "value"));
        Assert.Equal(1m, D(Kpi(o, "exits"), "value"));
        Assert.Equal(40m, D(Kpi(o, "attrition"), "value"));   // 1 ÷ ((2 + 3) / 2)
        Assert.Equal(2, Count(o["departments"]!, "Operations"));
        Assert.Equal(1, Count(o["departments"]!, "No department"));
        Assert.Equal(3, o["movements"]!.AsArray().Count);
        Assert.True(o["showsPayroll"]!.GetValue<bool>());
        Assert.Contains(o["kpis"]!.AsArray(), k => S(k!, "key") == "payroll-gross");
        // Nobody is marked today, so everyone on the rolls today is "not marked" (never assumed present).
        Assert.Equal(0, o["today"]!["present"]!.GetValue<int>());
        Assert.Equal(3, o["today"]!["notMarked"]!.GetValue<int>());

        // A role with hr.view but not payroll.view sees no payroll figure; a role without hr.view is refused.
        Ok(await co.Admin.PostAsync($"{co.Base}/roles", new { name = "HR clerk", permissions = new[] { "company.view", "hr.view" } }));
        await co.LoadAsync();
        var clerk = (await co.UserAsync("HR clerk")).Api;
        var limited = Ok(await clerk.GetAsync($"{co.Base}/overview/hr?month=2026-06"));
        Assert.False(limited["showsPayroll"]!.GetValue<bool>());
        Assert.DoesNotContain(limited["kpis"]!.AsArray(), k => S(k!, "key") == "payroll-gross");
        Assert.Equal(HttpStatusCode.Forbidden, (await (await co.UserAsync("Sales")).Api.GetAsync($"{co.Base}/overview/hr")).Status);
    }

    [PgFact]
    public async Task Crm_dashboard_shows_funnel_win_rate_and_due_follow_ups()
    {
        var co = await fx.NewCompanyAsync(requireApproval: false);
        async Task<Guid> Lead(string code, string stage, decimal value, int prob, string source) => Id(Ok(await co.Admin.PostAsync($"{co.Base}/crm/leads", new
        {
            code, name = $"Lead {code}", companyName = "Prospect Ltd", stateCode = "33", source, stage, expectedValue = value, probabilityPercent = prob,
            lostReason = stage == "Lost" ? "Price" : null,
        })));
        var open1 = await Lead("L1", "Qualified", 100000m, 50, "Web");
        await Lead("L2", "Proposal", 50000m, 80, "Web");
        await Lead("L3", "Won", 70000m, 100, "Referral");
        await Lead("L4", "Lost", 30000m, 0, "Referral");
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        Ok(await co.Admin.PostAsync($"{co.Base}/crm/leads/{open1}/activities", new { kind = "Call", summary = "Discussed scope", nextFollowUp = today.AddDays(-1).ToString("yyyy-MM-dd") }));

        var o = Ok(await co.Admin.GetAsync($"{co.Base}/crm/overview"));
        Assert.Equal(4m, D(Kpi(o, "leads"), "value"));
        Assert.Equal(50m, D(Kpi(o, "win-rate"), "value"));
        Assert.Equal(150000m, D(o, "openPipeline"));
        Assert.Equal(90000m, D(o, "weightedPipeline"));   // 100000 × 50% + 50000 × 80%
        Assert.Equal(50m, D(o, "winRate"));
        Assert.Equal(1, o["funnel"]!.AsArray().Single(s => S(s!, "stage") == "Won")!["count"]!.GetValue<int>());
        Assert.Equal(2, Count(o["sources"]!, "Web"));
        var fu = Assert.Single(o["followUps"]!.AsArray())!;
        Assert.Equal("L1", S(fu, "leadCode"));
        Assert.True(fu["overdue"]!.GetValue<bool>());
        Assert.Single(o["recentActivities"]!.AsArray());

        Assert.Equal(HttpStatusCode.Forbidden, (await (await co.UserAsync("HR")).Api.GetAsync($"{co.Base}/crm/overview")).Status);
        Ok(await co.Admin.PutAsync($"{co.Base}/modules", new { disabled = new[] { "CRM" } }));
        Assert.NotEqual(HttpStatusCode.OK, (await co.Admin.GetAsync($"{co.Base}/crm/overview")).Status);
        Ok(await co.Admin.PutAsync($"{co.Base}/modules", new { disabled = Array.Empty<string>() }));
    }

    [PgFact]
    public async Task Project_dashboard_lists_the_timeline_and_flags_projects_at_risk()
    {
        var co = await fx.NewCompanyAsync(requireApproval: false);
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        string Day(int d) => today.AddDays(d).ToString("yyyy-MM-dd");
        async Task<Guid> Project(string code, string status, string start, string end) => Id(Ok(await co.Admin.PostAsync($"{co.Base}/projects", new
        {
            code, name = $"Project {code}", branchId = co.HeadOffice, status, startDate = start, targetEndDate = end, contractValue = 1000m, budgetCost = 500m,
        })));
        var late = await Project("P-LATE", "Active", Day(-60), Day(-5));
        var onTrack = await Project("P-OK", "Active", Day(-10), Day(60));
        await Project("P-DONE", "Completed", Day(-90), Day(-30));
        Ok(await co.Admin.PostAsync($"{co.Base}/projects/{onTrack}/tasks", new { code = "T1", title = "Design", startDate = Day(-10), dueDate = Day(5), plannedHours = 30m, percentComplete = 50, priority = "Medium", status = "InProgress" }));
        Ok(await co.Admin.PostAsync($"{co.Base}/projects/{onTrack}/tasks", new { code = "T2", title = "Build", startDate = Day(5), dueDate = Day(40), plannedHours = 10m, percentComplete = 0, priority = "Medium", status = "Todo" }));
        Ok(await co.Admin.PostAsync($"{co.Base}/projects/{onTrack}/milestones", new { title = "Design sign-off", dueDate = Day(10), billingAmount = 0m, isCompleted = false }));

        var o = Ok(await co.Admin.GetAsync($"{co.Base}/projects/overview"));
        Assert.Equal(2, Count(o["statuses"]!, "Active"));
        Assert.Equal(1, Count(o["statuses"]!, "Completed"));
        Assert.Equal(1, o["atRisk"]!.GetValue<int>());
        Assert.Equal(1, o["milestonesDue30"]!.GetValue<int>());
        var rows = o["timeline"]!.AsArray();
        Assert.Equal(2, rows.Count);   // completed projects are left off the timeline
        var ok = rows.Single(r => Id(r!) == onTrack)!;
        Assert.Equal(38, ok["percentComplete"]!.GetValue<int>());   // (30 × 50 + 10 × 0) ÷ 40 = 37.5
        Assert.False(ok["late"]!.GetValue<bool>());
        Assert.Single(ok["milestones"]!.AsArray());
        var lateRow = rows.Single(r => Id(r!) == late)!;
        Assert.True(lateRow["late"]!.GetValue<bool>());
        Assert.Null(lateRow["percentComplete"]);   // no tasks: unknown, not zero

        Assert.Equal(HttpStatusCode.Forbidden, (await (await co.UserAsync("HR")).Api.GetAsync($"{co.Base}/projects/overview")).Status);
    }
}
