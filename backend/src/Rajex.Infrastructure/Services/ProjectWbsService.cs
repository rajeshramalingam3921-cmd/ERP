using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;
using Rajex.Domain.Common;
using Rajex.Domain.Enterprise;
using Rajex.Domain.Hr;
using Rajex.Domain.Identity;
using Rajex.Infrastructure.Persistence;
using Rajex.Infrastructure.Services.Purchasing;

namespace Rajex.Infrastructure.Services;

public record WbsInput([Required, RegularExpression("^[A-Za-z0-9._-]{1,30}$")] string Code, [Required, MaxLength(200)] string Name, Guid? ParentId,
    decimal BudgetHours, decimal BudgetCost, bool IsActive = true);
/// <summary>Own figures are booked directly to the element; totals include the elements under it. Cost is null when the user cannot see payroll costs.</summary>
public record WbsRow(Guid Id, string Code, string Name, Guid? ParentId, int Level, bool IsActive, decimal BudgetHours, decimal BudgetCost,
    decimal OwnHours, decimal TotalHours, decimal TotalBudgetHours, decimal TotalBudgetCost, decimal? TotalLabourCost, decimal? HoursUsedPercent);
public record WbsReport(Guid ProjectId, string ProjectCode, string ProjectName, IReadOnlyList<WbsRow> Elements, decimal UnassignedHours, decimal ProjectHours,
    decimal? ProjectLabourCost, decimal UncostedHours, bool CostVisible, decimal PendingHours, string Method);

/// <summary>Project work breakdown structure with hours and cost budgets, and actuals from approved timesheets.</summary>
public class ProjectWbsService(RajexDbContext db, AuditWriter audit)
{
    public const string Method =
        "Hours come from approved timesheets. Labour cost = hours × the employee's costing rate on the work date; it is a costing figure and posts no journal " +
        "(salaries are posted by payroll). Totals include the elements below. Pending hours are in submitted timesheets not yet approved.";

    public async Task<WbsReport> ReportAsync(Actor actor, Guid projectId, CancellationToken ct = default)
    {
        actor.Require(Permissions.ReportsView);
        var p = await db.Projects.AsNoTracking().FirstOrDefaultAsync(x => x.Id == projectId && x.CompanyId == actor.CompanyId, ct) ?? throw new NotFoundException("Project not found.");
        var els = await db.WbsElements.AsNoTracking().Where(w => w.ProjectId == projectId).OrderBy(w => w.Code).ToListAsync(ct);
        var entries = await (from x in db.TimesheetEntries.AsNoTracking()
                             join t in db.Timesheets.AsNoTracking() on x.TimesheetId equals t.Id
                             where x.ProjectId == projectId && (t.Status == TimesheetStatus.Approved || t.Status == TimesheetStatus.Submitted)
                             select new { x.WbsElementId, x.Hours, x.WorkDate, t.EmployeeId, t.Status }).ToListAsync(ct);
        var approved = entries.Where(e => e.Status == TimesheetStatus.Approved).ToList();
        var costVisible = actor.Has(Permissions.PayrollView);
        var empIds = approved.Select(e => e.EmployeeId).Distinct().ToList();
        var rates = await db.EmployeeCostRates.AsNoTracking().Where(r => empIds.Contains(r.EmployeeId)).ToListAsync(ct);
        decimal? Rate(Guid emp, DateOnly d) => rates.Where(r => r.EmployeeId == emp && r.EffectiveFrom <= d).OrderByDescending(r => r.EffectiveFrom).FirstOrDefault()?.RatePerHour;
        var costed = approved.Select(e => new { e.WbsElementId, e.Hours, Cost = Rate(e.EmployeeId, e.WorkDate) is { } r ? decimal.Round(e.Hours * r, 2) : (decimal?)null }).ToList();

        var children = els.ToLookup(w => w.ParentId);
        var rows = new List<WbsRow>();
        (decimal H, decimal BH, decimal BC, decimal C) Walk(WbsElement w, int level)
        {
            var idx = rows.Count;
            rows.Add(null!);
            var own = costed.Where(c => c.WbsElementId == w.Id).ToList();
            decimal h = own.Sum(c => c.Hours), bh = w.BudgetHours, bc = w.BudgetCost, c = own.Sum(x => x.Cost ?? 0m);
            foreach (var ch in children[w.Id]) { var t = Walk(ch, level + 1); h += t.H; bh += t.BH; bc += t.BC; c += t.C; }
            rows[idx] = new WbsRow(w.Id, w.Code, w.Name, w.ParentId, level, w.IsActive, w.BudgetHours, w.BudgetCost, own.Sum(x => x.Hours), h, bh, bc,
                costVisible ? c : null, bh > 0 ? decimal.Round(h * 100m / bh, 1) : null);
            return (h, bh, bc, c);
        }
        foreach (var root in children[null]) Walk(root, 0);

        return new WbsReport(p.Id, p.Code, p.Name, rows, costed.Where(c => c.WbsElementId is null).Sum(c => c.Hours), costed.Sum(c => c.Hours),
            costVisible ? costed.Sum(c => c.Cost ?? 0m) : null, costed.Where(c => c.Cost is null).Sum(c => c.Hours), costVisible,
            entries.Where(e => e.Status == TimesheetStatus.Submitted).Sum(e => e.Hours), Method);
    }

    public async Task<WbsReport> SaveAsync(Actor actor, Guid projectId, Guid? id, WbsInput input, CancellationToken ct = default)
    {
        actor.Require(Permissions.CompanyManage);
        var p = await db.Projects.AsNoTracking().FirstOrDefaultAsync(x => x.Id == projectId && x.CompanyId == actor.CompanyId, ct) ?? throw new NotFoundException("Project not found.");
        if (p.Status is ProjectStatus.Completed or ProjectStatus.Cancelled) throw new BusinessRuleException("wbs.project_closed", $"Project {p.Code} is {p.Status}.");
        decimal[] budget = [input.BudgetHours, input.BudgetCost];
        if (budget.Any(b => b < 0 || decimal.Round(b, 2) != b)) throw new BusinessRuleException("wbs.budget", "Budgets are zero or more with at most 2 decimals.");
        var code = input.Code.Trim().ToUpperInvariant();
        var all = await db.WbsElements.Where(w => w.ProjectId == projectId).ToListAsync(ct);
        if (all.Any(w => w.Code == code && w.Id != id)) throw new ConflictException("wbs.duplicate_code", $"WBS code '{code}' is already used in this project.");
        if (input.ParentId is { } parent)
        {
            if (all.All(w => w.Id != parent)) throw new BusinessRuleException("wbs.parent", "The parent element is not in this project.");
            // The parent may not be the element itself or anything below it.
            for (Guid? cur = parent; cur is { } c; cur = all.First(w => w.Id == c).ParentId)
                if (c == id) throw new BusinessRuleException("wbs.cycle", "An element cannot sit under itself.");
            if (Depth(all, parent) >= 5) throw new BusinessRuleException("wbs.depth", "At most 6 levels.");
        }
        WbsElement e;
        if (id is null) { e = new WbsElement { CompanyId = actor.CompanyId, ProjectId = projectId }; db.WbsElements.Add(e); }
        else e = all.FirstOrDefault(w => w.Id == id) ?? throw new NotFoundException("WBS element not found.");
        e.Code = code; e.Name = PurchasingSupport.Clean(input.Name, 200) ?? throw new BusinessRuleException("wbs.name", "Name is required.");
        e.ParentId = input.ParentId; e.BudgetHours = input.BudgetHours; e.BudgetCost = input.BudgetCost; e.IsActive = input.IsActive;
        audit.Add(actor.CompanyId, id is null ? "wbs.created" : "wbs.updated", nameof(WbsElement), e.Id, new { project = p.Code, e.Code, e.BudgetHours, e.BudgetCost });
        await db.SaveChangesAsync(ct);
        return await ReportAsync(actor, projectId, ct);
    }

    private static int Depth(List<WbsElement> all, Guid id)
    {
        var d = 0;
        for (var cur = all.First(w => w.Id == id).ParentId; cur is { } c; cur = all.First(w => w.Id == c).ParentId) d++;
        return d;
    }
}
