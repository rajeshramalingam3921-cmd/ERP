using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;
using Rajex.Domain.Accounting;
using Rajex.Domain.Common;
using Rajex.Domain.Enterprise;
using Rajex.Domain.Identity;
using Rajex.Infrastructure.Persistence;
using Rajex.Infrastructure.Services.Purchasing;

namespace Rajex.Infrastructure.Services;

public record ProjectInput(
    [Required, MaxLength(200)] string Name,
    DateOnly StartDate,
    [MaxLength(40)] string? Code = null,
    Guid? BranchId = null,
    Guid? CustomerId = null,
    Guid? CostCentreId = null,
    ProjectStatus Status = ProjectStatus.Active,
    DateOnly? TargetEndDate = null,
    DateOnly? ActualEndDate = null,
    [Range(0, 999999999999)] decimal ContractValue = 0m,
    [Range(0, 999999999999)] decimal BudgetCost = 0m,
    [MaxLength(2000)] string? Notes = null);
public record MilestoneInput(
    [Required, MaxLength(200)] string Title,
    DateOnly DueDate,
    [Range(0, 999999999999)] decimal BillingAmount = 0m,
    bool IsCompleted = false,
    DateOnly? CompletedOn = null,
    [MaxLength(1000)] string? Notes = null);

public record MilestoneView(Guid Id, string Title, DateOnly DueDate, decimal BillingAmount, bool IsCompleted, DateOnly? CompletedOn, Guid? SalesInvoiceId, string? Notes);
public record ProjectView(Guid Id, string Code, string Name, Guid? BranchId, Guid? CustomerId, string? CustomerName,
    Guid? CostCentreId, string? CostCentreCode, string? CostCentreName, ProjectStatus Status, DateOnly StartDate,
    DateOnly? TargetEndDate, DateOnly? ActualEndDate, decimal ContractValue, decimal BudgetCost, string? Notes,
    IReadOnlyList<MilestoneView> Milestones);

public record ProjectProfitabilityRow(Guid ProjectId, string Code, string Name, string? CustomerName, string? CostCentreCode,
    ProjectStatus Status, decimal ContractValue, decimal BudgetCost, decimal ActualRevenue, decimal ActualCost,
    decimal GrossMargin, decimal? MarginPercent, decimal BudgetVariance, decimal? BudgetUtilizationPercent,
    int MilestonesCompleted, int MilestonesTotal);
public record ProjectProfitabilityReport(DateOnly From, DateOnly To, decimal TotalContractValue, decimal TotalBudgetCost,
    decimal TotalActualRevenue, decimal TotalActualCost, decimal TotalGrossMargin, IReadOnlyList<ProjectProfitabilityRow> Rows);

/// <summary>SAP PS / Tally Job Costing: Projects, Milestones, and real-time GL Cost-Centre Profitability P&amp;L.</summary>
public class ProjectService(RajexDbContext db, AuditWriter audit)
{
    public async Task<List<ProjectView>> ListAsync(Actor actor, ProjectStatus? status, CancellationToken ct = default)
    {
        actor.Require(Permissions.ReportsView);
        var q = db.Projects.AsNoTracking().Include(p => p.Milestones).Where(p => p.CompanyId == actor.CompanyId);
        if (status is { } s) q = q.Where(p => p.Status == s);
        var list = await q.OrderByDescending(p => p.StartDate).ThenBy(p => p.Code).Take(200).ToListAsync(ct);
        return await ViewsAsync(list, ct);
    }

    public async Task<ProjectView> SaveAsync(Actor actor, Guid? id, ProjectInput input, CancellationToken ct = default)
    {
        actor.Require(Permissions.CompanyManage);
        var code = string.IsNullOrWhiteSpace(input.Code)
            ? $"PRJ-{DateTime.UtcNow:yyMM}-{Guid.NewGuid().ToString("N")[..4].ToUpperInvariant()}"
            : input.Code.Trim().ToUpperInvariant();
        if (await db.Projects.AnyAsync(p => p.CompanyId == actor.CompanyId && p.Code == code && p.Id != id, ct))
            throw new BusinessRuleException("project.duplicate_code", $"Project code '{code}' already exists.");
        if (input.CustomerId is { } cid && !await db.Customers.AnyAsync(c => c.Id == cid && c.CompanyId == actor.CompanyId, ct))
            throw new BusinessRuleException("project.customer", "Customer not found.");
        if (input.CostCentreId is { } ccid && !await db.CostCentres.AnyAsync(c => c.Id == ccid && c.CompanyId == actor.CompanyId, ct))
            throw new BusinessRuleException("project.cost_centre", "Cost centre not found.");

        Project proj;
        if (id is null)
        {
            proj = new Project { CompanyId = actor.CompanyId };
            db.Projects.Add(proj);
        }
        else
        {
            proj = await db.Projects.Include(p => p.Milestones).FirstOrDefaultAsync(p => p.Id == id && p.CompanyId == actor.CompanyId, ct)
                ?? throw new NotFoundException("Project not found.");
        }
        proj.Code = code;
        proj.Name = input.Name.Trim();
        proj.BranchId = input.BranchId;
        proj.CustomerId = input.CustomerId;
        proj.CostCentreId = input.CostCentreId;
        proj.Status = input.Status;
        proj.StartDate = input.StartDate;
        proj.TargetEndDate = input.TargetEndDate;
        proj.ActualEndDate = input.ActualEndDate;
        proj.ContractValue = input.ContractValue;
        proj.BudgetCost = input.BudgetCost;
        proj.Notes = PurchasingSupport.Clean(input.Notes, 2000);
        audit.Add(actor.CompanyId, id is null ? "project.created" : "project.updated", nameof(Project), proj.Id, new { proj.Code, proj.Status });
        await db.SaveChangesAsync(ct);
        return (await ViewsAsync([proj], ct))[0];
    }

    public async Task<ProjectView> AddMilestoneAsync(Actor actor, Guid projectId, MilestoneInput input, CancellationToken ct = default)
    {
        actor.Require(Permissions.CompanyManage);
        var proj = await db.Projects.Include(p => p.Milestones).FirstOrDefaultAsync(p => p.Id == projectId && p.CompanyId == actor.CompanyId, ct)
            ?? throw new NotFoundException("Project not found.");
        var ms = new ProjectMilestone
        {
            ProjectId = proj.Id, Title = input.Title.Trim(), DueDate = input.DueDate, BillingAmount = input.BillingAmount,
            IsCompleted = input.IsCompleted, CompletedOn = input.IsCompleted ? (input.CompletedOn ?? DateOnly.FromDateTime(DateTime.UtcNow)) : null,
            Notes = PurchasingSupport.Clean(input.Notes, 1000)
        };
        db.ProjectMilestones.Add(ms);
        audit.Add(actor.CompanyId, "project.milestone_added", nameof(Project), proj.Id, new { ms.Title, ms.BillingAmount });
        await db.SaveChangesAsync(ct);
        return (await ViewsAsync([proj], ct))[0];
    }

    public async Task<ProjectView> ToggleMilestoneAsync(Actor actor, Guid projectId, Guid milestoneId, bool isCompleted, CancellationToken ct = default)
    {
        actor.Require(Permissions.CompanyManage);
        var proj = await db.Projects.Include(p => p.Milestones).FirstOrDefaultAsync(p => p.Id == projectId && p.CompanyId == actor.CompanyId, ct)
            ?? throw new NotFoundException("Project not found.");
        var ms = proj.Milestones.FirstOrDefault(m => m.Id == milestoneId) ?? throw new NotFoundException("Milestone not found.");
        ms.IsCompleted = isCompleted;
        ms.CompletedOn = isCompleted ? DateOnly.FromDateTime(DateTime.UtcNow) : null;
        await db.SaveChangesAsync(ct);
        return (await ViewsAsync([proj], ct))[0];
    }

    public async Task<ProjectProfitabilityReport> ProfitabilityAsync(Actor actor, DateOnly from, DateOnly to, Guid? projectId, CancellationToken ct = default)
    {
        actor.Require(Permissions.ReportsView);
        if (to < from) throw new BusinessRuleException("project.dates", "'To' date must be on or after 'from' date.");
        var q = db.Projects.AsNoTracking().Include(p => p.Milestones).Where(p => p.CompanyId == actor.CompanyId);
        if (projectId is { } pid) q = q.Where(p => p.Id == pid);
        var projects = await q.OrderBy(p => p.Code).ToListAsync(ct);
        if (projects.Count == 0) return new(from, to, 0m, 0m, 0m, 0m, 0m, []);

        var views = await ViewsAsync(projects, ct);
        var ccIds = projects.Where(p => p.CostCentreId.HasValue).Select(p => p.CostCentreId!.Value).Distinct().ToList();

        var actuals = new Dictionary<Guid, (decimal Rev, decimal Cost)>();
        if (ccIds.Count > 0)
        {
            var gl = await (from l in db.JournalLines.AsNoTracking()
                            join j in db.Journals.AsNoTracking() on l.JournalId equals j.Id
                            join a in db.Accounts.AsNoTracking() on l.AccountId equals a.Id
                            where j.CompanyId == actor.CompanyId
                                  && Journal.LedgerStatuses.Contains(j.Status)
                                  && j.SourceType != "YearEndClosing"
                                  && j.JournalDate >= @from && j.JournalDate <= to
                                  && l.CostCentreId != null && ccIds.Contains(l.CostCentreId.Value)
                                  && (a.Type == AccountType.Income || a.Type == AccountType.Expense)
                            group new { a.Type, l.Debit, l.Credit } by l.CostCentreId!.Value into g
                            select new
                            {
                                CostCentreId = g.Key,
                                Rev = g.Where(x => x.Type == AccountType.Income).Sum(x => x.Credit - x.Debit),
                                Cost = g.Where(x => x.Type == AccountType.Expense).Sum(x => x.Debit - x.Credit),
                            }).ToListAsync(ct);
            foreach (var r in gl) actuals[r.CostCentreId] = (r.Rev, r.Cost);
        }

        var rows = views.Select(v =>
        {
            var (rev, cost) = v.CostCentreId is { } cid && actuals.TryGetValue(cid, out var a) ? a : (0m, 0m);
            var margin = rev - cost;
            decimal? marginPct = rev > 0 ? Math.Round(margin / rev * 100m, 2) : null;
            var budgetVar = v.BudgetCost - cost;
            decimal? budgetUtil = v.BudgetCost > 0 ? Math.Round(cost / v.BudgetCost * 100m, 2) : null;
            return new ProjectProfitabilityRow(v.Id, v.Code, v.Name, v.CustomerName, v.CostCentreCode, v.Status,
                v.ContractValue, v.BudgetCost, rev, cost, margin, marginPct, budgetVar, budgetUtil,
                v.Milestones.Count(m => m.IsCompleted), v.Milestones.Count);
        }).ToList();

        return new(from, to, rows.Sum(r => r.ContractValue), rows.Sum(r => r.BudgetCost),
            rows.Sum(r => r.ActualRevenue), rows.Sum(r => r.ActualCost), rows.Sum(r => r.GrossMargin), rows);
    }

    private async Task<List<ProjectView>> ViewsAsync(List<Project> list, CancellationToken ct)
    {
        if (list.Count == 0) return [];
        var custIds = list.Where(p => p.CustomerId.HasValue).Select(p => p.CustomerId!.Value).Distinct().ToList();
        var ccIds = list.Where(p => p.CostCentreId.HasValue).Select(p => p.CostCentreId!.Value).Distinct().ToList();
        var custs = await db.Customers.AsNoTracking().Where(c => custIds.Contains(c.Id)).ToDictionaryAsync(c => c.Id, c => c.Name, ct);
        var ccs = await db.CostCentres.AsNoTracking().Where(c => ccIds.Contains(c.Id)).ToDictionaryAsync(c => c.Id, ct);

        return list.Select(p =>
        {
            var cc = p.CostCentreId is { } cid && ccs.TryGetValue(cid, out var c) ? c : null;
            return new ProjectView(p.Id, p.Code, p.Name, p.BranchId, p.CustomerId,
                p.CustomerId is { } cu ? custs.GetValueOrDefault(cu) : null,
                p.CostCentreId, cc?.Code, cc?.Name, p.Status, p.StartDate, p.TargetEndDate, p.ActualEndDate,
                p.ContractValue, p.BudgetCost, p.Notes,
                p.Milestones.OrderBy(m => m.DueDate).Select(m =>
                    new MilestoneView(m.Id, m.Title, m.DueDate, m.BillingAmount, m.IsCompleted, m.CompletedOn, m.SalesInvoiceId, m.Notes)).ToList());
        }).ToList();
    }
}
