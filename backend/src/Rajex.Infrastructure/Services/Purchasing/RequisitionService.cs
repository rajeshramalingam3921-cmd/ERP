using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;
using Rajex.Domain.Common;
using Rajex.Domain.Identity;
using Rajex.Domain.Purchasing;
using Rajex.Infrastructure.Persistence;

namespace Rajex.Infrastructure.Services.Purchasing;

public record RequisitionLineInput([Required, MaxLength(500)] string Description, decimal Quantity, [MaxLength(20)] string? Uom, decimal EstimatedRate, Guid? AccountId);
public record RequisitionInput(Guid BranchId, DateOnly RequisitionDate, DateOnly? RequiredBy, [MaxLength(1000)] string? Notes,
    [Required, MinLength(1), MaxLength(200)] List<RequisitionLineInput> Lines);

public record RequisitionLineView(Guid Id, int LineNo, string Description, decimal Quantity, string Uom, decimal EstimatedRate, Guid? AccountId, decimal OrderedQuantity);
public record RequisitionView(Guid Id, string? Number, Guid BranchId, DateOnly RequisitionDate, DateOnly? RequiredBy, RequisitionStatus Status, string? Notes,
    decimal EstimatedTotal, string? RejectionReason, Guid? CreatedBy, DateTimeOffset CreatedAt, Guid? ApprovedBy, DateTimeOffset? ApprovedAt,
    IReadOnlyList<RequisitionLineView> Lines);

public class RequisitionService(RajexDbContext db, PurchasingSupport support, AuditWriter audit, WorkflowService workflow)
{
    public const string DocType = "PURCHASE_REQUISITION";
    public const string Prefix = "PR";

    public static RequisitionView View(PurchaseRequisition r) => new(r.Id, r.Number, r.BranchId, r.RequisitionDate, r.RequiredBy, r.Status, r.Notes,
        r.Lines.Sum(l => PurchaseRules.LineAmount(l.Quantity, l.EstimatedRate)), r.RejectionReason, r.CreatedBy, r.CreatedAt, r.ApprovedBy, r.ApprovedAt,
        r.Lines.OrderBy(l => l.LineNo).Select(l => new RequisitionLineView(l.Id, l.LineNo, l.Description, l.Quantity, l.Uom, l.EstimatedRate, l.AccountId, l.OrderedQuantity)).ToList());

    public async Task<Paged<RequisitionView>> ListAsync(Actor actor, RequisitionStatus? status, PageRequest page, CancellationToken ct = default)
    {
        actor.Require(Permissions.PurchaseView);
        var q = db.PurchaseRequisitions.AsNoTracking().Include(r => r.Lines).Where(r => r.CompanyId == actor.CompanyId);
        if (actor.BranchScope is { } scope) q = q.Where(r => scope.Contains(r.BranchId));
        if (status is { } s) q = q.Where(r => r.Status == s);
        var total = await q.CountAsync(ct);
        var items = await q.OrderByDescending(r => r.RequisitionDate).ThenByDescending(r => r.CreatedAt).Skip(page.Skip).Take(page.SafeSize).ToListAsync(ct);
        return new Paged<RequisitionView>(items.Select(View).ToList(), page.SafePage, page.SafeSize, total);
    }

    public async Task<RequisitionView> GetAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        actor.Require(Permissions.PurchaseView);
        var r = await db.PurchaseRequisitions.AsNoTracking().Include(x => x.Lines).FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == actor.CompanyId, ct);
        if (r is null || !actor.CanAccessBranch(r.BranchId)) throw new NotFoundException("Requisition not found.");
        return View(r);
    }

    public async Task<(RequisitionView View, bool Replayed)> CreateAsync(Actor actor, RequisitionInput input, string? key, CancellationToken ct = default)
    {
        actor.Require(Permissions.PurchaseCreate);
        if (key is not null && await db.PurchaseRequisitions.AsNoTracking().Include(r => r.Lines).FirstOrDefaultAsync(r => r.CompanyId == actor.CompanyId && r.IdempotencyKey == key, ct) is { } existing)
            return (View(existing), true);
        await ValidateAsync(actor, input, ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var r = new PurchaseRequisition { CompanyId = actor.CompanyId, Status = RequisitionStatus.Draft, IdempotencyKey = key };
        Apply(r, input);
        r.Number = await support.NumberAsync(actor.CompanyId, r.BranchId, r.RequisitionDate, DocType, Prefix, ct);
        db.PurchaseRequisitions.Add(r);
        audit.Add(actor.CompanyId, "requisition.created", nameof(PurchaseRequisition), r.Id, new { r.Number, lines = r.Lines.Count });
        try { await db.SaveChangesAsync(ct); await tx.CommitAsync(ct); }
        catch (DbUpdateException ex) when (key is not null && PurchasingSupport.IsUniqueViolation(ex))
        {
            await tx.RollbackAsync(ct);
            db.ChangeTracker.Clear();
            var winner = await db.PurchaseRequisitions.AsNoTracking().Include(x => x.Lines).FirstAsync(x => x.CompanyId == actor.CompanyId && x.IdempotencyKey == key, ct);
            return (View(winner), true);
        }
        return (View(r), false);
    }

    public async Task<RequisitionView> UpdateAsync(Actor actor, Guid id, RequisitionInput input, CancellationToken ct = default)
    {
        actor.Require(Permissions.PurchaseCreate);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var r = await LockAsync(actor, id, ct);
        if (r.Status is not (RequisitionStatus.Draft or RequisitionStatus.Rejected))
            throw new BusinessRuleException("requisition.not_editable", $"A {r.Status} requisition cannot be edited.");
        if (input.BranchId != r.BranchId) throw new BusinessRuleException("requisition.branch", "The branch of a numbered requisition cannot change.");
        await ValidateAsync(actor, input, ct);
        db.PurchaseRequisitionLines.RemoveRange(r.Lines);
        await db.SaveChangesAsync(ct);
        r.Lines.Clear();
        Apply(r, input);
        r.Status = RequisitionStatus.Draft;
        audit.Add(actor.CompanyId, "requisition.updated", nameof(PurchaseRequisition), r.Id, new { lines = r.Lines.Count });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return View(r);
    }

    /// <summary>Submits for approval; when the company does not require purchase approval it is approved immediately.</summary>
    public async Task<RequisitionView> SubmitAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        actor.Require(Permissions.PurchaseCreate);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var r = await LockAsync(actor, id, ct);
        if (r.Status is RequisitionStatus.PendingApproval or RequisitionStatus.Approved) return View(r);
        if (r.Status is not (RequisitionStatus.Draft or RequisitionStatus.Rejected))
            throw new BusinessRuleException("requisition.state", $"Only drafts can be submitted (current: {r.Status}).");
        r.SubmittedBy = actor.UserId; r.SubmittedAt = DateTimeOffset.UtcNow; r.RejectionReason = null;
        var company = await support.CompanyAsync(actor.CompanyId, ct);
        var estimated = r.Lines.Sum(l => l.Quantity * l.EstimatedRate);
        if (company.RequirePurchaseApproval || await workflow.AppliesAsync(actor.CompanyId, nameof(PurchaseRequisition), estimated, ct)) r.Status = RequisitionStatus.PendingApproval;
        else { r.Status = RequisitionStatus.Approved; r.ApprovedBy = actor.UserId; r.ApprovedAt = DateTimeOffset.UtcNow; }
        audit.Add(actor.CompanyId, "requisition.submitted", nameof(PurchaseRequisition), r.Id, new { r.Status });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return View(r);
    }

    public async Task<RequisitionView> ApproveAsync(Actor actor, Guid id, string? note = null, CancellationToken ct = default)
    {
        await workflow.RequireApproverAsync(actor, nameof(PurchaseRequisition), ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var r = await LockAsync(actor, id, ct);
        if (r.Status == RequisitionStatus.Approved && r.ApprovedBy == actor.UserId) return View(r);
        if (r.Status != RequisitionStatus.PendingApproval) throw new BusinessRuleException("requisition.state", $"Only requisitions awaiting approval can be approved (current: {r.Status}).");
        PurchasingSupport.EnsureNotMaker(actor, r, "requisition");
        if (await workflow.ApproveAsync(actor, nameof(PurchaseRequisition), r.Id, note, ct))
        {
            r.Status = RequisitionStatus.Approved; r.ApprovedBy = actor.UserId; r.ApprovedAt = DateTimeOffset.UtcNow;
            audit.Add(actor.CompanyId, "requisition.approved", nameof(PurchaseRequisition), r.Id);
        }
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return View(r);
    }

    public async Task<RequisitionView> RejectAsync(Actor actor, Guid id, string reason, CancellationToken ct = default)
    {
        await workflow.RequireApproverAsync(actor, nameof(PurchaseRequisition), ct);
        if (string.IsNullOrWhiteSpace(reason)) throw new BusinessRuleException("requisition.reason_required", "A rejection reason is required.");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var r = await LockAsync(actor, id, ct);
        if (r.Status != RequisitionStatus.PendingApproval) throw new BusinessRuleException("requisition.state", $"Only requisitions awaiting approval can be rejected (current: {r.Status}).");
        PurchasingSupport.EnsureNotMaker(actor, r, "requisition");
        await workflow.RejectAsync(actor, nameof(PurchaseRequisition), r.Id, reason, ct);
        r.Status = RequisitionStatus.Rejected; r.RejectionReason = reason.Trim();
        audit.Add(actor.CompanyId, "requisition.rejected", nameof(PurchaseRequisition), r.Id, new { reason });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return View(r);
    }

    /// <summary>Cancels an unordered requisition, or closes an approved one so its remaining quantity cannot be ordered.</summary>
    public async Task<RequisitionView> CancelAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        actor.Require(Permissions.PurchaseCreate);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var r = await LockAsync(actor, id, ct);
        if (r.Status is RequisitionStatus.Cancelled or RequisitionStatus.Closed) return View(r);
        if (r.Status == RequisitionStatus.Approved && r.Lines.Any(l => l.OrderedQuantity > 0))
        {
            r.Status = RequisitionStatus.Closed;
            audit.Add(actor.CompanyId, "requisition.closed", nameof(PurchaseRequisition), r.Id);
        }
        else
        {
            r.Status = RequisitionStatus.Cancelled;
            audit.Add(actor.CompanyId, "requisition.cancelled", nameof(PurchaseRequisition), r.Id);
        }
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return View(r);
    }

    private async Task<PurchaseRequisition> LockAsync(Actor actor, Guid id, CancellationToken ct)
    {
        await support.LockAsync("purchase_requisitions", id, ct);
        var r = await db.PurchaseRequisitions.Include(x => x.Lines).FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == actor.CompanyId, ct);
        if (r is null || !actor.CanAccessBranch(r.BranchId)) throw new NotFoundException("Requisition not found.");
        return r;
    }

    private async Task ValidateAsync(Actor actor, RequisitionInput input, CancellationToken ct)
    {
        await support.BranchAsync(actor, input.BranchId, ct);
        if (input.Lines is not { Count: > 0 }) throw new BusinessRuleException("requisition.lines", "Add at least one line.");
        if (input.RequiredBy is { } rb && rb < input.RequisitionDate) throw new BusinessRuleException("requisition.required_by", "Required-by date is before the requisition date.");
        for (var i = 0; i < input.Lines.Count; i++)
        {
            var l = input.Lines[i];
            if (string.IsNullOrWhiteSpace(l.Description)) throw new BusinessRuleException("requisition.description", $"Line {i + 1}: description is required.");
            PurchaseRules.ValidateQuantity(l.Quantity, i + 1);
            PurchaseRules.ValidateRate(l.EstimatedRate, i + 1);
        }
        var accIds = input.Lines.Where(l => l.AccountId is not null).Select(l => l.AccountId!.Value).ToList();
        if (accIds.Count > 0) await support.PurchaseAccountsAsync(actor.CompanyId, accIds, ct);
    }

    private static void Apply(PurchaseRequisition r, RequisitionInput input)
    {
        r.BranchId = input.BranchId; r.RequisitionDate = input.RequisitionDate; r.RequiredBy = input.RequiredBy;
        r.Notes = PurchasingSupport.Clean(input.Notes, 1000);
        var n = 0;
        foreach (var l in input.Lines)
            r.Lines.Add(new PurchaseRequisitionLine
            {
                RequisitionId = r.Id, LineNo = ++n, Description = l.Description.Trim(), Quantity = l.Quantity,
                Uom = PurchasingSupport.Clean(l.Uom, 20)?.ToUpperInvariant() ?? "NOS", EstimatedRate = l.EstimatedRate, AccountId = l.AccountId,
            });
    }
}
