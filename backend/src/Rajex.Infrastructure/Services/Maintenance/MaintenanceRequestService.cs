using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;
using Rajex.Domain.Common;
using Rajex.Domain.Identity;
using Rajex.Domain.Maintenance;
using Rajex.Infrastructure.Persistence;
using Rajex.Infrastructure.Services.Purchasing;

namespace Rajex.Infrastructure.Services.Maintenance;

public record MaintenanceRequestInput(Guid EquipmentId, [Required, MaxLength(2000)] string Problem, MaintenancePriority Priority, DateTimeOffset? StoppedAt);
public record MaintenanceRequestApproveInput(MaintenancePriority? Priority, DateOnly? PlannedDate, [MaxLength(100)] string? AssignedTo, [MaxLength(500)] string? Note);
public record MaintenanceRequestRejectInput([Required, MaxLength(500)] string Reason);
public record MaintenanceRequestView(Guid Id, string? Number, Guid BranchId, Guid EquipmentId, string EquipmentCode, string EquipmentName, string Problem,
    MaintenancePriority Priority, DateTimeOffset? StoppedAt, DateOnly RequestedDate, MaintenanceRequestStatus Status, Guid? RequestedBy, string? RequestedByName,
    Guid? WorkOrderId, string? WorkOrderNumber, MaintenanceStatus? WorkOrderStatus, string? DecisionNote, string? DecidedByName, DateTimeOffset? DecidedAt,
    DateTimeOffset CreatedAt, bool Mine, bool CanCancel, bool CanDecide);
public record MaintenanceRequestSummary(int Waiting, int Stopped, int Approved30, int Rejected30);
public record MaintenanceRequestList(bool AllRequests, MaintenanceRequestSummary Summary, IReadOnlyList<MaintenanceRequestView> Rows);
public record RequestEquipmentChoice(Guid Id, string Code, string Name, string? Location);

/// <summary>
/// Maintenance requests (9.2). Any member of the company may report a problem with equipment in a branch they work in, and sees their own
/// requests. People with maintenance.view see all requests in their branches; maintenance.manage approves a request into a breakdown work
/// order (equipment stopped) or a corrective one, or rejects it with a reason. The requester may withdraw a request that is still waiting.
/// Approving is safe to repeat: the work order is created under a key fixed to the request.
/// </summary>
public class MaintenanceRequestService(RajexDbContext db, PurchasingSupport support, MaintenanceService maintenance, AuditWriter audit)
{
    public const string DocType = "MAINTENANCE_REQUEST";
    public const string Prefix = "MRQ";
    private const int MaxRows = 500;

    public async Task<IReadOnlyList<RequestEquipmentChoice>> EquipmentAsync(Actor actor, CancellationToken ct = default)
    {
        actor.Require(Permissions.CompanyView);
        var q = db.Equipment.AsNoTracking().Where(e => e.CompanyId == actor.CompanyId && e.IsActive);
        if (actor.BranchScope is { } scope) q = q.Where(e => scope.Contains(e.BranchId));
        return await q.OrderBy(e => e.Code).Take(2000).Select(e => new RequestEquipmentChoice(e.Id, e.Code, e.Name, e.Location)).ToListAsync(ct);
    }

    public async Task<MaintenanceRequestList> ListAsync(Actor actor, string? view, MaintenanceRequestStatus? status, CancellationToken ct = default)
    {
        actor.Require(Permissions.CompanyView);
        var allowedAll = actor.Has(Permissions.MaintenanceView);
        var all = view switch
        {
            null or "" => allowedAll,
            "mine" => false,
            "all" => allowedAll ? true : throw new ForbiddenException("You can see only your own maintenance requests."),
            _ => throw new BusinessRuleException("request.view", "View must be mine or all."),
        };
        var q = db.MaintenanceRequests.AsNoTracking().Where(r => r.CompanyId == actor.CompanyId);
        if (all) { if (actor.BranchScope is { } scope) q = q.Where(r => scope.Contains(r.BranchId)); }
        else q = q.Where(r => r.CreatedBy == actor.UserId);
        var since = DateTimeOffset.UtcNow.AddDays(-30);
        var summary = new MaintenanceRequestSummary(
            await q.CountAsync(r => r.Status == MaintenanceRequestStatus.Requested, ct),
            await q.CountAsync(r => r.Status == MaintenanceRequestStatus.Requested && r.StoppedAt != null, ct),
            await q.CountAsync(r => r.Status == MaintenanceRequestStatus.Approved && r.DecidedAt >= since, ct),
            await q.CountAsync(r => r.Status == MaintenanceRequestStatus.Rejected && r.DecidedAt >= since, ct));
        if (status is { } s) q = q.Where(r => r.Status == s);
        var rows = await q.OrderBy(r => r.Status != MaintenanceRequestStatus.Requested).ThenByDescending(r => r.CreatedAt).Take(MaxRows).ToListAsync(ct);
        return new MaintenanceRequestList(all, summary, await ViewsAsync(actor, rows, ct));
    }

    public async Task<MaintenanceRequestView> GetAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        actor.Require(Permissions.CompanyView);
        var r = await db.MaintenanceRequests.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == actor.CompanyId, ct);
        if (r is null || !CanSee(actor, r)) throw new NotFoundException("Maintenance request not found.");
        return (await ViewsAsync(actor, [r], ct))[0];
    }

    public async Task<(MaintenanceRequestView View, bool Replayed)> CreateAsync(Actor actor, MaintenanceRequestInput input, string? key, CancellationToken ct = default)
    {
        actor.Require(Permissions.CompanyView);
        if (key is not null && await db.MaintenanceRequests.AsNoTracking()
                .FirstOrDefaultAsync(r => r.CompanyId == actor.CompanyId && r.CreatedBy == actor.UserId && r.IdempotencyKey == key, ct) is { } prior)
            return ((await ViewsAsync(actor, [prior], ct))[0], true);
        var eq = await db.Equipment.AsNoTracking().FirstOrDefaultAsync(e => e.Id == input.EquipmentId && e.CompanyId == actor.CompanyId, ct);
        if (eq is null || !actor.CanAccessBranch(eq.BranchId)) throw new BusinessRuleException("request.equipment", "Equipment not found.");
        if (!eq.IsActive) throw new BusinessRuleException("request.equipment", $"{eq.Code} is inactive.");
        if (!Enum.IsDefined(input.Priority)) throw new BusinessRuleException("request.priority", "Unknown priority.");
        if (input.StoppedAt is { } at && at > DateTimeOffset.UtcNow.AddMinutes(5)) throw new BusinessRuleException("request.stopped_at", "The stop time is in the future.");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var r = new MaintenanceRequest
        {
            CompanyId = actor.CompanyId, BranchId = eq.BranchId, EquipmentId = eq.Id, Priority = input.Priority, StoppedAt = input.StoppedAt, RequestedDate = today,
            Problem = PurchasingSupport.Clean(input.Problem, 2000) ?? throw new BusinessRuleException("request.problem", "Describe the problem."),
            Status = MaintenanceRequestStatus.Requested, IdempotencyKey = key, CreatedBy = actor.UserId,
        };
        r.Number = await support.NumberAsync(actor.CompanyId, r.BranchId, today, DocType, Prefix, ct);
        db.MaintenanceRequests.Add(r);
        audit.Add(actor.CompanyId, "maintenance_request.created", nameof(MaintenanceRequest), r.Id, new { r.Number, eq.Code, r.Priority, stopped = r.StoppedAt is not null });
        try { await db.SaveChangesAsync(ct); await tx.CommitAsync(ct); }
        catch (DbUpdateException ex) when (key is not null && PurchasingSupport.IsUniqueViolation(ex))
        {
            await tx.RollbackAsync(ct);
            db.ChangeTracker.Clear();
            var winner = await db.MaintenanceRequests.AsNoTracking().FirstAsync(x => x.CompanyId == actor.CompanyId && x.IdempotencyKey == key, ct);
            if (winner.CreatedBy != actor.UserId) throw new BusinessRuleException("idempotency.key_reused", "This Idempotency-Key was already used.");
            return ((await ViewsAsync(actor, [winner], ct))[0], true);
        }
        return ((await ViewsAsync(actor, [r], ct))[0], false);
    }

    public async Task<MaintenanceRequestView> CancelAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        actor.Require(Permissions.CompanyView);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var r = await LockAsync(actor, id, ct);
        if (r.CreatedBy != actor.UserId) throw new ForbiddenException("Only the person who raised this request can withdraw it.");
        if (r.Status == MaintenanceRequestStatus.Cancelled) { await tx.CommitAsync(ct); return (await ViewsAsync(actor, [r], ct))[0]; }
        if (r.Status != MaintenanceRequestStatus.Requested) throw new BusinessRuleException("request.decided", $"The request was already {r.Status.ToString().ToLowerInvariant()}.");
        r.Status = MaintenanceRequestStatus.Cancelled; r.UpdatedAt = DateTimeOffset.UtcNow; r.UpdatedBy = actor.UserId;
        audit.Add(actor.CompanyId, "maintenance_request.cancelled", nameof(MaintenanceRequest), r.Id, new { r.Number });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return (await ViewsAsync(actor, [r], ct))[0];
    }

    public async Task<MaintenanceRequestView> RejectAsync(Actor actor, Guid id, MaintenanceRequestRejectInput input, CancellationToken ct = default)
    {
        actor.Require(Permissions.MaintenanceManage);
        var why = PurchasingSupport.Clean(input.Reason, 500) ?? throw new BusinessRuleException("request.reason", "Give the reason.");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var r = await LockAsync(actor, id, ct);
        actor.RequireBranch(r.BranchId);
        if (r.Status == MaintenanceRequestStatus.Rejected) { await tx.CommitAsync(ct); return (await ViewsAsync(actor, [r], ct))[0]; }
        if (r.Status != MaintenanceRequestStatus.Requested) throw new BusinessRuleException("request.decided", $"The request is already {r.Status.ToString().ToLowerInvariant()}.");
        r.Status = MaintenanceRequestStatus.Rejected; r.DecisionNote = why; r.DecidedBy = actor.UserId; r.DecidedAt = DateTimeOffset.UtcNow;
        r.UpdatedAt = DateTimeOffset.UtcNow; r.UpdatedBy = actor.UserId;
        audit.Add(actor.CompanyId, "maintenance_request.rejected", nameof(MaintenanceRequest), r.Id, new { r.Number, reason = why });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return (await ViewsAsync(actor, [r], ct))[0];
    }

    /// <summary>Approves the request into a work order: breakdown if the equipment stopped, otherwise corrective.</summary>
    public async Task<MaintenanceRequestView> ApproveAsync(Actor actor, Guid id, MaintenanceRequestApproveInput input, CancellationToken ct = default)
    {
        actor.Require(Permissions.MaintenanceManage);
        var r = await db.MaintenanceRequests.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == actor.CompanyId, ct);
        if (r is null || !CanSee(actor, r)) throw new NotFoundException("Maintenance request not found.");
        actor.RequireBranch(r.BranchId);
        if (r.Status == MaintenanceRequestStatus.Approved) return (await ViewsAsync(actor, [r], ct))[0];
        if (r.Status != MaintenanceRequestStatus.Requested) throw new BusinessRuleException("request.decided", $"The request is already {r.Status.ToString().ToLowerInvariant()}.");
        if (input.Priority is { } p && !Enum.IsDefined(p)) throw new BusinessRuleException("request.priority", "Unknown priority.");
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var planned = input.PlannedDate ?? today;
        if (planned < r.RequestedDate) throw new BusinessRuleException("request.planned_date", "The planned date is before the request date.");
        var note = PurchasingSupport.Clean(input.Note, 500);

        var (wo, _) = await maintenance.CreateWorkOrderAsync(actor, new WorkOrderInput(r.EquipmentId,
            r.StoppedAt is null ? MaintenanceType.Corrective : MaintenanceType.Breakdown, input.Priority ?? r.Priority,
            Trim($"{r.Number}: {r.Problem}", 1000), planned, r.StoppedAt, input.AssignedTo), $"mreq:{r.Id}", ct);

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var locked = await LockAsync(actor, id, ct);
        if (locked.Status == MaintenanceRequestStatus.Requested)
        {
            locked.Status = MaintenanceRequestStatus.Approved; locked.WorkOrderId = wo.Id; locked.DecisionNote = note;
            locked.DecidedBy = actor.UserId; locked.DecidedAt = DateTimeOffset.UtcNow; locked.UpdatedAt = DateTimeOffset.UtcNow; locked.UpdatedBy = actor.UserId;
            audit.Add(actor.CompanyId, "maintenance_request.approved", nameof(MaintenanceRequest), locked.Id, new { locked.Number, work_order = wo.Number });
            await db.SaveChangesAsync(ct);
        }
        else if (locked.WorkOrderId != wo.Id)
            throw new BusinessRuleException("request.decided", $"The request was {locked.Status.ToString().ToLowerInvariant()} meanwhile; work order {wo.Number} was opened and can be cancelled.");
        await tx.CommitAsync(ct);
        return (await ViewsAsync(actor, [locked], ct))[0];
    }

    private static string Trim(string s, int max) => s.Length <= max ? s : s[..max];

    private static bool CanSee(Actor actor, MaintenanceRequest r) =>
        r.CreatedBy == actor.UserId || (actor.Has(Permissions.MaintenanceView) && actor.CanAccessBranch(r.BranchId));

    private async Task<MaintenanceRequest> LockAsync(Actor actor, Guid id, CancellationToken ct)
    {
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM maintenance_requests WHERE id = {id} FOR UPDATE", ct);
        var r = await db.MaintenanceRequests.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == actor.CompanyId, ct);
        if (r is null || !CanSee(actor, r)) throw new NotFoundException("Maintenance request not found.");
        return r;
    }

    private async Task<List<MaintenanceRequestView>> ViewsAsync(Actor actor, IReadOnlyList<MaintenanceRequest> rows, CancellationToken ct)
    {
        var eqIds = rows.Select(r => r.EquipmentId).Distinct().ToList();
        var eq = await db.Equipment.AsNoTracking().Where(e => eqIds.Contains(e.Id)).ToDictionaryAsync(e => e.Id, e => new { e.Code, e.Name }, ct);
        var userIds = rows.SelectMany(r => new[] { r.CreatedBy, r.DecidedBy }).Where(u => u is not null).Select(u => u!.Value).Distinct().ToList();
        var names = await db.Users.AsNoTracking().Where(u => userIds.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.FullName, ct);
        var woIds = rows.Where(r => r.WorkOrderId is not null).Select(r => r.WorkOrderId!.Value).ToList();
        var wos = await db.MaintenanceWorkOrders.AsNoTracking().Where(w => woIds.Contains(w.Id)).ToDictionaryAsync(w => w.Id, w => new { w.Number, w.Status }, ct);
        var manage = actor.Has(Permissions.MaintenanceManage);
        return rows.Select(r =>
        {
            var e = eq.GetValueOrDefault(r.EquipmentId);
            var wo = r.WorkOrderId is { } w ? wos.GetValueOrDefault(w) : null;
            var mine = r.CreatedBy == actor.UserId;
            var waiting = r.Status == MaintenanceRequestStatus.Requested;
            return new MaintenanceRequestView(r.Id, r.Number, r.BranchId, r.EquipmentId, e?.Code ?? "", e?.Name ?? "", r.Problem, r.Priority, r.StoppedAt, r.RequestedDate,
                r.Status, r.CreatedBy, r.CreatedBy is { } cb ? names.GetValueOrDefault(cb) : null, r.WorkOrderId, wo?.Number, wo?.Status, r.DecisionNote,
                r.DecidedBy is { } db2 ? names.GetValueOrDefault(db2) : null, r.DecidedAt, r.CreatedAt, mine, mine && waiting,
                waiting && manage && actor.CanAccessBranch(r.BranchId));
        }).ToList();
    }
}
