using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;
using Rajex.Domain.Common;
using Rajex.Domain.Ehs;
using Rajex.Domain.Identity;
using Rajex.Infrastructure.Persistence;
using Rajex.Infrastructure.Services.Purchasing;

namespace Rajex.Infrastructure.Services.Ehs;

public record ChecklistInput([Required, MaxLength(20)] string Code, [Required, MaxLength(200)] string Name, bool IsActive,
    [Required, MinLength(1), MaxLength(100)] List<string> Items);
public record ChecklistView(Guid Id, string Code, string Name, bool IsActive, IReadOnlyList<string> Items);

public record SafetyInspectionInput(Guid BranchId, Guid ChecklistId, DateOnly InspectionDate, [Required, MaxLength(200)] string Area,
    [MaxLength(100)] string? Inspector, [MaxLength(2000)] string? Notes);
public record InspectionResultInput(int LineNo, ChecklistResult? Result, [MaxLength(1000)] string? Remarks);
public record InspectionResultsInput([Required, MaxLength(100)] List<InspectionResultInput> Items, [MaxLength(2000)] string? Notes);
/// <summary>Owner and due date given to the actions raised for failed items.</summary>
public record InspectionCompleteInput([MaxLength(100)] string? ActionOwner, DateOnly? ActionDueDate);
public record InspectionCancelInput([Required, MaxLength(500)] string Reason);

public record SafetyInspectionItemView(int LineNo, string Text, ChecklistResult? Result, string? Remarks, Guid? ActionId);
public record SafetyInspectionView(Guid Id, string Number, Guid BranchId, Guid ChecklistId, string ChecklistName, DateOnly InspectionDate, string Area,
    string? Inspector, SafetyInspectionStatus Status, string? Notes, int Passed, int Failed, int NotApplicable, int Pending, decimal? Score,
    DateTimeOffset? CompletedAt, string? CancelReason, DateTimeOffset CreatedAt, IReadOnlyList<SafetyInspectionItemView> Items);

/// <summary>
/// Safety inspections against reusable checklists. The checklist's items are copied onto the inspection (so later checklist edits do not
/// change past inspections). Completing needs a result on every item and a remark on every failure, and raises one EHS action per failed item.
/// Score = passed ÷ (passed + failed) × 100; not-applicable items are left out.
/// </summary>
public class EhsInspectionService(RajexDbContext db, EhsSupport support, AuditWriter audit)
{
    public const string DocType = "EHS_INSPECTION";
    public const string Prefix = "SIN";

    public async Task<IReadOnlyList<ChecklistView>> ChecklistsAsync(Actor actor, CancellationToken ct = default)
    {
        actor.Require(Permissions.EhsView);
        var rows = await db.EhsChecklists.AsNoTracking().Include(c => c.Items).Where(c => c.CompanyId == actor.CompanyId).OrderBy(c => c.Code).ToListAsync(ct);
        return rows.Select(ChecklistViewOf).ToList();
    }

    public async Task<ChecklistView> SaveChecklistAsync(Actor actor, Guid? id, ChecklistInput input, CancellationToken ct = default)
    {
        actor.Require(Permissions.EhsManage);
        var code = PurchasingSupport.Clean(input.Code, 20)?.ToUpperInvariant() ?? throw new BusinessRuleException("checklist.code", "Code is required.");
        var name = PurchasingSupport.Clean(input.Name, 200) ?? throw new BusinessRuleException("checklist.name", "Name is required.");
        var items = (input.Items ?? []).Select(t => PurchasingSupport.Clean(t, 500)).Where(t => t is not null).Select(t => t!).ToList();
        if (items.Count == 0) throw new BusinessRuleException("checklist.items", "Add at least one item to check.");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        EhsChecklist c;
        if (id is { } existing)
        {
            c = await db.EhsChecklists.Include(x => x.Items).FirstOrDefaultAsync(x => x.Id == existing && x.CompanyId == actor.CompanyId, ct)
                ?? throw new NotFoundException("Checklist not found.");
            db.EhsChecklistItems.RemoveRange(c.Items);
            c.Items.Clear();
            await db.SaveChangesAsync(ct);
        }
        else
        {
            c = new EhsChecklist { CompanyId = actor.CompanyId };
            db.EhsChecklists.Add(c);
        }
        c.Code = code; c.Name = name; c.IsActive = input.IsActive;
        for (var n = 0; n < items.Count; n++) c.Items.Add(new EhsChecklistItem { ChecklistId = c.Id, LineNo = n + 1, Text = items[n] });
        audit.Add(actor.CompanyId, id is null ? "ehs_checklist.created" : "ehs_checklist.updated", nameof(EhsChecklist), c.Id, new { c.Code, items = items.Count });
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException ex) when (PurchasingSupport.IsUniqueViolation(ex))
        {
            throw new BusinessRuleException("checklist.code_taken", $"Checklist code {code} is already used.");
        }
        await tx.CommitAsync(ct);
        return ChecklistViewOf(c);
    }

    public async Task<IReadOnlyList<SafetyInspectionView>> ListAsync(Actor actor, SafetyInspectionStatus? status, CancellationToken ct = default)
    {
        actor.Require(Permissions.EhsView);
        var q = db.EhsInspections.AsNoTracking().Where(i => i.CompanyId == actor.CompanyId);
        if (actor.BranchScope is { } scope) q = q.Where(i => scope.Contains(i.BranchId));
        if (status is { } s) q = q.Where(i => i.Status == s);
        var ids = await q.OrderByDescending(i => i.InspectionDate).ThenByDescending(i => i.CreatedAt).Take(300).Select(i => i.Id).ToListAsync(ct);
        return await ViewsAsync(ids, ct);
    }

    public async Task<SafetyInspectionView> GetAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        actor.Require(Permissions.EhsView);
        var i = await db.EhsInspections.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == actor.CompanyId, ct);
        if (i is null || !actor.CanAccessBranch(i.BranchId)) throw new NotFoundException("Inspection not found.");
        return (await ViewsAsync([id], ct))[0];
    }

    public async Task<(SafetyInspectionView View, bool Replayed)> CreateAsync(Actor actor, SafetyInspectionInput input, string? key, CancellationToken ct = default)
    {
        actor.Require(Permissions.EhsManage);
        if (key is not null && await db.EhsInspections.AsNoTracking().FirstOrDefaultAsync(x => x.CompanyId == actor.CompanyId && x.IdempotencyKey == key, ct) is { } prior)
            return (await GetAsync(actor, prior.Id, ct), true);
        await support.BranchAsync(actor, input.BranchId, ct);
        var checklist = await db.EhsChecklists.AsNoTracking().Include(c => c.Items)
            .FirstOrDefaultAsync(c => c.Id == input.ChecklistId && c.CompanyId == actor.CompanyId, ct)
            ?? throw new BusinessRuleException("inspection.checklist", "Checklist not found.");
        if (!checklist.IsActive) throw new BusinessRuleException("inspection.checklist", "That checklist is inactive.");
        if (input.InspectionDate > EhsSupport.Today) throw new BusinessRuleException("inspection.date", "The inspection date is in the future.");
        var i = new EhsInspection
        {
            CompanyId = actor.CompanyId, BranchId = input.BranchId, ChecklistId = checklist.Id, InspectionDate = input.InspectionDate,
            Area = PurchasingSupport.Clean(input.Area, 200) ?? throw new BusinessRuleException("inspection.area", "Say which area was inspected."),
            Inspector = PurchasingSupport.Clean(input.Inspector, 100), Notes = PurchasingSupport.Clean(input.Notes, 2000),
            Status = SafetyInspectionStatus.Draft, IdempotencyKey = key,
        };
        foreach (var item in checklist.Items.OrderBy(x => x.LineNo))
            i.Items.Add(new EhsInspectionItem { InspectionId = i.Id, LineNo = item.LineNo, Text = item.Text });
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        i.Number = await support.NumberAsync(actor.CompanyId, i.BranchId, i.InspectionDate, DocType, Prefix, ct);
        db.EhsInspections.Add(i);
        audit.Add(actor.CompanyId, "ehs_inspection.created", nameof(EhsInspection), i.Id, new { i.Number, checklist = checklist.Code, i.Area });
        try { await db.SaveChangesAsync(ct); await tx.CommitAsync(ct); }
        catch (DbUpdateException ex) when (key is not null && PurchasingSupport.IsUniqueViolation(ex))
        {
            await tx.RollbackAsync(ct);
            db.ChangeTracker.Clear();
            var won = await db.EhsInspections.AsNoTracking().FirstAsync(x => x.CompanyId == actor.CompanyId && x.IdempotencyKey == key, ct);
            return (await GetAsync(actor, won.Id, ct), true);
        }
        return (await GetAsync(actor, i.Id, ct), false);
    }

    public async Task<SafetyInspectionView> SaveResultsAsync(Actor actor, Guid id, InspectionResultsInput input, CancellationToken ct = default)
    {
        actor.Require(Permissions.EhsManage);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var i = await LockAsync(actor, id, ct);
        if (i.Status != SafetyInspectionStatus.Draft) throw new BusinessRuleException("inspection.state", "Results can only be recorded on a draft inspection.");
        foreach (var r in input.Items ?? [])
        {
            var item = i.Items.FirstOrDefault(x => x.LineNo == r.LineNo) ?? throw new BusinessRuleException("inspection.line", $"Line {r.LineNo} is not on this inspection.");
            if (r.Result is { } res && !Enum.IsDefined(res)) throw new BusinessRuleException("validation", "Unknown result.");
            item.Result = r.Result; item.Remarks = PurchasingSupport.Clean(r.Remarks, 1000);
        }
        if (input.Notes is not null) i.Notes = PurchasingSupport.Clean(input.Notes, 2000);
        audit.Add(actor.CompanyId, "ehs_inspection.results", nameof(EhsInspection), i.Id, new { i.Number });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return await GetAsync(actor, id, ct);
    }

    public async Task<SafetyInspectionView> CompleteAsync(Actor actor, Guid id, InspectionCompleteInput input, CancellationToken ct = default)
    {
        actor.Require(Permissions.EhsManage);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var i = await LockAsync(actor, id, ct);
        if (i.Status == SafetyInspectionStatus.Completed) return await GetAsync(actor, id, ct);
        if (i.Status != SafetyInspectionStatus.Draft) throw new BusinessRuleException("inspection.state", "This inspection is cancelled.");
        if (i.Items.FirstOrDefault(x => x.Result is null) is { } pending)
            throw new BusinessRuleException("inspection.pending", $"Record a result for line {pending.LineNo} ({pending.Text}).");
        if (i.Items.FirstOrDefault(x => x.Result == ChecklistResult.Fail && x.Remarks is null) is { } bare)
            throw new BusinessRuleException("inspection.remarks", $"Describe what was found on failed line {bare.LineNo}.");
        foreach (var item in i.Items.Where(x => x.Result == ChecklistResult.Fail).OrderBy(x => x.LineNo))
        {
            var a = EhsSupport.NewAction(i.CompanyId, i.BranchId, EhsActionSource.Inspection, i.Id,
                new EhsActionInput($"{item.Text}: {item.Remarks}", input.ActionOwner, input.ActionDueDate));
            db.EhsActions.Add(a);
            item.ActionId = a.Id;
        }
        // Lines are written while the inspection is still a draft: the database freezes the lines of a completed inspection.
        await db.SaveChangesAsync(ct);
        i.Status = SafetyInspectionStatus.Completed; i.CompletedBy = actor.UserId; i.CompletedAt = DateTimeOffset.UtcNow;
        audit.Add(actor.CompanyId, "ehs_inspection.completed", nameof(EhsInspection), i.Id,
            new { i.Number, failed = i.Items.Count(x => x.Result == ChecklistResult.Fail) });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return await GetAsync(actor, id, ct);
    }

    public async Task<SafetyInspectionView> CancelAsync(Actor actor, Guid id, string reason, CancellationToken ct = default)
    {
        actor.Require(Permissions.EhsManage);
        var why = PurchasingSupport.Clean(reason, 500) ?? throw new BusinessRuleException("inspection.reason", "Give a reason.");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var i = await LockAsync(actor, id, ct);
        if (i.Status == SafetyInspectionStatus.Cancelled) return await GetAsync(actor, id, ct);
        if (i.Status != SafetyInspectionStatus.Draft) throw new BusinessRuleException("inspection.state", "A completed inspection cannot be cancelled.");
        i.Status = SafetyInspectionStatus.Cancelled; i.CancelReason = why;
        audit.Add(actor.CompanyId, "ehs_inspection.cancelled", nameof(EhsInspection), i.Id, new { i.Number, reason = why });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return await GetAsync(actor, id, ct);
    }

    private static ChecklistView ChecklistViewOf(EhsChecklist c) =>
        new(c.Id, c.Code, c.Name, c.IsActive, c.Items.OrderBy(x => x.LineNo).Select(x => x.Text).ToList());

    public static decimal? Score(int passed, int failed) => passed + failed == 0 ? null : Math.Round(passed * 100m / (passed + failed), 1);

    private async Task<EhsInspection> LockAsync(Actor actor, Guid id, CancellationToken ct)
    {
        await support.LockAsync("ehs_inspections", id, ct);
        var i = await db.EhsInspections.Include(x => x.Items).FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == actor.CompanyId, ct);
        if (i is null || !actor.CanAccessBranch(i.BranchId)) throw new NotFoundException("Inspection not found.");
        return i;
    }

    private async Task<List<SafetyInspectionView>> ViewsAsync(List<Guid> ids, CancellationToken ct)
    {
        var rows = await db.EhsInspections.AsNoTracking().Include(i => i.Items).Where(i => ids.Contains(i.Id)).ToListAsync(ct);
        var clIds = rows.Select(r => r.ChecklistId).Distinct().ToList();
        var names = await db.EhsChecklists.AsNoTracking().Where(c => clIds.Contains(c.Id)).ToDictionaryAsync(c => c.Id, c => c.Name, ct);
        var byId = rows.ToDictionary(r => r.Id);
        return ids.Where(byId.ContainsKey).Select(id => byId[id]).Select(i =>
        {
            int Count(ChecklistResult? r) => i.Items.Count(x => x.Result == r);
            var (pass, fail) = (Count(ChecklistResult.Pass), Count(ChecklistResult.Fail));
            return new SafetyInspectionView(i.Id, i.Number, i.BranchId, i.ChecklistId, names.GetValueOrDefault(i.ChecklistId, ""), i.InspectionDate, i.Area,
                i.Inspector, i.Status, i.Notes, pass, fail, Count(ChecklistResult.NotApplicable), Count(null), Score(pass, fail), i.CompletedAt, i.CancelReason,
                i.CreatedAt, i.Items.OrderBy(x => x.LineNo).Select(x => new SafetyInspectionItemView(x.LineNo, x.Text, x.Result, x.Remarks, x.ActionId)).ToList());
        }).ToList();
    }
}
