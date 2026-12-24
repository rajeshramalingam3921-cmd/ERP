using Microsoft.EntityFrameworkCore;
using Rajex.Domain.Crm;
using Rajex.Domain.Enterprise;
using Rajex.Domain.Hr;
using Rajex.Domain.Identity;
using Rajex.Infrastructure.Persistence;

namespace Rajex.Infrastructure.Services.Overview;

public record NamedCount([property: ServerText] string Name, int Count);
public record HrToday(DateOnly Date, int Present, int OnLeave, int Absent, int NotMarked);
public record HrJoinerRow(Guid Id, string Code, string Name, string? Department, DateOnly Date, string Kind);
public record HrOverview(OverviewPeriod Period, IReadOnlyList<Kpi> Kpis, HrToday Today, IReadOnlyList<NamedCount> Departments,
    IReadOnlyList<NamedCount> EmploymentTypes, IReadOnlyList<HrJoinerRow> Movements, int OpenRequisitions, IReadOnlyList<NamedCount> Candidates,
    bool ShowsPayroll);

/// <summary>
/// HRMS dashboard (10). Headcount is employees who had joined by the month end and had not left by then. Today's figures come from the
/// attendance marked for today and approved leave covering today; employees with neither are "not marked", never assumed present.
/// Payroll cost (gross of approved payroll runs) is shown only to people with payroll.view.
/// </summary>
public class HrOverviewService(RajexDbContext db)
{
    public async Task<HrOverview> GetAsync(Actor actor, string? month, CancellationToken ct = default)
    {
        actor.Require(Permissions.HrView);
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var p = OverviewSupport.Period(month, today);
        var c = actor.CompanyId;
        var eq = db.Employees.AsNoTracking().Where(e => e.CompanyId == c);
        if (actor.BranchScope is { } scope) eq = eq.Where(e => scope.Contains(e.BranchId));
        var emps = await eq.Select(e => new { e.Id, e.Code, e.Name, e.DepartmentId, e.EmploymentType, e.DateOfJoining, e.ExitDate, e.Status }).ToListAsync(ct);
        bool ActiveOn(DateOnly d, DateOnly joined, DateOnly? exit) => joined <= d && (exit is null || exit.Value > d);

        var headcount = p.MonthStarts.Select(m => (decimal?)emps.Count(e => ActiveOn(OverviewSupport.End(m), e.DateOfJoining, e.ExitDate))).ToList();
        var joiners = OverviewSupport.Monthly(p, emps.Select(e => (e.DateOfJoining, 1m)));
        var exits = OverviewSupport.Monthly(p, emps.Where(e => e.ExitDate is not null).Select(e => (e.ExitDate!.Value, 1m)));
        var attrition = p.MonthStarts.Select((m, i) =>
        {
            var opening = emps.Count(e => ActiveOn(m.AddDays(-1), e.DateOfJoining, e.ExitDate));
            var avg = (opening + (headcount[i] ?? 0)) / 2m;
            return OverviewSupport.Percent(exits[i] ?? 0, avg);
        }).ToList();
        var kpis = new List<Kpi>
        {
            OverviewSupport.FromTrend("headcount", "Headcount", "count", headcount, "Employees on the rolls at the month end"),
            OverviewSupport.FromTrend("joiners", "New joiners", "count", joiners),
            OverviewSupport.FromTrend("exits", "Exits", "count", exits),
            OverviewSupport.FromTrend("attrition", "Attrition", "percent", attrition, "Exits ÷ average headcount for the month"),
        };
        var showsPayroll = actor.Has(Permissions.PayrollView);
        if (showsPayroll)
        {
            var start = p.MonthStarts[0];
            var runs = await db.PayrollRuns.AsNoTracking().Where(r => r.CompanyId == c && r.Status == Domain.Hr.PayrollRunStatus.Approved && r.Month >= start && r.Month <= p.To)
                .Select(r => new { r.Month, r.Gross }).ToListAsync(ct);
            kpis.Add(OverviewSupport.FromTrend("payroll-gross", "Payroll gross", "inr", OverviewSupport.Monthly(p, runs.Select(r => (r.Month, r.Gross))),
                "Approved payroll runs, whole company"));
        }

        // Today, among employees on the rolls today.
        var activeToday = emps.Where(e => ActiveOn(today, e.DateOfJoining, e.ExitDate)).Select(e => e.Id).ToList();
        var marks = await db.AttendanceEntries.AsNoTracking().Where(a => a.CompanyId == c && a.Date == today && activeToday.Contains(a.EmployeeId))
            .Select(a => new { a.EmployeeId, a.Status }).ToListAsync(ct);
        var onLeave = await db.LeaveApplications.AsNoTracking().Where(l => l.CompanyId == c && l.Status == LeaveStatus.Approved && l.FromDate <= today && l.ToDate >= today
            && activeToday.Contains(l.EmployeeId)).Select(l => l.EmployeeId).Distinct().ToListAsync(ct);
        var present = marks.Count(m => m.Status is AttendanceStatus.Present or AttendanceStatus.OnDuty or AttendanceStatus.HalfDay);
        var absent = marks.Count(m => m.Status == AttendanceStatus.Absent);
        var accounted = marks.Select(m => m.EmployeeId).Concat(onLeave).ToHashSet();
        var todayBlock = new HrToday(today, present, onLeave.Count, absent, activeToday.Count(id => !accounted.Contains(id)));

        var end = p.To;
        var depts = await db.Departments.AsNoTracking().Where(d => d.CompanyId == c).ToDictionaryAsync(d => d.Id, d => d.Name, ct);
        var activeAtEnd = emps.Where(e => ActiveOn(end, e.DateOfJoining, e.ExitDate)).ToList();
        var byDept = activeAtEnd.GroupBy(e => e.DepartmentId is { } d && depts.TryGetValue(d, out var n) ? n : "No department")
            .Select(g => new NamedCount(g.Key, g.Count())).OrderByDescending(x => x.Count).ThenBy(x => x.Name).ToList();
        var byType = activeAtEnd.GroupBy(e => e.EmploymentType.ToString()).Select(g => new NamedCount(g.Key, g.Count())).OrderByDescending(x => x.Count).ToList();
        string? Dept(Guid? d) => d is { } x && depts.TryGetValue(x, out var n) ? n : null;
        var movements = emps.Where(e => e.DateOfJoining >= p.From && e.DateOfJoining <= p.To)
            .Select(e => new HrJoinerRow(e.Id, e.Code, e.Name, Dept(e.DepartmentId), e.DateOfJoining, "Joined"))
            .Concat(emps.Where(e => e.ExitDate >= p.From && e.ExitDate <= p.To).Select(e => new HrJoinerRow(e.Id, e.Code, e.Name, Dept(e.DepartmentId), e.ExitDate!.Value, "Exited")))
            .OrderByDescending(r => r.Date).Take(20).ToList();

        var openReqs = await db.JobRequisitions.AsNoTracking().CountAsync(r => r.CompanyId == c
            && (r.Status == JobRequisitionStatus.Approved || r.Status == JobRequisitionStatus.Open), ct);
        var stages = await db.CandidateApplications.AsNoTracking().Where(a => a.CompanyId == c)
            .GroupBy(a => a.Stage).Select(g => new { g.Key, N = g.Count() }).ToListAsync(ct);
        var candidates = Enum.GetValues<CandidateStage>().Select(s => new NamedCount(s.ToString(), stages.FirstOrDefault(x => x.Key == s)?.N ?? 0)).ToList();
        return new HrOverview(p, kpis, todayBlock, byDept, byType, movements, openReqs, candidates, showsPayroll);
    }
}

public record CrmFollowUp(Guid LeadId, string LeadCode, string LeadName, string Stage, DateOnly Due, string LastActivity, bool Overdue);
public record CrmActivityRow(Guid LeadId, string LeadCode, string LeadName, DateTimeOffset At, string Kind, string Summary, DateOnly? NextFollowUp);
public record CrmStage(string Stage, int Count, decimal Value);
public record CrmOverview(OverviewPeriod Period, IReadOnlyList<Kpi> Kpis, IReadOnlyList<CrmStage> Funnel, IReadOnlyList<NamedCount> Sources,
    IReadOnlyList<CrmFollowUp> FollowUps, IReadOnlyList<CrmActivityRow> RecentActivities, decimal OpenPipeline, decimal WeightedPipeline, decimal? WinRate);

/// <summary>
/// CRM dashboard (13). Leads have no "won on" date, so won and lost are counted by the month the lead was created (a cohort view), not by
/// the month it closed. The funnel is the pipeline as it stands now. A follow-up is the next-follow-up date on a lead's latest activity,
/// for leads still open.
/// </summary>
public class CrmOverviewService(RajexDbContext db)
{
    private static readonly LeadStage[] Open = [LeadStage.New, LeadStage.Contacted, LeadStage.Qualified, LeadStage.Proposal];

    public async Task<CrmOverview> GetAsync(Actor actor, string? month, CancellationToken ct = default)
    {
        actor.Require(Permissions.SalesView);
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var p = OverviewSupport.Period(month, today);
        var c = actor.CompanyId;
        var leads = await db.Leads.AsNoTracking().Where(l => l.CompanyId == c)
            .Select(l => new { l.Id, l.Code, l.Name, l.Stage, l.ExpectedValue, l.ProbabilityPercent, l.Source, l.CreatedAt }).ToListAsync(ct);
        DateOnly Created(DateTimeOffset t) => DateOnly.FromDateTime(t.UtcDateTime);
        var created = OverviewSupport.Monthly(p, leads.Select(l => (Created(l.CreatedAt), 1m)));
        var won = OverviewSupport.Monthly(p, leads.Where(l => l.Stage == LeadStage.Won).Select(l => (Created(l.CreatedAt), 1m)));
        var lost = OverviewSupport.Monthly(p, leads.Where(l => l.Stage == LeadStage.Lost).Select(l => (Created(l.CreatedAt), 1m)));
        var wonValue = OverviewSupport.Monthly(p, leads.Where(l => l.Stage == LeadStage.Won).Select(l => (Created(l.CreatedAt), l.ExpectedValue)));
        var rate = won.Select((w, i) => OverviewSupport.Percent(w ?? 0, (w ?? 0) + (lost[i] ?? 0))).ToList();
        var kpis = new List<Kpi>
        {
            OverviewSupport.FromTrend("leads", "New leads", "count", created),
            OverviewSupport.FromTrend("won", "Leads won", "count", won, "Of the leads created in each month"),
            OverviewSupport.FromTrend("won-value", "Won value", "inr", wonValue, "Expected value of won leads, by month created"),
            OverviewSupport.FromTrend("win-rate", "Win rate", "percent", rate, "Won ÷ (won + lost), by month created"),
        };
        var funnel = Enum.GetValues<LeadStage>().Select(s => new CrmStage(s.ToString(), leads.Count(l => l.Stage == s), leads.Where(l => l.Stage == s).Sum(l => l.ExpectedValue))).ToList();
        var open = leads.Where(l => Open.Contains(l.Stage)).ToList();
        var openValue = open.Sum(l => l.ExpectedValue);
        var weighted = Math.Round(open.Sum(l => l.ExpectedValue * l.ProbabilityPercent / 100m), 2);
        var totalWon = leads.Count(l => l.Stage == LeadStage.Won);
        var totalClosed = totalWon + leads.Count(l => l.Stage == LeadStage.Lost);
        var sources = leads.GroupBy(l => string.IsNullOrWhiteSpace(l.Source) ? "Not given" : l.Source!).Select(g => new NamedCount(g.Key, g.Count()))
            .OrderByDescending(x => x.Count).Take(8).ToList();

        var ids = leads.Select(l => l.Id).ToList();
        var byId = leads.ToDictionary(l => l.Id);
        var openIds = open.Select(l => l.Id).ToList();
        var latest = await db.LeadActivities.AsNoTracking().Where(a => openIds.Contains(a.LeadId))
            .GroupBy(a => a.LeadId).Select(g => g.OrderByDescending(a => a.ActivityAt).First()).ToListAsync(ct);
        var followUps = latest.Where(a => a.NextFollowUp is not null).Select(a =>
        {
            var l = byId[a.LeadId];
            return new CrmFollowUp(l.Id, l.Code, l.Name, l.Stage.ToString(), a.NextFollowUp!.Value, a.Summary, a.NextFollowUp.Value < today);
        }).Where(f => f.Due <= today.AddDays(7)).OrderBy(f => f.Due).Take(20).ToList();
        var recent = await db.LeadActivities.AsNoTracking().Where(a => ids.Contains(a.LeadId)).OrderByDescending(a => a.ActivityAt).Take(10).ToListAsync(ct);
        var recentRows = recent.Select(a => new CrmActivityRow(a.LeadId, byId[a.LeadId].Code, byId[a.LeadId].Name, a.ActivityAt, a.Kind, a.Summary, a.NextFollowUp)).ToList();
        return new CrmOverview(p, kpis, funnel, sources, followUps, recentRows, openValue, weighted, OverviewSupport.Percent(totalWon, totalClosed));
    }
}

public record ProjectTimelineMilestone(string Title, DateOnly DueDate, bool IsCompleted);
public record ProjectTimelineRow(Guid Id, string Code, string Name, string Status, DateOnly Start, DateOnly? TargetEnd, DateOnly? ActualEnd,
    int? PercentComplete, bool Late, int OpenTasks, int OverdueTasks, int OpenIssues, IReadOnlyList<ProjectTimelineMilestone> Milestones);
public record ProjectOverview(DateOnly AsOf, IReadOnlyList<NamedCount> Statuses, int AtRisk, int OverdueTasks, int OpenRisks, int OpenIssues,
    int MilestonesDue30, IReadOnlyList<ProjectTimelineRow> Timeline);

/// <summary>
/// Project dashboard (14) with a timeline of planned, active and on-hold projects. Percent complete is the planned-hours-weighted average of
/// the project's task progress (plain average when no hours are planned); it is empty for a project with no tasks. A project is at risk when it
/// is past its target end, has an overdue task, or has an escalated risk or issue.
/// </summary>
public class ProjectOverviewService(RajexDbContext db)
{
    public async Task<ProjectOverview> GetAsync(Actor actor, CancellationToken ct = default)
    {
        actor.Require(Permissions.ReportsView);
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var c = actor.CompanyId;
        var projects = await db.Projects.AsNoTracking().Include(x => x.Milestones).Where(x => x.CompanyId == c).ToListAsync(ct);
        var ids = projects.Select(x => x.Id).ToList();
        var tasks = await db.ProjectTasks.AsNoTracking().Where(t => ids.Contains(t.ProjectId) && t.Status != ProjectTaskStatus.Cancelled)
            .Select(t => new { t.ProjectId, t.Status, t.DueDate, t.PlannedHours, t.PercentComplete }).ToListAsync(ct);
        var risks = await db.ProjectRiskIssues.AsNoTracking().Where(r => ids.Contains(r.ProjectId) && r.Status != ProjectRiskStatus.Closed)
            .Select(r => new { r.ProjectId, r.Kind, r.Status }).ToListAsync(ct);
        bool Overdue(ProjectTaskStatus s, DateOnly? due) => s != ProjectTaskStatus.Completed && due is { } d && d < today;

        var live = new[] { ProjectStatus.Planned, ProjectStatus.Active, ProjectStatus.OnHold };
        var rows = projects.Where(x => live.Contains(x.Status)).OrderBy(x => x.StartDate).ThenBy(x => x.Code).Take(100).Select(x =>
        {
            var ts = tasks.Where(t => t.ProjectId == x.Id).ToList();
            int? pct = null;
            if (ts.Count > 0)
            {
                var hours = ts.Sum(t => t.PlannedHours);
                pct = (int)Math.Round(hours > 0 ? ts.Sum(t => t.PlannedHours * (t.Status == ProjectTaskStatus.Completed ? 100 : t.PercentComplete)) / hours
                    : (decimal)ts.Average(t => t.Status == ProjectTaskStatus.Completed ? 100 : t.PercentComplete));
            }
            var overdue = ts.Count(t => Overdue(t.Status, t.DueDate));
            var late = x.TargetEndDate is { } te && te < today;
            return new ProjectTimelineRow(x.Id, x.Code, x.Name, x.Status.ToString(), x.StartDate, x.TargetEndDate, x.ActualEndDate, pct,
                late, ts.Count(t => t.Status != ProjectTaskStatus.Completed), overdue,
                risks.Count(r => r.ProjectId == x.Id && r.Kind == ProjectRiskKind.Issue),
                x.Milestones.OrderBy(m => m.DueDate).Select(m => new ProjectTimelineMilestone(m.Title, m.DueDate, m.IsCompleted)).ToList());
        }).ToList();
        var escalated = risks.Where(r => r.Status == ProjectRiskStatus.Escalated).Select(r => r.ProjectId).ToHashSet();
        var atRisk = rows.Count(r => r.Status != "OnHold" && (r.Late || r.OverdueTasks > 0 || escalated.Contains(r.Id)));
        var statuses = Enum.GetValues<ProjectStatus>().Select(s => new NamedCount(s.ToString(), projects.Count(x => x.Status == s))).ToList();
        var liveIds = projects.Where(x => live.Contains(x.Status)).Select(x => x.Id).ToHashSet();
        return new ProjectOverview(today, statuses, atRisk,
            tasks.Count(t => liveIds.Contains(t.ProjectId) && Overdue(t.Status, t.DueDate)),
            risks.Count(r => liveIds.Contains(r.ProjectId) && r.Kind == ProjectRiskKind.Risk),
            risks.Count(r => liveIds.Contains(r.ProjectId) && r.Kind == ProjectRiskKind.Issue),
            projects.Where(x => liveIds.Contains(x.Id)).SelectMany(x => x.Milestones).Count(m => !m.IsCompleted && m.DueDate >= today && m.DueDate <= today.AddDays(30)),
            rows);
    }
}
