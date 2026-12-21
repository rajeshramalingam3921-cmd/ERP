using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;
using Rajex.Domain.Common;
using Rajex.Domain.Enterprise;
using Rajex.Domain.Hr;
using Rajex.Domain.Identity;
using Rajex.Infrastructure.Persistence;
using Rajex.Infrastructure.Services.Purchasing;

namespace Rajex.Infrastructure.Services.Phase3;

public record AllocationInput(Guid EmployeeId, [MaxLength(100)] string? Role, DateOnly FromDate, DateOnly ToDate, [Range(1, 100)] int Percent, [MaxLength(500)] string? Notes);
public record AllocationCancelInput([Required, MaxLength(500)] string Reason);
public record AllocationView(Guid Id, Guid ProjectId, string ProjectCode, string ProjectName, Guid EmployeeId, string EmployeeCode, string EmployeeName, string? Role,
    DateOnly FromDate, DateOnly ToDate, int Percent, string? Notes, bool IsCancelled, string? CancelReason, DateTimeOffset CreatedAt);
/// <summary>One person's load in the window: the highest total on any day (<c>PeakPercent</c>) and the allocations behind it.</summary>
public record ResourceLoadRow(Guid EmployeeId, string EmployeeCode, string EmployeeName, int PeakPercent, int Projects, IReadOnlyList<AllocationView> Allocations);
public record ResourceLoadView(DateOnly From, DateOnly To, IReadOnlyList<ResourceLoadRow> People, string Explanation);

/// <summary>
/// Project resource allocation (14): which employee works on which project, for which dates and at what share of their time. On no day may
/// one person's active allocations add up to more than 100%. An allocation is cancelled with a reason, never deleted. Reading needs
/// <c>reports.view</c>; allocating needs <c>company.manage</c> (as for saving a project).
/// </summary>
public class ProjectAllocationService(RajexDbContext db, AuditWriter audit)
{
    public async Task<List<AllocationView>> ListAsync(Actor actor, Guid projectId, CancellationToken ct = default)
    {
        actor.Require(Permissions.ReportsView);
        await ProjectAsync(actor, projectId, ct);
        var rows = await db.ProjectAllocations.AsNoTracking().Where(a => a.CompanyId == actor.CompanyId && a.ProjectId == projectId)
            .OrderBy(a => a.IsCancelled).ThenBy(a => a.FromDate).ToListAsync(ct);
        return await ViewsAsync(rows, ct);
    }

    public async Task<AllocationView> CreateAsync(Actor actor, Guid projectId, AllocationInput input, CancellationToken ct = default)
    {
        actor.Require(Permissions.CompanyManage);
        var project = await ProjectAsync(actor, projectId, ct);
        if (project.Status is ProjectStatus.Completed or ProjectStatus.Cancelled)
            throw new BusinessRuleException("allocation.project_closed", "The project is closed; it cannot take new people.");
        if (input.Percent is < 1 or > 100) throw new BusinessRuleException("validation", "The share of time must be between 1 and 100%.");
        if (input.ToDate < input.FromDate) throw new BusinessRuleException("allocation.dates", "The allocation must end on or after the day it starts.");
        if (input.ToDate.DayNumber - input.FromDate.DayNumber > 3 * 366) throw new BusinessRuleException("allocation.dates", "Allocate at most three years at a time.");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        // Serialise allocations of the same person so two concurrent saves cannot both pass the 100% check.
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM employees WHERE id = {input.EmployeeId} FOR UPDATE", ct);
        var emp = await db.Employees.AsNoTracking().FirstOrDefaultAsync(e => e.Id == input.EmployeeId && e.CompanyId == actor.CompanyId, ct)
            ?? throw new BusinessRuleException("allocation.employee", "Employee not found.");
        if (!actor.CanAccessBranch(emp.BranchId)) throw new BusinessRuleException("allocation.employee", "Employee not found.");
        if (emp.Status == EmployeeStatus.Exited && (emp.ExitDate is null || emp.ExitDate < input.ToDate))
            throw new BusinessRuleException("allocation.employee_exited", "The employee has left (or leaves) before the allocation ends.");
        if (input.FromDate < emp.DateOfJoining) throw new BusinessRuleException("allocation.before_joining", "The allocation starts before the employee joined.");
        var existing = await db.ProjectAllocations.AsNoTracking()
            .Where(a => a.CompanyId == actor.CompanyId && a.EmployeeId == emp.Id && !a.IsCancelled && a.FromDate <= input.ToDate && a.ToDate >= input.FromDate)
            .Select(a => new Span(a.FromDate, a.ToDate, a.Percent)).ToListAsync(ct);
        var (peak, day) = Peak([.. existing, new Span(input.FromDate, input.ToDate, input.Percent)], input.FromDate, input.ToDate);
        if (peak > 100)
            throw new BusinessRuleException("allocation.over_100",
                $"{emp.Name} would be allocated {peak}% on {day:dd MMM yyyy}; reduce the share or the dates (at most 100% on any day).");
        var a = new ProjectAllocation
        {
            CompanyId = actor.CompanyId, ProjectId = projectId, EmployeeId = emp.Id, Role = PurchasingSupport.Clean(input.Role, 100),
            FromDate = input.FromDate, ToDate = input.ToDate, Percent = input.Percent, Notes = PurchasingSupport.Clean(input.Notes, 500),
        };
        db.ProjectAllocations.Add(a);
        audit.Add(actor.CompanyId, "project_allocation.created", nameof(ProjectAllocation), a.Id, new { a.ProjectId, a.EmployeeId, a.FromDate, a.ToDate, a.Percent });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return (await ViewsAsync([a], ct))[0];
    }

    public async Task<AllocationView> CancelAsync(Actor actor, Guid projectId, Guid id, string reason, CancellationToken ct = default)
    {
        actor.Require(Permissions.CompanyManage);
        var why = PurchasingSupport.Clean(reason, 500) ?? throw new BusinessRuleException("validation", "Give a reason.");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM project_allocations WHERE id = {id} FOR UPDATE", ct);
        var a = await db.ProjectAllocations.FirstOrDefaultAsync(x => x.Id == id && x.ProjectId == projectId && x.CompanyId == actor.CompanyId, ct)
            ?? throw new NotFoundException("Allocation not found.");
        if (!a.IsCancelled)
        {
            a.IsCancelled = true; a.CancelReason = why;
            audit.Add(actor.CompanyId, "project_allocation.cancelled", nameof(ProjectAllocation), a.Id, new { a.ProjectId, a.EmployeeId, reason = why });
            await db.SaveChangesAsync(ct);
        }
        await tx.CommitAsync(ct);
        return (await ViewsAsync([a], ct))[0];
    }

    /// <summary>Everyone allocated in the window, with their peak daily load. People under 100% have spare capacity; nobody can be over it.</summary>
    public async Task<ResourceLoadView> LoadAsync(Actor actor, DateOnly from, DateOnly to, CancellationToken ct = default)
    {
        actor.Require(Permissions.ReportsView);
        if (to < from) (from, to) = (to, from);
        if (to.DayNumber - from.DayNumber > 366) to = from.AddDays(366);
        var rows = await db.ProjectAllocations.AsNoTracking()
            .Where(a => a.CompanyId == actor.CompanyId && !a.IsCancelled && a.FromDate <= to && a.ToDate >= from).ToListAsync(ct);
        var empIds = rows.Select(r => r.EmployeeId).Distinct().ToList();
        var emps = await db.Employees.AsNoTracking().Where(e => empIds.Contains(e.Id)).Select(e => new { e.Id, e.BranchId }).ToDictionaryAsync(e => e.Id, e => e.BranchId, ct);
        rows = rows.Where(r => actor.CanAccessBranch(emps[r.EmployeeId])).ToList();
        var views = await ViewsAsync(rows, ct);
        var people = views.GroupBy(v => v.EmployeeId).Select(g =>
        {
            var (peak, _) = Peak(g.Select(v => new Span(v.FromDate, v.ToDate, v.Percent)).ToList(), from, to);
            return new ResourceLoadRow(g.Key, g.First().EmployeeCode, g.First().EmployeeName, peak, g.Select(v => v.ProjectId).Distinct().Count(),
                g.OrderBy(v => v.FromDate).ToList());
        }).OrderByDescending(p => p.PeakPercent).ThenBy(p => p.EmployeeName).ToList();
        return new ResourceLoadView(from, to, people,
            "Peak is the highest total share of one person's time on any single day in the window, across all their active project allocations.");
    }

    private record Span(DateOnly From, DateOnly To, int Percent);

    /// <summary>Highest total on any day inside [from, to], and the first day it occurs. Totals only change where an allocation starts.</summary>
    private static (int Peak, DateOnly Day) Peak(List<Span> spans, DateOnly from, DateOnly to)
    {
        var best = 0; var bestDay = from;
        var days = spans.Select(s => s.From < from ? from : s.From).Append(from).Where(d => d <= to).Distinct().Order();
        foreach (var d in days)
        {
            var total = spans.Where(s => s.From <= d && s.To >= d).Sum(s => s.Percent);
            if (total > best) { best = total; bestDay = d; }
        }
        return (best, bestDay);
    }

    private async Task<Project> ProjectAsync(Actor actor, Guid id, CancellationToken ct)
    {
        var p = await db.Projects.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == actor.CompanyId, ct) ?? throw new NotFoundException("Project not found.");
        if (p.BranchId is { } b && !actor.CanAccessBranch(b)) throw new NotFoundException("Project not found.");
        return p;
    }

    private async Task<List<AllocationView>> ViewsAsync(List<ProjectAllocation> rows, CancellationToken ct)
    {
        var pIds = rows.Select(r => r.ProjectId).Distinct().ToList();
        var eIds = rows.Select(r => r.EmployeeId).Distinct().ToList();
        var projects = await db.Projects.AsNoTracking().Where(p => pIds.Contains(p.Id)).ToDictionaryAsync(p => p.Id, p => (p.Code, p.Name), ct);
        var emps = await db.Employees.AsNoTracking().Where(e => eIds.Contains(e.Id)).ToDictionaryAsync(e => e.Id, e => (e.Code, e.Name), ct);
        return rows.Select(a => new AllocationView(a.Id, a.ProjectId, projects[a.ProjectId].Code, projects[a.ProjectId].Name, a.EmployeeId, emps[a.EmployeeId].Code,
            emps[a.EmployeeId].Name, a.Role, a.FromDate, a.ToDate, a.Percent, a.Notes, a.IsCancelled, a.CancelReason, a.CreatedAt)).ToList();
    }
}
