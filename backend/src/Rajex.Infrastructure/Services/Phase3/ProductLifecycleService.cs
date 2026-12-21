using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;
using Rajex.Domain.Common;
using Rajex.Domain.Documents;
using Rajex.Domain.Identity;
using Rajex.Domain.Manufacturing;
using Rajex.Infrastructure.Persistence;
using Rajex.Infrastructure.Services.Purchasing;

namespace Rajex.Infrastructure.Services.Phase3;

public record EcrInput(Guid BranchId, Guid ItemId, Guid? BomId, [Required, MaxLength(200)] string Title, [Required, MaxLength(2000)] string Problem,
    [MaxLength(2000)] string? ProposedChange, EngineeringChangePriority Priority);
public record PlmNoteInput([MaxLength(500)] string? Note);
public record PlmReasonInput([Required, MaxLength(500)] string Reason);
public record EcrLinkInput(Guid EngineeringChangeId);
public record EcrView(Guid Id, string? Number, Guid BranchId, Guid ItemId, string ItemCode, string ItemName, Guid? BomId, string? BomCode, string Title, string Problem,
    string? ProposedChange, EngineeringChangePriority Priority, ChangeRequestStatus Status, Guid? SubmittedBy, DateTimeOffset? SubmittedAt, Guid? DecidedBy,
    DateTimeOffset? DecidedAt, string? DecisionNote, Guid? EngineeringChangeId, string? EngineeringChangeNumber, string? EngineeringChangeStatus,
    Guid? CreatedBy, DateTimeOffset CreatedAt);

public record DesignInput(Guid ItemId, [Required, MaxLength(200)] string Title, [MaxLength(4000)] string? Specification, IReadOnlyList<Guid>? DocumentIds);
public record DesignDocumentRef(Guid Id, string DocNumber, string Title, int CurrentVersionNo, string Status);
public record DesignView(Guid Id, Guid ItemId, string ItemCode, string ItemName, int Revision, string Title, string? Specification, ProductDesignStatus Status,
    IReadOnlyList<DesignDocumentRef> Documents, Guid? SubmittedBy, DateTimeOffset? SubmittedAt, Guid? ReleasedBy, DateTimeOffset? ReleasedAt, string? ReviewNote,
    Guid? CreatedBy, DateTimeOffset CreatedAt);

/// <summary>
/// Product lifecycle records (15): engineering change requests and product design revisions. Raising and editing needs <c>plm.manage</c>;
/// accepting a request or releasing a design needs <c>plm.approve</c> and must be done by someone other than the person who submitted it.
/// Reading needs <c>inventory.view</c>, as for BOMs and engineering change orders.
/// </summary>
public class ProductLifecycleService(RajexDbContext db, PurchasingSupport support, AuditWriter audit)
{
    public const string EcrDocType = "ENG_CHANGE_REQ";

    // ---------------- Engineering change requests ----------------

    public async Task<List<EcrView>> RequestsAsync(Actor actor, ChangeRequestStatus? status, CancellationToken ct = default)
    {
        actor.Require(Permissions.InventoryView);
        var q = db.EngineeringChangeRequests.AsNoTracking().Where(r => r.CompanyId == actor.CompanyId);
        if (actor.BranchScope is { } scope) q = q.Where(r => scope.Contains(r.BranchId));
        if (status is { } s) q = q.Where(r => r.Status == s);
        return await EcrViewsAsync(await q.OrderByDescending(r => r.CreatedAt).Take(300).ToListAsync(ct), ct);
    }

    public async Task<EcrView> RequestAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        actor.Require(Permissions.InventoryView);
        var r = await db.EngineeringChangeRequests.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == actor.CompanyId, ct);
        if (r is null || !actor.CanAccessBranch(r.BranchId)) throw new NotFoundException("Change request not found.");
        return (await EcrViewsAsync([r], ct))[0];
    }

    public async Task<EcrView> CreateRequestAsync(Actor actor, EcrInput input, CancellationToken ct = default)
    {
        actor.Require(Permissions.PlmManage);
        await support.BranchAsync(actor, input.BranchId, ct);
        var r = new EngineeringChangeRequest { CompanyId = actor.CompanyId, BranchId = input.BranchId, Status = ChangeRequestStatus.Draft };
        await ApplyAsync(actor, r, input, ct);
        db.EngineeringChangeRequests.Add(r);
        audit.Add(actor.CompanyId, "ecr.created", nameof(EngineeringChangeRequest), r.Id, new { r.ItemId, r.Priority });
        await db.SaveChangesAsync(ct);
        return (await EcrViewsAsync([r], ct))[0];
    }

    public async Task<EcrView> UpdateRequestAsync(Actor actor, Guid id, EcrInput input, CancellationToken ct = default)
    {
        actor.Require(Permissions.PlmManage);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var r = await LockRequestAsync(actor, id, ct);
        if (r.Status != ChangeRequestStatus.Draft) throw new BusinessRuleException("ecr.state", "Only a draft change request can be edited.");
        if (input.BranchId != r.BranchId) throw new BusinessRuleException("ecr.branch_fixed", "The branch of a change request cannot change.");
        await ApplyAsync(actor, r, input, ct);
        audit.Add(actor.CompanyId, "ecr.updated", nameof(EngineeringChangeRequest), r.Id, new { r.ItemId, r.Priority });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return (await EcrViewsAsync([r], ct))[0];
    }

    public async Task<EcrView> SubmitRequestAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        actor.Require(Permissions.PlmManage);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var r = await LockRequestAsync(actor, id, ct);
        if (r.Status != ChangeRequestStatus.Submitted)
        {
            if (r.Status != ChangeRequestStatus.Draft) throw new BusinessRuleException("ecr.state", $"This change request is {r.Status.ToString().ToLowerInvariant()}.");
            r.Number ??= await support.NumberAsync(actor.CompanyId, r.BranchId, DateOnly.FromDateTime(DateTime.UtcNow), EcrDocType, "ECR", ct);
            r.Status = ChangeRequestStatus.Submitted; r.SubmittedBy = actor.UserId; r.SubmittedAt = DateTimeOffset.UtcNow;
            r.DecidedBy = null; r.DecidedAt = null; r.DecisionNote = null;
            audit.Add(actor.CompanyId, "ecr.submitted", nameof(EngineeringChangeRequest), r.Id, new { r.Number });
            await db.SaveChangesAsync(ct);
        }
        await tx.CommitAsync(ct);
        return (await EcrViewsAsync([r], ct))[0];
    }

    public Task<EcrView> AcceptRequestAsync(Actor actor, Guid id, string? note, CancellationToken ct = default) =>
        DecideAsync(actor, id, ChangeRequestStatus.Accepted, PurchasingSupport.Clean(note, 500), ct);

    public Task<EcrView> RejectRequestAsync(Actor actor, Guid id, string reason, CancellationToken ct = default) =>
        DecideAsync(actor, id, ChangeRequestStatus.Rejected,
            PurchasingSupport.Clean(reason, 500) ?? throw new BusinessRuleException("validation", "Give a reason for rejecting the request."), ct);

    private async Task<EcrView> DecideAsync(Actor actor, Guid id, ChangeRequestStatus to, string? note, CancellationToken ct)
    {
        actor.Require(Permissions.PlmApprove);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var r = await LockRequestAsync(actor, id, ct);
        if (r.Status != to)
        {
            if (r.Status != ChangeRequestStatus.Submitted) throw new BusinessRuleException("ecr.state", "Only a submitted change request can be decided.");
            if (r.SubmittedBy == actor.UserId)
                throw new BusinessRuleException("ecr.self_approval", "A change request must be decided by someone other than the person who submitted it.");
            r.Status = to; r.DecidedBy = actor.UserId; r.DecidedAt = DateTimeOffset.UtcNow; r.DecisionNote = note;
            audit.Add(actor.CompanyId, to == ChangeRequestStatus.Accepted ? "ecr.accepted" : "ecr.rejected", nameof(EngineeringChangeRequest), r.Id, new { r.Number, note });
            await db.SaveChangesAsync(ct);
        }
        await tx.CommitAsync(ct);
        return (await EcrViewsAsync([r], ct))[0];
    }

    public async Task<EcrView> CancelRequestAsync(Actor actor, Guid id, string reason, CancellationToken ct = default)
    {
        actor.Require(Permissions.PlmManage);
        var why = PurchasingSupport.Clean(reason, 500) ?? throw new BusinessRuleException("validation", "Give a reason.");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var r = await LockRequestAsync(actor, id, ct);
        if (r.Status != ChangeRequestStatus.Cancelled)
        {
            if (r.Status is not (ChangeRequestStatus.Draft or ChangeRequestStatus.Submitted))
                throw new BusinessRuleException("ecr.state", $"A {r.Status.ToString().ToLowerInvariant()} change request cannot be cancelled.");
            r.Status = ChangeRequestStatus.Cancelled; r.DecisionNote = why;
            audit.Add(actor.CompanyId, "ecr.cancelled", nameof(EngineeringChangeRequest), r.Id, new { r.Number, reason = why });
            await db.SaveChangesAsync(ct);
        }
        await tx.CommitAsync(ct);
        return (await EcrViewsAsync([r], ct))[0];
    }

    /// <summary>Records the engineering change order (ECO) that carries out an accepted request. The ECO must change a BOM of the same product.</summary>
    public async Task<EcrView> LinkOrderAsync(Actor actor, Guid id, Guid changeId, CancellationToken ct = default)
    {
        actor.Require(Permissions.PlmManage);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var r = await LockRequestAsync(actor, id, ct);
        if (r.Status != ChangeRequestStatus.Accepted) throw new BusinessRuleException("ecr.state", "Only an accepted change request is carried out by a change order.");
        var eco = await db.EngineeringChanges.AsNoTracking().FirstOrDefaultAsync(e => e.Id == changeId && e.CompanyId == actor.CompanyId, ct)
            ?? throw new BusinessRuleException("ecr.eco", "Change order not found.");
        var finished = await db.Boms.AsNoTracking().Where(b => b.Id == eco.BomId).Select(b => b.FinishedItemId).FirstAsync(ct);
        if (finished != r.ItemId) throw new BusinessRuleException("ecr.eco", "That change order changes a BOM of a different product.");
        if (eco.Status is EngineeringChangeStatus.Rejected or EngineeringChangeStatus.Cancelled)
            throw new BusinessRuleException("ecr.eco", "That change order was rejected or cancelled.");
        if (r.EngineeringChangeId != changeId)
        {
            r.EngineeringChangeId = changeId;
            audit.Add(actor.CompanyId, "ecr.linked", nameof(EngineeringChangeRequest), r.Id, new { r.Number, eco = eco.Number });
            await db.SaveChangesAsync(ct);
        }
        await tx.CommitAsync(ct);
        return (await EcrViewsAsync([r], ct))[0];
    }

    private async Task ApplyAsync(Actor actor, EngineeringChangeRequest r, EcrInput input, CancellationToken ct)
    {
        if (!Enum.IsDefined(input.Priority)) throw new BusinessRuleException("validation", "Unknown priority.");
        if (!await db.Items.AsNoTracking().AnyAsync(i => i.Id == input.ItemId && i.CompanyId == actor.CompanyId, ct))
            throw new BusinessRuleException("ecr.item", "Product not found.");
        if (input.BomId is { } bomId)
        {
            var bom = await db.Boms.AsNoTracking().FirstOrDefaultAsync(b => b.Id == bomId && b.CompanyId == actor.CompanyId, ct)
                ?? throw new BusinessRuleException("ecr.bom", "BOM not found.");
            if (bom.FinishedItemId != input.ItemId) throw new BusinessRuleException("ecr.bom", "That BOM is for a different product.");
        }
        r.ItemId = input.ItemId; r.BomId = input.BomId; r.Priority = input.Priority;
        r.Title = PurchasingSupport.Clean(input.Title, 200) ?? throw new BusinessRuleException("validation", "Title is required.");
        r.Problem = PurchasingSupport.Clean(input.Problem, 2000) ?? throw new BusinessRuleException("validation", "Describe the problem or improvement.");
        r.ProposedChange = PurchasingSupport.Clean(input.ProposedChange, 2000);
    }

    private async Task<EngineeringChangeRequest> LockRequestAsync(Actor actor, Guid id, CancellationToken ct)
    {
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM engineering_change_requests WHERE id = {id} FOR UPDATE", ct);
        var r = await db.EngineeringChangeRequests.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == actor.CompanyId, ct);
        if (r is null || !actor.CanAccessBranch(r.BranchId)) throw new NotFoundException("Change request not found.");
        return r;
    }

    private async Task<List<EcrView>> EcrViewsAsync(List<EngineeringChangeRequest> rows, CancellationToken ct)
    {
        var itemIds = rows.Select(r => r.ItemId).Distinct().ToList();
        var bomIds = rows.Where(r => r.BomId != null).Select(r => r.BomId!.Value).Distinct().ToList();
        var ecoIds = rows.Where(r => r.EngineeringChangeId != null).Select(r => r.EngineeringChangeId!.Value).Distinct().ToList();
        var items = await db.Items.AsNoTracking().Where(i => itemIds.Contains(i.Id)).ToDictionaryAsync(i => i.Id, i => (i.Code, i.Name), ct);
        var boms = await db.Boms.AsNoTracking().Where(b => bomIds.Contains(b.Id)).ToDictionaryAsync(b => b.Id, b => b.Code, ct);
        var ecos = await db.EngineeringChanges.AsNoTracking().Where(e => ecoIds.Contains(e.Id)).ToDictionaryAsync(e => e.Id, e => (e.Number, e.Status), ct);
        return rows.Select(r =>
        {
            var eco = r.EngineeringChangeId is { } e && ecos.TryGetValue(e, out var x) ? x : ((string?, EngineeringChangeStatus)?)null;
            return new EcrView(r.Id, r.Number, r.BranchId, r.ItemId, items[r.ItemId].Code, items[r.ItemId].Name, r.BomId, r.BomId is { } b ? boms.GetValueOrDefault(b) : null,
                r.Title, r.Problem, r.ProposedChange, r.Priority, r.Status, r.SubmittedBy, r.SubmittedAt, r.DecidedBy, r.DecidedAt, r.DecisionNote,
                r.EngineeringChangeId, eco?.Item1, eco?.Item2.ToString(), r.CreatedBy, r.CreatedAt);
        }).ToList();
    }

    // ---------------- Product designs ----------------

    public async Task<List<DesignView>> DesignsAsync(Actor actor, Guid? itemId, ProductDesignStatus? status, CancellationToken ct = default)
    {
        actor.Require(Permissions.InventoryView);
        var q = db.ProductDesigns.AsNoTracking().Where(d => d.CompanyId == actor.CompanyId);
        if (itemId is { } i) q = q.Where(d => d.ItemId == i);
        if (status is { } s) q = q.Where(d => d.Status == s);
        return await DesignViewsAsync(actor, await q.OrderBy(d => d.ItemId).ThenByDescending(d => d.Revision).Take(500).ToListAsync(ct), ct);
    }

    /// <summary>Starts the product's first design, or its next revision once the current one is released. Only one revision is open at a time.</summary>
    public async Task<DesignView> CreateDesignAsync(Actor actor, DesignInput input, CancellationToken ct = default)
    {
        actor.Require(Permissions.PlmManage);
        if (!await db.Items.AsNoTracking().AnyAsync(i => i.Id == input.ItemId && i.CompanyId == actor.CompanyId, ct))
            throw new BusinessRuleException("design.item", "Product not found.");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM items WHERE id = {input.ItemId} FOR UPDATE", ct);
        var revisions = await db.ProductDesigns.AsNoTracking().Where(d => d.CompanyId == actor.CompanyId && d.ItemId == input.ItemId)
            .Select(d => new { d.Revision, d.Status }).ToListAsync(ct);
        if (revisions.Any(r => r.Status is ProductDesignStatus.InDesign or ProductDesignStatus.UnderReview))
            throw new BusinessRuleException("design.open_revision", "This product already has a design revision in progress; finish or release it first.");
        var d = new ProductDesign
        {
            CompanyId = actor.CompanyId, ItemId = input.ItemId, Revision = revisions.Count == 0 ? 1 : revisions.Max(r => r.Revision) + 1,
            Status = ProductDesignStatus.InDesign,
        };
        await ApplyDesignAsync(actor, d, input, ct);
        db.ProductDesigns.Add(d);
        audit.Add(actor.CompanyId, "design.created", nameof(ProductDesign), d.Id, new { d.ItemId, d.Revision });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return (await DesignViewsAsync(actor, [d], ct))[0];
    }

    public async Task<DesignView> UpdateDesignAsync(Actor actor, Guid id, DesignInput input, CancellationToken ct = default)
    {
        actor.Require(Permissions.PlmManage);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var d = await LockDesignAsync(actor, id, ct);
        if (d.Status != ProductDesignStatus.InDesign)
            throw new BusinessRuleException("design.state", "Only a design that is in design can be edited; a released design changes by starting the next revision.");
        if (input.ItemId != d.ItemId) throw new BusinessRuleException("design.item_fixed", "A design cannot move to another product.");
        await ApplyDesignAsync(actor, d, input, ct);
        audit.Add(actor.CompanyId, "design.updated", nameof(ProductDesign), d.Id, new { d.ItemId, d.Revision });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return (await DesignViewsAsync(actor, [d], ct))[0];
    }

    public async Task<DesignView> SubmitDesignAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        actor.Require(Permissions.PlmManage);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var d = await LockDesignAsync(actor, id, ct);
        if (d.Status != ProductDesignStatus.UnderReview)
        {
            if (d.Status != ProductDesignStatus.InDesign) throw new BusinessRuleException("design.state", $"This design is {d.Status}.");
            if (d.Specification is null && d.DocumentIds.Count == 0)
                throw new BusinessRuleException("design.empty", "Add the specification or link the drawings before sending the design for review.");
            d.Status = ProductDesignStatus.UnderReview; d.SubmittedBy = actor.UserId; d.SubmittedAt = DateTimeOffset.UtcNow; d.ReviewNote = null;
            audit.Add(actor.CompanyId, "design.submitted", nameof(ProductDesign), d.Id, new { d.ItemId, d.Revision });
            await db.SaveChangesAsync(ct);
        }
        await tx.CommitAsync(ct);
        return (await DesignViewsAsync(actor, [d], ct))[0];
    }

    /// <summary>Releases the revision; the product's previously released revision becomes Obsolete.</summary>
    public async Task<DesignView> ReleaseDesignAsync(Actor actor, Guid id, string? note, CancellationToken ct = default)
    {
        actor.Require(Permissions.PlmApprove);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var d = await LockDesignAsync(actor, id, ct);
        if (d.Status != ProductDesignStatus.Released)
        {
            if (d.Status != ProductDesignStatus.UnderReview) throw new BusinessRuleException("design.state", "Only a design under review can be released.");
            if (d.SubmittedBy == actor.UserId)
                throw new BusinessRuleException("design.self_approval", "A design must be released by someone other than the person who submitted it.");
            var previous = await db.ProductDesigns.Where(x => x.CompanyId == d.CompanyId && x.ItemId == d.ItemId && x.Id != d.Id && x.Status == ProductDesignStatus.Released)
                .ToListAsync(ct);
            foreach (var p in previous) p.Status = ProductDesignStatus.Obsolete;
            d.Status = ProductDesignStatus.Released; d.ReleasedBy = actor.UserId; d.ReleasedAt = DateTimeOffset.UtcNow; d.ReviewNote = PurchasingSupport.Clean(note, 500);
            audit.Add(actor.CompanyId, "design.released", nameof(ProductDesign), d.Id, new { d.ItemId, d.Revision, obsoleted = previous.Select(p => p.Revision) });
            await db.SaveChangesAsync(ct);
        }
        await tx.CommitAsync(ct);
        return (await DesignViewsAsync(actor, [d], ct))[0];
    }

    public async Task<DesignView> ReturnDesignAsync(Actor actor, Guid id, string reason, CancellationToken ct = default)
    {
        actor.Require(Permissions.PlmApprove);
        var why = PurchasingSupport.Clean(reason, 500) ?? throw new BusinessRuleException("validation", "Say what must change.");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var d = await LockDesignAsync(actor, id, ct);
        if (d.Status != ProductDesignStatus.UnderReview) throw new BusinessRuleException("design.state", "Only a design under review can be returned.");
        d.Status = ProductDesignStatus.InDesign; d.ReviewNote = why;
        audit.Add(actor.CompanyId, "design.returned", nameof(ProductDesign), d.Id, new { d.ItemId, d.Revision, reason = why });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return (await DesignViewsAsync(actor, [d], ct))[0];
    }

    private async Task ApplyDesignAsync(Actor actor, ProductDesign d, DesignInput input, CancellationToken ct)
    {
        var docIds = (input.DocumentIds ?? []).Distinct().ToList();
        if (docIds.Count > 50) throw new BusinessRuleException("design.documents", "Link at most 50 documents.");
        if (docIds.Count > 0)
        {
            var docs = await db.ControlledDocuments.AsNoTracking().Where(x => docIds.Contains(x.Id) && x.CompanyId == actor.CompanyId)
                .Select(x => new { x.Id, x.AccessScope }).ToListAsync(ct);
            if (docs.Count != docIds.Count) throw new BusinessRuleException("design.documents", "A linked document was not found.");
            // Design records are readable by everyone with inventory.view, so they may only point at company-wide documents.
            if (docs.Any(x => x.AccessScope != DocumentAccessScope.Company))
                throw new BusinessRuleException("design.documents", "Only company-wide documents can be linked to a design; restricted documents stay in the document library.");
        }
        d.Title = PurchasingSupport.Clean(input.Title, 200) ?? throw new BusinessRuleException("validation", "Title is required.");
        d.Specification = PurchasingSupport.Clean(input.Specification, 4000);
        d.DocumentIds = docIds;
    }

    private async Task<ProductDesign> LockDesignAsync(Actor actor, Guid id, CancellationToken ct)
    {
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM product_designs WHERE id = {id} FOR UPDATE", ct);
        return await db.ProductDesigns.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == actor.CompanyId, ct) ?? throw new NotFoundException("Design not found.");
    }

    private async Task<List<DesignView>> DesignViewsAsync(Actor actor, List<ProductDesign> rows, CancellationToken ct)
    {
        var itemIds = rows.Select(r => r.ItemId).Distinct().ToList();
        var docIds = rows.SelectMany(r => r.DocumentIds).Distinct().ToList();
        var items = await db.Items.AsNoTracking().Where(i => itemIds.Contains(i.Id)).ToDictionaryAsync(i => i.Id, i => (i.Code, i.Name), ct);
        // A document restricted after it was linked is not described here.
        var docs = await db.ControlledDocuments.AsNoTracking().Where(x => docIds.Contains(x.Id) && x.CompanyId == actor.CompanyId && x.AccessScope == DocumentAccessScope.Company)
            .ToDictionaryAsync(x => x.Id, x => new DesignDocumentRef(x.Id, x.DocNumber, x.Title, x.CurrentVersionNo, x.Status.ToString()), ct);
        return rows.Select(d => new DesignView(d.Id, d.ItemId, items[d.ItemId].Code, items[d.ItemId].Name, d.Revision, d.Title, d.Specification, d.Status,
            d.DocumentIds.Where(docs.ContainsKey).Select(x => docs[x]).ToList(), d.SubmittedBy, d.SubmittedAt, d.ReleasedBy, d.ReleasedAt, d.ReviewNote,
            d.CreatedBy, d.CreatedAt)).ToList();
    }
}
