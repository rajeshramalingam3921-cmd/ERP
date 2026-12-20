using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;
using Rajex.Domain.Common;
using Rajex.Domain.Ehs;
using Rajex.Domain.Identity;
using Rajex.Domain.Maintenance;
using Rajex.Infrastructure.Persistence;
using Rajex.Infrastructure.Services.Purchasing;

namespace Rajex.Infrastructure.Services.Ehs;

public record PermitInput(Guid BranchId, PermitKind Kind, [Required, MaxLength(200)] string Location, Guid? EquipmentId, Guid? WorkOrderId,
    [Required, MaxLength(2000)] string Description, [MaxLength(2000)] string? Hazards, [MaxLength(2000)] string? Precautions, [MaxLength(500)] string? Workers,
    DateTimeOffset ValidFrom, DateTimeOffset ValidTo);
public record PermitDecisionInput([MaxLength(500)] string? Note);
public record PermitReasonInput([Required, MaxLength(500)] string Reason);
public record PermitCloseInput([Required, MaxLength(1000)] string Note);

/// <summary><c>Phase</c> adds what the status alone does not say: an approved permit is Pending (before its window), Active or Expired.</summary>
public record PermitView(Guid Id, string? Number, Guid BranchId, PermitKind Kind, PermitStatus Status, string Phase, string Location, Guid? EquipmentId,
    string? EquipmentName, Guid? WorkOrderId, string? WorkOrderNumber, string Description, string? Hazards, string? Precautions, string? Workers,
    DateTimeOffset ValidFrom, DateTimeOffset ValidTo, Guid? RequestedBy, DateTimeOffset? RequestedAt, Guid? ApprovedBy, DateTimeOffset? ApprovedAt,
    string? ApprovalNote, string? RejectReason, DateTimeOffset? ClosedAt, string? ClosureNote, string? CancelReason, Guid? CreatedBy, DateTimeOffset CreatedAt);

/// <summary>
/// Permits to work. A permit is drafted, requested (numbered), then approved by a holder of <c>ehs.approve</c> who is not the requester, and
/// closed when the work is finished and the area made safe. Two approved permits of the same kind on the same equipment may not overlap.
/// The system records the permit; it does not isolate equipment.
/// </summary>
public class EhsPermitService(RajexDbContext db, EhsSupport support, AuditWriter audit)
{
    public const string DocType = "EHS_PERMIT";
    public const string Prefix = "PTW";

    public async Task<IReadOnlyList<PermitView>> ListAsync(Actor actor, PermitStatus? status, CancellationToken ct = default)
    {
        actor.Require(Permissions.EhsView);
        var q = db.EhsPermits.AsNoTracking().Where(p => p.CompanyId == actor.CompanyId);
        if (actor.BranchScope is { } scope) q = q.Where(p => scope.Contains(p.BranchId));
        if (status is { } s) q = q.Where(p => p.Status == s);
        var ids = await q.OrderByDescending(p => p.ValidFrom).Take(300).Select(p => p.Id).ToListAsync(ct);
        return await ViewsAsync(ids, ct);
    }

    public async Task<PermitView> GetAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        actor.Require(Permissions.EhsView);
        var p = await db.EhsPermits.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == actor.CompanyId, ct);
        if (p is null || !actor.CanAccessBranch(p.BranchId)) throw new NotFoundException("Permit not found.");
        return (await ViewsAsync([id], ct))[0];
    }

    public async Task<(PermitView View, bool Replayed)> CreateAsync(Actor actor, PermitInput input, string? key, CancellationToken ct = default)
    {
        actor.Require(Permissions.EhsManage);
        if (key is not null && await db.EhsPermits.AsNoTracking().FirstOrDefaultAsync(x => x.CompanyId == actor.CompanyId && x.IdempotencyKey == key, ct) is { } prior)
            return (await GetAsync(actor, prior.Id, ct), true);
        await support.BranchAsync(actor, input.BranchId, ct);
        var p = new EhsPermit { CompanyId = actor.CompanyId, BranchId = input.BranchId, Status = PermitStatus.Draft, IdempotencyKey = key };
        await ApplyAsync(actor, p, input, ct);
        db.EhsPermits.Add(p);
        audit.Add(actor.CompanyId, "ehs_permit.created", nameof(EhsPermit), p.Id, new { p.Kind, p.ValidFrom, p.ValidTo });
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException ex) when (key is not null && PurchasingSupport.IsUniqueViolation(ex))
        {
            db.ChangeTracker.Clear();
            var won = await db.EhsPermits.AsNoTracking().FirstAsync(x => x.CompanyId == actor.CompanyId && x.IdempotencyKey == key, ct);
            return (await GetAsync(actor, won.Id, ct), true);
        }
        return (await GetAsync(actor, p.Id, ct), false);
    }

    public async Task<PermitView> UpdateAsync(Actor actor, Guid id, PermitInput input, CancellationToken ct = default)
    {
        actor.Require(Permissions.EhsManage);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var p = await LockAsync(actor, id, ct);
        if (p.Status != PermitStatus.Draft) throw new BusinessRuleException("permit.state", "Only a draft permit can be edited.");
        if (input.BranchId != p.BranchId) throw new BusinessRuleException("permit.branch_fixed", "The branch of a permit cannot change.");
        await ApplyAsync(actor, p, input, ct);
        audit.Add(actor.CompanyId, "ehs_permit.updated", nameof(EhsPermit), p.Id, new { p.Kind, p.ValidFrom, p.ValidTo });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return await GetAsync(actor, id, ct);
    }

    public async Task<PermitView> RequestAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        actor.Require(Permissions.EhsManage);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var p = await LockAsync(actor, id, ct);
        if (p.Status == PermitStatus.Requested) return await GetAsync(actor, id, ct);
        if (p.Status != PermitStatus.Draft) throw new BusinessRuleException("permit.state", $"This permit is {p.Status.ToString().ToLowerInvariant()}.");
        if (p.ValidTo <= DateTimeOffset.UtcNow) throw new BusinessRuleException("permit.expired", "The permit window has already ended; change it first.");
        p.Number ??= await support.NumberAsync(actor.CompanyId, p.BranchId, DateOnly.FromDateTime(DateTime.UtcNow), DocType, Prefix, ct);
        p.Status = PermitStatus.Requested; p.RequestedBy = actor.UserId; p.RequestedAt = DateTimeOffset.UtcNow;
        audit.Add(actor.CompanyId, "ehs_permit.requested", nameof(EhsPermit), p.Id, new { p.Number, p.Kind });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return await GetAsync(actor, id, ct);
    }

    public async Task<PermitView> ApproveAsync(Actor actor, Guid id, string? note, CancellationToken ct = default)
    {
        actor.Require(Permissions.EhsApprove);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var p = await LockAsync(actor, id, ct);
        if (p.Status == PermitStatus.Approved) return await GetAsync(actor, id, ct);
        if (p.Status != PermitStatus.Requested) throw new BusinessRuleException("permit.state", "Only a requested permit can be approved.");
        if (p.RequestedBy == actor.UserId) throw new BusinessRuleException("permit.self_approval", "A permit must be approved by someone other than the person who requested it.");
        if (p.ValidTo <= DateTimeOffset.UtcNow) throw new BusinessRuleException("permit.expired", "The permit window has already ended.");
        if (p.EquipmentId is { } eq)
        {
            // Serialise approvals on the same equipment so two overlapping permits cannot both pass the check.
            await db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock(hashtextextended({eq.ToString()}, 0))", ct);
            var clash = await db.EhsPermits.AsNoTracking().Where(x => x.Id != p.Id && x.CompanyId == p.CompanyId && x.EquipmentId == eq && x.Kind == p.Kind
                    && x.Status == PermitStatus.Approved && x.ValidFrom < p.ValidTo && x.ValidTo > p.ValidFrom)
                .Select(x => x.Number).FirstOrDefaultAsync(ct);
            if (clash is not null)
                throw new BusinessRuleException("permit.overlap", $"Permit {clash} of the same kind is already approved on this equipment for an overlapping time.");
        }
        p.Status = PermitStatus.Approved; p.ApprovedBy = actor.UserId; p.ApprovedAt = DateTimeOffset.UtcNow; p.ApprovalNote = PurchasingSupport.Clean(note, 500);
        audit.Add(actor.CompanyId, "ehs_permit.approved", nameof(EhsPermit), p.Id, new { p.Number, p.ValidFrom, p.ValidTo });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return await GetAsync(actor, id, ct);
    }

    public async Task<PermitView> RejectAsync(Actor actor, Guid id, string reason, CancellationToken ct = default)
    {
        actor.Require(Permissions.EhsApprove);
        var why = PurchasingSupport.Clean(reason, 500) ?? throw new BusinessRuleException("permit.reason", "Give a reason.");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var p = await LockAsync(actor, id, ct);
        if (p.Status == PermitStatus.Rejected) return await GetAsync(actor, id, ct);
        if (p.Status != PermitStatus.Requested) throw new BusinessRuleException("permit.state", "Only a requested permit can be rejected.");
        p.Status = PermitStatus.Rejected; p.RejectReason = why;
        audit.Add(actor.CompanyId, "ehs_permit.rejected", nameof(EhsPermit), p.Id, new { p.Number, reason = why });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return await GetAsync(actor, id, ct);
    }

    /// <summary>Work finished and the area handed back safe. Also used for an approved permit whose window has passed.</summary>
    public async Task<PermitView> CloseAsync(Actor actor, Guid id, string note, CancellationToken ct = default)
    {
        actor.Require(Permissions.EhsManage);
        var text = PurchasingSupport.Clean(note, 1000) ?? throw new BusinessRuleException("permit.closure_note", "Confirm the work is finished and the area is safe.");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var p = await LockAsync(actor, id, ct);
        if (p.Status == PermitStatus.Closed) return await GetAsync(actor, id, ct);
        if (p.Status != PermitStatus.Approved) throw new BusinessRuleException("permit.state", "Only an approved permit can be closed.");
        p.Status = PermitStatus.Closed; p.ClosureNote = text; p.ClosedBy = actor.UserId; p.ClosedAt = DateTimeOffset.UtcNow;
        audit.Add(actor.CompanyId, "ehs_permit.closed", nameof(EhsPermit), p.Id, new { p.Number });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return await GetAsync(actor, id, ct);
    }

    public async Task<PermitView> CancelAsync(Actor actor, Guid id, string reason, CancellationToken ct = default)
    {
        actor.Require(Permissions.EhsManage);
        var why = PurchasingSupport.Clean(reason, 500) ?? throw new BusinessRuleException("permit.reason", "Give a reason.");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var p = await LockAsync(actor, id, ct);
        if (p.Status == PermitStatus.Cancelled) return await GetAsync(actor, id, ct);
        if (p.Status is not (PermitStatus.Draft or PermitStatus.Requested or PermitStatus.Approved))
            throw new BusinessRuleException("permit.state", $"This permit is {p.Status.ToString().ToLowerInvariant()}.");
        if (p.Status == PermitStatus.Approved && p.ValidFrom <= DateTimeOffset.UtcNow)
            throw new BusinessRuleException("permit.started", "The permit window has started; close the permit (confirming the area is safe) instead.");
        p.Status = PermitStatus.Cancelled; p.CancelReason = why;
        audit.Add(actor.CompanyId, "ehs_permit.cancelled", nameof(EhsPermit), p.Id, new { p.Number, reason = why });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return await GetAsync(actor, id, ct);
    }

    private async Task ApplyAsync(Actor actor, EhsPermit p, PermitInput input, CancellationToken ct)
    {
        if (!Enum.IsDefined(input.Kind)) throw new BusinessRuleException("validation", "Unknown permit type.");
        if (input.ValidTo <= input.ValidFrom) throw new BusinessRuleException("permit.window", "The permit must end after it starts.");
        if (input.ValidTo <= DateTimeOffset.UtcNow) throw new BusinessRuleException("permit.window", "The permit window has already ended.");
        var hazards = PurchasingSupport.Clean(input.Hazards, 2000);
        var precautions = PurchasingSupport.Clean(input.Precautions, 2000);
        if (input.Kind != PermitKind.General && (hazards is null || precautions is null))
            throw new BusinessRuleException("permit.precautions", "List the hazards and the precautions (isolation, gas test, fire watch, harness…) for this kind of work.");
        Guid? equipmentId = input.EquipmentId;
        if (input.WorkOrderId is { } woId)
        {
            var wo = await support.WorkOrderAsync(actor, woId, ct);
            if (wo.Status is MaintenanceStatus.Completed or MaintenanceStatus.Cancelled)
                throw new BusinessRuleException("permit.work_order", "That maintenance work order is already finished.");
            if (wo.BranchId != p.BranchId) throw new BusinessRuleException("permit.work_order", "The work order belongs to another branch.");
            if (equipmentId is { } given && given != wo.EquipmentId) throw new BusinessRuleException("permit.work_order", "The work order is for different equipment.");
            equipmentId = wo.EquipmentId;
        }
        if (equipmentId is { } eqId && (await support.EquipmentAsync(actor, eqId, ct)).BranchId != p.BranchId)
            throw new BusinessRuleException("permit.equipment", "The equipment belongs to another branch.");
        p.Kind = input.Kind; p.EquipmentId = equipmentId; p.WorkOrderId = input.WorkOrderId;
        p.Location = PurchasingSupport.Clean(input.Location, 200) ?? throw new BusinessRuleException("permit.location", "Say where the work is done.");
        p.Description = PurchasingSupport.Clean(input.Description, 2000) ?? throw new BusinessRuleException("permit.description", "Describe the work.");
        p.Hazards = hazards; p.Precautions = precautions; p.Workers = PurchasingSupport.Clean(input.Workers, 500);
        p.ValidFrom = input.ValidFrom.ToUniversalTime(); p.ValidTo = input.ValidTo.ToUniversalTime();
    }

    private async Task<EhsPermit> LockAsync(Actor actor, Guid id, CancellationToken ct)
    {
        await support.LockAsync("ehs_permits", id, ct);
        var p = await db.EhsPermits.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == actor.CompanyId, ct);
        if (p is null || !actor.CanAccessBranch(p.BranchId)) throw new NotFoundException("Permit not found.");
        return p;
    }

    public static string PhaseOf(PermitStatus status, DateTimeOffset from, DateTimeOffset to, DateTimeOffset now) => status switch
    {
        PermitStatus.Approved when now < from => "Pending",
        PermitStatus.Approved when now >= to => "Expired",
        PermitStatus.Approved => "Active",
        _ => status.ToString(),
    };

    private async Task<List<PermitView>> ViewsAsync(List<Guid> ids, CancellationToken ct)
    {
        var rows = await db.EhsPermits.AsNoTracking().Where(p => ids.Contains(p.Id)).ToListAsync(ct);
        var eqIds = rows.Where(r => r.EquipmentId != null).Select(r => r.EquipmentId!.Value).Distinct().ToList();
        var woIds = rows.Where(r => r.WorkOrderId != null).Select(r => r.WorkOrderId!.Value).Distinct().ToList();
        var eqs = await db.Equipment.AsNoTracking().Where(e => eqIds.Contains(e.Id)).ToDictionaryAsync(e => e.Id, e => $"{e.Code} {e.Name}", ct);
        var wos = await db.MaintenanceWorkOrders.AsNoTracking().Where(w => woIds.Contains(w.Id)).ToDictionaryAsync(w => w.Id, w => w.Number, ct);
        var now = DateTimeOffset.UtcNow;
        var byId = rows.ToDictionary(r => r.Id);
        return ids.Where(byId.ContainsKey).Select(id => byId[id]).Select(p => new PermitView(p.Id, p.Number, p.BranchId, p.Kind, p.Status,
            PhaseOf(p.Status, p.ValidFrom, p.ValidTo, now), p.Location, p.EquipmentId, p.EquipmentId is { } e ? eqs.GetValueOrDefault(e) : null,
            p.WorkOrderId, p.WorkOrderId is { } w ? wos.GetValueOrDefault(w) : null, p.Description, p.Hazards, p.Precautions, p.Workers, p.ValidFrom, p.ValidTo,
            p.RequestedBy, p.RequestedAt, p.ApprovedBy, p.ApprovedAt, p.ApprovalNote, p.RejectReason, p.ClosedAt, p.ClosureNote, p.CancelReason,
            p.CreatedBy, p.CreatedAt)).ToList();
    }
}
