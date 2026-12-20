using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;
using Rajex.Domain.Common;
using Rajex.Domain.Ehs;
using Rajex.Domain.Identity;
using Rajex.Infrastructure.Persistence;
using Rajex.Infrastructure.Services.Purchasing;

namespace Rajex.Infrastructure.Services.Ehs;

public record IncidentInput(Guid BranchId, IncidentKind Kind, IncidentSeverity Severity, DateTimeOffset OccurredAt, DateOnly? ReportedDate,
    [Required, MaxLength(200)] string Title, [MaxLength(4000)] string? Description, [MaxLength(200)] string? Location, [MaxLength(2000)] string? ImmediateAction,
    Guid? EmployeeId, Guid? EquipmentId, [MaxLength(200)] string? InjuryNature, [MaxLength(100)] string? BodyPart, bool LostTime, int LostDays,
    bool Reportable, [MaxLength(100)] string? AuthorityReference);
public record IncidentInvestigationInput([Required, MaxLength(4000)] string RootCause);
public record IncidentCloseInput([MaxLength(2000)] string? Note);

public record IncidentView(Guid Id, string Number, Guid BranchId, IncidentKind Kind, IncidentSeverity Severity, IncidentStatus Status, DateTimeOffset OccurredAt,
    DateOnly ReportedDate, string Title, string? Description, string? Location, string? ImmediateAction, Guid? EmployeeId, string? EmployeeName,
    Guid? EquipmentId, string? EquipmentName, string? InjuryNature, string? BodyPart, bool LostTime, int LostDays, bool Reportable,
    string? AuthorityReference, string? RootCause, DateTimeOffset? InvestigationStartedAt, string? ClosureNote, DateTimeOffset? ClosedAt,
    string? CancelReason, DateTimeOffset CreatedAt, int OpenActions, IReadOnlyList<EhsActionView> Actions);

/// <summary>
/// Incident register. Reporting numbers the incident at once (a report is never lost). It is investigated (root cause and corrective actions),
/// then closed by a holder of <c>ehs.approve</c> once every action is done or cancelled. Reportable incidents need the authority's reference to close.
/// </summary>
public class EhsIncidentService(RajexDbContext db, EhsSupport support, AuditWriter audit)
{
    public const string DocType = "EHS_INCIDENT";
    public const string Prefix = "INC";

    public async Task<IReadOnlyList<IncidentView>> ListAsync(Actor actor, IncidentStatus? status, DateOnly? from, DateOnly? to, CancellationToken ct = default)
    {
        actor.Require(Permissions.EhsView);
        var q = db.EhsIncidents.AsNoTracking().Where(i => i.CompanyId == actor.CompanyId);
        if (actor.BranchScope is { } scope) q = q.Where(i => scope.Contains(i.BranchId));
        if (status is { } s) q = q.Where(i => i.Status == s);
        if (from is { } f) q = q.Where(i => i.ReportedDate >= f);
        if (to is { } t) q = q.Where(i => i.ReportedDate <= t);
        var ids = await q.OrderByDescending(i => i.OccurredAt).Take(300).Select(i => i.Id).ToListAsync(ct);
        return await ViewsAsync(ids, withActions: false, ct);
    }

    public async Task<IncidentView> GetAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        actor.Require(Permissions.EhsView);
        var i = await db.EhsIncidents.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == actor.CompanyId, ct);
        if (i is null || !actor.CanAccessBranch(i.BranchId)) throw new NotFoundException("Incident not found.");
        return (await ViewsAsync([id], withActions: true, ct))[0];
    }

    public async Task<(IncidentView View, bool Replayed)> ReportAsync(Actor actor, IncidentInput input, string? key, CancellationToken ct = default)
    {
        actor.Require(Permissions.EhsManage);
        if (key is not null && await db.EhsIncidents.AsNoTracking().FirstOrDefaultAsync(x => x.CompanyId == actor.CompanyId && x.IdempotencyKey == key, ct) is { } prior)
            return (await GetAsync(actor, prior.Id, ct), true);
        await support.BranchAsync(actor, input.BranchId, ct);
        var i = new EhsIncident { CompanyId = actor.CompanyId, BranchId = input.BranchId, Status = IncidentStatus.Reported, IdempotencyKey = key };
        await ApplyAsync(actor, i, input, ct);
        i.ReportedDate = input.ReportedDate ?? EhsSupport.Today;
        if (i.ReportedDate < DateOnly.FromDateTime(i.OccurredAt.UtcDateTime.AddDays(-1)) || i.ReportedDate > EhsSupport.Today)
            throw new BusinessRuleException("incident.reported_date", "The report date must be on or after the incident and not in the future.");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        i.Number = await support.NumberAsync(actor.CompanyId, i.BranchId, i.ReportedDate, DocType, Prefix, ct);
        db.EhsIncidents.Add(i);
        audit.Add(actor.CompanyId, "ehs_incident.reported", nameof(EhsIncident), i.Id, new { i.Number, i.Kind, i.Severity, i.Reportable });
        try { await db.SaveChangesAsync(ct); await tx.CommitAsync(ct); }
        catch (DbUpdateException ex) when (key is not null && PurchasingSupport.IsUniqueViolation(ex))
        {
            await tx.RollbackAsync(ct);
            db.ChangeTracker.Clear();
            var won = await db.EhsIncidents.AsNoTracking().FirstAsync(x => x.CompanyId == actor.CompanyId && x.IdempotencyKey == key, ct);
            return (await GetAsync(actor, won.Id, ct), true);
        }
        return (await GetAsync(actor, i.Id, ct), false);
    }

    public async Task<IncidentView> UpdateAsync(Actor actor, Guid id, IncidentInput input, CancellationToken ct = default)
    {
        actor.Require(Permissions.EhsManage);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var i = await LockAsync(actor, id, ct);
        Open(i);
        if (input.BranchId != i.BranchId) throw new BusinessRuleException("incident.branch_fixed", "The branch of a reported incident cannot change.");
        await ApplyAsync(actor, i, input, ct);
        audit.Add(actor.CompanyId, "ehs_incident.updated", nameof(EhsIncident), i.Id, new { i.Kind, i.Severity, i.LostTime, i.LostDays, i.Reportable });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return await GetAsync(actor, id, ct);
    }

    /// <summary>Starts (or updates) the investigation by recording the root cause.</summary>
    public async Task<IncidentView> InvestigateAsync(Actor actor, Guid id, string rootCause, CancellationToken ct = default)
    {
        actor.Require(Permissions.EhsManage);
        var cause = PurchasingSupport.Clean(rootCause, 4000) ?? throw new BusinessRuleException("incident.root_cause", "Record the root cause.");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var i = await LockAsync(actor, id, ct);
        Open(i);
        i.RootCause = cause;
        if (i.Status == IncidentStatus.Reported)
        {
            i.Status = IncidentStatus.UnderInvestigation; i.InvestigationStartedBy = actor.UserId; i.InvestigationStartedAt = DateTimeOffset.UtcNow;
        }
        audit.Add(actor.CompanyId, "ehs_incident.investigated", nameof(EhsIncident), i.Id, new { i.Number });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return await GetAsync(actor, id, ct);
    }

    public async Task<IncidentView> AddActionAsync(Actor actor, Guid id, EhsActionInput input, CancellationToken ct = default)
    {
        actor.Require(Permissions.EhsManage);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var i = await LockAsync(actor, id, ct);
        Open(i);
        var a = EhsSupport.NewAction(i.CompanyId, i.BranchId, EhsActionSource.Incident, i.Id, input);
        db.EhsActions.Add(a);
        audit.Add(actor.CompanyId, "ehs_action.raised", nameof(EhsAction), a.Id, new { incident = i.Number, a.DueDate });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return await GetAsync(actor, id, ct);
    }

    public async Task<IncidentView> CloseAsync(Actor actor, Guid id, string? note, CancellationToken ct = default)
    {
        actor.Require(Permissions.EhsApprove);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var i = await LockAsync(actor, id, ct);
        if (i.Status == IncidentStatus.Closed) return await GetAsync(actor, id, ct);
        if (i.Status != IncidentStatus.UnderInvestigation)
            throw new BusinessRuleException("incident.state", "Only an incident under investigation (root cause recorded) can be closed.");
        if (await db.EhsActions.AnyAsync(a => a.Source == EhsActionSource.Incident && a.SourceId == i.Id && a.Status == EhsActionStatus.Open, ct))
            throw new BusinessRuleException("incident.open_actions", "Finish or cancel every corrective action before closing.");
        if (!await db.EhsActions.AnyAsync(a => a.Source == EhsActionSource.Incident && a.SourceId == i.Id && a.Status == EhsActionStatus.Done, ct)
            && PurchasingSupport.Clean(note, 2000) is null)
            throw new BusinessRuleException("incident.no_actions", "No corrective action was completed; explain in the closing note why none is needed.");
        if (i.Reportable && i.AuthorityReference is null)
            throw new BusinessRuleException("incident.authority_reference", "Record the reference of the notification to the authority before closing.");
        i.Status = IncidentStatus.Closed; i.ClosureNote = PurchasingSupport.Clean(note, 2000); i.ClosedBy = actor.UserId; i.ClosedAt = DateTimeOffset.UtcNow;
        audit.Add(actor.CompanyId, "ehs_incident.closed", nameof(EhsIncident), i.Id, new { i.Number });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return await GetAsync(actor, id, ct);
    }

    /// <summary>For an incident logged in error. Its open actions are cancelled with it.</summary>
    public async Task<IncidentView> CancelAsync(Actor actor, Guid id, string reason, CancellationToken ct = default)
    {
        actor.Require(Permissions.EhsApprove);
        var why = PurchasingSupport.Clean(reason, 500) ?? throw new BusinessRuleException("incident.reason", "Give a reason.");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var i = await LockAsync(actor, id, ct);
        if (i.Status == IncidentStatus.Cancelled) return await GetAsync(actor, id, ct);
        Open(i);
        if (await db.EhsActions.AnyAsync(a => a.Source == EhsActionSource.Incident && a.SourceId == i.Id && a.Status == EhsActionStatus.Done, ct))
            throw new BusinessRuleException("incident.actions_done", "Actions were already carried out for this incident; close it instead.");
        var now = DateTimeOffset.UtcNow;
        foreach (var a in await db.EhsActions.Where(a => a.Source == EhsActionSource.Incident && a.SourceId == i.Id && a.Status == EhsActionStatus.Open).ToListAsync(ct))
        {
            a.Status = EhsActionStatus.Cancelled; a.Outcome = PurchasingSupport.Clean($"Incident cancelled: {why}", 1000); a.CompletedBy = actor.UserId; a.CompletedAt = now;
        }
        i.Status = IncidentStatus.Cancelled; i.CancelReason = why;
        audit.Add(actor.CompanyId, "ehs_incident.cancelled", nameof(EhsIncident), i.Id, new { i.Number, reason = why });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return await GetAsync(actor, id, ct);
    }

    private static void Open(EhsIncident i)
    {
        if (i.Status is IncidentStatus.Closed or IncidentStatus.Cancelled)
            throw new BusinessRuleException("incident.state", $"This incident is {i.Status.ToString().ToLowerInvariant()}.");
    }

    private async Task ApplyAsync(Actor actor, EhsIncident i, IncidentInput input, CancellationToken ct)
    {
        if (!Enum.IsDefined(input.Kind) || !Enum.IsDefined(input.Severity)) throw new BusinessRuleException("validation", "Unknown incident type or severity.");
        if (input.OccurredAt > DateTimeOffset.UtcNow.AddMinutes(5)) throw new BusinessRuleException("incident.occurred_at", "The incident time is in the future.");
        if (input.OccurredAt < DateTimeOffset.UtcNow.AddYears(-5)) throw new BusinessRuleException("incident.occurred_at", "The incident time is too far in the past.");
        var injury = input.Kind == IncidentKind.Injury;
        if (!injury && (input.LostTime || input.LostDays != 0 || input.InjuryNature is not null || input.BodyPart is not null))
            throw new BusinessRuleException("incident.injury_fields", "Injury details and lost time apply to injuries only.");
        if (input.LostDays < 0 || input.LostDays > 10000) throw new BusinessRuleException("incident.lost_days", "Lost days must be between 0 and 10000.");
        if (input.LostDays > 0 && !input.LostTime) throw new BusinessRuleException("incident.lost_days", "Lost days apply to lost-time injuries only.");
        if (injury && input.EmployeeId is null && PurchasingSupport.Clean(input.Description, 4000) is null)
            throw new BusinessRuleException("incident.injured_person", "Name the injured employee, or describe who was hurt (for example a contractor).");
        if (input.EmployeeId is { } emp) await support.EmployeeAsync(actor, emp, ct);
        if (input.EquipmentId is { } eq) await support.EquipmentAsync(actor, eq, ct);
        i.Kind = input.Kind; i.Severity = input.Severity; i.OccurredAt = input.OccurredAt;
        i.Title = PurchasingSupport.Clean(input.Title, 200) ?? throw new BusinessRuleException("incident.title", "Give the incident a short title.");
        i.Description = PurchasingSupport.Clean(input.Description, 4000); i.Location = PurchasingSupport.Clean(input.Location, 200);
        i.ImmediateAction = PurchasingSupport.Clean(input.ImmediateAction, 2000);
        i.EmployeeId = input.EmployeeId; i.EquipmentId = input.EquipmentId;
        i.InjuryNature = PurchasingSupport.Clean(input.InjuryNature, 200); i.BodyPart = PurchasingSupport.Clean(input.BodyPart, 100);
        i.LostTime = input.LostTime; i.LostDays = input.LostDays; i.Reportable = input.Reportable;
        i.AuthorityReference = PurchasingSupport.Clean(input.AuthorityReference, 100);
    }

    private async Task<EhsIncident> LockAsync(Actor actor, Guid id, CancellationToken ct)
    {
        await support.LockAsync("ehs_incidents", id, ct);
        var i = await db.EhsIncidents.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == actor.CompanyId, ct);
        if (i is null || !actor.CanAccessBranch(i.BranchId)) throw new NotFoundException("Incident not found.");
        return i;
    }

    private async Task<List<IncidentView>> ViewsAsync(List<Guid> ids, bool withActions, CancellationToken ct)
    {
        var rows = await db.EhsIncidents.AsNoTracking().Where(i => ids.Contains(i.Id)).ToListAsync(ct);
        var empIds = rows.Where(r => r.EmployeeId != null).Select(r => r.EmployeeId!.Value).Distinct().ToList();
        var eqIds = rows.Where(r => r.EquipmentId != null).Select(r => r.EquipmentId!.Value).Distinct().ToList();
        var emps = await db.Employees.AsNoTracking().Where(e => empIds.Contains(e.Id)).ToDictionaryAsync(e => e.Id, e => $"{e.Code} {e.Name}", ct);
        var eqs = await db.Equipment.AsNoTracking().Where(e => eqIds.Contains(e.Id)).ToDictionaryAsync(e => e.Id, e => $"{e.Code} {e.Name}", ct);
        var openCounts = await db.EhsActions.AsNoTracking().Where(a => a.Source == EhsActionSource.Incident && ids.Contains(a.SourceId) && a.Status == EhsActionStatus.Open)
            .GroupBy(a => a.SourceId).Select(g => new { g.Key, N = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.N, ct);
        var actions = withActions
            ? (await support.ActionViewsAsync(db.EhsActions.Where(a => a.Source == EhsActionSource.Incident && ids.Contains(a.SourceId)), ct)).ToLookup(a => a.SourceId)
            : null;
        var byId = rows.ToDictionary(r => r.Id);
        return ids.Where(byId.ContainsKey).Select(id => byId[id]).Select(i => new IncidentView(i.Id, i.Number, i.BranchId, i.Kind, i.Severity, i.Status, i.OccurredAt,
            i.ReportedDate, i.Title, i.Description, i.Location, i.ImmediateAction, i.EmployeeId, i.EmployeeId is { } e ? emps.GetValueOrDefault(e) : null,
            i.EquipmentId, i.EquipmentId is { } q ? eqs.GetValueOrDefault(q) : null, i.InjuryNature, i.BodyPart, i.LostTime, i.LostDays, i.Reportable,
            i.AuthorityReference, i.RootCause, i.InvestigationStartedAt, i.ClosureNote, i.ClosedAt, i.CancelReason, i.CreatedAt,
            openCounts.GetValueOrDefault(i.Id), actions is null ? [] : actions[i.Id].ToList())).ToList();
    }
}
