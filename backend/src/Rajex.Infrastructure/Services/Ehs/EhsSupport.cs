using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;
using Rajex.Domain.Common;
using Rajex.Domain.Ehs;
using Rajex.Domain.Hr;
using Rajex.Domain.Identity;
using Rajex.Domain.Maintenance;
using Rajex.Infrastructure.Persistence;
using Rajex.Infrastructure.Services.Purchasing;

namespace Rajex.Infrastructure.Services.Ehs;

public record EhsActionInput([Required, MaxLength(1000)] string Description, [MaxLength(100)] string? Owner, DateOnly? DueDate);
public record EhsActionDoneInput([Required, MaxLength(1000)] string Outcome);
public record EhsActionView(Guid Id, Guid BranchId, EhsActionSource Source, Guid SourceId, string? SourceNumber, string Description, string? Owner,
    DateOnly? DueDate, EhsActionStatus Status, bool Overdue, string? Outcome, DateTimeOffset? CompletedAt, DateTimeOffset CreatedAt);
public record EhsPerson(Guid Id, string Code, string Name, Guid BranchId);
public record EhsEquipmentRef(Guid Id, string Code, string Name, Guid BranchId);
public record EhsWorkOrderRef(Guid Id, string? Number, Guid EquipmentId, Guid BranchId, string Status);
public record EhsLookups(IReadOnlyList<EhsPerson> Employees, IReadOnlyList<EhsEquipmentRef> Equipment, IReadOnlyList<EhsWorkOrderRef> WorkOrders);

/// <summary>Shared EHS helpers: numbering, row locks, reference checks and the action tracker used by incidents, inspections and readings.</summary>
public class EhsSupport(RajexDbContext db, PurchasingSupport purchasing)
{
    public static DateOnly Today => DateOnly.FromDateTime(DateTime.UtcNow);

    public Task<string> NumberAsync(Guid companyId, Guid branchId, DateOnly date, string docType, string prefix, CancellationToken ct) =>
        purchasing.NumberAsync(companyId, branchId, date, docType, prefix, ct);

    public Task LockAsync(string table, Guid id, CancellationToken ct) => table switch
    {
        "ehs_incidents" => db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM ehs_incidents WHERE id = {id} FOR UPDATE", ct),
        "ehs_actions" => db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM ehs_actions WHERE id = {id} FOR UPDATE", ct),
        "ehs_permits" => db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM ehs_permits WHERE id = {id} FOR UPDATE", ct),
        "ehs_inspections" => db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM ehs_inspections WHERE id = {id} FOR UPDATE", ct),
        "ehs_readings" => db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM ehs_readings WHERE id = {id} FOR UPDATE", ct),
        "ehs_parameters" => db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM ehs_parameters WHERE id = {id} FOR UPDATE", ct),
        _ => throw new ArgumentOutOfRangeException(nameof(table)),
    };

    public async Task BranchAsync(Actor actor, Guid branchId, CancellationToken ct)
    {
        actor.RequireBranch(branchId);
        if (!await db.Branches.AsNoTracking().AnyAsync(b => b.Id == branchId && b.CompanyId == actor.CompanyId && b.IsActive, ct))
            throw new BusinessRuleException("ehs.branch", "Branch not found or inactive.");
    }

    public async Task<Employee> EmployeeAsync(Actor actor, Guid id, CancellationToken ct) =>
        await db.Employees.AsNoTracking().FirstOrDefaultAsync(e => e.Id == id && e.CompanyId == actor.CompanyId, ct)
        ?? throw new BusinessRuleException("ehs.employee", "Employee not found.");

    public async Task<Equipment> EquipmentAsync(Actor actor, Guid id, CancellationToken ct) =>
        await db.Equipment.AsNoTracking().FirstOrDefaultAsync(e => e.Id == id && e.CompanyId == actor.CompanyId, ct)
        ?? throw new BusinessRuleException("ehs.equipment", "Equipment not found.");

    public async Task<MaintenanceWorkOrder> WorkOrderAsync(Actor actor, Guid id, CancellationToken ct) =>
        await db.MaintenanceWorkOrders.AsNoTracking().FirstOrDefaultAsync(w => w.Id == id && w.CompanyId == actor.CompanyId, ct)
        ?? throw new BusinessRuleException("ehs.work_order", "Maintenance work order not found.");

    /// <summary>Names and codes only (no personal details) of people and equipment, for picking on EHS forms.</summary>
    public async Task<EhsLookups> LookupsAsync(Actor actor, CancellationToken ct)
    {
        actor.Require(Permissions.EhsView);
        var emp = db.Employees.AsNoTracking().Where(e => e.CompanyId == actor.CompanyId && e.Status != EmployeeStatus.Exited);
        var eq = db.Equipment.AsNoTracking().Where(e => e.CompanyId == actor.CompanyId && e.IsActive);
        var wo = db.MaintenanceWorkOrders.AsNoTracking().Where(w => w.CompanyId == actor.CompanyId
            && w.Status != MaintenanceStatus.Completed && w.Status != MaintenanceStatus.Cancelled);
        if (actor.BranchScope is { } scope)
        {
            emp = emp.Where(e => scope.Contains(e.BranchId));
            eq = eq.Where(e => scope.Contains(e.BranchId));
            wo = wo.Where(w => scope.Contains(w.BranchId));
        }
        return new EhsLookups(
            await emp.OrderBy(e => e.Code).Take(2000).Select(e => new EhsPerson(e.Id, e.Code, e.Name, e.BranchId)).ToListAsync(ct),
            await eq.OrderBy(e => e.Code).Take(2000).Select(e => new EhsEquipmentRef(e.Id, e.Code, e.Name, e.BranchId)).ToListAsync(ct),
            await wo.OrderByDescending(w => w.CreatedAt).Take(500).Select(w => new EhsWorkOrderRef(w.Id, w.Number, w.EquipmentId, w.BranchId, w.Status.ToString())).ToListAsync(ct));
    }

    public static EhsAction NewAction(Guid companyId, Guid branchId, EhsActionSource source, Guid sourceId, EhsActionInput input)
    {
        var description = PurchasingSupport.Clean(input.Description, 1000) ?? throw new BusinessRuleException("ehs_action.description", "Describe the action.");
        if (input.DueDate is { } due && due < Today) throw new BusinessRuleException("ehs_action.due_date", "The due date has passed.");
        return new EhsAction
        {
            CompanyId = companyId, BranchId = branchId, Source = source, SourceId = sourceId, Description = description,
            Owner = PurchasingSupport.Clean(input.Owner, 100), DueDate = input.DueDate, Status = EhsActionStatus.Open,
        };
    }

    public async Task<List<EhsActionView>> ActionViewsAsync(IQueryable<EhsAction> query, CancellationToken ct)
    {
        var rows = await query.AsNoTracking().OrderBy(a => a.Status).ThenBy(a => a.DueDate).ThenBy(a => a.CreatedAt).Take(500).ToListAsync(ct);
        var ids = rows.Select(a => a.SourceId).Distinct().ToList();
        var numbers = new Dictionary<Guid, string?>();
        foreach (var i in await db.EhsIncidents.AsNoTracking().Where(x => ids.Contains(x.Id)).Select(x => new { x.Id, x.Number }).ToListAsync(ct)) numbers[i.Id] = i.Number;
        foreach (var i in await db.EhsInspections.AsNoTracking().Where(x => ids.Contains(x.Id)).Select(x => new { x.Id, x.Number }).ToListAsync(ct)) numbers[i.Id] = i.Number;
        foreach (var r in await db.EhsReadings.AsNoTracking().Where(x => ids.Contains(x.Id))
                     .Join(db.EhsParameters, r => r.ParameterId, p => p.Id, (r, p) => new { r.Id, p.Code, r.ReadingDate }).ToListAsync(ct))
            numbers[r.Id] = $"{r.Code} {r.ReadingDate:yyyy-MM-dd}";
        var today = Today;
        return rows.Select(a => new EhsActionView(a.Id, a.BranchId, a.Source, a.SourceId, numbers.GetValueOrDefault(a.SourceId), a.Description, a.Owner, a.DueDate,
            a.Status, a.Status == EhsActionStatus.Open && a.DueDate is { } d && d < today, a.Outcome, a.CompletedAt, a.CreatedAt)).ToList();
    }
}

/// <summary>The EHS action tracker: every corrective action, whatever raised it.</summary>
public class EhsActionService(RajexDbContext db, EhsSupport support, AuditWriter audit)
{
    public Task<List<EhsActionView>> ListAsync(Actor actor, EhsActionStatus? status, bool overdueOnly, CancellationToken ct = default)
    {
        actor.Require(Permissions.EhsView);
        var q = db.EhsActions.Where(a => a.CompanyId == actor.CompanyId);
        if (actor.BranchScope is { } scope) q = q.Where(a => scope.Contains(a.BranchId));
        if (status is { } s) q = q.Where(a => a.Status == s);
        if (overdueOnly) { var today = EhsSupport.Today; q = q.Where(a => a.Status == EhsActionStatus.Open && a.DueDate != null && a.DueDate < today); }
        return support.ActionViewsAsync(q, ct);
    }

    public async Task<EhsActionView> UpdateAsync(Actor actor, Guid id, EhsActionInput input, CancellationToken ct = default)
    {
        actor.Require(Permissions.EhsManage);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var a = await LockAsync(actor, id, ct);
        if (a.Status != EhsActionStatus.Open) throw new BusinessRuleException("ehs_action.state", "Only open actions can be changed.");
        var fresh = EhsSupport.NewAction(a.CompanyId, a.BranchId, a.Source, a.SourceId, input);
        a.Description = fresh.Description; a.Owner = fresh.Owner; a.DueDate = fresh.DueDate;
        audit.Add(actor.CompanyId, "ehs_action.updated", nameof(EhsAction), a.Id, new { a.Owner, a.DueDate });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return await GetAsync(actor, id, ct);
    }

    public Task<EhsActionView> CompleteAsync(Actor actor, Guid id, string outcome, CancellationToken ct = default) =>
        FinishAsync(actor, id, EhsActionStatus.Done, outcome, ct);

    public Task<EhsActionView> CancelAsync(Actor actor, Guid id, string reason, CancellationToken ct = default) =>
        FinishAsync(actor, id, EhsActionStatus.Cancelled, reason, ct);

    private async Task<EhsActionView> FinishAsync(Actor actor, Guid id, EhsActionStatus to, string text, CancellationToken ct)
    {
        actor.Require(Permissions.EhsManage);
        var note = PurchasingSupport.Clean(text, 1000)
            ?? throw new BusinessRuleException("ehs_action.outcome", to == EhsActionStatus.Done ? "Record what was done." : "Give a reason.");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var a = await LockAsync(actor, id, ct);
        if (a.Status == to) return await GetAsync(actor, id, ct);
        if (a.Status != EhsActionStatus.Open) throw new BusinessRuleException("ehs_action.state", $"This action is already {a.Status.ToString().ToLowerInvariant()}.");
        a.Status = to; a.Outcome = note; a.CompletedBy = actor.UserId; a.CompletedAt = DateTimeOffset.UtcNow;
        audit.Add(actor.CompanyId, to == EhsActionStatus.Done ? "ehs_action.done" : "ehs_action.cancelled", nameof(EhsAction), a.Id, new { a.Source, a.SourceId });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return await GetAsync(actor, id, ct);
    }

    private async Task<EhsActionView> GetAsync(Actor actor, Guid id, CancellationToken ct) =>
        (await support.ActionViewsAsync(db.EhsActions.Where(a => a.Id == id && a.CompanyId == actor.CompanyId), ct)).Single();

    private async Task<EhsAction> LockAsync(Actor actor, Guid id, CancellationToken ct)
    {
        await support.LockAsync("ehs_actions", id, ct);
        var a = await db.EhsActions.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == actor.CompanyId, ct);
        if (a is null || !actor.CanAccessBranch(a.BranchId)) throw new NotFoundException("Action not found.");
        return a;
    }
}
